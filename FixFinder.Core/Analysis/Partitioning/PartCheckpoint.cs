using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace FixFinder.Core.Analysis.Partitioning;

/// <summary>
/// What has been found in each part of a file read in parts, written down as each part ends - so a check that is stopped, or
/// whose computer sleeps or restarts, goes on from the part it had reached instead of from the start. What was kept is used
/// only for the same file, unchanged - its size, when it was written, and its first and last megabyte the same - cut into the
/// same parts, by the same build of Axiom; anything else starts afresh.
/// </summary>
public sealed class PartCheckpoint : IDisposable
{
    // What a method gives back holds ranges that run to infinity, which JSON writes only by name.
    private static readonly JsonSerializerOptions OnOneLine = new()
    {
        WriteIndented = false, NumberHandling = System.Text.Json.Serialization.JsonNumberHandling.AllowNamedFloatingPointLiterals,
    };

    private readonly StreamWriter? _writer;
    private readonly Dictionary<int, PartOutcome> _finished;
    private readonly object _writing = new();
    private bool _full;

    private PartCheckpoint(string? path, StreamWriter? writer, Dictionary<int, PartOutcome> finished)
    {
        Path = path;
        _writer = writer;
        _finished = finished;
    }

    /// <summary>Where it is kept, or null when nothing is kept.</summary>
    public string? Path { get; }

    /// <summary>The parts found in by an earlier check of the same file, unchanged, by their numbers.</summary>
    public IReadOnlyDictionary<int, PartOutcome> Finished => _finished;

    /// <summary>A checkpoint that keeps nothing, for a check with nowhere to keep it.</summary>
    public static PartCheckpoint None { get; } = new(null, null, []);

    /// <summary>
    /// Opens what was kept for this file, cut as <paramref name="outline"/> cuts it, in <paramref name="folder"/>: the parts
    /// already found in when it is the same file and the same cuts, or a fresh start otherwise.
    /// </summary>
    public static PartCheckpoint Open(string folder, FileOutline outline)
    {
        try
        {
            Directory.CreateDirectory(folder);
            var identity = IdentityOf(outline);
            var path = System.IO.Path.Combine(folder, $"{Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(outline.File.ToLowerInvariant())))[..16]}.jsonl");
            var finished = new Dictionary<int, PartOutcome>();

            if (File.Exists(path))
            {
                using var reader = new StreamReader(path, new UTF8Encoding(false));
                if (reader.ReadLine() == identity)
                {
                    while (reader.ReadLine() is { Length: > 0 } line)
                    {
                        // A line cut short when the check stopped mid-write is the one part that is read again.
                        PartOutcome? kept;
                        try { kept = JsonSerializer.Deserialize<PartOutcome>(line, OnOneLine); }
                        catch (JsonException) { break; }
                        if (kept is not null) finished[kept.Number] = kept;
                    }
                }
                else
                {
                    reader.Close();
                    File.Delete(path);
                }
            }

            // Written afresh with what is kept, so a line cut short by a stop is not kept after it.
            var writer = new StreamWriter(new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.Read), new UTF8Encoding(false));
            writer.WriteLine(identity);
            foreach (var kept in finished.Values.OrderBy(part => part.Number)) writer.WriteLine(JsonSerializer.Serialize(kept, OnOneLine));
            writer.Flush();
            return new PartCheckpoint(path, writer, finished);
        }
        catch (Exception unwritable) when (unwritable is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            return None;
        }
    }

    /// <summary>Writes down what was found in a part as soon as it ends.</summary>
    public void Keep(PartOutcome outcome)
    {
        if (_writer is null || _full) return;
        var line = JsonSerializer.Serialize(outcome, OnOneLine);
        lock (_writing)
        {
            try
            {
                _writer.WriteLine(line);
                _writer.Flush();
            }
            catch (IOException)
            {
                // No room on the disk, most often: the analysis goes on, and one stopped from here on reads these parts again.
                _full = true;
            }
        }
    }

    /// <summary>Removes what was kept, once every part has been found in and the file's report is whole.</summary>
    public void Finish()
    {
        if (_writer is null || Path is null) return;
        Close(_writer);
        try { File.Delete(Path); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    public void Dispose()
    {
        if (_writer is not null) Close(_writer);
    }

    private void Close(StreamWriter writer)
    {
        try { lock (_writing) writer.Dispose(); }
        catch (IOException) { }
    }

    /// <summary>
    /// What makes two readings of a file the same: its path, size and time written, a hash of its first and last megabyte, how
    /// it is cut, and the build of Axiom reading it.
    /// </summary>
    private static string IdentityOf(FileOutline outline)
    {
        const int megabyte = 1024 * 1024;
        using var stream = new FileStream(outline.File, FileMode.Open, FileAccess.Read, FileShare.Read);
        var first = new byte[(int)Math.Min(megabyte, stream.Length)];
        stream.ReadExactly(first);
        var last = new byte[(int)Math.Min(megabyte, stream.Length)];
        stream.Seek(-last.Length, SeekOrigin.End);
        stream.ReadExactly(last);

        var cuts = string.Join(",", outline.Parts.Select(part => part.LastLine));
        var said = string.Join("|", outline.File.ToLowerInvariant(), outline.Bytes, outline.LastWritten.Ticks,
            Convert.ToHexString(SHA256.HashData(first)), Convert.ToHexString(SHA256.HashData(last)),
            Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(cuts))),
            typeof(PartCheckpoint).Assembly.ManifestModule.ModuleVersionId);
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(said)));
    }
}
