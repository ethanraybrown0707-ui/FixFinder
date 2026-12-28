using FixFinder.Core.Analysis.Ir;

namespace FixFinder.Core.Analysis.Frontends;

/// <summary>
/// A type as it is written: <c>int</c>, <c>?User</c>, <c>int|string</c>. <paramref name="Names"/> holds each of the types a value
/// may have, in small letters where PHP itself names them.
/// </summary>
internal sealed record PhpType(SourceSpan Span, IReadOnlyList<string> Names)
{
    /// <summary>Whether it says the value may be null: <c>?User</c>, <c>User|null</c>, <c>mixed</c>, <c>null</c>.</summary>
    public bool MayBeNull => Names.Any(name => name is "null" or "mixed");

    /// <summary><c>Countable&amp;Iterator</c>, a value that is each of them.</summary>
    public bool IsAllOfThem { get; init; }
}

// ---- Expressions ----

internal abstract record PhpExpr(SourceSpan Span);

internal sealed record PhpLiteral(SourceSpan Span, LiteralKind Kind, object? Value) : PhpExpr(Span);

/// <summary>A text put together from words and values: <c>"Hello $name"</c>. A part of words is a literal.</summary>
internal sealed record PhpTemplate(SourceSpan Span, IReadOnlyList<PhpExpr> Parts, bool RunsIt) : PhpExpr(Span);

internal sealed record PhpVariable(SourceSpan Span, string Name) : PhpExpr(Span);

/// <summary><c>$$name</c> and <c>${...}</c>: a variable whose name is worked out as the program runs.</summary>
internal sealed record PhpVariableVariable(SourceSpan Span, PhpExpr Name) : PhpExpr(Span);

/// <summary>A constant, a class or a function by its name, with every word of its path.</summary>
internal sealed record PhpName(SourceSpan Span, string Name) : PhpExpr(Span)
{
    public string Last => Name[(Name.LastIndexOf('\\') + 1)..];
}

internal sealed record PhpUnary(SourceSpan Span, string Sign, PhpExpr Operand) : PhpExpr(Span);

internal sealed record PhpBinary(SourceSpan Span, string Sign, PhpExpr Left, PhpExpr Right) : PhpExpr(Span);

/// <summary><c>$count++</c> and its kin.</summary>
internal sealed record PhpStep(SourceSpan Span, PhpExpr Target, bool Up, bool GivesOldValue) : PhpExpr(Span);

/// <param name="Sign">What is done before storing, for <c>+=</c> and its kin; null for a plain <c>=</c>.</param>
internal sealed record PhpAssign(SourceSpan Span, PhpExpr Target, string? Sign, PhpExpr Value, bool ByReference = false) : PhpExpr(Span);

internal sealed record PhpCast(SourceSpan Span, string Type, PhpExpr Value) : PhpExpr(Span);

/// <param name="WhenTrue">Null for <c>a ?: b</c>, which gives a itself.</param>
internal sealed record PhpConditional(SourceSpan Span, PhpExpr Test, PhpExpr? WhenTrue, PhpExpr WhenFalse) : PhpExpr(Span);

internal sealed record PhpInstanceOf(SourceSpan Span, PhpExpr Value, PhpExpr Type) : PhpExpr(Span);

/// <param name="Key">Null for <c>$items[]</c>, the place after the last.</param>
internal sealed record PhpIndex(SourceSpan Span, PhpExpr Target, PhpExpr? Key) : PhpExpr(Span);

/// <param name="Name">The property's name where it is written, or null with <paramref name="Worked"/> where it is worked out.</param>
internal sealed record PhpProperty(SourceSpan Span, PhpExpr Target, string? Name, PhpExpr? Worked, bool OnlyIfThere) : PhpExpr(Span);

internal sealed record PhpStaticProperty(SourceSpan Span, PhpExpr Type, string? Name, PhpExpr? Worked) : PhpExpr(Span);

internal sealed record PhpClassConstant(SourceSpan Span, PhpExpr Type, string? Name, PhpExpr? Worked) : PhpExpr(Span);

internal sealed record PhpArgument(SourceSpan Span, string? Name, PhpExpr Value, bool Spread);

/// <param name="Arguments">Null for <c>strlen(...)</c>, which gives the function itself.</param>
internal sealed record PhpCall(SourceSpan Span, PhpExpr Callee, IReadOnlyList<PhpArgument>? Arguments) : PhpExpr(Span);

internal sealed record PhpMethodCall(SourceSpan Span, PhpExpr Target, string? Name, PhpExpr? Worked, IReadOnlyList<PhpArgument>? Arguments, bool OnlyIfThere) : PhpExpr(Span);

internal sealed record PhpStaticCall(SourceSpan Span, PhpExpr Type, string? Name, PhpExpr? Worked, IReadOnlyList<PhpArgument>? Arguments) : PhpExpr(Span);

internal sealed record PhpNew(SourceSpan Span, PhpExpr Type, IReadOnlyList<PhpArgument> Arguments) : PhpExpr(Span)
{
    /// <summary>The class written in place, <c>new class { ... }</c>.</summary>
    public PhpClass? Written { get; init; }
}

internal sealed record PhpItem(SourceSpan Span, PhpExpr? Key, PhpExpr Value, bool ByReference, bool Spread);

/// <summary><c>[1, 2]</c> and <c>array(1, 2)</c> - or, where a value is taken apart into it, <c>[$a, $b]</c> and <c>list($a, , $b)</c>, whose missed places are null.</summary>
internal sealed record PhpArray(SourceSpan Span, IReadOnlyList<PhpItem?> Items, bool IsAList) : PhpExpr(Span);

internal sealed record PhpClosure(SourceSpan Span, PhpFunction Function, IReadOnlyList<(string Name, bool ByReference)> Uses, bool IsArrow, bool IsStatic) : PhpExpr(Span);

internal sealed record PhpMatchArm(SourceSpan Span, IReadOnlyList<PhpExpr>? Values, PhpExpr Gives);

internal sealed record PhpMatch(SourceSpan Span, PhpExpr Subject, IReadOnlyList<PhpMatchArm> Arms) : PhpExpr(Span);

internal sealed record PhpIsSet(SourceSpan Span, IReadOnlyList<PhpExpr> Values) : PhpExpr(Span);

internal sealed record PhpIsEmpty(SourceSpan Span, PhpExpr Value) : PhpExpr(Span);

internal sealed record PhpThrow(SourceSpan Span, PhpExpr Value) : PhpExpr(Span);

/// <summary><c>exit(1)</c> and <c>die("...")</c>.</summary>
internal sealed record PhpExit(SourceSpan Span, PhpExpr? Value) : PhpExpr(Span);

internal sealed record PhpPrint(SourceSpan Span, PhpExpr Value) : PhpExpr(Span);

internal sealed record PhpClone(SourceSpan Span, PhpExpr Value) : PhpExpr(Span);

internal sealed record PhpInclude(SourceSpan Span, PhpExpr File, bool Once, bool MustBeThere) : PhpExpr(Span);

internal sealed record PhpYield(SourceSpan Span, PhpExpr? Key, PhpExpr? Value, bool All) : PhpExpr(Span);

// ---- Statements ----

internal abstract record PhpStatement(SourceSpan Span);

internal sealed record PhpDo(SourceSpan Span, PhpExpr Value) : PhpStatement(Span);

internal sealed record PhpEcho(SourceSpan Span, IReadOnlyList<PhpExpr> Values) : PhpStatement(Span);

/// <summary>What stands outside <c>&lt;?php</c>, printed as it is.</summary>
internal sealed record PhpHtml(SourceSpan Span) : PhpStatement(Span);

internal sealed record PhpBlock(SourceSpan Span, IReadOnlyList<PhpStatement> Body) : PhpStatement(Span);

internal sealed record PhpIf(SourceSpan Span, PhpExpr Condition, IReadOnlyList<PhpStatement> Then, IReadOnlyList<PhpStatement> Else) : PhpStatement(Span);

internal sealed record PhpWhile(SourceSpan Span, PhpExpr Condition, IReadOnlyList<PhpStatement> Body, bool TestsFirst) : PhpStatement(Span);

internal sealed record PhpFor(SourceSpan Span, IReadOnlyList<PhpExpr> Setup, IReadOnlyList<PhpExpr> Conditions, IReadOnlyList<PhpExpr> Step, IReadOnlyList<PhpStatement> Body) : PhpStatement(Span);

internal sealed record PhpForEach(SourceSpan Span, PhpExpr Items, PhpExpr? Key, PhpExpr Value, bool ByReference, IReadOnlyList<PhpStatement> Body) : PhpStatement(Span);

internal sealed record PhpCase(SourceSpan Span, PhpExpr? Label, IReadOnlyList<PhpStatement> Body);

internal sealed record PhpSwitch(SourceSpan Span, PhpExpr Subject, IReadOnlyList<PhpCase> Cases) : PhpStatement(Span);

/// <param name="Levels">How many loops and switches it leaves, 1 for a plain <c>break;</c>.</param>
internal sealed record PhpLeave(SourceSpan Span, bool GoesOn, int Levels) : PhpStatement(Span);

internal sealed record PhpReturn(SourceSpan Span, PhpExpr? Value) : PhpStatement(Span);

internal sealed record PhpCatch(SourceSpan Span, IReadOnlyList<string> Types, string? Variable, IReadOnlyList<PhpStatement> Body);

internal sealed record PhpTry(SourceSpan Span, IReadOnlyList<PhpStatement> Body, IReadOnlyList<PhpCatch> Catches, IReadOnlyList<PhpStatement> Finally) : PhpStatement(Span);

internal sealed record PhpGlobal(SourceSpan Span, IReadOnlyList<string> Names) : PhpStatement(Span);

/// <summary><c>static $calls = 0;</c>: variables that keep their value from one call to the next.</summary>
internal sealed record PhpStatic(SourceSpan Span, IReadOnlyList<(string Name, PhpExpr? Initial)> Variables) : PhpStatement(Span);

internal sealed record PhpUnset(SourceSpan Span, IReadOnlyList<PhpExpr> Values) : PhpStatement(Span);

internal sealed record PhpGoto(SourceSpan Span, string Label) : PhpStatement(Span);

internal sealed record PhpLabel(SourceSpan Span, string Label) : PhpStatement(Span);

internal sealed record PhpDeclareItem(SourceSpan Span, PhpItemDeclared Item) : PhpStatement(Span);

// ---- What a file declares ----

internal abstract record PhpItemDeclared(SourceSpan Span, string Name);

internal sealed record PhpParameter(SourceSpan Span, string Name, PhpType? Type, PhpExpr? Default, bool ByReference, bool TakesTheRest)
{
    /// <summary>Whether it is a property of the class too: <c>__construct(private int $size)</c>.</summary>
    public bool IsAProperty { get; init; }
}

/// <param name="Body">Null for a method an interface or an abstract class only asks for.</param>
internal sealed record PhpFunction(SourceSpan Span, string Name, IReadOnlyList<PhpParameter> Parameters, PhpType? Returns, IReadOnlyList<PhpStatement>? Body) : PhpItemDeclared(Span, Name)
{
    public bool IsStatic { get; init; }
    public bool GivesAReference { get; init; }
    public bool IsPrivate { get; init; }
    public bool IsFinal { get; init; }
}

internal sealed record PhpField(SourceSpan Span, string Name, PhpType? Type, PhpExpr? Initial, bool IsStatic)
{
    /// <summary>Whether reading or writing it runs code of its own, <c>{ get =&gt; ...; }</c>.</summary>
    public bool RunsCode { get; init; }
}

internal enum PhpClassKind { Class, Interface, Trait, Enum }

internal sealed record PhpConstant(SourceSpan Span, string Name, PhpExpr Value) : PhpItemDeclared(Span, Name);

internal sealed record PhpClass(SourceSpan Span, string Name, PhpClassKind Kind, IReadOnlyList<string> Bases, IReadOnlyList<PhpField> Fields, IReadOnlyList<PhpFunction> Methods, IReadOnlyList<PhpConstant> Constants)
    : PhpItemDeclared(Span, Name)
{
    /// <summary>The traits whose methods are the class's too.</summary>
    public IReadOnlyList<string> Traits { get; init; } = [];

    public IReadOnlyList<string> Cases { get; init; } = [];
    public bool IsFinal { get; init; }
}

/// <summary>A name a <c>use</c> line brings in, and the path it stands for.</summary>
internal sealed record PhpUse(SourceSpan Span, string Name, string Path, string What) : PhpItemDeclared(Span, Name);

internal sealed record PhpNamespace(SourceSpan Span, string Name) : PhpItemDeclared(Span, Name);

/// <summary><c>declare(strict_types=1);</c>, which has PHP refuse an argument of another type instead of making it fit.</summary>
internal sealed record PhpDeclares(SourceSpan Span, string Name, PhpExpr Value) : PhpItemDeclared(Span, Name);
