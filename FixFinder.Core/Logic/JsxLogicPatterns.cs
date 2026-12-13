using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using FixFinder.Core.Analysis.Frontends;
using FixFinder.Core.Checking;
using FixFinder.Core.LocalFixes;

namespace FixFinder.Core.Logic;

/// <summary>
/// The mistakes in a .jsx or .tsx file's JSX that keep it from being turned into JavaScript: a closing tag that closes nothing
/// open, an element never closed, two elements side by side where one is allowed, and a &gt; or } written in text - each
/// found where TypeScript's compiler puts it, and said with its error.
/// </summary>
public static partial class JsxLogicPatterns
{
    private static readonly IReadOnlySet<string> JsxFiles = CodePattern.Files(".jsx", ".tsx");

    public static IReadOnlyList<ILogicPattern> All { get; } =
    [
        new WebPattern("jsx-closing-tag-mismatch", JsxFiles, (id, source) => Said(id, source, "TS17002", "TS17015", "TS1003"), Severity.Error, Confidence.Certain),
        new WebPattern("jsx-element-not-closed", JsxFiles, (id, source) => Said(id, source, "TS17008", "TS17014"), Severity.Error, Confidence.Certain),
        new WebPattern("jsx-elements-side-by-side", JsxFiles, (id, source) => Said(id, source, "TS2657"), Severity.Error, Confidence.Certain),
        new WebPattern("jsx-sign-in-text", JsxFiles, (id, source) => Said(id, source, "TS1381", "TS1382"), Severity.Error, Confidence.Certain),
    ];

    /// <summary>The elements HTML closes by themselves, and JSX does not: an &lt;img&gt; there needs its /&gt;.</summary>
    private static readonly HashSet<string> ClosedByThemselvesInHtml = new(StringComparer.Ordinal)
    {
        "area", "base", "br", "col", "embed", "hr", "img", "input", "link", "meta", "source", "track", "wbr",
    };

    private static readonly ConditionalWeakTable<SourceFile, JsxRead> ReadBefore = new();

    /// <summary>The file's JSX as read - once for each file, however many checks ask.</summary>
    public static JsxRead ReadOf(SourceFile source) =>
        ReadBefore.GetValue(source, file => JsxReader.Read(string.Join("\n", file.Lines), JsxReader.IsTsx(file.Path)));

    private static IEnumerable<LogicFinding> Said(string id, SourceFile source, params string[] codes) =>
        ReadOf(source).Problems.Where(problem => codes.Contains(problem.Code)).Select(problem => new LogicFinding(id, LineOf(problem), MessageOf(problem), null));

    /// <summary>The line a finding is on: the compiler's, but a fragment never closed is put on its &lt;&gt; - TypeScript puts it in the space before.</summary>
    private static int LineOf(JsxProblem problem) => problem.Code == "TS17014" && problem.Element is { } fragment ? fragment.Line : problem.Line;

    private static string Tag(JsxElement element) => element.IsFragment ? "<>" : $"<{element.Name}>";

    private static string Compiler(JsxProblem problem, string where) =>
        $"so the file cannot be turned into JavaScript as written: TypeScript's compiler reports error {problem.Code} {where}, \"{problem.Message}\"";

    private static string MessageOf(JsxProblem problem)
    {
        var element = problem.Element!;
        var opened = $"`{Tag(element)}`, from line {element.Line}";
        return problem.Code switch
        {
            "TS17002" =>
                $"`{problem.Closing}` on line {problem.ClosingLine} does not close the element open there, {opened} - JSX closes an element only with a " +
                $"tag of its own name, `</{element.Name}>` - {Compiler(problem, "at it")}.",
            "TS17015" =>
                $"`{problem.Closing}` on line {problem.ClosingLine} is where the fragment {opened} is closed, and only `</>` closes a fragment - " +
                $"{Compiler(problem, "at it")}.",
            "TS1003" =>
                $"`</>` on line {problem.ClosingLine} closes {opened}, which only `</{element.Name}>` closes - `</>` closes a fragment, `<>` - " +
                $"{Compiler(problem, "at its >")}.",
            "TS17008" when problem.Closing is { } parentsTag =>
                $"`{Tag(element)}` on line {element.Line} is never closed: the `{parentsTag}` on line {problem.ClosingLine} closes the element around " +
                $"it{SelfClosingHint(element)} - {Compiler(problem, "at its name")}.",
            "TS17008" =>
                $"`{Tag(element)}` on line {element.Line} is never closed: the file ends first{SelfClosingHint(element)} - {Compiler(problem, "at its name")}.",
            "TS17014" =>
                $"The fragment `<>` on line {element.Line} is never closed: the file ends first - {Compiler(problem, "in the space just before it")}.",
            "TS2657" when problem.Beside is { } beside =>
                $"`{Tag(element)}` on line {element.Line} and `{Tag(beside)}` on line {beside.Line} are written side by side where JSX takes one " +
                $"element - put them inside one, a fragment `<>...</>` if nothing else - {Compiler(problem, "at the first")}.",
            "TS1381" or "TS1382" =>
                $"The `{problem.Sign}` on line {problem.Line}, in the text of {opened}, is not allowed in JSX text - write it " +
                $"{(problem.Sign == '>' ? "{'>'} or &gt;" : "{'}'} or &rbrace;")} - {Compiler(problem, "at it")}.",
            _ => $"{problem.Message} ({problem.Code}, line {problem.Line})",
        };
    }

    private static string SelfClosingHint(JsxElement element) =>
        ClosedByThemselvesInHtml.Contains(element.Name)
            ? $" - HTML closes a <{element.Name}> by itself, and JSX does not: write it `<{element.Name} ... />`"
            : "";

    // ---- the JavaScript checks, reading a JSX file ----

    /// <summary>
    /// The file as the JavaScript checks read it: the JavaScript its JSX is written as, every line and column where it was, under
    /// a name ending .js - or .ts, for a .tsx file, whose types the TypeScript checks then take out - that no file on the computer
    /// has; null when the JSX has a problem or could not be read, and the JavaScript checks read nothing.
    /// </summary>
    public static SourceFile? AsJavaScript(SourceFile source)
    {
        if (ReadOf(source).AsJavaScript is not { } javaScript) return null;
        return new SourceFile
        {
            Path = source.Path + (JsxReader.IsTsx(source.Path) ? ".ts" : ".js"),
            Lines = javaScript.Split('\n'),
            LineEnding = source.LineEnding,
            EndsWithNewline = source.EndsWithNewline,
            HasByteOrderMark = source.HasByteOrderMark,
        };
    }

    /// <summary>
    /// A JavaScript check's finding in a JSX file, as said of the file as written: its change made to the file itself - and
    /// none when it would touch a line with JSX on it or bring in one, as the change was made to the JavaScript - and null for
    /// a finding on a JSX line whose quoted code is not in the file as written.
    /// </summary>
    public static LogicFinding? AsWritten(LogicFinding finding, SourceFile source)
    {
        var read = ReadOf(source);
        if (read.LinesWithJsx.Contains(finding.Line) && Quoted().Matches(finding.Message).Any(quote => !Written(source, quote.Groups["code"].Value)))
            return null;

        if (finding.Fix is not { } fix) return finding;
        var touched = Enumerable.Range(fix.StartLine, Math.Max(fix.RemoveCount, 0));
        var javaScriptLines = read.AsJavaScript?.Split('\n') ?? [];
        var jsxLinesAsJavaScript = read.LinesWithJsx.Where(line => line <= javaScriptLines.Length)
            .Select(line => javaScriptLines[line - 1].Trim()).Where(text => text.Length > 0).ToHashSet(StringComparer.Ordinal);
        var keepsJsx = touched.Any(read.LinesWithJsx.Contains) || fix.NewLines.Any(line => jsxLinesAsJavaScript.Contains(line.Trim()));
        return finding with { Fix = keepsJsx ? null : fix with { File = source.Path } };
    }

    private static bool Written(SourceFile source, string code) => source.Lines.Any(line => line.Contains(code, StringComparison.Ordinal));

    [GeneratedRegex("`(?<code>[^`]+)`")]
    private static partial Regex Quoted();
}
