using FixFinder.Core.Checking;
using FixFinder.Core.Engine;
using FixFinder.Core.Reporting;

namespace FixFinder.Presentation;

/// <summary>One thing a fix was checked for: its name, what came of it, and how.</summary>
public sealed record FixCheck(string Name, string Detail, StageResult Result)
{
    public bool IsPassed => Result == StageResult.Passed;

    public bool IsFailed => Result == StageResult.Failed;

    public bool IsNotSettled => !IsPassed && !IsFailed;

    /// <summary>"Passed: Builds", for a screen reader, which has no colours.</summary>
    public string Spoken => $"{Result}: {Name}";
}

/// <summary>A line of the code comparison: on one side as it is, on the other as the fix leaves it.</summary>
public sealed record ComparedLine(CodeLine? Before, CodeLine? After, bool IsRemoved, bool IsAdded)
{
    public string BeforeNumber => Before?.NumberText ?? "";

    public string AfterNumber => After?.NumberText ?? "";

    public string BeforeMark => IsRemoved ? "-" : "";

    public string AfterMark => IsAdded ? "+" : "";

    public IReadOnlyList<CodePiece> BeforePieces => Before?.Pieces ?? [];

    public IReadOnlyList<CodePiece> AfterPieces => After?.Pieces ?? [];
}

/// <summary>Fix Studio's first view: the fix of the finding chosen in Findings, the code it changes, and how it was checked.</summary>
public sealed class FixStudioPage : PageModel
{
    private readonly FindingsPage _findings;
    private readonly IDesktop _desktop;
    private bool _isSearching;
    private string _copied = "";

    public FixStudioPage(AnalysisSession session, FindingsPage findings, IDesktop desktop) : base(session)
    {
        _findings = findings;
        _desktop = desktop;
        findings.ChosenChanged += Refresh;

        Apply = new Press(() => _ = Session.ApplyAsync(Chosen!.Finding), () => Chosen is { CanApplyFix: true } && !Session.IsBusy);
        ApplyEverywhere = new Press(() => _ = Session.ApplyEverywhereAsync(Chosen!.Finding), () => Chosen is { CanApplyEverywhere: true } && !Session.IsBusy);
        Undo = new Press(() => _ = UndoAsync(), () => CanUndo && !Session.IsBusy);
        CopyCode = new Press(() => _ = CopyAsync(CodeToCopy, "Copied"), () => CodeToCopy.Length > 0);
        ShowCorrection = new Press(() => ChangeCorrection(!Chosen!.CorrectionShown), () => Chosen is not null);
        SearchOnline = new Press(() => _ = SearchOnlineAsync(), () => Chosen is { CanSearch: true } && !_isSearching && !Session.IsBusy);
        OpenOrigin = new Press(() => Open(Chosen?.OriginUrl));
        Learn = new Press(() => Mode = WorkingMode.Learn);
        Fix = new Press(() => Mode = WorkingMode.Fix);
    }

    public Press Apply { get; }

    public Press ApplyEverywhere { get; }

    public Press Undo { get; }

    public Press CopyCode { get; }

    public Press ShowCorrection { get; }

    public Press SearchOnline { get; }

    public Press OpenOrigin { get; }

    public Press Learn { get; }

    public Press Fix { get; }

    /// <summary>A search online came back with something to show.</summary>
    public event Action<OnlineSearch>? FoundOnline;

    public FindingRow? Chosen => _findings.Chosen;

    public bool HasFix => Chosen is not null;

    public bool HasNoFix => !HasFix;

    public string EmptySaid => Session.OpenFile is null ? "Analyse a program, choose one of its findings in Findings, and its fix is shown here."
        : Session.Findings.Count == 0 ? "The program open has no finding to fix."
        : "Choose a finding in Findings, and its fix is shown here.";

    public string Title => Chosen is { } chosen ? $"{(chosen.HasChange ? "Suggested fix" : "How to fix it")}: {chosen.LocationText}" : "Fix Studio";

    /// <summary>The fix engine's word for the fix, without what it rests on: Verified, Validated, Inconclusive, Suggested or Rejected.</summary>
    public string Status => Chosen is { HasFixStatus: true } chosen ? chosen.FixStatusText.Split(' ', ':')[0].TrimEnd('.') : "";

    public bool HasStatus => Status.Length > 0;

    public bool IsStatusGood => Status is "Verified" or "Validated";

    public bool IsStatusBad => Status == "Rejected";

    /// <summary>What the fix was checked for, a check to a chip: its name before the dash, and how it came out after.</summary>
    public IReadOnlyList<FixCheck> Checks => Chosen is not { } chosen ? []
        :
        [
            .. FindingLayout.HowTheFixWasChecked(chosen.Finding).Select(stage => stage.Text.Split(" - ", 2) is [var name, var detail]
                ? new FixCheck(name, Capitalised(detail), stage.Mark) : new FixCheck(stage.Text, "", stage.Mark)),
        ];

    private static string Capitalised(string said) => said.Length == 0 ? said : char.ToUpperInvariant(said[0]) + said[1..];

    public bool HasChecks => Checks.Count > 0;

    public IReadOnlyList<ComparedLine> Comparison
    {
        get
        {
            if (Chosen is not { HasChange: true } chosen) return [];
            CodeLine? Of(ChangeLine? line) => line is null ? null : new CodeLine(line.Number, CodeLine.PiecesOf(line.Text, chosen.Finding.File));
            return
            [
                .. chosen.ChangeRows.Select(row => new ComparedLine(Of(row.Now), Of(row.AfterTheFix), row.Now?.Kind == ChangeKind.Removed, row.AfterTheFix?.Kind == ChangeKind.Added)),
            ];
        }
    }

    /// <summary>Whether the change itself is on screen: there is one, and it was asked for or the mode shows it.</summary>
    public bool ShowsComparison => Chosen is { HasChange: true, CorrectionShown: true };

    public bool ShowsExample => Chosen is { HasChange: false, HasExample: true, CorrectionShown: true };

    public IReadOnlyList<CodeLine> Example => Chosen is { HasExample: true } chosen ? CodeLine.Of(chosen.CorrectedExample.ReplaceLineEndings("\n").Split('\n'), chosen.Finding.File) : [];

    public bool IsCorrectionHidden => Chosen is { HasCorrection: true, CorrectionShown: false };

    public string CorrectionText => Chosen?.CorrectionToggleText ?? "";

    private string CodeToCopy => Chosen is { HasCorrection: true, CorrectionShown: true } chosen ? chosen.CorrectedExample : "";

    /// <summary>Said on the button that copies, for a moment after it did.</summary>
    public string CopyText => _copied.Length > 0 ? _copied : "Copy code";

    public string SearchText => _isSearching ? "Searching…" : "Search online";

    public bool CanSearch => Chosen is { CanSearch: true };

    public bool CanUndo => AnalysisSession.LastApplied is not null;

    /// <summary>What Undo last fix would put back.</summary>
    public string UndoSaid => AnalysisSession.LastApplied is not { } last ? "No fix applied from Axiom is left to undo."
        : $"Puts back {string.Join(", ", last.Files.Select(file => Path.GetFileName(file.File)))} as before the fix \"{last.Title}\", applied {last.When:d MMMM HH:mm}. " +
          "Only when each file is still as the fix left it.";

    public IReadOnlyList<string> SaidOfTheFix => Session.SaidOfTheFix;

    /// <summary>Learn keeps corrected code behind a button until it is asked for, and Fix shows it straight away: kept for next time.</summary>
    public WorkingMode Mode
    {
        get => Session.Preferences.Mode;
        set
        {
            if (Session.Preferences.Mode == value) return;
            Session.Preferences.Mode = value;
            Session.Preferences.Save();
            foreach (var row in _findings.Listed) row.CorrectionShown = value == WorkingMode.Fix;
            Refresh();
        }
    }

    public bool IsLearning => Mode == WorkingMode.Learn;

    public bool IsFixing => Mode == WorkingMode.Fix;

    private void ChangeCorrection(bool shown)
    {
        Chosen!.CorrectionShown = shown;
        Refresh();
    }

    public override void Refresh()
    {
        foreach (var press in new[] { Apply, ApplyEverywhere, Undo, CopyCode, ShowCorrection, SearchOnline }) press.AskAgain();
        base.Refresh();
    }

    private async Task UndoAsync()
    {
        if (await _desktop.AskAsync(UndoSaid, "Undo the last fix")) await Session.UndoLastAsync();
        Refresh();
    }

    private async Task CopyAsync(string text, string said)
    {
        if (!await _desktop.CopyAsync(text)) return;
        _copied = said;
        Changed(nameof(CopyText));
        await Task.Delay(TimeSpan.FromSeconds(1.5));
        _copied = "";
        Changed(nameof(CopyText));
    }

    private async Task SearchOnlineAsync()
    {
        _isSearching = true;
        Refresh();
        try
        {
            if (await Session.SearchOnlineAsync(Chosen!.Finding) is { } search) FoundOnline?.Invoke(search);
        }
        finally
        {
            _isSearching = false;
            Refresh();
        }
    }

    private void Open(string? address)
    {
        if (address is { Length: > 0 } && WebAddress.OpenIn(_desktop, address) is { } problem) _ = _desktop.TellAsync(problem);
    }
}
