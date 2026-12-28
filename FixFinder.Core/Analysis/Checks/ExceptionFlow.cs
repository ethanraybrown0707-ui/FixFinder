using FixFinder.Core.Analysis.Frontends;
using FixFinder.Core.Analysis.Ir;
using FixFinder.Core.Checking;

namespace FixFinder.Core.Analysis.Checks;

/// <summary>
/// Exception flow: what a try statement does to the code around it when something inside it fails.
/// <list type="bullet">
/// <item>A return, break or continue in a finally block runs however the try ends - it replaces the value the try
/// returned, and an exception the try raised is thrown away without a trace.</item>
/// <item>In Python, a variable given its value only inside a try has none if a line of the try fails before it is given
/// one. A handler or finally block that reads it, or a handler that carries on to code that reads it, raises
/// UnboundLocalError.</item>
/// </list>
/// </summary>
/// <remarks>
/// The second is said only where each step of it is in the code: a line of the try that can fail, with an error the handler
/// catches, while the variable has no value yet; a way on from there that gives it none; and a read on that way that no
/// test stands in front of. A test the program makes of something the try set - if connection_made: - may well be what
/// keeps the read from happening, and whether it is cannot be told, so nothing is said past one.
///
/// Java and C# refuse to compile a read of a variable that may not have been given a value, and C# refuses a return in a
/// finally block, so each check runs only where the language lets the mistake through.
/// </remarks>
internal sealed class ExceptionFlow(IrFunction function, SourceLanguage language, Action<AnalysisFinding> report)
{
    public const string FinallyOverridesRule = "analysis-finally-overrides";
    public const string UnassignedRule = "analysis-unassigned-after-error";

    private readonly HashSet<SourceSpan> _reported = [];

    private bool IsPython => language == SourceLanguage.Python;

    /// <summary>What reading a name that was never given a value raises: in a function, and in a module's own code.</summary>
    private string Unbound => function.Name == IrFunction.ModuleBody ? "NameError" : "UnboundLocalError";

    public void Check()
    {
        if (language is SourceLanguage.Java or SourceLanguage.Python or SourceLanguage.JavaScript)
            foreach (var attempt in IrWalk.Statements(function.Body).OfType<Try>()) FinallyOverrides(attempt);

        if (IsPython) Blocks(function.Body);
    }

    /// <summary>return, break or continue inside a finally block - break and continue only when they leave it, not a loop inside it.</summary>
    private void FinallyOverrides(Try attempt)
    {
        void Walk(IEnumerable<Stmt> block, bool inLoop)
        {
            foreach (var statement in block)
            {
                switch (statement)
                {
                    case Return leave when _reported.Add(leave.Span):
                        Report(FinallyOverridesRule, leave.Span,
                            "This return is in a finally block, so it runs however the try block ends: it replaces the value the try block returned, " +
                            "and if the try block raised an error, the error is thrown away without a trace", Confidence.Certain);
                        break;

                    case Break or Continue when !inLoop && _reported.Add(statement.Span):
                        Report(FinallyOverridesRule, statement.Span,
                            $"This {(statement is Break ? "break" : "continue")} leaves a finally block, so if the try block raised an error, the error is thrown away " +
                            "without a trace", Confidence.Certain);
                        break;
                }

                var looping = inLoop || statement is While or For or ForEach;
                foreach (var inner in IrWalk.Blocks(statement)) Walk(inner, looping);
            }
        }

        Walk(attempt.Finally, inLoop: false);
    }

    /// <summary>Every block of the function, so each try is seen with the statements that follow it.</summary>
    private void Blocks(IReadOnlyList<Stmt> block)
    {
        for (var index = 0; index < block.Count; index++)
        {
            if (block[index] is Try attempt) Unassigned(attempt, block.Skip(index + 1).ToList());
            foreach (var inner in IrWalk.Blocks(block[index])) Blocks(inner);
        }
    }

    /// <summary>
    /// Names the try block gives a value that nothing before it did: if a line fails before it does, they have none. Read in
    /// a handler or the finally block, or after a handler that carries on without giving them one, they raise.
    /// </summary>
    private void Unassigned(Try attempt, IReadOnlyList<Stmt> after)
    {
        var givenBefore = GivenBefore(attempt);
        var setByTheTry = IrWalk.Statements([attempt]).SelectMany(SetBy).ToHashSet(StringComparer.Ordinal);
        var catchesEverything = attempt.Handlers.Any(handler => CatchesEverything(handler) && !handler.Filtered);

        foreach (var name in IrWalk.Statements(attempt.Body).SelectMany(IrWalk.GivenBy).Distinct(StringComparer.Ordinal).ToList())
        {
            if (givenBefore.Contains(name)) continue;
            var shown = IrText.AsWritten(name);
            var givenAt = IrWalk.Statements(attempt.Body).First(statement => IrWalk.GivenBy(statement).Contains(name)).Span.Line;
            var reachesFinallyWithout = false;

            foreach (var handler in attempt.Handlers)
            {
                if (handler.Variable == name || FailsBeforeGiving(attempt.Body, name, handler.ExceptionTypes) is not { } failing) continue;

                var way = Follow(handler.Body, name, new Tests(setByTheTry, InTheHandler: true));
                reachesFinallyWithout |= way.Kind is WayKind.StillWithout or WayKind.Leaves;

                if (way is { Kind: WayKind.Reads, At: { } readInHandler })
                {
                    Report(UnassignedRule, readInHandler,
                        $"`{shown}` is only given a value inside the try block (line {givenAt}), so if line {failing} fails, `{shown}` has no value " +
                        $"here - and reading it raises {Unbound}", Confidence.Likely);
                }
                else if (way.Kind == WayKind.StillWithout && Follow(attempt.Finally, name, new Tests(setByTheTry, InTheHandler: true)).Kind == WayKind.StillWithout &&
                         Follow(after, name, new Tests(setByTheTry, InTheHandler: false)) is { Kind: WayKind.Reads, At: { } readAfter })
                {
                    Report(UnassignedRule, readAfter,
                        $"`{shown}` has no value here if line {failing} fails: the except block on line {handler.Span.Line} carries on " +
                        $"without giving it one - and reading it raises {Unbound}", Confidence.Likely);
                }
            }

            if (attempt.Finally.Count > 0 && (reachesFinallyWithout || !catchesEverything) && FailsBeforeGiving(attempt.Body, name, Anything) is { } stopping &&
                Follow(attempt.Finally, name, new Tests(setByTheTry, InTheHandler: true)) is { Kind: WayKind.Reads, At: { } readInFinally })
                Report(UnassignedRule, readInFinally,
                    $"`{shown}` is only given a value inside the try block (line {givenAt}), and the finally block runs even when line {stopping} fails " +
                    $"- then `{shown}` has no value here, and reading it raises {Unbound}, hiding the error that stopped the try", Confidence.Likely);
        }
    }

    private static readonly IReadOnlyList<string> Anything = ["BaseException"];

    private static readonly HashSet<string> EveryError = new(StringComparer.Ordinal) { "BaseException", "Exception" };

    private static bool CatchesEverything(Handler handler) => handler.ExceptionTypes.Any(EveryError.Contains);

    /// <summary>
    /// The first line of a try block that can fail, with an error of one of the types caught, while the name has not been
    /// given a value - which may be the very line that would give it one. Null when it always has one by then. A line inside
    /// a try of its own, or a with block that goes on after an error, is left out: its error may never get this far.
    /// </summary>
    private static int? FailsBeforeGiving(IReadOnlyList<Stmt> body, string name, IReadOnlyList<string> caught)
    {
        foreach (var statement in body)
        {
            // A def or a class gives its name a value without running its body, and neither fails.
            var resource = statement is Using used ? used.Resource : null;
            if (resource is null ? CanFail(statement, caught) : CanFail(resource, caught)) return statement.Span.Line;
            if (IrWalk.GivenBy(statement).Contains(name)) return null;

            var inside = statement switch
            {
                Try { Handlers.Count: > 0 } attempt => [attempt.Else, attempt.Finally],
                Using swallowing when NeverReturning.Swallows(swallowing) => [],
                _ => IrWalk.Blocks(statement),
            };
            foreach (var block in inside)
                if (FailsBeforeGiving(block, name, caught) is { } failing) return failing;

            if (IrWalk.Statements([statement]).Any(inner => IrWalk.GivenBy(inner).Contains(name))) return null;
        }

        return null;
    }

    private static readonly HashSet<string> LookupErrors = new(StringComparer.Ordinal) { "KeyError", "IndexError", "LookupError", "TypeError" };

    private static readonly HashSet<string> DivisionErrors = new(StringComparer.Ordinal) { "ZeroDivisionError", "ArithmeticError", "TypeError" };

    private static readonly HashSet<string> ImportErrors = new(StringComparer.Ordinal) { "ImportError", "ModuleNotFoundError" };

    private static readonly HashSet<string> CallsThatCannotFail = new(StringComparer.Ordinal)
    {
        "isinstance", "callable", "hasattr", "type", "id", "time.time", "time.monotonic", "time.perf_counter",
    };

    private static readonly HashSet<string> MakesAnEmptyOne = new(StringComparer.Ordinal) { "list", "dict", "set", "tuple", "str", "object", "frozenset", "bytearray", "bytes" };

    /// <summary>
    /// Whether a statement can raise one of these errors itself: a call can raise any; an item looked up, a division, an
    /// import and a value taken apart, the errors those raise; an attribute read, only where the code expects it to.
    /// </summary>
    private static bool CanFail(Stmt statement, IReadOnlyList<string> caught) =>
        statement is Throw or AssertThat or Evaluate { NeverReturns: true } ||
        statement is Assign { Target: CollectionLiteral, Value: not CollectionLiteral } && (caught.Any(EveryError.Contains) || caught.Contains("ValueError") || caught.Contains("TypeError")) ||
        IrWalk.Expressions(statement).Any(expression => CanFail(expression, caught));

    private static bool CanFail(Expr expression, IReadOnlyList<string> caught)
    {
        bool Catches(HashSet<string> errors) => caught.Any(type => errors.Contains(type) || EveryError.Contains(type));

        var itself = expression switch
        {
            Call { Callee: Name { Identifier: var made }, Arguments.Count: 0 } when MakesAnEmptyOne.Contains(made) => false,
            Call call when caught.All(OfTextTurnedToBytes.Contains) => TurnsTextToBytes(call),
            Call { Callee: Name or Member { Target: Name } } call => !CallsThatCannotFail.Contains(IrText.Of(call.Callee)),
            Call or NewObject => true,
            ElementAccess => Catches(LookupErrors),
            Member => caught.Contains("AttributeError"),
            Binary { Operator: BinaryOperator.Divide or BinaryOperator.FloorDivide or BinaryOperator.Modulo, Left: not Literal { Kind: LiteralKind.Text } } => Catches(DivisionErrors),
            Opaque { What: var what } when what.StartsWith("module ", StringComparison.Ordinal) || what.StartsWith("from ", StringComparison.Ordinal) => Catches(ImportErrors),
            _ => false,
        };

        return itself || IrWalk.Children(expression).Any(child => CanFail(child, caught));
    }

    private static readonly HashSet<string> OfTextTurnedToBytes = new(StringComparer.Ordinal) { "UnicodeError", "UnicodeEncodeError", "UnicodeDecodeError" };

    /// <summary>
    /// Whether a call is one a handler for text that cannot be turned into bytes, or back, is there for: encode, decode, and
    /// what reads or writes text - and one not told what to put in place of what it cannot turn.
    /// </summary>
    private static bool TurnsTextToBytes(Call call) =>
        call.CalleeName is "encode" or "decode" or "open" or "str" or "bytes" or "print" or "write" or "writelines" or "read" or "readline" or "readlines" or "read_text" or "write_text" &&
        !call.Arguments.Any(argument => argument.Value is Literal { Value: "replace" or "ignore" or "backslashreplace" or "surrogateescape" or "xmlcharrefreplace" or "namereplace" });

    private enum WayKind { Reads, Gives, Leaves, StillWithout, CannotTell }

    /// <summary>What becomes of a name with no value on the ways through some code, and where it is read, when it is.</summary>
    private readonly record struct Way(WayKind Kind, SourceSpan? At = null)
    {
        public static implicit operator Way(WayKind kind) => new(kind);
    }

    /// <summary>What may stand in front of a read: a test of something the try statement set, which can be what keeps it from happening.</summary>
    /// <param name="InTheHandler">
    /// Whether the code only runs once the try has failed, so that a read under a test of anything else is one the failure
    /// can reach. After the try, any test may be the one that tells the failure from the rest.
    /// </param>
    private sealed record Tests(IReadOnlySet<string> SetByTheTry, bool InTheHandler)
    {
        /// <summary>Whether a test may be what tells a try that failed from one that did not.</summary>
        public bool MayTell(Expr condition, string name) =>
            IrWalk.Within(condition).Any(part => part switch
            {
                Name { Identifier: var tested } => SetByTheTry.Contains(tested),
                Member member => SetByTheTry.Contains(IrText.Of(member)),
                Call { CalleeName: "locals" or "globals" or "vars" or "dir" } => true,
                Literal { Value: string text } => text == name,
                _ => false,
            });
    }

    /// <summary>What a statement sets: the names it gives a value, and the attributes it writes, as the program writes them.</summary>
    private static IEnumerable<string> SetBy(Stmt statement) => statement switch
    {
        Assign { Target: Member written } => [IrText.Of(written)],
        Assign { Target: Name { Identifier: var name } } => [name],
        Try attempt => attempt.Handlers.Select(handler => handler.Variable).OfType<string>(),
        _ => IrWalk.GivenBy(statement),
    };

    /// <summary>Follows a name with no value through a block, to the first statement that settles what becomes of it.</summary>
    private static Way Follow(IReadOnlyList<Stmt> block, string name, Tests tests)
    {
        foreach (var statement in block)
        {
            var way = Follow(statement, name, tests);
            if (way.Kind != WayKind.StillWithout) return way;
        }

        return WayKind.StillWithout;
    }

    private static Way Follow(Stmt statement, string name, Tests tests)
    {
        var worked = statement switch
        {
            Assign { Target: Name, Compound: null } assign => [assign.Value],
            Assign { Target: CollectionLiteral or Opaque } assign => [assign.Value],
            ForEach loop => [loop.Items],
            Using used => [used.Resource],
            _ => IrWalk.Expressions(statement).ToList(),
        };

        foreach (var expression in worked)
        {
            if (CertainlyReads(expression, name)) return new Way(WayKind.Reads, statement.Span);
            if (IrWalk.WithinAndApart(expression).Any(part => part.Expression is Name { Identifier: var read } && read == name && !part.BoundAround.Contains(name)))
                return WayKind.CannotTell;
        }

        switch (statement)
        {
            case Return or Throw or Break or Continue or Evaluate { NeverReturns: true }:
                return WayKind.Leaves;

            case If branch:
                return Either(Follow(branch.Then, name, tests), Follow(branch.Else, name, tests), tests.MayTell(branch.Condition, name), tests);

            case While { Condition: Literal } endless:
                return Follow(endless.Body, name, tests) is { Kind: not (WayKind.StillWithout or WayKind.Leaves) } settled ? settled : WayKind.CannotTell;

            case While or For or ForEach:
                if (IrWalk.GivenBy(statement).Contains(name)) return WayKind.CannotTell;
                var round = IrWalk.Blocks(statement).Select(inner => Follow(inner, name, tests)).FirstOrDefault(way => way.Kind is not (WayKind.StillWithout or WayKind.Leaves), WayKind.StillWithout);
                return round.Kind == WayKind.StillWithout || round.Kind == WayKind.Reads && tests.InTheHandler &&
                       !(statement is While loop && tests.MayTell(loop.Condition, name)) ? round : WayKind.CannotTell;

            case Try attempt:
                return Follow(attempt, name, tests);

            case Using used:
                if (IrWalk.GivenBy(used).Contains(name)) return WayKind.Gives;
                var inside = Follow(used.Body, name, tests);
                return NeverReturning.Swallows(used) && inside.Kind != WayKind.StillWithout ? WayKind.CannotTell : inside;

            default:
                if (IrWalk.Blocks(statement).Any(inner => IrWalk.Statements(inner).Any(held => Mentions(held, name)))) return WayKind.CannotTell;
                return IrWalk.GivenBy(statement).Contains(name) ? statement is OpaqueStmt ? WayKind.CannotTell : WayKind.Gives : WayKind.StillWithout;
        }
    }

    /// <summary>
    /// The two ways through an if. A read on one of them counts only where the code runs because the try failed and the test
    /// is of nothing the try set; and where one way gives the name a value and the other does not, it cannot be told which.
    /// </summary>
    private static Way Either(Way then, Way otherwise, bool mayTell, Tests tests)
    {
        if (then.Kind == otherwise.Kind) return then.Kind == WayKind.Reads && !tests.InTheHandler ? new Way(WayKind.Reads, then.At) : then;
        if (mayTell || then.Kind == WayKind.CannotTell || otherwise.Kind == WayKind.CannotTell) return WayKind.CannotTell;
        if (then.Kind == WayKind.Reads || otherwise.Kind == WayKind.Reads)
            return !tests.InTheHandler ? WayKind.CannotTell : then.Kind == WayKind.Reads ? then : otherwise;
        return then.Kind == WayKind.Leaves ? otherwise : otherwise.Kind == WayKind.Leaves ? then : WayKind.CannotTell;
    }

    /// <summary>A try inside the code followed: what it comes to when each way through it comes to the same.</summary>
    private static Way Follow(Try attempt, string name, Tests tests)
    {
        var body = Follow([.. attempt.Body, .. attempt.Else], name, tests);

        // A handler of its own may be there for the very error reading the name raises.
        if (body.Kind == WayKind.Reads && attempt.Handlers.Any(handler => CatchesEverything(handler) || handler.ExceptionTypes.Any(type => type is "NameError" or "UnboundLocalError")))
            return WayKind.CannotTell;
        if (body.Kind is WayKind.Reads or WayKind.CannotTell) return body;

        var ways = attempt.Handlers.Select(handler => Follow(handler.Body, name, tests)).Append(body).Where(way => way.Kind != WayKind.Leaves).ToList();
        var through = ways.Count == 0 ? WayKind.Leaves : ways.All(way => way.Kind == ways[0].Kind) ? ways[0] : (Way)WayKind.CannotTell;

        var last = Follow(attempt.Finally, name, tests);
        return last.Kind == WayKind.StillWithout ? through : last;
    }

    private static bool Mentions(Stmt statement, string name) =>
        IrWalk.GivenBy(statement).Contains(name) || IrWalk.Expressions(statement).SelectMany(IrWalk.Names).Contains(name);

    /// <summary>Whether working an expression out always reads the name: not when it is past an and or an or, or in one arm of a choice.</summary>
    private static bool CertainlyReads(Expr expression, string name) => expression switch
    {
        Name { Identifier: var read } => read == name,
        Binary { Operator: BinaryOperator.And or BinaryOperator.Or } shortCircuit => CertainlyReads(shortCircuit.Left, name),
        Conditional choice => CertainlyReads(choice.Test, name),
        _ => IrWalk.Children(expression).Any(child => CertainlyReads(child, name)),
    };

    /// <summary>
    /// Names given a value by anything that comes before the try in the function - its parameters, the names it declares
    /// global, any assignment written above it. Generous on purpose: only a name given its value nowhere but the try is reported.
    /// </summary>
    private HashSet<string> GivenBefore(Try attempt)
    {
        var given = function.Parameters.Select(p => p.Name).Concat(function.OuterNames).ToHashSet(StringComparer.Ordinal);

        foreach (var statement in IrWalk.Statements(function.Body))
        {
            if (ReferenceEquals(statement, attempt)) break;
            given.UnionWith(IrWalk.GivenBy(statement));
            if (statement is Try { Handlers: var handlers }) foreach (var handler in handlers) if (handler.Variable is { } caught) given.Add(caught);
        }

        return given;
    }

    private void Report(string rule, SourceSpan span, string message, Confidence confidence)
    {
        if (rule == UnassignedRule && !_reported.Add(span)) return;
        report(new AnalysisFinding(rule, span, message, Severity.Warning, confidence, FindingKind.Logic, AbstractChecks.FoundBy));
    }
}
