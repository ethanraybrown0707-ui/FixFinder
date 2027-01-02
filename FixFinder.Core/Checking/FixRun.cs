using FixFinder.Core.Execution;
using FixFinder.Core.LocalFixes;
using FixFinder.Core.Logic;
using FixFinder.Core.Parsing;
using FixFinder.Core.Parsing.Parsers;

namespace FixFinder.Core.Checking;

/// <summary>
/// Runs a copy of the program with a proposed fix in it, to find out whether the failure it was meant to fix happens
/// again - and, where the person said what the program should print, whether it prints it.
/// </summary>
/// <remarks>
/// The copy is the whole point. Finding out whether a fix works means running the program, and running the person's
/// own file would mean writing the fix into it first, which FixFinder does only when the person presses Apply this fix -
/// and OneClickFix offers that only for a fix whose copy here printed what the person said the program should print.
/// Everything here happens in a folder under the temporary directory, which is deleted afterwards whatever the outcome.
/// </remarks>
public static class FixRun
{
    internal static string Root => Path.Combine(Path.GetTempPath(), "FixFinder-run");

    /// <summary>
    /// Tries the fix for real and records what that showed, leaving <paramref name="sofar"/> as it was if it could not
    /// be tried at all.
    /// </summary>
    /// <param name="program">
    /// The file the program is run from - the one chosen - when the fix is in another of its files, such as a class it
    /// uses: the copy of the program is run from there, with the fixed file in its place. Null runs the fixed file itself.
    /// </param>
    /// <param name="typed">
    /// What was typed into the program when it failed: a copy run with nothing typed would stop at its first read, before it
    /// reached what the fix changed, so the plain run is given the same.
    /// </param>
    /// <param name="carriedOn">
    /// Whether the program printed the original error and carried on past it, rather than stopping on it - a PHP warning, an
    /// error PowerShell printed - so the copy's run is said as printing it again, or not.
    /// </param>
    public static async Task<Verification> CheckAsync(
        Verification sofar,
        SourceFile source,
        LocalFix fix,
        ParsedError? original,
        ExpectedBehaviour? expected,
        CancellationToken cancellationToken,
        string? program = null,
        string? typed = null,
        bool carriedOn = false)
    {
        if (fix.ApplyTo(source) is not { } changed) return sofar;
        return await CheckFilesAsync(sofar, [(source, changed)], original, expected, cancellationToken, program ?? source.Path, typed, carriedOn);
    }

    /// <summary>
    /// Tries a change to one or more of the program's files for real - a copy of the program made once, every changed file
    /// written into it - and records what that showed, leaving <paramref name="sofar"/> as it was if it could not be tried.
    /// </summary>
    /// <param name="runFrom">The file the program is run from, whichever of its files are changed.</param>
    public static async Task<Verification> CheckFilesAsync(
        Verification sofar,
        IReadOnlyList<(SourceFile Source, IReadOnlyList<string> Changed)> files,
        ParsedError? original,
        ExpectedBehaviour? expected,
        CancellationToken cancellationToken,
        string runFrom,
        string? typed = null,
        bool carriedOn = false)
    {
        var folder = Path.Combine(Root, Guid.NewGuid().ToString("N")[..12]);
        string? copy = null;

        try
        {
            Directory.CreateDirectory(folder);

            (copy, var copiedWhole) = CopyProgram(runFrom, folder);

            foreach (var (source, changed) in files)
            {
                var fixedCopy = Path.GetFullPath(source.Path).Equals(Path.GetFullPath(runFrom), StringComparison.OrdinalIgnoreCase) ? copy
                    : copiedWhole ? ProgramCopy.InCopy(ProgramCopy.RootOf(runFrom), source.Path, folder)
                    : Path.Combine(folder, Path.GetFileName(source.Path));

                await File.WriteAllBytesAsync(fixedCopy, source.Render(changed), cancellationToken);
            }

            var plan = TargetFactory.FromFile(copy);
            if (!plan.Ok || plan.Spec is null)
            {
                return sofar.With(VerificationStage.Ran, StageResult.Skipped, "There was nothing on this machine to run it with.");
            }

            return await JudgeAsync(sofar, plan, original, expected, cancellationToken, typed, carriedOn, files is [var only] ? only : null);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return sofar.With(VerificationStage.Ran, StageResult.Skipped, "A copy to try the change on could not be made.");
        }
        finally
        {
            try
            {
                if (copy is not null && CompiledLanguages.Handles(Path.GetExtension(copy)))
                {
                    var build = CompiledLanguages.OutputDirectory(copy);
                    if (Directory.Exists(build)) Directory.Delete(build, recursive: true);
                }

                Directory.Delete(folder, recursive: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            finally
            {
                ProgramCopy.Forget(folder);
            }
        }
    }

    /// <summary>
    /// Runs a copy of the program with <paramref name="changed"/> in place of <paramref name="source"/>'s lines - built first,
    /// for a language that is built - and gives back the run: what it printed and the error it stopped with. Null when the
    /// copy could not be made, built or started, so nothing is read from a run that did not happen.
    /// </summary>
    /// <param name="program">The file the program is run from, which may be another of its files than <paramref name="source"/>.</param>
    /// <param name="typed">What was typed into the program when it failed, so the copy reaches the same lines.</param>
    /// <param name="withCrashReport">
    /// Whether the copy is built with Axiom's crash report - for a C program, which Windows stops without a word - so its run
    /// says where it stopped too. When it cannot be - gcc is not what builds it here - nothing is run, and null is given back.
    /// </param>
    internal static Task<TargetRunResult?> RunChangedAsync(
        SourceFile source, IReadOnlyList<string> changed, string program, string? typed, CancellationToken cancellationToken, bool withCrashReport = false) =>
        WithChangedCopyAsync(source, changed, program, cancellationToken, withCrashReport, async (runner, start) =>
        {
            var run = await runner.RunAsync(string.IsNullOrEmpty(typed) ? start : start.WithInput(typed), cancellationToken);
            return run.Outcome is RunOutcome.LaunchFailed or RunOutcome.Cancelled ? null : run;
        });

    /// <summary>
    /// Makes and builds the copy as <see cref="RunChangedAsync"/> does, once, and gives back what <paramref name="use"/> makes
    /// of it - which may run it as often as it needs, each time with what it wants to be different - before the copy is deleted.
    /// </summary>
    internal static async Task<T?> WithChangedCopyAsync<T>(
        SourceFile source, IReadOnlyList<string> changed, string program, CancellationToken cancellationToken, bool withCrashReport,
        Func<TargetRunner, TargetSpec, Task<T?>> use) where T : class
    {
        var folder = Path.Combine(Root, Guid.NewGuid().ToString("N")[..12]);
        string? copy = null;

        try
        {
            Directory.CreateDirectory(folder);

            (copy, var copiedWhole) = CopyProgram(program, folder);
            var changedCopy = Path.GetFullPath(source.Path).Equals(Path.GetFullPath(program), StringComparison.OrdinalIgnoreCase) ? copy
                : copiedWhole ? ProgramCopy.InCopy(ProgramCopy.RootOf(program), source.Path, folder)
                : Path.Combine(folder, Path.GetFileName(source.Path));

            await File.WriteAllBytesAsync(changedCopy, source.Render(changed), cancellationToken);

            var plan = TargetFactory.FromFile(copy);
            if (!plan.Ok || plan.Spec is null) return null;

            var (build, start) = (plan.Compile, plan.Spec);
            if (withCrashReport)
            {
                if (CompiledLanguages.PrepareSayingWhatStoppedIt(copy, plan.Spec) is not { } reported) return null;
                (build, start) = (reported.Compile, reported.Run);
            }

            var runner = new TargetRunner(new ParserRegistry());
            if (build is not null && (await runner.RunAsync(build, cancellationToken)).Outcome != RunOutcome.ExitedClean) return null;

            return await use(runner, start);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
        finally
        {
            try
            {
                if (copy is not null && CompiledLanguages.Handles(Path.GetExtension(copy)))
                {
                    var build = CompiledLanguages.OutputDirectory(copy);
                    if (Directory.Exists(build)) Directory.Delete(build, recursive: true);
                }

                Directory.Delete(folder, recursive: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            finally
            {
                ProgramCopy.Forget(folder);
            }
        }
    }

    /// <summary>
    /// Copies the program into <paramref name="folder"/> and says where the chosen file is in the copy, and whether the
    /// whole program came. The whole program comes, laid out as it is and with the files it reads, since a fix to one file
    /// of a program that will not run without the others - or without its scores.txt - cannot be tried on its own. When
    /// the program's folder holds more than a program's worth of files, its source files alone are copied, side by side.
    /// </summary>
    internal static (string ChosenInCopy, bool Whole) CopyProgram(string chosen, string folder)
    {
        var root = ProgramCopy.RootOf(chosen);
        if (ProgramCopy.TryCopyWhole(root, folder)) return (ProgramCopy.InCopy(root, chosen, folder), true);

        foreach (var beside in ProgramFiles.Of(chosen))
        {
            if (string.Equals(beside, chosen, StringComparison.OrdinalIgnoreCase)) continue;

            try { File.Copy(beside, Path.Combine(folder, Path.GetFileName(beside)), overwrite: true); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }

        ProgramCopy.Remember(folder, NotebookScript.FolderOfCode(chosen));
        return (Path.Combine(folder, Path.GetFileName(chosen)), false);
    }

    internal static async Task<Verification> JudgeAsync(
        Verification sofar, LaunchPlan plan, ParsedError? original, ExpectedBehaviour? expected, CancellationToken cancellationToken, string? typed = null,
        bool carriedOn = false, (SourceFile Source, IReadOnlyList<string> Lines)? changed = null)
    {
        var runner = new TargetRunner(new ParserRegistry());

        // A program in a compiled language is built before its copy can run: what runs is what that build made.
        if (plan.Compile is { } compile)
        {
            var build = await runner.RunAsync(compile, cancellationToken);

            if (build.Outcome is RunOutcome.LaunchFailed or RunOutcome.Cancelled or RunOutcome.TimedOut)
                return sofar.With(VerificationStage.Ran, StageResult.Skipped, "The copy could not be built here, so it was not run.");

            if (build.Outcome != RunOutcome.ExitedClean)
            {
                if (original is not null && ErrorsLeft.IsACompileError(original) && changed is var (source, lines))
                {
                    var before = await CompileCheck.RunAsync(source, source.Lines, null, cancellationToken);
                    var left = ErrorsLeft.OthersThan(original, before.Ran ? before.Errors : [], CompileCheck.ErrorsIn(new ParserRegistry(), build.Lines),
                        Path.GetFileName(source.Path), ErrorsLeft.Changed.Between(source.Lines, lines));
                    if (left is { } others)
                    {
                        return sofar.With(new VerificationStep(VerificationStage.Ran, StageResult.Inconclusive,
                            $"The copy no longer has this error. It has {ErrorsLeft.Said(others)}, so it does not build yet and was not run.") { OtherErrorsLeft = others });
                    }
                }

                return sofar.With(VerificationStage.Ran, StageResult.Failed,
                    build.Error is { } error ? $"The copy did not build: {Name(error)}." : "The copy did not build.");
            }
        }

        // One run per thing the person said the program should print, so every one of them is checked - and a single
        // plain run when they said nothing, because the failure is worth testing either way: given what was typed when it
        // failed, so a program that reads input reaches the line the fix changed.
        var wanted = expected is { IsEmpty: false } ? expected.Runs : [new ExpectedRun(string.IsNullOrEmpty(typed) ? null : typed, "")];
        var checkingOutput = expected is { IsEmpty: false };

        var mismatched = (string?)null;
        var askedForMore = false;

        foreach (var want in wanted)
        {
            var spec = want.Input is { } input ? plan.Spec!.WithInput(input) : plan.Spec!;
            var run = await runner.RunAsync(spec, cancellationToken);

            if (run.Outcome == RunOutcome.TimedOut)
            {
                return sofar.With(VerificationStage.Ran, StageResult.Inconclusive,
                    $"The copy was still going after {spec.Timeout.TotalSeconds:0} seconds, so nothing follows either way.");
            }

            // A copy that never started, or was stopped, showed nothing about the change either way.
            if (run.Outcome is RunOutcome.LaunchFailed or RunOutcome.Cancelled)
                return sofar.With(VerificationStage.Ran, StageResult.Skipped, "The copy could not be started, so it was not run.");

            // Going on until it asks for something nobody typed is going past where it stopped - or past a build that failed.
            if (run.Error is { } asked && original is not null && !Same(asked, original) &&
                Engine.FixFinderSession.AskedForInput(asked, run.Lines, spec.WorkingDirectory, nothingTyped: string.IsNullOrEmpty(spec.StandardInput)))
            {
                askedForMore = true;
                if (checkingOutput && mismatched is null && OutputComparison.Compare(OutputComparison.Printed(run), want.ExpectedOutput) is { } tooShort) mismatched = tooShort.Describe();
                continue;
            }

            // SQLite goes on past what it refuses, so a script may have several mistakes and a right change for one of them.
            if (original is { LanguageId: SqlErrorParser.Id } && changed is var (script, _))
            {
                var shown = await Sql.SqlRun.JudgeAsync(script, original, run.Lines, cancellationToken);
                if (shown.Result != StageResult.Passed) return sofar.With(shown);
                sofar = sofar.With(shown);
            }
            else if (run.Error is { } still)
            {
                return sofar.With(VerificationStage.Ran, StageResult.Failed, (Same(still, original), carriedOn) switch
                {
                    (true, false) => $"The copy still stopped with {Name(still)}.",
                    (true, true) => $"The copy still printed {Name(still)}.",
                    (false, false) => $"The copy stopped with a different error: {Name(still)}.",
                    (false, true) => $"The copy printed a different error: {Name(still)}.",
                });
            }

            // A crash the runtime printed nothing readable about is still a crash.
            if (run.Outcome == RunOutcome.Crashed)
                return sofar.With(VerificationStage.Ran, StageResult.Failed, $"The copy crashed{(run.ExitCode is { } code ? $", with exit code {code}" : "")}.");

            if (checkingOutput && mismatched is null && OutputComparison.Compare(OutputComparison.Printed(run), want.ExpectedOutput) is { } off)
            {
                mismatched = off.Describe();
            }
        }

        var ran = original is { LanguageId: SqlErrorParser.Id } && changed is not null ? sofar : sofar.With(VerificationStage.Ran, StageResult.Passed,
            askedForMore ? IsCompilersOwn(original!) ? "The copy built, and ran until it asked for something to be typed."
                : $"The copy did not stop with {Name(original!)} the way it did before, and ran until it asked for something to be typed."
            : original is null ? "The copy ran to the end without failing."
            : IsCompilersOwn(original) ? "The copy built, and ran without stopping with an error."
            : carriedOn ? $"The copy ran and did not print {Name(original)} the way it did before."
            : $"The copy ran and did not stop with {Name(original)} the way it did before.");

        if (!checkingOutput)
        {
            return ran.With(VerificationStage.MatchedExpectedOutput, StageResult.Skipped, "You did not say what it should print.");
        }

        return mismatched is null
            ? ran.With(VerificationStage.MatchedExpectedOutput, StageResult.Passed, "It printed what you said it should.")
            : ran.With(VerificationStage.MatchedExpectedOutput, StageResult.Failed, mismatched);
    }

    /// <summary>Whether an error is one the compiler gave while building the program - javac's, gcc's, C#'s - rather than one from running it.</summary>
    private static bool IsCompilersOwn(ParsedError error) =>
        error.ExceptionType == "compile error" || LocalFixes.LocalFixEngine.IsCompileError(error);

    /// <summary>Whether this is the failure the fix was meant to stop, judged by what the runtime called it.</summary>
    private static bool Same(ParsedError now, ParsedError? before) =>
        before is not null &&
        string.Equals(now.ShortExceptionType ?? now.ErrorCode, before.ShortExceptionType ?? before.ErrorCode, StringComparison.Ordinal);

    private static string Name(ParsedError error) =>
        error.ShortExceptionType ?? error.ErrorCode ?? error.Message ?? "the same error";
}
