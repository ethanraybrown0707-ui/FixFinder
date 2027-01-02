using System.Text.Json;
using FixFinder.Core;
using FixFinder.Core.Engine;

namespace FixFinder.Presentation;

/// <summary>
/// The findings the person said to leave out of the list, for each program by the finding's fingerprint - a hash of its rule, its file's
/// name and its line's code, as the history keeps it. A finding is only left out of the list: the health, the counts and a saved report
/// have it all the same, and it comes back when its line changes.
/// </summary>
public sealed class IgnoredFindings
{
    private static string UsualPath => Path.Combine(DataFolder.Root, "ignored.json");

    private readonly string _path;
    private readonly Dictionary<string, HashSet<string>> _byProgram;

    private IgnoredFindings(string path, Dictionary<string, HashSet<string>> byProgram) => (_path, _byProgram) = (path, byProgram);

    public static IgnoredFindings Load(string? path = null)
    {
        path ??= UsualPath;
        var byProgram = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
        try
        {
            if (File.Exists(path) && JsonSerializer.Deserialize<Dictionary<string, List<string>>>(File.ReadAllText(path)) is { } kept)
                foreach (var (file, fingerprints) in kept) byProgram[file] = new HashSet<string>(fingerprints, StringComparer.Ordinal);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            // A list that cannot be read leaves nothing out, which shows too much rather than too little.
        }

        return new IgnoredFindings(path, byProgram);
    }

    public bool Has(string? file, string fingerprint) => file is not null && _byProgram.TryGetValue(file, out var ignored) && ignored.Contains(fingerprint);

    /// <summary>Leaves a finding out, or puts it back, and writes that down. Whether it could be written.</summary>
    public bool Set(string file, string fingerprint, bool ignored)
    {
        if (!_byProgram.TryGetValue(file, out var ofProgram)) _byProgram[file] = ofProgram = new HashSet<string>(StringComparer.Ordinal);
        if (ignored) ofProgram.Add(fingerprint);
        else ofProgram.Remove(fingerprint);
        if (ofProgram.Count == 0) _byProgram.Remove(file);

        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            File.WriteAllText(_path, JsonSerializer.Serialize(_byProgram.ToDictionary(kept => kept.Key, kept => kept.Value.Order(StringComparer.Ordinal).ToList()), JsonOptions.Default));
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }
}
