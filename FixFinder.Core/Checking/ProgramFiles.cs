using System.Text.RegularExpressions;
using FixFinder.Core.Execution;
using FixFinder.Core.LocalFixes;

namespace FixFinder.Core.Checking;

/// <summary>The source files a chosen file's program is made of: the file itself, then the ones it uses.</summary>
public static partial class ProgramFiles
{
    /// <summary>
    /// The most files of a program whose code is read for logic mistakes. The file chosen and the files its code uses come
    /// first, so a program with more leaves out those furthest from it - and the report says how many.
    /// </summary>
    public const int MostFiles = 200;

    /// <summary>The most files looked through to put them in that order: more than any course project has, never a whole drive.</summary>
    private const int MostFilesLookedAt = 2000;

    /// <summary>A program's files, the file chosen first, and how many more it has that were left out.</summary>
    /// <param name="LeftOutAtLeast">Whether it has more files than were looked through, so at least <paramref name="LeftOut"/> were left out.</param>
    public sealed record Found(IReadOnlyList<string> Files, int LeftOut, bool LeftOutAtLeast);

    private static readonly HashSet<string> SkippedFolders = new(StringComparer.OrdinalIgnoreCase)
    {
        "bin", "obj", "out", "target", "build", "node_modules", ".git", "__pycache__", ".venv", "venv",
    };

    /// <summary>
    /// A Python import: from a import b, c - or (b, c) in brackets, over as many lines as they take - and import a, b as c.
    /// Each runs to the end of its line, but for the brackets: the names once ran on over line ends while the lines after
    /// held only words and spaces, so after from collections import deque the next lines' own from ... imports were read
    /// as more of its names, and the modules they named were never found.
    /// </summary>
    [GeneratedRegex(@"(?m)^[ \t]*(?:from[ \t]+(?<from>\.*[\w.]*)[ \t]+import[ \t]*(?<names>\([^)]*\)|[\w \t,*]+)|import[ \t]+(?<modules>[\w.]+(?:[ \t]+as[ \t]+\w+)?(?:[ \t]*,[ \t]*[\w.]+(?:[ \t]+as[ \t]+\w+)?)*))")]
    private static partial Regex PythonImport();

    [GeneratedRegex(@"(?:require\s*\(\s*|import\s*\(\s*|\bfrom\s+|^[ \t]*import\s+)['""](?<path>\.{1,2}/[^'""]+)['""]", RegexOptions.Multiline)]
    private static partial Regex JavaScriptImport();

    [GeneratedRegex(@"(?m)^[ \t]*#\s*include\s*""(?<header>[^""]+)""")]
    private static partial Regex LocalInclude();

    [GeneratedRegex(@"\w+")]
    private static partial Regex Word();

    public static IReadOnlyList<string> Of(string chosen) => Read(chosen).Files;

    public static Found Read(string chosen)
    {
        var path = Path.GetFullPath(chosen);

        var (files, lookedAtAll) = Path.GetExtension(path).ToLowerInvariant() switch
        {
            ".py" or ".pyw" or ".ipynb" => Follow(path, PythonNeighbours),
            // JavaScript with JSX in it is put together by a build tool, which finds an import as it does a JSX file's.
            ".js" or ".mjs" or ".cjs" => Follow(path, Analysis.Frontends.JsxReader.HoldsJsx(path) ? JsxNeighbours : JavaScriptNeighbours),
            ".rb" => Follow(path, RubyNeighbours),
            ".php" => Follow(path, PhpNeighbours),
            ".lua" => Follow(path, file => LuaNeighbours(file, Path.GetDirectoryName(path)!)),
            ".pl" or ".pm" => Follow(path, file => PerlNeighbours(file, Path.GetDirectoryName(path)!)),
            ".dart" => Follow(path, DartNeighbours),
            ".ps1" => Follow(path, PowerShellNeighbours),
            ".sql" => Follow(path, file => file == path ? Sql.SqlProgram.FilesWith(path) : []),
            ".sh" or ".bash" => Follow(path, file => BashNeighbours(file, Path.GetDirectoryName(path)!)),
            ".exs" or ".ex" => Follow(path, file => ElixirNeighbours(file, Path.GetDirectoryName(path)!)),
            ".fsx" => Follow(path, FSharpScript.Loaded),
            ".ts" or ".mts" or ".cts" => Follow(path, TypeScriptNeighbours),
            ".jsx" or ".tsx" => Follow(path, JsxNeighbours),
            // A Vue component's scripts import as a JSX file's do: a build tool finds each, a .vue component among them.
            ".vue" => Follow(path, JsxNeighbours),
            ".html" or ".htm" => Follow(path, Web.WebSources.LinkedWebFiles),
            ".css" => Follow(path, file => Web.WebSources.LinkedWebFiles(file).Concat(file == path ? PagesLoading(path) : [])),
            ".scss" => Follow(path, Logic.SassLogicPatterns.LoadedFiles),
            ".java" => JavaFiles(path),
            ".cs" => CSharpFiles(path),
            ".go" => (ProgramLayout.GoPackageOf(path).Files, true),
            ".scala" or ".sc" => (ScalaProgram.Of(path).Files, true),
            ".kt" => (KotlinProgram.Of(path).Files, true),
            ".swift" => (SwiftProgram.Of(path).Files, true),
            ".ml" => (OCamlProgram.Of(path).Files.Where(OCamlProgram.IsOCaml).ToList(), true),
            ".rs" => (RustProgram.Of(path).Files.Append(path).ToList(), true),
            ".f90" or ".f95" or ".f03" or ".f08" => (FortranBuild.Files(path).ToList(), true),
            ".erl" => (ErlangBuild.Files(path).ToList(), true),
            ".c" or ".cpp" or ".cc" or ".cxx" or ".c++" => (NativeFiles(path), true),
            _ => ([path], true),
        };

        var distinct = files.Select(Path.GetFullPath).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        return new Found(distinct.Take(MostFiles).ToList(), Math.Max(0, distinct.Count - MostFiles), !lookedAtAll);
    }

    /// <summary>One of a program's own files, and the others of its own that it uses.</summary>
    public sealed record FileUse(string File, IReadOnlyList<string> Uses);

    /// <summary>
    /// How the files Read found for a Python, JavaScript or TypeScript program use each other: each file, in the order they
    /// were found, with the others of them it names in an import or require that is code - one in a comment, a docstring or
    /// other text is not. A file of any other language is left out, as are files Read did not find.
    /// </summary>
    public static IReadOnlyList<FileUse> Uses(Found found)
    {
        var program = found.Files.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var uses = new List<FileUse>();

        foreach (var file in found.Files)
        {
            (string? Text, Syntax Syntax, Func<string, IEnumerable<(Match Import, string File)>>? Imports) read = Path.GetExtension(file).ToLowerInvariant() switch
            {
                ".py" or ".pyw" or ".ipynb" => (PythonCodeOf(file), Syntax.Python, text => PythonImportsOf(file, text)),
                ".js" or ".mjs" or ".cjs" => (TextOf(file), Syntax.CLike, text => JavaScriptImportsOf(file, text)),
                ".ts" or ".mts" or ".cts" => (TextOf(file), Syntax.CLike, text => TypeScriptImportsOf(file, text)),
                ".jsx" or ".tsx" or ".vue" => (TextOf(file), Syntax.CLike, text => JsxImportsOf(file, text)),
                _ => (null, Syntax.CLike, null),
            };
            if (read is not { Text: { } code, Imports: { } importsOf }) continue;

            var lines = code.Split('\n');
            var masked = CodeText.MaskAll([.. lines.Select(line => line.TrimEnd('\r'))], read.Syntax);
            var used = importsOf(code)
                .Where(imported => IsCode(imported.Import, code, lines, masked))
                .Select(imported => Path.GetFullPath(imported.File))
                .Where(target => program.Contains(target) && !string.Equals(target, file, StringComparison.OrdinalIgnoreCase))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
            uses.Add(new FileUse(file, used));
        }

        return uses;
    }

    /// <summary>
    /// Whether the word an import starts with - import, from, require - is code: masking blanks one in a comment, a docstring
    /// or other text, and keeps every line as long as it was, so the word is where it was only when it is code.
    /// </summary>
    private static bool IsCode(Match import, string text, IReadOnlyList<string> lines, IReadOnlyList<string> masked)
    {
        var at = import.Index;
        while (at < import.Index + import.Length && char.IsWhiteSpace(text[at])) at++;

        var line = 0;
        var lineStart = 0;
        while (line + 1 < lines.Count && lineStart + lines[line].Length + 1 <= at)
        {
            lineStart += lines[line].Length + 1;
            line++;
        }

        var column = at - lineStart;
        var word = new string(text[at..].TakeWhile(char.IsLetter).ToArray());
        return word.Length > 0 && line < masked.Count && column + word.Length <= masked[line].Length && masked[line].Substring(column, word.Length) == word;
    }

    /// <summary>
    /// The map in words, a line for each file that uses others - `main.py` uses `grades.py` and `marks.py` - each named from
    /// the chosen file's folder, in the order the files were found; nothing when no file uses another.
    /// </summary>
    public static IReadOnlyList<string> UsesSaid(IReadOnlyList<FileUse> uses, string chosen)
    {
        var folder = Path.GetDirectoryName(Path.GetFullPath(chosen))!;
        string Named(string file) => $"`{Path.GetRelativePath(folder, file).Replace(Path.DirectorySeparatorChar, '/')}`";

        return [.. uses.Where(use => use.Uses.Count > 0).Select(use => $"{Named(use.File)} uses {Listed([.. use.Uses.Select(Named)])}")];

        static string Listed(IReadOnlyList<string> names) => names.Count == 1 ? names[0] : $"{string.Join(", ", names.SkipLast(1))} and {names[^1]}";
    }

    /// <summary>The chosen file and those it imports, and so on, nearest first - and whether every one was reached.</summary>
    /// <summary>The pages beside a stylesheet that load it - read with it, as what they use of it is part of what it is for.</summary>
    private static IEnumerable<string> PagesLoading(string stylesheet)
    {
        var folder = Path.GetDirectoryName(stylesheet)!;
        var parent = Path.GetDirectoryName(folder);
        var near = Directory.EnumerateFiles(folder).Concat(parent is null ? [] : Directory.EnumerateFiles(parent));

        foreach (var page in near.Where(Web.WebSources.IsHtml).Take(MostFilesLookedAt))
            if (Web.WebSources.LinkedWebFiles(page).Contains(stylesheet, StringComparer.OrdinalIgnoreCase))
                yield return page;
    }

    private static (IReadOnlyList<string> Files, bool LookedAtAll) Follow(string chosen, Func<string, IEnumerable<string>> neighbours)
    {
        var found = new List<string> { chosen };
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { chosen };
        var next = 0;

        for (; next < found.Count && found.Count < MostFilesLookedAt; next++)
        {
            foreach (var file in neighbours(found[next]))
            {
                if (seen.Add(file)) found.Add(file);
            }
        }

        return (found, next >= found.Count);
    }

    private static IEnumerable<string> PythonNeighbours(string file) =>
        PythonCodeOf(file) is { } text ? PythonImportsOf(file, text).Select(imported => imported.File) : [];

    /// <summary>A Python file's code: a notebook's imports are in the code of its cells, not in the JSON around them.</summary>
    private static string? PythonCodeOf(string file) =>
        Path.GetExtension(file).Equals(".ipynb", StringComparison.OrdinalIgnoreCase) ? NotebookScript.CodeIn(file) : TextOf(file);

    /// <summary>Each import in a Python file's code that names a file that is there, with that file.</summary>
    private static IEnumerable<(Match Import, string File)> PythonImportsOf(string file, string text)
    {
        // A notebook's code imports what is beside the notebook, not what is beside the script it was written to.
        var folder = NotebookScript.FolderOfCode(file);

        foreach (Match import in PythonImport().Matches(text))
        {
            var modules = import.Groups["from"].Success
                ? [import.Groups["from"].Value]
                : import.Groups["modules"].Value.Split(',').Select(m => m.Trim().Split(' ')[0]);

            foreach (var module in modules)
            {
                var dots = module.TakeWhile(c => c == '.').Count();
                var start = folder;

                for (var up = 1; up < dots && start is not null; up++) start = Path.GetDirectoryName(start);
                if (start is null) continue;

                var relative = module[dots..].Replace('.', Path.DirectorySeparatorChar);

                if (relative.Length > 0)
                {
                    var asFile = Path.Combine(start, relative + ".py");
                    var asPackage = Path.Combine(start, relative, "__init__.py");

                    if (File.Exists(asFile)) yield return (import, asFile);
                    else if (File.Exists(asPackage)) yield return (import, asPackage);
                }

                if (!import.Groups["from"].Success) continue;

                var package = Path.Combine(start, relative);

                foreach (var name in import.Groups["names"].Value.Split(',', '(', ')').Select(n => n.Trim().Split(' ')[0]).Where(n => n.Length > 0))
                {
                    var submodule = Path.Combine(package, name + ".py");
                    if (File.Exists(submodule)) yield return (import, submodule);
                }
            }
        }
    }

    [GeneratedRegex(@"^[ \t]*require_relative\s*\(?\s*['""](?<path>[^'""]+)['""]", RegexOptions.Multiline)]
    private static partial Regex RubyRequireRelative();

    /// <summary>The files a Ruby file brings in with require_relative, named from its own folder, with or without .rb.</summary>
    private static IEnumerable<string> RubyNeighbours(string file)
    {
        if (TextOf(file) is not { } text) yield break;

        var folder = Path.GetDirectoryName(file)!;

        foreach (Match required in RubyRequireRelative().Matches(text))
        {
            var target = Path.GetFullPath(Path.Combine(folder, required.Groups["path"].Value.Replace('/', Path.DirectorySeparatorChar)));
            var named = target.EndsWith(".rb", StringComparison.OrdinalIgnoreCase) ? target : target + ".rb";
            if (File.Exists(named)) yield return named;
        }
    }

    [GeneratedRegex(@"\b(?:require|include)(?:_once)?\s*\(?\s*(?:__DIR__\s*\.\s*)?['""](?<path>[^'""]+\.php)['""]")]
    private static partial Regex PhpInclude();

    /// <summary>The files a PHP file brings in with require or include - named from its own folder, or after __DIR__ . '/'.</summary>
    private static IEnumerable<string> PhpNeighbours(string file)
    {
        if (TextOf(file) is not { } text) yield break;

        var folder = Path.GetDirectoryName(file)!;

        foreach (Match included in PhpInclude().Matches(text))
        {
            var target = Path.GetFullPath(Path.Combine(folder, included.Groups["path"].Value.TrimStart('/', '\\').Replace('/', Path.DirectorySeparatorChar)));
            if (File.Exists(target)) yield return target;
        }
    }

    [GeneratedRegex(@"\brequire\s*\(?\s*['""](?<module>[\w.]+)['""]")]
    private static partial Regex LuaRequire();

    /// <summary>
    /// The files a Lua file brings in with require - named, a dot for each folder, from the folder the program runs in, as
    /// Lua's own search does: .\stats.lua for require("stats"), .\lib\helpers.lua or .\lib\helpers\init.lua for require "lib.helpers".
    /// </summary>
    private static IEnumerable<string> LuaNeighbours(string file, string programFolder)
    {
        if (TextOf(file) is not { } text) yield break;

        foreach (Match required in LuaRequire().Matches(text))
        {
            var relative = required.Groups["module"].Value.Replace('.', Path.DirectorySeparatorChar);
            var asFile = Path.Combine(programFolder, relative + ".lua");
            var asFolder = Path.Combine(programFolder, relative, "init.lua");

            if (File.Exists(asFile)) yield return asFile;
            else if (File.Exists(asFolder)) yield return asFolder;
        }
    }

    /// <summary>
    /// source helpers.sh, or a dot for source. A path that starts with a value put in - "$(dirname "$0")/helpers.sh",
    /// "${BASH_SOURCE%/*}/helpers.sh", "$SCRIPT_DIR/helpers.sh" - is read from the first / after it.
    /// </summary>
    [GeneratedRegex(@"^[ \t]*(?:source|\.)[ \t]+(?<path>(?:""(?:[^""$]|\$\([^()]*(?:\([^()]*\))?[^()]*\)|\$\{[^}]*\}|\$\w+)*""|'[^']*'|\$\{[^}]*\}|[^\s;&|""'])+)", RegexOptions.Multiline)]
    private static partial Regex BashSource();

    [GeneratedRegex(@"^(?:\$\(.*\)|\$\{[^}]*\}|\$\w+)/")]
    private static partial Regex FolderPutIn();

    /// <summary>
    /// The files a Bash script brings in with source: named from the folder the script runs in, as Bash looks for them, or, when the
    /// folder is worked out as the script runs, from the script's own.
    /// </summary>
    private static IEnumerable<string> BashNeighbours(string file, string programFolder)
    {
        if (TextOf(file) is not { } text) yield break;

        foreach (Match brought in BashSource().Matches(text))
        {
            var path = brought.Groups["path"].Value.Replace("\"$", "$").Trim('"', '\'');
            var folder = programFolder;
            if (FolderPutIn().Match(path) is { Success: true } putIn)
            {
                path = path[putIn.Length..];
                folder = Path.GetDirectoryName(file)!;
            }

            path = path.Replace("\"", "", StringComparison.Ordinal);
            if (path.Contains('$') || path.IndexOfAny(Path.GetInvalidPathChars()) >= 0) continue;

            var named = Path.Combine(folder, Execution.BashPrograms.WindowsPath(path)!);
            if (Execution.BashPrograms.IsBash(named) && File.Exists(named)) yield return Path.GetFullPath(named);
        }
    }

    [GeneratedRegex(@"\b(?:require|do)\s*\(?\s*['""](?:\./)?(?<path>[^'""]+\.p[lm])['""]|^[ \t]*use\s+(?<module>[A-Z]\w*(?:::\w+)*)\b", RegexOptions.Multiline)]
    private static partial Regex PerlRequire();

    /// <summary>
    /// The files a Perl file brings in, from the folder the program runs in: those named to require or do - "./helpers.pl" -
    /// and the modules it uses, Marks::Report being Marks\Report.pm there or in its lib folder, as use lib names them.
    /// </summary>
    private static IEnumerable<string> PerlNeighbours(string file, string programFolder)
    {
        if (TextOf(file) is not { } text) yield break;

        foreach (Match required in PerlRequire().Matches(text))
        {
            var candidates = required.Groups["path"].Success
                ? [Path.Combine(programFolder, required.Groups["path"].Value.Replace('/', Path.DirectorySeparatorChar))]
                : new[] { programFolder, Path.Combine(programFolder, "lib") }.Select(folder => Path.Combine(folder, required.Groups["module"].Value.Replace("::", Path.DirectorySeparatorChar.ToString()) + ".pm"));

            if (candidates.FirstOrDefault(File.Exists) is { } found) yield return Path.GetFullPath(found);
        }
    }

    [GeneratedRegex(@"^[ \t]*(?:import|export|part)\s+['""](?!dart:|package:)(?<path>[^'""]+\.dart)['""]", RegexOptions.Multiline)]
    private static partial Regex DartImport();

    /// <summary>The files a Dart file imports, exports or has as a part, named from its own folder - not dart: or package: ones.</summary>
    private static IEnumerable<string> DartNeighbours(string file)
    {
        if (TextOf(file) is not { } text) yield break;

        var folder = Path.GetDirectoryName(file)!;

        foreach (Match imported in DartImport().Matches(text))
        {
            var target = Path.GetFullPath(Path.Combine(folder, imported.Groups["path"].Value.Replace('/', Path.DirectorySeparatorChar)));
            if (File.Exists(target)) yield return target;
        }
    }

    [GeneratedRegex(@"^[ \t]*\.\s+['""]?(?:\$PSScriptRoot[\\/]|\.[\\/])?(?<path>[^'""\s]+\.ps1)['""]?", RegexOptions.Multiline | RegexOptions.IgnoreCase)]
    private static partial Regex PowerShellDotSourced();

    /// <summary>The scripts a PowerShell script dot-sources - . .\helpers.ps1, or . $PSScriptRoot\helpers.ps1 - named from its own folder.</summary>
    private static IEnumerable<string> PowerShellNeighbours(string file)
    {
        if (TextOf(file) is not { } text) yield break;

        var folder = Path.GetDirectoryName(file)!;

        foreach (Match sourced in PowerShellDotSourced().Matches(text))
        {
            var target = Path.GetFullPath(Path.Combine(folder, sourced.Groups["path"].Value.Replace('/', Path.DirectorySeparatorChar)));
            if (File.Exists(target)) yield return target;
        }
    }

    [GeneratedRegex(@"\bCode\.(?:require_file|eval_file|compile_file)\(\s*""(?<path>[^""]+\.exs?)""\s*(?<here>,\s*__DIR__\s*)?\)")]
    private static partial Regex ElixirRequire();

    /// <summary>
    /// The files an Elixir file brings in with Code.require_file, Code.eval_file or Code.compile_file: named from the file's own
    /// folder when __DIR__ follows the name, and from the folder the program runs in when it does not.
    /// </summary>
    private static IEnumerable<string> ElixirNeighbours(string file, string programFolder)
    {
        if (TextOf(file) is not { } text) yield break;

        foreach (Match required in ElixirRequire().Matches(text))
        {
            var folder = required.Groups["here"].Success ? Path.GetDirectoryName(file)! : programFolder;
            var target = Path.GetFullPath(Path.Combine(folder, required.Groups["path"].Value.Replace('/', Path.DirectorySeparatorChar)));
            if (File.Exists(target)) yield return target;
        }
    }

    /// <summary>
    /// The files a TypeScript file imports by their whole names - import { average } from "./helpers.ts" - as Node.js, which
    /// strips the types and adds no extension of its own, finds only those.
    /// </summary>
    private static IEnumerable<string> TypeScriptNeighbours(string file) =>
        TextOf(file) is { } text ? TypeScriptImportsOf(file, text).Select(imported => imported.File) : [];

    /// <summary>Each import or require in a TypeScript file that names a file that is there, with that file.</summary>
    private static IEnumerable<(Match Import, string File)> TypeScriptImportsOf(string file, string text)
    {
        var folder = Path.GetDirectoryName(file)!;

        foreach (Match import in JavaScriptImport().Matches(text))
        {
            var target = Path.GetFullPath(Path.Combine(folder, import.Groups["path"].Value.Replace('/', Path.DirectorySeparatorChar)));
            if (File.Exists(target) && Path.GetExtension(target).ToLowerInvariant() is ".ts" or ".mts" or ".cts" or ".js" or ".mjs" or ".cjs") yield return (import, target);
        }
    }

    private static IEnumerable<string> JsxNeighbours(string file) =>
        TextOf(file) is { } text ? JsxImportsOf(file, text).Select(imported => imported.File) : [];

    /// <summary>
    /// The endings a build tool tries after an import's address, in Vite's order - its resolve.extensions as it comes - and
    /// then, for a folder, its index file with each: import Button from "./Button" finds Button.jsx. A Vue component is found
    /// by its whole name, import Card from "./Card.vue".
    /// </summary>
    private static readonly string[] BuildToolEndings = [".mjs", ".js", ".mts", ".ts", ".jsx", ".tsx", ".vue"];

    /// <summary>
    /// Each import or require in a JSX file that names a file of code that is there, with that file - as a build tool, which
    /// turns the JSX into JavaScript, finds it: by its whole name, or with one of the endings it tries.
    /// </summary>
    private static IEnumerable<(Match Import, string File)> JsxImportsOf(string file, string text)
    {
        var folder = Path.GetDirectoryName(file)!;

        foreach (Match import in JavaScriptImport().Matches(text))
        {
            var target = Path.GetFullPath(Path.Combine(folder, import.Groups["path"].Value.Replace('/', Path.DirectorySeparatorChar)));
            var candidates = new[] { target }
                .Concat(BuildToolEndings.Select(ending => target + ending))
                .Concat(BuildToolEndings.Select(ending => Path.Combine(target, "index" + ending)));

            if (candidates.FirstOrDefault(candidate => File.Exists(candidate) && BuildToolEndings.Contains(Path.GetExtension(candidate).ToLowerInvariant())) is { } found)
                yield return (import, found);
        }
    }

    private static IEnumerable<string> JavaScriptNeighbours(string file) =>
        TextOf(file) is { } text ? JavaScriptImportsOf(file, text).Select(imported => imported.File) : [];

    /// <summary>Each import or require in a JavaScript file that names a file that is there, with that file - as Node finds it.</summary>
    private static IEnumerable<(Match Import, string File)> JavaScriptImportsOf(string file, string text)
    {
        var folder = Path.GetDirectoryName(file)!;

        foreach (Match import in JavaScriptImport().Matches(text))
        {
            var target = Path.GetFullPath(Path.Combine(folder, import.Groups["path"].Value.Replace('/', Path.DirectorySeparatorChar)));

            foreach (var candidate in new[] { target, target + ".js", target + ".mjs", target + ".cjs", Path.Combine(target, "index.js") })
            {
                if (File.Exists(candidate) && Path.GetExtension(candidate) is ".js" or ".mjs" or ".cjs")
                {
                    yield return (import, candidate);
                    break;
                }
            }
        }
    }

    /// <summary>
    /// A Java program's files: the one chosen, the others under its source root its code reaches - nearest first - and then the
    /// rest, except another program's. A folder of exercises holds several programs, each with a main of its own; a file with a
    /// main that the chosen file's code does not reach is another program, and so is a file only such a one reaches. Other
    /// files stay, since a framework can use a class nothing names.
    /// </summary>
    private static (IReadOnlyList<string> Files, bool LookedAtAll) JavaFiles(string chosen)
    {
        var (sources, lookedAtAll) = SourcesUnder(ProgramLayout.JavaSourceRoot(chosen), ".java");
        var others = sources.Where(file => !file.Equals(chosen, StringComparison.OrdinalIgnoreCase)).ToList();

        var texts = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { [chosen] = TextOf(chosen) ?? "" };
        foreach (var file in others) texts[file] = TextOf(file) ?? "";
        var words = texts.ToDictionary(text => text.Key, text => WordsIn(text.Value), StringComparer.OrdinalIgnoreCase);

        var reached = Reached([chosen], words, excluded: new HashSet<string>());
        var reachedFiles = new HashSet<string>(reached, StringComparer.OrdinalIgnoreCase);
        var otherPrograms = others.Where(file => !reachedFiles.Contains(file) && JavaMain().IsMatch(texts[file])).ToList();
        var theirs = new HashSet<string>(Reached(otherPrograms, words, excluded: reachedFiles), StringComparer.OrdinalIgnoreCase);

        return ([.. reached, .. others.Where(file => !reachedFiles.Contains(file) && !theirs.Contains(file))], lookedAtAll);
    }

    [GeneratedRegex(@"\bvoid\s+main\s*\(")]
    private static partial Regex JavaMain();

    /// <summary>
    /// The files these start from, then every file whose class their code names - its file's name, as a word of their code -
    /// and so on, nearest first, leaving out those excluded.
    /// </summary>
    private static List<string> Reached(IEnumerable<string> starts, IReadOnlyDictionary<string, IReadOnlyList<string>> words, IReadOnlySet<string> excluded)
    {
        var order = starts.ToList();
        var reached = new HashSet<string>(order, StringComparer.OrdinalIgnoreCase);
        var filesNamed = words.Keys.Where(file => !excluded.Contains(file)).ToLookup(Path.GetFileNameWithoutExtension, StringComparer.Ordinal);

        for (var next = 0; next < order.Count; next++)
        {
            foreach (var word in words[order[next]])
            {
                foreach (var file in filesNamed[word])
                {
                    if (reached.Add(file)) order.Add(file);
                }
            }
        }

        return order;
    }

    /// <summary>The words of a file's code, each once, in the order they first come.</summary>
    private static IReadOnlyList<string> WordsIn(string text) =>
        Word().Matches(text).Select(word => word.Value).Distinct(StringComparer.Ordinal).ToList();

    /// <summary>A C# project's files: the one chosen, those its code reaches - by the names of their files - nearest first, then the rest.</summary>
    private static (IReadOnlyList<string> Files, bool LookedAtAll) CSharpFiles(string chosen)
    {
        if (ProgramLayout.CSharpProject(chosen) is not { } project) return ([chosen], true);

        var (sources, lookedAtAll) = SourcesUnder(Path.GetDirectoryName(project)!, ".cs");
        var others = sources.Where(file => !file.Equals(chosen, StringComparison.OrdinalIgnoreCase)).ToList();

        var words = new Dictionary<string, IReadOnlyList<string>>(StringComparer.OrdinalIgnoreCase) { [chosen] = WordsIn(TextOf(chosen) ?? "") };
        foreach (var file in others) words[file] = WordsIn(TextOf(file) ?? "");

        var reached = Reached([chosen], words, excluded: new HashSet<string>());
        var reachedFiles = new HashSet<string>(reached, StringComparer.OrdinalIgnoreCase);

        return ([.. reached, .. others.Where(file => !reachedFiles.Contains(file))], lookedAtAll);
    }

    /// <summary>
    /// A C or C++ program's files: its sources, then the headers they include in quotes - found beside the file that
    /// includes them, or in the include folders its build file names, as the compiler finds them.
    /// </summary>
    private static IReadOnlyList<string> NativeFiles(string chosen)
    {
        var build = NativeBuild.For(chosen).Build;
        var sources = build?.Sources ?? ProgramLayout.NativeSources(chosen);
        var includeFolders = build?.IncludeFolders ?? [];
        var headers = new List<string>();

        foreach (var source in sources)
        {
            if (TextOf(source) is not { } text) continue;

            foreach (Match include in LocalInclude().Matches(text))
            {
                var name = include.Groups["header"].Value;
                var header = includeFolders.Prepend(Path.GetDirectoryName(source)!)
                    .Select(folder => Path.GetFullPath(Path.Combine(folder, name)))
                    .FirstOrDefault(File.Exists);

                if (header is not null && !headers.Contains(header, StringComparer.OrdinalIgnoreCase)) headers.Add(header);
            }
        }

        return [.. sources, .. headers];
    }

    /// <summary>The source files under a folder - as many as are looked through - and whether that was every one.</summary>
    private static (List<string> Files, bool LookedAtAll) SourcesUnder(string root, string extension)
    {
        var found = new List<string>();
        var pending = new Stack<string>([root]);

        try
        {
            while (pending.Count > 0 && found.Count < MostFilesLookedAt)
            {
                var folder = pending.Pop();

                found.AddRange(Directory.EnumerateFiles(folder, "*" + extension).Order(StringComparer.OrdinalIgnoreCase));

                foreach (var sub in Directory.EnumerateDirectories(folder))
                {
                    if (!SkippedFolders.Contains(Path.GetFileName(sub))) pending.Push(sub);
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }

        return (found.Take(MostFilesLookedAt).ToList(), pending.Count == 0 && found.Count <= MostFilesLookedAt);
    }

    private static string? TextOf(string file)
    {
        try
        {
            return new FileInfo(file).Length > LocalFixes.SourceFile.LargestRead ? null : File.ReadAllText(file);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}
