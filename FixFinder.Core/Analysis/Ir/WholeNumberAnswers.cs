using FixFinder.Core.Analysis.Checks;

namespace FixFinder.Core.Analysis.Ir;

/// <summary>
/// The answers that are whole numbers by what the program itself says of types, whatever they come to: <c>marks.Sum()</c> of a
/// <c>List&lt;int&gt;</c> in C#, <c>marks.stream().mapToInt(m -&gt; m).sum()</c> in Java. Divided by the size of a list with nothing in
/// it, one stops its program; a <c>double</c> does not.
/// </summary>
/// <param name="function">The function whose variables are asked about, for the type of those declared without one: <c>var total = 0</c>.</param>
internal sealed class WholeNumberAnswers(SourceLanguage language, IReadOnlyDictionary<string, IrType> declared, IrFunction? function = null)
{
    private HashSet<string>? _wholeWithoutSaying;

    private static readonly HashSet<string> WholeTypes = new(StringComparer.Ordinal)
    {
        "int", "long", "short", "byte", "uint", "ulong", "ushort", "sbyte", "Integer", "Long", "Short", "Byte", "Int32", "Int64", "Int16",
    };

    /// <summary>What goes through a stream of whole numbers and gives another of the same.</summary>
    private static readonly HashSet<string> KeepsAStreamWhole = new(StringComparer.Ordinal) { "filter", "sorted", "distinct", "limit", "skip", "peek", "map", "parallel", "sequential", "takeWhile", "dropWhile" };

    /// <summary>Whether both sides of a division or a remainder are whole numbers by their types.</summary>
    public bool BothSides(Binary division) =>
        division.OfWholeNumbers || division.Operator is BinaryOperator.Divide or BinaryOperator.Modulo && Is(division.Left) && (Is(division.Right) || IsASize(division.Right));

    public bool Is(Expr expression) => expression switch
    {
        Literal { Kind: LiteralKind.Integer } => true,
        Name { Identifier: var name } => declared.TryGetValue(name, out var type) && !IsNotSaid(type) ? WholeTypes.Contains(type.Name) : (_wholeWithoutSaying ??= WholeWithoutSaying()).Contains(name),
        Call { Callee: Member { Target: Name { Identifier: var items }, MemberName: "Sum" or "Max" or "Min" or "First" or "Last" }, Arguments.Count: 0 } when language == SourceLanguage.CSharp => HoldsWholeNumbers(items),
        Call { Callee: Member { Target: var stream, MemberName: "sum" }, Arguments.Count: 0 } when language == SourceLanguage.Java => IsAStreamOfWholeNumbers(stream),
        _ => false,
    };

    /// <summary>
    /// The variables declared with C#'s or Java's <c>var</c>, or C++'s <c>auto</c>, that hold whole numbers by what they are declared with:
    /// a whole number written out, or the items of a list declared to hold them - <c>foreach (var price in prices)</c>.
    /// </summary>
    private HashSet<string> WholeWithoutSaying()
    {
        if (function is null || language is not (SourceLanguage.CSharp or SourceLanguage.Java or SourceLanguage.Cpp)) return [];

        var statements = IrWalk.Statements(function.Body).ToList();
        var walkedBy = statements.OfType<ForEach>().Where(loop => loop.Target is Name).GroupBy(loop => ((Name)loop.Target).Identifier, StringComparer.Ordinal)
            .ToDictionary(loops => loops.Key, loops => loops.Select(loop => loop.Items).ToList(), StringComparer.Ordinal);
        var taken = function.Parameters.Select(parameter => parameter.Name).ToHashSet(StringComparer.Ordinal);

        return statements.OfType<Declare>().GroupBy(declaration => declaration.Variable, StringComparer.Ordinal)
            .Where(declarations => !taken.Contains(declarations.Key) && declarations.All(declaration =>
                WholeTypes.Contains(declaration.Type.Name) ||
                IsNotSaid(declaration.Type) && (declaration.Initial is Literal { Kind: LiteralKind.Integer } ||
                                               declaration.Initial is null && walkedBy.TryGetValue(declarations.Key, out var walked) && walked.All(GivesWholeNumbers))))
            .Select(declarations => declarations.Key)
            .ToHashSet(StringComparer.Ordinal);
    }

    /// <summary>Whether a declaration leaves its type to be worked out, as C++'s auto does.</summary>
    private static bool IsNotSaid(IrType type) => type.IsUnknown || type.Name == "auto";

    /// <summary>Whether what a loop walks over has whole numbers in it: a list or an array declared to hold them, or the Values of such a dictionary.</summary>
    private bool GivesWholeNumbers(Expr items) => items switch
    {
        Name { Identifier: var walked } => HoldsWholeNumbers(walked),
        Member { Target: Name { Identifier: var table }, MemberName: "Values" } when language == SourceLanguage.CSharp =>
            declared.TryGetValue(table, out var type) && type.Arguments is [_, { Nullable: false, Name: var value }] && WholeTypes.Contains(value),
        _ => false,
    };

    private bool IsASize(Expr expression) => expression switch
    {
        Member { Target: Name { Identifier: var items }, MemberName: "length" or "Length" or "Count" } => declared.ContainsKey(items),
        Call { Callee: Member { Target: Name { Identifier: var items }, MemberName: "size" or "Count" or "length" }, Arguments.Count: 0 } => declared.ContainsKey(items),
        _ => false,
    };

    private bool HoldsWholeNumbers(string items) => declared.TryGetValue(items, out var type) && type.Arguments is [{ Nullable: false, Name: var item }] && WholeTypes.Contains(item);

    private bool IsAStreamOfWholeNumbers(Expr stream) => stream is Call { Callee: Member { MemberName: var step, Target: var from } } call &&
        (step is "mapToInt" or "mapToLong" ||
         KeepsAStreamWhole.Contains(step) && IsAStreamOfWholeNumbers(from) ||
         from is Name { Identifier: "IntStream" or "LongStream" } ||
         step is "stream" && from is Name { Identifier: "Arrays" } or Member { MemberName: "Arrays" } && call.Arguments is [{ Value: Name { Identifier: var array } }, ..] && HoldsWholeNumbers(array));
}
