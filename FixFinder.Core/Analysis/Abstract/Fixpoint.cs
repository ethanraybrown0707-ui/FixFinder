using FixFinder.Core.Analysis.Flow;
using FixFinder.Core.Analysis.Ir;

namespace FixFinder.Core.Analysis.Abstract;

/// <summary>Runs a function's graph until what each block could see stops changing: the abstract interpretation itself.</summary>
public sealed class Fixpoint
{
    private const int PassesBeforeWidening = 3;
    private const int NarrowingPasses = 2;

    private readonly ControlFlowGraph _graph;
    private readonly Evaluator _evaluator;
    private readonly AbstractState[] _entry;
    private readonly List<int> _order;
    private readonly HashSet<int> _widenAt;

    /// <summary>For each loop's test, the blocks that come to it from before the loop rather than round it again.</summary>
    private readonly Dictionary<int, HashSet<int>> _waysIntoLoops;

    /// <summary>For each loop's test with one way out of the loop: the block it leaves to, and whether its condition holds then.</summary>
    private readonly Dictionary<int, WayOut> _waysOut;

    private Fixpoint(ControlFlowGraph graph, Evaluator evaluator)
    {
        _graph = graph;
        _evaluator = evaluator;
        _entry = graph.Blocks.Select(_ => AbstractState.Unreachable).ToArray();
        _order = ReversePostOrder(graph);
        _widenAt = LoopHeads(graph, _order);
        _waysIntoLoops = WaysIntoLoops(graph, _order);
        _waysOut = WaysOut(graph, _waysIntoLoops);
    }

    public static Fixpoint Run(ControlFlowGraph graph, Evaluator evaluator, AbstractState start)
    {
        var fixpoint = new Fixpoint(graph, evaluator);
        fixpoint.Solve(start);
        return fixpoint;
    }

    /// <summary>What every variable could hold when the block starts; unreachable if no run gets there.</summary>
    public AbstractState EntryOf(int block) => _entry[block];

    /// <summary>
    /// Whether every block's state stopped changing before the passes allowed ran out. When they ran out first, some ways
    /// through were never followed to the end, so a value a block was never shown can still reach it.
    /// </summary>
    public bool Settled { get; private set; }

    /// <summary>
    /// Where a loop's test leaves the loop, and whether its condition holds on the way: false for while (more), true for
    /// while (!done), whose not is tested as done with the two ways swapped. Null where the test does not decide alone -
    /// the a of while (a || b), whose failing goes on to test b inside the loop - or the block is not a loop's test.
    /// </summary>
    public WayOut? WayOutOf(int block) => _waysOut.TryGetValue(block, out var wayOut) ? wayOut : null;

    /// <summary>The state after the block's instructions, before its terminator.</summary>
    public AbstractState ExitOf(int block) =>
        _graph.Blocks[block].Instructions.Aggregate(_entry[block], _evaluator.Apply);

    /// <summary>What flows along one edge: the branch's condition is assumed true or false on its way.</summary>
    public AbstractState Along(int from, int to)
    {
        var block = _graph.Blocks[from];

        if (block.Terminator is Branch test && _waysOut.TryGetValue(from, out var wayOut) && wayOut.Target == to &&
            (wayOut.WhenTrue ? test.WhenFalse : test.WhenTrue) != to)
            return LeavingTheLoop(block, test, _waysIntoLoops[from], wayOut.WhenTrue);

        return AlongWithoutLeaving(from, to);
    }

    /// <summary>
    /// What leaves a loop because its test failed, worked out for each way into the test on its own and only then joined.
    /// A loop whose test holds the first time it is made - i = 0 against i &lt; 4, a range(4) about to be walked - cannot
    /// be left without going round at least once, so what the body certainly did is certain after it: a list it added to
    /// is not empty. Joined first, the state from before the loop, when the list was still empty, leaked past the loop.
    /// <paramref name="leavesWhenTrue"/> is whether the test's condition holds on the way out, as it does for while (!done).
    /// </summary>
    private AbstractState LeavingTheLoop(BasicBlock head, Branch test, HashSet<int> waysIn, bool leavesWhenTrue)
    {
        var leaving = AbstractState.Unreachable;

        foreach (var from in _graph.Predecessors(head.Id))
        {
            var arriving = head.Instructions.Aggregate(AlongWithoutLeaving(from, head.Id), _evaluator.Apply);
            if (!arriving.IsReachable) continue;

            // Whether there is another item can only be told from the collection before the first one is taken: then it is
            // exactly whether the collection is empty.
            if (!leavesWhenTrue && waysIn.Contains(from) && test.Condition is MoreItems { Items: var items } &&
                _evaluator.Evaluate(items, arriving).Length.Low >= 1)
                continue;

            leaving = leaving.Join(_evaluator.Assume(arriving, test.Condition, leavesWhenTrue));
        }

        return leaving;
    }

    private AbstractState AlongWithoutLeaving(int from, int to)
    {
        var block = _graph.Blocks[from];
        var exit = ExitOf(from);

        var normal = block.Terminator switch
        {
            Branch branch when branch.WhenTrue == to && branch.WhenFalse == to => exit,
            Branch branch when branch.WhenTrue == to => _evaluator.Assume(exit, branch.Condition, true),
            Branch branch when branch.WhenFalse == to => _evaluator.Assume(exit, branch.Condition, false),
            Jump jump when jump.Target == to => exit,
            Leave when to == _graph.NormalExit => exit,
            Raise when to == _graph.ErrorExit || block.ExceptionTargets.Contains(to) => exit,
            _ => AbstractState.Unreachable,
        };

        return block.ExceptionTargets.Contains(to) ? normal.Join(_entry[from]).Join(exit) : normal;
    }

    private void Solve(AbstractState start)
    {
        var position = _order.Select((block, index) => (block, index)).ToDictionary(p => p.block, p => p.index);
        var visits = new int[_graph.Blocks.Count];
        var settled = new bool[_graph.Blocks.Count];
        var pending = new SortedSet<int>(Comparer<int>.Create((a, b) => position[a].CompareTo(position[b]))) { _graph.Entry };
        var budget = _graph.Blocks.Count * 60;

        while (pending.Count > 0 && budget-- > 0)
        {
            var block = pending.Min;
            pending.Remove(block);

            var incoming = Incoming(block, start);
            var previous = _entry[block];

            if (_widenAt.Contains(block) && ++visits[block] > PassesBeforeWidening)
                incoming = previous.Widen(previous.Join(incoming));

            if (settled[block] && previous.SameAs(incoming))
            {
                // What leaves a loop is worked out from each way into its test, not from the test's own state, so a way
                // round that changed can change what leaves although the test's state - widened - did not. The code
                // after the loop is looked at again, or it keeps what it saw before the loop could be left at all.
                if (_waysOut.TryGetValue(block, out var wayOut)) pending.Add(wayOut.Target);
                continue;
            }

            settled[block] = true;
            _entry[block] = incoming;

            foreach (var next in _graph.Successors(block))
                pending.Add(next);
        }

        Settled = pending.Count == 0;

        for (var pass = 0; pass < NarrowingPasses; pass++)
        {
            foreach (var block in _order)
            {
                var incoming = Incoming(block, start);
                _entry[block] = _widenAt.Contains(block) ? _entry[block].Narrow(incoming) : incoming;
            }
        }
    }

    private AbstractState Incoming(int block, AbstractState start)
    {
        var state = block == _graph.Entry ? start : AbstractState.Unreachable;
        foreach (var from in _graph.Predecessors(block))
            state = state.Join(Along(from, block));
        return state;
    }

    private static List<int> ReversePostOrder(ControlFlowGraph graph)
    {
        var seen = new HashSet<int>();
        var order = new List<int>();

        void Visit(int block)
        {
            if (!seen.Add(block)) return;
            foreach (var next in graph.Successors(block)) Visit(next);
            order.Add(block);
        }

        Visit(graph.Entry);
        foreach (var block in graph.Blocks) Visit(block.Id);
        order.Reverse();
        return order;
    }

    /// <summary>
    /// The blocks each loop test is reached from without going round the loop: those that come before it in the order the
    /// graph is walked, where going round again comes back from after it.
    /// </summary>
    private static Dictionary<int, HashSet<int>> WaysIntoLoops(ControlFlowGraph graph, List<int> order)
    {
        var position = order.Select((block, index) => (block, index)).ToDictionary(p => p.block, p => p.index);

        return graph.Blocks
            .Where(block => block.IsLoopHead && block.Terminator is Branch)
            .ToDictionary(
                head => head.Id,
                head => graph.Predecessors(head.Id).Where(from => position.TryGetValue(from, out var at) && at < position[head.Id]).ToHashSet());
    }

    /// <summary>
    /// Where each loop's test leaves the loop: the one of its two ways that does not come back round. Taking the false way
    /// as the way out sent the body of while (!done && more) down the way out, worked out from the turns before without
    /// widening, so a count the body adds to grew by one on every pass and the states never settled.
    /// </summary>
    private static Dictionary<int, WayOut> WaysOut(ControlFlowGraph graph, Dictionary<int, HashSet<int>> waysIntoLoops)
    {
        var waysOut = new Dictionary<int, WayOut>();

        foreach (var (head, waysIn) in waysIntoLoops)
        {
            var test = (Branch)graph.Blocks[head].Terminator!;
            var body = LoopBody(graph, head, graph.Predecessors(head).Where(from => !waysIn.Contains(from)));
            var trueStays = body.Contains(test.WhenTrue);
            var falseStays = body.Contains(test.WhenFalse);

            if (trueStays && !falseStays) waysOut[head] = new WayOut(test.WhenFalse, WhenTrue: false);
            else if (falseStays && !trueStays) waysOut[head] = new WayOut(test.WhenTrue, WhenTrue: true);
            // A loop no way comes back round - every turn ends in break or return - leaves as its test was written.
            else if (!trueStays && !falseStays)
                waysOut[head] = test.WrittenAsNot is null ? new WayOut(test.WhenFalse, WhenTrue: false) : new WayOut(test.WhenTrue, WhenTrue: true);
        }

        return waysOut;
    }

    /// <summary>A loop's blocks: its test, and every block from which the way back round reaches it without passing it.</summary>
    private static HashSet<int> LoopBody(ControlFlowGraph graph, int head, IEnumerable<int> waysRound)
    {
        var body = new HashSet<int> { head };
        var waiting = new Stack<int>(waysRound);

        while (waiting.Count > 0)
        {
            var block = waiting.Pop();
            if (!body.Add(block)) continue;
            foreach (var from in graph.Predecessors(block)) waiting.Push(from);
        }

        return body;
    }

    private static HashSet<int> LoopHeads(ControlFlowGraph graph, List<int> order)
    {
        var position = order.Select((block, index) => (block, index)).ToDictionary(p => p.block, p => p.index);
        var heads = graph.Blocks.Where(b => b.IsLoopHead).Select(b => b.Id).ToHashSet();

        foreach (var block in graph.Blocks)
            foreach (var next in graph.Successors(block.Id))
                if (position[next] <= position[block.Id]) heads.Add(next);

        return heads;
    }
}

/// <summary>Where a loop's test leaves the loop, and whether the condition it tests holds on the way out.</summary>
public sealed record WayOut(int Target, bool WhenTrue);
