using FixFinder.Core.Checking;
using FixFinder.Core.Engine;
using FixFinder.Core.Execution;
using FixFinder.Core.PreciseFixes.Patching;
using FixFinder.Core.Sources;

namespace FixFinder.Presentation;

/// <summary>Applying a fix, undoing it, and searching online for one.</summary>
public sealed partial class AnalysisSession
{
    /// <summary>What applying a fix did, to say among the notes of the analysis it starts.</summary>
    private string? _afterApplying;

    /// <summary>The pages a search online found in this session, by program and finding, which an action lists among its sources.</summary>
    private readonly Dictionary<string, IReadOnlyList<FixCandidate>> _foundOnline = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The fix applied last that has not been undone, or null.</summary>
    public static PatchJournal? LastApplied => PatchTransaction.LastApplied(OneClickFix.KeptIn);

    /// <summary>
    /// Writes a finding's fix into its file - one Axiom is certain solves the mistake, of 3 lines or fewer - keeping the file as it was in
    /// Axiom's data folder first, and then analyses the program again.
    /// </summary>
    public async Task ApplyAsync(Finding finding)
    {
        if (IsBusy || OpenReport is not { OneClickFixesOffered: true } report) return;

        var (applied, whyNot) = OneClickFix.Apply(finding, report.StartedAt, OneClickFix.KeptIn);
        if (applied is null)
        {
            SayOfFix($"The fix for \"{finding.Title}\" was not applied: {whyNot}");
            return;
        }

        _afterApplying = $"The fix for \"{finding.Title}\" was applied to line {applied.Line} of {Path.GetFileName(applied.File)}, " +
                         (applied.FoundAgain ? "where it was found again by the code round it, as the file had changed since the check, " : "") +
                         $"and the program checked again. The file as it was is kept at {applied.KeptAt}.";
        await AnalyseAgainAsync();
    }

    /// <summary>The same in every file of the program that has the same mistake, as one change, keeping each file as it was first.</summary>
    public async Task ApplyEverywhereAsync(Finding finding)
    {
        if (IsBusy || OpenReport is not { OneClickFixesOffered: true }) return;

        var (applied, whyNot) = OneClickFix.ApplyEverywhere(finding, OneClickFix.KeptIn);
        if (applied is null)
        {
            SayOfFix($"The fix for \"{finding.Title}\" was not applied: {whyNot}");
            return;
        }

        _afterApplying = $"The fix for \"{finding.Title}\" was applied to {applied.Files.Count} files - {string.Join(", ", applied.Files.Select(Path.GetFileName))} - " +
                         (applied.FoundAgain ? "where each change was found again by the code round it, as a file had changed since the check, " : "") +
                         $"and the program checked again. Each file as it was is kept in {Path.GetDirectoryName(applied.Journal.Files[0].KeptAt)}.";
        await AnalyseAgainAsync();
    }

    /// <summary>
    /// Puts back every file the last fix applied wrote, as each was before it - only when each is still as the fix left it - and analyses
    /// the program open again.
    /// </summary>
    public async Task UndoLastAsync()
    {
        if (IsBusy) return;

        var (undone, whyNot) = OneClickFix.UndoLast(OneClickFix.KeptIn);
        if (undone is null)
        {
            SayOfFix($"The last fix was not undone: {whyNot}");
            return;
        }

        var said = $"The fix \"{undone.Title}\" was undone: {string.Join(", ", undone.Files.Select(file => Path.GetFileName(file.File)))} put back as before it";
        if (OpenFile is null)
        {
            SayOfFix(said + ".");
            return;
        }

        _afterApplying = said + ", and the program checked again.";
        await AnalyseAgainAsync();
    }

    private void SayOfFix(string said)
    {
        SaidOfTheFix = [said, .. SaidOfTheFix];
        ReportChanged?.Invoke();
    }

    /// <summary>Leaves a finding out of the list from now on, or puts it back.</summary>
    public void Ignore(Finding finding, bool ignored)
    {
        if (OpenFile is not { } file) return;
        Ignored.Set(file, CheckRecord.Fingerprint(finding), ignored);
        ReportChanged?.Invoke();
    }

    private static string FoundOnlineKey(string file, Finding finding) => $"{file}|{finding.Id}";

    public IReadOnlyList<FixCandidate>? FoundOnlineFor(string file, Finding finding) => _foundOnline.GetValueOrDefault(FoundOnlineKey(file, finding));

    /// <summary>
    /// Searches online for the fix of a finding with an error - GitHub, Stack Overflow and the official Python, Microsoft and Java
    /// documentation - and keeps what was found for the actions' sources. Only the error's normalised text is sent.
    /// </summary>
    public async Task<OnlineSearch?> SearchOnlineAsync(Finding finding)
    {
        if (finding.Error is not { } error || OpenFile is not { } file || Launch is not { Spec: { } spec } launch) return null;

        var session = new FixFinderSession(Http, _sources) { Language = Language };
        session.Log += Log;
        try
        {
            var run = new TargetRunResult { Outcome = RunOutcome.ExitedNonZero, Lines = [], Duration = TimeSpan.Zero, Explanation = "", Error = error };
            var outcome = await session.LookUpAsync(run, error, spec, launch.SourceFolder, finding.Kind == FindingKind.Syntax);
            _foundOnline[FoundOnlineKey(file, finding)] = outcome.Candidates;
            return new OnlineSearch(outcome, Http, _desktop, Log);
        }
        catch (Exception ex)
        {
            await _desktop.TellAsync($"The search did not work: {ex.Message}");
            return null;
        }
        finally
        {
            session.Log -= Log;
        }
    }
}
