using FixFinder.Core.Analysis.Ir;

namespace FixFinder.Core.Analysis.Frontends;

/// <summary>
/// A type as it is written: the last word of its path - Entry of Map.Entry - or fun for a function's, and the types inside it.
/// </summary>
/// <param name="Written">The whole of it as the program writes it, with no spaces: MutableMap&lt;String,Int?&gt;.</param>
internal sealed record KotlinType(SourceSpan Span, string Name, IReadOnlyList<KotlinType> Arguments, bool Nullable, string Written)
{
    /// <summary>Whether it is a name that can stand for a type with null in it: T of fun &lt;T&gt; first(items: List&lt;T&gt;): T, or typealias Mark = Int?</summary>
    public bool MayBeAnything { get; init; }
}

/// <summary>Anything that stands in a block: something worked out, or something declared.</summary>
internal abstract record KotlinNode(SourceSpan Span);

internal abstract record KotlinExpr(SourceSpan Span) : KotlinNode(Span);

// ---- Values ----

/// <param name="Written">As the program writes it: 1_000, 0xFF, 'a', true, null.</param>
internal sealed record KotlinConstant(SourceSpan Span, LiteralKind Kind, object? Value, string Written) : KotlinExpr(Span);

/// <summary>A text, in the pieces it is made of: what is written, and what $name and ${...} put in it.</summary>
internal sealed record KotlinText(SourceSpan Span, IReadOnlyList<KotlinTextPart> Parts) : KotlinExpr(Span)
{
    /// <summary>What it says, where nothing is put into it.</summary>
    public string? Plain => Parts.All(part => part.Value is null) ? string.Concat(Parts.Select(part => part.Text)) : null;
}

/// <param name="Text">What is written there, with what a backslash stands for put in its place.</param>
/// <param name="Value">What is put there, or null for a piece that is written.</param>
internal sealed record KotlinTextPart(string Text, KotlinExpr? Value);

internal sealed record KotlinName(SourceSpan Span, string Name) : KotlinExpr(Span);

internal sealed record KotlinThis(SourceSpan Span, string? Label) : KotlinExpr(Span);

internal sealed record KotlinSuper(SourceSpan Span, KotlinType? Of, string? Label) : KotlinExpr(Span);

/// <summary>[1, 2], which only an annotation may write.</summary>
internal sealed record KotlinItems(SourceSpan Span, IReadOnlyList<KotlinExpr> Items) : KotlinExpr(Span);

// ---- What is worked out from others ----

/// <param name="After">Whether the sign stands after it: count++, name!!.</param>
internal sealed record KotlinUnary(SourceSpan Span, string Sign, KotlinExpr Operand, bool After) : KotlinExpr(Span);

/// <summary>Two values and the sign or the word between them: a + b, a ?: b, 1..5, 1 until 5, x in items.</summary>
internal sealed record KotlinBinary(SourceSpan Span, string Sign, KotlinExpr Left, KotlinExpr Right) : KotlinExpr(Span);

/// <param name="Sign">The sign as written: =, +=, -=, *=, /=, %=.</param>
internal sealed record KotlinAssign(SourceSpan Span, KotlinExpr Target, string Sign, KotlinExpr Value) : KotlinExpr(Span);

internal sealed record KotlinTypeTest(SourceSpan Span, KotlinExpr Value, KotlinType Type, bool Negated) : KotlinExpr(Span);

/// <param name="Safe">Whether it is as?, which gives null where as would stop the program.</param>
internal sealed record KotlinCast(SourceSpan Span, KotlinExpr Value, KotlinType Type, bool Safe) : KotlinExpr(Span);

/// <param name="IsSpread">Whether each item of it is handed on its own: *numbers.</param>
/// <param name="IsAfter">Whether it is a lambda written after the brackets.</param>
internal sealed record KotlinArgument(string? Name, bool IsSpread, KotlinExpr Value, bool IsAfter);

internal sealed record KotlinCall(SourceSpan Span, KotlinExpr Callee, IReadOnlyList<KotlinType> Types, IReadOnlyList<KotlinArgument> Arguments) : KotlinExpr(Span);

internal sealed record KotlinIndex(SourceSpan Span, KotlinExpr Target, IReadOnlyList<KotlinExpr> Keys) : KotlinExpr(Span);

/// <param name="Selector">What is asked of it: a name, or a call of one.</param>
/// <param name="Safe">Whether it is ?., which gives null where the value is null.</param>
internal sealed record KotlinDot(SourceSpan Span, KotlinExpr Target, KotlinExpr Selector, bool Safe) : KotlinExpr(Span);

/// <summary>String::length, ::println, or with class for its name, String::class.</summary>
internal sealed record KotlinReference(SourceSpan Span, KotlinExpr? Of, string Name) : KotlinExpr(Span);

internal sealed record KotlinLambda(SourceSpan Span, IReadOnlyList<KotlinParameter> Parameters, KotlinBlock Body) : KotlinExpr(Span)
{
    /// <summary>Whether it names what it is given, { n -> n * 2 } or { -> 5 }: where it does not, its one value is it.</summary>
    public bool NamesParameters { get; init; }
}

/// <summary>A function or an object used as a value: fun(n: Int) = n * 2, object : Runnable { ... }.</summary>
internal sealed record KotlinMade(SourceSpan Span, KotlinDeclaration Declaration) : KotlinExpr(Span);

// ---- Where the program goes ----

internal sealed record KotlinBlock(SourceSpan Span, IReadOnlyList<KotlinNode> Statements) : KotlinExpr(Span);

internal sealed record KotlinIf(SourceSpan Span, KotlinExpr Condition, KotlinExpr? Then, KotlinExpr? Else) : KotlinExpr(Span);

/// <param name="Subject">What it chooses by: a value, val day = today() in its brackets, or null where each branch asks a question of its own.</param>
internal sealed record KotlinWhen(SourceSpan Span, KotlinNode? Subject, IReadOnlyList<KotlinBranch> Branches) : KotlinExpr(Span);

/// <param name="Conditions">What it is chosen for, none for else.</param>
/// <param name="Guard">What has to be true as well: is Cat if cat.isHungry.</param>
internal sealed record KotlinBranch(SourceSpan Span, IReadOnlyList<KotlinCondition> Conditions, KotlinExpr? Guard, KotlinExpr Body)
{
    public bool IsElse => Conditions.Count == 0;
}

/// <summary>What one branch of a when is chosen for: a value, in and !in a range, is and !is a type.</summary>
internal sealed record KotlinCondition(SourceSpan Span, string? Sign, KotlinExpr? Value, KotlinType? Type);

internal sealed record KotlinTry(SourceSpan Span, KotlinBlock Body, IReadOnlyList<KotlinCatch> Catches, KotlinBlock? Finally) : KotlinExpr(Span);

internal sealed record KotlinCatch(SourceSpan Span, string Name, KotlinType Type, KotlinBlock Body);

/// <param name="Names">What each item is called: one name, or the names it is taken apart into.</param>
internal sealed record KotlinFor(SourceSpan Span, IReadOnlyList<KotlinParameter> Names, bool TakesApart, KotlinExpr Items, KotlinExpr? Body) : KotlinExpr(Span);

internal sealed record KotlinWhile(SourceSpan Span, KotlinExpr Condition, KotlinExpr? Body, bool AsksAfter) : KotlinExpr(Span);

internal sealed record KotlinReturn(SourceSpan Span, string? Label, KotlinExpr? Value) : KotlinExpr(Span);

internal sealed record KotlinThrow(SourceSpan Span, KotlinExpr Value) : KotlinExpr(Span);

/// <param name="GoesOn">Whether it is continue, and not break.</param>
internal sealed record KotlinLeave(SourceSpan Span, bool GoesOn, string? Label) : KotlinExpr(Span);

internal sealed record KotlinLabelled(SourceSpan Span, string Label, KotlinExpr Labelled) : KotlinExpr(Span);

// ---- What is declared ----

internal abstract record KotlinDeclaration(SourceSpan Span) : KotlinNode(Span)
{
    /// <summary>The words before it: private, override, data, suspend.</summary>
    public IReadOnlyList<string> Words { get; init; } = [];

    /// <summary>The names of the annotations before it: Test, Volatile.</summary>
    public IReadOnlyList<string> Annotations { get; init; } = [];

    public bool Is(string word) => Words.Contains(word);
}

/// <param name="Holds">val or var where a constructor's parameter is a property as well.</param>
/// <param name="TakenApart">The names it is taken apart into, for a lambda's (key, value).</param>
internal sealed record KotlinParameter(SourceSpan Span, string Name, KotlinType? Type, KotlinExpr? Usual, string? Holds, bool TakesMany, IReadOnlyList<string>? TakenApart);

internal sealed record KotlinProperty(SourceSpan Span, string Name, SourceSpan NameSpan, bool Changes, KotlinType? Type, KotlinExpr? Value) : KotlinDeclaration(Span)
{
    /// <summary>What works its value out, after by: by lazy { ... }.</summary>
    public KotlinExpr? By { get; init; }

    /// <summary>The type it is a property of, for val String.initial.</summary>
    public KotlinType? Of { get; init; }

    public KotlinAccessor? Get { get; init; }
    public KotlinAccessor? Set { get; init; }
}

/// <param name="Body">Its block, or what it gives after =; null for one that only says who may set it: private set.</param>
internal sealed record KotlinAccessor(SourceSpan Span, string? Parameter, KotlinExpr? Body, bool GivesItsBody);

/// <summary>val (name, age) = person.</summary>
internal sealed record KotlinSeveral(SourceSpan Span, IReadOnlyList<string> Names, bool Changes, KotlinExpr? Value) : KotlinDeclaration(Span);

/// <param name="Name">Null for a function that is a value.</param>
/// <param name="Body">Its block, or what it gives after =; null for one that has none, in an interface.</param>
/// <param name="GivesItsBody">Whether it is written with =, so that what its body comes to is what it gives.</param>
internal sealed record KotlinFunction(SourceSpan Span, string? Name, SourceSpan NameSpan, IReadOnlyList<KotlinParameter> Parameters, KotlinType? Gives, KotlinExpr? Body, bool GivesItsBody) : KotlinDeclaration(Span)
{
    /// <summary>The type it is a function of, for fun String.shout().</summary>
    public KotlinType? Of { get; init; }
}

internal enum KotlinKind { Class, Interface, Enum, Object, Companion, Case }

/// <param name="Name">Null for an object that is a value, and for a companion with none.</param>
/// <param name="Parameters">What its own constructor takes, or null where its name has no brackets after it.</param>
internal sealed record KotlinClass(SourceSpan Span, KotlinKind Kind, string? Name, SourceSpan NameSpan, IReadOnlyList<KotlinParameter>? Parameters, IReadOnlyList<KotlinAbove> Above, IReadOnlyList<KotlinDeclaration> Members)
    : KotlinDeclaration(Span);

/// <summary>What a class is made from: Animal(name), Shape, or List&lt;Int&gt; by items.</summary>
internal sealed record KotlinAbove(SourceSpan Span, KotlinType? Type, IReadOnlyList<KotlinArgument>? Arguments, KotlinExpr? By);

/// <param name="CallsFirst">this or super where it calls another constructor first, with <paramref name="Arguments"/>.</param>
internal sealed record KotlinConstructor(SourceSpan Span, IReadOnlyList<KotlinParameter> Parameters, string? CallsFirst, IReadOnlyList<KotlinArgument> Arguments, KotlinBlock? Body) : KotlinDeclaration(Span);

internal sealed record KotlinStart(SourceSpan Span, KotlinBlock Body) : KotlinDeclaration(Span);

internal sealed record KotlinTypeName(SourceSpan Span, string Name, KotlinType Type) : KotlinDeclaration(Span);
