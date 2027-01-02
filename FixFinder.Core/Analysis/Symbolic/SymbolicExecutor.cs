using System.Collections.Immutable;
using FixFinder.Core.Analysis.Abstract;
using FixFinder.Core.Analysis.Checks;
using FixFinder.Core.Analysis.Flow;
using FixFinder.Core.Analysis.Ir;
using FixFinder.Core.Analysis.Solver;

namespace FixFinder.Core.Analysis.Symbolic;

/// <summary>
/// Follows a function one path at a time with symbols for what is not known, asking the solver at every branch which
/// ways are possible and at every division, index, dereference and pop whether it can fail - and, when it can, for the
/// inputs that make it. Budgets on paths, steps and loop turns keep it from exploding; a path cut short marks the report
/// incomplete, so nothing is ever concluded from a search that did not finish.
/// </summary>
public sealed partial class SymbolicExecutor
{
    private const int MostCases = 8;

    private static readonly ImmutableDictionary<Expr, bool> NoChoices = ImmutableDictionary.Create<Expr, bool>(ReferenceEqualityComparer.Instance);

    private readonly ControlFlowGraph _graph;
    private readonly SourceLanguage _language;
    private readonly IReadOnlySet<string> _locals;
    private readonly IReadOnlySet<string> _volatile;

    /// <summary>The function's C++ or C# references. Two names of one variable are not followed; a name for a part of something is, until that part is written to.</summary>
    private readonly References _references;

    /// <summary>The variables whose address a C or C++ function hands out, and what can change them.</summary>
    public HandedAddresses Addresses { get; init; } = HandedAddresses.None;
    private readonly IReadOnlyDictionary<string, IrType> _declared;
    private Dictionary<Expr, CountedLoop>? _counted;
    private readonly HashSet<string> _numeric;
    private readonly SymbolTable _symbols = new();
    private readonly ConstraintSolver _solver = new() { MostBranches = 60, MostPivots = 300 };
    private readonly Dictionary<string, SolverResult> _solved = [];
    private readonly SymbolicReport _report = new();
    private readonly List<Path> _pending = [];
    private readonly HashSet<string> _seen = [];
    private int _steps;
    private long _constraintsAsked;
    private readonly System.Diagnostics.Stopwatch _clock = new();

    public SymbolicExecutor(ControlFlowGraph graph, SourceLanguage language, IReadOnlySet<string> locals, IReadOnlySet<string> volatileNames,
        IReadOnlyDictionary<string, IrType> declared)
    {
        _graph = graph;
        _language = language;
        _locals = locals;
        _references = References.Of(graph.Function, language);
        _volatile = _references.Shared.Any() ? volatileNames.Concat(_references.Shared).ToHashSet(StringComparer.Ordinal) : volatileNames;
        _declared = declared;
        _numeric = NumericNames(graph.Function);
    }

    /// <summary>
    /// The classes and structs the program defines itself, which are its own objects whatever they are called - a Stack
    /// the program writes is not java.util.Stack.
    /// </summary>
    public IReadOnlySet<string> OwnTypes { get; init; } = new HashSet<string>();

    /// <summary>The cases of each of the program's enums whose values are always one of them, by the enum's name.</summary>
    public IReadOnlyDictionary<string, IReadOnlyList<string>> EnumCases { get; init; } = new Dictionary<string, IReadOnlyList<string>>();

    /// <summary>
    /// Variables the function does arithmetic with - subtracts, multiplies, divides, negates, counts a range to, indexes
    /// with. Where they are compared with each other they are compared as numbers, so x1 == x2 constrains x2 - x1.
    /// </summary>
    private static HashSet<string> NumericNames(IrFunction function)
    {
        var numeric = new HashSet<string>(StringComparer.Ordinal);

        void Visit(Expr expression)
        {
            switch (expression)
            {
                case Binary { Operator: BinaryOperator.Subtract or BinaryOperator.Multiply or BinaryOperator.Divide or BinaryOperator.FloorDivide
                    or BinaryOperator.Modulo or BinaryOperator.Power } arithmetic:
                    if (arithmetic.Left is Name { Identifier: var left }) numeric.Add(left);
                    if (arithmetic.Right is Name { Identifier: var right }) numeric.Add(right);
                    break;
                case Unary { Operator: UnaryOperator.Negate, Operand: Name { Identifier: var negated } }:
                    numeric.Add(negated);
                    break;
                case ElementAccess { Key: Name { Identifier: var index } }:
                    numeric.Add(index);
                    break;
                case Call { Callee: Name { Identifier: "range" } } range:
                    foreach (var argument in range.Arguments)
                        if (argument.Value is Name { Identifier: var bound }) numeric.Add(bound);
                    break;
            }

            foreach (var child in IrWalk.Children(expression)) Visit(child);
        }

        foreach (var expression in IrWalk.Statements(function.Body).SelectMany(IrWalk.Expressions)) Visit(expression);
        return numeric;
    }

    public int MostPaths { get; init; } = 256;

    public int MostSteps { get; init; } = 20_000;

    /// <summary>
    /// The most work following one function may do unless a smaller share is given: the constraints handed to the solver,
    /// counted in every question the search asks it and again in every branch the solver takes. It is counted, not timed,
    /// so how fast or busy the computer is does not decide what is found: 50,000 was about a quarter of a second's work on
    /// the computer it was set on, an AMD Ryzen 9 270.
    /// </summary>
    public const long MostWorkOfOneFunction = 50_000;

    /// <summary>The most work this search may do - <see cref="MostWorkOfOneFunction"/> unless given less. Past it the report is incomplete, like any other limit.</summary>
    public long MostWork { get; init; } = MostWorkOfOneFunction;

    /// <summary>
    /// How long one function may be followed whatever its work - only a guard, long enough that the paths, steps and work
    /// end a search first. A search it stops says so in <see cref="SymbolicReport.StoppedForTime"/>.
    /// </summary>
    public TimeSpan MostTime { get; init; } = TimeSpan.FromSeconds(10);

    /// <summary>The work done so far, counted as <see cref="MostWork"/> counts it.</summary>
    private long Work => _constraintsAsked + _solver.ConstraintsWorkedOn;

    /// <summary>The numbers a call to one of the program's own functions can give back, where its code or its type says - never below 0 from one declared to give a u64 - and whether one may be a fraction.</summary>
    public Func<Call, (Interval OneOf, bool MayBeAFraction)?>? GivesBackNumber { get; init; }

    /// <summary>Whether a call runs one of the program's own functions whose summary says it can return null.</summary>
    public Func<Call, bool>? MayReturnNull { get; init; }

    /// <summary>
    /// Whether a call certainly leaves the collection given as its argument at a place as it was - a call to one of the
    /// program's own functions that only looks at it - so its length is still the one the path knows.
    /// </summary>
    public Func<Call, int, bool>? LeavesArgumentAlone { get; init; }

    /// <summary>Whether to keep how every path ends, for comparing two versions of a function.</summary>
    public bool KeepEnds { get; init; }

    /// <summary>
    /// Whether to keep what a proof needs - see <see cref="SymbolicReport.Assertions"/>: each way to an assertion's failure,
    /// with the inputs that take it or the question the solver ruled it out with, and each sum that may pass its type's
    /// limits or number that is not worked out exactly on the way there. Off for the ordinary checks, which change nothing
    /// they did before.
    /// </summary>
    public bool KeepsProofs { get; init; }

    /// <summary>
    /// How code is quoted in what a proof says - from the program's own text where it can be, so a test reads as the
    /// program writes it (None, and, not) rather than as the IR does; the IR written back when nothing is given.
    /// </summary>
    public Func<Expr, string>? Quoted { get; init; }

    private string Quote(Expr expression) => Quoted?.Invoke(expression) ?? IrText.AsWritten(expression);

    private readonly Dictionary<string, LinearTerm> _applied = new(StringComparer.Ordinal);

    /// <summary>How many times round a loop is followed when its bound is not known.</summary>
    public int Unrolls { get; init; } = 4;

    /// <summary>The most turns of a loop with a known, fixed bound that are followed exactly.</summary>
    public int MostCountedUnrolls { get; init; } = 64;

    private bool IsPython => _language == SourceLanguage.Python;

    private sealed class Path
    {
        public ImmutableDictionary<string, SymbolicValue> Store = ImmutableDictionary<string, SymbolicValue>.Empty;
        public ImmutableList<Constraint> Constraints = [];
        public ImmutableList<Constraint> Decisions = [];
        public ImmutableDictionary<string, int> Taken = ImmutableDictionary<string, int>.Empty;
        public ImmutableDictionary<int, int> Visits = ImmutableDictionary<int, int>.Empty;
        public ImmutableDictionary<int, int> Limits = ImmutableDictionary<int, int>.Empty;
        public ImmutableDictionary<Expr, bool> Choices = NoChoices;

        /// <summary>
        /// The symbols the run of this instruction that met an undecided test made, in order: run again with the test
        /// decided, the instruction is given the same ones back, so the choice is about what the run goes on to use.
        /// </summary>
        public ImmutableList<int> SymbolsMadeBefore = [];
        public ImmutableList<string> Facts = [];
        public ImmutableList<string> NullParameters = [];
        public ImmutableList<string> NotNullParameters = [];
        public ImmutableList<SymbolicValue> Printed = [];

        /// <summary>The variables given a new value on the path - a parameter among them no longer holds what was passed.</summary>
        public ImmutableHashSet<string> Reassigned = [];

        /// <summary>
        /// For each variable holding the same collection as others - b after b = a - those others. A change made through
        /// one is a change to all of them. Always symmetric.
        /// </summary>
        public ImmutableDictionary<string, ImmutableHashSet<string>> Aliases = ImmutableDictionary.Create<string, ImmutableHashSet<string>>(StringComparer.Ordinal);

        /// <summary>How many times each line has been read from on the path, so each read has its own symbol.</summary>
        public ImmutableDictionary<(SymbolOrigin, int), int> Reads = ImmutableDictionary<(SymbolOrigin, int), int>.Empty;

        /// <summary>The number each typed text was read as, so reading the same text twice gives the same number.</summary>
        public ImmutableDictionary<(int, bool), LinearTerm> Parsed = ImmutableDictionary<(int, bool), LinearTerm>.Empty;
        public ImmutableDictionary<string, LinearTerm> Truths = ImmutableDictionary<string, LinearTerm>.Empty;

        /// <summary>The variables of no known type that other code has had since they were given their value, so that how much each holds is anybody's guess.</summary>
        public ImmutableHashSet<string> HadByOthers = ImmutableHashSet.Create<string>(StringComparer.Ordinal);

        /// <summary>Whether what a variable holds is of each type a test on the path asked of it, by the type as the program writes it.</summary>
        public ImmutableDictionary<(string Variable, string Type), LinearTerm> OfTypes = ImmutableDictionary<(string Variable, string Type), LinearTerm>.Empty;

        /// <summary>The answers the path took to questions that are not followed, by what each asks.</summary>
        public ImmutableDictionary<string, KeptAnswer> Answers = ImmutableDictionary.Create<string, KeptAnswer>(StringComparer.Ordinal);

        /// <summary>The tests of Rust's the path went one way at without following them, each by what it asks, and what the first was asked of.</summary>
        public ImmutableDictionary<string, LinearTerm> Asked = ImmutableDictionary<string, LinearTerm>.Empty;
        public string? AskedOf;
        public bool Approximated;

        /// <summary>Whether the path went past a call that may not come back, where another way did not: a failure on it may never be reached.</summary>
        public bool MayHaveEnded;

        /// <summary>
        /// When proofs are kept: each whole-number sum, difference and product the path worked out in a language whose numbers
        /// have limits, with those limits - Axiom's numbers are exact, so a way on which one can pass them is not modelled.
        /// </summary>
        public ImmutableList<LimitedSum> Sums = [];

        /// <summary>
        /// When proofs are kept: what the path worked with that Axiom's exact numbers do not model - a double, a float, true
        /// division in Python - said as "`rate` is a double". Null while it has had none.
        /// </summary>
        public string? Inexact;

        /// <summary>
        /// When proofs are kept: the first test on the path that Axiom could not turn into constraints, so that it went both
        /// ways with nothing to tell them apart - inputs found for a failure on such a path may not take it. Null while none.
        /// </summary>
        public string? UnfollowedTest;

        /// <summary>Whether the path went some way at a loop that could have gone either way - through it a set number of times.</summary>
        public bool ThroughLoop;

        /// <summary>
        /// Whether the path depends on what code FixFinder cannot see returned - two such values can be tied together in
        /// ways no path shows, so a failure on the path is not certain to be reachable.
        /// </summary>
        public bool OutsideDecided;

        /// <summary>
        /// The ways the path went at tests of an item of the function's own list whose value is not followed - done[i]
        /// once done was written to - each with whether the item was true. Nothing ties them to the rest of the path, so a
        /// failure on it happens only if the items really are that way, which may be never.
        /// </summary>
        public ImmutableList<UnfollowedItem> Unfollowed = [];

        /// <summary>How many times the path has gone round a loop again, whichever loop it was.</summary>
        public int Turns;

        public int Block;
        public int Instruction;

        public Path Copy() => (Path)MemberwiseClone();
    }

    /// <summary>An expression whose value depends on a condition the path has not settled yet.</summary>
    private sealed class ChoiceNeeded(Expr at, Condition condition, Expr? test = null) : Exception
    {
        public Expr At { get; } = at;
        public Condition Condition { get; } = condition;

        /// <summary>What was tested, when it is a part of <see cref="At"/>: the left side of an and or an or.</summary>
        public Expr? Test { get; } = test;
    }

    /// <summary>The path certainly fails here, so nothing after it runs.</summary>
    private sealed class PathEnded : Exception;

    public SymbolicReport Explore()
    {
        _clock.Start();
        _pending.AddRange(Starts());

        while (_pending.Count > 0)
        {
            if (_report.Paths >= MostPaths || _steps >= MostSteps || Work >= MostWork || OutOfTime())
            {
                _report.Complete = false;
                break;
            }

            _report.Paths++;
            Run(NextToFollow());
        }

        _report.Symbols = _symbols;
        _report.Work = Work;
        return _report;
    }

    /// <summary>
    /// The last way put aside, so that one way is followed to its end before the next is begun - until half of what the search may do
    /// is done. From then on it is the one that has gone round loops the fewest times: the many ways round one loop, all with the same
    /// answer before it, do not use up what the other answer needed.
    /// </summary>
    private Path NextToFollow()
    {
        var at = _pending.Count - 1;
        if (_report.Paths > MostPaths / 2 || _steps > MostSteps / 2 || Work > MostWork / 2)
            for (var earlier = at - 1; earlier >= 0; earlier--)
                if (_pending[earlier].Turns < _pending[at].Turns) at = earlier;

        var next = _pending[at];
        _pending.RemoveAt(at);
        return next;
    }

    /// <summary>Whether the time guard has run out - noted in the report, as the one limit the computer's speed decides.</summary>
    private bool OutOfTime()
    {
        if (_clock.Elapsed < MostTime) return false;
        _report.StoppedForTime = true;
        return true;
    }

    private void End(Path path, IReadOnlyList<Constraint> constraints, EndKind kind, SymbolicValue? value, string? detail, IReadOnlyList<Constraint>? failing = null)
    {
        if (!KeepEnds) return;

        _report.Ends.Add(new PathEnd(constraints, kind, value, detail, path.Printed, path.Approximated)
        {
            Decisions = failing is null ? path.Decisions : [.. path.Decisions, .. failing],
            Facts = path.Facts,
            NullParameters = path.NullParameters,
            NotNullParameters = path.NotNullParameters,
            OutsideDecided = path.OutsideDecided,
        });
    }

    private IEnumerable<Path> Starts()
    {
        var function = _graph.Function;
        List<Path> starts = [new Path()];

        for (var i = 0; i < function.Parameters.Count; i++)
        {
            var parameter = function.Parameters[i];

            if (i == 0 && IsPython && function.Owner is not null && !function.IsStatic)
            {
                foreach (var start in starts) Set(start, parameter.Name, new SymOther("self"));
                continue;
            }

            foreach (var start in starts) Set(start, parameter.Name, FromType(parameter.Type, Named(parameter.Name), SymbolOrigin.Parameter, start, parameter.Name));

            // Left out where it has None or null for its default, or given nothing where TypeScript's type, or PHP's, says it may be.
            var declaredMissing = (_language == SourceLanguage.JavaScript || IsPhp || IsKotlin || IsSwift) && parameter.Type.Nullable;
            if (declaredMissing || parameter.Default is Literal { Kind: LiteralKind.Null })
            {
                var nulls = starts.Select(start =>
                {
                    var none = start.Copy();
                    Set(none, parameter.Name, declaredMissing ? SymNull.Of(parameter.Type.NothingIs) : SymNull.Value);
                    none.Facts = none.Facts.Add($"{Named(parameter.Name)} is {(declaredMissing ? Failures.Nothing(_language, parameter.Type.NothingIs) : NullWord)}");
                    none.NullParameters = none.NullParameters.Add(parameter.Name);
                    return none;
                }).ToList();
                starts.AddRange(nulls);
            }
        }

        // What a Kotlin function added to a type inside a class is asked of is one of its parameters, by the same name.
        if (!IsPython && function.Owner is not null && !function.IsStatic && function.Parameters is not [{ Name: "this" }, ..])
            foreach (var start in starts) Set(start, "this", Failures.ReceiverCanBeNothing(_language) ? SymUnknown.Value : new SymOther("this"));

        return starts;
    }

    /// <summary>What the program's own language calls nothing - None, nil, NULL, nullptr or null - in the inputs a witness names.</summary>
    private string NullWord => Failures.Nothing(_language);

    private string TrueWord => Failures.True(_language);

    /// <summary>The function's parameters and variables declared as C or C++ pointers - their type ends in a star - worked out once.</summary>
    private IReadOnlySet<string> DeclaredPointers => _declaredPointers ??= _language is SourceLanguage.C or SourceLanguage.Cpp
        ? _graph.Function.Parameters.Where(parameter => parameter.Type.Name.EndsWith('*')).Select(parameter => parameter.Name)
            .Concat(IrWalk.Statements(_graph.Function.Body).OfType<Declare>().Where(declared => declared.Type.Name.EndsWith('*')).Select(declared => declared.Variable))
            .ToHashSet(StringComparer.Ordinal)
        : new HashSet<string>();

    private IReadOnlySet<string>? _declaredPointers;

    private string FalseWord => Failures.False(_language);

    private void Run(Path path)
    {
        while (true)
        {
            var block = _graph.Blocks[path.Block];

            if (path.Instruction == 0 && path.Choices.IsEmpty)
            {
                if (!_seen.Add(Fingerprint(path))) return;
                ForkToHandlers(path, block);
            }

            while (path.Instruction < block.Instructions.Count)
            {
                if (++_steps > MostSteps || Work >= MostWork || OutOfTime())
                {
                    _report.Complete = false;
                    return;
                }

                var work = path.Copy();
                _beforeStep = path;
                _symbols.StartRun(path.SymbolsMadeBefore);
                try
                {
                    Execute(block.Instructions[path.Instruction], work);
                }
                catch (ChoiceNeeded choice)
                {
                    Fork(path, choice, work);
                    return;
                }
                catch (PathEnded)
                {
                    return;
                }

                path = work;
                path.Instruction++;
                FinishRun(path);
            }

            var next = path.Copy();
            _beforeStep = path;
            _symbols.StartRun(path.SymbolsMadeBefore);
            try
            {
                switch (block.Terminator)
                {
                    case Jump jump:
                        if (!Enter(next, block.Id, jump.Target)) return;
                        FinishRun(next);
                        path = next;
                        continue;

                    case Branch branch:
                        Take(next, block, branch);
                        return;

                    case Leave leave:
                        var value = leave.Value is { } returned ? Evaluate(returned, next) : null;
                        End(next, next.Constraints, EndKind.Returns, value, null);
                        return;

                    case Raise raise:
                        if (raise.Exception is { } thrown) Evaluate(thrown, next);
                        if (KeepsProofs && raise.Exception is Opaque { What: "AssertionError" }) AssertionFailed(next, raise.Span);
                        if (block.ExceptionTargets.Count == 0)
                            End(next, next.Constraints, EndKind.Raises, null, raise.Exception switch
                            {
                                NewObject made => made.Type.Name,
                                Call { CalleeName: { } name } => name,
                                Opaque { What: "AssertionError" } => "AssertionError",
                                _ => "an error",
                            });
                        foreach (var handler in block.ExceptionTargets)
                        {
                            var caught = next.Copy();
                            FinishRun(caught);
                            if (Enter(caught, block.Id, handler)) _pending.Add(caught);
                        }
                        return;

                    default:
                        return;
                }
            }
            catch (ChoiceNeeded choice)
            {
                Fork(path, choice, next);
                return;
            }
            catch (PathEnded)
            {
                return;
            }
        }
    }

    /// <summary>
    /// Runs the instruction again once for each way the condition can go, remembering the choice. The run that met the
    /// test may have made symbols on the way - the length of a list it measured for the first time - and the condition
    /// can be about them: the run again is given the same symbols back, and what the run that made them knew of them -
    /// that a length is never below 0 - holds from the start, so a way the condition can go only with a negative length
    /// is never taken.
    /// </summary>
    private void Fork(Path path, ChoiceNeeded choice, Path attempt)
    {
        var item = Unfollowed(choice.Test ?? choice.At, choice.Condition, path);
        if (KeepsProofs && Undecides(choice.Condition)) path.UnfollowedTest ??= Quote(choice.Test ?? choice.At);

        var madeByAttempt = _symbols.GivenThisRun;
        var madeIds = madeByAttempt.ToHashSet();
        var knownOfMade = attempt.Constraints
            .Where(constraint => constraint.Term.Symbols.Any(madeIds.Contains) && !path.Constraints.Contains(constraint))
            .ToList();

        foreach (var holds in new[] { false, true })
        {
            var condition = holds ? choice.Condition : choice.Condition.Not();
            var cases = condition.Cases(MostCases);

            foreach (var @case in cases ?? [[]])
            {
                var forked = path.Copy();
                forked.Choices = forked.Choices.SetItem(choice.At, holds);
                forked.SymbolsMadeBefore = [.. madeByAttempt];
                forked.Constraints = forked.Constraints.AddRange(knownOfMade);
                if (item is { } went) forked.Unfollowed = forked.Unfollowed.Add(went.Taken(holds));
                if (cases is null) forked.Approximated = true;
                if (Constrain(forked, @case, decided: true)) _pending.Add(forked);
            }
        }
    }

    /// <summary>
    /// An instruction has run to its end: its choices are done with, nothing is left to give again, and what the runs
    /// again repeated of what the first run knew - a length never below 0 - is kept once.
    /// </summary>
    private static void FinishRun(Path path)
    {
        path.Choices = NoChoices;
        if (path.SymbolsMadeBefore.IsEmpty) return;

        path.SymbolsMadeBefore = [];
        path.Constraints = ImmutableList.CreateRange(path.Constraints.Distinct());
    }

    /// <summary>
    /// The item a test asks about - done[i], or not done[i] - when the test is decided by nothing the path knows and the
    /// item is one of the function's own list's, whose value is not followed once the list is written to. A parameter's
    /// item is not one: what is passed in can be anything, so a way that depends on it is a way an input takes.
    /// </summary>
    private UnfollowedItem? Unfollowed(Expr test, Condition condition, Path path)
    {
        if (condition is not Undecided) return null;

        var whenTestHolds = true;
        while (test is Unary { Operator: UnaryOperator.Not, Operand: var inner })
        {
            test = inner;
            whenTestHolds = !whenTestHolds;
        }

        return test is ElementAccess { Target: var list } && VariableOf(list) is { } name && IsOwn(name) && InputName(name, path) is null
            ? new UnfollowedItem(test, whenTestHolds)
            : null;
    }

    /// <summary>An exception anywhere in a guarded block reaches its handlers with whatever the block had assigned so far.</summary>
    private void ForkToHandlers(Path path, BasicBlock block)
    {
        if (block.ExceptionTargets.Count == 0 || block.Instructions.Count == 0) return;

        var assigned = block.Instructions.SelectMany(AssignedBy).ToHashSet(StringComparer.Ordinal);

        foreach (var handler in block.ExceptionTargets)
        {
            var escaped = path.Copy();
            Drop(escaped, assigned);
            escaped.Approximated = true;
            if (Enter(escaped, block.Id, handler)) _pending.Add(escaped);
        }
    }

    private static IEnumerable<string> Assigned(Expr expression) =>
        expression is AssignValue assigned
            ? [.. IrWalk.Names(assigned.Target), .. Assigned(assigned.Value)]
            : IrWalk.Children(expression).SelectMany(Assigned);

    /// <summary>
    /// Moves to a block. Arriving at a loop head from before the loop starts its count afresh; arriving round the back
    /// edge counts one more turn, and a path past the loop's limit stops there - leaving the report incomplete.
    /// </summary>
    private bool Enter(Path path, int from, int target)
    {
        var head = _graph.Blocks[target];

        if (head.IsLoopHead)
        {
            if (from < target)
            {
                path.Visits = path.Visits.SetItem(target, 0);
                if (head.Terminator is Branch { Condition: MoreItems { Items: Name { Identifier: var items } } }) path.Taken = path.Taken.Remove(items);
                path.Limits = path.Limits.SetItem(target, LimitFor(head, path));
            }
            else
            {
                var turns = path.Visits.GetValueOrDefault(target) + 1;
                if (turns > path.Limits.GetValueOrDefault(target, Unrolls))
                {
                    _report.Complete = false;
                    return false;
                }

                path.Visits = path.Visits.SetItem(target, turns);
                path.Turns++;
            }
        }

        if (head.IsGotoTarget)
        {
            var arrivals = path.Visits.GetValueOrDefault(target) + 1;
            if (arrivals > Unrolls)
            {
                _report.Complete = false;
                return false;
            }

            path.Visits = path.Visits.SetItem(target, arrivals);
            if (arrivals > 1) path.Turns++;
        }

        path.Block = target;
        path.Instruction = 0;
        return true;
    }

    /// <summary>
    /// Automatic loop bound detection: a for-each over something of known length, or a counted loop whose counter and
    /// limit are known on entry, is followed for exactly as many turns as it takes.
    /// </summary>
    private int LimitFor(BasicBlock head, Path path)
    {
        Rational? turns = null;
        var probe = path.Copy();

        try
        {
            switch (head.Terminator)
            {
                case Branch { Condition: MoreItems more }:
                    turns = Evaluate(more.Items, probe) switch
                    {
                        SymSequence { Length.IsConstant: true } sequence => sequence.Length.Constant,
                        SymText { Length.IsConstant: true } text => text.Length.Constant,
                        SymRange { Start.IsConstant: true, Stop.IsConstant: true } range => Count(range.Start.Constant, range.Stop.Constant, range.Step),
                        _ => null,
                    };
                    break;

                case Branch { Condition: var condition } when (_counted ??= LoopBounds.Counted(_graph.Function, Addresses)).TryGetValue(condition, out var loop):
                    if (Read(loop.Counter, probe) is SymNumber { Term.IsConstant: true } counter && Evaluate(loop.Limit, probe) is SymNumber { Term.IsConstant: true } limit)
                        turns = Turns(counter.Term.Constant, limit.Term.Constant, loop);
                    break;
            }
        }
        catch (Exception ex) when (ex is ChoiceNeeded or PathEnded)
        {
            turns = null;
        }

        return turns is { } known && known <= MostCountedUnrolls ? (int)known.Numerator + 1 : Unrolls;
    }

    private static Rational Count(Rational start, Rational stop, Rational step) =>
        step.Sign > 0 ? Max((stop - start) / step) : step.Sign < 0 ? Max((start - stop) / -step) : Rational.Zero;

    private static Rational Max(Rational turns) => turns.Sign <= 0 ? Rational.Zero : turns.Ceiling();

    private static Rational? Turns(Rational counter, Rational limit, CountedLoop loop) => loop.Comparison switch
    {
        BinaryOperator.Less when loop.Step.Sign > 0 => Max((limit - counter) / loop.Step),
        BinaryOperator.LessOrEqual when loop.Step.Sign > 0 => Max((limit - counter + loop.Step) / loop.Step),
        BinaryOperator.Greater when loop.Step.Sign < 0 => Max((counter - limit) / -loop.Step),
        BinaryOperator.GreaterOrEqual when loop.Step.Sign < 0 => Max((counter - limit - loop.Step) / -loop.Step),
        BinaryOperator.NotEqual when ((limit - counter) / loop.Step) is { IsInteger: true, Sign: >= 0 } exact => exact,
        _ => null,
    };

    private void Take(Path path, BasicBlock block, Branch branch)
    {
        if (branch.Condition is MoreItems more)
        {
            TakeItems(path, block, branch, more);
            return;
        }

        var condition = Truth(branch.Condition, path);
        var item = Unfollowed(branch.Condition, condition, path);
        if (KeepsProofs && Undecides(condition)) path.UnfollowedTest ??= Quote(branch.Condition);
        Follow(path, block.Id, branch.WhenFalse, condition.Not(), item?.Taken(false));
        Follow(path, block.Id, branch.WhenTrue, condition, item?.Taken(true));
    }

    private void Follow(Path path, int from, int target, Condition condition, UnfollowedItem? unfollowed = null)
    {
        var cases = condition.Cases(MostCases);
        var loopDecides = _graph.Blocks[from].IsLoopHead && condition is not Known;
        var assertion = KeepsProofs ? AssertionFailingAt(target) : null;
        if (assertion is not null && cases is { Count: 0 }) RuledOut(assertion, path, [], byTheCodeAlone: true);

        foreach (var @case in cases ?? [[]])
        {
            var next = path.Copy();
            FinishRun(next);
            if (unfollowed is not null) next.Unfollowed = next.Unfollowed.Add(unfollowed);
            if (cases is null) next.Approximated = true;
            if (loopDecides) next.ThroughLoop = true;
            if (!Constrain(next, @case, decided: true))
            {
                if (assertion is not null) RuledOut(assertion, path, @case, byTheCodeAlone: @case.Any(c => c.Constant == false));
                continue;
            }

            if (Enter(next, from, target)) _pending.Add(next);
        }
    }

    private void TakeItems(Path path, BasicBlock block, Branch branch, MoreItems more)
    {
        Record(more.Span);
        var name = more.Items is Name { Identifier: var held } ? held : null;
        var items = Evaluate(more.Items, path);

        if (items is SymUnknown && name is not null) items = AsSequence(more.Items, path);

        if (!IsPowerShell && !IsPhp && !IsBash) Dereferenced(more.Span, path, more.Items, items);

        var position = name is null ? 0 : path.Taken.GetValueOrDefault(name);
        var another = IsPowerShell ? HasAnother(items, position) : IsPhp ? PhpHasAnother(more, items, position, path) : items switch
        {
            SymSequence sequence => Condition.Of(Constraint.AtLeast(sequence.Length, position + 1)),
            SymText text => Condition.Of(Constraint.AtLeast(text.Length, position + 1)),
            SymRange { Step.Sign: > 0 } range => Condition.Of(Constraint.Below(range.Start + LinearTerm.Of(range.Step * position), range.Stop)),
            SymRange { Step.Sign: < 0 } range => Condition.Of(Constraint.Above(range.Start + LinearTerm.Of(range.Step * position), range.Stop)),
            _ => Condition.Either,
        };

        var onward = path.Copy();
        if (name is not null) onward.Taken = onward.Taken.SetItem(name, position + 1);

        Follow(path, block.Id, branch.WhenFalse, another.Not());
        Follow(onward, block.Id, branch.WhenTrue, another);
    }

    private void Execute(Instruction instruction, Path path)
    {
        switch (instruction)
        {
            case AssignInstruction assign:
                var value = Evaluate(assign.Value, path);
                Assign(assign.Target, value, path, assign.Value);
                break;

            case EvaluateInstruction evaluate:
                _answerNotKept = evaluate.Value;
                Evaluate(evaluate.Value, path);
                _answerNotKept = null;
                break;

            case DeclareInstruction declare:
                Unalias(path, declare.Variable);
                Set(path, declare.Variable, SymUnknown.Value);
                path.Reassigned = path.Reassigned.Add(declare.Variable);
                break;

            case ForgetInstruction forget:
                foreach (var part in forget.Parts) Evaluate(part, path);

                // Where the call does come back, what the path has found out still holds.
                if (forget.MayBeTheEnd && !KeepsProofs) path.MayHaveEnded = true;
                else Drop(path, forget.Names);
                path.Approximated = true;
                break;

            case ReleaseInstruction:
                ForgetOutside(path);
                break;
        }
    }

    /// <summary>
    /// Adds constraints to a path and keeps it only if they can still all hold. A decision - which way a branch went -
    /// is also remembered as part of how the path got where it is, for describing a witness.
    /// </summary>
    private bool Constrain(Path path, IReadOnlyList<Constraint> constraints, bool decided = false)
    {
        var added = constraints.Where(c => c.Constant != true).ToList();
        if (added.Count == 0) return true;
        if (added.Any(c => c.Constant == false)) return false;

        path.Constraints = path.Constraints.AddRange(added);
        if (decided)
        {
            path.Decisions = path.Decisions.AddRange(added);
            if (added.SelectMany(c => c.Term.Symbols).Any(id => _symbols[id].Origin is SymbolOrigin.Outside or SymbolOrigin.Approximation))
                path.OutsideDecided = true;
        }
        return !Solve(path.Constraints).IsUnsatisfiable;
    }

    private SolverResult Solve(IReadOnlyList<Constraint> constraints)
    {
        if (constraints.Count == 0) return new SolverResult(Verdict.Satisfiable, new Dictionary<int, Rational>());

        _constraintsAsked += constraints.Count;
        var key = string.Join(" & ", constraints.Select(c => c.ToString()).Order(StringComparer.Ordinal));
        if (!_solved.TryGetValue(key, out var result))
        {
            result = _solver.Check(constraints, _symbols.IsWhole);
            _solved[key] = result;
        }

        return result;
    }

    private string Fingerprint(Path path) =>
        $"{path.Block}|{string.Join(";", path.Store.OrderBy(p => p.Key, StringComparer.Ordinal).Select(p => $"{p.Key}={Render(p.Value)}"))}" +
        $"|{string.Join("&", path.Constraints.Select(c => c.ToString()).Order(StringComparer.Ordinal))}" +
        $"|{string.Join(",", path.Taken.OrderBy(p => p.Key, StringComparer.Ordinal))}|{string.Join(",", path.Visits.OrderBy(p => p.Key))}" +
        $"|{string.Join(",", path.Limits.OrderBy(p => p.Key))}|{string.Join(",", path.Facts)}|{path.Approximated}|{path.MayHaveEnded}|{path.Unfollowed.IsEmpty}" +
        $"|{string.Join(",", path.Truths.OrderBy(p => p.Key, StringComparer.Ordinal).Select(p => $"{p.Key}={p.Value}"))}" +
        (path.OfTypes.IsEmpty ? "" : $"|{string.Join(",", path.OfTypes.Select(p => $"{p.Key.Variable} {p.Key.Type}={p.Value}").Order(StringComparer.Ordinal))}") +
        (path.Answers.IsEmpty ? "" : $"|{string.Join(",", path.Answers.Select(p => $"{p.Key}={p.Value.Answer}").Order(StringComparer.Ordinal))}") +
        (path.HadByOthers.IsEmpty ? "" : $"|{string.Join(",", path.HadByOthers.Order(StringComparer.Ordinal))}") +
        $"|{string.Join(",", path.Asked.OrderBy(p => p.Key, StringComparer.Ordinal).Select(p => $"{p.Key}={p.Value}"))}";

    private static string Render(SymbolicValue value) => value switch
    {
        SymNumber number => $"N({number.Term},{number.Whole}{(number.CouldBeWhole ? "?" : "")})",
        SymText text => $"T({text.Length},{text.Known},{text.TypedAt}{(text.TrimmedFrom is { } whole ? $",{whole}" : "")})",
        SymSequence sequence => $"S({sequence.Kind},{sequence.Length},[{string.Join(",", sequence.Items?.Select(Render) ?? [])}])",
        SymRange range => $"R({range.Start},{range.Stop},{range.Step})",
        _ => value.ToString(),
    };

    /// <summary>Notes that some path evaluated this expression.</summary>
    private void Record(SourceSpan span) => _report.Evaluated.Add(span);

    private Outcome OutcomeAt(string check, SourceSpan span, Expr? culprit)
    {
        if (!_report.Outcomes.TryGetValue((check, span), out var outcome))
        {
            outcome = new Outcome { Culprit = culprit };
            _report.Outcomes[(check, span)] = outcome;
        }

        return outcome;
    }

    /// <summary>
    /// Asks whether any of the failing cases can happen on this path, keeping the first trusted witness; and whether the
    /// path fails whatever its inputs are - true when the safe case cannot hold at all.
    /// </summary>
    private void Check(string check, SourceSpan span, Path path, Expr culprit, IReadOnlyList<IReadOnlyList<Constraint>> failing, IReadOnlyList<Constraint> safe,
        Expr? collection = null)
    {
        var outcome = OutcomeAt(check, span, culprit);
        var failed = false;

        if (collection is not null && VariableOf(collection) is { } held && outcome.SharedWith.Count == 0)
        {
            var sharing = (path.Aliases.GetValueOrDefault(held) ?? []).Where(other => !MadeNames.IsMade(other)).Order(StringComparer.Ordinal).ToList();
            if (sharing.Count > 0 && failing.Any(@case => Solve(path.Constraints.AddRange(@case)).IsSatisfiable))
            {
                outcome.Collection = held;
                outcome.SharedWith = sharing;
            }
        }

        foreach (var @case in failing)
        {
            var asked = path.Constraints.AddRange(@case);
            var result = Solve(asked);

            if (result.Verdict == Verdict.Unknown) outcome.Unsure = true;
            if (!result.IsSatisfiable) continue;

            if (path.MayHaveEnded) continue;

            failed = true;
            outcome.CanFail = true;
            End(path, asked, EndKind.Fails, null, $"{check}@{span.Line}", @case);
            if (!Trusted(path, asked)) continue;

            var typed = @case.SelectMany(c => c.Term.Symbols).ToList();
            if (typed.Count > 0 && typed.All(id => _symbols[id].Origin == SymbolOrigin.Input || _symbols[id].AtRandom) && !outcome.FromInput)
            {
                outcome.FromInput = true;
                outcome.Witness = Describe(result.Model!, path, @case);
            }

            outcome.Witness ??= Describe(result.Model!, path, @case);
        }

        if (failed && Settled(path) && Solve(path.Constraints.AddRange(safe)).IsUnsatisfiable) Fails(outcome, path);
    }

    /// <summary>A path that fails here whatever its inputs are: certainly, or once its items not followed are as it took them.</summary>
    private static void Fails(Outcome outcome, Path path)
    {
        if (path.Unfollowed.IsEmpty) outcome.Forced = true;
        else outcome.Unfollowed ??= path.Unfollowed;
    }

    /// <summary>A failure that happens on this path whatever its inputs: a null value used.</summary>
    private void Certain(string check, SourceSpan span, Path path, Expr culprit)
    {
        End(path, path.Constraints, EndKind.Fails, null, $"{check}@{span.Line}");
        SeenToFail(check, span, path, culprit);
        throw new PathEnded();
    }

    /// <summary>What goes wrong at a step on this path, whatever its values, whether or not the program goes on past it.</summary>
    private void SeenToFail(string check, SourceSpan span, Path path, Expr culprit)
    {
        var outcome = OutcomeAt(check, span, culprit);
        if (path.MayHaveEnded) return;

        outcome.CanFail = true;

        if (Trusted(path, path.Constraints) && Solve(path.Constraints) is { IsSatisfiable: true } result)
        {
            outcome.Witness ??= Describe(result.Model!, path, []);
            if (Settled(path)) Fails(outcome, path);
        }
    }

    /// <summary>
    /// A path whose failure can be reported on its own: decided only by parameters, what is typed, and the function's own
    /// values - not by loop turns or by what unseen code returned, which may be tied together in ways no path shows. Its
    /// failure is certain only if no way it went hangs on an item of the function's own list that is not followed.
    /// </summary>
    private bool Settled(Path path) => !path.ThroughLoop && !path.OutsideDecided && Trusted(path, path.Constraints);

    private bool Trusted(Path path, IEnumerable<Constraint> constraints) =>
        !path.Approximated && constraints.Where(c => !_ofTrimmedTexts.Contains(c)).SelectMany(c => c.Term.Symbols).All(id => _symbols[id].Origin != SymbolOrigin.Approximation);

    /// <summary>
    /// The witness in the program's own terms, naming only what matters: the symbols in the failing case and in the
    /// branch decisions that led here, and those tied to them by the path's constraints.
    /// </summary>
    /// <remarks>
    /// It is complete when its values are all the way turns on: no test on it was decided by what a call gave back or a
    /// value not a parameter, no item of a list it tested is left unfollowed, each fact of it is a parameter's being
    /// nothing, and each symbol that matters is a parameter's or what is typed - one value for each - or is worked out
    /// exactly from those.
    /// </remarks>
    private Witness Describe(IReadOnlyDictionary<int, Rational> model, Path path, IEnumerable<Constraint> failing)
    {
        var held = path.Constraints.AddRange(failing);

        // A number that may be a fraction is said as a whole one where that does as well: `place` is -1, not -0.5.
        if (model.Any(each => !_symbols[each.Key].IsWhole && !each.Value.IsInteger) && _solver.Check(held, _ => true) is { IsSatisfiable: true, Model: { } inWhole }) model = inWhole;

        // What unseen code gives back may be of a type with no numbers below 0, so one is given as the example only where no other will do.
        var belowZero = model.Where(each => each.Value.Sign < 0 && _symbols[each.Key].Origin == SymbolOrigin.Outside).Select(each => Constraint.AtLeast(LinearTerm.Symbol(each.Key), LinearTerm.Of(Rational.Zero))).ToList();
        if (belowZero.Count > 0 && Solve(held.AddRange(belowZero)) is { IsSatisfiable: true, Model: { } fromZeroUp }) model = fromZeroUp;

        var facts = new List<string>(path.Facts);
        var values = path.NullParameters.Select(name => new WitnessValue(name, null, WitnessKind.Nothing, Rational.Zero)).ToList();
        var relevant = failing.Concat(path.Decisions).SelectMany(c => c.Term.Symbols).ToHashSet();
        var complete = !path.OutsideDecided && path.Unfollowed.IsEmpty && path.Facts.Count == path.NullParameters.Count;

        for (var grew = true; grew;)
        {
            grew = false;
            foreach (var constraint in path.Constraints)
            {
                var symbols = constraint.Term.Symbols.ToList();
                if (symbols.Any(relevant.Contains) && !symbols.All(relevant.Contains))
                {
                    relevant.UnionWith(symbols);
                    grew = true;
                }
            }
        }

        var answeredYes = new List<AnswerWords>();
        var answeredNo = new List<AnswerWords>();
        var worth = new Dictionary<string, string>(StringComparer.Ordinal);
        var worthSeveral = new HashSet<string>(StringComparer.Ordinal);
        foreach (var id in relevant.Order())
        {
            var symbol = _symbols[id];
            var value = model.GetValueOrDefault(id, Rational.Zero);

            if (symbol is { Origin: SymbolOrigin.Flag, Answers: { } words })
            {
                (value.Sign <= 0 ? answeredNo : answeredYes).Add(words);
                continue;
            }

            var fact = symbol.Origin switch
            {
                SymbolOrigin.Parameter or SymbolOrigin.Outside or SymbolOrigin.Input => $"{symbol.Describes} is {value}",
                SymbolOrigin.Flag when symbol.TestsAPointer => $"{symbol.Describes} is {(value.IsZero ? NullWord : $"not {NullWord}")}",
                SymbolOrigin.Flag => $"{symbol.Describes} is {(value.IsZero ? FalseWord : TrueWord)}",
                SymbolOrigin.Length when value.IsZero => $"{symbol.Describes} is empty",
                SymbolOrigin.Length => $"{symbol.Describes} has {value} {(value == Rational.One ? "item" : "items")}",
                SymbolOrigin.TextLength when value.IsZero => $"{symbol.Describes} is empty",
                SymbolOrigin.TextLength => $"{symbol.Describes} has {value} {(value == Rational.One ? "character" : "characters")}",
                _ => null,
            };

            // What a loop asked in one round it asks again in the next, of a variable that holds another value by then: `name` is nothing
            // because of its last value, and saying what one round's was would explain nothing.
            if (fact is not null && symbol.TypedAt is null && !worth.TryAdd($"{symbol.Describes}/{symbol.Origin}", fact) && worth[$"{symbol.Describes}/{symbol.Origin}"] != fact) worthSeveral.Add(symbol.Describes);
            if (fact is not null && !facts.Any(known => known.StartsWith(symbol.Describes + " ", StringComparison.Ordinal))) facts.Add(fact);

            var kind = symbol.Origin switch
            {
                SymbolOrigin.Length => WitnessKind.Items,
                SymbolOrigin.TextLength => WitnessKind.Characters,
                // A pointer that must be NULL is an input a run can be given, as a parameter that must be null is; one that
                // must point at something says nothing of what.
                SymbolOrigin.Flag when symbol.TestsAPointer => value.IsZero ? WitnessKind.Nothing : (WitnessKind?)null,
                SymbolOrigin.Flag => WitnessKind.Truth,
                SymbolOrigin.Parameter or SymbolOrigin.Input => symbol.IsWhole ? WitnessKind.WholeNumber : WitnessKind.Number,
                _ => (WitnessKind?)null,
            };

            var given = kind is not null && (symbol.TypedAt is not null || symbol.Variable is { } variable && IsParameter(variable));
            var alreadyGiven = values.Any(v => v.Parameter == symbol.Variable && v.TypedAt == symbol.TypedAt);
            if (given && !alreadyGiven) values.Add(new WitnessValue(symbol.TypedAt is null ? symbol.Variable : null, symbol.TypedAt, kind!.Value, value));

            // A value worked out exactly from the others needs none of its own; anything else needs one, and only one.
            if (symbol.Origin != SymbolOrigin.Derived && (!given || alreadyGiven)) complete = false;
        }

        facts.RemoveAll(fact => worthSeveral.Any(several => fact.StartsWith(several + " ", StringComparison.Ordinal)));
        AnswerWordsIn(facts, OnlyGivenOne(answeredYes, answeredNo), OnlyGivenOne(answeredNo, answeredYes));
        complete &= answeredYes.All(answer => GivenAsText(answer, values, facts)) & answeredNo.All(answer => IsGivenAnotherText(answer, values));
        return new Witness(facts.Take(4).ToList(), values, complete);
    }

    /// <summary>The answers that were the same each time the question was asked on the way.</summary>
    private static List<AnswerWords> OnlyGivenOne(List<AnswerWords> answered, List<AnswerWords> theOtherWay) =>
        answered.Where(words => !theOtherWay.Any(other => other.WhenSo == words.WhenSo)).ToList();

    /// <summary>
    /// Has a run given the very text a parameter, or what is typed, is the same as on the way that fails, in place of any text of
    /// its length. False where the answer is about anything else, or a run cannot be given it.
    /// </summary>
    private static bool GivenAsText(AnswerWords answer, List<WitnessValue> values, List<string> facts)
    {
        if (answer.Text is not { } text || !WitnessValue.IsPlain(text) || answer.Parameter is null && answer.TypedAt is null) return false;

        var known = values.Where(value => IsOf(value, answer)).ToList();
        if (!known.All(value => value.Kind is WitnessKind.Characters or WitnessKind.Items && value.Value == text.Length)) return false;

        values.RemoveAll(known.Contains);
        values.Add(new WitnessValue(answer.Parameter, answer.Parameter is null ? answer.TypedAt : null, WitnessKind.Text, text.Length, text));
        if (answer.TypedAt is { } line) facts.RemoveAll(fact => fact.StartsWith($"the text typed at line {line} has ", StringComparison.Ordinal));
        return true;
    }

    /// <summary>Whether what a run is given is certainly not the text the answer says it is not: one of another length, or no text at all.</summary>
    private static bool IsGivenAnotherText(AnswerWords answer, List<WitnessValue> values) =>
        answer.Text is { } text && values.Find(value => IsOf(value, answer)) is { } given &&
        (given.Kind == WitnessKind.Text ? given.Text != text : given.Kind != WitnessKind.Characters || given.Value != text.Length);

    private static bool IsOf(WitnessValue value, AnswerWords answer) =>
        answer.Parameter is { } parameter ? value.Parameter == parameter : answer.TypedAt is { } line && value.TypedAt == line;
}
