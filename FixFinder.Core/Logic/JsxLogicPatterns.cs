using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using FixFinder.Core.Analysis.Frontends;
using FixFinder.Core.Checking;
using FixFinder.Core.Execution;
using FixFinder.Core.LocalFixes;

namespace FixFinder.Core.Logic;

/// <summary>
/// The mistakes in a .jsx or .tsx file's JSX that keep it from being turned into JavaScript: a closing tag that closes nothing
/// open, an element never closed, two elements side by side where one is allowed, a &gt; or } written in text, and a tag not
/// finished as JSX writes one - each found where TypeScript's compiler puts it, and said with its error.
/// </summary>
public static partial class JsxLogicPatterns
{
    private static readonly IReadOnlySet<string> JsxFiles = CodePattern.Files(".jsx", ".tsx");

    public static IReadOnlyList<ILogicPattern> All { get; } =
    [
        new WebPattern("jsx-closing-tag-mismatch", JsxFiles, (id, source) => Said(id, source, IsAboutAClosingTag), Severity.Error, Confidence.Certain),
        new WebPattern("jsx-element-not-closed", JsxFiles, (id, source) => Said(id, source, problem => problem.Code is "TS17008" or "TS17014"), Severity.Error, Confidence.Certain),
        new WebPattern("jsx-elements-side-by-side", JsxFiles, (id, source) => Said(id, source, problem => problem.Code == "TS2657"), Severity.Error, Confidence.Certain),
        new WebPattern("jsx-sign-in-text", JsxFiles, (id, source) => Said(id, source, problem => problem.Code is "TS1381" or "TS1382"), Severity.Error, Confidence.Certain),
        new WebPattern("jsx-tag-not-finished", JsxFiles, (id, source) => Said(id, source, IsAboutATagNotFinished), Severity.Error, Confidence.Certain),
    ];

    /// <summary>A closing tag that closes something else: </span> for a <div>, or </> for an element.</summary>
    private static bool IsAboutAClosingTag(JsxProblem problem) =>
        problem.Code is "TS17002" or "TS17015" || (problem.Code == "TS1003" && problem.Closing is not null);

    /// <summary>
    /// A tag JSX cannot finish reading: something neither an attribute nor its end, a value with neither quotes nor braces, a
    /// quote never closed, a / or </name with no > after it, or the file ending inside an opening tag.
    /// </summary>
    private static bool IsAboutATagNotFinished(JsxProblem problem) =>
        (problem.Code == "TS1003" && problem.Closing is null) || problem.Code is "TS1145" or "TS1002" or "TS1005";

    /// <summary>The elements HTML closes by themselves, and JSX does not: an &lt;img&gt; there needs its /&gt;.</summary>
    private static readonly HashSet<string> ClosedByThemselvesInHtml = new(StringComparer.Ordinal)
    {
        "area", "base", "br", "col", "embed", "hr", "img", "input", "link", "meta", "source", "track", "wbr",
    };

    private static readonly ConditionalWeakTable<SourceFile, JsxRead> ReadBefore = new();

    /// <summary>The file's JSX as read - once for each file, however many checks ask.</summary>
    public static JsxRead ReadOf(SourceFile source) =>
        ReadBefore.GetValue(source, file => JsxReader.Read(string.Join("\n", file.Lines), JsxReader.IsTsx(file.Path)));

    /// <summary>
    /// Whether the file has JSX in it - a .jsx or .tsx file, or JavaScript with a tag written in it to its end. TypeScript takes
    /// JSX only in a .tsx file: in a .ts one, the &lt;T&gt; of a generic function is no tag.
    /// </summary>
    public static bool HoldsJsx(SourceFile source) =>
        JsxReader.IsJsx(source.Path) || (!TypeScriptCheck.IsTypeScript(source.Path) && source.Lines.Any(line => line.Contains('<')) && ReadOf(source).HasATagWritten);

    private static IEnumerable<LogicFinding> Said(string id, SourceFile source, Func<JsxProblem, bool> isItsOwn) =>
        ReadOf(source).Problems.Where(isItsOwn).Select(problem => new LogicFinding(id, LineOf(problem, source), MessageOf(problem), null));

    /// <summary>
    /// The line a finding is on: the compiler's - but a fragment never closed is put on its &lt;&gt;, where TypeScript puts it in
    /// the space before, and one the compiler puts at the file's end on the tag it is about.
    /// </summary>
    private static int LineOf(JsxProblem problem, SourceFile source) =>
        problem.Code == "TS17014" && problem.Element is { } fragment ? fragment.Line
        : (problem.Found is null || problem.Code == "TS1002") && problem.Code is "TS1005" or "TS1002" or "TS1003" or "TS1145" && problem.Element is { } unfinished
            ? unfinished.Line
        : Math.Min(problem.Line, Math.Max(source.Lines.Count, 1));

    private static string Tag(JsxElement element) => element.IsFragment ? "<>" : $"<{element.Name}>";

    private static string Compiler(JsxProblem problem, string where) =>
        $"so the file cannot be turned into JavaScript as written: TypeScript's compiler reports error {problem.Code} {where}, \"{problem.Message}\"";

    private static string MessageOf(JsxProblem problem)
    {
        if (problem.NameEndingInDot is not null && problem.Element is null) return MessageWithoutElement(problem);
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
            "TS1003" when problem.Closing is not null =>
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
            "TS1003" when problem.NameEndingInDot is { } dotted =>
                $"`<{dotted}` on line {problem.Line} is a tag's name ending in `.` - a `.` in a tag's name is followed by the name of what it " +
                $"holds - and {FoundSaid(problem)} comes after it - {Compiler(problem, problem.Found is null ? "at the file's end" : "at it")}.",
            "TS1003" when problem.NoName =>
                $"A `<` on line {problem.Line}, in the text of {opened}, starts a tag - JSX reads every `<` in an element's text as one - and " +
                $"{FoundSaid(problem)} follows it where the tag's name must come - to show the sign itself, write `{{'<'}}` or `&lt;` - " +
                $"{Compiler(problem, problem.Found is null ? "at the file's end" : "at it")}.",
            "TS1003" =>
                $"`<{element.Name}` on line {element.Line} starts a JSX element{StartedHow(problem, element)}, and {FoundSaid(problem)} on line " +
                $"{problem.Line} is neither one of its attributes nor the `>` or `/>` that ends its tag{LessThanHint(problem, element)} - " +
                $"{Compiler(problem, "at it")}.",
            "TS1145" =>
                $"`{problem.Attribute}=` on line {problem.Line}, in `<{element.Name}>` from line {element.Line}, is given {FoundSaid(problem)}, and JSX " +
                $"takes an attribute's value only in quotes, `{problem.Attribute}=\"...\"`, in braces, `{problem.Attribute}={{...}}`, or as an " +
                $"element - {Compiler(problem, problem.Found is null ? "at the file's end" : "at it")}.",
            "TS1002" =>
                $"The `{problem.Found}` that starts `{problem.Attribute}`'s value, in `<{element.Name}>` on line {element.Line}, is never " +
                $"matched by another before the file ends - {Compiler(problem, "at the file's end")}.",
            "TS1005" when problem.Closing is { } closingTag =>
                $"`{closingTag}` on line {problem.ClosingLine} is not ended by `>`: {FoundSaid(problem)} comes after it - " +
                $"{Compiler(problem, problem.Found is null ? "at the file's end" : "at it")}.",
            "TS1005" when problem.Message == "'>' expected." =>
                $"The `/` in `<{element.Name}` on line {element.Line} is not followed by `>`: a tag that closes itself ends `/>`, and " +
                $"{FoundSaid(problem)} comes after it - {Compiler(problem, problem.Found is null ? "at the file's end" : "at it")}.",
            "TS1005" =>
                $"`<{element.Name}` on line {element.Line} starts a JSX element{StartedHow(problem, element)}, and the file ends inside its opening " +
                $"tag, before the `>` or `/>` that ends it{LessThanHint(problem, element)} - {Compiler(problem, "at the file's end")}.",
            _ => $"{problem.Message} ({problem.Code}, line {problem.Line})",
        };
    }

    /// <summary>A tag's name ending in a dot at a JSX expression's start, with no element around it.</summary>
    private static string MessageWithoutElement(JsxProblem problem) =>
        $"`<{problem.NameEndingInDot}` on line {problem.Line} is a tag's name ending in `.` - a `.` in a tag's name is followed by the name of " +
        $"what it holds - and {FoundSaid(problem)} comes after it - {Compiler(problem, problem.Found is null ? "at the file's end" : "at it")}.";

    /// <summary>What was written where JSX takes something else, said for a sentence: `)`, or the file's end.</summary>
    private static string FoundSaid(JsxProblem problem) => problem.Found switch
    {
        null => "the file's end",
        '`' => "a backtick",
        var character => $"`{character}`",
    };

    /// <summary>How a &lt; came to start an element: in an element's text, or where a value can be.</summary>
    private static string StartedHow(JsxProblem problem, JsxElement element) =>
        element.WrittenInText ? " - JSX reads every `<` in an element's text as a tag's" : " - a `<` straight before a name, where a value can be, starts one";

    /// <summary>What the &lt; may have been meant as: the sign itself, in an element's text, or less than or equal written =&lt;.</summary>
    private static string LessThanHint(JsxProblem problem, JsxElement element) =>
        element.WrittenInText && SpaceAfterLessThan(element) ? " - to show the sign itself, write `{'<'}` or `&lt;`"
        : problem.LessThanAfterEquals ? " - if less than or equal was meant, it is written `<=`"
        : "";

    /// <summary>Whether space is written between the element's &lt; and its name - &lt; b - as a sign in text is, and a tag seldom.</summary>
    private static bool SpaceAfterLessThan(JsxElement element) => element.NameLine != element.Line || element.NameColumn != element.Column + 1;

    private static string SelfClosingHint(JsxElement element) =>
        ClosedByThemselvesInHtml.Contains(element.Name)
            ? $" - HTML closes a <{element.Name}> by itself, and JSX does not: write it `<{element.Name} ... />`"
            : "";

    /// <summary>
    /// Why JavaScript's checks read none of a JSX file, said for the report - none when they read it: a mistake in its JSX, or
    /// JSX Axiom's reader could not read, from its line.
    /// </summary>
    public static string? WhyJavaScriptNotRead(SourceFile source)
    {
        var read = ReadOf(source);
        if (read.AsJavaScript is not null) return null;
        var name = Path.GetFileName(source.Path);
        if (read.Problems.FirstOrDefault() is { } problem)
            return $"JavaScript's checks, in {name}: its JSX has a mistake on line {LineOf(problem, source)} that stops it being turned into " +
                   "JavaScript, so they read none of it - they do once that is mended.";
        return read.NotReadFrom is { } line
            ? $"The JSX in {name} from line {line}: Axiom's reader could not read it there, so what is wrong from there was not looked for, " +
              "and JavaScript's checks read none of the file - TypeScript's compiler, tsc, reports a mistake there."
            : null;
    }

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
