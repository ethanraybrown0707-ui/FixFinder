namespace FixFinder.Core.Analysis.Ir;

/// <summary>One step of the program, in the structured form the source was written in.</summary>
public abstract record Stmt(SourceSpan Span);

public sealed record Evaluate(SourceSpan Span, Expr Value) : Stmt(Span)
{
    /// <summary>
    /// Whether it is a call that never comes back, as what it runs always raises: nothing after it runs. Set by
    /// <see cref="Frontends.NeverReturning"/> once the whole program is read.
    /// </summary>
    public bool NeverReturns { get; init; }

    /// <summary>
    /// For a call that may not come back, what is not known any more where it does: what the if around it asked about. Set by
    /// <see cref="Frontends.MayNotComeBack"/>.
    /// </summary>
    public IReadOnlyList<string> ForgetsIfItComesBack { get; init; } = [];

    /// <summary>
    /// Whether the if around such a call has a way on without one - <c>if (ready) total += size; else give_up("not ready");</c> - so that
    /// the call may be what keeps the code below from being reached with what the if found.
    /// </summary>
    public bool MayGuardWhatFollows { get; init; }
}

public sealed record Assign(SourceSpan Span, Expr Target, Expr Value, BinaryOperator? Compound = null) : Stmt(Span)
{
    /// <summary>For Rust's <c>left -= 1</c>: see <see cref="Binary.HasToFit"/>.</summary>
    public IrType? HasToFit { get; init; }
}

public sealed record Declare(SourceSpan Span, string Variable, IrType Type, Expr? Initial) : Stmt(Span)
{
    /// <summary>How long the variable's memory lasts. Only C and C++ declare anything but an ordinary local.</summary>
    public Lifetime Lifetime { get; init; }

    /// <summary>Whether it is made with others out of one value, as Swift's <c>var (least, most) = ends(marks)</c> makes two: it is given what it is as the others are.</summary>
    public bool IsOneOfSeveral { get; init; }

    /// <summary>
    /// A JavaScript <c>var</c>: one variable for the whole function however often it is declared, though the reader gives
    /// a <c>var</c> declared again in an inner block a name of its own, as it does <c>let</c> - so a check that needs the
    /// difference, such as an inner loop's <c>var i</c> sharing the outer loop's, looks here.
    /// </summary>
    public bool WholeFunction { get; init; }

    /// <summary>
    /// A variable declared constant, so no line can give it another value: JavaScript's <c>const</c>, Go's <c>const</c>, and a
    /// C or C++ <c>const</c> that is not a pointer - <c>const char *name</c> is a pointer to constant letters, and the pointer
    /// itself can still be given another value.
    /// </summary>
    public bool Constant { get; init; }
}

/// <summary>How long a local variable's memory lasts, which decides whether its address is still good once the function returns.</summary>
public enum Lifetime
{
    /// <summary>Made each time the declaration runs and gone when the function returns: an ordinary local.</summary>
    Call,

    /// <summary>
    /// Made once and kept beyond the call - static and extern for the whole run, thread_local for the thread's - so it is
    /// set up once, not each time the declaration runs, and holds whatever the last call left in it.
    /// </summary>
    Program,

    /// <summary>Memory that belongs to something else, which the variable is only another name for: a C++ reference.</summary>
    Borrowed,
}

public sealed record If(SourceSpan Span, Expr Condition, IReadOnlyList<Stmt> Then, IReadOnlyList<Stmt> Else) : Stmt(Span)
{
    /// <summary>Whether this is one arm of a match, which has to have an arm for every value: that the last of them always holds is no mistake.</summary>
    public bool TestsACase { get; init; }
}

public sealed record While(SourceSpan Span, Expr Condition, IReadOnlyList<Stmt> Body, IReadOnlyList<Stmt> Else, bool TestsFirst = true)
    : Stmt(Span);

public sealed record For(SourceSpan Span, IReadOnlyList<Stmt> Setup, Expr? Condition, IReadOnlyList<Stmt> Step, IReadOnlyList<Stmt> Body)
    : Stmt(Span);

public sealed record ForEach(SourceSpan Span, Expr Target, Expr Items, IReadOnlyList<Stmt> Body, IReadOnlyList<Stmt> Else) : Stmt(Span)
{
    /// <summary>
    /// Whether the loop's variable is another name for the item, not a copy of it - C++'s <c>for (auto &amp;mark : marks)</c> and C#'s
    /// <c>foreach (ref int mark in marks)</c> - so that a value given to it is given to the item.
    /// </summary>
    public bool ByReference { get; init; }
}

public sealed record Return(SourceSpan Span, Expr? Value) : Stmt(Span)
{
    /// <summary>For a goto, the label it goes on from: it leaves the steps around it, as a return does, but not the function.</summary>
    public string? GoesTo { get; init; }

    /// <summary>Where C's goto *place goes, which any of the function's labels may be.</summary>
    public const string AnyLabel = "*";
}

public sealed record Break(SourceSpan Span, string? Label = null) : Stmt(Span);

public sealed record Continue(SourceSpan Span, string? Label = null) : Stmt(Span);

/// <summary>A statement with a name that break and continue can use to leave it or go round it again.</summary>
public sealed record Labeled(SourceSpan Span, string Label, IReadOnlyList<Stmt> Body) : Stmt(Span);

public sealed record Throw(SourceSpan Span, Expr? Exception) : Stmt(Span);

/// <param name="Filtered">Whether the handler only catches when a test passes - C#'s catch (X e) when (...) - so it may not catch at all.</param>
public sealed record Handler(SourceSpan Span, IReadOnlyList<string> ExceptionTypes, string? Variable, IReadOnlyList<Stmt> Body, bool Filtered = false);

public sealed record Try(
    SourceSpan Span, IReadOnlyList<Stmt> Body, IReadOnlyList<Handler> Handlers, IReadOnlyList<Stmt> Else, IReadOnlyList<Stmt> Finally)
    : Stmt(Span);

public sealed record AssertThat(SourceSpan Span, Expr Condition, Expr? Message) : Stmt(Span)
{
    /// <summary>
    /// C and C++'s assert, which stops the whole program when it fails - it calls abort - rather than raising an
    /// exception a caller could catch, and so is no requirement a caller is told it breaks with an exception.
    /// </summary>
    public bool StopsTheProgram { get; init; }
}

public sealed record SwitchCase(IReadOnlyList<Expr> Labels, IReadOnlyList<Stmt> Body, bool FallsThrough);

public sealed record Switch(SourceSpan Span, Expr Subject, IReadOnlyList<SwitchCase> Cases) : Stmt(Span)
{
    /// <summary>Whether a case is chosen as JavaScript's === would: <c>case null</c> is not where undefined goes.</summary>
    public bool Strict { get; init; }
}

/// <summary>What a <see cref="Using"/> block is for: a lock held while it runs, a resource closed after it, or - Python's with - either.</summary>
public enum UsingPurpose { Either, Lock, Resource }

/// <summary>
/// A resource used for a block and closed after it - Python's <c>with</c>, C#'s <c>using</c>, Java's try-with-resources -
/// or a lock held for one: Java's <c>synchronized</c>, C#'s <c>lock</c>.
/// </summary>
public sealed record Using(SourceSpan Span, Expr Resource, Expr? Variable, IReadOnlyList<Stmt> Body) : Stmt(Span)
{
    /// <summary>Whether the language says which it is. A C# using is never a lock, however much it looks like one.</summary>
    public UsingPurpose Purpose { get; init; }
}

/// <summary>A statement the front end could not represent; the names it may change are forgotten.</summary>
public sealed record OpaqueStmt(SourceSpan Span, string What, IReadOnlyList<string> MayAssign, IReadOnlyList<Expr> Parts) : Stmt(Span)
{
    /// <summary>
    /// For a place a goto goes on from, its label. Read in the order it is written, any name may have changed by there; following the jumps
    /// themselves, each one says what it brings.
    /// </summary>
    public string? Label { get; init; }
}
