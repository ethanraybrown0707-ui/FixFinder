namespace FixFinder.Core.LocalFixes;

/// <summary>
/// Reads each file once for one piece of work that goes over many findings - writing a report, say - and gives the same
/// reading back each time after. <see cref="SourceFile.Read(string?)"/> reads the whole file again on every call, to see by
/// its hash that it has not changed, so a report that read a file once for each finding in it read the file as many times:
/// 661 findings in the 31.8 MB file of benchmarks/java-monster-1500k were 21 GB read and hashed to write one report.
/// One piece of work sees one reading of each file, as it would if the file were read at its start; the next piece of
/// work, with a reader of its own, reads the file afresh. Made for one piece of work at a time, on one thread.
/// </summary>
public sealed class FilesReadOnce
{
    /// <summary>Each file read so far, by the path it was asked for by; null for one that could not be read as code.</summary>
    private readonly Dictionary<string, SourceFile?> _readings = new(StringComparer.Ordinal);

    /// <summary>The file's lines as <see cref="SourceFile.Read(string?)"/> gives them, read from the disk the first time only.</summary>
    public SourceFile? Read(string? path)
    {
        if (path is not { Length: > 0 }) return null;
        if (_readings.TryGetValue(path, out var readBefore)) return readBefore;

        var reading = SourceFile.Read(path);
        _readings[path] = reading;
        return reading;
    }
}
