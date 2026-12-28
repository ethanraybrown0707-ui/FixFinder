namespace FixFinder.Core.Analysis.Ir;

/// <summary>Where a piece of the program is written: 1-based lines, 0-based columns.</summary>
public sealed record SourceSpan(string File, int Line, int Column = 0, int EndLine = 0, int EndColumn = 0)
{
    public static SourceSpan None { get; } = new("", 0);

    public override string ToString() => $"{Path.GetFileName(File)}:{Line}";
}

public enum BinaryOperator
{
    Add, Subtract, Multiply, Divide, FloorDivide, Modulo, Power,
    Equal, NotEqual, Less, LessOrEqual, Greater, GreaterOrEqual,
    And, Or,
    BitAnd, BitOr, BitXor, ShiftLeft, ShiftRight,
    In, NotIn, Is, IsNot,
    MatrixMultiply,
}

public enum UnaryOperator { Negate, Plus, Not, BitNot }

public enum LiteralKind { Integer, Real, Text, Character, Boolean, Null }

/// <summary>
/// Which nothing a value is. JavaScript has two, null and undefined, which == and != count as the same and === and !== do
/// not. Every other language has one, and so does JavaScript code that does not say which: NullOrUndefined.
/// </summary>
public enum NothingKind { NullOrUndefined, Null, Undefined }

public static class Nothings
{
    /// <summary>Whether two nothings are certainly not the same one - null and undefined - which only === tells apart.</summary>
    public static bool AreDifferent(NothingKind one, NothingKind other) =>
        one != NothingKind.NullOrUndefined && other != NothingKind.NullOrUndefined && one != other;

    /// <summary>The nothing a value is when it can be either of two.</summary>
    public static NothingKind Either(NothingKind one, NothingKind other) => one == other ? one : NothingKind.NullOrUndefined;

    /// <summary>JavaScript's other nothing: what a nothing is when it is not this one.</summary>
    public static NothingKind Other(NothingKind kind) => kind switch
    {
        NothingKind.Null => NothingKind.Undefined,
        NothingKind.Undefined => NothingKind.Null,
        _ => NothingKind.NullOrUndefined,
    };
}

public enum CollectionKind { List, Tuple, Set, Dictionary, Array }

/// <summary>A value computed by the program.</summary>
public abstract record Expr(SourceSpan Span);

public sealed record Literal(SourceSpan Span, LiteralKind Kind, object? Value) : Expr(Span)
{
    /// <summary>Which nothing a null literal is: JavaScript's reader gives null and undefined their own, as its value.</summary>
    public NothingKind Nothing => Value is NothingKind kind ? kind : NothingKind.NullOrUndefined;
}

public sealed record Name(SourceSpan Span, string Identifier) : Expr(Span)
{
    /// <summary>Whether the program says here that the variable holds something: TypeScript's <c>user!</c> and <c>user as User</c>.</summary>
    public bool SaidToBeThere { get; init; }
}

public sealed record Unary(SourceSpan Span, UnaryOperator Operator, Expr Operand) : Expr(Span);

public sealed record Binary(SourceSpan Span, BinaryOperator Operator, Expr Left, Expr Right) : Expr(Span)
{
    /// <summary>
    /// JavaScript's === or !==, read as Equal or NotEqual like == and !=: the two differ only for nothing, where
    /// null == undefined but null !== undefined.
    /// </summary>
    public bool Strict { get; init; }

    /// <summary>
    /// The whole-number type Rust's answer has to fit: a program built with cargo run or rustc stops where it does not, with
    /// "attempt to subtract with overflow", so whatever comes after has an answer the type can hold. Null where nothing says so.
    /// </summary>
    public IrType? HasToFit { get; init; }

    /// <summary>
    /// A test for null that the language makes by itself on the way to something else: of $row in <c>isset($row['name'])</c>, which
    /// asks about the item. It says nothing of whether the program's writer thinks $row can be null.
    /// </summary>
    public bool AskedInPassing { get; init; }
}

public sealed record Conditional(SourceSpan Span, Expr Test, Expr WhenTrue, Expr WhenFalse) : Expr(Span);

public sealed record Argument(string? Name, Expr Value);

public sealed record Call(SourceSpan Span, Expr Callee, IReadOnlyList<Argument> Arguments) : Expr(Span)
{
    /// <summary>The types written with a call to a generic method: FormatException in Assert.Throws&lt;FormatException&gt;(...).</summary>
    public IReadOnlyList<IrType> TypeArguments { get; init; } = [];

    public string? CalleeName => Callee switch
    {
        Name name => name.Identifier,
        Member member => member.MemberName,
        _ => null,
    };
}

public sealed record Member(SourceSpan Span, Expr Target, string MemberName) : Expr(Span);

public sealed record ElementAccess(SourceSpan Span, Expr Target, Expr Key) : Expr(Span);

public sealed record Slice(SourceSpan Span, Expr Target, Expr? Lower, Expr? Upper, Expr? Step) : Expr(Span);

public sealed record NewObject(SourceSpan Span, IrType Type, IReadOnlyList<Argument> Arguments) : Expr(Span);

/// <summary>A value converted to another type: <c>(double) total</c>, <c>(int) x</c>.</summary>
public sealed record Cast(SourceSpan Span, IrType Type, Expr Value) : Expr(Span);

public sealed record CollectionLiteral(SourceSpan Span, CollectionKind Kind, IReadOnlyList<Expr> Items, IReadOnlyList<Expr>? Keys = null)
    : Expr(Span);

/// <summary>An assignment used as a value: Python's <c>:=</c>, or <c>x = y</c>, <c>i++</c> inside a C-like expression.</summary>
public sealed record AssignValue(SourceSpan Span, Expr Target, Expr Value, bool ValueBeforeAssigning = false) : Expr(Span);

/// <summary>Whether a for-each loop has another item to give.</summary>
public sealed record MoreItems(SourceSpan Span, Expr Items) : Expr(Span)
{
    /// <summary>The object whose names JavaScript's for (const name in object) goes through: there are none of null's.</summary>
    public Expr? NamesOf { get; init; }
}

/// <summary>The next item a for-each loop takes from what it walks through.</summary>
public sealed record NextItem(SourceSpan Span, Expr Items) : Expr(Span);

/// <summary>Something the front end could not represent: its value is unknown, but what it contains is still visited.</summary>
public sealed record Opaque(SourceSpan Span, string What, IReadOnlyList<Expr> Parts) : Expr(Span)
{
    public static Opaque Of(SourceSpan span, string what, params Expr[] parts) => new(span, what, parts);

    /// <summary>The type a type test asks for, as the program writes it: Tree in <c>node instanceof Tree</c>. Null where it asks for more than a type.</summary>
    public string? AsksFor { get; init; }

    /// <summary>
    /// Code the construct runs that is kept out of <see cref="Parts"/>, because it runs with names of the construct's own,
    /// or no analysis is to take it as part of the value: a Python comprehension's element, its conditions and the lists of
    /// its later fors, a Python lambda's body, and the parameter defaults Python works out as a def, a class or a lambda is
    /// run. Only <see cref="IrWalk.WithinAndApart"/> visits it, to find the calls a program makes.
    /// </summary>
    public IReadOnlyList<Expr> Apart { get; init; } = [];

    /// <summary>The names the construct binds for the code <see cref="Apart"/>: a comprehension's own variables, a lambda's parameters.</summary>
    public IReadOnlyList<string> BoundApart { get; init; } = [];
}
