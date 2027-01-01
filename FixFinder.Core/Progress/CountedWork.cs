namespace FixFinder.Core.Progress;

/// <summary>
/// How much of one step of an analysis is done, counted as it is done: 39 of 104 checks, 18,200 of 29,728 functions, 60,000 of
/// 150,000 lines. Only finished work is counted, and a step's unit never changes while it goes on.
/// </summary>
/// <param name="Step">What the step does, as it is shown: "Following every value through the code".</param>
/// <param name="One">One of what is counted: "function".</param>
/// <param name="Many">Several of them: "functions".</param>
public sealed record CountedWork(string Step, string One, string Many, long Done, long Total)
{
    /// <summary>Whether the step ended before all of it was done, as one that failed or was given up does.</summary>
    public bool EndedEarly { get; init; }

    public bool IsFinished => EndedEarly || Done >= Total;
}
