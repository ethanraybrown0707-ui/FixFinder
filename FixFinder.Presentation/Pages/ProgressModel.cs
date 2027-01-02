using System.Diagnostics;
using System.Globalization;
using FixFinder.Core.Progress;

namespace FixFinder.Presentation;

/// <summary>
/// The analysis running, as every page shows it: its step, how much of the step is done, its speed and time left, what it has found, and
/// what Axiom uses of this computer. Read once each time it is shown, so no two pages can differ.
/// </summary>
public sealed class ProgressModel : Observable
{
    private readonly AnalysisSession _session;
    private readonly Process _axiom = Process.GetCurrentProcess();
    private (TimeSpan Used, long At)? _processorTimeBefore;

    public ProgressModel(AnalysisSession session)
    {
        _session = session;
        session.DoingChanged += Read;
        StopAnalysis = new Press(session.Stop, () => session.IsBusy);
    }

    public ActivityNow Now { get; private set; } = ActivityNow.Nothing;

    public Press StopAnalysis { get; }

    public bool IsBusy => _session.IsBusy;

    public bool IsAnalysing => Now.IsRunning;

    /// <summary>Whether anything has been analysed since Axiom was opened, and so has progress to show.</summary>
    public bool HasBegun => Now.State != ActivityState.None;

    /// <summary>What is being done, in the line on every page: the program's step, or that Axiom is ready.</summary>
    public string Doing => IsAnalysing && Now.Work is { Total: > 0 } work
        ? $"{Now.Name}: {Counted(work.Done)} of {Counted(work.Total)} {(work.Total == 1 ? work.One : work.Many)}"
        : _session.Doing;

    /// <summary>The status in the top bar: that Axiom is ready, or what it is doing, how fast and how far.</summary>
    public string Status => !IsBusy ? "Ready"
        : !IsAnalysing ? _session.Doing
        : string.Join("  •  ", new[] { $"Analysing {Now.Name}", Now.Pace.State == PaceState.Measured ? Speed : "", StepCount }.Where(part => part.Length > 0));

    public bool IsReady => !IsBusy;

    /// <summary>What the analysis running is called, or the last one that ran.</summary>
    public string Title => Now.Name;

    /// <summary>The step under way, and how long the analysis has taken; or how the last one ended.</summary>
    public string Stage => IsAnalysing ? $"{Step}. {Shown.TookExactly(Now.Took)} so far." : Now.Stage;

    private string Step => Now.Stage.TrimEnd('.', '…', ' ');

    /// <summary>Whether the step under way counts what it has to do, so a share of it can be shown.</summary>
    public bool IsCounted => IsAnalysing && Now.Work is { Total: > 0 };

    public bool IsNotCounted => IsAnalysing && !IsCounted;

    public double StepShare => Now.Work is { Total: > 0 } work ? Math.Clamp((double)work.Done / work.Total, 0, 1) : 0;

    public string StepShareSaid => IsCounted ? StepShare.ToString("P0", CultureInfo.CurrentCulture) : "";

    /// <summary>"41 of 120 functions" in the step under way.</summary>
    public string StepCount => Now.Work is { } work ? $"{Counted(work.Done)} of {Counted(work.Total)} {(work.Total == 1 ? work.One : work.Many)}" : "";

    public string Speed => PaceWords.Speed(Now).Shown;

    public string SpeedWhy => PaceWords.Speed(Now).Why;

    public string TimeLeft => PaceWords.TimeLeft(Now).Shown;

    public string TimeLeftWhy => PaceWords.TimeLeft(Now).Why;

    public string Found => Counted(Now.Found);

    /// <summary>"3 findings so far".</summary>
    public string FoundSaid => $"{Shown.Counted(Now.Found, "finding", "findings")} so far";

    public bool IsReadInParts => _session.Reading is not null;

    public double LinesTakenIn => ShareOfLines(_session.Reading?.LinesTakenIn);

    public double LinesAnalysed => ShareOfLines(_session.Reading?.LinesAnalysed);

    public string LinesTakenInSaid => LinesSaid(_session.Reading?.LinesTakenIn);

    public string LinesAnalysedSaid => LinesSaid(_session.Reading?.LinesAnalysed);

    public string PartsSaid => _session.Reading is { } reading ? $"{Counted(reading.PartsDone)} of {Counted(reading.Parts)} parts reported" : "";

    private double ShareOfLines(long? lines) => lines is { } done && _session.Reading is { Lines: > 0 } reading ? Math.Clamp((double)done / reading.Lines, 0, 1) : 0;

    private string LinesSaid(long? lines) => lines is { } done && _session.Reading is { } reading ? $"{Counted(done)} of {Counted(reading.Lines)}" : "";

    /// <summary>The share of all this computer's processors Axiom's own process has used since it was last read, out of 100; null until read twice.</summary>
    public double? ProcessorShare { get; private set; }

    public double ProcessorNow => ProcessorShare ?? 0;

    /// <summary>The memory Axiom's own process holds, in bytes.</summary>
    public long Memory { get; private set; }

    public string MemorySaid => Memory >= 1L << 30 ? $"{Memory / (double)(1L << 30):0.0} GB" : $"{Memory / (1 << 20):N0} MB";

    public string ProcessorSaid => ProcessorShare is { } share ? $"{share:0}%" : "0%";

    /// <summary>What Axiom itself uses now: "CPU 18% | RAM 420 MB". The compilers and programs it starts are not in it.</summary>
    public string UseSaid => $"CPU {ProcessorSaid}  |  RAM {MemorySaid}";

    /// <summary>Reads the analysis and Axiom's own use again, for every page.</summary>
    public void Read()
    {
        Now = _session.Activity.Now;
        _axiom.Refresh();
        Memory = _axiom.WorkingSet64;
        var (used, at) = (_axiom.TotalProcessorTime, Stopwatch.GetTimestamp());

        // Two readings close together would say more of the clock's own steps than of the work done.
        if (_processorTimeBefore is not { } before) _processorTimeBefore = (used, at);
        else if (Stopwatch.GetElapsedTime(before.At, at) is { TotalMilliseconds: >= 500 } between)
        {
            ProcessorShare = Math.Clamp((used - before.Used) / between / Environment.ProcessorCount * 100, 0, 100);
            _processorTimeBefore = (used, at);
        }

        StopAnalysis.AskAgain();
        AllChanged();
    }

    private static string Counted(long count) => count.ToString("N0", CultureInfo.CurrentCulture);
}
