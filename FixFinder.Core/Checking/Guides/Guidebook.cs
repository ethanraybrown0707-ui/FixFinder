using FixFinder.Core.Parsing;

namespace FixFinder.Core.Checking.Guides;

/// <summary>Finds the guide for a mistake: by the rule that fixed it, then by the error, then by the kind of mistake.</summary>
public static class Guidebook
{
    /// <param name="isWarning">Whether what was found is a compiler's warning, which - with no guide of its own - is explained as a warning, not as the kind it is filed under.</param>
    public static MistakeGuide For(string file, FindingKind kind, string? ruleId = null, ParsedError? error = null, bool isWarning = false)
    {
        var table = TableFor(file);

        if (ruleId is { Length: > 0 })
        {
            var byRule = table.Concat(LogicGuides.For(LanguageName(file))).FirstOrDefault(entry => entry.RuleIds.Contains(ruleId, StringComparer.Ordinal));
            if (byRule is not null) return byRule.Guide;
        }

        if (error is not null && table.FirstOrDefault(entry => entry.Describes(error)) is { } byError) return byError.Guide;

        return isWarning ? GeneralGuides.ForWarning(LanguageName(file)) : GeneralGuides.For(LanguageName(file), kind);
    }

    public static bool HasRule(string ruleId) =>
        AllTables.Any(table => table.Any(entry => entry.RuleIds.Contains(ruleId, StringComparer.Ordinal)));

    /// <summary>Every guide FixFinder has, for checks that hold of all of them rather than of one.</summary>
    public static IEnumerable<MistakeGuide> Every() => AllTables.SelectMany(table => table).Select(entry => entry.Guide);

    /// <summary>
    /// Every table a guide can be found in - each language's own, with the analyses' guides for that language, which are
    /// looked up alongside it and belong in "every" as much as the rest.
    /// </summary>
    internal static IEnumerable<IReadOnlyList<GuideEntry>> AllTables =>
    [
        PythonGuides.All, JavaTable, CSharpTable, NativeTable, JavaScriptTable, GoTable, ScalaGuides.All, KotlinTable, SwiftTable, OCamlGuides.All, RustTable, RubyGuides.All, PhpTable, LuaGuides.All, BashTable, SqlGuides.All, PerlGuides.All, DartGuides.All, FortranGuides.All, PowerShellTable, ElixirGuides.All, ErlangGuides.All, FSharpGuides.All, TypeScriptGuides.All, LogicGuides.All, AnyLanguageAnalysisGuides.All,
    ];

    private static readonly IReadOnlyList<GuideEntry> JavaTable = [.. JavaGuides.All, .. AnalysisGuides.Java];
    private static readonly IReadOnlyList<GuideEntry> CSharpTable = [.. CSharpGuides.All, .. AnalysisGuides.CSharp];
    private static readonly IReadOnlyList<GuideEntry> NativeTable = [.. NativeGuides.All, .. AnalysisGuides.Native];
    private static readonly IReadOnlyList<GuideEntry> JavaScriptTable = [.. JavaScriptGuides.All, .. AnalysisGuides.JavaScript];
    private static readonly IReadOnlyList<GuideEntry> GoTable = [.. GoGuides.All, .. AnalysisGuides.Go];
    private static readonly IReadOnlyList<GuideEntry> KotlinTable = [.. KotlinFormGuides.All, .. KotlinGuides.All, .. KotlinAnalysisGuides.All];
    private static readonly IReadOnlyList<GuideEntry> SwiftTable = [.. SwiftGuides.All, .. SwiftAnalysisGuides.All];
    private static readonly IReadOnlyList<GuideEntry> RustTable = [.. RustGuides.All, .. RustAnalysisGuides.All];
    private static readonly IReadOnlyList<GuideEntry> PhpTable = [.. PhpGuides.All, .. PhpAnalysisGuides.All];
    private static readonly IReadOnlyList<GuideEntry> BashTable = [.. BashGuides.All, .. BashAnalysisGuides.All];
    private static readonly IReadOnlyList<GuideEntry> PowerShellTable = [.. PowerShellGuides.All, .. PowerShellAnalysisGuides.All];

    /// <summary>TypeScript's own messages first, then JavaScript's - what a TypeScript program is once its types are stripped.</summary>
    private static readonly IReadOnlyList<GuideEntry> TypeScriptTable = [.. TypeScriptGuides.All, .. JavaScriptGuides.All, .. AnalysisGuides.JavaScript];

    private static IReadOnlyList<GuideEntry> TableFor(string file) => Path.GetExtension(file).ToLowerInvariant() switch
    {
        ".py" or ".pyw" => PythonGuides.All,
        ".java" => JavaTable,
        ".cs" => CSharpTable,
        ".c" or ".h" or ".cpp" or ".cc" or ".cxx" or ".c++" or ".hpp" or ".hh" or ".hxx" => NativeTable,
        ".js" or ".mjs" or ".cjs" or ".jsx" => JavaScriptTable,
        ".go" => GoTable,
        ".scala" or ".sc" => ScalaGuides.All,
        ".kt" => KotlinTable,
        ".swift" => SwiftTable,
        ".ml" or ".mli" => OCamlGuides.All,
        ".rs" => RustTable,
        ".rb" => RubyGuides.All,
        ".php" => PhpTable,
        ".lua" => LuaGuides.All,
        ".sh" or ".bash" => BashTable,
        ".sql" => SqlGuides.All,
        ".pl" or ".pm" => PerlGuides.All,
        ".dart" => DartGuides.All,
        ".f90" or ".f95" or ".f03" or ".f08" => FortranGuides.All,
        ".ps1" or ".psm1" => PowerShellTable,
        ".exs" or ".ex" => ElixirGuides.All,
        ".erl" => ErlangGuides.All,
        ".fsx" => FSharpGuides.All,
        ".ts" or ".mts" or ".cts" or ".tsx" => TypeScriptTable,
        _ => [],
    };

    public static string LanguageName(string file) => Path.GetExtension(file).ToLowerInvariant() switch
    {
        ".py" or ".pyw" => "Python",
        ".java" => "Java",
        ".cs" => "C#",
        ".c" or ".h" => "C",
        ".cpp" or ".cc" or ".cxx" or ".c++" or ".hpp" or ".hh" or ".hxx" => "C++",
        ".js" or ".mjs" or ".cjs" or ".jsx" => "JavaScript",
        ".go" => "Go",
        ".scala" or ".sc" => "Scala",
        ".kt" => "Kotlin",
        ".swift" => "Swift",
        ".ml" or ".mli" => "OCaml",
        ".rs" => "Rust",
        ".rb" => "Ruby",
        ".php" => "PHP",
        ".lua" => "Lua",
        ".sh" or ".bash" => "Bash",
        ".sql" => "SQL",
        ".pl" or ".pm" => "Perl",
        ".dart" => "Dart",
        ".f90" or ".f95" or ".f03" or ".f08" => "Fortran",
        ".ps1" or ".psm1" => "PowerShell",
        ".exs" or ".ex" => "Elixir",
        ".erl" => "Erlang",
        ".fsx" => "F#",
        ".ts" or ".mts" or ".cts" or ".tsx" => "TypeScript",
        ".html" or ".htm" => "HTML",
        ".css" => "CSS",
        ".scss" => "SCSS",
        ".vue" => "Vue",
        _ => "the program",
    };
}
