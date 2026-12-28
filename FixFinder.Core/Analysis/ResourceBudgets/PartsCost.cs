namespace FixFinder.Core.Analysis.ResourceBudgets;

/// <summary>
/// The memory reading a file in parts was measured to take in one language, in megabytes, for parts of
/// <see cref="LargeFileBudget.DefaultLinesPerPart"/> lines: from it, and the memory free, comes how many parts are read at once.
/// </summary>
/// <param name="FirstPartMB">Axiom's own process, reading one part at a time.</param>
/// <param name="EachPartMB">Axiom's own process, for each part read at once past the first.</param>
/// <param name="ParserRunMB">One run of the language's parser, reading as many parts as a run reads.</param>
/// <param name="PartsPerRun">How many parts one run of the parser reads.</param>
public sealed record PartsCost(int FirstPartMB, int EachPartMB, int ParserRunMB, int PartsPerRun)
{
    /// <summary>
    /// Java's: its parser reads four parts to a run, as starting Java costs about half a second here, which, for parts read in
    /// under a second each, is better shared.
    /// </summary>
    public static PartsCost OfJava { get; } =
        new(LargeFileBudget.MeasuredFirstPartMB, LargeFileBudget.MeasuredMemoryPerPartMB, LargeFileBudget.MeasuredJavaRunMB, PartsPerRun: 4);

    /// <summary>
    /// Python's: a run for each part, as starting Python takes a small share of the time reading a part does, and the trees
    /// Python makes of a part's code take several times the memory Java's do.
    /// </summary>
    public static PartsCost OfPython { get; } =
        new(LargeFileBudget.MeasuredPythonFirstPartMB, LargeFileBudget.MeasuredMemoryPerPythonPartMB, LargeFileBudget.MeasuredPythonRunMB, PartsPerRun: 1);

    /// <summary>The memory reading a file one part at a time takes: Axiom's own process, and one run of the parser.</summary>
    public long FirstPartBytes => Bytes(FirstPartMB + ParserRunMB);

    /// <summary>The memory reading one more part at once takes: Axiom's own share of it, and its share of a run of the parser.</summary>
    public long BytesPerPart => Bytes(EachPartMB + ParserRunMB / PartsPerRun);

    /// <summary>The memory one more run of parts takes: a run of the parser, and Axiom's own share of each of the parts it reads.</summary>
    public long BytesOneRunNeeds(int partsInTheRun) => Bytes(ParserRunMB + (long)Math.Max(1, partsInTheRun) * EachPartMB);

    private static long Bytes(long megabytes) => megabytes * 1024 * 1024;
}
