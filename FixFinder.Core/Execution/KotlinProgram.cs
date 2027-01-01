using System.Text.RegularExpressions;
using FixFinder.Core.LocalFixes;

namespace FixFinder.Core.Execution;

/// <summary>The files a Kotlin program is built from, and the class its main is in.</summary>
/// <remarks>
/// <para>
/// A file under a Gradle or Maven project's <c>src/main/kotlin</c> is built with every Kotlin file there, as those build them.
/// </para>
/// <para>
/// Anywhere else, the program is the chosen file and the Kotlin files around it that its code uses, and so on through the files those
/// use. Every file of a folder of exercises may have a <c>fun main()</c> - Kotlin makes a class of its own for each file - but a file
/// that defines another name the chosen file defines too is another program, so it is left out rather than reported as defining it twice.
/// </para>
/// </remarks>
public static partial class KotlinProgram
{
    /// <summary>The most files one program is built from: more than this is a whole folder of somebody's work, not a program.</summary>
    public const int MostFiles = 200;

    /// <summary>A program: its files - the chosen one first - and the class java is given to run.</summary>
    /// <param name="Project">The folder of the Gradle or Maven project it is part of, or null.</param>
    /// <param name="JavaFolder">The src/main/java of a project that has Java files too, which its Kotlin can use and which can use its Kotlin; or null.</param>
    public sealed record Layout(IReadOnlyList<string> Files, string MainClass, string? Project, string? JavaFolder = null);

    /// <summary>Folders that hold what was built or fetched, or an editor's settings, rather than the program's source.</summary>
    private static readonly HashSet<string> NotSource = new(StringComparer.OrdinalIgnoreCase)
    {
        "build", "target", "out", "bin", "gradle", "node_modules",
    };

    [GeneratedRegex(@"(?m)^[ \t]*package[ \t]+(?<name>[\w.`]+)")]
    private static partial Regex Package();

    [GeneratedRegex(@"(?m)^[ \t]*import[ \t]+(?<path>[\w`]+(?:\.[\w`]+)*)(?<all>\.\*)?")]
    private static partial Regex Import();

    [GeneratedRegex(@"@file\s*:\s*JvmName\s*\(\s*""(?<name>\w+)""\s*\)")]
    private static partial Regex NamedClass();

    /// <summary>What stands at the very start of a line: a class, an object, a function or a property outside every other.</summary>
    [GeneratedRegex(@"(?m)^(?:@[\w.]+(?:\([^)\n]*\))?[ \t]+)*(?:(?:public|private|internal|open|abstract|final|sealed|data|enum|annotation|value|inline|const|lateinit|tailrec|operator|infix|suspend|fun(?=\s+interface\b))\s+)*(?:(?:class|interface|object|typealias)\s+(?<name>\w+)|(?:fun|val|var)\s+(?:<[^>\n]*>\s*)?(?:[\w.]+(?:<[^>\n]*>)?\??\.)?(?<name>\w+))")]
    private static partial Regex Defined();

    [GeneratedRegex(@"(?m)^(?:(?:public|suspend)\s+)*fun\s+main\s*\(")]
    private static partial Regex Main();

    [GeneratedRegex(@"@JvmStatic\s+(?:(?:public|suspend)\s+)*fun\s+main\s*\(")]
    private static partial Regex MainOfAnObject();

    [GeneratedRegex(@"\b(?<kind>class|interface|object)\s+(?<name>\w+)")]
    private static partial Regex Declared();

    /// <summary>A name as code uses it, and whether it is asked of something: the find of names.find { ... }, but not that of find(names) or ::find.</summary>
    [GeneratedRegex(@"(?<asked>(?<!\.)\.\s*)?\b(?<name>\w+)")]
    private static partial Regex Word();

    /// <summary>A function or property added to a type from outside it, which is asked of a value as the type's own are: fun String.shout().</summary>
    [GeneratedRegex(@"(?m)^(?:\w+[ \t]+)*(?:fun|val|var)[ \t]+(?:<[^>\n]*>[ \t]*)?[\w<>?,* ]+\.(?<name>\w+)")]
    private static partial Regex AddedToAType();

    public static bool IsKotlin(string file) => Path.GetExtension(file).Equals(".kt", StringComparison.OrdinalIgnoreCase);

    public static Layout Of(string chosen)
    {
        var file = Path.GetFullPath(chosen);
        var mainClass = MainClassOf(file, TextOf(file));

        if (SourceRoot(file) is { } root)
        {
            var project = Path.GetDirectoryName(Path.GetDirectoryName(Path.GetDirectoryName(root)!)!)!;
            var java = Path.Combine(Path.GetDirectoryName(root)!, "java");
            return new Layout([file, .. KotlinFilesUnder(root).Where(other => !IsSame(other, file))], mainClass, project, JavaFilesUnder(java).Any() ? java : null);
        }

        return new Layout(Reached(file), mainClass, null);
    }

    /// <summary>The Java files in a folder and the folders in it.</summary>
    public static IEnumerable<string> JavaFilesUnder(string folder) =>
        Directory.Exists(folder) ? Directory.EnumerateFiles(folder, "*.java", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true }) : [];

    /// <summary>The src/main/kotlin a file is under, or null when it is not in one.</summary>
    public static string? SourceRoot(string file)
    {
        for (var folder = Path.GetDirectoryName(Path.GetFullPath(file)); folder is not null; folder = Path.GetDirectoryName(folder))
        {
            if (Path.GetFileName(folder).Equals("kotlin", StringComparison.OrdinalIgnoreCase) && Path.GetDirectoryName(folder) is { } main &&
                Path.GetFileName(main).Equals("main", StringComparison.OrdinalIgnoreCase) && Path.GetDirectoryName(main) is { } source &&
                Path.GetFileName(source).Equals("src", StringComparison.OrdinalIgnoreCase) && Path.GetDirectoryName(source) is not null)
                return folder;
        }

        return null;
    }

    /// <summary>The folder whose files a build of the program can read: its source root, or the outermost one its own files are looked for in.</summary>
    public static string FolderReadFrom(string file) => SourceRoot(file) ?? SourceFolder(Path.GetFullPath(file));

    /// <summary>The folder an IDE keeps the program in - the src above the file - or the file's own.</summary>
    private static string SourceFolder(string file)
    {
        var own = Path.GetDirectoryName(file)!;
        for (var folder = own; folder is not null; folder = Path.GetDirectoryName(folder))
            if (Path.GetFileName(folder).Equals("src", StringComparison.OrdinalIgnoreCase)) return folder;

        return own;
    }

    /// <summary>
    /// The class java is given to run: the one the file's own fun main() is in, which Kotlin names after the file - marks.kt is MarksKt -
    /// or the object whose @JvmStatic main it is.
    /// </summary>
    internal static string MainClassOf(string file, string text)
    {
        var code = Masked(text);
        var package = Package().Match(code) is { Success: true } named ? named.Groups["name"].Value.Replace("`", "", StringComparison.Ordinal) + "." : "";

        if (!Main().IsMatch(code) && MainOfAnObject().Match(code) is { Success: true } main)
        {
            // The object it is in, or, for a companion's, the class around that: the last one with a name begun before it that is not closed.
            var holder = Declared().Matches(code[..main.Index]).LastOrDefault(each => IsStillOpen(code, each.Index, main.Index));
            if (holder is not null) return package + holder.Groups["name"].Value;
        }

        return package + (NamedClass().Match(text) is { Success: true } asked ? asked.Groups["name"].Value : ClassOfTheFile(file));
    }

    private static bool IsStillOpen(string code, int from, int to)
    {
        var depth = 0;
        for (var at = from; at < to; at++) depth += code[at] switch { '{' => 1, '}' => -1, _ => 0 };
        return depth > 0;
    }

    /// <summary>The package a file says it is in, or nothing.</summary>
    internal static string PackageOf(string file) => Package().Match(Masked(TextOf(file))).Groups["name"].Value.Replace("`", "", StringComparison.Ordinal);

    /// <summary>What Java can use of a folder's Kotlin files: the classes written in them, and the one Kotlin makes of each file's functions.</summary>
    internal static IReadOnlyList<(string Package, string Name)> ClassesUnder(string folder) =>
        [.. KotlinFilesUnder(folder).SelectMany(file =>
        {
            var text = TextOf(file);
            var ofTheFile = NamedClass().Match(text) is { Success: true } asked ? asked.Groups["name"].Value : ClassOfTheFile(file);
            return Declared().Matches(Masked(text)).Select(type => type.Groups["name"].Value).Append(ofTheFile).Distinct(StringComparer.Ordinal).Select(name => (PackageOf(file), name));
        })];

    /// <summary>marks.kt is MarksKt, my-app.kt My_appKt and 1task.kt _1taskKt.</summary>
    internal static string ClassOfTheFile(string file)
    {
        var name = string.Concat(Path.GetFileNameWithoutExtension(file).Select(letter => char.IsLetterOrDigit(letter) || letter == '_' ? letter : '_'));
        if (name.Length == 0 || char.IsDigit(name[0])) name = "_" + name;
        return char.ToUpperInvariant(name[0]) + name[1..] + "Kt";
    }

    /// <summary>
    /// One file as the others see it: its package, the names it defines outside everything and which of them it adds to a type, the names
    /// it uses by themselves and those it asks of something, and what it brings in.
    /// </summary>
    private sealed record Seen(string File, string Code, string Package, HashSet<string> Defines, HashSet<string> Adds, HashSet<string> Uses, HashSet<string> Asks,
        IReadOnlyList<(string Path, bool All)> BringsIn)
    {
        private bool Needs(Seen other) => other.Defines.Overlaps(Uses) || other.Adds.Overlaps(Asks);

        /// <summary>Whether this file uses a name another defines, and can see it: in its own package, or brought in.</summary>
        public bool Reaches(Seen other)
        {
            var isBeside = Path.GetDirectoryName(File) == Path.GetDirectoryName(other.File);
            if (Package == other.Package && (isBeside || Package.Length > 0) && Needs(other)) return true;
            if (other.Package.Length > 0 && other.Defines.Any(name => Code.Contains($"{other.Package}.{name}", StringComparison.Ordinal))) return true;

            return BringsIn.Any(brought => brought.All
                ? brought.Path == other.Package && Needs(other)
                : other.Defines.Any(name => brought.Path == (other.Package.Length == 0 ? name : $"{other.Package}.{name}")));
        }
    }

    private static Seen Look(string file)
    {
        var code = Masked(TextOf(file));
        var names = Word().Matches(code);
        HashSet<string> Named(bool asked) => names.Where(each => each.Groups["asked"].Success == asked).Select(each => each.Groups["name"].Value).ToHashSet(StringComparer.Ordinal);

        return new Seen(file, code, Package().Match(code).Groups["name"].Value, NamesDefinedIn(code),
            AddedToAType().Matches(code).Select(each => each.Groups["name"].Value).ToHashSet(StringComparer.Ordinal), Named(asked: false), Named(asked: true),
            [.. Import().Matches(code).Select(import => (import.Groups["path"].Value, import.Groups["all"].Success))]);
    }

    /// <summary>
    /// The chosen file and the files around it that its code uses, and the files those use - nearest first. Of two that define the same
    /// name only the first is used: together they would not build, so they are parts of different programs.
    /// </summary>
    private static IReadOnlyList<string> Reached(string chosen)
    {
        var program = new List<Seen> { Look(chosen) };
        var folder = SourceFolder(chosen);
        var others = KotlinFilesUnder(folder, deeper: Path.GetFileName(folder).Equals("src", StringComparison.OrdinalIgnoreCase))
            .Where(file => !IsSame(file, chosen)).Select(Look)
            .Where(other => other.Package != program[0].Package || !other.Defines.Overlaps(program[0].Defines)).ToList();

        for (var next = 0; next < program.Count; next++)
        {
            foreach (var reached in others.Where(program[next].Reaches).ToList())
            {
                others.Remove(reached);
                if (!program.Any(held => held.Package == reached.Package && held.Defines.Overlaps(reached.Defines))) program.Add(reached);
            }
        }

        return [.. program.Select(seen => seen.File)];
    }

    /// <summary>The names code defines outside everything else, main left out: every file may have one.</summary>
    internal static HashSet<string> NamesDefinedIn(string maskedCode) =>
        Defined().Matches(maskedCode).Select(match => match.Groups["name"].Value).Where(name => name != "main").ToHashSet(StringComparer.Ordinal);

    private static IReadOnlyList<string> KotlinFilesUnder(string root, bool deeper = true)
    {
        var found = new List<string>();
        var waiting = new Queue<string>([root]);

        while (waiting.TryDequeue(out var folder) && found.Count < MostFiles)
        {
            try
            {
                found.AddRange(Directory.EnumerateFiles(folder, "*.kt").Where(IsKotlin).Take(MostFiles - found.Count));
                if (!deeper) break;

                foreach (var inner in Directory.EnumerateDirectories(folder))
                    if (!NotSource.Contains(Path.GetFileName(inner)) && !Path.GetFileName(inner).StartsWith('.')) waiting.Enqueue(inner);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
            }
        }

        return found;
    }

    private static bool IsSame(string one, string other) => one.Equals(other, StringComparison.OrdinalIgnoreCase);

    private static string Masked(string text) => string.Join("\n", CodeText.MaskAll(text.Replace("\r\n", "\n").Split('\n'), Syntax.Kotlin));

    private static string TextOf(string file)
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
