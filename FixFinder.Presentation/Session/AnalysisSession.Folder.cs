using System.Collections.ObjectModel;
using FixFinder.Core;
using FixFinder.Core.Checking;
using FixFinder.Core.Engine;
using FixFinder.Core.Execution;
using FixFinder.Core.Progress;

namespace FixFinder.Presentation;

/// <summary>Analysing every program of a folder, one at a time, and cloning a repository to analyse as one.</summary>
public sealed partial class AnalysisSession
{
    /// <summary>The programs of the folder last analysed, each with how it went.</summary>
    public ObservableCollection<ProgramRow> FolderPrograms { get; } = [];

    public string FolderName { get; private set; } = "";

    public string FolderSaid { get; private set; } = "";

    /// <summary>What the clone says of itself: git's own words as it works, and how it ended.</summary>
    public string CloneSaid { get; private set; } = "";

    /// <summary>The folder a repository is cloned into: Documents, until another is chosen.</summary>
    public string CloneInto { get; set; } = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);

    /// <summary>
    /// Analyses every program a folder holds, filling in the list as each ends.
    /// </summary>
    /// <remarks>
    /// One at a time on purpose: analysing a program compiles it and runs it, and a folder's worth of that at once would fight itself for
    /// the computer and make each one slower.
    /// </remarks>
    public async Task AnalyseFolderAsync(string folder)
    {
        if (IsBusy) return;

        using var stop = new CancellationTokenSource();
        _stop = stop;
        FolderPrograms.Clear();
        FolderName = Path.GetFileName(folder.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
        SayOfFolder("Looking through the folder…");
        Say(true, $"Looking through {FolderName}…");
        try
        {
            await AnalyseProgramsOfAsync(folder, Depth, stop.Token);
        }
        catch (OperationCanceledException)
        {
            SayOfFolder($"Stopped. {FolderPrograms.Count(row => row.Findings is not null)} of {FolderPrograms.Count} programs were analysed. Choose one to open its report.");
        }
        finally
        {
            _stop = null;
            Say(false, "Ready");
            ReportChanged?.Invoke();
        }
    }

    private void SayOfFolder(string said)
    {
        FolderSaid = said;
        DoingChanged?.Invoke();
    }

    /// <summary>Each program of the folder is analysed as far as was chosen when the folder's analysis started.</summary>
    private async Task AnalyseProgramsOfAsync(string folder, CheckDepth depth, CancellationToken stop)
    {
        var plan = await Task.Run(() => ProjectScan.Of(folder), stop);
        stop.ThrowIfCancellationRequested();
        foreach (var program in plan.Programs) FolderPrograms.Add(new ProgramRow(program));
        if (FolderPrograms.Count == 0)
        {
            SayOfFolder("Nothing in this folder is a program Axiom can check.");
            return;
        }

        // The files naming a project's libraries that were already asked about, or restored, so each is done once.
        var manifestsAskedAbout = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var analysedSoFar = 0;
        foreach (var row in FolderPrograms)
        {
            stop.ThrowIfCancellationRequested();
            SayOfFolder($"{plan.Summary} {analysedSoFar} of {FolderPrograms.Count} analysed.");
            await AnalyseOneOfFolderAsync(row, depth, $"{analysedSoFar + 1} of {FolderPrograms.Count} in {FolderName}", manifestsAskedAbout, stop);
            analysedSoFar++;
        }

        var notAnalysed = FolderPrograms.Count(row => row.State == ProgramState.CouldNotCheck);
        var problems = FolderPrograms.Sum(row => row.Findings?.Count(finding => finding.Severity != Severity.Suggestion) ?? 0);
        SayOfFolder((problems == 0
                        ? $"Nothing wrong found in {Shown.Counted(FolderPrograms.Count - notAnalysed, "program", "programs")}."
                        : $"{Shown.Counted(problems, "problem", "problems")} in {Shown.Counted(FolderPrograms.Count(row => row.HasProblems), "program", "programs")}.") +
                    (notAnalysed == 0 ? "" : $" {Shown.Counted(notAnalysed, "program", "programs")} could not be analysed here.") +
                    " Choose a program to open its report.");
    }

    private async Task AnalyseOneOfFolderAsync(ProgramRow row, CheckDepth depth, string place, HashSet<string> manifestsAskedAbout, CancellationToken stop)
    {
        var file = row.Program.Entry;
        var analysis = Activity.Begin(file, row.Program.Name, $"Analysing it, {place}…");
        Reading = null;
        row.Starting();
        Say(true, $"Analysing {row.Program.Name}, {place}…");
        try
        {
            var startedAt = DateTime.UtcNow;
            if (await AnalyseAwayFromTheWindowAsync(file, depth, analysis, manifestsAskedAbout, stop) is not { } report)
            {
                row.CouldNotCheck();
                Activity.End(analysis, ActivityState.Failed, "It could not be analysed here.");
                return;
            }

            row.Finished(report.Findings);
            Activity.Found(analysis, report.Findings.Count);

            // A program analysed as part of a folder was still analysed, so it counts: the next look at that file on its own has
            // something to be compared with, and its page has its report.
            RememberOneOfFolder(file, report, depth, startedAt);
            Activity.End(analysis, ActivityState.Finished,
                $"Finished in {Shown.TookExactly(Activity.Now.Took)}: {Shown.Counted(report.Findings.Count, "finding", "findings")}.");
            ReportChanged?.Invoke();
        }
        catch (OperationCanceledException)
        {
            Activity.End(analysis, ActivityState.Stopped, "Stopped.");
            throw;
        }
        catch (Exception ex)
        {
            Log($"Checking {file} stopped early: {ex.Message}");
            row.CouldNotCheck();
            Activity.End(analysis, ActivityState.Failed, $"Axiom itself failed: {ex.Message}");
        }
    }

    private async Task<CheckReport?> AnalyseAwayFromTheWindowAsync(string file, CheckDepth depth, int analysis, HashSet<string> manifestsAskedAbout, CancellationToken stop)
    {
        // A quick analysis builds and runs nothing, so the libraries it would need are left as they are; nor is a folder's shell script run.
        var onlyRead = ProjectScan.IsReadAndNotRun(file);
        var quick = depth == CheckDepth.Quick || onlyRead;
        var libraries = quick ? null : await LibrariesAsync(file, stop, manifestsAskedAbout);

        var planned = TargetFactory.FromFile(file);
        var launch = quick ? planned.ForReadingTheCode : planned;
        if (!launch.Ok) return null;

        var readByItsLanguage = onlyRead && depth != CheckDepth.Quick;
        var checker = new ProgramChecker(Http, _sources)
        {
            Language = CodeLanguage.Of(file) ?? CodeLanguage.Any,
            Cache = _analysisCache,
            NotesFirst = readByItsLanguage ? [ProjectScan.WhyReadAndNotRun] : libraries is null ? [] : [libraries],
            Limits = CheckLimits.For(depth),
            LargeFiles = Preferences.LargeFiles,
            ReadByItsLanguage = readByItsLanguage,
        };
        checker.ReadingProgressed += ReadSoFar;
        Follow(analysis, checker);
        return await Task.Run(() => quick ? checker.CheckCodeAsync(launch, stop) : checker.CheckAsync(launch, stop), stop);
    }

    private void RememberOneOfFolder(string file, CheckReport report, CheckDepth depth, DateTime startedAt)
    {
        var language = CodeLanguage.Of(file) ?? CodeLanguage.Any;
        List<string> notes = depth == CheckDepth.Quick ? [HeldAnalysis.QuickNote, .. report.Notes] : [.. report.Notes];
        List<OutputRow> output = report.Run?.Run is { } run
            ? [.. run.Lines.Select(line => new OutputRow { DisplayLine = line.DisplayLine, IsError = line.IsError })]
            : [];
        var subtitle = $"{Path.GetFileName(file)}  ·  {(language.IsAny ? "Language worked out" : language.Name)}  ·  {Shown.DepthOf(depth)}  ·  " +
                       $"analysed at {DateTime.Now:HH:mm} with the rest of {FolderName}";
        Remember(file, report, depth, checkedAlone: false, notes, output, subtitle, startedAt, language, workedOutLanguage: null);
    }

    /// <summary>
    /// Clones a repository with the git on this computer - its own credentials for a private one - into a new folder, saying what git says
    /// as it works, and then analyses every program in it as a folder is analysed. Whether it was cloned.
    /// </summary>
    public async Task<bool> CloneAndAnalyseAsync(string address)
    {
        if (IsBusy) return false;
        if (RepositoryClone.ProblemWith(address) is { } problem)
        {
            SayOfClone(problem);
            return false;
        }

        using var stop = new CancellationTokenSource();
        _stop = stop;
        SayOfClone("Starting git…");
        Say(true, $"Cloning {RepositoryClone.NameOf(address)}…");
        CloneResult? cloned = null;
        try
        {
            cloned = await RepositoryClone.CloneAsync(address, CloneInto, stop.Token, said => _desktop.OnTheWindow(() => SayOfClone(said)));
            SayOfClone(cloned.Said);
        }
        catch (OperationCanceledException)
        {
            SayOfClone("Stopped. The clone was ended, and git may have left a part-cloned folder behind.");
        }
        finally
        {
            _stop = null;
            Say(false, "Ready");
        }

        if (cloned is not { Ok: true, Folder: { } folder }) return false;
        await AnalyseFolderAsync(folder);
        return true;
    }

    private void SayOfClone(string said)
    {
        CloneSaid = said;
        DoingChanged?.Invoke();
    }
}
