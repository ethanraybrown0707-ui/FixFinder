using System.ComponentModel;
using System.Diagnostics;
using FixFinder.Core.Parsing;

namespace FixFinder.Core.Execution;

/// <summary>Launches the target program and captures everything it writes to stdout and stderr.</summary>
public sealed partial class TargetRunner
{
    public event Action<CapturedLine>? LineCaptured;

    public event Action<string>? Log;

    // A grandchild process that inherited the pipes can hold them open long after the program itself exits.
    private static readonly TimeSpan StreamCloseGrace = TimeSpan.FromSeconds(5);

    private const double ReplacementCharWarningRatio = 0.005;

    private readonly ParserRegistry _parsers;

    public TargetRunner(ParserRegistry? parsers = null) => _parsers = parsers ?? new ParserRegistry();

    public IReadOnlyList<string> SourceRoots { get; set; } = [];

    /// <summary>A time as a sentence says it: "6 minutes", "1 minute", "45 seconds".</summary>
    private static string Said(TimeSpan time) =>
        time.TotalMinutes >= 1 ? $"{time.TotalMinutes:0.#} minute{(time.TotalMinutes == 1 ? "" : "s")}" : $"{time.TotalSeconds:0.#} seconds";

    public async Task<TargetRunResult> RunAsync(TargetSpec spec, CancellationToken cancellationToken)
    {
        // A web page or a stylesheet - a Sass one too - is only ever read, and so is a JSX file, or JavaScript with JSX in it:
        // whatever asks for one to be run, it is not started.
        if (Web.WebSources.IsWeb(spec.ExecutablePath) || Web.SassModules.IsScss(spec.ExecutablePath) || Analysis.Frontends.JsxReader.HoldsJsx(spec.ExecutablePath) ||
            Web.VueFile.IsVue(spec.ExecutablePath))
        {
            var onlyRead = Analysis.Frontends.JsxReader.IsJsx(spec.ExecutablePath) ? "A JSX file is read as it was saved, never run."
                : Web.VueFile.IsVue(spec.ExecutablePath) ? "A Vue component is read as it was saved, never compiled or run."
                : Analysis.Frontends.JsxReader.HoldsJsx(spec.ExecutablePath) ? "JavaScript with JSX written in it is read as it was saved, never run."
                : "A web page or a stylesheet is read as it was saved, never run.";
            return new TargetRunResult { Outcome = RunOutcome.LaunchFailed, Lines = [], Duration = TimeSpan.Zero, LaunchError = onlyRead, Explanation = onlyRead };
        }

        // SQL is run in the SQLite that is a part of Windows, inside Axiom, and no program is started.
        if (Sql.SqlProgram.IsSql(spec.ExecutablePath)) return await Sql.SqlRun.RunAsync(spec, _parsers, LineCaptured, cancellationToken);

        // What go run and dotnet run would build inside the run's time is built first, on its own: what it prints is not the
        // program's, so it is not passed on, and a build that fails is left for the run to report as it always has.
        if (spec.BuildFirst is { } build)
        {
            Log?.Invoke($"Building it first: {build.DisplayCommandLine}");
            var built = await new TargetRunner(_parsers).RunAsync(build, cancellationToken);
            if (built.Outcome == RunOutcome.Cancelled) return built;

            if (built.Outcome == RunOutcome.TimedOut)
            {
                var reason = $"Building it took longer than {Said(build.Timeout)}, so it was stopped before it ran.";
                Log?.Invoke(reason);
                return new TargetRunResult { Outcome = RunOutcome.LaunchFailed, Lines = [], Duration = built.Duration, LaunchError = reason, Explanation = reason };
            }
        }

        var lines = new List<CapturedLine>();
        var linesLock = new object();
        var stopwatch = Stopwatch.StartNew();
        var sequence = 0;

        var stdOutClosed = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var stdErrClosed = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);

        void Receive(DataReceivedEventArgs e, StreamKind kind, TaskCompletionSource<bool> closed)
        {
            if (e.Data is null)
            {
                closed.TrySetResult(true);
                return;
            }

            var line = new CapturedLine(Interlocked.Increment(ref sequence), kind, e.Data, stopwatch.Elapsed);
            lock (linesLock) lines.Add(line);
            LineCaptured?.Invoke(line);
        }

        using var process = new Process { StartInfo = BuildStartInfo(spec), EnableRaisingEvents = true };

        process.OutputDataReceived += (_, e) => Receive(e, StreamKind.StdOut, stdOutClosed);
        process.ErrorDataReceived += (_, e) => Receive(e, StreamKind.StdErr, stdErrClosed);

        Log?.Invoke($"Launching: {spec.DisplayCommandLine}");
        Log?.Invoke($"Working directory: {spec.WorkingDirectory}");

        ProgramJob? held = null;
        try
        {
            process.Start();

            // Ended with FixFinder if FixFinder is closed, or stops, in the middle of the run - which nothing else would.
            held = ProgramJob.Hold(process);
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or PlatformNotSupportedException)
        {
            stopwatch.Stop();
            var reason = DescribeLaunchFailure(ex, spec);
            Log?.Invoke($"Launch failed: {reason}");

            return new TargetRunResult
            {
                Outcome = RunOutcome.LaunchFailed,
                Lines = [],
                Duration = stopwatch.Elapsed,
                LaunchError = reason,
                Explanation = reason,
            };
        }

        // Closed as the run ends, after the program has ended, which ends anything it left running.
        using var job = held;

        process.BeginOutputReadLine();
        process.BeginErrorReadLine();

        try
        {
            if (spec.StandardInput is { Length: > 0 } typed)
            {
                var text = typed.ReplaceLineEndings("\n");
                await process.StandardInput.WriteAsync(text.EndsWith('\n') ? text : text + "\n");
                await process.StandardInput.FlushAsync();
            }

            // Closed so a program that reads input gets end-of-file instead of waiting until the timeout.
            process.StandardInput.Close();
        }
        catch (IOException)
        {
        }

        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        linked.CancelAfter(spec.Timeout);

        var stoppedByUser = false;
        var timedOut = false;
        int? exitCode = null;

        try
        {
            await process.WaitForExitAsync(linked.Token).ConfigureAwait(false);
            exitCode = process.ExitCode;
        }
        catch (OperationCanceledException)
        {
            stoppedByUser = cancellationToken.IsCancellationRequested;
            timedOut = !stoppedByUser;

            Log?.Invoke(stoppedByUser
                ? "Stopped by you - killing the process tree."
                : $"Timed out after {spec.Timeout.TotalSeconds:0.#}s - killing the process tree.");

            KillTree(process);
        }
        finally
        {
            KillTree(process);
        }

        var streamsClosedCleanly = true;
        try
        {
            await Task.WhenAll(stdOutClosed.Task, stdErrClosed.Task)
                      .WaitAsync(StreamCloseGrace)
                      .ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            streamsClosedCleanly = false;
            Log?.Invoke(
                "The output streams did not close within 5s of the process exiting. A grandchild " +
                "process probably inherited the pipes and is still holding them; captured output " +
                "may be incomplete.");
        }

        stopwatch.Stop();

        CapturedLine[] captured;
        lock (linesLock) captured = [.. lines.OrderBy(l => l.Sequence)];

        var encodingWarning = DetectEncodingProblem(captured, spec);
        if (encodingWarning is not null) Log?.Invoke(encodingWarning);

        // A C or C++ program Axiom built again with its crash report says which exception stopped it and where; nothing else
        // prints that report.
        var crashReported = NativeCrashReport.Located(captured, spec);
        if (crashReported is { Frames.Count: > 0 }) CulpritFrameSelector.Select(crashReported, SourceRoots);

        // The traceback doctest prints for an example that raised is its report of the example, not the program stopping.
        var parsed = crashReported ?? _parsers.Parse(DoctestReport.WithoutReports(captured), SourceRoots);

        // A Fortran program stopped by a signal names no line in its message; the backtrace printed after it says where it was.
        if (parsed is { LanguageId: "fortran", Frames.Count: 0 })
        {
            parsed = FortranBacktrace.Located(parsed, captured, spec);
            if (parsed.Frames.Count > 0) CulpritFrameSelector.Select(parsed, SourceRoots);
        }

        // Code Kotlin copied in from an inline function has lines past the file's end: the class it built says where each was written.
        if (parsed is { LanguageId: "kotlin", Frames.Count: > 0 })
        {
            parsed = KotlinInlined.Placed(parsed, spec);
            CulpritFrameSelector.Select(parsed, SourceRoots);
        }

        // The changes swiftc suggests are whole only in the file it saves what it says in.
        if (parsed is { LanguageId: "swift" }) parsed = SwiftSavedDiagnostics.Placed([parsed], spec)[0];

        // Swift names no line for a cast that failed or an error nothing caught: the program's code does, where only one line could be it.
        if (parsed is { LanguageId: "swift" } && SwiftCrashPlace.Located(parsed, spec) is var placed && !ReferenceEquals(placed, parsed))
        {
            parsed = placed;
            CulpritFrameSelector.Select(parsed, SourceRoots);
        }

        if (parsed is not null)
            Log?.Invoke($"Detected: {parsed.LanguageId} · {parsed.Summary} · confidence {parsed.Confidence}");

        var (outcome, explanation) = Summarise(exitCode, stoppedByUser, timedOut, spec, stopwatch.Elapsed, parsed);
        Log?.Invoke(explanation);

        return new TargetRunResult
        {
            Outcome = outcome,
            ExitCode = exitCode,
            Lines = captured,
            Duration = stopwatch.Elapsed,
            OutputStreamsClosedCleanly = streamsClosedCleanly,
            EncodingWarning = encodingWarning,
            Error = parsed,
            Explanation = explanation,
        };
    }

    private static ProcessStartInfo BuildStartInfo(TargetSpec spec)
    {
        var startInfo = new ProcessStartInfo
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            RedirectStandardInput = true,
            StandardInputEncoding = new System.Text.UTF8Encoding(false),
            StandardOutputEncoding = spec.OutputEncoding,
            StandardErrorEncoding = spec.OutputEncoding,
            WorkingDirectory = spec.WorkingDirectory,
        };

        if (spec.LaunchViaDotnet)
        {
            startInfo.FileName = "dotnet";
            startInfo.Arguments = spec.Arguments.Length > 0
                ? $"\"{spec.ExecutablePath}\" {spec.Arguments}"
                : $"\"{spec.ExecutablePath}\"";
        }
        else
        {
            startInfo.FileName = spec.ExecutablePath;
            startInfo.Arguments = spec.Arguments;
        }

        if (!OperatingSystem.IsWindows() && GnuCompiler().IsMatch(Path.GetFileName(startInfo.FileName))) startInfo.Environment["LC_ALL"] = "C";

        foreach (var (name, value) in spec.ExtraEnvironment)
            startInfo.Environment[name] = value;

        return startInfo;
    }

    /// <summary>
    /// A GNU compiler, which outside Windows words its messages in the person's own language, with the quotation marks of it, unless
    /// it is told not to. Told so, it says what it says on Windows, which is what Axiom reads and explains.
    /// </summary>
    [System.Text.RegularExpressions.GeneratedRegex(@"^(?:gcc|g\+\+|cc|c\+\+|gfortran)(?:-\d+)?$")]
    private static partial System.Text.RegularExpressions.Regex GnuCompiler();

    private static void KillTree(Process process)
    {
        try
        {
            if (!process.HasExited) process.Kill(entireProcessTree: true);
        }
        catch (InvalidOperationException)
        {
        }
        catch (NotSupportedException)
        {
        }
        catch (Win32Exception)
        {
        }
    }

    private static string DescribeLaunchFailure(Exception ex, TargetSpec spec)
    {
        if (ex is Win32Exception { NativeErrorCode: 4551 })
        {
            return $"An Application Control policy blocked '{spec.ExecutablePath}' (0x800711C7). " +
                   "If this is a managed .dll or a freshly-built unsigned .exe, tick " +
                   "\"Launch through the dotnet host\" in step 1, or sign it first.";
        }

        return $"Could not start '{spec.ExecutablePath}': {ex.Message}";
    }

    private static string? DetectEncodingProblem(IReadOnlyList<CapturedLine> lines, TargetSpec spec)
    {
        var total = 0;
        var replacements = 0;

        foreach (var line in lines)
        {
            total += line.Text.Length;
            foreach (var c in line.Text)
                if (c == (char)0xFFFD) replacements++;
        }

        if (total == 0 || replacements == 0) return null;
        if ((double)replacements / total < ReplacementCharWarningRatio) return null;

        return $"{replacements} unreadable characters in the output: it does not look like " +
               $"{spec.OutputEncoding.WebName}. Many Windows console programs write the OEM codepage " +
               "instead. The error text may be garbled, and search results with it.";
    }

    private static (RunOutcome, string) Summarise(
        int? exitCode, bool stoppedByUser, bool timedOut, TargetSpec spec, TimeSpan duration, ParsedError? parsed)
    {
        if (stoppedByUser)
            return (RunOutcome.Cancelled, $"Stopped by you after {duration.TotalSeconds:0.#}s.");

        if (timedOut)
            return (RunOutcome.TimedOut,
                $"Still running after {spec.Timeout.TotalSeconds:0.#}s and was killed. If this program is " +
                "meant to keep running, raise the timeout - a crash it prints before then is still captured.");

        var confident = parsed is not null && parsed.Confidence >= 30;

        var (outcome, explanation) = RunClassifier.Classify(exitCode!.Value, confident);
        return (outcome, $"{explanation} ({duration.TotalSeconds:0.#}s)");
    }
}
