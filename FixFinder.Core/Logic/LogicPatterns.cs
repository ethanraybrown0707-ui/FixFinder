using FixFinder.Core.Checking;
using FixFinder.Core.Execution;
using FixFinder.Core.LocalFixes;
using FixFinder.Core.Parsing;

namespace FixFinder.Core.Logic;

/// <summary>A logic mistake read straight from the code, with the change that corrects it.</summary>
public sealed record LogicFinding(string PatternId, int Line, string Message, LocalFix? Fix)
{
    public Severity Severity { get; init; } = Severity.Warning;
    public Confidence Confidence { get; init; } = Confidence.Likely;
    public FindingKind Kind { get; init; } = FindingKind.Logic;

    /// <summary>
    /// The names the finding is true of only because no other line of the file gives them anything - a set the file never adds
    /// to, and the functions handed it. A part of a file cannot show that: its finding is said only once the file's other
    /// lines have been looked through for them. A name written "def append" counts only where a line makes a function of it.
    /// None for a finding that its own lines show.
    /// </summary>
    public IReadOnlyList<string> NamedOnNoOtherLine { get; init; } = [];
}

/// <summary>
/// What the logic checks of a file's language found in it, how many of them read it, and the ids of those that gave up
/// reading it - which looked for nothing there.
/// </summary>
/// <param name="NotRead">
/// Why some of the language's checks read none of the file - a JSX file whose JSX could not be turned into JavaScript, or
/// TypeScript Node.js could not take the types out of, which JavaScript's checks then read none of, and are not counted as reading.
/// </param>
public sealed record LogicScan(IReadOnlyList<LogicFinding> Findings, int ChecksRun, IReadOnlyList<string> GaveUp, string? NotRead = null)
{
    /// <summary>The checks of a large file still going when their time ran out, so what they would have found is not in the scan.</summary>
    public IReadOnlyList<string> OutOfTime { get; init; } = [];

    /// <summary>Whether the file was large, so its checks ran several at a time, each with a time of its own.</summary>
    public bool Large { get; init; }
}

/// <summary>A shape of code that is a logic mistake wherever it appears, whatever the program was for.</summary>
public interface ILogicPattern
{
    string Id { get; }

    IReadOnlySet<string> Extensions { get; }

    IEnumerable<LogicFinding> Find(SourceFile source);
}

/// <summary>Logic mistakes that can be recognised without knowing what the program was meant to do.</summary>
public static class LogicPatterns
{
    public static IReadOnlyList<ILogicPattern> All { get; } =
    [
        .. PythonLogicPatterns.All,
        .. PythonReviewPatterns.All,
        .. CLikeLogicPatterns.All,
        .. CLikeReviewPatterns.All,
        .. ManagedReviewPatterns.All,
        .. ScalaLogicPatterns.All,
        .. KotlinLogicPatterns.All,
        .. SwiftLogicPatterns.All,
        .. OCamlLogicPatterns.All,
        .. GoLogicPatterns.All,
        .. DecimalAndSearchPatterns.All,
        .. RunningBestPatterns.All,
        .. ResetInLoopPatterns.All,
        .. MirrorIndexPatterns.All,
        .. ResultDroppedPatterns.All,
        .. CopyPastePatterns.All,
        .. WrongValuePatterns.All,
        .. BinarySearchPatterns.All,
        .. WrongCollectionPatterns.All,
        .. LoopNeverAdvancesPatterns.All,
        .. SwapPatterns.All,
        .. RecursionPatterns.All,
        .. VisitedPatterns.All,
        .. SortingPatterns.All,
        .. ShortestPathPatterns.All,
        .. AlignmentPatterns.All,
        .. ExactFitPatterns.All,
        .. EmptyListPatterns.All,
        .. BestOverwrittenPatterns.All,
        .. OverwrittenPatterns.All,
        .. OneNumberComparisonPatterns.All,
        .. ReturnInLoopPatterns.All,
        .. BuiltNeverReadPatterns.All,
        .. ParameterIgnoredPatterns.All,
        .. FlagNeverSetPatterns.All,
        .. CountOutOfStepPatterns.All,
        .. SortedSearchPatterns.All,
        .. NotFoundAsPositionPatterns.All,
        .. EmptyQueuePatterns.All,
        .. ReversalPatterns.All,
        .. TwoStepPatterns.All,
        .. SelectionPatterns.All,
        .. SubListSumPatterns.All,
        .. AnyInsteadOfAllPatterns.All,
        .. XorInsteadOfAndPatterns.All,
        .. EuclidPatterns.All,
        .. BracketsLeftOpenPatterns.All,
        .. DigitsBackwardsPatterns.All,
        .. OperandsBackwardsPatterns.All,
        .. LoopOneShortPatterns.All,
        .. LastFactorPatterns.All,
        .. EmptyChoicePatterns.All,
        .. LeafFlattenedAgainPatterns.All,
        .. SubsetsWithoutFirstPatterns.All,
        .. RootGuessPatterns.All,
        .. CaretAsPowerPatterns.All,
        .. RootPowerPatterns.All,
        .. InputPatterns.All,
        .. LoopCopyPatterns.All,
        .. ResultKeptPatterns.All,
        .. FormatCodePatterns.All,
        .. PercentDividedFirstPatterns.All,
        .. CompareToPatterns.All,
        .. ArrayEqualityPatterns.All,
        .. OctalLiteralPatterns.All,
        .. NumbersJoinedAsTextPatterns.All,
        .. TextHolePatterns.All,
        .. TypeNamePatterns.All,
        .. NaNComparisonPatterns.All,
        .. HiddenOuterVariablePatterns.All,
        .. CppOutputPatterns.All,
        .. LazyMapPatterns.All,
        .. SharedListPatterns.All,
        .. RoundingPatterns.All,
        .. SpreadArgumentPatterns.All,
        .. SharedRowPatterns.All,
        .. ConstantOverflowPatterns.All,
        .. StepOverEndPatterns.All,
        .. RandomPositionPatterns.All,
        .. RegexArgumentPatterns.All,
        .. RustLogicPatterns.All,
        .. RubyLogicPatterns.All,
        .. PhpLogicPatterns.All,
        .. LuaLogicPatterns.All,
        .. BashLogicPatterns.All,
        .. SqlLogicPatterns.All,
        .. PerlLogicPatterns.All,
        .. DartLogicPatterns.All,
        .. FortranLogicPatterns.All,
        .. PowerShellLogicPatterns.All,
        .. ElixirLogicPatterns.All,
        .. ErlangLogicPatterns.All,
        .. FSharpLogicPatterns.All,
        .. ReversedAssignmentPatterns.All,
        .. OddTestPatterns.All,
        .. DateFormatPatterns.All,
        .. ZeroIsTruePatterns.All,
        .. MisspeltNamePatterns.All,
        .. ManagedLibraryPatterns.All,
        .. PythonLibraryPatterns.All,
        .. ScriptLibraryPatterns.All,
        .. NativeMemoryPatterns.All,
        .. GoLibraryPatterns.All,
        .. ScriptingLibraryPatterns.All,
        .. FortranLibraryPatterns.All,
        .. BeamLibraryPatterns.All,
        .. TypedLibraryPatterns.All,
        .. UnreachableBranchPatterns.All,
        .. NeverRunningLoopPatterns.All,
        .. DeadCodePatterns.All,
        .. UnreachableHandlerPatterns.All,
        .. TestFrameworkPatterns.All,
        .. HtmlLogicPatterns.All,
        .. CssLogicPatterns.All,
        .. SassLogicPatterns.All,
        .. JsxLogicPatterns.All,
        .. ReactLogicPatterns.All,
        .. TailwindLogicPatterns.All,
        .. VueLogicPatterns.All,
        .. AngularLogicPatterns.All,
    ];

    public static IReadOnlyList<LogicFinding> Scan(SourceFile source, Action<string>? log = null) => ScanCounted(source, log).Findings;

    /// <summary>
    /// Every logic check of the file's language read over it: what they found, how many read it, and which gave up. A large
    /// file's checks - <see cref="SourceFile.LargeFrom"/> or more - run as <paramref name="budget"/> says, several at a time,
    /// each with a time of its own, telling <paramref name="checksEnded"/> how many have ended; one still going when its time
    /// runs out is left out and named.
    /// </summary>
    public static LogicScan ScanCounted(SourceFile source, Action<string>? log = null, Analysis.ResourceBudgets.LargeFileBudget? budget = null,
        CancellationToken stop = default, Action<int, int>? checksEnded = null)
    {
        // The Node.js that takes TypeScript's types out is looked for once, for all the checks that read the file in turn.
        using var oneNode = TypeScriptCheck.OneNodeForAllTheReading();
        var name = Path.GetFileName(source.Path);
        var notRead = new List<string>();

        // TypeScript is read by JavaScript's checks, in the JavaScript Node.js runs once it has taken the types out - and when it
        // cannot take them out, by none of them, so none is counted as reading it.
        var typesTakenOut = TypeScriptCheck.IsTypeScript(source.Path) ? TypeScriptCheck.TakeTypesOut(source.Lines) : null;
        if (typesTakenOut is { WhyNot: { } whyNotTakenOut }) notRead.Add($"JavaScript's logic checks read none of {name}: {whyNotTakenOut}.");

        var extension = TypeScriptCheck.IsTypeScript(source.Path) ? ".js" : Path.GetExtension(source.Path).ToLowerInvariant();
        // JavaScript with JSX in it - as Create React App writes a component - is read as a .jsx file is.
        if (extension is ".js" or ".mjs" or ".cjs" && JsxLogicPatterns.HoldsJsx(source)) extension = ".jsx";
        List<ILogicPattern> checksOfTheLanguage = typesTakenOut is { Lines: null } ? [] : [.. All.Where(p => p.Extensions.Contains(extension))];
        // TypeScript's own checks - Angular's of a component's decorator - read the file as TypeScript.
        if (TypeScriptCheck.IsTypeScript(source.Path))
            checksOfTheLanguage.AddRange(All.Where(pattern => pattern.Extensions.Contains(".ts") && !pattern.Extensions.Contains(".js")));

        // A JSX file is read by JavaScript's checks, and by React's, in the JavaScript its JSX is written as - TypeScript still, for a
        // .tsx file: when Node.js cannot take its types out, neither reads any of it, and neither is counted as reading it.
        var jsxAsJavaScript = extension is ".jsx" or ".tsx" ? JsxLogicPatterns.AsJavaScript(source) : null;
        if (jsxAsJavaScript is not null && TypeScriptCheck.IsTypeScript(jsxAsJavaScript.Path) &&
            TypeScriptCheck.TakeTypesOut(jsxAsJavaScript.Lines) is { WhyNot: { } whyNotTakenOutOfJsx })
        {
            notRead.Add($"JavaScript's logic checks and React's read none of {name}: {whyNotTakenOutOfJsx}.");
            checksOfTheLanguage.RemoveAll(pattern => ReactLogicPatterns.All.Contains(pattern));
            jsxAsJavaScript = null;
        }

        var findings = new List<LogicFinding>();
        var gaveUp = new List<string>();

        void Run(ILogicPattern pattern, SourceFile read, Func<LogicFinding, LogicFinding?> asSaid)
        {
            try
            {
                findings.AddRange(pattern.Find(read).Select(asSaid).OfType<LogicFinding>());
            }
            catch (Exception ex)
            {
                log?.Invoke($"{pattern.Id}: gave up reading the code - {ex.Message}");
                gaveUp.Add(pattern.Id);
            }
        }

        var outOfTime = new List<string>();
        if (source.IsLarge) RunEachInItsTime(checksOfTheLanguage, source, budget ?? Analysis.ResourceBudgets.LargeFileBudget.Default, findings, gaveUp, outOfTime, log, stop, checksEnded);
        else foreach (var pattern in checksOfTheLanguage) Run(pattern, source, finding => finding);

        // A .jsx file is read by JavaScript's checks - a .tsx by TypeScript's - in the JavaScript its JSX is written as, every
        // line and column where it was; when its JSX cannot be read, only the JSX checks above read it.
        if (jsxAsJavaScript is not null)
        {
            var javaScriptChecks = All.Where(pattern => pattern.Extensions.Contains(".js")).ToList();
            foreach (var pattern in javaScriptChecks) Run(pattern, jsxAsJavaScript, finding => JsxLogicPatterns.AsWritten(finding, source));
            checksOfTheLanguage.AddRange(javaScriptChecks);
        }

        // A Vue component is read block by block, each by the checks of its language, every line where it was: its template by
        // the HTML checks that read one element and what is in it, its scripts by JavaScript's or TypeScript's, its styles by
        // CSS's or Sass's.
        if (extension == ".vue")
        {
            void RunBlock(IEnumerable<ILogicPattern> patterns, SourceFile block)
            {
                var running = patterns.ToList();
                foreach (var pattern in running) Run(pattern, block, finding => Web.VueFile.AsWritten(finding, source, block));
                checksOfTheLanguage.AddRange(running);
            }

            if (Web.VueFile.TemplateOf(source) is { } template)
                RunBlock(All.Where(pattern => VueLogicPatterns.TemplateChecks.Contains(pattern.Id)), template);
            foreach (var (block, script) in Web.VueFile.ScriptsOf(source))
            {
                // A script in TypeScript is read once Node.js has taken its types out - by none of JavaScript's checks when it cannot.
                if (TypeScriptCheck.IsTypeScript(script.Path) && TypeScriptCheck.TakeTypesOut(script.Lines) is { WhyNot: { } whyNotTakenOutOfScript })
                {
                    notRead.Add($"JavaScript's logic checks read none of the script on line {block.TagLine} of {name}: {whyNotTakenOutOfScript}.");
                    continue;
                }

                RunBlock(All.Where(pattern => pattern.Extensions.Contains(".js")), script);
            }

            foreach (var (_, style) in Web.VueFile.StylesOf(source))
                RunBlock(All.Where(pattern => pattern.Extensions.Contains(Path.GetExtension(style.Path))), style);
        }

        if (extension is ".jsx" or ".tsx" && JsxLogicPatterns.WhyJavaScriptNotRead(source) is { } jsxNotRead) notRead.Insert(0, jsxNotRead);
        return new LogicScan(findings.OrderBy(finding => finding.Line).ThenBy(finding => finding.PatternId, StringComparer.Ordinal).ToList(),
            checksOfTheLanguage.Select(pattern => pattern.Id).Distinct().Count(), gaveUp, notRead.Count == 0 ? null : string.Join(" ", notRead))
        {
            OutOfTime = outOfTime, Large = source.IsLarge,
        };
    }

    /// <summary>
    /// A large file's checks, each reading the whole file - a check reads across functions, so none is given a part of it -
    /// run a few at a time as <paramref name="budget"/> allows, what each found put in the order the checks are listed in.
    /// </summary>
    private static void RunEachInItsTime(IReadOnlyList<ILogicPattern> checks, SourceFile source, Analysis.ResourceBudgets.LargeFileBudget budget,
        List<LogicFinding> findings, List<string> gaveUp, List<string> outOfTime, Action<string>? log, CancellationToken stop, Action<int, int>? checksEnded)
    {
        var scheduler = new Analysis.Scheduling.UnitScheduler
        {
            MostAtOnce = budget.MaxConcurrentUnits, MostTimeEach = budget.MostTimeEach, MostMemoryBytes = budget.MostMemoryBytes,
        };
        var units = checks.Select(pattern => new Analysis.Scheduling.WorkUnit<List<LogicFinding>>(pattern.Id, 0, _ => [.. pattern.Find(source)])).ToList();
        foreach (var outcome in scheduler.Run(units, stop, checksEnded))
        {
            switch (outcome.End)
            {
                case Analysis.Scheduling.UnitEnd.Finished:
                    findings.AddRange(outcome.Result!);
                    break;
                case Analysis.Scheduling.UnitEnd.RanOutOfTime:
                    log?.Invoke($"{outcome.Id}: {outcome.Why} on {Path.GetFileName(source.Path)}, so what it would have found is left out");
                    outOfTime.Add(outcome.Id);
                    break;
                case Analysis.Scheduling.UnitEnd.Failed:
                    log?.Invoke($"{outcome.Id}: gave up reading the code - {outcome.Why}");
                    gaveUp.Add(outcome.Id);
                    break;
                case Analysis.Scheduling.UnitEnd.Cancelled:
                    throw new OperationCanceledException(stop);
            }
        }
    }

    public static ParsedError ToError(LogicFinding finding, SourceFile source) => new()
    {
        LanguageId = "logic",
        Confidence = 70,
        RawText = finding.Message,
        FirstLineSequence = 0,
        ExceptionType = "logic error",
        ErrorCode = finding.PatternId,
        Message = finding.Message,
        Frames = [new ErrorFrame { Order = 0, File = source.Path, Line = finding.Line, RawLine = "", Origin = FrameOrigin.FirstParty }],
    };

    public static ParsedError WrongOutput(OutputMismatch mismatch, string file, int? line = null) => new()
    {
        LanguageId = "logic",
        Confidence = 90,
        RawText = mismatch.Describe(),
        FirstLineSequence = 0,
        ExceptionType = "wrong output",
        ErrorCode = "wrong-output",
        Message = mismatch.Describe(),
        Frames = [new ErrorFrame { Order = 0, File = file, Line = line, RawLine = "", Origin = FrameOrigin.FirstParty }],
    };
}

/// <summary>Turns a logic finding back into its fix, for the rule engine to check like any other.</summary>
public sealed class LogicPatternRule : ILocalFixRule
{
    public string Id => "logic-pattern";

    public LocalFix? Propose(LocalFixContext context)
    {
        if (context.Error is not { LanguageId: "logic", ExceptionType: "logic error", ErrorCode: { } pattern }) return null;
        if (context.Frame is not { Line: { } line } frame || context.Read(frame.File) is not { } source) return null;

        return LogicPatterns.All.FirstOrDefault(p => p.Id == pattern)?.Find(source).FirstOrDefault(f => f.Line == line)?.Fix;
    }
}
