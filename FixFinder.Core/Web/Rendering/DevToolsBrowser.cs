using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using FixFinder.Core.Execution;

namespace FixFinder.Core.Web.Rendering;

/// <summary>A command the browser answered with an error, or did not answer.</summary>
public sealed class DevToolsException(string message) : Exception(message);

/// <summary>
/// A Chromium browser started with no window and a profile of its own, driven through its DevTools protocol: each command
/// sent over a WebSocket to the port the browser chose, each answer matched to its command by number. The browser is held
/// in a job, so it ends with Axiom even if Axiom is stopped, and it and its profile are removed when this is disposed.
/// </summary>
public sealed class DevToolsBrowser : IAsyncDisposable
{
    /// <summary>How long the browser has to start and say which port it listens on.</summary>
    private static readonly TimeSpan StartingTime = TimeSpan.FromSeconds(30);

    private readonly Process _process;
    private readonly ProgramJob? _job;
    private readonly string _profile;
    private readonly ClientWebSocket _socket;
    private readonly CancellationTokenSource _stopping = new();
    private readonly SemaphoreSlim _sending = new(1, 1);
    private readonly ConcurrentDictionary<int, TaskCompletionSource<JsonObject>> _answers = new();
    private readonly List<(string Method, string? Session, TaskCompletionSource<JsonObject> Seen)> _awaited = [];
    private readonly Task _reading;
    private int _lastCommand;

    /// <summary>Called for every event the browser sends, with its method, the session it came from and its parameters.</summary>
    public event Action<string, string?, JsonObject>? EventSent;

    private DevToolsBrowser(Process process, ProgramJob? job, string profile, ClientWebSocket socket)
    {
        (_process, _job, _profile, _socket) = (process, job, profile, socket);
        _reading = Task.Run(ReadAsync);
    }

    /// <summary>Starts the browser with no window and connects to it, or throws a <see cref="DevToolsException"/> saying why it could not.</summary>
    public static async Task<DevToolsBrowser> StartAsync(string browser, CancellationToken cancellationToken)
    {
        var profile = Path.Combine(Path.GetTempPath(), "axiom-browser-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(profile);

        var start = new ProcessStartInfo(browser)
        {
            UseShellExecute = false, RedirectStandardError = true, RedirectStandardOutput = true, CreateNoWindow = true,
        };
        foreach (var setting in new[]
                 {
                     "--headless", "--disable-gpu", "--no-first-run", "--no-default-browser-check", "--disable-extensions",
                     "--disable-sync", "--disable-background-networking", "--disable-component-update", "--mute-audio",
                     "--remote-debugging-port=0", $"--user-data-dir={profile}", "about:blank",
                 })
        {
            start.ArgumentList.Add(setting);
        }

        var process = Process.Start(start) ?? throw new DevToolsException($"{Path.GetFileName(browser)} could not be started.");
        var job = ProgramJob.Hold(process);
        // Read and dropped, so that a browser saying a lot cannot fill the pipe and stop.
        process.ErrorDataReceived += (_, _) => { };
        process.OutputDataReceived += (_, _) => { };
        process.BeginErrorReadLine();
        process.BeginOutputReadLine();

        try
        {
            var address = await PortSaidAsync(process, profile, cancellationToken);
            var socket = new ClientWebSocket();
            socket.Options.KeepAliveInterval = TimeSpan.Zero;
            await socket.ConnectAsync(address, cancellationToken);
            return new DevToolsBrowser(process, job, profile, socket);
        }
        catch
        {
            End(process, job, profile);
            throw;
        }
    }

    /// <summary>The address the browser listens on, read from the DevToolsActivePort file it writes in its profile once it is ready.</summary>
    private static async Task<Uri> PortSaidAsync(Process process, string profile, CancellationToken cancellationToken)
    {
        var portFile = Path.Combine(profile, "DevToolsActivePort");
        var waited = Stopwatch.StartNew();
        while (waited.Elapsed < StartingTime)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (process.HasExited) throw new DevToolsException($"The browser stopped as it started, with exit code {process.ExitCode}.");
            if (File.Exists(portFile))
            {
                try
                {
                    var lines = (await File.ReadAllLinesAsync(portFile, cancellationToken)).Where(line => line.Length > 0).ToArray();
                    if (lines.Length >= 2 && int.TryParse(lines[0], out var port)) return new Uri($"ws://127.0.0.1:{port}{lines[1]}");
                }
                catch (IOException)
                {
                    // Still being written; read again.
                }
            }

            await Task.Delay(100, cancellationToken);
        }

        throw new DevToolsException($"The browser did not say which port it listens on within {StartingTime.TotalSeconds:0} seconds.");
    }

    /// <summary>Sends a command - to the browser, or to one page's session - and gives back its answer, or throws when the browser answers with an error.</summary>
    public async Task<JsonObject> SendAsync(string method, JsonObject? parameters = null, string? session = null, CancellationToken cancellationToken = default)
    {
        var number = Interlocked.Increment(ref _lastCommand);
        var answer = new TaskCompletionSource<JsonObject>(TaskCreationOptions.RunContinuationsAsynchronously);
        _answers[number] = answer;

        var command = new JsonObject { ["id"] = number, ["method"] = method, ["params"] = parameters ?? new JsonObject() };
        if (session is not null) command["sessionId"] = session;
        var bytes = Encoding.UTF8.GetBytes(command.ToJsonString());
        // One message at a time: a WebSocket cannot send two at once.
        await _sending.WaitAsync(cancellationToken);
        try
        {
            await _socket.SendAsync(bytes, WebSocketMessageType.Text, true, cancellationToken);
        }
        finally
        {
            _sending.Release();
        }

        using var cancelled = cancellationToken.Register(() => answer.TrySetCanceled(cancellationToken));
        var reply = await answer.Task;
        if (reply["error"] is JsonObject error) throw new DevToolsException($"{method}: {error["message"]?.GetValue<string>() ?? error.ToJsonString()}");
        return reply["result"] as JsonObject ?? new JsonObject();
    }

    /// <summary>A task that finishes with the parameters of the next event of this method from this session.</summary>
    public Task<JsonObject> NextEvent(string method, string? session)
    {
        var seen = new TaskCompletionSource<JsonObject>(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (_awaited) _awaited.Add((method, session, seen));
        return seen.Task;
    }

    /// <summary>Reads every message the browser sends: an answer goes to its command, an event to whatever waits for it.</summary>
    private async Task ReadAsync()
    {
        var buffer = new byte[1 << 16];
        using var message = new MemoryStream();
        try
        {
            while (!_stopping.IsCancellationRequested && _socket.State == WebSocketState.Open)
            {
                var received = await _socket.ReceiveAsync(buffer, _stopping.Token);
                if (received.MessageType == WebSocketMessageType.Close) break;
                message.Write(buffer, 0, received.Count);
                if (!received.EndOfMessage) continue;

                var read = JsonNode.Parse(message.ToArray()) as JsonObject;
                message.SetLength(0);
                if (read is null) continue;

                if (read["id"] is JsonValue id && _answers.TryRemove(id.GetValue<int>(), out var answer))
                {
                    answer.TrySetResult(read);
                }
                else if (read["method"]?.GetValue<string>() is { } method)
                {
                    var session = read["sessionId"]?.GetValue<string>();
                    var parameters = read["params"] as JsonObject ?? new JsonObject();
                    EventSent?.Invoke(method, session, parameters);
                    lock (_awaited)
                    {
                        foreach (var waiting in _awaited.Where(each => each.Method == method && each.Session == session).ToList())
                        {
                            waiting.Seen.TrySetResult(parameters);
                            _awaited.Remove(waiting);
                        }
                    }
                }
            }
        }
        catch (Exception ex) when (ex is OperationCanceledException or WebSocketException or JsonException or ObjectDisposedException)
        {
            // The browser went, or this is being disposed; whatever waits is told below.
        }

        foreach (var answer in _answers.Values) answer.TrySetException(new DevToolsException("The browser stopped before it answered."));
        lock (_awaited)
            foreach (var waiting in _awaited) waiting.Seen.TrySetException(new DevToolsException("The browser stopped before it sent that."));
    }

    public async ValueTask DisposeAsync()
    {
        try
        {
            using var closing = new CancellationTokenSource(TimeSpan.FromSeconds(3));
            await SendAsync("Browser.close", cancellationToken: closing.Token);
        }
        catch (Exception ex) when (ex is DevToolsException or OperationCanceledException or WebSocketException or InvalidOperationException)
        {
            // Ended below either way.
        }

        _stopping.Cancel();
        try
        {
            await _reading.WaitAsync(TimeSpan.FromSeconds(3));
        }
        catch (TimeoutException)
        {
            // The socket is disposed below, which ends the read.
        }

        _socket.Dispose();
        End(_process, _job, _profile);
        _stopping.Dispose();
        _sending.Dispose();
    }

    /// <summary>Ends the browser and every process it started, and removes its profile.</summary>
    private static void End(Process process, ProgramJob? job, string profile)
    {
        try
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
                process.WaitForExit(5000);
            }
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            // Already gone.
        }

        job?.Dispose();
        process.Dispose();

        // The browser's helpers can hold its files for a moment after it ends.
        for (var attempt = 0; attempt < 10 && Directory.Exists(profile); attempt++)
        {
            try
            {
                Directory.Delete(profile, recursive: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Thread.Sleep(200);
            }
        }
    }
}
