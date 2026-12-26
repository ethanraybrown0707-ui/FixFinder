using System.Collections;
using System.Text;

namespace FixFinder.Core.Benchmarking.GroundTruth;

/// <summary>
/// A file's lines up to the last asked for, holding the text of only those asked for - read as the file streams past, never
/// held whole, and no further than that last line - so an answer key can be checked against a file of a billion lines. A
/// line not asked for reads as empty; going through them gives the lines asked for alone, in order.
/// </summary>
public sealed class PickedLines : IReadOnlyList<string>
{
    private readonly SortedDictionary<int, string> _picked;

    private PickedLines(SortedDictionary<int, string> picked, int count)
    {
        _picked = picked;
        Count = count;
    }

    /// <summary>How many lines were read: up to the last asked for, or to the file's end when it has fewer.</summary>
    public int Count { get; }

    public string this[int index] => _picked.TryGetValue(index + 1, out var text) ? text : "";

    public IEnumerator<string> GetEnumerator() => _picked.Values.GetEnumerator();

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

    /// <summary>Reads the file once, keeping the lines whose numbers - from 1 - are asked for.</summary>
    public static async Task<PickedLines> ReadAsync(string path, IReadOnlySet<int> wanted, CancellationToken cancellationToken)
    {
        var picked = new SortedDictionary<int, string>();
        var lineNumber = 0;
        var lastWanted = wanted.Count == 0 ? 0 : wanted.Max();
        await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 20, FileOptions.SequentialScan | FileOptions.Asynchronous);
        using var reader = new StreamReader(stream, new UTF8Encoding(false), detectEncodingFromByteOrderMarks: true, bufferSize: 1 << 20);
        while (lineNumber < lastWanted && await reader.ReadLineAsync(cancellationToken) is { } line)
        {
            lineNumber++;
            if (wanted.Contains(lineNumber)) picked[lineNumber] = line;
        }

        return new PickedLines(picked, lineNumber);
    }
}
