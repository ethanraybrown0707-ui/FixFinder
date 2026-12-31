using FixFinder.Core.Analysis.Ir;

namespace FixFinder.Core.Analysis.Frontends;

/// <summary>A function the program declares, with the type its methods are written for.</summary>
internal sealed record RustDeclaredFunction(RustFunction Function, string? Owner, string File);

/// <summary>
/// What a Rust program declares, gathered from all its files before any function is read: its structs' fields, its enums'
/// variants, what its functions give back, and the types and constants it names. A name declared twice, in two modules, stands
/// for neither, as which of them a line means depends on its module.
/// </summary>
internal sealed class RustDeclared
{
    private readonly Dictionary<string, RustStruct?> _structs = new(StringComparer.Ordinal);
    private readonly Dictionary<string, RustEnum?> _enums = new(StringComparer.Ordinal);
    private readonly Dictionary<string, RustType?> _aliases = new(StringComparer.Ordinal);
    private readonly Dictionary<string, RustConstant?> _constants = new(StringComparer.Ordinal);
    private readonly Dictionary<string, RustDeclaredFunction?> _functions = new(StringComparer.Ordinal);
    private readonly HashSet<string> _variantsInReach = new(StringComparer.Ordinal);
    private readonly HashSet<string> _traits = new(StringComparer.Ordinal);
    private readonly HashSet<string> _modules = new(StringComparer.Ordinal) { "crate", "self", "super" };

    public void Gather(string file, IReadOnlyList<RustItem> items)
    {
        // A file is a module by its own name, and one called mod.rs by its folder's.
        _modules.Add(Path.GetFileNameWithoutExtension(file) is "mod" ? Path.GetFileName(Path.GetDirectoryName(file)) ?? "mod" : Path.GetFileNameWithoutExtension(file));
        Gather(file, items, owner: null);
    }

    /// <summary>Whether the program has a module of this name, so that <c>ages::oldest(...)</c> can be a function of its own.</summary>
    public bool IsModule(string name) => _modules.Contains(name);

    private void Gather(string file, IReadOnlyList<RustItem> items, string? owner)
    {
        foreach (var item in items)
        {
            switch (item)
            {
                case RustStruct declared: Once(_structs, declared.Name, declared); break;
                case RustEnum declared: Once(_enums, declared.Name, declared); break;
                case RustAlias declared when owner is null: Once(_aliases, declared.Name, declared.Type); break;
                case RustConstant declared: Once(_constants, owner is null ? declared.Name : $"{owner}::{declared.Name}", declared); break;
                case RustFunction declared: Once(_functions, owner is null ? declared.Name : $"{owner}::{declared.Name}", new RustDeclaredFunction(declared, owner, file)); break;
                case RustModule { Items: { } inner } module:
                    _modules.Add(module.Name);
                    Gather(file, inner, owner);
                    break;
                case RustImplementation declared:
                    if (declared.IsTrait) _traits.Add(declared.Name);
                    Gather(file, declared.Items, declared.Name);
                    break;
            }
        }
    }

    /// <summary>Notes which variants a <c>use</c> line lets a file write without their enum: <c>use Shape::*;</c>, <c>use Shape::Circle;</c>.</summary>
    public void GatherVariantsInReach(IReadOnlyList<RustItem> items)
    {
        foreach (var item in items)
        {
            switch (item)
            {
                case RustUse { Name: "*", Path: [.., var from] } when _enums.GetValueOrDefault(from) is { } all:
                    _variantsInReach.UnionWith(all.Variants.Select(variant => variant.Name));
                    break;
                case RustUse { Path: [.., var from, var variant] } use when _enums.GetValueOrDefault(from) is { } declared && declared.Variants.Any(v => v.Name == variant):
                    _variantsInReach.Add(use.Name);
                    break;
                case RustModule { Items: { } inner }: GatherVariantsInReach(inner); break;
            }
        }
    }

    private static void Once<T>(Dictionary<string, T?> declared, string name, T item) where T : class
    {
        if (!declared.TryAdd(name, item)) declared[name] = null;
    }

    public RustStruct? Struct(string name) => _structs.GetValueOrDefault(name);

    public RustEnum? Enum(string name) => _enums.GetValueOrDefault(name);

    /// <summary>A class for each struct and enum, with its fields and the methods written for it, and for any other type that is given methods.</summary>
    public IReadOnlyList<IrClass> Classes(IReadOnlyList<IrFunction> methods)
    {
        var byOwner = methods.ToLookup(method => method.Owner, StringComparer.Ordinal);
        var owners = _structs.Where(each => each.Value is not null).Select(each => each.Key)
            .Concat(_enums.Where(each => each.Value is not null).Select(each => each.Key))
            .Concat(byOwner.Select(group => group.Key).OfType<string>())
            .Distinct(StringComparer.Ordinal);

        return owners.Select(owner =>
        {
            var known = Struct(owner);
            var parameters = known?.TypeParameters.ToHashSet(StringComparer.Ordinal) ?? [];
            var fields = known?.Fields.Select(field => new IrField(field.Span, field.Name, Ir(field.Type, owner, parameters), null, false)).ToList() ?? [];
            var written = known?.Span ?? Enum(owner)?.Span ?? byOwner[owner].First().Span;
            return new IrClass(written, owner, [], fields, byOwner[owner].ToList());
        }).ToList();
    }

    public bool IsTrait(string name) => _traits.Contains(name);

    /// <summary>Whether the program declares a type of this name, so that it is not the standard library's.</summary>
    public bool DeclaresType(string name) => _structs.ContainsKey(name) || _enums.ContainsKey(name) || _traits.Contains(name);

    /// <summary>Whether the program gives a type this name: by declaring it, or as another name for one.</summary>
    public bool NamesAType(string name) => DeclaresType(name) || _aliases.ContainsKey(name);

    public RustConstant? Constant(string name) => _constants.GetValueOrDefault(name);

    /// <summary>Whether a name alone in a pattern is a constant or a variant, which the pattern compares with, and not a new variable.</summary>
    /// <remarks>
    /// Rust writes constants and variants with a capital and warns of a variable that has one, so a capital says it is a name from
    /// a library, or from a file that is not among these: <c>use Ordering::*;</c>, then <c>Less => ...</c>.
    /// </remarks>
    public bool IsComparedWith(string name) => name.Length > 0 && char.IsUpper(name[0]) || _constants.ContainsKey(name) || _variantsInReach.Contains(name);

    /// <summary>Whether a use line lets a variant of this name be written without its enum.</summary>
    public bool IsAVariantInReach(string name) => _variantsInReach.Contains(name);

    public RustDeclaredFunction? Function(string? owner, string name) => _functions.GetValueOrDefault(owner is null ? name : $"{owner}::{name}");

    /// <summary>Whether a function of this name is declared at all, once or more, outside every type.</summary>
    public bool DeclaresFunction(string name) => _functions.ContainsKey(name);

    /// <summary>
    /// The type a value of this type is used as: what a reference, a Box or an Rc points at, what an alias stands for, and
    /// <c>Self</c> as the type it is written in. Null where it is not known - a type parameter, a type only a trait knows.
    /// </summary>
    public RustType? Plain(RustType? type, string? self, IReadOnlySet<string> parameters)
    {
        for (var steps = 0; type is not null && steps < 24; steps++)
        {
            switch (type.Name)
            {
                case "_" or "impl" or "dyn" or "fn" or "*" or "const": return null;
                case "&" when type.Arguments is [var pointedAt]: type = pointedAt; continue;
                case "Self": return self is null ? null : new RustType(type.Span, self, []);
            }

            if (parameters.Contains(type.Name)) return null;
            if (DeclaresType(type.Name)) return type;
            if (type.Name is "Box" or "Rc" or "Arc" && type.Arguments is [var held])
            {
                type = held;
                continue;
            }

            if (_aliases.TryGetValue(type.Name, out var alias))
            {
                // type Grid<T> = Vec<Vec<T>> is written over a type of its own.
                if (alias is null || type.Arguments.Count > 0) return null;
                type = alias;
                continue;
            }

            return type;
        }

        return null;
    }

    /// <summary>
    /// What the analyses call a type, so that its limits and its kind are known. None of Rust's types holds nothing but
    /// Option, which holds nothing where it is None; an Option of an Option is not followed.
    /// </summary>
    public IrType Ir(RustType? type, string? self, IReadOnlySet<string> parameters)
    {
        if (Plain(type, self, parameters) is not { } plain) return IrType.Unknown;
        if (DeclaresType(plain.Name)) return IrType.Named(plain.Name) with { SaidToBeThere = true };

        if (plain.Name == "Option")
        {
            if (plain.Arguments is not [var held] || Plain(held, self, parameters) is not { Name: not "Option" }) return IrType.Unknown;
            return Ir(held, self, parameters) with { Nullable = true, SaidToBeThere = false };
        }

        IrType Of(int argument) => plain.Arguments.Count > argument ? Ir(plain.Arguments[argument], self, parameters) : IrType.Unknown;

        var known = plain.Name switch
        {
            "i8" => IrType.Named("sbyte"),
            "i16" => IrType.Named("short"),
            "i32" => IrType.Named("int"),
            "i64" or "isize" => IrType.Named("long"),
            "u8" => IrType.Named("byte"),
            "u16" => IrType.Named("ushort"),
            "u32" or "char" => IrType.Named("uint"),
            "u64" or "usize" => IrType.Named("ulong"),
            "f32" => IrType.Named("float"),
            "f64" => IrType.Named("double"),
            "bool" => IrType.Named("bool"),
            "str" or "String" => IrType.Named("string"),
            "Vec" or "slice" or "VecDeque" or "LinkedList" or "BinaryHeap" => IrType.Named("list", Of(0)),
            "array" => IrType.Named("array", Of(0)),
            "HashMap" or "BTreeMap" => IrType.Named("dict", Of(0), Of(1)),
            "HashSet" or "BTreeSet" => IrType.Named("set", Of(0)),
            "tuple" when plain.Arguments.Count > 0 => IrType.Named("tuple", [.. plain.Arguments.Select(part => Ir(part, self, parameters))]),
            _ => null,
        };

        return known is null ? IrType.Unknown : known with { SaidToBeThere = true };
    }

    public static bool IsWhole(RustType? type) => type is { Name: "i8" or "i16" or "i32" or "i64" or "i128" or "isize" } || NeverBelowZero(type);

    /// <summary>A whole number type with no negative values, where taking away more than there is panics.</summary>
    public static bool NeverBelowZero(RustType? type) => type is { Name: "u8" or "u16" or "u32" or "u64" or "u128" or "usize" };

    public static bool IsReal(RustType? type) => type is { Name: "f32" or "f64" };

    public static bool IsText(RustType? type) => type is { Name: "str" or "String" };

    /// <summary>What holds items in an order and is read by their place.</summary>
    public static bool IsList(RustType? type) => type is { Name: "Vec" or "slice" or "array" or "VecDeque" };

    public static bool IsMap(RustType? type) => type is { Name: "HashMap" or "BTreeMap" };

    public static bool IsSet(RustType? type) => type is { Name: "HashSet" or "BTreeSet" };

    /// <summary>Whether <c>.len()</c> says how many things it holds.</summary>
    public static bool IsMeasured(RustType? type) => IsList(type) || IsMap(type) || IsSet(type) || IsText(type) || type is { Name: "LinkedList" or "BinaryHeap" };
}
