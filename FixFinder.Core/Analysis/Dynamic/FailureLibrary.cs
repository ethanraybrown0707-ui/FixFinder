using System.Text.Json;
using System.Text.Json.Serialization;
using FixFinder.Core.Engine;

namespace FixFinder.Core.Analysis.Dynamic;

/// <summary>One argument of a kept call: the parameter it is given to, and its value written as Python source.</summary>
public sealed record KeptArgument(string Parameter, string Literal);

/// <summary>
/// A failing input a check ran and saw fail as worked out, kept so later checks of the same program run it again: the
/// program checked, the function called and the file it is in, the arguments it was given, what was typed into it, the
/// error it stopped with and on which line, and when.
/// </summary>
public sealed record KeptFailure(
    string Program, string File, string Function, IReadOnlyList<KeptArgument> Arguments, string Typed, string Error, int Line, DateTimeOffset Found)
{
    /// <summary>Whether two kept failures are the same call - the same function given the same values - whatever they stopped with.</summary>
    public bool SameCallAs(KeptFailure other) =>
        string.Equals(Program, other.Program, StringComparison.OrdinalIgnoreCase) && string.Equals(File, other.File, StringComparison.OrdinalIgnoreCase) &&
        Function == other.Function && Typed == other.Typed && Arguments.SequenceEqual(other.Arguments);
}

/// <summary>What running a kept failing input again showed.</summary>
public enum RunAgainOutcome
{
    /// <summary>It stopped with the same error it was kept for.</summary>
    StillFails,

    /// <summary>It stopped with another error.</summary>
    FailsOtherwise,

    /// <summary>It ran to its end without an error.</summary>
    RunsToItsEnd,

    /// <summary>It could not be run again as it was: the function or a parameter it was given is gone, or the run did not finish.</summary>
    NotRun,
}

/// <summary>A kept failing input run again in a later check, what came of it, and that said in a sentence.</summary>
public sealed record RanAgain(KeptFailure Kept, RunAgainOutcome Outcome, string Said);

/// <summary>
/// The failing inputs kept from earlier checks - the counterexample library. A call a check ran and saw fail as worked out
/// is kept; each later check of the same program runs every one kept for it again, so whether a mistake a run once showed
/// is still there is seen by running it, not guessed. One that runs to its end without an error is said to, once, and is
/// no longer kept. Kept in Axiom's data folder, beside the history, and only while the history is.
/// </summary>
public sealed class FailureLibrary
{
    /// <summary>The most kept for one program: the newest, when there are more.</summary>
    public const int MostForAProgram = 20;

    /// <summary>The most kept in all: the newest, when there are more.</summary>
    public const int MostKept = 500;

    public static readonly string FilePath = Path.Combine(DataFolder.Root, "failing-inputs.json");

    public List<KeptFailure> Failures { get; set; } = [];

    /// <summary>The file the library is read from and written back to.</summary>
    [JsonIgnore]
    public string KeptIn { get; private set; } = FilePath;

    public static FailureLibrary Load(string? path = null)
    {
        var file = path ?? FilePath;

        try
        {
            var library = (File.Exists(file) ? JsonSerializer.Deserialize<FailureLibrary>(File.ReadAllText(file), JsonOptions.Default) : null) ?? new FailureLibrary();
            library.KeptIn = file;
            return library;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return new FailureLibrary { KeptIn = file };
        }
    }

    /// <summary>Every failing input kept for a program, oldest first.</summary>
    public IReadOnlyList<KeptFailure> Of(string program) =>
        [.. Failures.Where(kept => string.Equals(kept.Program, program, StringComparison.OrdinalIgnoreCase)).OrderBy(kept => kept.Found)];

    /// <summary>
    /// Keeps the failing inputs a check saw fail, forgets those its runs again saw run to their end, and writes the library
    /// back. A call kept already keeps when it was first found. Gives back whether it could be written.
    /// </summary>
    public bool Update(IEnumerable<KeptFailure> found, IEnumerable<KeptFailure> runToTheirEnd)
    {
        var ended = runToTheirEnd.ToList();
        Failures.RemoveAll(kept => ended.Any(kept.SameCallAs));

        foreach (var failure in found.Where(failure => !Failures.Any(failure.SameCallAs)))
            Failures.Add(failure);

        Failures = [.. Failures.GroupBy(kept => kept.Program, StringComparer.OrdinalIgnoreCase)
            .SelectMany(forOneProgram => forOneProgram.OrderByDescending(kept => kept.Found).Take(MostForAProgram))
            .OrderByDescending(kept => kept.Found).Take(MostKept).OrderBy(kept => kept.Found)];

        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(KeptIn)!);
            File.WriteAllText(KeptIn, JsonSerializer.Serialize(this, JsonOptions.Default));
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }
}
