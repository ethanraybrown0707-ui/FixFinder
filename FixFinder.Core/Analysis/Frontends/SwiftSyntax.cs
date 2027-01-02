using FixFinder.Core.Analysis.Ir;

namespace FixFinder.Core.Analysis.Frontends;

/// <summary>
/// A type as it is written: the last word of its path - Index of String.Index - or what its signs stand for: Array for [Int],
/// Dictionary for [String: Int], a tuple for (Int, Int) and func for a function's.
/// </summary>
/// <param name="Written">The whole of it as the program writes it, with no spaces: [String:Int?].</param>
internal sealed record SwiftType(SourceSpan Span, string Name, IReadOnlyList<SwiftType> Arguments, bool Optional, string Written)
{
    public const string Tuple = "()";
    public const string Function = "func";

    /// <summary>Whether it is opened by itself wherever it is used, and stops the program there if it is nil: String!.</summary>
    public bool OpensItself { get; init; }

    /// <summary>Whether it is a name that can stand for a type with nil in it: T of func first&lt;T&gt;(_ items: [T]) -> T.</summary>
    public bool MayBeAnything { get; init; }

    /// <summary>Whether what is given for it is changed for the one who gives it: inout Int.</summary>
    public bool IsInOut { get; init; }

    /// <summary>The names of a tuple's parts, null for one that has none.</summary>
    public IReadOnlyList<string?> Labels { get; init; } = [];
}

/// <summary>Anything that stands in a block: something worked out, something done, or something declared.</summary>
internal abstract record SwiftNode(SourceSpan Span);

internal abstract record SwiftExpr(SourceSpan Span) : SwiftNode(Span);

// ---- Values ----

/// <param name="Written">As the program writes it: 1_000, 0xFF, true, nil.</param>
internal sealed record SwiftConstant(SourceSpan Span, LiteralKind Kind, object? Value, string Written) : SwiftExpr(Span);

/// <summary>A text, in the pieces it is made of: what is written, and what \( ) puts in it.</summary>
internal sealed record SwiftText(SourceSpan Span, IReadOnlyList<SwiftTextPart> Parts) : SwiftExpr(Span)
{
    /// <summary>What it says, where nothing is put into it.</summary>
    public string? Plain => Parts.All(part => part.Put is null) ? string.Concat(Parts.Select(part => part.Text)) : null;
}

/// <param name="Put">What is put there, as a call is handed it, or null for a piece that is written.</param>
internal sealed record SwiftTextPart(string Text, IReadOnlyList<SwiftArgument>? Put);

internal sealed record SwiftRegex(SourceSpan Span, string Written) : SwiftExpr(Span);

/// <param name="Labels">The labels written after it where it names a function in full: greet(name:).</param>
/// <param name="Types">The types written after it: Array&lt;Int&gt;.</param>
internal sealed record SwiftName(SourceSpan Span, string Name, IReadOnlyList<string>? Labels = null, IReadOnlyList<SwiftType>? Types = null) : SwiftExpr(Span);

/// <summary>.red, a case or a value of the type that is wanted there.</summary>
internal sealed record SwiftImplicit(SourceSpan Span, string Name) : SwiftExpr(Span);

internal sealed record SwiftList(SourceSpan Span, IReadOnlyList<SwiftExpr> Items) : SwiftExpr(Span);

internal sealed record SwiftMap(SourceSpan Span, IReadOnlyList<(SwiftExpr Key, SwiftExpr Value)> Pairs) : SwiftExpr(Span);

/// <summary>What stands in round brackets: one value, which is only grouped, or several, which are a tuple.</summary>
internal sealed record SwiftTuple(SourceSpan Span, IReadOnlyList<SwiftArgument> Items) : SwiftExpr(Span);

/// <summary>A type written where a value stands: [Int] of [Int](), (Int) -> Int.</summary>
internal sealed record SwiftTypeValue(SourceSpan Span, SwiftType Type) : SwiftExpr(Span);

/// <summary>\Person.name.</summary>
internal sealed record SwiftKeyPath(SourceSpan Span, string Written) : SwiftExpr(Span);

/// <summary>#file, #selector(...), #expect(...): what a macro or the compiler puts there.</summary>
internal sealed record SwiftMacro(SourceSpan Span, string Name, IReadOnlyList<SwiftArgument> Arguments) : SwiftExpr(Span);

// ---- What is worked out from others ----

internal sealed record SwiftPrefix(SourceSpan Span, string Sign, SwiftExpr Operand) : SwiftExpr(Span);

internal sealed record SwiftPostfix(SourceSpan Span, string Sign, SwiftExpr Operand) : SwiftExpr(Span);

/// <summary>name!, which is the value where it is there and stops the program where it is nil.</summary>
internal sealed record SwiftForced(SourceSpan Span, SwiftExpr Operand) : SwiftExpr(Span);

/// <summary>name? with something asked of it after: the whole of what is asked is nil where name is.</summary>
internal sealed record SwiftMaybe(SourceSpan Span, SwiftExpr Operand) : SwiftExpr(Span);

/// <summary>Two values and the sign between them, = and += among the signs.</summary>
internal sealed record SwiftBinary(SourceSpan Span, string Sign, SwiftExpr Left, SwiftExpr Right) : SwiftExpr(Span);

internal sealed record SwiftChoice(SourceSpan Span, SwiftExpr Test, SwiftExpr WhenTrue, SwiftExpr WhenFalse) : SwiftExpr(Span);

internal sealed record SwiftTypeTest(SourceSpan Span, SwiftExpr Value, SwiftType Type) : SwiftExpr(Span);

/// <param name="How">as, as? or as!.</param>
internal sealed record SwiftCast(SourceSpan Span, SwiftExpr Value, SwiftType Type, string How) : SwiftExpr(Span);

/// <param name="How">try, try? or try!.</param>
internal sealed record SwiftTry(SourceSpan Span, string How, SwiftExpr Value) : SwiftExpr(Span);

/// <param name="Word">await, consume, copy or borrow.</param>
internal sealed record SwiftWorded(SourceSpan Span, string Word, SwiftExpr Value) : SwiftExpr(Span);

/// <param name="IsAfter">Whether it is a closure written after the brackets.</param>
internal sealed record SwiftArgument(string? Label, SwiftExpr Value, bool IsAfter = false);

internal sealed record SwiftCall(SourceSpan Span, SwiftExpr Callee, IReadOnlyList<SwiftArgument> Arguments) : SwiftExpr(Span);

internal sealed record SwiftIndex(SourceSpan Span, SwiftExpr Target, IReadOnlyList<SwiftArgument> Keys) : SwiftExpr(Span);

internal sealed record SwiftDot(SourceSpan Span, SwiftExpr Target, string Name, IReadOnlyList<string>? Labels = null, IReadOnlyList<SwiftType>? Types = null) : SwiftExpr(Span);

internal sealed record SwiftClosure(SourceSpan Span, IReadOnlyList<SwiftParameter> Parameters, SwiftType? Gives, SwiftBlock Body) : SwiftExpr(Span)
{
    /// <summary>Whether it says what it is given - { n in n * 2 }: where it does not, its values are $0 and $1.</summary>
    public bool NamesParameters { get; init; }

    /// <summary>What it keeps of the code around it: [weak self], [total = count].</summary>
    public IReadOnlyList<SwiftCapture> Captures { get; init; } = [];
}

/// <param name="How">weak, unowned, or null where it is kept as it is.</param>
internal sealed record SwiftCapture(SourceSpan Span, string? How, string Name, SwiftExpr? Value);

// ---- Patterns ----

internal abstract record SwiftPattern(SourceSpan Span);

/// <summary>_, which takes anything and keeps nothing.</summary>
internal sealed record SwiftAnything(SourceSpan Span) : SwiftPattern(Span);

/// <summary>A new name for what is there.</summary>
internal sealed record SwiftNamed(SourceSpan Span, string Name, bool Changes) : SwiftPattern(Span);

internal sealed record SwiftTyped(SourceSpan Span, SwiftPattern Inner, SwiftType Type) : SwiftPattern(Span);

internal sealed record SwiftParts(SourceSpan Span, IReadOnlyList<(string? Label, SwiftPattern Part)> Items) : SwiftPattern(Span);

/// <param name="Of">The enum where it is written, Shape.circle; null for .circle.</param>
/// <param name="Values">What is asked of the values it holds, or null where nothing is written of them.</param>
internal sealed record SwiftCasePattern(SourceSpan Span, string? Of, string Name, IReadOnlyList<(string? Label, SwiftPattern Part)>? Values) : SwiftPattern(Span);

/// <summary>name?, which asks for a value that is there.</summary>
internal sealed record SwiftThere(SourceSpan Span, SwiftPattern Inner) : SwiftPattern(Span);

/// <param name="Inner">What it is called once it is known to be of the type, for let dog as Dog; null for is Dog.</param>
internal sealed record SwiftOfType(SourceSpan Span, SwiftPattern? Inner, SwiftType Type) : SwiftPattern(Span);

internal sealed record SwiftSame(SourceSpan Span, SwiftExpr Value) : SwiftPattern(Span);

/// <summary>A pattern where the parser reads a value, until the whole is known to be a pattern: let n in .some(let n).</summary>
internal sealed record SwiftPatternValue(SourceSpan Span, SwiftPattern Pattern) : SwiftExpr(Span);

// ---- Where the program goes ----

internal sealed record SwiftBlock(SourceSpan Span, IReadOnlyList<SwiftNode> Statements) : SwiftExpr(Span);

/// <summary>One thing an if, a guard or a while asks: a truth, a pattern that has to fit a value, or #available.</summary>
/// <param name="Pattern">What the value has to fit, or null for a truth.</param>
/// <param name="Value">What is asked about, or null for let name, which asks about name itself, and for #available.</param>
/// <param name="OpensIt">Whether it is let name = value, which asks for a value that is there, and not case.</param>
internal sealed record SwiftCondition(SourceSpan Span, SwiftPattern? Pattern, SwiftExpr? Value, bool OpensIt);

internal sealed record SwiftIf(SourceSpan Span, IReadOnlyList<SwiftCondition> Conditions, SwiftBlock Then, SwiftExpr? Else) : SwiftExpr(Span);

internal sealed record SwiftGuard(SourceSpan Span, IReadOnlyList<SwiftCondition> Conditions, SwiftBlock Else) : SwiftNode(Span);

internal sealed record SwiftWhile(SourceSpan Span, IReadOnlyList<SwiftCondition> Conditions, SwiftBlock Body) : SwiftNode(Span);

internal sealed record SwiftRepeat(SourceSpan Span, SwiftBlock Body, SwiftExpr Condition) : SwiftNode(Span);

internal sealed record SwiftFor(SourceSpan Span, SwiftPattern Item, bool IsCase, SwiftExpr Items, SwiftExpr? Where, SwiftBlock Body) : SwiftNode(Span);

internal sealed record SwiftSwitch(SourceSpan Span, SwiftExpr Subject, IReadOnlyList<SwiftCase> Cases) : SwiftExpr(Span);

/// <param name="Labels">What it is chosen for, none for default.</param>
internal sealed record SwiftCase(SourceSpan Span, IReadOnlyList<(SwiftPattern Pattern, SwiftExpr? Where)> Labels, SwiftBlock Body) : SwiftNode(Span)
{
    public bool IsDefault => Labels.Count == 0;
}

internal sealed record SwiftDo(SourceSpan Span, SwiftBlock Body, IReadOnlyList<SwiftCase> Catches) : SwiftExpr(Span);

internal sealed record SwiftDefer(SourceSpan Span, SwiftBlock Body) : SwiftNode(Span);

internal sealed record SwiftReturn(SourceSpan Span, SwiftExpr? Value) : SwiftNode(Span);

internal sealed record SwiftThrow(SourceSpan Span, SwiftExpr Value) : SwiftNode(Span);

/// <param name="Word">break, continue or fallthrough.</param>
internal sealed record SwiftLeave(SourceSpan Span, string Word, string? Label) : SwiftNode(Span);

internal sealed record SwiftLabelled(SourceSpan Span, string Label, SwiftNode Labelled) : SwiftNode(Span);

// ---- What is declared ----

internal abstract record SwiftDeclaration(SourceSpan Span) : SwiftNode(Span)
{
    /// <summary>The words before it: private, static, mutating, override, and private(set) as one.</summary>
    public IReadOnlyList<string> Words { get; init; } = [];

    /// <summary>The names of the attributes before it: Test, State, discardableResult.</summary>
    public IReadOnlyList<string> Attributes { get; init; } = [];

    public bool Is(string word) => Words.Contains(word);
}

/// <param name="Label">What the caller writes before the value, or null where nothing is: _ and a closure's.</param>
internal sealed record SwiftParameter(SourceSpan Span, string? Label, string Name, SwiftType? Type, SwiftExpr? Usual, bool TakesMany);

/// <summary>let or var with one thing or several after it: var x = 0, y = 0.</summary>
internal sealed record SwiftVariables(SourceSpan Span, bool Changes, IReadOnlyList<SwiftVariable> Made) : SwiftDeclaration(Span);

/// <param name="Get">What works it out when it is read, where it holds nothing of its own.</param>
/// <param name="Watchers">What is run as it is given a value: set, willSet and didSet, and a get or a set of an unusual kind.</param>
internal sealed record SwiftVariable(SourceSpan Span, SwiftPattern Pattern, SwiftExpr? Value, SwiftBlock? Get, IReadOnlyList<SwiftAccessor> Watchers)
{
    public string? Name => Pattern switch { SwiftNamed named => named.Name, SwiftTyped { Inner: SwiftNamed named } => named.Name, _ => null };

    public SwiftType? Type => (Pattern as SwiftTyped)?.Type;

    /// <summary>Whether it says what it can be asked and not how, as a protocol's { get set } does.</summary>
    public bool IsOnlyAsked { get; init; }
}

/// <param name="Word">get, set, willSet, didSet, _read or _modify.</param>
internal sealed record SwiftAccessor(SourceSpan Span, string Word, string? Parameter, SwiftBlock? Body);

/// <param name="Name">init for what makes one, subscript for what [ ] asks, deinit for what runs as one goes.</param>
/// <param name="Body">Null for one that has none, in a protocol.</param>
internal sealed record SwiftFunction(SourceSpan Span, string Name, SourceSpan NameSpan, IReadOnlyList<SwiftParameter> Parameters, SwiftType? Gives, SwiftBlock? Body) : SwiftDeclaration(Span)
{
    public const string Maker = "init";
    public const string Subscript = "subscript";
    public const string Unmaker = "deinit";

    public bool Throws { get; init; }
    public bool IsAsync { get; init; }

    /// <summary>Whether what it makes may be nil: init?.</summary>
    public bool MayGiveNil { get; init; }

    /// <summary>A subscript's set, where it has one.</summary>
    public IReadOnlyList<SwiftAccessor> Watchers { get; init; } = [];
}

internal enum SwiftKind { Class, Struct, Enum, Protocol, Actor, Extension }

/// <param name="Name">The type's own name, or for an extension the name of the type it adds to.</param>
internal sealed record SwiftTypeDeclaration(SourceSpan Span, SwiftKind Kind, string Name, SourceSpan NameSpan, IReadOnlyList<SwiftType> Above, IReadOnlyList<SwiftDeclaration> Members) : SwiftDeclaration(Span)
{
    /// <summary>The names between &lt; and &gt; after it, each of which stands for a type.</summary>
    public IReadOnlyList<string> Stands { get; init; } = [];

    /// <summary>Whether an extension adds only to some of the type: extension Array where Element: Comparable.</summary>
    public bool IsForSome { get; init; }
}

internal sealed record SwiftCases(SourceSpan Span, IReadOnlyList<SwiftCaseMade> Made) : SwiftDeclaration(Span);

/// <param name="Holds">The values one of it holds: circle(radius: Double).</param>
/// <param name="Raw">What it is written as: case one = 1.</param>
internal sealed record SwiftCaseMade(SourceSpan Span, string Name, IReadOnlyList<SwiftParameter> Holds, SwiftExpr? Raw);

internal sealed record SwiftImport(SourceSpan Span, string Module) : SwiftDeclaration(Span);

internal sealed record SwiftTypeName(SourceSpan Span, string Name, SwiftType? Type, bool IsAsked) : SwiftDeclaration(Span);

/// <summary>operator, precedencegroup and macro, which hold no steps of the program.</summary>
internal sealed record SwiftOther(SourceSpan Span, string What, string Name) : SwiftDeclaration(Span);

/// <summary>#if and what each of its ways holds; which one is read depends on where the program is built.</summary>
internal sealed record SwiftWays(SourceSpan Span, IReadOnlyList<SwiftNode> Read, IReadOnlyList<SwiftNode> LeftOut) : SwiftDeclaration(Span);
