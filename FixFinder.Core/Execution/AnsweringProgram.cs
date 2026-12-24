using System.Diagnostics;
using System.Text;

namespace FixFinder.Core.Execution;

/// <summary>
/// A program kept running to answer one question after another, each question and each answer a line of text: started when the
/// first is asked, and ended once none has been asked for a while - or once it answers in a way that says it is not to be asked
/// again. Starting Node.js took most of the time of reading a TypeScript file, and a project has many.
/// </summary>
/// <remarks>
/// The program ends when it has nothing more to read - so it ends with FixFinder too, however FixFinder ends, as Windows then
/// closes what it reads from.
/// </remarks>
internal sealed class AnsweringProgram
{
    private static readonly TimeSpan KeptUnasked = TimeSpan.FromSeconds(10);

    private readonly object _oneAtATime = new();
    private readonly Timer _unasked;
    private Process? _running;
    private string _started = "";

    public AnsweringProgram() => _unasked = new Timer(_ => Stop());

    /// <summary>
    /// The line the program answers a one-line question with, or null when it ended instead of answering. An answer endsIt says
    /// the program is not to be asked again after ends it before any other question can be asked of it, as an answer it never gave,
    /// or a question it could not be asked, does; the next question starts it afresh.
    /// </summary>
    public string? Ask(string program, string arguments, string question, Func<string, bool>? endsIt = null)
    {
        lock (_oneAtATime)
        {
            _unasked.Change(Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
            try
            {
                if (_running is null || _running.HasExited || _started != $"{program} {arguments}") Start(program, arguments);

                _running!.StandardInput.Write(question + "\n");
                _running.StandardInput.Flush();
                var answer = _running.StandardOutput.ReadLine();

                if (answer is null || endsIt?.Invoke(answer) == true) Stop();
                else _unasked.Change(KeptUnasked, Timeout.InfiniteTimeSpan);
                return answer;
            }
            catch
            {
                Stop();
                throw;
            }
        }
    }

    private void Start(string program, string arguments)
    {
        Stop();
        _running = Process.Start(new ProcessStartInfo(program, arguments)
        {
            UseShellExecute = false,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
            StandardInputEncoding = new UTF8Encoding(false),
            StandardOutputEncoding = Encoding.UTF8,
        }) ?? throw new InvalidOperationException($"{program} did not start.");
        _running.BeginErrorReadLine();
        _started = $"{program} {arguments}";
    }

    /// <summary>Ends the program by leaving it nothing more to read; the next question starts it again.</summary>
    public void Stop()
    {
        lock (_oneAtATime)
        {
            if (_running is not { } ending) return;

            _running = null;
            try
            {
                ending.StandardInput.Close();
            }
            catch (IOException)
            {
                // It ended first.
            }

            ending.Dispose();
        }
    }
}
