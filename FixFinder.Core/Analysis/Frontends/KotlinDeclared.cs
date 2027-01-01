using FixFinder.Core.Analysis.Ir;

namespace FixFinder.Core.Analysis.Frontends;

/// <summary>What a Kotlin program declares, over all its files: its classes, and the functions and properties outside them.</summary>
internal sealed class KotlinDeclared
{
    /// <summary>A class of the program's own: its properties with their types, and what each of its functions gives.</summary>
    internal sealed record Type(KotlinClass Class, IReadOnlyDictionary<string, KotlinType?> Properties, IReadOnlySet<string> WorkedOut, ILookup<string, KotlinFunction> Functions)
    {
        public IReadOnlyList<string> Cases { get; init; } = [];
    }

    private readonly Dictionary<string, Type?> _types = new(StringComparer.Ordinal);
    private readonly List<KotlinFunction> _functions = [];
    private readonly Dictionary<string, KotlinType?> _properties = new(StringComparer.Ordinal);

    public void Gather(IEnumerable<KotlinNode> declarations)
    {
        foreach (var declaration in declarations)
        {
            switch (declaration)
            {
                case KotlinClass type: Gather(type); break;
                case KotlinFunction { Name: not null } function: _functions.Add(function); break;
                case KotlinProperty { Of: null } property: _properties[property.Name] = property.Type ?? Given(property.Value); break;
            }
        }
    }

    private void Gather(KotlinClass type)
    {
        var properties = new Dictionary<string, KotlinType?>(StringComparer.Ordinal);
        var workedOut = new HashSet<string>(StringComparer.Ordinal);
        foreach (var held in (type.Parameters ?? []).Where(parameter => parameter.Holds is not null)) properties[held.Name] = held.Type;

        var shared = type.Members.OfType<KotlinClass>().Where(inner => inner.Kind == KotlinKind.Companion).SelectMany(companion => companion.Members).ToList();
        foreach (var property in type.Members.Concat(shared).OfType<KotlinProperty>().Where(property => property.Of is null))
        {
            properties[property.Name] = property.Type ?? Given(property.Value);
            if (property.Get?.Body is not null || property.By is not null) workedOut.Add(property.Name);
        }

        // Two classes of one name in different files cannot be told apart by the name alone, so neither is.
        if (type.Name is { } name)
        {
            _types[name] = _types.ContainsKey(name) ? null : new Type(type, properties, workedOut, type.Members.Concat(shared).OfType<KotlinFunction>().Where(function => function.Name is not null).ToLookup(function => function.Name!, StringComparer.Ordinal))
            {
                Cases = type.Kind == KotlinKind.Enum ? [.. type.Members.OfType<KotlinClass>().Where(member => member.Kind == KotlinKind.Case).Select(member => member.Name!)] : [],
            };
        }

        foreach (var inner in type.Members.OfType<KotlinClass>().Where(inner => inner.Kind is not (KotlinKind.Companion or KotlinKind.Case))) Gather(inner);
    }

    /// <summary>The type of a value where the way it is written says it: 0, "", mutableListOf&lt;Item&gt;(), Cart("Ada"). Null for anything else.</summary>
    private static KotlinType? Given(KotlinExpr? value) => value switch
    {
        KotlinConstant { Kind: not LiteralKind.Null } constant => KotlinReader.TypeOf(constant),
        KotlinUnary { Sign: "-" or "+", Operand: KotlinConstant constant } => KotlinReader.TypeOf(constant),
        KotlinText => Of(value, "String"),
        KotlinCall { Callee: KotlinName { Name: var name } } call when CollectionsMade.TryGetValue(name, out var kind) => Of(value, kind, [.. call.Types]),
        KotlinCall { Callee: KotlinName { Name: var name } } call when char.IsUpper(name[0]) => Of(value, name, [.. call.Types]),
        _ => null,
    };

    private static KotlinType Of(KotlinExpr value, string name, params KotlinType[] arguments) => new(value.Span, name, arguments, false, name);

    /// <summary>What Kotlin's own functions for making collections give.</summary>
    private static readonly Dictionary<string, string> CollectionsMade = new(StringComparer.Ordinal)
    {
        ["listOf"] = "List", ["emptyList"] = "List", ["mutableListOf"] = "MutableList", ["arrayListOf"] = "MutableList", ["arrayOf"] = "Array",
        ["setOf"] = "Set", ["emptySet"] = "Set", ["mutableSetOf"] = "MutableSet", ["hashSetOf"] = "MutableSet",
        ["mapOf"] = "Map", ["emptyMap"] = "Map", ["mutableMapOf"] = "MutableMap", ["hashMapOf"] = "MutableMap",
        ["intArrayOf"] = "IntArray", ["longArrayOf"] = "LongArray", ["doubleArrayOf"] = "DoubleArray", ["booleanArrayOf"] = "BooleanArray", ["charArrayOf"] = "CharArray",
    };

    public Type? Class(string? name) => name is not null && _types.TryGetValue(name, out var type) ? type : null;

    /// <summary>The program's own functions of a name outside every class, those of a type such as String.shout() or not.</summary>
    public IReadOnlyList<KotlinFunction> Functions(string name, bool ofAType) => [.. _functions.Where(function => function.Name == name && function.Of is not null == ofAType)];

    /// <summary>The names of the program's own properties outside every class.</summary>
    public IEnumerable<string> PropertyNames => _properties.Keys;

    public bool HasProperty(string name) => _properties.ContainsKey(name);

    public KotlinType? Property(string name) => _properties.GetValueOrDefault(name);

    /// <summary>
    /// A type by the name the analyses know it under: Kotlin's Int is the whole number Java calls int, its Byte goes from -128 to
    /// 127 and its UByte from 0 to 255. Every other type keeps the name the program gives it.
    /// </summary>
    public static IrType Ir(KotlinType? type) => type is null
        ? IrType.Unknown
        : new IrType(NameInTheIr(type.Name), [.. type.Arguments.Select(Ir)], type.Nullable) { SaidToBeThere = !type.Nullable && !type.MayBeAnything };

    private static string NameInTheIr(string name) => name switch
    {
        "Int" => "int",
        "Long" => "long",
        "Short" => "short",
        "Byte" => "sbyte",
        "UInt" => "uint",
        "ULong" => "ulong",
        "UShort" => "ushort",
        "UByte" => "byte",
        "Double" => "double",
        "Float" => "float",
        "Boolean" => "boolean",
        "Char" => "char",
        _ => name,
    };
}
