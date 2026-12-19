namespace FixFinder.Core.Analysis.Dynamic;

/// <summary>
/// How many of a check's runs of the program's own code are going at once: at most one for each processor the computer
/// has. On a computer with two, two runs share them and the rest wait their turn, each given the whole of its time limit
/// from when it starts - rather than every run starting together, a deep check's 24 Java compilers or Go builds each
/// with a twelfth of a processor and all holding their memory at the same moment.
/// </summary>
public static class RunsAtOnce
{
    /// <summary>The most at once: one for each processor this computer has, as .NET counts them for this process.</summary>
    public static int Most { get; } = Math.Max(1, Environment.ProcessorCount);

    /// <summary>
    /// Runs <paramref name="run"/> for each item, no more than <paramref name="mostAtOnce"/> - <see cref="Most"/> when not
    /// given - at once, and gives back what each gave in the items' order. Once <paramref name="cancellationToken"/> is
    /// cancelled, no run still waiting its turn is started.
    /// </summary>
    public static async Task<TResult[]> EachAsync<TItem, TResult>(IReadOnlyList<TItem> items, Func<TItem, Task<TResult>> run,
        CancellationToken cancellationToken, int? mostAtOnce = null)
    {
        using var turns = new SemaphoreSlim(Math.Max(1, mostAtOnce ?? Most));

        return await Task.WhenAll(items.Select(async item =>
        {
            await turns.WaitAsync(cancellationToken);
            try
            {
                // A stopped run gives up its turn, which can go to a run still waiting before that run's wait sees the stop.
                cancellationToken.ThrowIfCancellationRequested();
                return await run(item);
            }
            finally
            {
                turns.Release();
            }
        }));
    }
}
