using FixFinder.Core.Analysis.Checks;
using FixFinder.Core.Analysis.ResourceBudgets;
using FixFinder.Core.Engine;
using FixFinder.Core.Execution;
using FixFinder.Core.Execution.Libraries;
using FixFinder.Core.LocalFixes;
using FixFinder.Core.Security;

namespace FixFinder.Presentation;

/// <summary>One of a setting's choices: what it says and what it is.</summary>
public sealed record Choice<T>(string Said, T Value);

/// <summary>A language, and the program that runs it here: each one found, or that none was.</summary>
public sealed record LanguageHere(string Name, string Said, bool IsFound);

/// <summary>A setting chosen from a list, which does something as soon as it is chosen.</summary>
public sealed class Setting<T>(Action<T> chosen) : Observable
{
    private Choice<T>? _choice;
    private bool _isFilling;

    public IReadOnlyList<Choice<T>> Choices { get; private set; } = [];

    public Choice<T>? Choice
    {
        get => _choice;
        set
        {
            if (!_isFilling && value is not null && Set(ref _choice, value)) chosen(value.Value);
        }
    }

    public void Fill(IEnumerable<Choice<T>> choices, T saved)
    {
        _isFilling = true;
        Choices = [.. choices];
        Changed(nameof(Choices));
        _choice = Choices.FirstOrDefault(choice => EqualityComparer<T>.Default.Equals(choice.Value, saved));
        Changed(nameof(Choice));
        _isFilling = false;
    }

    /// <summary>Fills it with numbers, smallest first, with the one saved among them where it is none of the usual ones.</summary>
    public void Fill(IEnumerable<T> usual, T saved, Func<T, string> said) => Fill(usual.Append(saved).Distinct().Order().Select(value => new Choice<T>(said(value), value)), saved);
}

/// <summary>
/// The choices that are the person's own, each saved as it is made; where Axiom keeps its data; the keys for searching online; and which
/// languages this computer can run.
/// </summary>
public sealed class SettingsPage : PageModel
{
    private readonly IDesktop _desktop;
    private StoredCredentials _stored = new(null, null);
    private string _gitHubToken = "";
    private string _stackExchangeKey = "";
    private string _keysSaid = "";
    private IReadOnlyList<KeptNow>? _kept;
    private bool _measuringKept;

    public SettingsPage(AnalysisSession session, IDesktop desktop) : base(session)
    {
        _desktop = desktop;
        Appearance = new Setting<AppearanceChoice>(appearance =>
        {
            Preferences.Appearance = appearance;
            _desktop.Paint(appearance);
            Save();
        });
        RunTimeLimit = new Setting<TimeSpan>(limit =>
        {
            Preferences.RunSeconds = (int)limit.TotalSeconds;
            TargetFactory.RunTimeLimit = Preferences.RunTimeLimit;
            Save();
        });
        RestoreLibraries = new Setting<RestoreChoice>(restore =>
        {
            Preferences.RestoreLibraries = restore;
            Save();
        });
        CheckTime = new Setting<int>(seconds => Change(budget => budget.MaxUnitTimeSeconds = seconds));
        SolverWork = new Setting<long>(work => Change(budget => budget.MaxSolverWork = work));
        JavaInPartsFrom = new Setting<int>(megabytes => Change(budget => budget.ReadInPartsFromMB = megabytes));
        PythonInPartsFrom = new Setting<int>(megabytes => Change(budget => budget.ReadPythonInPartsFromMB = megabytes));
        LinesPerPart = new Setting<int>(lines => Change(budget => budget.LinesPerPart = lines));
        Pace = new Setting<ResourceProfile>(pace => Change(budget => budget.Profile = pace));

        OpenDataFolder = new Press(OpenTheDataFolder);
        ExportSettings = new Press(() => _ = ExportAsync());
        ClearKept = new Press(() => _ = ClearKeptAsync(), () => _kept is { Count: > 0 });
        Reset = new Press(() => _ = ResetAsync());
        SaveKeys = new Press(SaveTheKeys, () => CanKeepKeys);
        ClearGitHubToken = new Press(() => ForgetKey(_stored with { GitHubToken = null }, "The token goes when you press Save keys."), () => _stored.GitHubToken is not null);
        ClearStackExchangeKey = new Press(() => ForgetKey(_stored with { StackExchangeKey = null }, "The key goes when you press Save keys."), () => _stored.StackExchangeKey is not null);
    }

    private Preferences Preferences => Session.Preferences;

    public Setting<AppearanceChoice> Appearance { get; }

    public Setting<TimeSpan> RunTimeLimit { get; }

    public Setting<RestoreChoice> RestoreLibraries { get; }

    public Setting<int> CheckTime { get; }

    public Setting<long> SolverWork { get; }

    public Setting<int> JavaInPartsFrom { get; }

    public Setting<int> PythonInPartsFrom { get; }

    public Setting<int> LinesPerPart { get; }

    public Setting<ResourceProfile> Pace { get; }

    public Press OpenDataFolder { get; }

    public Press ExportSettings { get; }

    public Press ClearKept { get; }

    public Press Reset { get; }

    public Press SaveKeys { get; }

    public Press ClearGitHubToken { get; }

    public Press ClearStackExchangeKey { get; }

    /// <summary>A choice another page shows was changed and saved.</summary>
    public event Action? Saved;

    private void Save()
    {
        Preferences.Save();
        Saved?.Invoke();
    }

    private LargeFileBudget Budget => Preferences.LargeFiles;

    /// <summary>For the next analysis: one already running keeps the budget it started with.</summary>
    private void Change(Action<LargeFileBudget> change)
    {
        var budget = Budget.WithinRanges();
        change(budget);
        Preferences.LargeFiles = budget.WithinRanges();
        foreach (var property in new[]
                 {
                     nameof(ChecksAtOnce), nameof(ChecksAtOnceSaid), nameof(CheckMemory), nameof(CheckMemorySaid), nameof(PartsAtOnce), nameof(PartsAtOnceSaid), nameof(IsPaceCustom),
                     nameof(BudgetSaid),
                 }) Changed(property);
        Save();
    }

    public int MostChecksAtOnce => Math.Min(Math.Max(Environment.ProcessorCount, Budget.MaxConcurrentUnits), LargeFileBudget.ConcurrentUnitsRange.Most);

    /// <summary>How many of a large file's checks run at once, which is how many processor cores they can keep busy.</summary>
    public double ChecksAtOnce
    {
        get => Budget.MaxConcurrentUnits;
        set
        {
            if ((int)Math.Round(value) is var checks and > 0 && checks != Budget.MaxConcurrentUnits) Change(budget => budget.MaxConcurrentUnits = checks);
        }
    }

    public string ChecksAtOnceSaid => $"{Budget.MaxConcurrentUnits} of {Environment.ProcessorCount} cores";

    private const double MegabytesInAStep = 256;

    public double LeastCheckMemory => MegabytesInAStep * 2;

    /// <summary>The most the slider offers: this computer's own memory, or what is chosen now where that is more.</summary>
    public double MostCheckMemory => Math.Min(LargeFileBudget.MemoryRange.Most, Math.Max(Math.Max(LeastCheckMemory * 2, Budget.MaxAnalysisMemoryMB),
        Math.Floor(MemoryNow.Read().TotalBytes / 1048576.0 / MegabytesInAStep) * MegabytesInAStep));

    public double CheckMemoryStep => MegabytesInAStep;

    /// <summary>The memory a large file's checks may hold before more of them wait, in megabytes.</summary>
    public double CheckMemory
    {
        get => Budget.MaxAnalysisMemoryMB;
        set
        {
            if ((int)Math.Round(value) is var megabytes and > 0 && megabytes != Budget.MaxAnalysisMemoryMB) Change(budget => budget.MaxAnalysisMemoryMB = megabytes);
        }
    }

    public string CheckMemorySaid => Budget.MaxAnalysisMemoryMB >= 1024 ? $"{Budget.MaxAnalysisMemoryMB / 1024.0:0.##} GB" : $"{Budget.MaxAnalysisMemoryMB} MB";

    public int MostPartsAtOnce => Math.Min(Math.Max(Environment.ProcessorCount, Budget.PartsAtOnce), LargeFileBudget.PartsAtOnceRange.Most);

    public double PartsAtOnce
    {
        get => Budget.PartsAtOnce;
        set
        {
            if ((int)Math.Round(value) is var parts and > 0 && parts != Budget.PartsAtOnce) Change(budget => budget.PartsAtOnce = parts);
        }
    }

    public string PartsAtOnceSaid => Budget.PartsAtOnce == 1 ? "One at a time" : $"{Budget.PartsAtOnce} at once";

    /// <summary>The parts at once and the lines in a part are chosen only for the Custom pace: every other pace works them out.</summary>
    public bool IsPaceCustom => Budget.Profile == ResourceProfile.Custom;

    public string BudgetSaid => $"With the memory free now, a Java file would be read {Budget.PlanNow().Why}, and a Python one {Budget.PlanNow(PartsCost.OfPython).Why}. " +
                                "Every pace reads every line with every check.";

    public bool WindowsRunUntilClosed
    {
        get => Preferences.WindowsRunUntilClosed;
        set
        {
            if (Preferences.WindowsRunUntilClosed == value) return;
            Preferences.WindowsRunUntilClosed = value;
            Changed();
            Save();
        }
    }

    public bool KeepHistory
    {
        get => Preferences.KeepHistory;
        set
        {
            if (Preferences.KeepHistory == value) return;
            Preferences.KeepHistory = value;
            Changed();
            Save();
        }
    }

    public string RestoreWarning => $"{LibraryRestore.ScriptsWarning} Python's go into the project's own .venv, npm's into node_modules, Go's and Dart's into their caches. " +
                                    "Analysing never downloads anything by itself.";

    public string DataFolderPath => DataFolder.Root;

    /// <summary>How much Axiom keeps to save doing it again: programs built, compiles, search answers.</summary>
    public string CacheSize => _kept is { } kept ? $"Cache size: {Shown.Size(kept.Sum(kind => kind.Bytes))}" : "Cache size: working it out...";

    public string CacheHolds => _kept switch
    {
        null => "",
        [] => "Nothing is kept.",
        var kept => string.Join(", ", kept.Select(kind => $"{Shown.Counted(kind.Count, kind.Kind.One, kind.Kind.Many)} ({Shown.Size(kind.Bytes)})")) +
                    ". Each is made again when it is needed, and cleared by itself once it has not been used for weeks.",
    };

    /// <summary>Adds up what is kept, away from the window: a folder of thousands of programs takes seconds to look through.</summary>
    public async Task MeasureKeptAsync()
    {
        if (_measuringKept) return;
        _measuringKept = true;
        try { _kept = await Task.Run(() => KeptOnDisk.Measure(KeptOnDisk.Kinds)); }
        finally { _measuringKept = false; }

        Changed(nameof(CacheSize));
        Changed(nameof(CacheHolds));
        ClearKept.AskAgain();
    }

    public bool CanKeepKeys => TokenStore.IsSupported;

    public string GitHubToken { get => _gitHubToken; set => Set(ref _gitHubToken, value ?? ""); }

    public string StackExchangeKey { get => _stackExchangeKey; set => Set(ref _stackExchangeKey, value ?? ""); }

    public string GitHubTokenKept => $"Stored: {TokenStore.Mask(_stored.GitHubToken)}";

    public string StackExchangeKeyKept => $"Stored: {TokenStore.Mask(_stored.StackExchangeKey)}";

    public string KeysSaid => !CanKeepKeys ? "Axiom keeps keys encrypted by Windows for your account alone. This system has nothing it uses for that yet, so searches here are made without a key." : _keysSaid;

    public string KeysKeptIn => TokenStore.FilePath;

    /// <summary>The languages this computer can run now, with the program that runs each and where it was found.</summary>
    public IReadOnlyList<LanguageHere> Languages { get; private set; } = [];

    private static readonly int[] CheckTimes = [15, 30, 60, 120, 300, 600];
    private static readonly long[] SolverWorks = [250_000, 1_000_000, 4_000_000, 16_000_000];
    private static readonly int[] InPartsFrom = [2, 4, 8, 16, 32, 64];
    private static readonly int[] LinesInAPart = [5_000, 10_000, 20_000, 50_000, 100_000];

    public override void Refresh()
    {
        _stored = TokenStore.Load();
        Appearance.Fill([new("Same as the system", AppearanceChoice.System), new("Light", AppearanceChoice.Light), new("Dark", AppearanceChoice.Dark)], Preferences.Appearance);
        RunTimeLimit.Fill(TargetFactory.RunTimeLimitChoices, Preferences.RunTimeLimit, TimeSaid);
        RestoreLibraries.Fill([new("Never", RestoreChoice.Never), new("Ask me first", RestoreChoice.Ask), new("Automatically", RestoreChoice.Automatically)], Preferences.RestoreLibraries);
        CheckTime.Fill(CheckTimes, Budget.MaxUnitTimeSeconds, seconds => TimeSaid(TimeSpan.FromSeconds(seconds)));
        SolverWork.Fill(SolverWorks, Budget.MaxSolverWork, work => work == PathFollowing.MostWorkPerProgram ? $"{work:N0} (the usual)" : work.ToString("N0"));
        JavaInPartsFrom.Fill(InPartsFrom, Budget.ReadInPartsFromMB, megabytes => $"{megabytes} MB");
        PythonInPartsFrom.Fill(InPartsFrom, Budget.ReadPythonInPartsFromMB, megabytes => $"{megabytes} MB");
        LinesPerPart.Fill(LinesInAPart, Budget.LinesPerPart, lines => $"{lines:N0} lines");
        Pace.Fill(
        [
            new("Automatic, from the memory free", ResourceProfile.Automatic), new("Eco, one part at a time", ResourceProfile.Eco),
            new("Balanced, half the processors", ResourceProfile.Balanced), new("Performance, more memory", ResourceProfile.Performance),
            new("Custom, the two below", ResourceProfile.Custom),
        ], Budget.Profile);
        foreach (var press in new[] { SaveKeys, ClearGitHubToken, ClearStackExchangeKey }) press.AskAgain();
        base.Refresh();
        if (Languages.Count == 0) _ = FindLanguagesAsync();
        _ = MeasureKeptAsync();
    }

    /// <summary>Asks each language's program for its version, away from the window, as starting them all takes a moment.</summary>
    private async Task FindLanguagesAsync()
    {
        Languages = [new LanguageHere("Looking…", "Asking each language's program for its version", false)];
        Languages = LanguagesIn(await Task.Run(Toolchains.Describe));
        Changed(nameof(Languages));
    }

    /// <summary>Each language named once, with its programs a line each: a line that begins with a space goes on with the language above it.</summary>
    private static IReadOnlyList<LanguageHere> LanguagesIn(IReadOnlyList<string> described)
    {
        var found = new List<LanguageHere>();
        foreach (var line in described)
        {
            if (line.StartsWith(' ') && found.Count > 0) found[^1] = found[^1] with { Said = $"{found[^1].Said}\n{line.Trim()}" };
            else if (line.Split(':', 2) is [var name, var said])
                found.Add(new LanguageHere(name.Trim(), said.Trim(), !said.Contains("not found", StringComparison.Ordinal) && !said.Contains("no compiler found", StringComparison.Ordinal)));
        }

        return [.. found.OrderByDescending(language => language.IsFound)];
    }

    /// <summary>"30 seconds", "1 minute", "5 minutes".</summary>
    private static string TimeSaid(TimeSpan limit) =>
        limit.TotalSeconds < 60 ? $"{limit.TotalSeconds:0} seconds" : limit.TotalMinutes == 1 ? "1 minute" : $"{limit.TotalMinutes:0} minutes";

    private void ForgetKey(StoredCredentials left, string said)
    {
        _stored = left;
        (GitHubToken, StackExchangeKey, _keysSaid) = ("", "", said);
        ClearGitHubToken.AskAgain();
        ClearStackExchangeKey.AskAgain();
        AllChanged();
    }

    private void SaveTheKeys()
    {
        static string? TypedOr(string typed, string? kept) => typed.Trim() is { Length: > 0 } given ? given : string.IsNullOrWhiteSpace(kept) ? null : kept;
        var keys = new StoredCredentials(TypedOr(GitHubToken, _stored.GitHubToken), TypedOr(StackExchangeKey, _stored.StackExchangeKey));

        if (keys.GitHubToken is null && keys.StackExchangeKey is null) TokenStore.Clear();
        else if (!TokenStore.Save(keys))
        {
            _ = _desktop.TellAsync("The keys could not be encrypted and stored, so they have not been saved.");
            return;
        }

        Session.Http.SetGitHubToken(keys.GitHubToken);
        Session.Http.SetStackExchangeKey(keys.StackExchangeKey);
        ForgetKey(keys, "Saved.");
    }

    private void OpenTheDataFolder()
    {
        Directory.CreateDirectory(DataFolder.Root);
        if (_desktop.Open(DataFolder.Root) is { } problem) _ = _desktop.TellAsync(problem);
    }

    /// <summary>Saves these choices as a file to keep or move to another computer. The keys are never in it.</summary>
    private async Task ExportAsync()
    {
        if (await _desktop.ChooseWhereToSaveAsync("Export Axiom's settings", "Axiom settings.json", new FileKind("JSON", [".json"])) is { } path && !Preferences.Save(path))
            await _desktop.TellAsync("The settings could not be saved there.");
    }

    private async Task ClearKeptAsync()
    {
        if (!await _desktop.AskAsync("Delete everything Axiom keeps to save doing it again? Programs are built again the next time they are analysed, a large file stopped part-way is read " +
                                     "from its start, and each search answer is fetched again, which uses up some of the searches the services allow. " +
                                     "The history, the settings and the files kept from before a fix stay as they are.", "Delete it")) return;

        _kept = null;
        Changed(nameof(CacheSize));
        Changed(nameof(CacheHolds));
        ClearKept.AskAgain();
        await Task.Run(() => KeptOnDisk.ClearAll(KeptOnDisk.Kinds));
        await MeasureKeptAsync();
    }

    private async Task ResetAsync()
    {
        if (!await _desktop.AskAsync("Put every setting back as it was before any was chosen? The depth of an analysis and Learn or Fix are reset as well. " +
                                     "The history, the keys and what is kept from searches stay as they are.", "Reset the settings")) return;
        Preferences.ResetToDefaults();
        TargetFactory.RunTimeLimit = Preferences.RunTimeLimit;
        _desktop.Paint(Preferences.Appearance);
        Save();
        Refresh();
    }
}
