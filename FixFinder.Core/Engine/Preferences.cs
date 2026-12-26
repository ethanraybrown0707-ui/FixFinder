using System.Text.Json;
using System.Text.Json.Serialization;
using FixFinder.Core.Checking;
using FixFinder.Core.Execution;
using FixFinder.Core.Execution.Libraries;

namespace FixFinder.Core.Engine;

/// <summary>Which colours the window uses, and whether that is a choice or whatever Windows is set to.</summary>
public enum AppearanceChoice
{
    /// <summary>Follow whatever Windows is set to, and what FixFinder does when nobody has chosen.</summary>
    System,

    Light,

    Dark,
}

/// <summary>
/// What a finding shows first: the way to the fix for someone learning, or the fix itself for someone who wants it fixed.
/// The explanations are the same in both - only whether the corrected code waits to be asked for.
/// </summary>
public enum WorkingMode
{
    /// <summary>The corrected code waits behind a button, so the fix can be worked out from what is wrong and tried first.</summary>
    Learn,

    /// <summary>The corrected code is shown with each finding straight away.</summary>
    Fix,
}

/// <summary>
/// The few choices that belong to the person rather than to any one run, kept between sessions.
/// </summary>
/// <remarks>
/// Deliberately not where credentials go: those are encrypted for this user by <c>TokenStore</c> and a plain JSON file
/// is the wrong place for them. What is here is a preference - readable, and harmless to lose. A file that cannot be
/// read is treated as one that was never written, because refusing to open the window over a malformed preference
/// would be a poor trade.
/// </remarks>
public sealed class Preferences
{
    public static readonly string FilePath = Path.Combine(DataFolder.Root, "preferences.json");

    /// <summary>Light, dark, or whatever Windows is set to - which is the one chosen for anybody who has not.</summary>
    public AppearanceChoice Appearance { get; set; } = AppearanceChoice.System;

    /// <summary>Whether a finding's corrected code waits to be asked for, or is shown straight away - Learn unless chosen.</summary>
    public WorkingMode Mode { get; set; } = WorkingMode.Learn;

    /// <summary>How many seconds a run is given, as chosen in Settings.</summary>
    public int RunSeconds { get; set; } = (int)TargetFactory.DefaultTimeout.TotalSeconds;

    /// <summary>The time a run is given: the seconds chosen, or the default for a number outside a second to an hour.</summary>
    [JsonIgnore]
    public TimeSpan RunTimeLimit =>
        TargetFactory.IsRunTimeLimit(TimeSpan.FromSeconds(RunSeconds)) ? TimeSpan.FromSeconds(RunSeconds) : TargetFactory.DefaultTimeout;

    /// <summary>
    /// Whether a program with a window runs until its window is closed, rather than for the time a run is given - so it
    /// can be used before FixFinder checks what it did.
    /// </summary>
    public bool WindowsRunUntilClosed { get; set; }

    /// <summary>
    /// Whether the libraries a project names that are not on this computer are restored before it is checked - which
    /// downloads them - and whether to ask first. Never, unless chosen.
    /// </summary>
    public RestoreChoice RestoreLibraries { get; set; } = RestoreChoice.Never;

    /// <summary>How far a check goes - quick, standard or deep - as chosen on the overview or in Settings: standard unless chosen.</summary>
    public CheckDepth Depth { get; set; } = CheckDepth.Standard;

    /// <summary>
    /// Whether each check is written to the history the overview, the projects and the reports are made from: kept unless
    /// turned off. Turned off, a check is remembered only until the window closes.
    /// </summary>
    public bool KeepHistory { get; set; } = true;

    /// <summary>What a large file's checks may spend - how many at once, how long each, the memory and the solver's work - as chosen in Settings.</summary>
    public Analysis.ResourceBudgets.LargeFileBudget LargeFiles { get; set; } = Analysis.ResourceBudgets.LargeFileBudget.Default;

    /// <summary>
    /// The preferences written down last time. What earlier versions of FixFinder wrote and this one no longer asks - a
    /// depth of explanation, a version of each language - is passed over, as each program's version is now worked out
    /// from its project and its code.
    /// </summary>
    public static Preferences Load(string? path = null)
    {
        var file = path ?? FilePath;

        try
        {
            if (!File.Exists(file)) return new Preferences();

            var loaded = JsonSerializer.Deserialize<Preferences>(File.ReadAllText(file), JsonOptions.Default) ?? new Preferences();

            // A choice this version has no name for is taken as never, so nothing is downloaded that nobody chose.
            if (!Enum.IsDefined(loaded.RestoreLibraries)) loaded.RestoreLibraries = RestoreChoice.Never;
            if (!Enum.IsDefined(loaded.Depth)) loaded.Depth = CheckDepth.Standard;
            loaded.LargeFiles = (loaded.LargeFiles ?? Analysis.ResourceBudgets.LargeFileBudget.Default).WithinRanges();
            return loaded;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return new Preferences();
        }
    }

    /// <summary>
    /// Puts every choice back to what Axiom does when nobody has chosen. The history, the keys for searching online and the
    /// cache are not preferences, and are left as they are.
    /// </summary>
    public void ResetToDefaults()
    {
        var defaults = new Preferences();
        Appearance = defaults.Appearance;
        Mode = defaults.Mode;
        RunSeconds = defaults.RunSeconds;
        WindowsRunUntilClosed = defaults.WindowsRunUntilClosed;
        RestoreLibraries = defaults.RestoreLibraries;
        Depth = defaults.Depth;
        KeepHistory = defaults.KeepHistory;
        LargeFiles = defaults.LargeFiles;
    }

    /// <summary>Writes the preferences, and says whether it managed to - saving one is never worth an error dialog.</summary>
    public bool Save(string? path = null)
    {
        var file = path ?? FilePath;

        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllText(file, JsonSerializer.Serialize(this, JsonOptions.Default));
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }
}
