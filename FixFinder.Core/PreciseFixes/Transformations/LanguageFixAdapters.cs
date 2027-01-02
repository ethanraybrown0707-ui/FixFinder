using FixFinder.Core.LocalFixes;
using FixFinder.Core.PreciseFixes.Context;
using FixFinder.Core.PreciseFixes.Generation;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace FixFinder.Core.PreciseFixes.Transformations;

/// <summary>What reading the code in-process, before and after a change, showed: how many syntax errors each had.</summary>
public sealed record ParseOutcome(int ErrorsBefore, int ErrorsAfter, string? FirstNewError)
{
    public bool ReadsAsWellAsBefore => ErrorsAfter <= ErrorsBefore;
}

/// <summary>
/// What a language needs of a change before it is made exact: whether the change suits the way the language is written -
/// Python's indentation is its blocks - how the patch is made, and, for a language Axiom can read in-process, whether the
/// code still reads with the change made.
/// </summary>
public interface ILanguageFixAdapter
{
    /// <summary>The language, or languages, it is for: "Python", "C#", "brace languages", "any language".</summary>
    string Language { get; }

    bool Handles(string file);

    /// <summary>Why the change does not suit the language as the file writes it; null when it does.</summary>
    string? Refuses(RepairCandidate candidate, FixContext context);

    bool CanApply(RepairCandidate candidate, FixContext context) => Refuses(candidate, context) is null;

    SourcePatch? CreatePatch(RepairCandidate candidate, FixContext context);

    /// <summary>Reads the file's text before and after a change in-process; null for a language this cannot read that way.</summary>
    ParseOutcome? Parse(string before, string after) => null;
}

/// <summary>The adapters, the most particular first: the one for a file is the first that handles it.</summary>
public static class LanguageFixAdapters
{
    public static IReadOnlyList<ILanguageFixAdapter> All { get; } =
    [
        new PythonFixAdapter(),
        new CSharpFixAdapter(),
        new BraceFixAdapter(),
        new AnyLanguageFixAdapter(),
    ];

    public static ILanguageFixAdapter For(string file) => All.First(adapter => adapter.Handles(file));

    /// <summary>
    /// The candidate made exact by the adapter of its file: its patch, or why the adapter refused it - every file it changes
    /// read as it is now, each change kept to the file's own line endings, byte order mark and last line ending.
    /// </summary>
    public static RepairCandidate MadeExact(RepairCandidate candidate, FixContext context)
    {
        var adapter = For(candidate.Main.File);
        if (adapter.Refuses(candidate, context) is { } refused) return candidate with { NotMadeExact = refused };
        return adapter.CreatePatch(candidate, context) is { } patch
            ? candidate with { Patch = patch }
            : candidate with { NotMadeExact = "its change does not fit the file as it is" };
    }

    /// <summary>
    /// The patch for every change of a candidate, each file read as it is now - the finding's own from the context, which is
    /// the file as it was checked.
    /// </summary>
    internal static SourcePatch? PatchOf(RepairCandidate candidate, FixContext context, string howRead)
    {
        var fixes = new List<(LocalFix, SourceFile)>();
        foreach (var change in candidate.Changes)
        {
            var source = string.Equals(Path.GetFullPath(change.File), context.Source.Path, StringComparison.OrdinalIgnoreCase)
                ? context.Source
                : SourceFile.Read(change.File);
            if (source is null) return null;
            fixes.Add((change, source));
        }

        return SourceEdits.PatchOf(fixes, howRead);
    }
}

/// <summary>
/// Python: its blocks are its indentation, so every line a change writes must indent with what the file indents with - a
/// tab where its lines start with tabs, spaces where they start with spaces - since Python 3 refuses the two mixed.
/// </summary>
public sealed class PythonFixAdapter : ILanguageFixAdapter
{
    public string Language => "Python";

    public bool Handles(string file) => Path.GetExtension(file).ToLowerInvariant() is ".py" or ".pyw";

    public string? Refuses(RepairCandidate candidate, FixContext context)
    {
        foreach (var change in candidate.Changes)
        {
            var preservation = string.Equals(Path.GetFullPath(change.File), context.Source.Path, StringComparison.OrdinalIgnoreCase)
                ? context.Preservation
                : SourceFile.Read(change.File) is { } other ? SourcePreservation.Of(other, null) : null;
            if (preservation is null) continue;

            foreach (var written in change.NewLines)
            {
                var indent = CodeText.Indentation(written);
                if (indent.Length == 0) continue;
                if (indent.Contains('\t') && indent.Contains(' '))
                    return $"a line it writes mixes tabs and spaces in its indentation, which Python 3 refuses: `{written.Trim()}`";
                if (preservation.IndentsWithTabs != indent.StartsWith('\t') && FileIsIndented(change.File, context))
                    return $"a line it writes indents with {(indent.StartsWith('\t') ? "tabs" : "spaces")} where the file indents with " +
                           $"{(preservation.IndentsWithTabs ? "tabs" : "spaces")}, which Python 3 can refuse: `{written.Trim()}`";
            }
        }

        return null;
    }

    public SourcePatch? CreatePatch(RepairCandidate candidate, FixContext context) =>
        LanguageFixAdapters.PatchOf(candidate, context, "reading Python's lines and indentation");

    private static bool FileIsIndented(string file, FixContext context) =>
        (string.Equals(Path.GetFullPath(file), context.Source.Path, StringComparison.OrdinalIgnoreCase) ? context.Source : SourceFile.Read(file))?
        .Lines.Any(line => CodeText.Indentation(line).Length > 0) == true;
}

/// <summary>
/// C#: Roslyn - the compiler Axiom builds C# with - reads the file in-process before and after the change, so a change
/// after which the file has more syntax errors than before is seen without building anything.
/// </summary>
public sealed class CSharpFixAdapter : ILanguageFixAdapter
{
    public string Language => "C#";

    public bool Handles(string file) => Path.GetExtension(file).Equals(".cs", StringComparison.OrdinalIgnoreCase);

    public string? Refuses(RepairCandidate candidate, FixContext context) => null;

    public SourcePatch? CreatePatch(RepairCandidate candidate, FixContext context) =>
        LanguageFixAdapters.PatchOf(candidate, context, "reading C# lines, checked with Roslyn's parser");

    public ParseOutcome? Parse(string before, string after)
    {
        static IReadOnlyList<Diagnostic> Errors(string text) =>
            [.. CSharpSyntaxTree.ParseText(text).GetDiagnostics().Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error)];

        var errorsBefore = Errors(before);
        var errorsAfter = Errors(after);
        var said = errorsBefore.Select(error => error.GetMessage()).ToHashSet(StringComparer.Ordinal);
        var firstNew = errorsAfter.FirstOrDefault(error => !said.Contains(error.GetMessage()));
        return new ParseOutcome(errorsBefore.Count, errorsAfter.Count,
            firstNew is null ? null : $"{firstNew.Id} on line {firstNew.Location.GetLineSpan().StartLinePosition.Line + 1}: {firstNew.GetMessage()}");
    }
}

/// <summary>The languages whose blocks are braces - C, C++, Java, JavaScript, TypeScript, Go, Rust and the rest: their spacing is not their meaning.</summary>
public sealed class BraceFixAdapter : ILanguageFixAdapter
{
    private static readonly HashSet<string> Extensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".c", ".h", ".cpp", ".cc", ".cxx", ".hpp", ".java", ".js", ".mjs", ".cjs", ".ts", ".mts", ".cts", ".go", ".rs", ".dart", ".scala", ".php", ".kt", ".swift",
    };

    public string Language => "brace languages";

    public bool Handles(string file) => Extensions.Contains(Path.GetExtension(file));

    public string? Refuses(RepairCandidate candidate, FixContext context) => null;

    public SourcePatch? CreatePatch(RepairCandidate candidate, FixContext context) =>
        LanguageFixAdapters.PatchOf(candidate, context, "reading the language's lines");
}

/// <summary>Every other language: the change is made as written, kept to the file's own line endings.</summary>
public sealed class AnyLanguageFixAdapter : ILanguageFixAdapter
{
    public string Language => "any language";

    public bool Handles(string file) => true;

    public string? Refuses(RepairCandidate candidate, FixContext context) => null;

    public SourcePatch? CreatePatch(RepairCandidate candidate, FixContext context) =>
        LanguageFixAdapters.PatchOf(candidate, context, "reading the file's lines");
}
