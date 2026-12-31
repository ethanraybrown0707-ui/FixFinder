using FixFinder.Core.Checking;
using FixFinder.Core.Execution;
using FixFinder.Core.Execution.Libraries;
using FixFinder.Core.Http;
using FixFinder.Core.LocalFixes;
using FixFinder.Core.Logic;
using FixFinder.Core.Sources;

namespace FixFinder.Core.Engine;

/// <summary>
/// FixFinder from a terminal or an editor's task: check one program and print what was found, one line each.
/// </summary>
/// <remarks>
/// The same check the window runs, so it compiles and runs the program just as pressing a language does there - which
/// is why it only ever runs the program named on its own command line. What it prints on standard output is findings and
/// nothing else, because an editor reads that stream line by line for problems; anything said about the run goes to
/// standard error, where it is shown without being mistaken for one.
/// </remarks>
public static class CommandLine
{
    /// <summary>Nothing wrong was found.</summary>
    public const int NothingWrong = 0;

    /// <summary>At least one error was found, so a build step running this can stop.</summary>
    public const int FoundErrors = 1;

    /// <summary>The program could not be checked at all - the file is missing, or nothing on this machine runs it.</summary>
    public const int CouldNotCheck = 2;

    public const string Usage = """
        axiom - check a program's syntax and logic, and print what is wrong with it

        usage: axiom <file> [options]

          --format msbuild|gcc|json   msbuild (the default) is read by Visual Studio, Rider and
                                      VS Code's $msCompile; gcc suits most other tools
          --language <name>           a language's name, as axiom --languages lists them
                                      (default: worked out from the file)
          --expect <text>             what the program should print, to catch wrong answers
          --html <file>               also save the whole report as a web page, to keep,
                                      print or hand in
          --time-limit <seconds>      how long each run is given, from 1 to 3600
                                      (default: your setting, else 60)
          --restore never|ask|auto    whether the libraries the project's requirements.txt,
                                      package.json, go.mod or pubspec.yaml names that are not
                                      here are downloaded first (default: your setting, else
                                      never); ask needs someone at the terminal to answer
          --depth quick|standard|deep quick reads the code without building or running it;
                                      deep runs 4 times as many failing inputs and fixes as
                                      standard (default: your setting, else standard)
          --progress                  say what the check is doing as it goes, at most once
                                      every 5 seconds for each part of the check, with the
                                      time since it started
          --profile                   say where the check's time and memory went, stage by
                                      stage, as measured while it ran
          --trace <file>              write each stage's every start and end to a file as
                                      the check runs, for Perfetto or about:tracing
          --cold                      compile every fix's copy afresh: use no compile kept
                                      from an earlier check of the same program, and keep
                                      none, as a first check would

        usage: axiom --fix-rules

          lists the rules Axiom works fixes out with: how many read each language and
          each kind of mistake, and the fix engine's own rules with what each answers

        usage: axiom --languages [--json]

          lists what Axiom does for each language it reads - built and run or only
          read, and which of its deeper steps it gets - worked out from the code that
          does each, and which of the hundred languages it is being built to check it
          does not read yet
          --json                      the hundred as JSON, each with how many of
                                      Axiom's rules and checks read it

        usage: axiom --benchmark <manifest.json> [options]

          checks a benchmark dataset's programs in a copy, pairs the findings with its
          answer key, and writes the precision, recall, fixes and timing as JSON and
          as a web page
          --out <folder>              where the results go (default: Axiom's data folder)
          --compare <result.json>     a run to compare with (default: the last one of the
                                      same dataset in the folder)
          --gate                      hold the run to the manifest's gate: exit code 1
                                      when it fails
          --dataset-root <folder>     where a dataset outside the repository is
          --depth quick|standard|deep in place of the manifest's depth
          --progress                  say what each program's check is doing as it goes,
                                      as a check's --progress does

        At standard or deep, the program is compiled and run, exactly as the Axiom window does it.
        Exit code: 0 nothing wrong, 1 at least one error, 2 it could not be checked.
        """;

    public static async Task<int> RunAsync(
        IReadOnlyList<string> args, TextWriter output, TextWriter errors, CancellationToken cancellationToken = default)
    {
        if (args.Count == 1 && args[0] == "--fix-rules")
        {
            foreach (var line in FixRulesSaid()) await output.WriteLineAsync(line);
            return NothingWrong;
        }

        if (args.Count == 1 && args[0] == "--languages")
        {
            foreach (var line in LanguageCapabilities.Said()) await output.WriteLineAsync(line);
            return NothingWrong;
        }

        if (args is ["--languages", "--json"])
        {
            await output.WriteLineAsync(LanguageInventory.AsJson());
            return NothingWrong;
        }

        if (args.Count >= 1 && args[0] == "--benchmark") return await BenchmarkAsync(args, output, errors, cancellationToken);

        if (Read(args) is not { } asked)
        {
            await errors.WriteLineAsync(Usage);
            return CouldNotCheck;
        }

        if (asked.Problem is { } problem)
        {
            await errors.WriteLineAsync($"axiom: {problem}");
            await errors.WriteLineAsync("Run axiom --help for how to use it.");
            return CouldNotCheck;
        }

        var preferences = Preferences.Load();

        // The time a run is given applies to this check, and the shared setting is put back afterwards: as a command it
        // hardly matters, but anything that calls this in-process would otherwise be left with somebody's time for good.
        var limitBefore = TargetFactory.RunTimeLimit;
        TargetFactory.RunTimeLimit = asked.TimeLimit ?? preferences.RunTimeLimit;

        // The compiles of fixes' copies kept from earlier checks are used, and this check's kept, unless --cold asks for none.
        using var keptChecks = KeptCompileChecks.KeepHere(asked.Cold ? null : KeptCompileChecks.UsualFolder);

        try
        {
            return await CheckAsync(asked, asked.Restore ?? preferences.RestoreLibraries, asked.Depth ?? preferences.Depth, output, errors, cancellationToken);
        }
        finally
        {
            TargetFactory.RunTimeLimit = limitBefore;
        }
    }

    private static async Task<int> CheckAsync(
        Asked asked, RestoreChoice restore, CheckDepth depth, TextWriter output, TextWriter errors, CancellationToken cancellationToken)
    {
        // Before the program is set up to run, as a restore can make the environment it runs in. An editor running this has
        // nobody at the terminal to answer a question, so nothing is downloaded when it would have to be asked. A quick check
        // builds and runs nothing, so the libraries it would need are left as they are.
        var libraries = depth == CheckDepth.Quick ? null
            : restore == RestoreChoice.Ask && Console.IsInputRedirected
            ? (await LibraryRestore.PlanForAsync(asked.File!, cancellationToken))?.UnansweredNote
            : await LibraryRestore.PrepareAsync(asked.File!, restore, plan => AskAtTheTerminalAsync(plan, errors),
                plan => errors.WriteLine($"restoring: {string.Join(" && ", plan.Steps.Select(step => step.Shown))}"), cancellationToken);

        // A quick check builds and runs nothing, so a program that cannot be run here - its compiler or its interpreter was not
        // found, or its Node.js does not run TypeScript - is read all the same.
        var planned = TargetFactory.FromFile(asked.File!);
        var launch = depth == CheckDepth.Quick ? planned.ForReadingTheCode : planned;
        if (!launch.Ok)
        {
            await errors.WriteLineAsync($"axiom: {launch.Problem}");
            return CouldNotCheck;
        }

        var expected = asked.Expect is { } text ? ExpectedBehaviour.From([new ExpectedRun(null, text)], "") : null;

        using var http = new FixFinderHttpClient();
        var checker = new ProgramChecker(http, new FixSourceRegistry())
        {
            Language = asked.Language ?? CodeLanguage.Of(asked.File!) ?? CodeLanguage.Any,
            Expected = expected is { IsEmpty: false } ? expected : null,
            NotesFirst = libraries is null ? [] : [libraries],
            Limits = CheckLimits.For(depth),
            LargeFiles = Preferences.Load().LargeFiles,
            TraceFile = asked.TraceFile,
        };

        if (asked.ShowProgress) SayProgress(checker, errors);

        // A quick check reads the code as it was saved, and builds and runs nothing.
        var report = depth == CheckDepth.Quick
            ? await checker.CheckCodeAsync(launch, cancellationToken)
            : await checker.CheckAsync(launch, cancellationToken);

        foreach (var note in report.Notes) await errors.WriteLineAsync($"note: {note}");
        foreach (var tried in report.Tried)
            await errors.WriteLineAsync($"try: typing {tried.TypedSaid} printed \"{string.Join(" / ", tried.Printed)}\"" +
                                        (tried.StoppedWith is { } stopped ? $" and stopped with {stopped}" : ""));
        foreach (var seen in report.Recognised)
            await errors.WriteLineAsync($"algorithm: {Path.GetFileName(seen.File)}:{seen.Line}: {seen.Said}" + (seen.Tried is { } tried ? $" {tried}" : ""));
        if (report.Size is { } size) await errors.WriteLineAsync($"size: {SizeSaid(size)}");
        foreach (var uses in report.FileMap) await errors.WriteLineAsync($"uses: {uses}");
        foreach (var complex in report.Complexity) await errors.WriteLineAsync($"complexity: {complex}");
        foreach (var whatIf in report.WhatIf) await errors.WriteLineAsync($"what if: {whatIf}");
        foreach (var proof in report.Proofs) await errors.WriteLineAsync($"property: {Path.GetFileName(proof.Span.File)}:{proof.Span.Line}: {proof.Said}");
        foreach (var relied in report.ReliedOn) await errors.WriteLineAsync($"relied on: {relied}");
        foreach (var changed in report.OftenChanged) await errors.WriteLineAsync($"changed: {changed}");
        foreach (var critical in report.Criticality) await errors.WriteLineAsync($"critical: {critical}");
        if (report.CriticalityOutOf is { } outOf) await errors.WriteLineAsync($"critical: {outOf}");
        foreach (var file in report.CriticalityByFile) await errors.WriteLineAsync($"critical file: {file}");
        foreach (var file in report.CriticalityMap) await errors.WriteLineAsync($"critical map: {file.Said}");
        foreach (var suspicious in report.Suspicion) await errors.WriteLineAsync($"suspicion: {suspicious}");
        foreach (var escalated in report.Escalation) await errors.WriteLineAsync($"escalation: {escalated}");
        foreach (var changed in report.VisualChanges) await errors.WriteLineAsync($"visual change: {changed}");
        foreach (var prioritised in report.Priority) await errors.WriteLineAsync($"priority: {prioritised}");
        if (report.PriorityOutOf is { } priorityOutOf) await errors.WriteLineAsync($"priority: {priorityOutOf}");
        if (report.HistoricalRisk is { } historicalRisk) await errors.WriteLineAsync($"historical risk: {historicalRisk}");
        foreach (var looked in report.Coverage.LookedFor) await errors.WriteLineAsync($"looked for: {looked}");
        foreach (var notLooked in report.Coverage.NotLookedFor) await errors.WriteLineAsync($"not looked for: {notLooked}");
        var register = EvidenceRegister.Of(report.Findings, report.Recognised, report.Tried);
        foreach (var seen in register.Observations) await errors.WriteLineAsync($"evidence: {Reporting.FindingText.Observed(seen)}");
        foreach (var finding in report.Findings)
        {
            var place = $"{Path.GetFileName(finding.File)}:{finding.Line}";
            foreach (var brought in Reporting.FindingText.WhatTheFixBrings(finding))
                await errors.WriteLineAsync($"fix brings: {place}: {brought}");
            if (Reporting.FindingLayout.FixStatus(finding) is { } fixStatus) await errors.WriteLineAsync($"fix status: {place}: {fixStatus}");
            foreach (var stage in Reporting.FindingLayout.HowTheFixWasChecked(finding))
                await errors.WriteLineAsync($"fix check: {place}: {Reporting.FindingText.Mark(stage.Mark)} {stage.Text}");
            foreach (var assumption in Reporting.FindingLayout.FixAssumptions(finding)) await errors.WriteLineAsync($"fix assumes: {place}: {assumption}");
            foreach (var other in Reporting.FindingLayout.OtherFixesConsidered(finding)) await errors.WriteLineAsync($"other fix: {place}: {other}");
        }
        await errors.WriteLineAsync($"syntax: {report.SyntaxSummary}");
        await errors.WriteLineAsync($"logic:  {report.LogicSummary}");
        await errors.WriteLineAsync($"health: {Reporting.HealthScore.Of(report.Findings, asked.File).Said}");
        if (report.Profile is { } profile && (asked.ShowProfile || profile.TraceFile is not null))
            foreach (var said in profile.Said()) await errors.WriteLineAsync($"profile: {said}");

        if (asked.HtmlReport is { } html && !await SaveReportAsync(html, asked, launch, report, errors)) return CouldNotCheck;

        if (asked.Format == DiagnosticFormat.Json)
        {
            await output.WriteLineAsync(DiagnosticLines.Json(report.Findings, register));
        }
        else
        {
            foreach (var finding in report.Findings) await output.WriteLineAsync(DiagnosticLines.Line(finding, asked.Format));
        }

        return report.Findings.Any(f => f.Severity == Severity.Error) ? FoundErrors : NothingWrong;
    }

    /// <summary>
    /// Saves the report as the window's Save report saves it - every finding with its fix and how it was checked, and what
    /// the program printed - and says where, or why it could not.
    /// </summary>
    private static async Task<bool> SaveReportAsync(string path, Asked asked, LaunchPlan launch, CheckReport report, TextWriter errors)
    {
        var page = new Reporting.ReportPage
        {
            Program = Path.GetFileName(launch.ShownFile ?? asked.File!),
            Language = (asked.Language ?? CodeLanguage.Of(asked.File!))?.Name ?? "Worked out from the file",
            CheckedAt = DateTimeOffset.Now,
            HowItRan = launch.Explanation,
            SyntaxSummary = report.SyntaxSummary,
            LogicSummary = report.LogicSummary,
            Notes = report.Notes,
            Tried = report.Tried,
            Recognised = report.Recognised,
            FileMap = report.FileMap,
            WhatIf = report.WhatIf,
            Proofs = report.Proofs,
            Complexity = report.Complexity,
            Coverage = report.Coverage,
            ReliedOn = report.ReliedOn,
            OftenChanged = report.OftenChanged,
            Criticality = report.Criticality,
            CriticalityOutOf = report.CriticalityOutOf,
            CriticalityByFile = report.CriticalityByFile,
            CriticalityMap = report.CriticalityMap,
            Suspicion = report.Suspicion,
            Escalation = report.Escalation,
            VisualChanges = report.VisualChanges,
            Priority = report.Priority,
            PriorityOutOf = report.PriorityOutOf,
            HistoricalRisk = report.HistoricalRisk,
            Health = Reporting.HealthScore.Of(report.Findings, asked.File).Said,
            Findings = report.Findings,
            Output = report.Run?.Run is { } run ? [.. run.Lines.Select(line => line.DisplayLine)] : [],
        };

        try
        {
            await File.WriteAllTextAsync(path, page.ToHtml(), new System.Text.UTF8Encoding(false));
            await errors.WriteLineAsync($"report: saved to {path}");
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            await errors.WriteLineAsync($"axiom: the report could not be saved to {path}: {ex.Message}");
            return false;
        }
    }

    /// <summary>
    /// Runs a benchmark dataset: exit code 0 when it ran - and met its gate, when held to one - 1 when the gate failed, and 2
    /// when it could not run.
    /// </summary>
    private static async Task<int> BenchmarkAsync(IReadOnlyList<string> args, TextWriter output, TextWriter errors, CancellationToken cancellationToken)
    {
        string? manifestPath = null, outFolder = null, comparePath = null, datasetRoot = null;
        CheckDepth? depth = null;
        var holdToGate = false;
        var showProgress = false;
        for (var index = 1; index < args.Count; index++)
        {
            string? Value() => index + 1 < args.Count ? args[++index] : null;
            switch (args[index])
            {
                case "--out": outFolder = Value(); break;
                case "--compare": comparePath = Value(); break;
                case "--dataset-root": datasetRoot = Value(); break;
                case "--gate": holdToGate = true; break;
                case "--progress": showProgress = true; break;
                case "--depth":
                    var named = Value();
                    if (!Enum.TryParse<CheckDepth>(named, ignoreCase: true, out var chosen) || !Enum.IsDefined(chosen))
                    {
                        await errors.WriteLineAsync($"axiom: --depth takes quick, standard or deep, not {named}");
                        return CouldNotCheck;
                    }

                    depth = chosen;
                    break;
                default:
                    if (args[index].StartsWith("--", StringComparison.Ordinal) || manifestPath is not null)
                    {
                        await errors.WriteLineAsync($"axiom: {args[index]} is not something --benchmark takes");
                        await errors.WriteLineAsync(Usage);
                        return CouldNotCheck;
                    }

                    manifestPath = args[index];
                    break;
            }
        }

        if (manifestPath is null)
        {
            await errors.WriteLineAsync("axiom: --benchmark needs a manifest");
            return CouldNotCheck;
        }

        var (manifest, problem) = Benchmarking.Manifests.BenchmarkManifest.Load(manifestPath);
        if (manifest is null)
        {
            await errors.WriteLineAsync($"axiom: {problem}");
            return CouldNotCheck;
        }

        using var http = new FixFinderHttpClient();
        var runner = new Benchmarking.Runner.BenchmarkRunner(http)
        {
            Depth = depth, DatasetRoot = datasetRoot, Budget = Preferences.Load().LargeFiles,
            WatchEachCheck = showProgress ? checker => SayProgress(checker, errors) : null,
        };
        runner.Progress += said => errors.WriteLine(said);
        var outcome = await Benchmarking.Reporting.BenchmarkSession.RunAndSaveAsync(manifest, runner, outFolder ?? Benchmarking.Reporting.BenchmarkSession.ResultsFolder,
            comparePath, holdToGate, cancellationToken);
        if (outcome.Result is not { } result)
        {
            await errors.WriteLineAsync($"axiom: {outcome.Problem}");
            return CouldNotCheck;
        }

        foreach (var line in Benchmarking.Reporting.BenchmarkSession.Summary(result)) await output.WriteLineAsync(line);
        await output.WriteLineAsync($"  results: {outcome.JsonPath}");
        await output.WriteLineAsync($"           {outcome.HtmlPath}");
        return result.Gate is { Passed: false } ? FoundErrors : NothingWrong;
    }

    /// <summary>
    /// The catalogue of the rules Axiom works fixes out with, as `axiom --fix-rules` prints it: how many there are, how many
    /// read each language and each kind of mistake, and each of the fix engine's own rules with what it answers.
    /// </summary>
    public static IReadOnlyList<string> FixRulesSaid()
    {
        var catalogue = PreciseFixes.Rules.FixRuleRegistry.Catalogue;
        var lines = new List<string>
        {
            $"{catalogue.Count} rules: {catalogue.Count(entry => entry.Kind == PreciseFixes.Rules.FixRuleRegistry.ErrorRule)} that read an error, " +
            $"{catalogue.Count(entry => entry.Kind == PreciseFixes.Rules.FixRuleRegistry.LogicCheck)} logic checks that recognise a mistake in the code, and " +
            $"{catalogue.Count(entry => entry.Kind == PreciseFixes.Rules.FixRuleRegistry.FixEngineRule)} of the fix engine's own.",
            "",
            "By language (a rule can read more than one):",
        };
        lines.AddRange(PreciseFixes.Rules.FixRuleRegistry.CountByLanguage().Select(language => $"  {language.Language,-12} {language.Rules}"));
        lines.Add("");
        lines.Add("By kind of mistake - Frontend for the checks of a page, a stylesheet or an app's components, the rest read from the words in each rule's name:");
        lines.AddRange(PreciseFixes.Rules.FixRuleRegistry.CountByCategory().Select(category => $"  {category.Category,-12} {category.Rules}"));
        lines.Add("");
        lines.Add("The fix engine's own rules:");
        foreach (var rule in PreciseFixes.Rules.FixRuleRegistry.PreciseRules)
        {
            var metadata = rule.Metadata;
            lines.Add($"  {metadata.RuleId}: answers {string.Join(", ", metadata.Answers)} in {string.Join(", ", metadata.Languages.Order(StringComparer.Ordinal))}");
            lines.Add($"    checked by: {metadata.Validation}");
        }

        return lines;
    }

    /// <summary>"2 files, 140 lines, 3 classes, 12 functions" - the classes and functions left out where they were not counted.</summary>
    private static string SizeSaid(ProgramSize size)
    {
        static string Counted(int count, string one, string many) => count == 1 ? $"1 {one}" : $"{count} {many}";

        var parts = new List<string> { Counted(size.Files, "file", "files"), Counted(size.Lines, "line", "lines") };
        if (size.Classes is { } classes) parts.Add(Counted(classes, "class", "classes"));
        if (size.Functions is { } functions) parts.Add(Counted(functions, "function", "functions"));
        return string.Join(", ", parts);
    }

    /// <summary>Asks on the terminal before anything is downloaded, and reads the answer: only y or yes restores.</summary>
    private static async Task<bool> AskAtTheTerminalAsync(RestorePlan plan, TextWriter errors)
    {
        await errors.WriteLineAsync(plan.Question.Replace("\n\n", "\n") + " [y/N]");
        return (Console.ReadLine() ?? "").Trim().ToLowerInvariant() is "y" or "yes";
    }

    /// <summary>What was asked for on the command line.</summary>
    private sealed record Asked(
        string? File, DiagnosticFormat Format, CodeLanguage? Language, string? Expect, string? Problem)
    {
        /// <summary>Where to save the report as a web page, when asked to.</summary>
        public string? HtmlReport { get; init; }

        /// <summary>How long each run is given, when asked for on the command line.</summary>
        public TimeSpan? TimeLimit { get; init; }

        /// <summary>Whether the project's libraries are restored first, when asked for on the command line.</summary>
        public RestoreChoice? Restore { get; init; }

        /// <summary>How far the check goes, when asked for on the command line.</summary>
        public CheckDepth? Depth { get; init; }

        /// <summary>Whether the check says what it is doing as it goes, as --progress asks.</summary>
        public bool ShowProgress { get; init; }

        /// <summary>Whether the check says where its time and memory went, as --profile asks.</summary>
        public bool ShowProfile { get; init; }

        /// <summary>Where each stage's every start and end is written as the check runs, as --trace asks.</summary>
        public string? TraceFile { get; init; }

        /// <summary>Whether every fix's copy is compiled afresh, with no compile kept from an earlier check, as --cold asks.</summary>
        public bool Cold { get; init; }
    }

    /// <summary>How often each part of a check says what it is doing, when --progress asks it to.</summary>
    private static readonly TimeSpan ProgressEvery = TimeSpan.FromSeconds(5);

    /// <summary>
    /// Writes what the check is doing as it goes - for a file read in parts, how many parts and lines are done and about how
    /// long is left - each part of the check at most once every 5 seconds, with the time since the check started.
    /// </summary>
    private static void SayProgress(ProgramChecker checker, TextWriter errors)
    {
        var started = System.Diagnostics.Stopwatch.StartNew();
        var lastSaid = new Dictionary<CheckLane, TimeSpan>();
        var writing = new object();
        checker.Progress += (lane, said) =>
        {
            lock (writing)
            {
                var now = started.Elapsed;
                if (lastSaid.TryGetValue(lane, out var before) && now - before < ProgressEvery) return;
                lastSaid[lane] = now;
                errors.WriteLine($"progress: [{(int)now.TotalMinutes}:{now.Seconds:00}] {said}");
                errors.Flush();
            }
        };
    }

    /// <summary>The command line read, or null when it asked for help rather than a check.</summary>
    private static Asked? Read(IReadOnlyList<string> args)
    {
        if (args.Count == 0 || args.Any(a => a is "--help" or "-h" or "/?")) return null;

        string? file = null, expect = null, html = null, traceFile = null;
        TimeSpan? timeLimit = null;
        RestoreChoice? restore = null;
        CheckDepth? depth = null;
        var showProgress = false;
        var showProfile = false;
        var cold = false;
        var format = DiagnosticFormat.MsBuild;
        CodeLanguage? language = null;

        Asked Refused(string why) => new(null, format, language, expect, why);

        for (var i = 0; i < args.Count; i++)
        {
            var arg = args[i];

            if (!arg.StartsWith("--", StringComparison.Ordinal))
            {
                if (file is not null) return Refused($"only one program can be checked at a time, but both {file} and {arg} were given");
                file = arg;
                continue;
            }

            // The options that take no value.
            if (arg == "--progress")
            {
                showProgress = true;
                continue;
            }

            if (arg == "--profile")
            {
                showProfile = true;
                continue;
            }

            if (arg == "--cold")
            {
                cold = true;
                continue;
            }

            if (i + 1 >= args.Count) return Refused($"{arg} needs a value after it");
            var value = args[++i];

            switch (arg)
            {
                case "--format":
                    if (!Enum.TryParse(value, ignoreCase: true, out format) || !Enum.IsDefined(format))
                        return Refused($"there is no format called '{value}' - use msbuild, gcc or json");
                    break;

                case "--language":
                    language = Named(value);
                    if (language is null) return Refused($"Axiom does not check a language called '{value}'");
                    break;

                case "--expect":
                    expect = value;
                    break;

                case "--html":
                    html = Path.GetFullPath(value);
                    break;

                case "--trace":
                    traceFile = Path.GetFullPath(value);
                    break;

                case "--time-limit":
                    if (!int.TryParse(value, out var seconds) || !TargetFactory.IsRunTimeLimit(TimeSpan.FromSeconds(seconds)))
                        return Refused($"'{value}' is not a time limit - give a number of seconds from 1 to 3600");
                    timeLimit = TimeSpan.FromSeconds(seconds);
                    break;

                case "--restore":
                    restore = value.ToLowerInvariant() switch
                    {
                        "never" => RestoreChoice.Never,
                        "ask" => RestoreChoice.Ask,
                        "auto" or "automatically" => RestoreChoice.Automatically,
                        _ => null,
                    };
                    if (restore is null) return Refused($"'{value}' is not a way to restore libraries - use never, ask or auto");
                    break;

                case "--depth":
                    if (!Enum.TryParse<CheckDepth>(value, ignoreCase: true, out var asked) || !Enum.IsDefined(asked) || int.TryParse(value, out _))
                        return Refused($"'{value}' is not a depth of check - use quick, standard or deep");
                    depth = asked;
                    break;

                default:
                    return Refused($"there is no option called {arg}");
            }
        }

        return file is null ? Refused("no program was named") : new Asked(Path.GetFullPath(file), format, language, expect, null)
        {
            HtmlReport = html, TimeLimit = timeLimit, Restore = restore, Depth = depth, ShowProgress = showProgress,
            ShowProfile = showProfile, TraceFile = traceFile, Cold = cold,
        };
    }

    /// <summary>A language by the name somebody would type for it.</summary>
    private static CodeLanguage? Named(string name) => name.ToLowerInvariant() switch
    {
        "c#" or "csharp" or "cs" => CodeLanguage.CSharp,
        "c++" or "cpp" or "cxx" => CodeLanguage.Cpp,
        "js" or "javascript" or "node" => CodeLanguage.JavaScript,
        "golang" => CodeLanguage.Go,
        "any" or "auto" => CodeLanguage.Any,
        var other => CodeLanguage.All.FirstOrDefault(l => string.Equals(l.Name, other, StringComparison.OrdinalIgnoreCase)),
    };
}
