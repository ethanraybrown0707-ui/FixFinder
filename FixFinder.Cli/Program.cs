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

// Output to a file or a pipe is UTF-8, so × and → in Axiom's messages arrive intact.
// A console window keeps its own code page: the check does not change it.
var (output, error) = CommandLineOutput.ForProcess();

try
{
    return await CommandLine.RunAsync(args, output, error, stopping.Token);
}
catch (OperationCanceledException)
{
    await error.WriteLineAsync("axiom: stopped");
    return CommandLine.CouldNotCheck;
}
