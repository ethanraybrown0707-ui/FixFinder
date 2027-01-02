using System.Collections.ObjectModel;
using FixFinder.Core;
using FixFinder.Core.Checking;
using FixFinder.Core.Execution;

namespace FixFinder.Presentation;

/// <summary>A way of giving Axiom something to analyse, which the top of the Analyse page shows.</summary>
public enum AnalyseFrom
{
    /// <summary>Nothing chosen yet: a place to drop a file or a folder.</summary>
    Nothing,
    Program,
    Folder,
    Repository,
}

/// <summary>A language pasted code can be analysed as; none for the one that is worked out from the code.</summary>
public sealed record PastedLanguageChoice(string Name, CodeLanguage Language);

/// <summary>A depth an analysis can go to, what it does, and whether it is the one chosen.</summary>
public sealed class DepthChoice(CheckDepth depth, string inShort) : Observable
{
    private bool _isChosen;

    public CheckDepth Depth { get; } = depth;

    public string Name => Depth.ToString();

    public string InShort { get; } = inShort;

    public string Said => CheckLimits.Said(Depth);

    public bool IsChosen { get => _isChosen; set => Set(ref _isChosen, value); }
}

/// <summary>Analyse: something to analyse, how deep to go, what to run it with, and the analysis as it goes.</summary>
public sealed class AnalysePage : PageModel
{
    private readonly IDesktop _desktop;
    private AnalyseFrom _from;
    private string _pastedCode = "";
    private string _pastedSaid = "";
    private string _repository = "";

    public AnalysePage(AnalysisSession session, ProgressModel progress, IDesktop desktop) : base(session)
    {
        _desktop = desktop;
        Progress = progress;
        PastedLanguages =
        [
            new PastedLanguageChoice("Work the language out", CodeLanguage.Any),
            .. CodeLanguage.All.Where(language => !language.IsAny).Select(language => new PastedLanguageChoice(language.Name, language)),
        ];
        PastedLanguage = PastedLanguages[0];
        foreach (var choice in Depths) choice.IsChosen = choice.Depth == session.Preferences.Depth;

        OpenFile = new Press(() => _ = ChooseFileAsync(), IsFree);
        OpenFolder = new Press(() => _ = ChooseFolderAsync(), IsFree);
        ShowClone = new Press(() => From = AnalyseFrom.Repository, IsFree);
        AnalysePasted = new Press(CheckPasted, IsFree);
        AnalyseAgain = new Press(() => _ = Session.AnalyseAgainAsync(), () => IsFree() && Session.OpenFile is not null);
        StartClone = new Press(() => _ = Session.CloneAndAnalyseAsync(Repository.Trim()), IsFree);
        ChooseCloneFolder = new Press(() => _ = ChooseWhereToCloneAsync(), IsFree);
        AddRun = new Press(() => Inputs.OtherRuns.Add(new ExpectedRunRow()));
        RemoveRun = new Press(row => Inputs.OtherRuns.Remove((ExpectedRunRow)row!));
        ChooseDepth = new Press(choice => Choose(((DepthChoice)choice!).Depth));
        ClearPasted = new Press(() => (PastedCode, PastedSaid) = ("", ""), IsFree);
    }

    private bool IsFree() => !Session.IsBusy;

    public ProgressModel Progress { get; }

    public RunInputs Inputs => Session.Inputs;

    public Press OpenFile { get; }

    public Press OpenFolder { get; }

    public Press ShowClone { get; }

    public Press AnalysePasted { get; }

    public Press ClearPasted { get; }

    public Press AnalyseAgain { get; }

    public Press StartClone { get; }

    public Press ChooseCloneFolder { get; }

    public Press AddRun { get; }

    public Press RemoveRun { get; }

    public Press ChooseDepth { get; }

    public IReadOnlyList<DepthChoice> Depths { get; } =
    [
        new(CheckDepth.Quick, "Reads the code only"), new(CheckDepth.Standard, "Builds it and runs it"), new(CheckDepth.Deep, "Follows more paths and fixes"),
    ];

    public string DepthSaid => Depths.First(choice => choice.IsChosen).Said;

    private void Choose(CheckDepth depth)
    {
        foreach (var choice in Depths) choice.IsChosen = choice.Depth == depth;
        Changed(nameof(DepthSaid));
        if (Session.Preferences.Depth == depth) return;
        Session.Preferences.Depth = depth;
        Session.Preferences.Save();
    }

    /// <summary>What the top of the page shows.</summary>
    public AnalyseFrom From
    {
        get => _from;
        set
        {
            if (Set(ref _from, value)) AllChanged();
        }
    }

    public bool IsNothingChosen => From == AnalyseFrom.Nothing;

    public bool IsProgramChosen => From == AnalyseFrom.Program;

    public bool IsFolderChosen => From == AnalyseFrom.Folder;

    public bool IsCloning => From == AnalyseFrom.Repository;

    public string ProgramName => Session.NameOf(Session.OpenFile);

    public string ProgramFolder => Session.IsPasted(Session.OpenFile) ? "Kept only until Axiom closes" : Path.GetDirectoryName(Session.OpenFile) ?? "";

    public string ProgramLanguage => Session.Language.IsAny && Session.WorkedOutLanguage is null
        ? "Its name says no language Axiom checks, so it is run as its kind of file is run."
        : Session.LanguageSaid;

    public string HowItRuns => Session.Launch is { } launch ? launch.Ok ? launch.Explanation : launch.Problem ?? "" : "";

    public bool CannotRun => Session.Launch is { Ok: false };

    public string FolderName => Session.FolderName;

    public string FolderSaid => Session.FolderSaid;

    public ObservableCollection<ProgramRow> FolderPrograms => Session.FolderPrograms;

    public string Repository { get => _repository; set => Set(ref _repository, value); }

    public string CloneInto => $"Into {Session.CloneInto}";

    public string CloneSaid => Session.CloneSaid;

    public IReadOnlyList<PastedLanguageChoice> PastedLanguages { get; }

    public PastedLanguageChoice PastedLanguage { get; set; }

    public string PastedCode
    {
        get => _pastedCode;
        set
        {
            if (Set(ref _pastedCode, value)) Changed(nameof(PastedLineNumbers));
        }
    }

    /// <summary>The numbers beside the pasted code, one to a line.</summary>
    public string PastedLineNumbers => string.Join("\n", Enumerable.Range(1, PastedCode.Count(character => character == '\n') + 1));

    public string PastedSaid { get => _pastedSaid; private set => Set(ref _pastedSaid, value); }

    public IReadOnlyList<string> Stages => Session.Stages;

    public bool HasStages => Stages.Count > 0;

    public string LogSaid => Session.LogPath is { } path ? $"The log of this analysis: {path}" : "";

    private static readonly FileKind Programs = new("Programs and scripts",
        [.. TargetFactory.FileDialogFilter.Split('|')[1].Split(';').Select(pattern => pattern.TrimStart('*'))]);

    public async Task ChooseFileAsync()
    {
        if (IsFree() && await _desktop.ChooseFileAsync("Choose the program to analyse", Programs) is { } file) await TakeAsync(file);
    }

    private async Task ChooseFolderAsync()
    {
        if (await _desktop.ChooseFolderAsync("Choose the folder to analyse") is { } folder) await TakeAsync(folder);
    }

    private async Task ChooseWhereToCloneAsync()
    {
        if (await _desktop.ChooseFolderAsync("Choose the folder to clone the repository into", Session.CloneInto) is not { } folder) return;
        Session.CloneInto = folder;
        Changed(nameof(CloneInto));
    }

    /// <summary>A file chosen or dropped is analysed on its own; a folder, every program in it.</summary>
    public Task TakeAsync(string path)
    {
        if (!IsFree()) return Task.CompletedTask;
        PastedSaid = "";
        if (Directory.Exists(path))
        {
            From = AnalyseFrom.Folder;
            return Session.AnalyseFolderAsync(path);
        }

        From = AnalyseFrom.Program;
        return Session.AnalyseFileAsync(path);
    }

    private void CheckPasted()
    {
        (var ok, PastedSaid) = Session.AnalysePasted(PastedCode, PastedLanguage.Language);
        if (ok) From = AnalyseFrom.Program;
    }

    public override void Refresh()
    {
        // A repository cloned is analysed as a folder, and a program opened from elsewhere is the one Analyse again analyses.
        if (From == AnalyseFrom.Repository && Session.FolderPrograms.Count > 0 && !Session.Doing.StartsWith("Cloning", StringComparison.Ordinal)) _from = AnalyseFrom.Folder;
        else if (From == AnalyseFrom.Nothing && Session.OpenFile is not null) _from = AnalyseFrom.Program;

        foreach (var press in new[] { OpenFile, OpenFolder, ShowClone, AnalysePasted, ClearPasted, AnalyseAgain, StartClone, ChooseCloneFolder }) press.AskAgain();
        base.Refresh();
    }
}
