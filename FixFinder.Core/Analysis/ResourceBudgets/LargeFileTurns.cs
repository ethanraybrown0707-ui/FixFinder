namespace FixFinder.Core.Analysis.ResourceBudgets;

/// <summary>
/// Turns for reading a large file again for its fixes - <see cref="LocalFixes.SourceFile.LargeFrom"/> or more - one at a
/// time in the whole of Axiom, and none before the check's own reading of the program has finished. Each such reading - a
/// fix tried in a copy, a fix compared with the code it changes - holds about as much memory as the check's own reading:
/// on the 150,000-line Java benchmark, fixes read at once beside the check's own reading held 7.6 GB. Taking turns keeps
/// that to one reading at a time; every reading still happens, only later.
/// </summary>
public static class LargeFileTurns
{
    private static readonly SemaphoreSlim OneAtATime = new(1, 1);

    /// <summary>
    /// Waits for <paramref name="notBefore"/> to finish, when there is one, and then for the turn; the turn is given back
    /// when what this returns is disposed.
    /// </summary>
    /// <param name="notBefore">What has to finish first - the check's own reading of the program - so the two are never held at once.</param>
    public static async Task<IDisposable> TakeAsync(Task? notBefore, CancellationToken cancellationToken)
    {
        if (notBefore is not null) await notBefore.WaitAsync(cancellationToken);
        await OneAtATime.WaitAsync(cancellationToken);
        return new Turn();
    }

    /// <summary>One reading's turn, given back once however many times it is disposed.</summary>
    private sealed class Turn : IDisposable
    {
        private int _givenBack;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _givenBack, 1) == 0) OneAtATime.Release();
        }
    }
}
