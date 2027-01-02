using FixFinder.Core.Checking;

namespace FixFinder.Presentation;

/// <summary>Reading the program open again each time it is saved.</summary>
public sealed partial class AnalysisSession
{
    /// <summary>
    /// How long a burst of writes is given to settle before the code is read again: an editor often saves in several steps, and reading
    /// half a file would report mistakes that are not there.
    /// </summary>
    private static readonly TimeSpan SavesSettleIn = TimeSpan.FromMilliseconds(600);

    private FileSystemWatcher? _saves;

    /// <summary>The program's own files, which are the only ones whose saving means anything here.</summary>
    private HashSet<string> _followedFiles = new(StringComparer.OrdinalIgnoreCase);

    private Timer? _settling;

    /// <summary>The reading of saved code under way, if one is; a newer save replaces it.</summary>
    private CancellationTokenSource? _readingAgain;

    private void FollowSaves(string file)
    {
        StopFollowingSaves();
        if (Path.GetDirectoryName(file) is not { } folder || !Directory.Exists(folder)) return;

        _followedFiles = new HashSet<string>(ProgramFiles.Of(file).Append(file).Select(Path.GetFullPath), StringComparer.OrdinalIgnoreCase);
        _settling = new Timer(_ => _desktop.OnTheWindow(() => _ = ReadAgainAsync()));
        _saves = new FileSystemWatcher(folder)
        {
            IncludeSubdirectories = true,
            NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.FileName | NotifyFilters.Size,
        };
        _saves.Changed += Saved;
        _saves.Created += Saved;
        _saves.Renamed += Saved;
        _saves.EnableRaisingEvents = true;
    }

    private void StopFollowingSaves()
    {
        _saves?.Dispose();
        _saves = null;
        _settling?.Dispose();
        _settling = null;
    }

    private void Saved(object sender, FileSystemEventArgs saved)
    {
        if (!_followedFiles.Contains(Path.GetFullPath(saved.FullPath))) return;
        try
        {
            _settling?.Change(SavesSettleIn, Timeout.InfiniteTimeSpan);
        }
        catch (ObjectDisposedException)
        {
            // Another program was opened between the save and here, so this one's saves are followed no more.
        }
    }

    /// <summary>
    /// Reads the saved code again and replaces the report with what it finds. The program is not compiled or run, and the report says so;
    /// functions that have not changed since the last analysis keep what was found in them then.
    /// </summary>
    private async Task ReadAgainAsync()
    {
        if (IsBusy || OpenFile is not { } file || Launch?.ForReadingTheCode is not { Ok: true } launch) return;

        _readingAgain?.Cancel();
        using var reading = new CancellationTokenSource();
        _readingAgain = reading;
        var checker = new ProgramChecker(Http, _sources) { Language = Language, Cache = _analysisCache, LargeFiles = Preferences.LargeFiles };
        checker.Log += Log;

        try
        {
            Say(false, "Reading the saved code again…");
            var report = await checker.CheckCodeAsync(launch, reading.Token);
            if (!reading.IsCancellationRequested && SameFile(OpenFile, file)) KeepReadingOf(file, report);
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            Log($"Reading the saved code failed: {ex}");
        }
        finally
        {
            checker.Log -= Log;
            if (ReferenceEquals(_readingAgain, reading)) _readingAgain = null;
            if (!IsBusy) Say(false, "Ready");
        }
    }

    /// <summary>
    /// Holds the code read again in place of the program's report. It was only read, so it is not set beside an analysis that built and
    /// ran the program, nor given a health that leaves out what running it would have found; and the history is told nothing of it.
    /// </summary>
    private void KeepReadingOf(string file, CheckReport report)
    {
        if (HeldOf(file) is not { } held) return;

        _held[file] = held with
        {
            Report = report,
            Kind = AnalysisKind.ReadAgainOnSave,
            AnalysedAt = DateTimeOffset.Now,
            Comparison = null,
            SinceLastSaid = null,
            Recurring = [],
            Notes = [.. report.Notes],
            Subtitle = $"{Path.GetFileName(file)}  ·  read again as saved at {DateTime.Now:HH:mm:ss}  ·  not compiled or run",
        };
        ShowReportOf(_held[file]);
    }
}
