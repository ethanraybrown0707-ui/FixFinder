using System.Collections.Concurrent;
using FixFinder.Core.Analysis.Checks;
using FixFinder.Core.Analysis.Ir;
using FixFinder.Core.Analysis.Proofs;
using FixFinder.Core.Analysis.Recognition;
using FixFinder.Core.Checking;
using FixFinder.Core.Execution;
using FixFinder.Core.Parsing;
using FixFinder.Core.LocalFixes;
using FixFinder.Core.PreciseFixes.Context;
using FixFinder.Core.PreciseFixes.Generation;
using FixFinder.Core.PreciseFixes.Ranking;
using FixFinder.Core.PreciseFixes.Transformations;
using CheckingVerification = FixFinder.Core.Checking.Verification;

namespace FixFinder.Core.PreciseFixes.Verification;

/// <summary>
/// Takes a candidate fix through every stage that applies to it, in order - whether its changes still fit the files, whether
/// they still read and build, whether the problem is gone, whether the program's own tests, Axiom's own tests, the calls that
/// broke the code and the contracts it states still hold, whether it brings anything new, and whether it prints what it
/// should - each with what was done, in words a reader can check. What the check already found out about the finding's own
/// fix - its run in a copy, its compile, its reading again - is used as it is, never run a second time.
/// </summary>
internal sealed class FixVerifier(PreciseFixInputs inputs)
{
    /// <summary>How long one run of a file of the program's tests is given.</summary>
    private static readonly TimeSpan TestRunTimeout = TimeSpan.FromSeconds(30);

    private int _runsLeft = inputs.MostRuns;
    private readonly ConcurrentDictionary<string, Task<ProgramTests.TestRunSeen?>> _testsAsItIs = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, (VerificationStatus Status, string Said)> _replayed = new(StringComparer.Ordinal);

    /// <summary>Takes one of the check's runs for trying fixes, when one is left.</summary>
    public bool TakeRun()
    {
        if (_runsLeft <= 0) return false;
        _runsLeft--;
        return true;
    }

    private string NoRunsLeft => $"not run: the {inputs.MostRuns} runs a check of this depth gives to trying fixes were used up";

    /// <summary>
    /// The finding this check made certain by calling its function with the values worked out to break it: the same check, file
    /// and line, with a confirmation from that call - or the crash the program itself stopped with, where the check finds the same
    /// mistake as it. Null when there is none.
    /// </summary>
    internal Analysis.Checks.AnalysisFinding? ConfirmedCallOf(Finding finding) =>
        inputs.ConfirmedByRunning.FirstOrDefault(confirmed => (confirmed.CheckId == finding.RuleId || confirmed.CheckId == finding.Family) && confirmed.Span.Line == finding.Line &&
                                                             confirmed.Confirmation?.StartsWith("Running ", StringComparison.Ordinal) == true &&
                                                             string.Equals(Path.GetFullPath(confirmed.Span.File), Path.GetFullPath(finding.File), StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// Whether the calls that broke the finding's line can be made again with a fix: a Python function's calls this check kept,
    /// or the call that made a finding in another language certain.
    /// </summary>
    public bool CanReplay(Finding finding, string language) =>
        language == "Python"
            ? inputs.PythonInterpreter is not null && inputs.RunFrom is not null && CounterexampleReplay.For(finding, inputs.FailedNow).Count > 0
            : inputs.CallAgain is not null && ConfirmedCallOf(finding) is not null;

    /// <summary>Makes the calls that broke the finding's line again in a copy with the candidate; the run is taken by the caller.</summary>
    public async Task<(VerificationStatus Status, string Said)?> ReplayAsync(RepairCandidate candidate, FixContext context, CancellationToken cancellationToken)
    {
        (VerificationStatus Status, string Said)? outcome = null;
        if (context.Request.Language == "Python")
        {
            if (inputs.PythonInterpreter is not { } python || inputs.RunFrom is not { } runFrom || FilesOf(candidate, context) is not { } files) return null;
            var failures = CounterexampleReplay.For(context.Finding, inputs.FailedNow);
            var (status, said, _) = await CounterexampleReplay.RunAsync(failures, runFrom, [.. files.Select(file => (file.Source, file.Changed))], python, cancellationToken);
            outcome = (status, said);
        }
        else if (inputs.CallAgain is { } callAgain && ConfirmedCallOf(context.Finding) is { } confirmed)
        {
            // The call is made from a copy of the finding's own file: the changes to it are written there.
            var inItsFile = candidate.Changes.Where(change => string.Equals(Path.GetFullPath(change.File), Path.GetFullPath(context.Finding.File), StringComparison.OrdinalIgnoreCase)).ToList();
            if (inItsFile.Count == 0) return null;
            outcome = await callAgain(confirmed, inItsFile, cancellationToken) switch
            {
                { Outcome: Analysis.Dynamic.RunAgainOutcome.StillFails } called => (VerificationStatus.Failed, called.Said),
                { Outcome: Analysis.Dynamic.RunAgainOutcome.RunsToItsEnd } called => (VerificationStatus.Passed, called.Said),
                { Outcome: Analysis.Dynamic.RunAgainOutcome.FailsOtherwise } called => (VerificationStatus.Inconclusive, called.Said),
                { } called => (VerificationStatus.NotRun, called.Said),
                null => null,
            };
        }

        if (outcome is { } settled) _replayed[candidate.CandidateId] = settled;
        return outcome;
    }

    public async Task<FixEvidence> CheckAsync(
        RepairCandidate candidate, FixContext context, bool isTheFindingsOwn, CancellationToken cancellationToken, bool replayAlreadyRun = false)
    {
        var finding = context.Finding;
        var record = FixVerificationRecord.Empty;
        var newProblems = 0;

        FixEvidence Finished()
        {
            var (status, because) = CandidateRanking.StatusOf(candidate, record, finding.Contested is not null);
            return new FixEvidence(candidate, record, status, because, inputs.History?.RecordOf(candidate.RuleId))
            {
                NewProblems = newProblems,
                IsTheFindingsOwn = isTheFindingsOwn,
            };
        }

        // 1. The changes still fit the files as they are now - each where it was, or found again by the code round it.
        if (candidate.Patch is not { } patch)
        {
            record = record.With(FixStage.PatchApplies, VerificationStatus.Failed, candidate.NotMadeExact ?? "its change does not fit the file as it is");
            return Finished();
        }

        if (FilesOf(candidate, context) is not { Count: > 0 } files)
        {
            record = record.With(FixStage.PatchApplies, VerificationStatus.Failed, "its change does not fit the file as it was checked");
            return Finished();
        }

        var (applies, appliesSaid) = PatchFits(patch);
        record = record.With(FixStage.PatchApplies, applies, appliesSaid);
        if (applies == VerificationStatus.Failed) return Finished();

        var main = files[0];
        var mainChange = WholeFileChange(main.Source, main.Changed, candidate.Main);
        var language = LanguageFixAdapters.For(main.Source.Path);

        // 2. The file still reads as its language: Roslyn for C#, and Axiom's own readers for the languages it reads.
        CodeReading? before = null, after = null;
        if (inputs.ReadAsItIs is { } readAsItIs && inputs.ReadProgram is { } readProgram)
        {
            before = await readAsItIs(main.Source);

            // The reading with the change is only ever set beside the one without it, so it is not made when there is none -
            // as for a file read in parts, which reading whole would need the memory reading it in parts saves.
            if (before is not null)
                after = await FixEffects.ReadAsync(main.Source, main.Changed, files2 => readProgram(files2, cancellationToken), cancellationToken, inputs.LargeReadingsWaitFor);
        }

        var parsed = files.Select(file => LanguageFixAdapters.For(file.Source.Path).Parse(SourceEdits.TextOf(file.Source), SourceEdits.TextOf(file.Source, file.Changed)))
            .ToList();
        if (parsed.All(outcome => outcome is not null))
        {
            var worse = parsed.FirstOrDefault(outcome => !outcome!.ReadsAsWellAsBefore);
            record = record.With(FixStage.Parses, worse is null ? VerificationStatus.Passed : VerificationStatus.Failed, worse is null
                ? $"{language.Language}'s parser reads {Names(files)} with no more syntax errors than without the change"
                : $"{language.Language}'s parser finds more syntax errors with the change: {worse.FirstNewError}");
        }
        else if (before is { AnalysesRead: true } && after is not null)
        {
            var readsLessWell = !after.AnalysesRead || after.PartsNotRead > before.PartsNotRead;
            record = record.With(FixStage.Parses, readsLessWell ? VerificationStatus.Failed : VerificationStatus.Passed, readsLessWell
                ? $"Axiom's reader could read less of {Path.GetFileName(main.Source.Path)} with the change than without it"
                : $"Axiom's reader reads {Path.GetFileName(main.Source.Path)} as well with the change as without it");
        }

        // 3. A copy builds - what the check found of the finding's own fix, else a compile of each changed file now.
        record = await CompilesAsync(record, candidate, files, isTheFindingsOwn ? finding.Verified : null, finding.Error, cancellationToken);

        // 4. The problem is no longer found, by what found it: a run for a failure, the code-reading checks for the rest.
        CheckingVerification? copyRun = null;
        if (finding.Error is not null)
        {
            if (isTheFindingsOwn && finding.Verified.ResultOf(VerificationStage.Ran) is not null)
            {
                record = FromCheck(record, FixStage.FindingGone, finding.Verified, VerificationStage.Ran);
            }
            else if (inputs.CodeOnly || inputs.RunFrom is null)
            {
                record = record.With(FixStage.FindingGone, VerificationStatus.NotRun, "a check of the code alone runs nothing, so the failure was not run again");
            }
            else if (!TakeRun())
            {
                record = record.With(FixStage.FindingGone, VerificationStatus.NotRun, NoRunsLeft);
            }
            else
            {
                copyRun = await FixRun.CheckFilesAsync(CheckingVerification.NotTested, [.. files.Select(file => (file.Source, file.Changed))], finding.Error,
                    inputs.Expected, cancellationToken, inputs.RunFrom, inputs.Typed, finding.CarriedOn);
                record = FromCheck(record, FixStage.FindingGone, copyRun, VerificationStage.Ran);
            }
        }
        else if (before is not null && after is not null && finding.Line is { } line)
        {
            var (firstChanged, lastChanged, shift) = FixEffects.ChangedLines(mainChange, main.Source);
            var asItIs = before.Found.Contains(new CodeFindingPlace(finding.RuleId, line));
            if (!asItIs)
            {
                record = record.With(FixStage.FindingGone, VerificationStatus.NotRun,
                    $"reading {Path.GetFileName(main.Source.Path)} on its own does not find it as it is either - it was found through the whole program - so the reading says nothing of it");
            }
            else
            {
                var stillThere = line >= firstChanged && line <= lastChanged
                    ? after.Found.Any(place => place.RuleId == finding.RuleId && place.Line >= firstChanged && place.Line <= lastChanged + shift)
                    : after.Found.Contains(new CodeFindingPlace(finding.RuleId, line < firstChanged ? line : line + shift));
                record = record.With(FixStage.FindingGone, stillThere ? VerificationStatus.Failed : VerificationStatus.Passed, stillThere
                    ? $"the check that found it still finds it in {Path.GetFileName(main.Source.Path)} with the change"
                    : $"the check that found it no longer finds it in {Path.GetFileName(main.Source.Path)} with the change");
            }
        }

        // 5. Nothing new is found in the file with the change.
        var impact = isTheFindingsOwn && finding.FixImpact is { } measured ? measured
            : before is not null && after is not null ? FixEffects.ImpactOf(mainChange, main.Source, before, after)
            : null;
        if (impact is { ReadsLessWell: false })
        {
            newProblems = impact.Brought.Count;
            record = record.With(FixStage.NoNewFindings, newProblems == 0 ? VerificationStatus.Passed : VerificationStatus.Failed, newProblems == 0
                ? $"the code-reading checks find nothing in {Path.GetFileName(main.Source.Path)} with the change that they did not find without it"
                : $"with the change, the code-reading checks also find: {string.Join("; ", impact.Brought.Take(2).Select(problem => $"line {problem.Line}: {problem.Said.TrimEnd('.')}"))}");
        }

        // 6. The program's own tests that use the changed files, run with it and without it.
        record = await ExistingTestsAsync(record, files, cancellationToken);

        // 7. A sort or search Axiom recognised, called again on its own lists with the change.
        if (finding.RuleId.StartsWith("algorithm-", StringComparison.Ordinal)) record = await GeneratedTestsAsync(record, context, main, cancellationToken);

        // 8. The calls that broke the line in this check, made again with the change.
        var failures = CounterexampleReplay.For(finding, inputs.FailedNow);
        var languageName = context.Request.Language;
        if (replayAlreadyRun && _replayed.TryGetValue(candidate.CandidateId, out var replayed))
        {
            record = record.With(FixStage.CounterexampleReplayed, replayed.Status, replayed.Said);
        }
        else if (failures.Count > 0 || ConfirmedCallOf(finding) is not null)
        {
            if (inputs.CodeOnly || !CanReplay(finding, languageName))
                record = record.With(FixStage.CounterexampleReplayed, VerificationStatus.NotRun, "a check of the code alone runs nothing");
            else if (!TakeRun())
                record = record.With(FixStage.CounterexampleReplayed, VerificationStatus.NotRun, NoRunsLeft);
            else if (await ReplayAsync(candidate, context, cancellationToken) is { } outcome)
                record = record.With(FixStage.CounterexampleReplayed, outcome.Status, outcome.Said);
        }
        else if (finding.Witness is { Length: > 0 })
        {
            record = record.With(FixStage.CounterexampleReplayed, VerificationStatus.NotRun, Analysis.Dynamic.CalledAgain.CanBeIn(finding.File)
                ? "no call with the values worked out to break this line failed when this check ran it, so none is made again"
                : $"Axiom does not call the functions of a {languageName} program, so no call that broke the code is made again");
        }

        // 9. The contracts and asserts of the function it changes, proven again with the change.
        record = await ContractsAsync(record, context, main, cancellationToken);

        // 10. What the program prints, beside what the person said it should.
        record = await ExpectedOutputAsync(record, files, isTheFindingsOwn ? finding.Verified : null, copyRun, cancellationToken);

        return Finished();
    }

    /// <summary>One changed file: the file as it was checked, and its lines with every change of the candidate to it made.</summary>
    internal sealed record ChangedFile(SourceFile Source, IReadOnlyList<string> Changed);

    /// <summary>Every file a candidate changes - the finding's own first - with its changes made, bottom up; null when one does not fit.</summary>
    internal IReadOnlyList<ChangedFile>? FilesOf(RepairCandidate candidate, FixContext context)
    {
        var files = new List<ChangedFile>();
        foreach (var group in candidate.Changes.GroupBy(change => Path.GetFullPath(change.File), StringComparer.OrdinalIgnoreCase))
        {
            var source = string.Equals(group.Key, context.Source.Path, StringComparison.OrdinalIgnoreCase) ? context.Source : inputs.FileOf(group.Key);
            if (source is null) return null;

            var lines = source.Lines;
            foreach (var change in group.OrderByDescending(change => change.StartLine))
            {
                var next = change.ApplyTo(new SourceFile
                {
                    Path = source.Path, Lines = lines, LineEnding = source.LineEnding, EndsWithNewline = source.EndsWithNewline, HasByteOrderMark = source.HasByteOrderMark,
                });
                if (next is null) return null;
                lines = next;
            }

            files.Add(new ChangedFile(source, lines));
        }

        return files;
    }

    /// <summary>
    /// The change to a file as one line-based change from its first line to its last: what was changed is worked out again by
    /// leaving out the lines the two share at either end, so this stands for any number of changes to the file.
    /// </summary>
    private static LocalFix WholeFileChange(SourceFile source, IReadOnlyList<string> changed, LocalFix like) => like with
    {
        File = source.Path,
        StartLine = 1,
        RemoveCount = source.Count,
        NewLines = changed,
    };

    /// <summary>Whether every change of the patch still fits its file as it is on disk now.</summary>
    private static (VerificationStatus Status, string Said) PatchFits(SourcePatch patch)
    {
        var moved = 0;
        foreach (var file in patch.Files)
        {
            if (SourceFile.Read(file) is not { } now) return (VerificationStatus.Failed, $"{Path.GetFileName(file)} could not be read now");
            var edits = patch.Edits.Where(edit => string.Equals(edit.FilePath, file, StringComparison.OrdinalIgnoreCase)).ToList();
            var (changed, whyNot, movedHere) = SourceEdits.Apply(SourceEdits.TextOf(now), edits);
            if (changed is null) return (VerificationStatus.Failed, $"in {Path.GetFileName(file)}, {whyNot}");
            moved += movedHere;
        }

        var level = $"a change to {patch.LevelSaid}";
        return (VerificationStatus.Passed, moved == 0
            ? $"{level}: each part finds the code it expects, where it expects it"
            : $"{level}: {moved} {(moved == 1 ? "part was" : "parts were")} found again by the code round {(moved == 1 ? "it" : "them")}, as the file changed after the check");
    }

    /// <summary>A stage of the check's own verification of a fix, as one of the fix engine's - skipped said as not run.</summary>
    private static FixVerificationRecord FromCheck(FixVerificationRecord record, FixStage stage, CheckingVerification verified, VerificationStage from)
    {
        if (verified.Steps.FirstOrDefault(step => step.Stage == from) is not { } step) return record;
        if (stage == FixStage.FindingGone && step.OtherErrorsLeft is not null)
            return record.With(stage, VerificationStatus.Passed, "the compiler no longer reports this error for a copy with the change");

        var status = step.Result switch
        {
            StageResult.Passed => VerificationStatus.Passed,
            StageResult.Failed => VerificationStatus.Failed,
            StageResult.Inconclusive => VerificationStatus.Inconclusive,
            _ => VerificationStatus.NotRun,
        };
        return record.With(stage, status, LowerFirst(step.Detail.TrimEnd('.')));
    }

    private async Task<FixVerificationRecord> CompilesAsync(
        FixVerificationRecord record, RepairCandidate candidate, IReadOnlyList<ChangedFile> files, CheckingVerification? ownVerified, ParsedError? mended,
        CancellationToken cancellationToken)
    {
        // The finding's own fix was compiled, or run in a copy that had to be built first, by the check itself.
        if (ownVerified?.ResultOf(VerificationStage.Compiled) is not null) return FromCheck(record, FixStage.Compiles, ownVerified, VerificationStage.Compiled);
        if (ownVerified?.ResultOf(VerificationStage.Ran) == StageResult.Passed && Builds(candidate.Main.File))
            return record.With(FixStage.Compiles, VerificationStatus.Passed, "the copy it was run in built");

        if (inputs.Compile is not { } compile || !files.Any(file => CompileCheck.CanCheck(file.Source.Path))) return record;

        var outcomes = new List<(VerificationStatus Status, string Said)>();
        foreach (var file in files.Where(file => CompileCheck.CanCheck(file.Source.Path)))
        {
            var change = candidate.Changes.Count(each => string.Equals(Path.GetFullPath(each.File), file.Source.Path, StringComparison.OrdinalIgnoreCase)) == 1
                ? candidate.Changes.First(each => string.Equals(Path.GetFullPath(each.File), file.Source.Path, StringComparison.OrdinalIgnoreCase))
                : WholeFileChange(file.Source, file.Changed, candidate.Main);
            var checkedNow = FromCheck(FixVerificationRecord.Empty, FixStage.Compiles, await compile(file.Source, change, mended, cancellationToken), VerificationStage.Compiled);
            if (checkedNow.OutcomeOf(FixStage.Compiles) is { } outcome) outcomes.Add((outcome.Status, outcome.Detail));
        }

        if (outcomes.Count == 0) return record;
        var failed = outcomes.FirstOrDefault(outcome => outcome.Status == VerificationStatus.Failed);
        var unsettled = outcomes.FirstOrDefault(outcome => outcome.Status == VerificationStatus.Inconclusive);
        return failed.Said is not null ? record.With(FixStage.Compiles, VerificationStatus.Failed, failed.Said)
            : unsettled.Said is not null ? record.With(FixStage.Compiles, VerificationStatus.Inconclusive, unsettled.Said)
            : outcomes.All(outcome => outcome.Status == VerificationStatus.NotRun) ? record.With(FixStage.Compiles, VerificationStatus.NotRun, outcomes[0].Said)
            : record.With(FixStage.Compiles, VerificationStatus.Passed, string.Join("; ", outcomes.Where(outcome => outcome.Status == VerificationStatus.Passed).Select(outcome => outcome.Said)));
    }

    private async Task<FixVerificationRecord> ExistingTestsAsync(FixVerificationRecord record, IReadOnlyList<ChangedFile> files, CancellationToken cancellationToken)
    {
        var root = ProgramCopy.RootOf(inputs.RunFrom ?? files[0].Source.Path);
        var testFiles = ProgramTests.Of(ProgramTests.SearchRootOf(root), [.. files.Select(file => file.Source.Path)]);
        if (testFiles.Count == 0)
            return record.With(FixStage.ExistingTests, VerificationStatus.NotRun, $"no file of tests Axiom can run uses {Names(files)}");
        if (inputs.CodeOnly) return record.With(FixStage.ExistingTests, VerificationStatus.NotRun, "a check of the code alone runs nothing");
        if (!TakeRun()) return record.With(FixStage.ExistingTests, VerificationStatus.NotRun, NoRunsLeft);

        var changed = files.Select(file => (file.Source.Path, file.Source.Render(file.Changed))).ToList();
        var compared = new List<TestComparison>();
        foreach (var testFile in testFiles)
            compared.Add(await ProgramTests.CompareAsync(ProgramTests.RunRootOf(testFile, root), testFile, changed, TestRunTimeout, _testsAsItIs, cancellationToken));

        var said = string.Join("; ", compared.Select(comparison => comparison.Said));
        var status = compared.Any(comparison => comparison.Status == VerificationStatus.Failed) ? VerificationStatus.Failed
            : compared.Any(comparison => comparison.Status == VerificationStatus.Inconclusive) ? VerificationStatus.Inconclusive
            : compared.All(comparison => comparison.Status == VerificationStatus.NotRun) ? VerificationStatus.NotRun
            : VerificationStatus.Passed;
        return record.With(FixStage.ExistingTests, status, said);
    }

    private async Task<FixVerificationRecord> GeneratedTestsAsync(FixVerificationRecord record, FixContext context, ChangedFile main, CancellationToken cancellationToken)
    {
        if (inputs.CodeOnly || inputs.AlgorithmRuntime is not { } runtime || inputs.ReadProgram is null || context.Request.SymbolId is not { } function)
            return record.With(FixStage.GeneratedTests, VerificationStatus.NotRun, "nothing here can call it on Axiom's own lists");
        if (!TakeRun()) return record.With(FixStage.GeneratedTests, VerificationStatus.NotRun, NoRunsLeft);

        return await WithCopyReadAsync(main, cancellationToken, async (program, copy) =>
        {
            var recognised = AlgorithmRecognition.Of(program).Where(seen => seen.Function == function && SamePath(seen.File, copy)).ToList();
            if (recognised.Count == 0)
                return record.With(FixStage.GeneratedTests, VerificationStatus.NotRun,
                    $"with the change, Axiom no longer recognises `{function}` as the algorithm it was, so it was not called");

            var tried = await AlgorithmTrial.TryAsync(recognised, program, runtime, cancellationToken, inputs.Java);
            var wrong = tried.Findings.FirstOrDefault(found => found.RuleId.StartsWith("algorithm-", StringComparison.Ordinal));
            return record.With(FixStage.GeneratedTests, wrong is null ? VerificationStatus.Passed : VerificationStatus.Failed, wrong is null
                ? $"Axiom called `{function}` on its own lists with the change, as a {recognised[0].Algorithm}, and found nothing wrong"
                : $"called on Axiom's own lists with the change, `{function}` still went wrong: {(wrong.Found ?? wrong.Title).TrimEnd('.')}");
        }) ?? record.With(FixStage.GeneratedTests, VerificationStatus.NotRun, "the file could not be read with the change");
    }

    private async Task<FixVerificationRecord> ContractsAsync(FixVerificationRecord record, FixContext context, ChangedFile main, CancellationToken cancellationToken)
    {
        if (context.Function is not { } function || inputs.ReadProgram is null) return record;
        var name = function.FullName;
        var proofsBefore = inputs.Proofs.Where(proof => proof.Function == name && SamePath(proof.Span.File, main.Source.Path)).ToList();
        if (proofsBefore.Count == 0) return record;

        return await WithCopyReadAsync(main, cancellationToken, (program, _) =>
        {
            var proofsAfter = PropertyProver.Prove(program, new SourceText(), solver: ExternalSolver.OnThisComputer).Proofs.Where(proof => proof.Function == name).ToList();
            var lost = new List<string>();
            var mended = new List<string>();
            var unsettled = new List<string>();
            foreach (var was in proofsBefore)
            {
                var now = proofsAfter.FirstOrDefault(proof => proof.Kind == was.Kind && proof.Written == was.Written);
                if (now is null)
                {
                    unsettled.Add($"`{was.Written}` is no longer there to prove");
                    continue;
                }

                if (was.Outcome == ProofOutcome.Proven && now.Outcome == ProofOutcome.Counterexample) lost.Add($"`{was.Written}` was proven and is now broken");
                else if (was.Outcome == ProofOutcome.Proven && now.Outcome != ProofOutcome.Proven) unsettled.Add($"`{was.Written}` was proven and is now {now.OutcomeWord.ToLowerInvariant()}");
                else if (was.Outcome == ProofOutcome.Counterexample && now.Outcome == ProofOutcome.Proven) mended.Add($"`{was.Written}` was broken and is now proven");
            }

            var proven = proofsAfter.Count(proof => proof.Outcome == ProofOutcome.Proven);
            var status = lost.Count > 0 ? VerificationStatus.Failed : unsettled.Count > 0 ? VerificationStatus.Inconclusive : VerificationStatus.Passed;
            var said = lost.Count > 0 ? string.Join("; ", lost)
                : unsettled.Count > 0 ? string.Join("; ", unsettled)
                : mended.Count > 0 ? string.Join("; ", mended)
                : $"the {proofsBefore.Count} {(proofsBefore.Count == 1 ? "property" : "properties")} `{IrText.AsWritten(name)}` states came out as they did without the change ({proven} proven)";
            return Task.FromResult(record.With(FixStage.ContractsHold, status, said));
        }) ?? record.With(FixStage.ContractsHold, VerificationStatus.NotRun, "the file could not be read with the change");
    }

    private async Task<FixVerificationRecord> ExpectedOutputAsync(
        FixVerificationRecord record, IReadOnlyList<ChangedFile> files, CheckingVerification? ownVerified, CheckingVerification? copyRun,
        CancellationToken cancellationToken)
    {
        if (inputs.Expected is not { IsEmpty: false } expected)
            return record.With(FixStage.ExpectedOutput, VerificationStatus.NotRun, "you did not say what the program should print");

        var verified = copyRun ?? (ownVerified?.ResultOf(VerificationStage.MatchedExpectedOutput) is not null ? ownVerified : null);
        if (verified is null)
        {
            if (inputs.CodeOnly || inputs.RunFrom is null) return record.With(FixStage.ExpectedOutput, VerificationStatus.NotRun, "a check of the code alone runs nothing");
            if (!TakeRun()) return record.With(FixStage.ExpectedOutput, VerificationStatus.NotRun, NoRunsLeft);
            verified = await FixRun.CheckFilesAsync(CheckingVerification.NotTested, [.. files.Select(file => (file.Source, file.Changed))], null, expected,
                cancellationToken, inputs.RunFrom, inputs.Typed);
        }

        if (verified.ResultOf(VerificationStage.MatchedExpectedOutput) is not null) return FromCheck(record, FixStage.ExpectedOutput, verified, VerificationStage.MatchedExpectedOutput);

        // The copy never got as far as its output: it did not build, or it stopped with an error, before it printed it all.
        return verified.Steps.FirstOrDefault(step => step.Stage == VerificationStage.Ran) is { Result: StageResult.Failed } ran
            ? record.With(FixStage.ExpectedOutput, VerificationStatus.Failed, LowerFirst(ran.Detail.TrimEnd('.')))
            : FromCheck(record, FixStage.ExpectedOutput, verified, VerificationStage.Ran);
    }

    /// <summary>Reads a copy of the changed file with its language's reader, and gives what <paramref name="use"/> makes of it; null when it cannot be read.</summary>
    private async Task<FixVerificationRecord?> WithCopyReadAsync(
        ChangedFile file, CancellationToken cancellationToken, Func<IrProgram, string, Task<FixVerificationRecord>> use)
    {
        var folder = Path.Combine(FixRun.Root, Guid.NewGuid().ToString("N")[..12]);
        try
        {
            Directory.CreateDirectory(folder);
            var copy = Path.Combine(folder, Path.GetFileName(file.Source.Path));
            await File.WriteAllBytesAsync(copy, file.Source.Render(file.Changed), cancellationToken);
            if (inputs.ReadProgram!([copy], cancellationToken) is not { } reading || await reading is not { NotRead: null } program) return null;
            return await use(program, copy);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
        finally
        {
            try
            {
                if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }

    /// <summary>Whether a copy of a program in this file's language is built before it runs.</summary>
    private static bool Builds(string file) =>
        CompiledLanguages.Handles(Path.GetExtension(file)) || Path.GetExtension(file).ToLowerInvariant() is ".java" or ".cs" or ".go" or ".rs" or ".scala" or ".kt" or ".swift" or ".ml" or ".dart" or ".f90";

    private static string Names(IReadOnlyList<ChangedFile> files) =>
        files.Count == 1 ? Path.GetFileName(files[0].Source.Path) : string.Join(", ", files.Select(file => Path.GetFileName(file.Source.Path)));

    private static bool SamePath(string? first, string? second) =>
        first is not null && second is not null && string.Equals(Path.GetFullPath(first), Path.GetFullPath(second), StringComparison.OrdinalIgnoreCase);

    private static string LowerFirst(string text) => text.Length > 1 && char.IsUpper(text[0]) && !char.IsUpper(text[1]) ? char.ToLowerInvariant(text[0]) + text[1..] : text;
}
