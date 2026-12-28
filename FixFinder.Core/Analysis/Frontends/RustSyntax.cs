using FixFinder.Core.Analysis.Ir;

namespace FixFinder.Core.Analysis.Frontends;

/// <summary>
/// A type as it is written: the last word of its path, or the sign that makes it - <c>&amp;</c>, <c>tuple</c>, <c>array</c>,
/// <c>slice</c>, <c>*</c>, <c>fn</c>, <c>impl</c>, <c>dyn</c>, <c>!</c>, <c>_</c> - and the types inside it.
/// </summary>
internal sealed record RustType(SourceSpan Span, string Name, IReadOnlyList<RustType> Arguments)
{
    /// <summary>Whether what it points at can be changed through it: <c>&amp;mut T</c>, <c>*mut T</c>.</summary>
    public bool Mutable { get; init; }

    /// <summary>How many items an array holds, <c>[i32; 5]</c>.</summary>
    public RustExpr? Length { get; init; }

    /// <summary>The words before the last: <c>std</c>, <c>collections</c> of <c>std::collections::HashMap</c>.</summary>
    public IReadOnlyList<string> Before { get; init; } = [];
}

// ---- Patterns ----

internal abstract record RustPattern(SourceSpan Span);

internal sealed record RustAnything(SourceSpan Span) : RustPattern(Span);

/// <summary>A name the pattern gives what it meets - or, with nothing to tell them apart but what is declared, a constant or a variant.</summary>
internal sealed record RustBinding(SourceSpan Span, string Name, bool ByReference, bool Mutable, RustPattern? Within) : RustPattern(Span);

internal sealed record RustValuePattern(SourceSpan Span, RustExpr Value) : RustPattern(Span);

internal sealed record RustRangePattern(SourceSpan Span, RustExpr? Low, RustExpr? High, bool HoldsItsEnd) : RustPattern(Span);

internal sealed record RustReferencePattern(SourceSpan Span, RustPattern Inner) : RustPattern(Span);

/// <param name="RestAt">Where the <c>..</c> stands among the items, or -1.</param>
internal sealed record RustTuplePattern(SourceSpan Span, IReadOnlyList<RustPattern> Items, int RestAt) : RustPattern(Span);

internal sealed record RustSlicePattern(SourceSpan Span, IReadOnlyList<RustPattern> Items, int RestAt) : RustPattern(Span)
{
    /// <summary>The name given to the items the others do not take: <c>rest</c> of <c>[first, rest @ ..]</c>.</summary>
    public string? RestName { get; init; }
}

/// <summary><c>Shape::Circle</c>, <c>None</c> written with its path, or a constant.</summary>
internal sealed record RustPathPattern(SourceSpan Span, IReadOnlyList<string> Path) : RustPattern(Span);

/// <summary><c>Some(x)</c>, <c>Shape::Circle(r)</c>.</summary>
internal sealed record RustVariantPattern(SourceSpan Span, IReadOnlyList<string> Path, IReadOnlyList<RustPattern> Items, int RestAt) : RustPattern(Span);

/// <summary><c>Point { x, y: 0, .. }</c>.</summary>
internal sealed record RustFieldsPattern(SourceSpan Span, IReadOnlyList<string> Path, IReadOnlyList<(string Name, RustPattern Pattern)> Fields) : RustPattern(Span);

internal sealed record RustEitherPattern(SourceSpan Span, IReadOnlyList<RustPattern> Options) : RustPattern(Span);

// ---- Expressions ----

internal abstract record RustExpr(SourceSpan Span);

internal sealed record RustLiteral(SourceSpan Span, LiteralKind Kind, object? Value, string? Suffix = null, bool Bytes = false) : RustExpr(Span);

internal sealed record RustPath(SourceSpan Span, IReadOnlyList<string> Words) : RustExpr(Span)
{
    /// <summary>The types written with the last word: <c>i32</c> of <c>parse::&lt;i32&gt;</c>.</summary>
    public IReadOnlyList<RustType> Types { get; init; } = [];

    /// <summary>The types written with the word before the last: <c>i32</c> of <c>Vec::&lt;i32&gt;::new</c>.</summary>
    public IReadOnlyList<RustType> OwnerTypes { get; init; } = [];

    public string Last => Words[^1];
}

internal enum RustSign { Negate, Not, Borrow, BorrowToChange, Follow }

internal sealed record RustUnary(SourceSpan Span, RustSign Sign, RustExpr Operand) : RustExpr(Span);

internal sealed record RustBinary(SourceSpan Span, string Operator, RustExpr Left, RustExpr Right) : RustExpr(Span);

/// <param name="Operator">What is done before storing, for <c>+=</c> and its kin; null for a plain <c>=</c>.</param>
internal sealed record RustAssign(SourceSpan Span, RustExpr Target, string? Operator, RustExpr Value) : RustExpr(Span);

internal sealed record RustCast(SourceSpan Span, RustExpr Value, RustType Type) : RustExpr(Span);

internal sealed record RustRange(SourceSpan Span, RustExpr? Low, RustExpr? High, bool HoldsItsEnd) : RustExpr(Span);

internal sealed record RustCall(SourceSpan Span, RustExpr Callee, IReadOnlyList<RustExpr> Arguments) : RustExpr(Span);

internal sealed record RustMethodCall(SourceSpan Span, RustExpr Target, string Method, SourceSpan MethodSpan, IReadOnlyList<RustType> Types, IReadOnlyList<RustExpr> Arguments)
    : RustExpr(Span);

/// <summary>A field by name, or a tuple's place by number.</summary>
internal sealed record RustField(SourceSpan Span, RustExpr Target, string Name) : RustExpr(Span);

internal sealed record RustIndex(SourceSpan Span, RustExpr Target, RustExpr Key) : RustExpr(Span);

/// <summary><c>value?</c>: the value inside, or the function given back with the None or the error.</summary>
internal sealed record RustTry(SourceSpan Span, RustExpr Value) : RustExpr(Span);

internal sealed record RustTuple(SourceSpan Span, IReadOnlyList<RustExpr> Items) : RustExpr(Span);

internal sealed record RustList(SourceSpan Span, IReadOnlyList<RustExpr> Items) : RustExpr(Span);

/// <summary><c>[value; count]</c>.</summary>
internal sealed record RustRepeated(SourceSpan Span, RustExpr Value, RustExpr Count) : RustExpr(Span);

internal sealed record RustMade(SourceSpan Span, IReadOnlyList<string> Path, IReadOnlyList<(string Name, RustExpr Value)> Fields, RustExpr? Rest) : RustExpr(Span);

internal sealed record RustClosure(SourceSpan Span, IReadOnlyList<(RustPattern Pattern, RustType? Type)> Parameters, RustExpr Body, bool TakesWhatItUses) : RustExpr(Span);

internal sealed record RustBlock(SourceSpan Span, IReadOnlyList<RustStatement> Statements, RustExpr? Value, string? Label = null) : RustExpr(Span);

/// <summary>A condition: an expression, one that also takes a value apart - <c>let Some(x) = y</c> - or several joined with <c>&amp;&amp;</c>.</summary>
internal sealed record RustLetCondition(SourceSpan Span, RustPattern Pattern, RustExpr Value) : RustExpr(Span);

internal sealed record RustIf(SourceSpan Span, RustExpr Condition, RustBlock Then, RustExpr? Else) : RustExpr(Span);

internal sealed record RustArm(SourceSpan Span, RustPattern Pattern, RustExpr? Guard, RustExpr Body);

internal sealed record RustMatch(SourceSpan Span, RustExpr Subject, IReadOnlyList<RustArm> Arms) : RustExpr(Span);

internal sealed record RustLoop(SourceSpan Span, RustBlock Body, string? Label) : RustExpr(Span);

internal sealed record RustWhile(SourceSpan Span, RustExpr Condition, RustBlock Body, string? Label) : RustExpr(Span);

internal sealed record RustFor(SourceSpan Span, RustPattern Pattern, RustExpr Items, RustBlock Body, string? Label) : RustExpr(Span);

internal sealed record RustBreak(SourceSpan Span, string? Label, RustExpr? Value) : RustExpr(Span);

internal sealed record RustContinue(SourceSpan Span, string? Label) : RustExpr(Span);

internal sealed record RustReturn(SourceSpan Span, RustExpr? Value) : RustExpr(Span);

/// <summary>
/// <c>name!(...)</c>. <paramref name="Arguments"/> are its arguments where it is one of the standard library's that takes
/// expressions; for any other, <paramref name="NamesWithin"/> holds every name written in it, as what it does with them is not known.
/// </summary>
internal sealed record RustMacro(SourceSpan Span, string Name, IReadOnlyList<RustExpr>? Arguments, IReadOnlyList<RustPath> NamesWithin) : RustExpr(Span)
{
    /// <summary>The pattern and the condition after it of <c>matches!(value, pattern if condition)</c>.</summary>
    public RustPattern? Pattern { get; init; }

    public RustExpr? Guard { get; init; }
}

// ---- Statements and items ----

/// <summary>An expression marked <c>#[cfg(...)]</c>: whether it is there at all depends on how the program is built.</summary>
internal sealed record RustOnlySometimes(SourceSpan Span, RustExpr Inner) : RustExpr(Span);

internal abstract record RustStatement(SourceSpan Span);

/// <summary><c>let pattern: type = value else { ... };</c></summary>
internal sealed record RustLet(SourceSpan Span, RustPattern Pattern, RustType? Type, RustExpr? Value, RustBlock? Otherwise) : RustStatement(Span);

internal sealed record RustDo(SourceSpan Span, RustExpr Value) : RustStatement(Span);

internal sealed record RustItemStatement(SourceSpan Span, RustItem Item) : RustStatement(Span);

internal abstract record RustItem(SourceSpan Span, string Name)
{
    /// <summary>The words of each #[...] written on it: <c>test</c>, <c>cfg(test)</c>, <c>derive(Debug, Clone)</c>.</summary>
    public IReadOnlyList<string> Attributes { get; init; } = [];
}

/// <summary>How a method takes the value it is called on: not at all, whole, to look at, or to change.</summary>
internal enum RustSelf { None, Whole, Shared, Changing }

internal sealed record RustFunction(SourceSpan Span, string Name, RustSelf Self, IReadOnlyList<(RustPattern Pattern, RustType Type)> Parameters, RustType? Returns, RustBlock? Body)
    : RustItem(Span, Name)
{
    public IReadOnlyList<string> TypeParameters { get; init; } = [];
    public bool IsAsync { get; init; }
}

internal sealed record RustFieldDeclared(SourceSpan Span, string Name, RustType Type);

internal sealed record RustStruct(SourceSpan Span, string Name, IReadOnlyList<RustFieldDeclared> Fields) : RustItem(Span, Name)
{
    public IReadOnlyList<string> TypeParameters { get; init; } = [];
}

internal sealed record RustVariant(SourceSpan Span, string Name, IReadOnlyList<RustFieldDeclared> Fields);

internal sealed record RustEnum(SourceSpan Span, string Name, IReadOnlyList<RustVariant> Variants) : RustItem(Span, Name);

/// <summary>The methods of a type - or, for a trait, those it asks for and gives.</summary>
internal sealed record RustImplementation(SourceSpan Span, string Name, string? Trait, bool IsTrait, IReadOnlyList<RustItem> Items) : RustItem(Span, Name)
{
    public IReadOnlyList<string> TypeParameters { get; init; } = [];
}

internal sealed record RustModule(SourceSpan Span, string Name, IReadOnlyList<RustItem>? Items) : RustItem(Span, Name);

internal sealed record RustConstant(SourceSpan Span, string Name, RustType Type, RustExpr? Value, bool IsStatic, bool CanChange) : RustItem(Span, Name);

internal sealed record RustAlias(SourceSpan Span, string Name, RustType Type) : RustItem(Span, Name);

/// <summary>A name a <c>use</c> line brings in - <c>*</c> for all of a path's - and the path it stands for.</summary>
internal sealed record RustUse(SourceSpan Span, string Name, IReadOnlyList<string> Path) : RustItem(Span, Name);

/// <summary>Something declared that the analyses have no use for: a macro, an outside block, another crate.</summary>
internal sealed record RustOther(SourceSpan Span, string Name) : RustItem(Span, Name);
