using System.Text.Json;
using FixFinder.Core.Execution;

namespace FixFinder.Core.Analysis.Frontends;

/// <summary>
/// What the readers that run a language's own tool share - Python's ast, javac, Go's parser: how long the tool may take,
/// how the JSON it writes is read, and what to say when it wrote none.
/// </summary>
internal static class ReaderRuns
{
    /// <summary>How many seconds more a tool is given for each megabyte of the files it reads.</summary>
    public const int SecondsPerMegabyte = 15;

    /// <summary>
    /// How long a language's own tool may take to read files: <paramref name="shortest"/> - all a course program needs -
    /// and <see cref="SecondsPerMegabyte"/> seconds more for each megabyte the files hold. Python's ast took 54 seconds to
    /// read a 16 MB, 1,000,000-line file on the computer it was measured on, past the 30 seconds it was given before; it
    /// is now given 30 + 15 x 15.3 = about 260.
    /// </summary>
    public static TimeSpan TimeFor(IReadOnlyList<string> files, TimeSpan shortest)
    {
        long bytes = 0;
        foreach (var file in files)
        {
            try
            {
                bytes += new FileInfo(file).Length;
            }
            catch (Exception sizeUnknown) when (sizeUnknown is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
            {
            }
        }

        return shortest + TimeSpan.FromSeconds(SecondsPerMegabyte * (bytes / 1048576.0));
    }

    /// <summary>
    /// Reads the JSON a tool wrote as it comes from the file, never holding all of it as text first: for a 16 MB,
    /// 1,000,000-line Python file the tool writes 352 MB, which as .NET text would take twice that again. Every tool writes UTF-8.
    /// </summary>
    public static async Task<JsonDocument> ReadJsonAsync(string path, CancellationToken cancellationToken)
    {
        await using var written = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, bufferSize: 1 << 16,
            FileOptions.Asynchronous | FileOptions.SequentialScan);
        return await JsonDocument.ParseAsync(written, new JsonDocumentOptions { MaxDepth = 4096 }, cancellationToken);
    }

    /// <summary>
    /// Reads a file a tool wrote one JSON value to a line - Java's reader writes each file's tree on a line of its own -
    /// handing each to <paramref name="eachLine"/> and letting it go before the next is read, so only one file's tree is
    /// held at a time: four 28,604-line parts of a large file were 82 MB written, and held as one document their trees
    /// took more memory than a computer with 2 GB can give. The value handed over is only good until
    /// <paramref name="eachLine"/> returns. The reading is done on one of <see cref="TreeReadingThreads"/>.
    /// </summary>
    public static Task ReadEachLineAsync(string path, Action<JsonElement> eachLine, CancellationToken cancellationToken) =>
        TreeReadingThreads.RunAsync(() => ReadEachLine(path, eachLine, cancellationToken));

    private static void ReadEachLine(string path, Action<JsonElement> eachLine, CancellationToken cancellationToken)
    {
        using var written = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, bufferSize: 1 << 16, FileOptions.SequentialScan);

        // Grows to the longest line, so a line is always whole in it before it is read.
        var held = new byte[1 << 20];
        var lineStart = 0;
        var heldEnd = 0;
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var newline = held.AsSpan(lineStart, heldEnd - lineStart).IndexOf((byte)'\n');
            if (newline >= 0)
            {
                ReadLine(held.AsMemory(lineStart, newline), eachLine);
                lineStart += newline + 1;
                continue;
            }

            if (lineStart > 0)
            {
                Buffer.BlockCopy(held, lineStart, held, 0, heldEnd - lineStart);
                heldEnd -= lineStart;
                lineStart = 0;
            }

            if (heldEnd == held.Length) Array.Resize(ref held, held.Length * 2);
            var read = written.Read(held, heldEnd, held.Length - heldEnd);
            if (read == 0)
            {
                ReadLine(held.AsMemory(0, heldEnd), eachLine);
                return;
            }

            heldEnd += read;
        }
    }

    /// <summary>
    /// The threads large trees are read on. A JSON document borrows its largest arrays from .NET's shared pool, and each
    /// thread that gives one back keeps one of each size for the next time, never let go of until memory runs short: read
    /// on whichever of the thread pool's threads an await came back on, a 1,001,140-line file read in parts of 20,000
    /// lines held 112 MB more for each new thread a part was read on - 646 MB after 13 parts, still held after a full
    /// collection, until a 512 MB heap ran out. So trees are read on a few threads of their own, each read given to the
    /// first of them that is free: parts read one at a time are all read on the first, and only as many keep arrays as
    /// read at once.
    /// </summary>
    internal static class TreeReadingThreads
    {
        /// <summary>One for each four logical processors, at least one and at most four: parts are read four to each run of Java.</summary>
        public static int Count { get; } = Math.Clamp(Environment.ProcessorCount / 4, 1, 4);

        private static readonly object Gate = new();
        private static readonly Queue<Action> Waiting = new();
        private static readonly ReadingThread[] Threads = [.. Enumerable.Range(1, Count).Select(number => new ReadingThread(number))];

        /// <summary>Runs <paramref name="work"/> on the first of the threads that is free, or when one is; its exception, if any, is the task's.</summary>
        public static Task RunAsync(Action work)
        {
            var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            void Run()
            {
                try
                {
                    work();
                    done.SetResult();
                }
                catch (Exception failed)
                {
                    done.SetException(failed);
                }
            }

            ReadingThread? free;
            lock (Gate)
            {
                free = Threads.FirstOrDefault(thread => !thread.Busy);
                if (free is null) Waiting.Enqueue(Run);
                else free.Take(Run);
            }

            free?.Wake();
            return done.Task;
        }

        /// <summary>One of the threads: started the first time it is given a read, then waiting for the next.</summary>
        private sealed class ReadingThread(int number)
        {
            private readonly SemaphoreSlim _woken = new(0);
            private Action? _next;
            private Thread? _thread;
            private bool _started;

            /// <summary>Whether it has a read to do; changed only under <see cref="Gate"/>.</summary>
            public bool Busy { get; private set; }

            public void Take(Action work)
            {
                Busy = true;
                _next = work;
                _thread ??= new Thread(Loop) { IsBackground = true, Name = $"Axiom tree reading {number}" };
            }

            /// <summary>
            /// Starts it, the first time, or wakes it for the read it was given: called once for each read taken, by the one
            /// that gave it, so never twice at once - a thread is given another read only once it has finished the last.
            /// </summary>
            public void Wake()
            {
                if (_started)
                {
                    _woken.Release();
                    return;
                }

                _started = true;
                _thread!.Start();
            }

            private void Loop()
            {
                while (true)
                {
                    var work = _next;
                    while (work is not null)
                    {
                        work();
                        lock (Gate)
                        {
                            if (Waiting.Count > 0) work = Waiting.Dequeue();
                            else
                            {
                                work = null;
                                _next = null;
                                Busy = false;
                            }
                        }
                    }

                    _woken.Wait();
                }
            }
        }
    }

    private static void ReadLine(ReadOnlyMemory<byte> line, Action<JsonElement> eachLine)
    {
        var withoutEnd = line.Span.TrimEnd((byte)'\r');
        if (withoutEnd.Trim((byte)' ').IsEmpty) return;
        using var document = JsonDocument.Parse(line[..withoutEnd.Length], new JsonDocumentOptions { MaxDepth = 4096 });
        eachLine(document.RootElement);
    }

    /// <summary>
    /// Why a tool wrote nothing, for the reader's problem: it could not start, it ran out of the time it was given, or
    /// what it said - or that it said nothing, with how it stopped.
    /// </summary>
    /// <param name="couldNotRead">The start of the problem, naming the tool: "Python could not read the program".</param>
    public static string WhyNothingWritten(string couldNotRead, TargetRunResult run, TimeSpan allowed)
    {
        if (run.LaunchError is { } launchError) return launchError;
        if (run.Outcome == RunOutcome.TimedOut)
            return $"{couldNotRead}: it was still reading after the {allowed.TotalSeconds:0} seconds it was given for files of this size.";

        var said = string.Join(" ", run.Lines.Select(line => line.Text).Where(text => !string.IsNullOrWhiteSpace(text)));
        return said.Length > 0 ? $"{couldNotRead}: {said}" : $"{couldNotRead}: it stopped without saying why (exit code {run.ExitCode?.ToString() ?? "unknown"}).";
    }
}
