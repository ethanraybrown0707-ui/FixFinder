using System.Text.RegularExpressions;
using FixFinder.Core.LocalFixes;

namespace FixFinder.Core.Execution;

/// <summary>The files a Swift program is built from, where it runs, and the modules of its own it is built with.</summary>
/// <remarks>
/// <para>
/// In a package - a folder with a Package.swift - the program is the target the chosen file is in, built with every Swift file of that
/// target and with the package's other targets it depends on. Axiom builds it with swiftc and never with swift build, which would
/// download the packages it names, so those are named in how it ran instead.
/// </para>
/// <para>
/// Anywhere else, the program is the chosen file and the Swift files beside it that its code uses, and so on through the files those use.
/// A file that defines a name the chosen file defines too is another program. When the chosen file starts nothing itself and the
/// main.swift beside it uses it, the program is the one main.swift starts.
/// </para>
/// </remarks>
public static partial class SwiftProgram
{
    /// <summary>The most files one program is built from: more than this is a whole folder of somebody's work, not a program.</summary>
    public const int MostFiles = 200;

    private const string StartFile = "main.swift";

    /// <summary>A module of the package's own that the program is built with.</summary>
    public sealed record Module(string Name, IReadOnlyList<string> Files);

    /// <summary>A program: its files - the chosen one first - and how it is built.</summary>
    /// <param name="Folder">Where it is built and run: the package's folder, or the one its files are in.</param>
    /// <param name="Name">What its module is called, which stands in front of its types in what Swift prints: the target's name, or program.</param>
    /// <param name="Modules">The package's other targets it needs, each after those it needs itself.</param>
    /// <param name="Outside">What it imports from packages that would have to be downloaded, which is not built with it.</param>
    /// <param name="PackageFile">The Package.swift it is built by, or null.</param>
    /// <param name="LanguageMode">The Swift it is written in, 5 or 6, when its package says; or null for the compiler's usual.</param>
    public sealed record Layout(IReadOnlyList<string> Files, string Folder, string Name, IReadOnlyList<Module> Modules, IReadOnlyList<string> Outside,
        string? PackageFile, string? LanguageMode)
    {
        /// <summary>Whether its one file starts at a type marked @main, which swiftc has to be told: it takes a file given alone as a script.</summary>
        public bool StartsAtATypeAlone => Files.Count == 1 && !IsStartFile(Files[0]) && MarkedMain().IsMatch(Masked(TextOf(Files[0])));
    }

    [GeneratedRegex(@"(?m)^[ \t]*@main\b")]
    private static partial Regex MarkedMain();

    /// <summary>What stands at the very start of a line: a type, a function or a value outside every other.</summary>
    [GeneratedRegex(@"(?m)^(?:@\w+(?:\([^)\n]*\))?[ \t]+)*(?:(?:public|private|fileprivate|internal|package|open|final|indirect|lazy|weak|unowned|nonisolated|prefix|postfix|infix)(?:\(\w+\))?[ \t]+)*(?:class|struct|enum|protocol|actor|typealias|func|let|var|macro)[ \t]+(?<name>\w+)")]
    private static partial Regex Defined();

    /// <summary>A name only its own file sees, which stops no other file from being built with it.</summary>
    [GeneratedRegex(@"^(?:@\w+(?:\([^)\n]*\))?[ \t]+)*(?:private|fileprivate)\b")]
    private static partial Regex IsPrivate();

    [GeneratedRegex(@"(?m)^(?:(?:public|private|fileprivate|internal|package)[ \t]+)*extension[ \t]+[\w.]+[^{\n]*\{")]
    private static partial Regex Extension();

    [GeneratedRegex(@"\b(?:func|var|let|case)[ \t]+(?<name>\w+)")]
    private static partial Regex Member();

    /// <summary>A name as code uses it, and whether it is asked of something: the count of names.count, but not that of count(names).</summary>
    [GeneratedRegex(@"(?<asked>(?<!\.)\.\s*)?\b(?<name>\w+)")]
    private static partial Regex Word();

    /// <summary>A line outside everything that does something, which only main.swift - or a file built alone - may have.</summary>
    [GeneratedRegex(@"^(?:for|while|if|guard|switch|do|repeat|defer|try|await)\b|^(?!(?:import|func|init|deinit|subscript|extension|operator|precedencegroup)\b)[A-Za-z_][\w.]*[!?]?(?:\[[^\]]*\])?\s*(?:\(|[-+*/%]?=(?!=))")]
    private static partial Regex DoesSomething();

    public static bool IsSwift(string file) => Path.GetExtension(file).Equals(".swift", StringComparison.OrdinalIgnoreCase);

    private static bool IsStartFile(string file) => Path.GetFileName(file).Equals(StartFile, StringComparison.OrdinalIgnoreCase);

    public static Layout Of(string chosen)
    {
        var file = Path.GetFullPath(chosen);
        if (SwiftPackage.Holding(file) is { } package) return package;

        var files = Reached(file);
        return new Layout(files, Path.GetDirectoryName(file)!, "program", [], [], null, null);
    }

    /// <summary>Whether a program has a place to start: main.swift, a type marked @main, or - built alone - any file at all.</summary>
    public static bool HasAStart(Layout layout) =>
        layout.Files.Count == 1 && layout.PackageFile is null || layout.Files.Any(IsStartFile) || layout.Files.Any(file => MarkedMain().IsMatch(Masked(TextOf(file))));

    /// <summary>The folders whose files a build of the program reads: its own, and those of the modules and the package it is built with.</summary>
    public static IReadOnlyList<string> FoldersReadFrom(string file)
    {
        var layout = Of(file);
        return [.. layout.Files.Concat(layout.Modules.SelectMany(module => module.Files)).Select(source => Path.GetDirectoryName(source)!).Append(layout.Folder).Distinct(StringComparer.OrdinalIgnoreCase)];
    }

    /// <summary>One file as the others see it: the names it defines outside everything, those it adds to types, and those it uses.</summary>
    private sealed record Seen(string File, HashSet<string> Defines, HashSet<string> Adds, HashSet<string> Uses, HashSet<string> Asks, bool StartsSomething)
    {
        public bool Reaches(Seen other) => other.Defines.Overlaps(Uses) || other.Adds.Overlaps(Asks);
    }

    private static Seen Look(string file)
    {
        var code = Masked(TextOf(file));
        var words = Word().Matches(code);
        HashSet<string> Named(bool asked) => words.Where(each => each.Groups["asked"].Success == asked).Select(each => each.Groups["name"].Value).ToHashSet(StringComparer.Ordinal);

        return new Seen(file,
            Defined().Matches(code).Where(each => !IsPrivate().IsMatch(each.Value)).Select(each => each.Groups["name"].Value).ToHashSet(StringComparer.Ordinal),
            Extension().Matches(code).SelectMany(each => Member().Matches(Block(code, each.Index + each.Length))).Select(each => each.Groups["name"].Value).ToHashSet(StringComparer.Ordinal),
            Named(asked: false), Named(asked: true), IsStartFile(file) || MarkedMain().IsMatch(code) || code.Split('\n').Any(line => DoesSomething().IsMatch(line)));
    }

    /// <summary>The code from a place inside braces to where they close.</summary>
    private static string Block(string code, int from)
    {
        var depth = 1;
        var at = from;
        for (; at < code.Length && depth > 0; at++) depth += code[at] switch { '{' => 1, '}' => -1, _ => 0 };
        return code[from..at];
    }

    /// <summary>The chosen file and the files beside it that its code uses, and the files those use - or those of the main.swift that uses it.</summary>
    private static IReadOnlyList<string> Reached(string chosen)
    {
        var beside = SwiftFilesIn(Path.GetDirectoryName(chosen)!, deeper: false).Where(file => !IsSame(file, chosen)).Select(Look).ToList();
        var first = Look(chosen);

        if (!first.StartsSomething && beside.Find(file => IsStartFile(file.File) || MarkedMain().IsMatch(Masked(TextOf(file.File)))) is { } start)
        {
            var started = From(start, [.. beside.Where(file => file != start), first]);
            if (started.Any(file => IsSame(file, chosen))) return [chosen, .. started.Where(file => !IsSame(file, chosen))];
        }

        // A program starts in one place: another file that does something by itself is a program of its own.
        return From(first, [.. beside.Where(file => !file.StartsSomething)]);
    }

    private static IReadOnlyList<string> From(Seen first, List<Seen> others)
    {
        var program = new List<Seen> { first };

        for (var next = 0; next < program.Count; next++)
        {
            foreach (var reached in others.Where(program[next].Reaches).ToList())
            {
                others.Remove(reached);
                if (!program.Any(held => held.Defines.Overlaps(reached.Defines))) program.Add(reached);
            }
        }

        return [.. program.Select(seen => seen.File)];
    }

    /// <summary>The Swift files in a folder, and in those in it when asked, without what was built or fetched into it.</summary>
    internal static IReadOnlyList<string> SwiftFilesIn(string root, bool deeper = true)
    {
        var found = new List<string>();
        var waiting = new Queue<string>([root]);

        while (waiting.TryDequeue(out var folder) && found.Count < MostFiles)
        {
            try
            {
                if (!Directory.Exists(folder)) continue;
                found.AddRange(Directory.EnumerateFiles(folder, "*.swift").Where(IsSwift).Where(file => Path.GetFileName(file) != "Package.swift")
                    .Order(StringComparer.OrdinalIgnoreCase).Take(MostFiles - found.Count));
                if (!deeper) break;

                foreach (var inner in Directory.EnumerateDirectories(folder))
                    if (!Path.GetFileName(inner).StartsWith('.')) waiting.Enqueue(inner);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
            }
        }

        return found;
    }

    internal static bool IsSame(string one, string other) => one.Equals(other, StringComparison.OrdinalIgnoreCase);

    internal static string Masked(string text) => string.Join("\n", CodeText.MaskAll(text.Replace("\r\n", "\n").Split('\n'), Syntax.Swift));

    internal static string TextOf(string file)
    {
        try
        {
            return File.ReadAllText(file);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return "";
        }
    }
}
