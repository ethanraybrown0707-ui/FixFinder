using FixFinder.Core.Analysis.Ir;
using FixFinder.Core.Analysis.Recognition;
using FixFinder.Core.Engine;
using FixFinder.Core.Execution;
using FixFinder.Core.LocalFixes;
using FixFinder.Core.Logic;

namespace FixFinder.Core.Checking;

/// <summary>
/// What a check looked for and what it could not, kept as each part of it runs, for <see cref="Coverage"/>: said only from
/// what ran - how many checks read which files, how far the values were followed, what calling a function showed - and
/// each thing not looked at with why.
/// </summary>
public sealed partial class ProgramChecker
{
    /// <summary>The parts of a check, in the order the report says them in, whichever lane finished first.</summary>
    private enum CoveragePart
    {
        Running,
        Files,
        LogicChecks,
        Values,
        Proofs,
        Trials,
        RepeatedCalls,
        Output,
    }

    /// <summary>What the logic checks did with each file they read.</summary>
    private readonly List<(string File, LogicScan Scan)> _logicScans = [];

    /// <summary>Each part that looked, with what came of it, as it finished.</summary>
    private readonly List<(CoveragePart Part, string Said)> _lookedFor = [];

    /// <summary>Each thing the check could not look at, with why, as it was found.</summary>
    private readonly List<(CoveragePart Part, string Said)> _notLookedFor = [];

    private void LookedFor(CoveragePart part, string said)
    {
        lock (_gate) _lookedFor.Add((part, said));
    }

    private void NotLookedFor(CoveragePart part, string said)
    {
        lock (_gate)
            if (!_notLookedFor.Any(kept => kept.Said == said)) _notLookedFor.Add((part, said));
    }

    /// <summary>
    /// What building and running the program showed, as the syntax lane says it; or, when it was not run - it did not
    /// build, or could not be started - that a mistake only a run shows was not looked for.
    /// </summary>
    private void KeepWhatRunningShowed(LaunchPlan launch, string syntaxSummary, SessionOutcome? run)
    {
        var building = launch.NeedsCompiling ? "Building and running it" : "Running it";

        if (run is null)
        {
            LookedFor(CoveragePart.Running, $"Building it: {syntaxSummary}.");
            NotLookedFor(CoveragePart.Running, "Running it: it was not run, as it did not build, so a mistake that shows only when it runs was not looked for.");
        }
        else if (run.Result == SessionResult.CouldNotRun)
        {
            NotLookedFor(CoveragePart.Running, $"{building}: it could not be started, so a mistake that shows only when it runs was not looked for.");
        }
        else
        {
            LookedFor(CoveragePart.Running, $"{building}: {syntaxSummary}.");
        }
    }

    /// <summary>
    /// For a program read because it cannot be run here, why not - the problem a check that runs it is refused with, said
    /// whole as a note, its advice on what to install with it - and that nothing building or running it shows was looked for.
    /// </summary>
    private void SayWhyItWasNotRun(string problem)
    {
        var whatStopsIt = problem.Split("\n\n", 2)[0].Trim();

        Note(problem);
        NotLookedFor(CoveragePart.Running, $"Building and running it: {whatStopsIt} So it was not built or run: it was read as it was saved, " +
                                           "and a mistake only building or running it shows was not looked for.");
    }

    /// <summary>
    /// How a large file's logic checks went: read whole, several at a time, each with a time of its own - and which ran past
    /// it, so that a mistake none of the rest look for is not taken as looked for.
    /// </summary>
    private void LargeFileScanSaid(SourceFile source, LogicScan scan)
    {
        var name = Path.GetFileName(source.Path);
        var size = $"{source.ByteLength / 1048576.0:0.0} MB, {source.Count:N0} lines";
        var finished = scan.ChecksRun - scan.OutOfTime.Count - scan.GaveUp.Count;
        LookedFor(CoveragePart.LogicChecks, $"{name} is large ({size}), so its {scan.ChecksRun} logic checks each read the whole file " +
                                            $"{(LargeFiles.MaxConcurrentUnits == 1 ? "one at a time" : $"up to {LargeFiles.MaxConcurrentUnits} at a time")}, " +
                                            $"each given {LargeFiles.MaxUnitTimeSeconds} seconds: {finished} of {scan.ChecksRun} finished.");
        if (scan.OutOfTime.Count > 0)
            NotLookedFor(CoveragePart.LogicChecks, $"{Coverage.FilesSaid(scan.OutOfTime)} {(scan.OutOfTime.Count == 1 ? "was" : "were")} still reading {name} when " +
                                                   $"{(scan.OutOfTime.Count == 1 ? "its" : "their")} {LargeFiles.MaxUnitTimeSeconds} seconds ran out, so what " +
                                                   $"{(scan.OutOfTime.Count == 1 ? "it" : "they")} would have found is not in this report. A longer time for each check, " +
                                                   "in Settings, gives them longer.");
    }

    /// <summary>What the logic checks did with these files, kept for the report.</summary>
    private void KeepLogicScans(IEnumerable<(SourceFile Source, LogicScan Scan)> scans)
    {
        lock (_gate)
        {
            foreach (var (source, scan) in scans)
            {
                _logicScans.Add((source.Path, scan));
                foreach (var check in scan.GaveUp)
                    NotLookedFor(CoveragePart.LogicChecks, $"The logic check {check} gave up reading {Path.GetFileName(source.Path)}, so it looked for nothing there.");
                if (scan.NotRead is { } notRead) NotLookedFor(CoveragePart.LogicChecks, notRead);
                if (scan.Large) LargeFileScanSaid(source, scan);
            }
        }
    }

    /// <summary>
    /// The language whose logic checks read a file, by name: JavaScript's for TypeScript, which they read once its types
    /// are taken out - and TypeScript's own, when they could not be taken out and only TypeScript's checks read it.
    /// </summary>
    private static string LogicChecksLanguageOf(string file, LogicScan scan) =>
        Analysis.Frontends.JsxReader.HoldsJsx(file) ? CodeLanguage.Jsx.Name
        : TypeScriptCheck.IsTypeScript(file) ? (scan.NotRead is null ? "JavaScript" : CodeLanguage.TypeScript.Name)
        : CodeLanguage.Of(file)?.Name ?? Path.GetExtension(file);

    /// <summary>The languages the values are followed in, as a sentence names them: "Python, Java, C and C++".</summary>
    internal static string LanguagesTheValuesAreFollowedIn { get; } =
        CodeLanguage.All.Where(language => language.Extensions.Any(extension => ReadIntoAxiomsFormAs($"any{extension}") is not null)).Select(language => language.Name).ToList() is [.. var others, var last]
            ? $"{string.Join(", ", others)} and {last}"
            : "";

    /// <summary>
    /// Why the values could not be followed through these files: the languages they can be followed in, or the program
    /// needed to read the code with that is not on this computer.
    /// </summary>
    private static string NoValueReaderFor(IReadOnlyList<string> files)
    {
        var extensions = files.Select(file => Path.GetExtension(file).ToLowerInvariant()).Distinct().ToList();
        bool AllAre(params string[] some) => extensions.All(some.Contains);

        if (AllAre(".py", ".pyw")) return "Following every value through the code: no Python was found on this computer to read it with.";
        if (AllAre(".java")) return "Following every value through the code: no JDK was found on this computer to read it with.";
        if (AllAre(".go")) return "Following every value through the code: no Go was found on this computer to read it with.";

        if (files.FirstOrDefault(file => !Analysis.Frontends.JsxReader.IsJsx(file) && Analysis.Frontends.JsxReader.HoldsJsx(file)) is { } withJsx)
            return $"Following every value through the code: Axiom follows them in {LanguagesTheValuesAreFollowedIn}, not JSX, which {Path.GetFileName(withJsx)} has written in it.";

        var languages = files.Select(file => CodeLanguage.Of(file)?.Name ?? Path.GetExtension(file)).Distinct().ToList();
        return languages.Count > 1
            ? $"Following every value through the code: its files are in {Coverage.FilesSaid(languages)}, and the values are followed through files of one language at a time."
            : $"Following every value through the code: Axiom follows them in {LanguagesTheValuesAreFollowedIn}, not {languages.FirstOrDefault() ?? "this language"}.";
    }

    /// <summary>How far following the values went through a program read from its code, and what it found there.</summary>
    private void KeepValuesFollowed(IrProgram program, int found)
    {
        var functions = program.AllFunctions.Count(function => function.Name != IrFunction.ModuleBody);
        var topLevelCode = program.AllFunctions.Any(function => function.Name == IrFunction.ModuleBody);
        LookedFor(CoveragePart.Values, Coverage.ValuesFollowedSaid(functions, topLevelCode, program.Files, found));
    }

    /// <summary>What calling the functions it recognised showed, and which it recognised but did not call.</summary>
    private void KeepTrials(IReadOnlyList<AlgorithmSeen> seen, int wrong)
    {
        var called = seen.Count(recognised => recognised.Tried is not null);
        if (called > 0) LookedFor(CoveragePart.Trials, Coverage.TrialsSaid(called, wrong));

        var notCalled = seen.Where(recognised => recognised.Tried is null).ToList();
        if (notCalled.Count == 0) return;

        var named = string.Join(", ", notCalled.Take(Coverage.MostNamed).Select(recognised => $"`{recognised.Function}` on line {recognised.Line}"));
        var more = notCalled.Count > Coverage.MostNamed ? $" and {notCalled.Count - Coverage.MostNamed} more" : "";
        NotLookedFor(CoveragePart.Trials, notCalled.Count == 1
            ? $"Axiom recognised {named}{more} but did not call it with inputs of its own, so whether it gives the right answer was not tried."
            : $"Axiom recognised {named}{more} but did not call them with inputs of its own, so whether they give the right answer was not tried.");
    }

    /// <summary>What counting the calls of the functions that call themselves showed.</summary>
    private void KeepRepeatedCalls(int counted, int found) =>
        LookedFor(CoveragePart.RepeatedCalls,
            $"Counting the calls of the {(counted == 1 ? "function" : $"{counted} functions")} that call themselves twice or more, as they are and with each answer kept: " +
            (found == 0 ? $"{(counted == 1 ? "it does" : "none does")} not make ten times the calls that keeping each answer needs."
                : $"{found} of them {(found == 1 ? "makes" : "make")} ten times the calls or more that keeping each answer needs."));

    /// <summary>
    /// What this check looked for and could not, in the order of its parts: the logic checks of each language counted
    /// over the files they read, then the rest as each part said it.
    /// </summary>
    private Coverage CoverageNow()
    {
        lock (_gate)
        {
            var lookedFor = new List<(CoveragePart Part, string Said)>(_lookedFor);

            foreach (var byLanguage in _logicScans.GroupBy(scanned => (Language: LogicChecksLanguageOf(scanned.File, scanned.Scan), scanned.Scan.ChecksRun)))
            {
                var found = byLanguage.SelectMany(scanned => scanned.Scan.Findings.Select(finding => finding.PatternId)).ToHashSet(StringComparer.Ordinal);
                var gaveUp = byLanguage.SelectMany(scanned => scanned.Scan.GaveUp).Where(check => !found.Contains(check)).Distinct(StringComparer.Ordinal).Count();
                lookedFor.Add((CoveragePart.LogicChecks, Coverage.LogicChecksSaid(byLanguage.Key.Language, byLanguage.Key.ChecksRun,
                    [.. byLanguage.Select(scanned => scanned.File)], found.Count, gaveUp)));
            }

            return new Coverage(
                [.. lookedFor.OrderBy(said => said.Part).Select(said => said.Said)],
                [.. _notLookedFor.OrderBy(said => said.Part).Select(said => said.Said)]);
        }
    }
}
