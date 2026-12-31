using FixFinder.Core.Analysis.Ir;

namespace FixFinder.Core.Analysis.Abstract;

/// <summary>
/// The references a C++ or C# function declares, and what each is another name for. After int&amp; alias = rows - in C#, ref int
/// alias = ref rows - alias and rows are one variable: a value written to either is the value of both, and what is learned of one
/// is true of the other. A reference bound one way or another - int&amp; larger = a &gt; b ? a : b, or a C# one bound again - may
/// be either, so a write to it leaves neither known, and a write to either leaves it unknown.
/// </summary>
/// <remarks>
/// A reference that may be another name for a variable other code can reach - an int&amp; parameter, which is the
/// caller's variable, or a reference to a global - can be changed by any call, as that variable can.
/// </remarks>
public sealed class References
{
    private static readonly IReadOnlySet<string> NoNames = new HashSet<string>();

    private readonly Dictionary<string, HashSet<string>> _same;
    private readonly Dictionary<string, HashSet<string>> _maybe;

    private References(Dictionary<string, HashSet<string>> same, Dictionary<string, HashSet<string>> maybe, IReadOnlySet<string> outside, Dictionary<string, Expr> places)
    {
        Places = places;
        _same = same;
        _maybe = maybe;
        Outside = outside;
    }

    /// <summary>For a function that declares no reference, or a language that has none.</summary>
    public static References None { get; } = new([], [], NoNames, []);

    /// <summary>
    /// The references that are names for a part of something and no variable of their own: an item in int&amp; first = marks[0] and in
    /// for (int&amp; mark : marks), a field in int&amp; width = box.width, what a pointer points at in int&amp; number = *place. Each is
    /// given with what it names: writing to it writes there, and writing there changes it.
    /// </summary>
    public IReadOnlyDictionary<string, Expr> Places { get; }

    /// <summary>Every name that shares its variable with another, or may.</summary>
    public IEnumerable<string> Shared => _same.Keys.Concat(_maybe.Keys);

    /// <summary>
    /// The places a value given to a variable may change: those in what the variable holds. A variable whose address was handed out, and
    /// one that is a place's name itself, may be any of them.
    /// </summary>
    public IEnumerable<string> PlacesChangedWith(string written, bool mayBePointedAt) =>
        Places.Where(place => place.Key != written && (mayBePointedAt || Places.ContainsKey(written) || Holder(place.Value) is not { } holder || holder == written))
            .Select(place => place.Key);

    /// <summary>The variable that holds a place: marks for marks[0], this-&gt;marks[0] and marks.front(); null when it cannot be told.</summary>
    private static string? Holder(Expr place) => place switch
    {
        Name { Identifier: not "this" and var name } => name,
        Member { Target: Name { Identifier: "this" }, MemberName: var field } => field,
        Member { Target: var target } => Holder(target),
        ElementAccess { Target: var target } => Holder(target),
        Call { Callee: Member { Target: var target } } => Holder(target),
        Cast { Value: var value } => Holder(value),
        _ => null,
    };

    /// <summary>The names that may stand for a variable other code can reach, which any call may change.</summary>
    public IReadOnlySet<string> Outside { get; }

    /// <summary>The other names certainly given to the variable <paramref name="name"/> names.</summary>
    public IReadOnlySet<string> Same(string name) => _same.TryGetValue(name, out var same) ? same : NoNames;

    /// <summary>The other names that may be given to the variable <paramref name="name"/> names, or may not.</summary>
    public IReadOnlySet<string> Maybe(string name) => _maybe.TryGetValue(name, out var maybe) ? maybe : NoNames;

    /// <summary>Every other name the variable may go by.</summary>
    public IEnumerable<string> Sharing(string name) => Same(name).Concat(Maybe(name));

    public static References Of(IrFunction function, SourceLanguage language)
    {
        if (language is not (SourceLanguage.Cpp or SourceLanguage.CSharp)) return None;

        var parameters = language == SourceLanguage.Cpp ? function.Parameters.Where(parameter => parameter.ByReference).Select(parameter => parameter.Name).ToList() : [];
        var declares = IrWalk.Statements(function.Body).OfType<Declare>().ToList();
        var types = function.Parameters.Select(parameter => (parameter.Name, parameter.Type)).Concat(declares.Select(declare => (Name: declare.Variable, declare.Type)))
            .GroupBy(typed => typed.Name, StringComparer.Ordinal)
            .ToDictionary(named => named.Key, named => named.First().Type, StringComparer.Ordinal);

        // const long& wide = count, with count an int, is bound to a long made from count's value, not to count.
        bool Converted(Declare reference, string target) =>
            types.TryGetValue(target, out var targetType) && IsNumber(reference.Type) && IsNumber(targetType) && reference.Type.Name != targetType.Name;

        var borrowed = declares.Where(declare => declare is { Lifetime: Lifetime.Borrowed, Initial: not null }).ToList();
        var boundAgain = borrowed.GroupBy(declare => declare.Variable, StringComparer.Ordinal).Where(bindings => bindings.Count() > 1).Select(bindings => bindings.Key)
            .ToHashSet(StringComparer.Ordinal);
        var bound = borrowed
            .Select(declare => (
                Reference: declare.Variable,
                Certain: Certainly(declare.Initial!) is { } target && !Converted(declare, target) ? target : null,
                Possibly: Possibly(declare.Initial!)))
            .Where(binding => binding.Certain is not null || binding.Possibly.Count > 0)
            .Select(binding => binding is { Certain: { } once } && boundAgain.Contains(binding.Reference) ? binding with { Certain = null, Possibly = [once] } : binding)
            .ToList();
        var places = PlacesOf(function, borrowed);
        if (bound.Count == 0 && parameters.Count == 0 && places.Count == 0) return None;

        // Names bound to each other, one variable for each group: int& a = x; int& b = a makes a, b and x one.
        var group = new Dictionary<string, string>(StringComparer.Ordinal);
        string Root(string name)
        {
            while (group.TryGetValue(name, out var up) && up != name) name = up;
            return name;
        }

        foreach (var (reference, certain, _) in bound)
            if (certain is not null && Root(reference) is var one && Root(certain) is var other && one != other) group[one] = other;

        var groups = bound.SelectMany(binding => binding.Possibly.Append(binding.Reference).Concat(binding.Certain is { } certain ? [certain] : []))
            .Distinct(StringComparer.Ordinal)
            .GroupBy(Root, StringComparer.Ordinal)
            .ToDictionary(members => members.Key, members => members.ToHashSet(StringComparer.Ordinal), StringComparer.Ordinal);

        var same = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        foreach (var members in groups.Values.Where(members => members.Count > 1))
            foreach (var member in members)
                same[member] = members.Where(other => other != member).ToHashSet(StringComparer.Ordinal);

        // What is bound one way or another: each name of the reference's variable may be each name of either's.
        var maybe = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        void MayBeOne(string first, string second)
        {
            foreach (var one in groups[Root(first)])
                foreach (var other in groups[Root(second)])
                {
                    if (one == other || same.TryGetValue(one, out var certain) && certain.Contains(other)) continue;
                    (maybe.TryGetValue(one, out var known) ? known : maybe[one] = new HashSet<string>(StringComparer.Ordinal)).Add(other);
                    (maybe.TryGetValue(other, out var back) ? back : maybe[other] = new HashSet<string>(StringComparer.Ordinal)).Add(one);
                }
        }

        foreach (var (reference, _, possibly) in bound)
            foreach (var either in possibly)
                MayBeOne(reference, either);

        // Every name of a variable that may be one other code reaches: an int& parameter's, or a global's.
        var locals = IrWalk.LocalNames(function, assigningDeclares: false);
        var reached = parameters.Concat(groups.Values.SelectMany(members => members).Where(name => !locals.Contains(name))).ToList();
        var outside = reached.Concat(reached.SelectMany(name => same.TryGetValue(name, out var others) ? others : []))
            .Concat(reached.SelectMany(name => maybe.TryGetValue(name, out var others) ? others : []))
            .ToHashSet(StringComparer.Ordinal);

        return new References(same, maybe, outside, places);
    }

    /// <summary>The references bound to a part of something, and those a loop gives each item's place in turn.</summary>
    private static Dictionary<string, Expr> PlacesOf(IrFunction function, List<Declare> borrowed)
    {
        var places = new Dictionary<string, Expr>(StringComparer.Ordinal);
        foreach (var reference in borrowed)
            if (Certainly(reference.Initial!) is null && Possibly(reference.Initial!).Count == 0 && PlaceIn(reference.Initial!) is { } place)
                places[reference.Variable] = place;

        foreach (var loop in IrWalk.Statements(function.Body).OfType<ForEach>().Where(loop => loop.ByReference))
            foreach (var item in IrWalk.Bound(loop.Target))
                places[item] = new ElementAccess(loop.Items.Span, loop.Items, Opaque.Of(loop.Items.Span, "an item"));

        return places;
    }

    /// <summary>The place a reference is bound to, when it is one. A const reference to 5, or to a + b, has a value of its own.</summary>
    private static Expr? PlaceIn(Expr initial) => initial switch
    {
        ElementAccess or Member or Call => initial,
        Cast { Value: var value } => PlaceIn(value),

        // auto &[left, right] = both: each is a name for a part of what is taken apart.
        Opaque { What: "part of a value", Parts: [var whole] } => new ElementAccess(initial.Span, whole, initial),
        Opaque => initial,
        _ => null,
    };

    /// <summary>A number type as the C reader names it, which a const reference to another number type is not bound to.</summary>
    private static bool IsNumber(IrType type) =>
        type.Arguments.Count == 0 && type.Name is "int" or "uint" or "long" or "ulong" or "short" or "ushort" or "sbyte" or "byte" or "double" or "float" or "bool";

    /// <summary>The variable a reference is certainly bound to: rows for int&amp; r = rows, count for this-&gt;count.</summary>
    private static string? Certainly(Expr initial) => initial switch
    {
        Name { Identifier: var name } when name != "this" => name,
        Member { Target: Name { Identifier: "this" }, MemberName: var field } => field,
        Cast { Value: var value } => Certainly(value),
        _ => null,
    };

    /// <summary>The variables a reference bound one way or another may be bound to: a and b for c ? a : b.</summary>
    private static List<string> Possibly(Expr initial) => initial switch
    {
        Conditional choice => [.. Either(choice.WhenTrue), .. Either(choice.WhenFalse)],
        Cast { Value: var value } => Possibly(value),
        _ => [],
    };

    private static IEnumerable<string> Either(Expr branch) =>
        Certainly(branch) is { } name ? [name] : Possibly(branch);
}
