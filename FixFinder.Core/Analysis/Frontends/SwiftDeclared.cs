using FixFinder.Core.Analysis.Ir;

namespace FixFinder.Core.Analysis.Frontends;

/// <summary>What a Swift program declares, over all its files: its types with what extensions add to them, and the functions and variables outside them.</summary>
internal sealed class SwiftDeclared
{
    /// <summary>A type of the program's own, or one of Swift's that the program adds to.</summary>
    internal sealed class Kind(string name)
    {
        public string Name => name;

        /// <summary>The declaration that makes it, or null where the program only adds to it.</summary>
        public SwiftTypeDeclaration? Made { get; set; }

        /// <summary>Whether two types go by this name, which cannot be told apart by it.</summary>
        public bool IsTwo { get; set; }

        public Dictionary<string, SwiftType?> Properties { get; } = new(StringComparer.Ordinal);

        /// <summary>The properties that hold nothing and are worked out each time they are read.</summary>
        public HashSet<string> WorkedOut { get; } = new(StringComparer.Ordinal);

        /// <summary>The properties of the type itself and not of each of its values.</summary>
        public HashSet<string> Shared { get; } = new(StringComparer.Ordinal);

        public List<SwiftFunction> Functions { get; } = [];
        public List<SwiftCaseMade> Cases { get; } = [];
        public List<string> Above { get; } = [];

        /// <summary>Whether giving one to another name makes a copy of it.</summary>
        public bool IsAValue => Made is { Kind: SwiftKind.Struct or SwiftKind.Enum };

        /// <summary>Whether its cases hold nothing, so that two of one case are the same.</summary>
        public bool HasPlainCases => Cases.Count > 0 && Cases.All(made => made.Holds.Count == 0);
    }

    private readonly Dictionary<string, Kind> _kinds = new(StringComparer.Ordinal);
    private readonly List<SwiftFunction> _functions = [];
    private readonly Dictionary<string, SwiftType?> _variables = new(StringComparer.Ordinal);
    private readonly Dictionary<string, SwiftType?> _otherNames = new(StringComparer.Ordinal);

    /// <summary>A file's own statements and declarations, without the #if around any of them.</summary>
    public static IEnumerable<SwiftNode> Plain(IEnumerable<SwiftNode> nodes) => nodes.SelectMany(node => node is SwiftWays ways ? Plain(ways.Read) : [node]);

    public void Gather(IEnumerable<SwiftNode> nodes)
    {
        foreach (var node in Plain(nodes))
        {
            switch (node)
            {
                case SwiftTypeDeclaration type: Gather(type); break;
                case SwiftFunction function: _functions.Add(function); break;
                case SwiftTypeName { Type: { } type } name: _otherNames[name.Name] = _otherNames.ContainsKey(name.Name) ? null : type; break;
                case SwiftVariables variables:
                    foreach (var made in variables.Made)
                        if (made.Name is { } called) _variables[called] = made.Type ?? Given(made.Value);
                        else foreach (var part in NamesIn(made.Pattern)) _variables[part] = null;
                    break;
            }
        }
    }

    private void Gather(SwiftTypeDeclaration type)
    {
        if (!_kinds.TryGetValue(type.Name, out var kind)) _kinds[type.Name] = kind = new Kind(type.Name);
        if (type.Kind != SwiftKind.Extension)
        {
            kind.IsTwo |= kind.Made is not null;
            kind.Made ??= type;
        }

        kind.Above.AddRange(type.Above.Select(above => above.Name));
        foreach (var member in Plain(type.Members))
        {
            switch (member)
            {
                case SwiftFunction function: kind.Functions.Add(function); break;
                case SwiftCases cases: kind.Cases.AddRange(cases.Made); break;
                case SwiftTypeDeclaration inner: Gather(inner); break;
                case SwiftTypeName { Type: { } other } name: _otherNames[name.Name] = _otherNames.ContainsKey(name.Name) ? null : other; break;
                case SwiftVariables variables:
                    foreach (var made in variables.Made)
                    {
                        if (made.Name is not { } called) continue;
                        kind.Properties[called] = made.Type ?? Given(made.Value);
                        if (made.Get is not null || made.IsOnlyAsked || variables.Is("lazy") || variables.Attributes.Count > 0) kind.WorkedOut.Add(called);
                        if (IsShared(variables)) kind.Shared.Add(called);
                    }

                    break;
            }
        }
    }

    public static bool IsShared(SwiftDeclaration declaration) => declaration.Is("static") || declaration.Is("class");

    /// <summary>The names a pattern gives to what it takes apart.</summary>
    public static IEnumerable<string> NamesIn(SwiftPattern? pattern) => pattern switch
    {
        SwiftNamed named => [named.Name],
        SwiftTyped typed => NamesIn(typed.Inner),
        SwiftThere there => NamesIn(there.Inner),
        SwiftOfType of => NamesIn(of.Inner),
        SwiftParts parts => parts.Items.SelectMany(item => NamesIn(item.Part)),
        SwiftCasePattern { Values: { } values } => values.SelectMany(item => NamesIn(item.Part)),
        _ => [],
    };

    /// <summary>The type of a value where the way it is written says it: 0, "", [1, 2], Cart("Ada"), [Int](). Null for anything else.</summary>
    private static SwiftType? Given(SwiftExpr? value) => value switch
    {
        SwiftConstant { Kind: not LiteralKind.Null } constant => SwiftReader.TypeOf(constant),
        SwiftPrefix { Sign: "-" or "+", Operand: SwiftConstant constant } => SwiftReader.TypeOf(constant),
        SwiftText => Of(value, "String"),
        SwiftList { Items: { Count: > 0 } items } when Given(items[0]) is { } item && items.All(each => Given(each)?.Written == item.Written) => Of(value, "Array", item),
        SwiftMap { Pairs: { Count: > 0 } pairs } when Given(pairs[0].Key) is { } key && Given(pairs[0].Value) is { } held && pairs.All(pair => Given(pair.Key)?.Written == key.Written && Given(pair.Value)?.Written == held.Written) =>
            Of(value, "Dictionary", key, held),
        SwiftCall { Callee: SwiftTypeValue { Type: var type } } => type,
        SwiftCall { Callee: SwiftName { Name: [>= 'A' and <= 'Z', ..] name, Types: var types } } => Of(value, name, [.. types ?? []]),
        _ => null,
    };

    private static SwiftType Of(SwiftExpr value, string name, params SwiftType[] arguments) =>
        new(value.Span, name, arguments, false, arguments.Length == 0 ? name : $"{name}<{string.Join(',', arguments.Select(argument => argument.Written))}>");

    /// <summary>A type of the program's own by its name, or null where it has none of that name, or two.</summary>
    public Kind? Own(string? name) => name is not null && _kinds.TryGetValue(name, out var kind) && kind is { Made: not null, IsTwo: false } ? kind : null;

    /// <summary>What the program adds to a type that is not its own.</summary>
    public Kind? Added(string? name) => name is not null && _kinds.TryGetValue(name, out var kind) && kind.Made is null ? kind : null;

    /// <summary>Whether the program says anything of a type of this name.</summary>
    public bool Knows(string name) => _kinds.ContainsKey(name);

    /// <summary>A type and every one of the program's own it is made from, the nearest first.</summary>
    public IEnumerable<Kind> AndAbove(string? name)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var waiting = new Queue<string>();
        if (name is not null) waiting.Enqueue(name);
        while (waiting.TryDequeue(out var next))
        {
            if (!seen.Add(next) || !_kinds.TryGetValue(next, out var kind) || kind.IsTwo) continue;
            yield return kind;
            foreach (var above in kind.Above) waiting.Enqueue(above);
        }
    }

    /// <summary>Whether every type this one is made from is the program's own or has nothing but what it asks for, so that no name of its is missed.</summary>
    public bool IsKnownInFull(string? name) =>
        Own(name) is not null && AndAbove(name).SelectMany(kind => kind.Above).All(above => _kinds.ContainsKey(above) || AsksOnly.Contains(above));

    private static readonly HashSet<string> AsksOnly = new(StringComparer.Ordinal)
    {
        "Equatable", "Hashable", "Comparable", "Codable", "Encodable", "Decodable", "Error", "CustomStringConvertible", "CustomDebugStringConvertible", "Sendable", "Identifiable", "CaseIterable", "AnyObject",
        "String", "Int", "Double", "Character", "UInt8", "LocalizedError",
    };

    /// <summary>Whether another of the program's types is made from this one, so that a function of its may take the place of this one's.</summary>
    public bool HasOneBelow(string name) => _kinds.Values.Any(kind => kind.Name != name && kind.Above.Contains(name));

    public IReadOnlyList<SwiftFunction> Functions(string name) => [.. _functions.Where(function => function.Name == name)];

    public IEnumerable<SwiftFunction> AllFunctions => _functions;

    public IEnumerable<string> VariableNames => _variables.Keys;

    public bool HasVariable(string name) => _variables.ContainsKey(name);

    public SwiftType? Variable(string name) => _variables.GetValueOrDefault(name);

    /// <summary>A type by what it stands for, where the program gives it a name of its own: typealias Marks = [Int].</summary>
    public SwiftType? Meant(SwiftType? type)
    {
        for (var steps = 0; steps < 8 && type is not null && !_kinds.ContainsKey(type.Name) && _otherNames.TryGetValue(type.Name, out var meant); steps++)
        {
            if (meant is null) return type with { MayBeAnything = true, Name = SwiftForms.WorkedOut };
            type = meant with { Optional = type.Optional || meant.Optional, IsInOut = type.IsInOut, OpensItself = type.OpensItself || meant.OpensItself };
        }

        return type;
    }

    /// <summary>
    /// A type by the name the analyses know it under: Swift's Int is the whole number of 64 bits that Java calls long, and its UInt8 goes
    /// from 0 to 255. Every other type keeps the name the program gives it.
    /// </summary>
    public IrType Ir(SwiftType? type) => Ir(type, 0);

    /// <param name="within">How many types this is in: two types may each have a name for one made of itself, typealias Index = Box&lt;Index&gt;, which has no end.</param>
    private IrType Ir(SwiftType? type, int within)
    {
        type = Meant(type);
        return type is null || within > DeepestType
            ? IrType.Unknown
            : new IrType(NameInTheIr(type), [.. type.Arguments.Select(each => Ir(each, within + 1))], type.Optional) { SaidToBeThere = !type.Optional && !type.MayBeAnything && type.Name != "Any" };
    }

    private const int DeepestType = 8;

    private static string NameInTheIr(SwiftType type) => type.Name switch
    {
        "Int" or "Int64" => "long",
        "Int32" => "int",
        "Int16" => "short",
        "Int8" => "sbyte",
        "UInt" or "UInt64" => "ulong",
        "UInt32" => "uint",
        "UInt16" => "ushort",
        "UInt8" => "byte",
        "Double" or "CGFloat" or "TimeInterval" or "Float64" => "double",
        "Float" or "Float32" => "float",
        "Bool" => "boolean",
        "Character" => SwiftForms.Letter,
        "Substring" => "String",
        "Void" => "void",
        SwiftType.Tuple when type.Arguments.Count == 0 => "void",
        SwiftType.Tuple => "tuple",
        var name => name,
    };
}
