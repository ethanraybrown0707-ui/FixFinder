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
/// <para>
/// Asked to, it follows the fields the function tests as well - list.head, *root - until something may have changed one. The
/// usual way to a list's last node is <c>if (list->head == NULL) { … return; } at = list->head; before = NULL; while (at != NULL)
/// { before = at; at = at->next; }</c>: the loop goes round at least once, so before is a node after it.
/// </para>
/// <para>
/// With the fields go the pairs the function asks to be the same. After <c>at = head</c> the two are, until either is given another
/// value - so <c>if (at == head) { … } else { before->next = at->next; }</c> never uses the before that is nothing until the loop has
/// moved at on.
/// </para>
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

        /// <summary>JavaScript's two nothings, where which it is is known: === and !== tell them apart.</summary>
        Null = 16,
        Undefined = 32,

        Something = False | True,
        Any = Nothing | Something | NothingUnseen,
        AnyNothing = Nothing | Null | Undefined,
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

    /// <summary>The fields followed, by where each stands among the names, with the names each is reached through.</summary>
    private readonly Dictionary<int, string[]> _fields;

    /// <summary>Two things the function asks to be the same, as they are written: at and head, at and this.head, at and *root.</summary>
    /// <param name="Names">The variables they are reached through, and what a constant is written with.</param>
    /// <param name="Fields">The fields.</param>
    /// <param name="CanChangeElsewhere">Whether other code can give either another value.</param>
    private sealed record Pair(string One, string Other, IReadOnlySet<string> Names, IReadOnlySet<string> Fields, bool CanChangeElsewhere)
    {
        public bool Asks(string left, string right) => One == left && Other == right || One == right && Other == left;
    }

    /// <summary>The pairs followed, by where each stands among the names: true where they are the same, false where they are not.</summary>
    private readonly Dictionary<int, Pair> _pairs;

    /// <summary>
    /// Kept beside the names: true until the way goes past a call that may not come back, where another way did not. The code after it may
    /// then never be reached with what the way holds.
    /// </summary>
    private const string StillGoingOn = "<still going on>";

    private bool FollowsMoreThanNames => _fields.Count > 0 || _pairs.Count > 0;

    /// <summary>
    /// Whether a call given a variable is given what is in it, so that a number or a text it holds is still there afterwards. In C++ and PHP the
    /// call can take the variable itself, and nothing where it is made shows it.
    /// </summary>
    private bool IsHandedACopy => _evaluator.Language is not (SourceLanguage.Cpp or SourceLanguage.Php or SourceLanguage.PowerShell or SourceLanguage.Bash);

    private bool IsPython => _evaluator.Language == SourceLanguage.Python;

    /// <summary>Whether taking a field of nothing, or an item, ends the way it is on. PHP and PowerShell say so and go on, and Kotlin's and Swift's compilers let no other code do it.</summary>
    private readonly bool _usingNothingStops;

    /// <summary>The variables followed only because one asked about is given them, whose own tests - of the one given them - say nothing of them.</summary>
    private readonly IReadOnlySet<int> _givenOnly;

    private FactsTogether(ControlFlowGraph graph, Fixpoint fixpoint, Evaluator evaluator, List<string> names, List<Pair> pairs, int givenOnlyFrom)
    {
        _givenOnly = Enumerable.Range(givenOnlyFrom, Math.Max(0, names.Count - givenOnlyFrom)).ToHashSet();
        _graph = graph;
        _fixpoint = fixpoint;
        _evaluator = evaluator;
        _pairs = pairs.Select((pair, at) => (Pair: pair, At: names.Count + at)).ToDictionary(each => each.At, each => each.Pair);
        _names = names.Count == 0 ? [] : [.. names, .. pairs.Select(pair => $"{pair.One} == {pair.Other}"), StillGoingOn];
        _usingNothingStops = evaluator.Language is not (SourceLanguage.Php or SourceLanguage.PowerShell or SourceLanguage.Bash or SourceLanguage.Rust or SourceLanguage.Kotlin or SourceLanguage.Swift);
        _fields = _names.Select((name, at) => (name, at)).Where(each => each.name.Contains('.') && !_pairs.ContainsKey(each.at)).ToDictionary(each => each.at, each => each.name.Split('.'));
        _entry = Followed();
    }

    /// <summary>The facts that can bear on whether a variable is nothing: its own, and those of the variables - and fields - the function tests.</summary>
    /// <param name="andFields">Whether to follow the fields it tests too; null comes back where it tests none.</param>
    /// <param name="andPairs">Whether to follow, with the fields, the pairs it asks to be the same; null comes back where there are none.</param>
    public static FactsTogether? About(string name, ControlFlowGraph graph, Fixpoint fixpoint, Evaluator evaluator, bool andFields = false, bool andPairs = false)
    {
        bool OwnToTheFunction(string tested) => !evaluator.Volatile.Contains(tested) && !evaluator.Addresses.Variables.Contains(tested) &&
                                                evaluator.References.Same(tested).Count == 0 && evaluator.References.Maybe(tested).Count == 0 &&
                                                (evaluator.Locals?.Contains(tested) ?? true);

        var conditions = graph.Blocks.Select(block => block.Terminator).OfType<Branch>().Select(branch => branch.Condition).ToList();
        var tested = conditions.SelectMany(IrWalk.Names).Where(OwnToTheFunction);
        var names = tested.Prepend(name).Distinct(StringComparer.Ordinal).ToList();
        var pairs = new List<Pair>();

        if (andFields)
        {
            var fields = conditions.SelectMany(IrWalk.Within).Select(PathOf).OfType<string>().Distinct(StringComparer.Ordinal)
                .Where(path => path.Split('.')[0] is var holder && (holder == "this" || OwnToTheFunction(holder))).ToList();
            names.AddRange(fields);
            if (fields.Count == 0 && !andPairs) return null;
        }

        var givenOnlyFrom = names.Count;

        if (andPairs)
        {
            // least_before = before, and tail = tail->next after tail->next = fresh: whether the one is nothing turns on whether the other was.
            var assigned = Assignments(graph).ToList();
            for (var at = 0; at < names.Count && names.Count < MostNames / 2; at++)
                names.AddRange(assigned.Where(assign => assign.From is Name or Member && WayTo(assign.To) == names[at]).Select(assign => WayTo(assign.From)).OfType<string>()
                    .Where(way => !way.StartsWith(Constant, StringComparison.Ordinal) && way.Split('.')[0] is var holder && OwnToTheFunction(holder)).Distinct(StringComparer.Ordinal).Except(names).ToList());

            var compared = conditions.SelectMany(IrWalk.Within).OfType<Binary>().Where(asked => asked.Operator is BinaryOperator.Equal or BinaryOperator.NotEqual or BinaryOperator.Is or
                BinaryOperator.IsNot or BinaryOperator.Less or BinaryOperator.Greater).Select(asked => (One: WayTo(asked.Left), Other: WayTo(asked.Right))).Where(each => each is { One: not null, Other: not null }).ToList();
            foreach (var (one, other) in compared) Follow(one, other);

            // What makes two the same is what they are given: at and least, after at = head and least = head.
            var held = compared.SelectMany(each => new[] { each.One!, each.Other! }).Select(way => way.Split('.')[0]).ToHashSet(StringComparer.Ordinal);
            foreach (var (to, from) in assigned.Select(assign => (To: WayTo(assign.To), From: WayTo(assign.From))))
                if (to is not null && from is not null && held.Contains(to.Split('.')[0]) && !IsReachedThrough(from, to)) Follow(to, from);

            if (pairs.Count == 0) return null;
        }

        return names.Count <= MostNames && OwnToTheFunction(name)
            ? new FactsTogether(graph, fixpoint, evaluator, names, pairs.Take(MostNames - names.Count).ToList(), givenOnlyFrom)
            : new FactsTogether(graph, fixpoint, evaluator, [], [], 0);

        void Follow(string? left, string? right)
        {
            if (left is null || right is null || left == right || pairs.Any(pair => pair.Asks(left, right))) return;

            var ways = new[] { left, right }.Where(way => !way.StartsWith(Constant, StringComparison.Ordinal)).Select(way => way.Split('.')).ToList();
            var holders = ways.Select(way => way[0]).ToHashSet(StringComparer.Ordinal);
            // LIMIT = 3 gives another value to what looked like a constant.
            var spelled = new[] { left, right }.Where(way => way.StartsWith(Constant, StringComparison.Ordinal)).SelectMany(way => way.Split([.. Constant, .. "-.()\"'"], StringSplitOptions.RemoveEmptyEntries));
            var spelledWith = holders.Concat(spelled).ToHashSet(StringComparer.Ordinal);
            if (spelledWith.Any(each => evaluator.Volatile.Contains(each) || evaluator.Addresses.Variables.Contains(each) || evaluator.References.Sharing(each).Any()) || ways.Count == 0) return;

            pairs.Add(new Pair(left, right, spelledWith, ways.SelectMany(way => way.Skip(1)).ToHashSet(StringComparer.Ordinal),
                CanChangeElsewhere: ways.Any(way => way.Length > 1) || !holders.All(OwnToTheFunction)));
        }
    }

    /// <summary>Everything the function gives a value, with the value: at = head by itself, and within something else.</summary>
    private static IEnumerable<(Expr To, Expr From)> Assignments(ControlFlowGraph graph)
    {
        foreach (var block in graph.Blocks)
        {
            foreach (var assign in block.Instructions.OfType<AssignInstruction>()) yield return (assign.Target, SameThings.InTheEnd(assign.Value));

            var worked = block.Instructions.Select(instruction => instruction switch { AssignInstruction assign => assign.Value, EvaluateInstruction evaluate => evaluate.Value, _ => null });
            foreach (var given in worked.Append((block.Terminator as Branch)?.Condition).OfType<Expr>().SelectMany(IrWalk.Within).OfType<AssignValue>().Where(given => !given.ValueBeforeAssigning))
                yield return (given.Target, SameThings.InTheEnd(given.Value));
        }
    }

    /// <summary>A variable, a field reached through names alone, or a constant, as it is written.</summary>
    private static string? WayTo(Expr expression) => IsConstant(expression) ? Constant + IrText.Of(expression) : expression is Name { Identifier: var name } ? name : PathOf(expression);

    /// <summary>Before what a constant is written as, which no variable or field is.</summary>
    private const string Constant = "=";

    /// <summary>
    /// A value there is one of, which code gives a variable to say that nothing has been found yet: INT_MAX, Integer.MAX_VALUE, Infinity,
    /// float("inf"), -1. Not a number is not one, as it is never the same as itself; and a plain 0 or "" is kept with its variable.
    /// </summary>
    private static bool IsConstant(Expr expression) => expression switch
    {
        Unary { Operator: UnaryOperator.Negate, Operand: Literal { Kind: LiteralKind.Integer or LiteralKind.Real } or Name or Member or Call } less => less.Operand is Literal || IsConstant(less.Operand),
        Call { Callee: Name { Identifier: "float" }, Arguments: [{ Value: Literal { Kind: LiteralKind.Text, Value: string text } }] } => !text.Contains("nan", StringComparison.OrdinalIgnoreCase),
        Name { Identifier: var name } => IsAConstantsName(name),
        Call when NamedLimits.OfATypeAsked(expression) is not null => true,
        Member { MemberName: var name, Target: Name { Identifier: not "this" } } => IsAConstantsName(name) || name is "inf" or "MaxValue" or "MinValue" or "PositiveInfinity" or "NegativeInfinity",
        _ => false,
    };

    private static bool IsAConstantsName(string name) =>
        name == "Infinity" || name.Length > 2 && name != "NAN" && char.IsUpper(name[0]) && name.All(letter => char.IsUpper(letter) || char.IsDigit(letter) || letter == '_');

    /// <summary>
    /// Whether some way to an instruction - or, past the last, to the block's end - leaves the variable nothing. True as
    /// well when the ways were too many to follow.
    /// </summary>
    /// <param name="tested">The tests within the instruction that what is asked about is past, and how each came out.</param>
    public bool CanBeNothing(string name, int block, int instruction, IReadOnlyCollection<(Expr Test, bool Holds)>? tested = null)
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

        foreach (var (test, holds) in tested ?? []) here = here.SelectMany(way => Where(way, test, holds)).Distinct().ToList();
        return here.Any(way => (way[at].Kinds & Kinds.AnyNothing) != 0 && way[_names.Count - 1].Kinds == Kinds.True);
    }

    /// <summary>A field reached through names alone, as list.head is; null for anything else.</summary>
    private static string? PathOf(Expr expression) => expression is Member { MemberName: { Length: > 0 } field, Target: var holder } && !field.Contains('.')
        ? holder is Name { Identifier: var name } ? $"{name}.{field}" : PathOf(holder) is { } further ? $"{further}.{field}" : null
        : null;

    /// <summary>Where a variable, or a field, stands among those followed; below 0 for what is not.</summary>
    private int PlaceOf(Expr expression) => expression is Name { Identifier: var name } ? _names.IndexOf(name) : _fields.Count > 0 && PathOf(expression) is { } path ? _names.IndexOf(path) : -1;

    private static readonly Fact NotKnown = new(Kinds.Something | Kinds.NothingUnseen);

    /// <summary>Other code has run, or something was written that a field can be reached through: what was known of those fields no longer holds.</summary>
    private Way WithoutFields(Way way, Func<string[], bool>? reachedThrough = null) =>
        _fields.Where(field => reachedThrough is null || reachedThrough(field.Value)).Aggregate(way, (forgetting, field) => forgetting.With(field.Key, NotKnown));

    private static bool IsReachedThrough(string way, string name) => !way.StartsWith(Constant, StringComparison.Ordinal) && way.Split('.').Contains(name);

    private static readonly Fact MayBeTheSame = new(Kinds.Something);

    /// <summary>What no longer holds of the pairs, once something that may be part of one has another value.</summary>
    private Way WithoutPairs(Way way, Func<Pair, bool> changed) =>
        _pairs.Where(pair => changed(pair.Value)).Aggregate(way, (forgetting, pair) => forgetting.With(pair.Key, MayBeTheSame));

    /// <summary>Other code has run, which can write to any field and to any variable that is not the function's own.</summary>
    private Way AfterOtherCode(Way way) => WithoutPairs(WithoutFields(way), pair => pair.CanChangeElsewhere);

    /// <summary>Whether two are the same on this way, going by every two that are.</summary>
    private bool AreTheSame(Way way, string? one, string? other) => one is not null && other is not null && _pairs.Count > 0 &&
        SameThings.AreTheSame(one, other, _pairs.Where(pair => way[pair.Key].Kinds == Kinds.True).Select(pair => (pair.Value.One, pair.Value.Other)).ToList());

    /// <summary>The pairs once something has been given a value: it is the same as what it was given, and as whatever that was the same as.</summary>
    /// <param name="before">What held before it was given the value.</param>
    private Way WithPairs(Way way, Way before, Expr target, Expr value)
    {
        if (_pairs.Count == 0) return way;

        // struct point to = from; to.x = 3; - and the two are no longer the same.
        var copied = SameThings.HolderOf(target) is { } holder && SameThings.MayHoldACopy(holder, _evaluator.Language, _evaluator.DeclaredTypes) ? holder : null;
        way = WithoutPairs(way, pair => target switch
        {
            Name { Identifier: var name } => pair.Names.Contains(name),
            Member { MemberName: not "*" and var field } => pair.Fields.Contains(field) || pair.Fields.Contains("*") || copied is not null && pair.Names.Contains(copied),
            _ => pair.CanChangeElsewhere || IrWalk.Bound(target).Any(pair.Names.Contains),
        });

        value = SameThings.InTheEnd(value);
        if (IsConstant(target) || WayTo(target) is not { } given || WayTo(value) is not { } from || IsReachedThrough(from, given)) return way;

        foreach (var (at, pair) in _pairs)
        {
            if (pair.Asks(given, from)) way = way.With(at, new Fact(Kinds.True));
            else if ((pair.One == given ? pair.Other : pair.Other == given ? pair.One : null) is { } other && !IsReachedThrough(other, given))
                way = AreTheSame(before, from, other) ? way.With(at, new Fact(Kinds.True)) : _pairs.FirstOrDefault(asked => asked.Value.Asks(from, other)) is { Value: not null } known ? way.With(at, before[known.Key]) : way;
        }

        return way;
    }

    /// <summary>What a write leaves known of fields. Another name can hold the same object, so any field of the name written to may be the one.</summary>
    private Way Written(Way way, Expr target)
    {
        if (_fields.Count == 0) return way;
        return target switch
        {
            Name { Identifier: var name } => WithoutFields(way, through => through.Contains(name)),
            Member { MemberName: not "*" and var field } => WithoutFields(way, through => through.Contains(field) || through[^1] == "*"),
            CollectionLiteral several => several.Items.Aggregate(way, Written),
            _ => WithoutFields(way),
        };
    }

    private Dictionary<int, HashSet<Way>>? Followed()
    {
        if (_names.Count == 0) return null;

        var start = _fixpoint.EntryOf(_graph.Entry);
        var entry = new Dictionary<int, HashSet<Way>> { [_graph.Entry] = [new Way([.. _names.Select((name, at) => name == StillGoingOn ? new Fact(Kinds.True) : _pairs.ContainsKey(at) ? MayBeTheSame : _fields.ContainsKey(at) ? NotKnown : FactOf(start[name]))])] };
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
        var nothing = value.KnownNothing switch { NothingKind.Null => Kinds.Null, NothingKind.Undefined => Kinds.Undefined, _ => Kinds.Nothing };
        if (value.IsNull) return new Fact(nothing);

        var there = Evaluator.Truthy(value.WithoutNull() with { NullnessKnown = true }, _evaluator.Language) switch
        {
            true => Kinds.True,
            false => Kinds.False,
            null => Kinds.Something,
        };
        return new Fact(there | (value.MayBeNull ? nothing : value.NullnessKnown ? Kinds.Impossible : Kinds.NothingUnseen));
    }

    private Fact FactOf(Expr value, Way way, AbstractState state) => value switch
    {
        Name or Member when PlaceOf(value) is >= 0 and var from && !(_fields.ContainsKey(from) && way[from].Equals(NotKnown)) =>
            way[from] is { Kinds: var kinds } unseen && (kinds & Kinds.NothingUnseen) != 0 && _givenOnly.Contains(from) && _evaluator.Evaluate(value, state).MayBeNull ? unseen with { Kinds = kinds | Kinds.Nothing } : way[from],
        Literal { Kind: not LiteralKind.Null } literal => FactOf(_evaluator.Evaluate(literal, state)) with { Written = literal },

        Call when WholeNumber(value, way) is { } worked => new Fact(worked == 0 ? Kinds.False : Kinds.True, new Literal(value.Span, LiteralKind.Integer, worked)),

        // A collection is true or false by what is in it, which a call can change.
        _ when _evaluator.Evaluate(value, state) is var worked => worked.IsNull || !worked.MayBe(ValueKind.List | ValueKind.Set | ValueKind.Dictionary)
            ? FactOf(worked)
            : new Fact(FactOf(worked).Kinds | Kinds.Something),
        _ => new Fact(Kinds.Any),
    };

    /// <summary>
    /// The way on from working an expression out, which is one where nothing in it was used as something: past found.key, found is
    /// not None, or the line would have failed. Null where it certainly was, and there is no way on.
    /// </summary>
    private Way? PastUsing(Way way, params IEnumerable<Expr> worked)
    {
        if (!_usingNothingStops) return way;

        foreach (var part in worked.SelectMany(expression => IrWalk.CertainlyWorkedOut(expression, _evaluator.Language)))
        {
            var used = part is Member { Target: var owner } ? owner : part is ElementAccess { Target: var list } && _evaluator.Language != SourceLanguage.Go ? list : null;
            if (used is null || PlaceOf(used) is not (>= 0 and var at)) continue;

            var left = way[at].Kinds & Kinds.Something;
            if (left == Kinds.Impossible) return null;
            way = way.With(at, way[at] with { Kinds = left });
        }

        return way;
    }

    private IReadOnlyCollection<Way> After(IReadOnlyCollection<Way> ways, Instruction instruction, AbstractState state)
    {
        IEnumerable<Expr> worked = instruction switch
        {
            AssignInstruction { Target: Name, Value: var value } => [value],
            AssignInstruction assign => [assign.Value, assign.Target],
            EvaluateInstruction evaluate => [evaluate.Value],
            _ => [],
        };

        var after = new HashSet<Way>();
        foreach (var way in ways.Select(before => PastUsing(before, worked)).OfType<Way>())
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
                    var fresh = WithoutPairs(Written(way, new Name(declare.Span, declare.Variable)), pair => pair.Names.Contains(declare.Variable));
                    after.Add(Set(fresh, declare.Variable, FactOf(_evaluator.FromType(declare.Type))));
                    break;
                case ForgetInstruction { MayBeTheEnd: true }:
                    after.Add(Set(AfterOtherCode(way), StillGoingOn, new Fact(Kinds.Something)));
                    break;
                case ForgetInstruction forget:
                    after.Add(forget.Names.Aggregate(AfterOtherCode(WithoutPairs(way, pair => pair.Names.Overlaps(forget.Names))), (forgetting, name) => Set(forgetting, name, new Fact(Kinds.Any))));
                    break;
                default:
                    after.Add(WithoutPairs(WithoutFields(way), _ => true));
                    break;
            }
        }

        return after;
    }

    private static bool HoldsAnAssignment(Expr expression) => IrWalk.Within(expression).Any(part => part is AssignValue or Call);

    private Way Set(Way way, string name, Fact fact) => _names.IndexOf(name) is >= 0 and var at ? way.With(at, fact) : way;

    private Way Given(Way before, Expr target, Expr value, AbstractState state)
    {
        var way = WithPairs(Written(before, target), before, target, value);
        switch (target)
        {
            case Name or Member when PlaceOf(target) is >= 0 and var given:
                return way.With(given, FactOf(value, before, state));

            case CollectionLiteral unpacked when value is CollectionLiteral packed && packed.Items.Count == unpacked.Items.Count &&
                                                 !unpacked.Items.Concat(packed.Items).Any(item => item is Opaque { What: IrWalk.Unpacked }):
                var facts = packed.Items.Select(item => FactOf(item, before, state)).ToList();
                for (var at = 0; at < facts.Count; at++) if (unpacked.Items[at] is Name { Identifier: var each }) way = Set(way, each, facts[at]);
                return way;

            case CollectionLiteral or Opaque:
                return IrWalk.Bound(target).Aggregate(way, (giving, each) => Set(giving, each, NotKnown));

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
                case AssignValue { Target: var target, Value: var value }:
                    way = Given(way, target, value, state);
                    break;
                case Call call when Chooses(call) is null:
                    var handed = call.Arguments.Select(argument => argument.Value);
                    foreach (var held in call.Callee is Member { Target: var owner } ? handed.Append(owner) : handed)
                        if (held is Name { Identifier: var touched } && _names.IndexOf(touched) is >= 0 and var at && (way[at].Kinds & Kinds.Something) != 0 && !(IsHandedACopy && way[at].Written is not null))
                            way = way.With(at, new Fact(way[at].Kinds | Kinds.Something));
                    break;
            }
        }

        return FollowsMoreThanNames && _evaluator.CallsOtherCode(expression) ? AfterOtherCode(way) : way;
    }

    /// <summary>The facts where a test comes out as <paramref name="holds"/>: none when on this way it cannot.</summary>
    private IEnumerable<Way> Where(Way way, Expr condition, bool holds)
    {
        // The parts of a and b, a or b and not a each see to what they use and run themselves.
        var ofParts = condition is Unary { Operator: UnaryOperator.Not } or Binary { Operator: BinaryOperator.And or BinaryOperator.Or };
        if (!ofParts)
        {
            if (PastUsing(way, condition) is not { } past) return [];
            way = past;
        }

        var ways = WhereAsked(way, condition, holds);
        return !FollowsMoreThanNames || ofParts || !_evaluator.CallsOtherCode(condition) ? ways : ways.Select(AfterOtherCode);
    }

    private IEnumerable<Way> WhereAsked(Way way, Expr condition, bool holds)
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

            case Name or Member when PlaceOf(condition) is >= 0 and var at:
                return Kept(way, at, holds ? Kinds.True : ~Kinds.True);

            case Binary { Operator: BinaryOperator.Equal or BinaryOperator.NotEqual or BinaryOperator.Is or BinaryOperator.IsNot } compare:
                var asksIfSame = compare.Operator is BinaryOperator.Equal or BinaryOperator.Is;
                return Compared(way, compare, same: holds == asksIfSame);

            // None is less than nothing and more than nothing: Python refuses to put it in order.
            case Binary { Operator: BinaryOperator.Less or BinaryOperator.LessOrEqual or BinaryOperator.Greater or BinaryOperator.GreaterOrEqual } ordered when IsPython:
                return new[] { ordered.Left, ordered.Right }.OfType<Name>().Aggregate((IEnumerable<Way>)[way], (ways, side) =>
                    _names.IndexOf(side.Identifier) is >= 0 and var sideAt ? ways.SelectMany(each => Kept(each, sideAt, Kinds.Something)) : ways);

            case Binary { Operator: BinaryOperator.Less or BinaryOperator.Greater } ordered when AreTheSame(way, WayTo(ordered.Left), WayTo(ordered.Right)):
                return holds ? [] : [way];

            // for (i = 0; i < many; i++) goes round not once on the way that made many 0.
            case Binary { Operator: BinaryOperator.Less or BinaryOperator.LessOrEqual or BinaryOperator.Greater or BinaryOperator.GreaterOrEqual } ordered
                when WholeNumber(ordered.Left, way) is { } first && WholeNumber(ordered.Right, way) is { } second:
                return holds == ordered.Operator switch
                {
                    BinaryOperator.Less => first < second,
                    BinaryOperator.LessOrEqual => first <= second,
                    BinaryOperator.Greater => first > second,
                    _ => first >= second,
                } ? [way] : [];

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

    private bool IsANumber(Expr tested) =>
        tested is Name { Identifier: var name } && _evaluator.DeclaredTypes.TryGetValue(name, out var type) && _evaluator.FromType(type).IsOnly(ValueKind.Integer | ValueKind.Boolean);

    /// <summary>The whole number an expression is on this way, where it is written out or is what a variable was last given.</summary>
    private long? WholeNumber(Expr expression, Way way) => expression switch
    {
        Literal { Kind: LiteralKind.Integer, Value: long number } => number,
        Name { Identifier: var name } => _names.IndexOf(name) is >= 0 and var at && way[at].Written is { Kind: LiteralKind.Integer, Value: long number } ? number : null,
        Call { Arguments: [{ Value: var one }, { Value: var other }] } call when Chooses(call) is { } which && WholeNumber(one, way) is { } first && WholeNumber(other, way) is { } second =>
            which == "min" ? Math.Min(first, second) : Math.Max(first, second),
        _ => null,
    };

    /// <summary>Whether a call gives the smaller of two, or the larger: MIN(a, b), std::max(a, b), Math.min(a, b).</summary>
    private string? Chooses(Call call) => call.Chooses ??
        (call.Callee is Member { Target: Name { Identifier: "Math" or "std" }, MemberName: ("min" or "max" or "Min" or "Max") and var named } ? named.ToLowerInvariant() : null);

    private static IEnumerable<Way> Kept(Way way, int at, Kinds kinds)
    {
        var kept = way[at].Kinds & kinds;
        return kept == Kinds.Impossible ? [] : [way.With(at, way[at] with { Kinds = kept })];
    }

    /// <summary>The facts where two values are the same, or are not.</summary>
    private IEnumerable<Way> Compared(Way way, Binary compare, bool same)
    {
        if (AreTheSame(way, WayTo(compare.Left), WayTo(compare.Right))) return same ? [way] : [];
        if (_pairs.Count > 0 && WayTo(compare.Left) is { } one && WayTo(compare.Right) is { } another &&
            _pairs.FirstOrDefault(pair => pair.Value.Asks(one, another)) is { Value: not null } together)
            return Kept(way, together.Key, same ? Kinds.True : Kinds.False);

        var (tested, other) = compare.Left is Name or AssignValue || PlaceOf(compare.Left) >= 0 ? (compare.Left, compare.Right) : (compare.Right, compare.Left);
        if (tested is AssignValue { Target: Name given }) (way, tested) = (Changed(way, tested, AbstractState.Start), given);

        // (e.prev = tail) == null asks it of tail.
        else if (tested is AssignValue { ValueBeforeAssigning: false } kept && SameThings.InTheEnd(kept) is Name handedOn) (way, tested) = (Changed(way, tested, AbstractState.Start), handedOn);
        if (PlaceOf(tested) is not (>= 0 and var at)) return [way];

        if (other is Literal { Kind: LiteralKind.Null } nothing)
        {
            var (asked, unasked) = compare.Strict && _evaluator.Language == SourceLanguage.JavaScript
                ? nothing.Nothing switch
                {
                    NothingKind.Null => (Kinds.Null, Kinds.Undefined),
                    NothingKind.Undefined => (Kinds.Undefined, Kinds.Null),
                    _ => (Kinds.AnyNothing, Kinds.Impossible),
                }
                : (Kinds.AnyNothing, Kinds.Impossible);

            // One that is nothing, of a kind not known, and is not the one asked for is the other.
            if (!same) return way[at].Kinds == Kinds.Nothing && unasked != Kinds.Impossible ? [way.With(at, new Fact(unasked))] : Kept(way, at, Kinds.Something | unasked);
            if (compare.AskedInPassing && (way[at].Kinds & Kinds.AnyNothing) == 0) return [way];
            if ((way[at].Kinds & (asked | Kinds.Nothing | Kinds.NothingUnseen)) == 0) return [];
            var ofIt = way[at].Kinds & Kinds.AnyNothing;
            return [way.With(at, new Fact(asked != Kinds.AnyNothing ? asked : ofIt == Kinds.Impossible ? Kinds.Nothing : ofIt))];
        }

        if (other is not Literal { Value: not null } literal) return [way];

        // In C a pointer compared with 0 is a pointer tested for nothing; int found compared with it is a number.
        if (_evaluator.Language is SourceLanguage.C or SourceLanguage.Cpp && literal.Kind == LiteralKind.Integer && !IsANumber(tested)) return [way];

        // Two different texts, or two different whole numbers, are never equal; one of each might be, to a class that says so.
        var knownSame = way[at].Written is { } written && written.Kind == literal.Kind ? Equals(written.Value, literal.Value) : (bool?)null;
        if (knownSame is { } known) return known == same ? [way] : [];
        if (!same) return [way];

        var truth = Evaluator.Truthy(_evaluator.Evaluate(literal, AbstractState.Start), _evaluator.Language) switch { true => Kinds.True, false => Kinds.False, null => Kinds.Something };
        return Kept(way, at, truth).Select(kept => kept.With(at, kept[at] with { Written = literal }));
    }
}
