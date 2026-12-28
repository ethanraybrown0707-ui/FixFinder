using FixFinder.Core.Analysis.Checks;
using FixFinder.Core.Analysis.Flow;
using FixFinder.Core.Analysis.Ir;

namespace FixFinder.Core.Analysis.Abstract;

/// <summary>
/// Which facts about a function's variables hold together on each way through it: that <c>result</c> is None only where
/// <c>keep_all</c> is false, so <c>if keep_all: result.append(item)</c> never uses a None.
/// </summary>
/// <remarks>
/// <see cref="Fixpoint"/> joins the ways that meet, so after an if it knows that each of two variables can be nothing and
/// no longer that they never are at once; <see cref="Symbolic.SymbolicExecutor"/> keeps ways apart, but has to stop
/// somewhere in a loop. This keeps every way apart and still ends, by keeping very little of each: of the variables the
/// function tests, whether each is nothing, there but false, or true, and the text or number written out it last was given
/// or found equal to. When there are more ways than <see cref="MostTogether"/> it gives up, and nothing is concluded.
/// </remarks>
public sealed class FactsTogether
{
    private const int MostTogether = 256;
    private const int MostSteps = 20_000;
    private const int MostNames = 24;

    /// <summary>What a variable can be: any of those set.</summary>
    [Flags]
    private enum Kinds : byte
    {
        Impossible = 0,
        Nothing = 1,
        False = 2,
        True = 4,

        /// <summary>Nothing says it can be nothing, but it was not made here, so a test for nothing may still find it so.</summary>
        NothingUnseen = 8,

        Something = False | True,
        Any = Nothing | Something | NothingUnseen,
    }

    private readonly record struct Fact(Kinds Kinds, Literal? Written = null)
    {
        public bool Equals(Fact other) => Kinds == other.Kinds && Equals(Written?.Value, other.Written?.Value) && Written?.Kind == other.Written?.Kind;

        public override int GetHashCode() => HashCode.Combine(Kinds, Written?.Value);
    }

    /// <summary>The facts on one way: a fact for each name followed, in the order <see cref="_names"/> has them.</summary>
    private sealed class Way(Fact[] facts) : IEquatable<Way>
    {
        public Fact this[int at] => facts[at];

        public Way With(int at, Fact fact)
        {
            if (facts[at].Equals(fact)) return this;
            var changed = (Fact[])facts.Clone();
            changed[at] = fact;
            return new Way(changed);
        }

        public bool Equals(Way? other) => other is not null && facts.AsSpan().SequenceEqual(other.Facts);

        private ReadOnlySpan<Fact> Facts => facts;

        public override bool Equals(object? other) => Equals(other as Way);

        public override int GetHashCode() => facts.Aggregate(17, (hash, fact) => HashCode.Combine(hash, fact));
    }

    private readonly ControlFlowGraph _graph;
    private readonly Fixpoint _fixpoint;
    private readonly Evaluator _evaluator;
    private readonly List<string> _names;
    private readonly Dictionary<int, HashSet<Way>>? _entry;

    private bool IsPython => _evaluator.Language == SourceLanguage.Python;

    private FactsTogether(ControlFlowGraph graph, Fixpoint fixpoint, Evaluator evaluator, List<string> names)
    {
        _graph = graph;
        _fixpoint = fixpoint;
        _evaluator = evaluator;
        _names = names;
        _entry = Followed();
    }

    /// <summary>The facts that can bear on whether a variable is nothing: its own, and those of the variables the function tests.</summary>
    public static FactsTogether About(string name, ControlFlowGraph graph, Fixpoint fixpoint, Evaluator evaluator)
    {
        bool OwnToTheFunction(string tested) => !evaluator.Volatile.Contains(tested) && !evaluator.Addresses.Variables.Contains(tested) &&
                                                evaluator.References.Same(tested).Count == 0 && evaluator.References.Maybe(tested).Count == 0 &&
                                                (evaluator.Locals?.Contains(tested) ?? true);

        var tested = graph.Blocks.Select(block => block.Terminator).OfType<Branch>().SelectMany(branch => IrWalk.Names(branch.Condition)).Where(OwnToTheFunction);
        var names = tested.Prepend(name).Distinct(StringComparer.Ordinal).ToList();
        return new FactsTogether(graph, fixpoint, evaluator, names.Count <= MostNames && OwnToTheFunction(name) ? names : []);
    }

    /// <summary>
    /// Whether some way to an instruction - or, past the last, to the block's end - leaves the variable nothing. True as
    /// well when the ways were too many to follow.
    /// </summary>
    public bool CanBeNothing(string name, int block, int instruction)
    {
        var at = _names.IndexOf(name);
        if (_entry is null || at < 0) return true;
        if (!_entry.TryGetValue(block, out var ways)) return false;

        var state = _fixpoint.EntryOf(block);
        IReadOnlyCollection<Way> here = ways;
        foreach (var before in _graph.Blocks[block].Instructions.Take(instruction))
        {
            here = After(here, before, state);
            state = _evaluator.Apply(state, before);
        }

        return here.Any(way => (way[at].Kinds & Kinds.Nothing) != 0);
    }

    private Dictionary<int, HashSet<Way>>? Followed()
    {
        if (_names.Count == 0) return null;

        var start = _fixpoint.EntryOf(_graph.Entry);
        var entry = new Dictionary<int, HashSet<Way>> { [_graph.Entry] = [new Way([.. _names.Select(name => FactOf(start[name]))])] };
        var pending = new Queue<(int Block, List<Way> Arriving)>([(_graph.Entry, [.. entry[_graph.Entry]])]);
        var steps = 0;

        while (pending.TryDequeue(out var at))
        {
            var block = _graph.Blocks[at.Block];
            var state = _fixpoint.EntryOf(at.Block);
            IReadOnlyCollection<Way> ways = at.Arriving;

            // An error can come from any instruction, so a handler can be reached with what held before each of them.
            var raised = new HashSet<Way>(ways);
            foreach (var instruction in block.Instructions)
            {
                if ((steps += ways.Count) > MostSteps) return null;
                ways = After(ways, instruction, state);
                state = _evaluator.Apply(state, instruction);
                if (block.ExceptionTargets.Count > 0) raised.UnionWith(ways);
            }

            foreach (var handler in block.ExceptionTargets) if (!Arrive(handler, raised)) return null;

            switch (block.Terminator)
            {
                case Jump jump:
                    if (!Arrive(jump.Target, ways)) return null;
                    break;
                case Branch branch:
                    if (!Arrive(branch.WhenTrue, ways.SelectMany(way => Where(way, branch.Condition, true)))) return null;
                    if (!Arrive(branch.WhenFalse, ways.SelectMany(way => Where(way, branch.Condition, false)))) return null;
                    break;
            }
        }

        return entry;

        bool Arrive(int block, IEnumerable<Way> ways)
        {
            if (!entry.TryGetValue(block, out var known)) entry[block] = known = [];
            var arriving = ways.Where(known.Add).ToList();
            if (arriving.Count > 0) pending.Enqueue((block, arriving));
            return known.Count <= MostTogether;
        }
    }

    /// <summary>What a value the evaluator worked out says of a variable given it.</summary>
    private Fact FactOf(AbstractValue value)
    {
        if (value.IsNull) return new Fact(Kinds.Nothing);

        var there = Evaluator.Truthy(value.WithoutNull() with { NullnessKnown = true }, _evaluator.Language) switch
        {
            true => Kinds.True,
            false => Kinds.False,
            null => Kinds.Something,
        };
        return new Fact(there | (value.MayBeNull ? Kinds.Nothing : value.NullnessKnown ? Kinds.Impossible : Kinds.NothingUnseen));
    }

    private Fact FactOf(Expr value, Way way, AbstractState state) => value switch
    {
        Name { Identifier: var copied } when _names.IndexOf(copied) is >= 0 and var from => way[from],
        Literal { Kind: not LiteralKind.Null } literal => FactOf(_evaluator.Evaluate(literal, state)) with { Written = literal },

        // A collection is true or false by what is in it, which a call can change.
        _ when _evaluator.Evaluate(value, state) is var worked => worked.IsNull || !worked.MayBe(ValueKind.List | ValueKind.Set | ValueKind.Dictionary)
            ? FactOf(worked)
            : new Fact(FactOf(worked).Kinds | Kinds.Something),
        _ => new Fact(Kinds.Any),
    };

    private IReadOnlyCollection<Way> After(IReadOnlyCollection<Way> ways, Instruction instruction, AbstractState state)
    {
        var after = new HashSet<Way>();
        foreach (var way in ways)
        {
            switch (instruction)
            {
                case AssignInstruction { Value: Conditional choice } assign when !HoldsAnAssignment(choice):
                    foreach (var chosen in Where(way, choice.Test, true)) after.Add(Given(chosen, assign.Target, choice.WhenTrue, _evaluator.Assume(state, choice.Test, true)));
                    foreach (var chosen in Where(way, choice.Test, false)) after.Add(Given(chosen, assign.Target, choice.WhenFalse, _evaluator.Assume(state, choice.Test, false)));
                    break;
                case AssignInstruction assign:
                    after.Add(Given(Changed(way, assign.Value, state), assign.Target, assign.Value, state));
                    break;
                case EvaluateInstruction evaluate:
                    after.Add(Changed(way, evaluate.Value, state));
                    break;
                case DeclareInstruction declare:
                    after.Add(Set(way, declare.Variable, FactOf(_evaluator.FromType(declare.Type))));
                    break;
                case ForgetInstruction forget:
                    after.Add(forget.Names.Aggregate(way, (forgetting, name) => Set(forgetting, name, new Fact(Kinds.Any))));
                    break;
                default:
                    after.Add(way);
                    break;
            }
        }

        return after;
    }

    private static bool HoldsAnAssignment(Expr expression) => IrWalk.Within(expression).Any(part => part is AssignValue or Call);

    private Way Set(Way way, string name, Fact fact) => _names.IndexOf(name) is >= 0 and var at ? way.With(at, fact) : way;

    private Way Given(Way way, Expr target, Expr value, AbstractState state)
    {
        switch (target)
        {
            case Name { Identifier: var name }:
                return _names.Contains(name) ? Set(way, name, FactOf(value, way, state)) : way;

            case CollectionLiteral unpacked when value is CollectionLiteral packed && packed.Items.Count == unpacked.Items.Count &&
                                                 !unpacked.Items.Concat(packed.Items).Any(item => item is Opaque { What: IrWalk.Unpacked }):
                var facts = packed.Items.Select(item => FactOf(item, way, state)).ToList();
                for (var at = 0; at < facts.Count; at++) if (unpacked.Items[at] is Name { Identifier: var given }) way = Set(way, given, facts[at]);
                return way;

            case CollectionLiteral or Opaque:
                return IrWalk.Bound(target).Aggregate(way, (giving, given) => Set(giving, given, new Fact(Kinds.Something | Kinds.NothingUnseen)));

            default:
                return way;
        }
    }

    /// <summary>What an expression changes as it is worked out: a variable it assigns, and whether a collection it calls a method on, or hands over, is empty.</summary>
    private Way Changed(Way way, Expr expression, AbstractState state)
    {
        foreach (var part in IrWalk.Within(expression))
        {
            switch (part)
            {
                case AssignValue { Target: Name { Identifier: var name }, Value: var value }:
                    way = Set(way, name, FactOf(value, way, state));
                    break;
                case Call call:
                    var handed = call.Arguments.Select(argument => argument.Value);
                    foreach (var held in call.Callee is Member { Target: var owner } ? handed.Append(owner) : handed)
                        if (held is Name { Identifier: var touched } && _names.IndexOf(touched) is >= 0 and var at && (way[at].Kinds & Kinds.Something) != 0)
                            way = way.With(at, new Fact(way[at].Kinds | Kinds.Something));
                    break;
            }
        }

        return way;
    }

    /// <summary>The facts where a test comes out as <paramref name="holds"/>: none when on this way it cannot.</summary>
    private IEnumerable<Way> Where(Way way, Expr condition, bool holds)
    {
        switch (condition)
        {
            case Unary { Operator: UnaryOperator.Not } negation:
                return Where(way, negation.Operand, !holds);

            case Binary { Operator: BinaryOperator.And or BinaryOperator.Or } both:
                var decidesAlone = both.Operator == BinaryOperator.Or;
                var afterBoth = Where(way, both.Left, !decidesAlone).SelectMany(left => Where(left, both.Right, holds));
                return holds == decidesAlone ? Where(way, both.Left, decidesAlone).Concat(afterBoth) : afterBoth;

            case AssignValue { Target: Name assigned, ValueBeforeAssigning: false }:
                return Where(Changed(way, condition, AbstractState.Start), assigned, holds);

            case Name { Identifier: var name } when _names.IndexOf(name) is >= 0 and var at:
                return Kept(way, at, holds ? Kinds.True : ~Kinds.True);

            case Binary { Operator: BinaryOperator.Equal or BinaryOperator.NotEqual or BinaryOperator.Is or BinaryOperator.IsNot } compare:
                var asksIfSame = compare.Operator is BinaryOperator.Equal or BinaryOperator.Is;
                return Compared(way, compare, same: holds == asksIfSame);

            // None is less than nothing and more than nothing: Python refuses to put it in order.
            case Binary { Operator: BinaryOperator.Less or BinaryOperator.LessOrEqual or BinaryOperator.Greater or BinaryOperator.GreaterOrEqual } ordered when IsPython:
                return new[] { ordered.Left, ordered.Right }.OfType<Name>().Aggregate((IEnumerable<Way>)[way], (ways, side) =>
                    _names.IndexOf(side.Identifier) is >= 0 and var sideAt ? ways.SelectMany(each => Kept(each, sideAt, Kinds.Something)) : ways);

            case Binary { Operator: BinaryOperator.In, Left: Name { Identifier: var sought }, Right: var collection } when holds && IsPython && !Failures.HoldsNothing(collection) &&
                                                                                                                       _names.IndexOf(sought) is >= 0 and var soughtAt:
                return Kept(way, soughtAt, Kinds.Something);

            case Call { Callee: Name { Identifier: var asked }, Arguments: [{ Value: Name { Identifier: var shown } }, ..] arguments }
                when holds && IsPython && Failures.RulesOutNothing(asked, arguments) && _names.IndexOf(shown) is >= 0 and var shownAt:
                return Kept(way, shownAt, Kinds.Something);

            case Literal { Value: bool always }:
                return always == holds ? [way] : [];

            default:
                return [Changed(way, condition, AbstractState.Start)];
        }
    }

    private static IEnumerable<Way> Kept(Way way, int at, Kinds kinds)
    {
        var kept = way[at].Kinds & kinds;
        return kept == Kinds.Impossible ? [] : [way.With(at, way[at] with { Kinds = kept })];
    }

    /// <summary>The facts where two values are the same, or are not.</summary>
    private IEnumerable<Way> Compared(Way way, Binary compare, bool same)
    {
        var (tested, other) = compare.Left is Name ? (compare.Left, compare.Right) : (compare.Right, compare.Left);
        if (tested is AssignValue { Target: Name given }) (way, tested) = (Changed(way, tested, AbstractState.Start), given);
        if (tested is not Name { Identifier: var name } || _names.IndexOf(name) is not (>= 0 and var at)) return [way];

        if (other is Literal { Kind: LiteralKind.Null })
        {
            if (!same) return Kept(way, at, Kinds.Something);
            if (compare.AskedInPassing && (way[at].Kinds & Kinds.Nothing) == 0) return [way];
            return (way[at].Kinds & (Kinds.Nothing | Kinds.NothingUnseen)) == 0 ? [] : [way.With(at, new Fact(Kinds.Nothing))];
        }

        if (other is not Literal { Value: not null } literal) return [way];

        // In C a pointer compared with 0 is a pointer tested for nothing.
        if (_evaluator.Language is SourceLanguage.C or SourceLanguage.Cpp && literal.Kind == LiteralKind.Integer) return [way];

        // Two different texts, or two different whole numbers, are never equal; one of each might be, to a class that says so.
        var knownSame = way[at].Written is { } written && written.Kind == literal.Kind ? Equals(written.Value, literal.Value) : (bool?)null;
        if (knownSame is { } known) return known == same ? [way] : [];
        if (!same) return [way];

        var truth = Evaluator.Truthy(_evaluator.Evaluate(literal, AbstractState.Start), _evaluator.Language) switch { true => Kinds.True, false => Kinds.False, null => Kinds.Something };
        return Kept(way, at, truth).Select(kept => kept.With(at, kept[at] with { Written = literal }));
    }
}
