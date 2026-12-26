using System.Text;

namespace FixFinder.Core.LocalFixes;

/// <summary>
/// A source file read once and split into lines, keeping what is needed to write it back exactly. A file read again
/// unchanged - the same bytes, checked by their hash - gives back the same lines, not another copy: a check reads a file
/// for each of its stages, and a file of 150,000 lines is 150,000 strings each time.
/// </summary>
public sealed class SourceFile
{
    /// <summary>
    /// The largest file whose code is read: 64 MB, over a million lines of code. One larger is data or a dump, as a rule,
    /// and holding it as lines would take several times its size. Below it, a file is read whole however large; past
    /// <see cref="LargeFrom"/>, the checks that read it share out their time and say what they did not finish.
    /// </summary>
    public const long LargestRead = 64L * 1024 * 1024;

    /// <summary>
    /// The size from which a file is large: 2 MB, where reading code used to stop. Its checks are given a time each, so one
    /// check that grows faster than the file cannot hold up the rest, and the report says which ran out of it.
    /// </summary>
    public const long LargeFrom = 2L * 1024 * 1024;

    /// <summary>The files read lately, by full path, each with the hash of its bytes; kept while their lines come to less than <see cref="MostKeptBytes"/>.</summary>
    private static readonly LinkedList<(string Path, string Hash, long Bytes, SourceFile File)> Kept = new();

    /// <summary>How much of the files read lately is kept to give back again: 256 MB of their bytes.</summary>
    private const long MostKeptBytes = 256L * 1024 * 1024;

    public required string Path { get; init; }

    public required IReadOnlyList<string> Lines { get; init; }

    public string LineEnding { get; init; } = "\n";

    public bool EndsWithNewline { get; init; } = true;

    public bool HasByteOrderMark { get; init; }

    public int Count => Lines.Count;

    public string? Line(int number) => number >= 1 && number <= Lines.Count ? Lines[number - 1] : null;

    public static SourceFile? Read(string? path) => Read(path, keep: true);

    /// <summary>
    /// A file read without keeping it among the files read lately: one read once and then thrown away - a part of a file
    /// read in parts - would otherwise hold its lines, and their masked copies, until 256 MB of others pushed it out.
    /// </summary>
    public static SourceFile? ReadOnce(string? path) => Read(path, keep: false);

    private static SourceFile? Read(string? path, bool keep)
    {
        if (path is not { Length: > 0 }) return null;

        try
        {
            var info = new FileInfo(path);
            if (!info.Exists || info.Length > LargestRead) return null;

            var bytes = File.ReadAllBytes(path);
            if (bytes.AsSpan(0, Math.Min(bytes.Length, 8192)).IndexOf((byte)0) >= 0) return null;

            var fullPath = System.IO.Path.GetFullPath(path);
            var hash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes));
            if (KeptAs(fullPath, hash) is { } kept) return kept;

            var bom = bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF;
            var text = new UTF8Encoding(false).GetString(bytes, bom ? 3 : 0, bytes.Length - (bom ? 3 : 0));

            var endsWithNewline = text.EndsWith('\n');
            var body = !endsWithNewline ? text
                : text.EndsWith("\r\n", StringComparison.Ordinal) ? text[..^2]
                : text[..^1];

            var read = new SourceFile
            {
                Path = fullPath,
                Lines = new ReadLines(body.ReplaceLineEndings("\n").Split('\n')),
                LineEnding = text.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n",
                EndsWithNewline = endsWithNewline,
                HasByteOrderMark = bom,
                ContentHash = hash,
                ByteLength = bytes.Length,
            };
            if (keep) Keep(fullPath, hash, bytes.Length, read);
            return read;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return null;
        }
    }

    /// <summary>
    /// The lines of a file as read, which nothing can change: shared by every reading of the same bytes, so what is worked
    /// out from them once - the lines with their strings and comments blanked - holds for every check that reads them.
    /// </summary>
    public sealed class ReadLines(string[] lines) : IReadOnlyList<string>
    {
        public string this[int index] => lines[index];

        public int Count => lines.Length;

        public IEnumerator<string> GetEnumerator() => ((IEnumerable<string>)lines).GetEnumerator();

        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => lines.GetEnumerator();
    }

    /// <summary>The SHA-256 of the file's bytes as they were read, in hex; null for one made from lines rather than read.</summary>
    public string? ContentHash { get; init; }

    /// <summary>How many bytes the file was when read; 0 for one made from lines rather than read.</summary>
    public long ByteLength { get; init; }

    /// <summary>Whether the file is large - <see cref="LargeFrom"/> or more - so that its checks share out their time.</summary>
    public bool IsLarge => ByteLength >= LargeFrom;

    /// <summary>The file read before with exactly these bytes, moved to the front of those kept; null when it was not kept.</summary>
    private static SourceFile? KeptAs(string fullPath, string hash)
    {
        lock (Kept)
        {
            for (var node = Kept.First; node is not null; node = node.Next)
            {
                if (!string.Equals(node.Value.Path, fullPath, StringComparison.OrdinalIgnoreCase)) continue;
                if (node.Value.Hash != hash) return null;
                Kept.Remove(node);
                Kept.AddFirst(node);
                return node.Value.File;
            }

            return null;
        }
    }

    /// <summary>Keeps a file just read in place of what was kept for its path, letting go of the least lately read past <see cref="MostKeptBytes"/>.</summary>
    private static void Keep(string fullPath, string hash, long bytes, SourceFile file)
    {
        lock (Kept)
        {
            for (var node = Kept.First; node is not null; node = node.Next)
            {
                if (!string.Equals(node.Value.Path, fullPath, StringComparison.OrdinalIgnoreCase)) continue;
                Kept.Remove(node);
                break;
            }

            Kept.AddFirst((fullPath, hash, bytes, file));
            var keptBytes = Kept.Sum(each => each.Bytes);
            while (keptBytes > MostKeptBytes && Kept.Last is { } leastLately && Kept.Count > 1)
            {
                keptBytes -= leastLately.Value.Bytes;
                Kept.RemoveLast();
            }
        }
    }

    public byte[] Render(IReadOnlyList<string> lines)
    {
        // The bytes are counted first and each line written straight into one array of that size: a file of a million
        // lines would otherwise be held as a joined text, that text again with its last line ending, its bytes, and its
        // bytes again after the byte order mark - five copies of it at once, for every change compiled.
        var encoding = new UTF8Encoding(HasByteOrderMark);
        var preamble = encoding.GetPreamble();
        var lineEndingBytes = encoding.GetBytes(LineEnding);
        var endings = Math.Max(lines.Count - 1, 0) + (EndsWithNewline ? 1 : 0);
        long size = preamble.Length + (long)endings * lineEndingBytes.Length;
        foreach (var line in lines) size += encoding.GetByteCount(line);

        var rendered = new byte[size];
        preamble.CopyTo(rendered, 0);
        var written = preamble.Length;
        for (var index = 0; index < lines.Count; index++)
        {
            if (index > 0)
            {
                lineEndingBytes.CopyTo(rendered, written);
                written += lineEndingBytes.Length;
            }

            written += encoding.GetBytes(lines[index], rendered.AsSpan(written));
        }

        if (EndsWithNewline) lineEndingBytes.CopyTo(rendered, written);
        return rendered;
    }
}
