using FixFinder.Core.Engine;

// What was kept while Axiom was called FixFinder, copied into Axiom's own folder the first time it starts.
DataFolder.CopyFromFixFinder();

// Ctrl+C stops the check and whatever program it was running, rather than leaving that program behind.
using var stopping = new CancellationTokenSource();

Console.CancelKeyPress += (_, e) =>
{
    e.Cancel = true;
    stopping.Cancel();
};

try
{
    return await CommandLine.RunAsync(args, Console.Out, Console.Error, stopping.Token);
}
catch (OperationCanceledException)
{
    await Console.Error.WriteLineAsync("axiom: stopped");
    return CommandLine.CouldNotCheck;
}
