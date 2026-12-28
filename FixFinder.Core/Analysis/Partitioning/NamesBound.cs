namespace FixFinder.Core.Analysis.Partitioning;

/// <summary>
/// The names a Python file binds - by def, class, import, assignment, a loop, a with, global - in the file itself and in each
/// of its classes, and which it binds more than once: a call by a name bound once runs what was bound there, wherever in the
/// file the call is, and one bound twice may run either. Each name is kept as 64 bits worked out from it, so a file of
/// millions of functions takes a few bytes for each; two names that came to the same bits would only be taken for one name
/// bound twice, which leaves a call unresolved rather than resolved to the wrong function.
/// </summary>
internal sealed class NamesBound
{
    /// <summary>The scope of names written in the file itself, outside every class and function.</summary>
    public const string InTheFile = "";

    /// <summary>The scope a class's own name is kept in, wherever in the file the class is written.</summary>
    private const string OfAClass = "class ";

    private readonly HashSet<ulong> _bound = [];
    private readonly HashSet<ulong> _boundAgain = [];
    private readonly HashSet<ulong> _alwaysRaises = [];

    public void Bind(string scope, ulong name)
    {
        var inScope = Mixed(HashOf(scope), name);
        if (!_bound.Add(inScope)) _boundAgain.Add(inScope);
    }

    public void BindClass(ReadOnlySpan<char> name) => Bind(OfAClass, HashOf(name));

    public bool Binds(string scope, ReadOnlySpan<char> name) => _bound.Contains(Mixed(HashOf(scope), HashOf(name)));

    public bool BindsMoreThanOnce(string scope, ReadOnlySpan<char> name) => _boundAgain.Contains(Mixed(HashOf(scope), HashOf(name)));

    /// <summary>Keeps that the function bound to a name just read never comes back, as it always raises.</summary>
    public void AlwaysRaises(string scope, ReadOnlySpan<char> name) => _alwaysRaises.Add(Mixed(HashOf(scope), HashOf(name)));

    /// <summary>Whether a name is bound once, to a function that always raises.</summary>
    public bool NeverComesBack(string scope, ReadOnlySpan<char> name) => _alwaysRaises.Contains(Mixed(HashOf(scope), HashOf(name))) && !BindsMoreThanOnce(scope, name);

    public bool WritesMoreThanOneClassNamed(ReadOnlySpan<char> name) => BindsMoreThanOnce(OfAClass, name);

    private const ulong FirstHash = 14695981039346656037, HashStep = 1099511628211;

    /// <summary>A name as 64 bits: the FNV-1a hash of its characters, the same in every run.</summary>
    public static ulong HashOf(ReadOnlySpan<char> name)
    {
        var hash = FirstHash;
        foreach (var character in name) hash = (hash ^ character) * HashStep;
        return hash;
    }

    private static ulong Mixed(ulong scope, ulong name) => (scope ^ (name + 0x9E3779B97F4A7C15 + (scope << 6) + (scope >> 2))) * HashStep;
}
