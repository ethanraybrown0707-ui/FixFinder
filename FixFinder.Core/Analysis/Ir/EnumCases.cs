namespace FixFinder.Core.Analysis.Ir;

/// <summary>
/// The cases of the program's enums, in the languages where a value of an enum is always one of them: Java, PHP and Python. A C# or C
/// enum may hold any whole number, so asking after every case of one does not end what it can be.
/// </summary>
public static class EnumCases
{
    /// <summary>Python's own bases of an enum; a Flag is left out, as FAST | LOUD is a value of one and none of its cases.</summary>
    private static readonly HashSet<string> PythonBases = new(StringComparer.Ordinal)
    {
        "Enum", "IntEnum", "StrEnum", "enum.Enum", "enum.IntEnum", "enum.StrEnum",
    };

    private static readonly Dictionary<string, IReadOnlyList<string>> None = [];

    /// <summary>Each enum's cases by its name; a name two enums have with different cases is left out.</summary>
    public static IReadOnlyDictionary<string, IReadOnlyList<string>> Of(IrProgram program)
    {
        if (program.Language is not (SourceLanguage.Java or SourceLanguage.Php or SourceLanguage.Python)) return None;

        return program.Classes.Select(type => (type.Name, Cases: CasesOf(type, program.Language)))
            .Concat((program.EnumsElsewhere ?? None).Select(each => (Name: each.Key, Cases: each.Value)))
            .Where(each => each.Cases.Count > 0)
            .GroupBy(each => LastPart(each.Name), StringComparer.Ordinal)
            .Where(named => named.All(each => each.Cases.SequenceEqual(named.First().Cases)))
            .ToDictionary(named => named.Key, named => named.First().Cases, StringComparer.Ordinal);
    }

    private static IReadOnlyList<string> CasesOf(IrClass type, SourceLanguage language) =>
        language != SourceLanguage.Python ? type.Cases
        : type.Bases.Any(PythonBases.Contains) ? [.. type.Fields.Where(field => field is { IsStatic: true, Initial: not null } && !field.Name.StartsWith('_')).Select(field => field.Name)]
        : [];

    /// <summary>The name a type has where it is declared: Size of Order.Size.</summary>
    public static string LastPart(string type) => type[(type.LastIndexOfAny(['.', '\\']) + 1)..];

    /// <summary>Which case a constant is, of an enum of a name: SMALL in a switch, Size.SMALL, Size::Small. Null where it is none.</summary>
    public static string? CaseIn(Expr constant, string type) => constant switch
    {
        Name name => name.Identifier,
        Member { MemberName: var named, Target: Name { Identifier: var owner } } when owner == type => named,
        Member { MemberName: var named, Target: Member { MemberName: var owner } } when owner == type => named,
        Opaque { Constant: { } written } when written.Split("::") is [var owner, var named] && owner == type => named,
        _ => null,
    };
}
