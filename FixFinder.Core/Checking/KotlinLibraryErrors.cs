using System.Text.RegularExpressions;
using FixFinder.Core.Execution;
using FixFinder.Core.Execution.Libraries;
using FixFinder.Core.Parsing;

namespace FixFinder.Core.Checking;

/// <summary>
/// The Kotlin compiler's errors that are there because a library is not on this computer, told apart from mistakes in the code and
/// said once for what they are - and javac's, for a Java file that uses the Kotlin of its own project.
/// </summary>
/// <remarks>
/// Kotlin says only that a name is unresolved: <c>unresolved reference 'kotlinx'</c> on the import, and then one more for each name the
/// library would have given. A name that could be one of those cannot be told from a misspelt one, so it is not called a mistake. What
/// has nothing to do with the library stays one: text where an Int goes, a bracket left open, a name brought in from nowhere.
/// </remarks>
public static partial class KotlinLibraryErrors
{
    [GeneratedRegex(@"^unresolved reference '(?<name>[^']+)'(?: on receiver of type '(?<type>\w+))?")]
    private static partial Regex Unresolved();

    /// <summary>What Kotlin says of code around a value whose type it could not find out.</summary>
    [GeneratedRegex(@"^(?:cannot infer type|type inference failed|method 'iterator\(\)' is ambiguous|not enough information to infer|'\w+' overrides nothing)")]
    private static partial Regex ForWantOfAType();

    [GeneratedRegex(@"^(?<before>\s*import\s+)(?<path>[\w`]+(?:\.[\w`]+)*)(?<all>\.\*)?(?:\s+as\s+(?<called>\w+))?")]
    private static partial Regex Import();

    [GeneratedRegex(@"\b(?:class|interface|object)\s+(?<name>\w+)")]
    private static partial Regex Declared();

    /// <summary>An import of a library that is not here: its package, and the one name it brings in - or null for all of them.</summary>
    private sealed record NotHere(string File, string Package, string? Name);

    public static LibraryErrors.Sorted Sort(IReadOnlyList<ParsedError> errors, string chosen)
    {
        if (errors.Count == 0) return new LibraryErrors.Sorted(errors, null, 0);

        var layout = KotlinProgram.Of(chosen);
        var own = OwnPackages(layout);
        var texts = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase);
        string[] TextOf(string file) => texts.TryGetValue(file, out var known) ? known : texts[file] = LinesOf(file);

        var imports = errors.Select(error => (Error: error, Missing: MissingFrom(error, own, chosen, TextOf))).Where(each => each.Missing is not null).ToList();
        if (imports.Count == 0) return new LibraryErrors.Sorted(errors, null, 0);

        var missing = imports.Select(each => each.Missing!).ToList();
        var typesBuiltOnThem = missing.Select(each => each.File).Distinct(StringComparer.OrdinalIgnoreCase)
            .SelectMany(file => TextOf(file).SelectMany(line => Declared().Matches(line).Select(type => type.Groups["name"].Value))).ToHashSet(StringComparer.Ordinal);

        var fromLibraries = errors.Where(error => imports.Any(each => each.Error == error) || CouldBeFrom(error, missing, typesBuiltOnThem, chosen, TextOf)).ToList();
        return new LibraryErrors.Sorted(errors.Except(fromLibraries).ToList(), Note(missing, layout, chosen, fromLibraries.Count), fromLibraries.Count);
    }

    /// <summary>The library an error says is not there, when it is one on an import - and not a misspelling of Kotlin's, Java's or the program's own.</summary>
    private static NotHere? MissingFrom(ParsedError error, IReadOnlySet<string> own, string chosen, Func<string, string[]> textOf)
    {
        if (!Unresolved().IsMatch(error.Message ?? "") || Place(error, chosen) is not { } at || LineAt(textOf(at.File), at.Line) is not { } line) return null;
        if (Import().Match(line) is not { Success: true } import) return null;

        var path = import.Groups["path"].Value.Replace("`", "", StringComparison.Ordinal);
        var all = import.Groups["all"].Success;
        var end = path.IndexOf('.', Math.Clamp(at.Column - 1 - import.Groups["path"].Index, 0, path.Length));
        var unknown = end < 0 ? path : path[..end];

        var steps = path.Split('.');
        var package = string.Join('.', steps.TakeWhile((step, index) => !char.IsUpper(step.FirstOrDefault()) && (all || index < steps.Length - 1)));
        if (package.Length == 0) return null;

        var name = all ? null : import.Groups["called"] is { Success: true } called ? called.Value : steps[^1];
        return LibraryErrors.LibraryOf(package) is not null || !IsKotlinsJavasOrItsOwn(unknown, own) ? new NotHere(at.File, package, name) : null;
    }

    private static bool IsKotlinsJavasOrItsOwn(string unknown, IReadOnlySet<string> own)
    {
        var first = unknown.Split('.')[0];
        if (first is "kotlin" or "java" or "jdk" or "sun" || LibraryErrors.Distance(first, "kotlin") == 1 && first != "kotlinx") return true;
        if (LibraryErrors.JavaxInTheJdk.Any(known => unknown == known || LibraryErrors.Distance(unknown, known) <= 2)) return true;

        var around = unknown.Contains('.') ? unknown[..unknown.LastIndexOf('.')] : "";
        return own.Contains(around) || own.Any(package => LibraryErrors.Distance(unknown, package) <= 2);
    }

    /// <summary>
    /// Whether an error may be there only because of the library: a name it would have brought in, something asked of a value whose type
    /// may be the library's, or a type Kotlin could not find out.
    /// </summary>
    private static bool CouldBeFrom(ParsedError error, IReadOnlyList<NotHere> missing, IReadOnlySet<string> typesBuiltOnThem, string chosen, Func<string, string[]> textOf)
    {
        var message = error.Message ?? "";
        if (ForWantOfAType().IsMatch(message)) return true;
        if (Unresolved().Match(message) is not { Success: true } unresolved) return false;
        if (unresolved.Groups["type"] is { Success: true } type) return typesBuiltOnThem.Contains(type.Value);
        if (Place(error, chosen) is not { } at) return false;

        var line = LineAt(textOf(at.File), at.Line) ?? "";
        if (Import().IsMatch(line)) return false;
        if (line[..Math.Clamp(at.Column - 1, 0, line.Length)].TrimEnd() is { } before && (before.EndsWith('.') || before.EndsWith("super", StringComparison.Ordinal))) return true;

        return missing.Any(each => each.File.Equals(at.File, StringComparison.OrdinalIgnoreCase) && (each.Name is null || each.Name == unresolved.Groups["name"].Value));
    }

    private static string Note(IReadOnlyList<NotHere> missing, KotlinProgram.Layout layout, string chosen, int errors)
    {
        var named = missing.Select(each => each.Package).Distinct(StringComparer.Ordinal).ToList();
        var packages = named.Where(package => !named.Any(wider => package.StartsWith(wider + ".", StringComparison.Ordinal))).ToList();
        var libraryNames = packages.Select(LibraryErrors.LibraryOf).OfType<string>().Distinct(StringComparer.Ordinal).ToList();
        var one = packages.Count == 1;

        var libraries = layout.Project is { } project ? JavaLibraries.ForFolder(project) : JavaLibraries.None;
        var comesFrom = libraryNames.Count > 0 ? $"a library - {LibraryErrors.And(libraryNames)}" : layout.Project is null ? "a library" : "a library, or from another project of its build";
        var where = layout.Project is null
            ? $"Axiom gives a Kotlin program the libraries its Gradle or Maven project names, and {Path.GetFileName(chosen)} is in none: such a project keeps its Kotlin in src/main/kotlin."
            : LibraryErrors.WhereLooked(libraries, one, "Kotlin");

        return $"{LibraryErrors.And(packages)} {(one ? "is" : "are")} not part of Kotlin, Java or this program: {(one ? "it comes" : "they come")} from {comesFrom}. {where} " +
               $"So the program could not be built, and {(errors == 1 ? "the 1 error" : $"the {errors} errors")} Kotlin gave that may be there only because of it {(errors == 1 ? "is not shown as a mistake" : "are not shown as mistakes")} " +
               "in the code. The code was still read for mistakes.";
    }

    /// <summary>
    /// The errors javac gives a Java file for the Kotlin of its own project: a class written in Kotlin, or the one Kotlin makes for a
    /// file of functions. Axiom builds the two together when it is given a Kotlin file, and the Java alone when given a Java one.
    /// </summary>
    public static (IReadOnlyList<ParsedError> Errors, string? Note) OfItsKotlin(IReadOnlyList<ParsedError> errors, string javaFile)
    {
        var root = ProgramLayout.JavaSourceRoot(javaFile);
        if (Path.GetDirectoryName(root) is not { } main || !Directory.Exists(Path.Combine(main, "kotlin")) || !Path.GetFileName(root).Equals("java", StringComparison.OrdinalIgnoreCase))
            return ([], null);

        var classes = KotlinProgram.ClassesUnder(Path.Combine(main, "kotlin"));
        var packages = classes.Select(each => each.Package).Where(package => package.Length > 0).ToHashSet(StringComparer.Ordinal);

        var used = new List<(ParsedError Error, string Name)>();
        foreach (var error in errors)
        {
            var message = error.Message ?? "";
            if (LibraryErrors.CannotFindSymbol().Match(message) is { Success: true } symbol && classes.Any(each => each.Name == symbol.Groups["name"].Value))
                used.Add((error, symbol.Groups["name"].Value));
            else if (LibraryErrors.PackageDoesNotExist().Match(message) is { Success: true } absent && packages.Contains(absent.Groups["package"].Value))
                used.Add((error, absent.Groups["package"].Value));
        }

        if (used.Count == 0) return ([], null);

        var names = used.Select(each => each.Name).Distinct(StringComparer.Ordinal).ToList();
        return ([.. used.Select(each => each.Error)],
            $"{LibraryErrors.And(names)} {(names.Count == 1 ? "is" : "are")} in the project's Kotlin, which {Path.GetFileName(javaFile)} was built without: Axiom builds a project's Java and Kotlin " +
            $"together when the file it is given is a Kotlin one. So {(used.Count == 1 ? "the error javac gave because of it is not shown as a mistake" : $"the {used.Count} errors javac gave because of it are not shown as mistakes")} " +
            "in the code.");
    }

    /// <summary>The packages the program's own files are in.</summary>
    private static HashSet<string> OwnPackages(KotlinProgram.Layout layout)
    {
        var packages = layout.Files.Select(KotlinProgram.PackageOf).Where(package => package.Length > 0).ToHashSet(StringComparer.Ordinal);
        if (layout.JavaFolder is { } java)
            packages.UnionWith(KotlinProgram.JavaFilesUnder(java).Select(file => Path.GetRelativePath(java, Path.GetDirectoryName(file)!)).Where(folder => folder != ".").Select(folder => folder.Replace(Path.DirectorySeparatorChar, '.')));
        return packages;
    }

    private static (string File, int Line, int Column)? Place(ParsedError error, string chosen) =>
        (error.CulpritFrame ?? error.Frames.FirstOrDefault()) is { File: { } file, Line: { } line, Column: { } column }
            ? (Path.IsPathRooted(file) ? Path.GetFullPath(file) : Path.GetFullPath(Path.Combine(Path.GetDirectoryName(Path.GetFullPath(chosen))!, file)), line, column) : null;

    private static string? LineAt(string[] lines, int number) => number >= 1 && number <= lines.Length ? lines[number - 1] : null;

    private static string[] LinesOf(string file)
    {
        try
        {
            return File.ReadAllLines(file);
        }
        catch (Exception problem) when (problem is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }
}
