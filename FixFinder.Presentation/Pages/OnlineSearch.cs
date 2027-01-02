using FixFinder.Core.Engine;
using FixFinder.Core.Http;
using FixFinder.Core.Patching;
using FixFinder.Core.Ranking;
using FixFinder.Core.Sources;

namespace FixFinder.Presentation;

/// <summary>What a search online for a finding's error came back with, one result at a time: where each is from, what it says, and what of it can be copied.</summary>
public sealed class OnlineSearch : Observable
{
    private readonly SessionOutcome _outcome;
    private readonly IDesktop _desktop;
    private readonly Action<string> _log;
    private readonly CandidateBrowser _browser;
    private ExaminedCandidate? _shown;
    private bool _isOpening;
    private string _copiedSaid = "";

    public OnlineSearch(SessionOutcome outcome, FixFinderHttpClient http, IDesktop desktop, Action<string> log)
    {
        (_outcome, _desktop, _log) = (outcome, desktop, log);
        _browser = new CandidateBrowser(http, outcome, CacheMode.Normal);
        _browser.Log += log;
        Next = new Press(() => _ = ShowAsync(_browser.NextAsync), () => !_isOpening && _browser.HasNext);
        Copy = new Press(() => _ = CopyAsync(), () => CanCopy);
        OpenPage = new Press(OpenTheAddress, () => _outcome.Best is not null);
    }

    public Press Next { get; }

    public Press Copy { get; }

    public Press OpenPage { get; }

    public string Headline => _outcome.Headline;

    public string ErrorSaid => _outcome.Error?.Summary ?? "";

    public string Explanation => _outcome.Detail;

    public bool HasResult => _outcome.Best is not null;

    private FixCandidate? Candidate => _shown?.Candidate;

    public string Title => _isOpening ? "Opening the result…" : Candidate?.Title ?? (HasResult ? "That result could not be opened." : "No result to show");

    public string Source => Candidate is not { } candidate ? ""
        : RelevanceCheck.IsFixFindersOwn(candidate) ? candidate.SourceName
        : $"{candidate.SourceName}, {candidate.StateLabel}, scored {candidate.Score:0} out of 100";

    public string Address => Candidate?.Url ?? "";

    public string WhyShown => Candidate?.Relevance is { Because.Count: > 0 } relevance ? $"Shown because {relevance.Said}." : "";

    public string Attribution => Candidate?.Attribution ?? "";

    /// <summary>Which result this is of how many, and how many were left out as being about something else.</summary>
    public string PlaceSaid
    {
        get
        {
            var leftOut = _outcome.LeftOutAsUnrelated;
            var position = _shown is { Total: > 1 } shown ? $"Result {shown.Position} of {shown.Total}. " : "";
            return position + leftOut switch
            {
                0 => "",
                1 => "One more came back about a different error or another language, and is not shown.",
                _ => $"{leftOut} more came back about a different error or another language, and are not shown.",
            };
        }
    }

    public string NextSaid => _browser.HasNext ? $"Show the next of {Shown.Counted(_browser.Remaining, "more result", "more results")}." : "This is the last result that was found for this error.";

    public string ContentTitle { get; private set; } = "";

    public IReadOnlyList<DiffRow> Content { get; private set; } = [];

    /// <summary>What of the result shown can be pasted into this program: Axiom's own fix, an install, or a patch to its own files.</summary>
    private PasteableText? Pasteable => _shown is null ? null : PasteableFix.For(_shown);

    private bool CanCopy => Pasteable is not null && PasteableFix.FitsThisProgram(_shown!);

    /// <summary>Why it can or cannot be copied: code from somebody else's answer is shown to read, and never handed over as this program's fix.</summary>
    public string CopySaid => _copiedSaid.Length > 0 ? _copiedSaid
        : _shown is null ? ""
        : Pasteable is not { } pasteable ? "There is no code in this one to copy. Open the page to read it."
        : CanCopy ? $"Copies {pasteable.Description}, ready to paste."
        : "This is code from somebody else's program, written for their version of the problem. Read it, then make the change in your own code yourself.";

    /// <summary>Opens the first result.</summary>
    public Task ShowFirstAsync() => HasResult ? ShowAsync(_browser.CurrentAsync) : Task.CompletedTask;

    private async Task ShowAsync(Func<CancellationToken, Task<ExaminedCandidate>> opens)
    {
        (_isOpening, _copiedSaid, _shown) = (true, "", null);
        ReadAgain();
        try
        {
            _shown = await opens(CancellationToken.None);
        }
        catch (Exception ex)
        {
            _log($"Could not open result {_browser.Index + 1}: {ex}");
        }

        _isOpening = false;
        (ContentTitle, Content) = _shown is null ? ("", []) : ContentOf(_shown);
        ReadAgain();
    }

    private void ReadAgain()
    {
        foreach (var press in new[] { Next, Copy, OpenPage }) press.AskAgain();
        AllChanged();
    }

    private static DiffRow Note(string text) => new() { Kind = DiffRowKind.Note, Text = text };

    private static DiffRow Added(string text) => new() { Kind = DiffRowKind.Added, Text = $"  {text}" };

    private (string Title, IReadOnlyList<DiffRow> Rows) ContentOf(ExaminedCandidate examined)
    {
        var candidate = examined.Candidate;
        if (candidate is { Tier: FixTier.Dependency, Command: { Length: > 0 } command })
            return candidate.CommandGoesIn is { } buildFile
                ? ($"What to add to {buildFile}",
                [
                    Note($"The code needs a library its {buildFile} does not name."), .. command.Split('\n').Select(Added),
                    Note($"Copy it into {buildFile}: Axiom does not make this change for you."),
                ])
                : ("What it runs",
                [
                    Note("The code is right; the environment is short of a package."), Added(command),
                    Note("Nothing in your files changes, only what is installed. Copy it and run it in a terminal."),
                ]);

        if (examined.CanApply)
        {
            var place = Pasteable?.Where is { Length: > 0 } where ? [Note($"Paste over {where}.")] : Array.Empty<DiffRow>();
            return examined.Into is { } package
                ? ($"The change, in {package.Name}",
                    [Note($"This is a fix for {package.Name} itself, installed at {package.Root}, and not a change to your own code."), .. DiffRow.Render(examined.Plan!)])
                : ("The change, and where it goes", [.. place, .. DiffRow.Render(examined.Plan!)]);
        }

        var said = examined.Harvest is { } harvest ? DiffRow.Render(harvest.Snippets) : [];
        if (examined.Plan is { CanApply: false } refused)
            return ("Why this will not apply to your code", [.. WhyRefused(examined, refused), .. said.Count > 0 ? [Note("What it says:"), .. said] : Array.Empty<DiffRow>()]);

        return (RelevanceCheck.IsFixFindersOwn(candidate) ? "What it says" : "What the answer says: code from somebody else's program, not yours",
            said.Count > 0 ? said : [Note("There is no code in it. Open the page to read it.")]);
    }

    private List<DiffRow> WhyRefused(ExaminedCandidate examined, ApplyPlan refused)
    {
        var rows = new List<DiffRow> { Note(refused.Explanation) };
        if (_outcome.Fingerprint?.NearestThirdPartyModule is { Length: > 0 } library && refused.Outcome is ApplyOutcome.RejectedPathNotFound)
            rows.Add(Note($"This is a fix for {library} itself, which is installed outside your project. Axiom only ever writes inside your own source folder, " +
                          $"so it will not patch an installed package. Upgrading {library} is usually the real fix here."));

        if (refused.Files.Count > 0)
        {
            rows.Add(Note("Where each file in the patch resolved to:"));
            rows.AddRange(refused.Files.Select(file => new DiffRow { Kind = DiffRowKind.Removed, Text = $"  {file.Path.Display}" }));
        }
        else if (examined.Harvest?.Patches is [{ } patch, ..])
        {
            rows.Add(Note("The patch changes these files, none of which are part of your program:"));
            rows.AddRange(patch.Files.Select(file => new DiffRow { Kind = DiffRowKind.Removed, Text = $"  {file.TargetPath}" }));
        }

        return rows;
    }

    private async Task CopyAsync()
    {
        if (Pasteable is not { } fix || !await _desktop.CopyAsync(fix.Text)) return;
        _log($"Copied {fix.Description} ({fix.Text.Length} characters).");
        _copiedSaid = fix.Where is { Length: > 0 } where ? $"Copied {Shown.Counted(fix.Text.Split('\n').Length, "line", "lines")}. Paste over {where}." : $"Copied {fix.Description}.";
        Changed(nameof(CopySaid));
    }

    private void OpenTheAddress()
    {
        if (WebAddress.OpenIn(_desktop, Candidate?.Url ?? _outcome.Best!.Url) is { } problem) _ = _desktop.TellAsync(problem);
    }
}
