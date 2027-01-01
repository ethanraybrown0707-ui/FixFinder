using FixFinder.Core.Analysis.Ir;

namespace FixFinder.Core.Analysis.Frontends;

/// <summary>
/// Tells the calls that read what someone types from those of the same name that do not: a Scanner's <c>nextInt()</c> reads the
/// keyboard, a Random's picks a number, an Iterator's <c>next()</c> gives the next item, and a Scanner made of a file reads the
/// file. Only what the program itself says decides it - the type a variable or field is declared with, and what it is made of.
/// </summary>
internal static class WhatIsReadIn
{
    private static readonly HashSet<string> Reading = new(StringComparer.Ordinal)
    {
        "next", "nextInt", "nextLong", "nextShort", "nextByte", "nextDouble", "nextFloat", "nextLine", "readLine",
    };

    /// <summary>What a reader is made of when it reads something other than the keyboard.</summary>
    private static readonly HashSet<string> NotTheKeyboard = new(StringComparer.Ordinal)
    {
        "File", "FileReader", "FileInputStream", "StringReader", "ByteArrayInputStream", "ZipInputStream", "Files", "Path", "Paths", "Socket", "URL", "URI",
    };

    public static IrProgram Mark(IrProgram program)
    {
        if (program.Language is not (SourceLanguage.Java or SourceLanguage.Kotlin)) return program;

        var fields = program.Classes.SelectMany(type => type.Fields).ToLookup(field => field.Name, StringComparer.Ordinal);
        return program with
        {
            Functions = [.. program.Functions.Select(function => Marked(function, fields))],
            Classes = [.. program.Classes.Select(type => type with { Methods = [.. type.Methods.Select(method => Marked(method, fields))] })],
        };
    }

    private static IrFunction Marked(IrFunction function, ILookup<string, IrField> fields)
    {
        var expressions = IrWalk.Statements(function.Body).SelectMany(IrWalk.Expressions).SelectMany(IrWalk.Within);
        if (!expressions.Any(expression => expression is Call { Callee: Member { MemberName: var method } } && Reading.Contains(method))) return function;

        var types = Checks.AbstractChecks.DeclaredTypes(function);
        var madeOf = IrWalk.Statements(function.Body)
            .Select(statement => statement switch
            {
                Declare { Initial: { } initial } declare => (Name: declare.Variable, Value: initial),
                Assign { Target: Name { Identifier: var name }, Value: var given } => (Name: name, Value: given),
                _ => (Name: "", Value: null!),
            })
            .Where(made => made.Name.Length > 0)
            .ToLookup(made => made.Name, made => made.Value, StringComparer.Ordinal);

        string? TypeOf(Expr receiver) => receiver switch
        {
            Name { Identifier: var name } when types.TryGetValue(name, out var type) => type.Name,
            Name { Identifier: var name } => Only(fields[name]),
            Member { Target: Name { Identifier: "this" }, MemberName: var name } => Only(fields[name]),
            NewObject made => made.Type.Name,
            Call { Callee: Member { MemberName: "iterator" or "listIterator" } } => "Iterator",
            Call { Callee: Member { Target: Name { Identifier: "ThreadLocalRandom" } } } => "ThreadLocalRandom",
            _ => null,
        };

        IReadOnlyList<Expr> MadeOf(Expr receiver) => receiver switch
        {
            NewObject made => [made],
            Name { Identifier: var name } when madeOf[name].Any() => [.. madeOf[name]],
            Name { Identifier: var name } => [.. fields[name].Select(field => field.Initial).OfType<Expr>()],
            Member { Target: Name { Identifier: "this" }, MemberName: var name } => [.. fields[name].Select(field => field.Initial).OfType<Expr>()],
            _ => [],
        };

        return new IrRewrite(expression => expression is Call { Callee: Member { MemberName: var method, Target: var receiver } } call && Reading.Contains(method)
            ? call with { ReadsIn = Told(call, TypeOf(receiver), MadeOf(receiver)) }
            : expression).Function(function);
    }

    private static string? Only(IEnumerable<IrField> fields) => fields.Select(field => field.Type.Name).Distinct().ToList() is [var one] ? one : null;

    private static ReadIn Told(Call call, string? type, IReadOnlyList<Expr> madeOf)
    {
        // Scanner has no nextInt that is told how far to go: random.nextInt(6) picks one of six numbers.
        var picksANumber = call.Arguments.Count > 0 && call.CalleeName is not ("readLine" or "nextInt") || call is { CalleeName: "nextInt", Arguments.Count: > 0 } && type != "Scanner";
        if (picksANumber || type is not null && (type.EndsWith("Random", StringComparison.Ordinal) || type == "RandomGenerator" || type.EndsWith("Iterator", StringComparison.Ordinal))) return ReadIn.Nothing;

        return madeOf.Count > 0 && madeOf.All(IsNotOfTheKeyboard) ? ReadIn.AFileOrAText : ReadIn.NotSaid;
    }

    private static bool IsNotOfTheKeyboard(Expr made)
    {
        var within = IrWalk.Within(made).ToList();
        if (within.Any(part => part is Member { Target: Name { Identifier: "System" }, MemberName: "in" })) return false;

        return made is NewObject { Type.Name: "Scanner", Arguments: [{ Value: Literal { Kind: LiteralKind.Text } }] } ||
               within.Any(part => part is NewObject { Type.Name: var type } && NotTheKeyboard.Contains(type) || part is Name { Identifier: var name } && NotTheKeyboard.Contains(name));
    }
}
