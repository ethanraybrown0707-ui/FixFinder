using System.Collections.Frozen;
using System.Reflection;

namespace FixFinder.Core.Analysis.Frontends;

/// <summary>What one of PHP's own functions takes and gives back.</summary>
/// <param name="Returns">Each kind of value it can give back, as PHP names them: <c>int</c> and <c>false</c> for strpos.</param>
/// <param name="ByReference">The places of the arguments it can change.</param>
/// <param name="ChangesTheRest">Whether it can change every argument from the last of those places on.</param>
internal sealed record PhpOwnFunction(IReadOnlyList<string> Returns, IReadOnlyList<int> ByReference, bool ChangesTheRest)
{
    public bool Changes(int place) => ByReference.Contains(place) || ChangesTheRest && ByReference.Count > 0 && place >= ByReference[^1];
}

/// <summary>
/// PHP's own functions, as PHP 8.4.29 itself lists them: PhpFunctions.txt holds what its ReflectionFunction said of each, one to
/// a line - its name, what it gives back, and the arguments it takes by reference.
/// </summary>
internal static class PhpFunctions
{
    private static readonly Lazy<FrozenDictionary<string, PhpOwnFunction>> All = new(Load);

    /// <summary>What a function of PHP's own takes and gives back, or null where PHP has none of the name.</summary>
    public static PhpOwnFunction? Named(string name) => All.Value.GetValueOrDefault(name);

    private static FrozenDictionary<string, PhpOwnFunction> Load()
    {
        var functions = new Dictionary<string, PhpOwnFunction>(StringComparer.OrdinalIgnoreCase);
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("FixFinder.Core.Analysis.Frontends.PhpFunctions.txt");
        if (stream is null) return functions.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase);

        using var reader = new StreamReader(stream);
        while (reader.ReadLine() is { } line)
        {
            var parts = line.Split(' ');
            if (parts.Length < 2) continue;

            var changed = parts.Length > 2 ? parts[2] : "";
            functions[parts[0]] = new PhpOwnFunction(
                parts[1].Split('|'),
                changed.TrimEnd('+').Split(',', StringSplitOptions.RemoveEmptyEntries).Select(int.Parse).ToList(),
                changed.EndsWith('+'));
        }

        return functions.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase);
    }
}
