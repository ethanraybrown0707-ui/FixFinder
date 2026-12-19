using FixFinder.Core.Analysis.Abstract;
using FixFinder.Core.Analysis.Checks;
using FixFinder.Core.Analysis.Ir;

namespace FixFinder.Core.Analysis.Proofs;

public static partial class PropertyProver
{
    /// <summary>What cutting a function's loop with an invariant came to.</summary>
    /// <param name="WhyNot">Why the loop could not be cut, or why the invariant was not shown to hold; null when the cut holds.</param>
    /// <param name="Invariant">The invariant the loop was cut with, as written.</param>
    /// <param name="Line">The loop's line.</param>
    /// <param name="Parts">The induction's three copies: up to the loop, one time round from any state the invariant allows, and after it.</param>
    /// <param name="InvariantProperty">The property the invariant is: a declared loop invariant, or an assert taken as one.</param>
    /// <param name="InvariantSettled">What checking the invariant itself came to.</param>
    private sealed record LoopCut(string? WhyNot, string? Invariant, int Line, IReadOnlyList<Part> Parts, Property? InvariantProperty, Settled? InvariantSettled)
    {
        public bool Holds => WhyNot is null;

        public static LoopCut Not(string why) => new(why, null, 0, [], null, null);
    }

    private sealed partial class Proving
    {
        /// <summary>
        /// Calls that change nothing they are given or called on, whatever language they are written in: measuring, printing,
        /// looking up. Any other call is taken to change what it is given and the object it is called on.
        /// </summary>
        private static readonly HashSet<string> ChangesNothing = new(StringComparer.Ordinal)
        {
            "len", "abs", "min", "max", "print", "int", "float", "str", "range", "sum", "sorted", "round", "bool", "repr", "isinstance", "ord", "chr",
            "printf", "puts", "strlen", "println", "Println", "Printf", "Print", "WriteLine", "Write", "log", "Abs", "Max", "Min", "Sqrt", "sqrt",
            "length", "size", "Length", "Count", "get", "contains", "Contains", "containsKey", "ContainsKey", "charAt", "equals", "Equals", "indexOf", "IndexOf",
        };

        /// <summary>
        /// The loop of a function cut with an invariant, so that the ways past it can be followed to their ends however many times
        /// it goes round - by induction, in three copies of the function: the first runs up to the loop and asserts the
        /// invariant there; the second starts from any state the invariant and the loop's test allow, goes round once, and
        /// asserts the invariant again; the third starts from any state the invariant allows where the test fails, and runs
        /// the rest of the function. The variables the loop changes are given any value at the loop - what the invariant does
        /// not say about them is not known. The cut holds only when both of the invariant's assertions are proven; a property
        /// broken only in the second or third copy shows nothing, as no run may reach the state it starts from.
        /// <para>
        /// The invariant is a JML loop_invariant declared for the loop, or - when there is none - an assert the loop's body
        /// starts with, taken as "the test fails or the assert holds". Only a single loop at the top of the function is cut, a
        /// while loop that tests first or a for loop with a test, with no break or continue in it.
        /// </para>
        /// </summary>
        private LoopCut CutLoop(IrFunction prepared, IReadOnlyList<Property> checkedProperties)
        {
            var loops = IrWalk.Statements(prepared.Body).Where(s => s is While or For or ForEach).ToList();
            if (loops.Count == 0) return LoopCut.Not("it has no loop, so what stopped it is not a loop");
            if (loops.Count > 1) return LoopCut.Not($"it has {loops.Count} loops, and Axiom cuts a loop with an invariant only in a function with one");

            var loop = loops[0];
            var index = Enumerable.Range(0, prepared.Body.Count).FirstOrDefault(i => ReferenceEquals(prepared.Body[i], loop), -1);
            if (index < 0) return LoopCut.Not("its loop is inside another statement, and Axiom cuts only a loop at the top of a function");
            if (function.IsGenerator || function.IsAsync) return LoopCut.Not("it is a generator or an async function, which can stop and carry on part way round");

            Expr test;
            IReadOnlyList<Stmt> setup = [];
            IReadOnlyList<Stmt> round;
            switch (loop)
            {
                case While { TestsFirst: true, Else.Count: 0 } whileLoop:
                    (test, round) = (whileLoop.Condition, whileLoop.Body);
                    break;
                case For { Condition: { } condition } forLoop:
                    (test, setup, round) = (condition, forLoop.Setup, [.. forLoop.Body, .. forLoop.Step]);
                    break;
                case ForEach:
                    return LoopCut.Not("its loop goes through items one at a time, which Axiom does not cut with an invariant");
                case For:
                    return LoopCut.Not("its for loop has no test, so it never stops by its own test");
                default:
                    return LoopCut.Not("its loop tests after each time round or has an else part, which Axiom does not cut with an invariant");
            }

            if (IrWalk.Statements(round).Any(s => s is Break or Continue or Labeled))
                return LoopCut.Not("its loop has a break or continue in it, which the cut does not cover");

            var at = loop.Span;
            Property invariantProperty;
            Expr invariant;
            var leadingLine = 0;
            var declared = checkedProperties.FirstOrDefault(p => p.Kind == PropertyKind.LoopInvariant && p.Loop == loop.Span);

            if (declared is not null)
            {
                if (declared.Condition is null || declared.NotChecked is not null) return LoopCut.Not($"its loop invariant `{declared.Written}` could not be read");
                invariantProperty = declared;
                invariant = _renamed(declared.Condition);
            }
            else if (round.FirstOrDefault() is AssertThat leading && _placedAt.TryGetValue(leading.Span, out var asserted))
            {
                leadingLine = leading.Span.Line;
                invariant = new Binary(at, BinaryOperator.Or, new Unary(at, UnaryOperator.Not, test), leading.Condition);
                var written = IsPython ? $"not ({Quote(test)}) or {asserted.Written}" : $"!({Quote(test)}) || {asserted.Written}";
                invariantProperty = new Property(-1, PropertyKind.LoopInvariant, written, $"the assert on line {leading.Span.Line}, taken as the loop's invariant", at, invariant, null, "")
                {
                    Loop = loop.Span,
                };
            }
            else
            {
                return LoopCut.Not("the loop declares no invariant (a JML loop_invariant) and does not start with an assert to take as one");
            }

            var before = prepared.Body.Take(index).Concat(setup).ToList();
            var after = prepared.Body.Skip(index + 1).ToList();
            var (fresh, givenAnyValue) = GivenAnyValue(prepared, round);
            var assumedBefore = Quietened(before);
            var lastLine = Math.Max(LastLine(round), at.Line);

            var upToTheLoop = prepared with { Body = [.. before, new AssertThat(Place(invariantProperty, at.Line), invariant, null)] };
            var oneTimeRound = prepared with
            {
                Parameters = [.. prepared.Parameters, .. fresh],
                Body = [.. assumedBefore, .. givenAnyValue, Assumed(new Binary(at, BinaryOperator.And, invariant, test), at), .. round,
                    new AssertThat(Place(invariantProperty, lastLine), invariant, null)],
            };
            var pastTheLoop = prepared with
            {
                Parameters = [.. prepared.Parameters, .. fresh],
                Body = [.. assumedBefore, .. givenAnyValue, Assumed(new Binary(at, BinaryOperator.And, invariant, new Unary(at, UnaryOperator.Not, test)), at), .. after],
            };

            var invariantWritten = invariantProperty.Written;
            var start = new Part(Follow(upToTheLoop), null);
            var step = new Part(Follow(oneTimeRound), $"a state in which the loop's invariant `{invariantWritten}` and its test hold");
            var end = new Part(Follow(pastTheLoop), $"a state in which the loop's invariant `{invariantWritten}` holds and its test fails");

            var settled = Settle(invariantProperty, [start, step], null, null);
            var why = settled.Proof.Explained.TrimEnd('.');
            var whyNot = settled.Proof.Outcome == ProofOutcome.Proven ? null
                : declared is not null ? $"its loop invariant `{invariantWritten}` was not shown to hold - {char.ToLowerInvariant(why[0])}{why[1..]}"
                : $"the assert on line {leadingLine}, taken as the loop's invariant `{invariantWritten}`, was not shown to hold as the loop starts and each time round - {char.ToLowerInvariant(why[0])}{why[1..]}";

            return new LoopCut(whyNot, invariantWritten, at.Line, [start, step, end], invariantProperty, settled);
        }

        /// <summary>
        /// The variables a loop's body changes - assigns, or hands to a call that may change it, or calls a method on - each
        /// given a fresh parameter of its own type, and the statements that give each its parameter's value: any value at all.
        /// </summary>
        private (List<IrParameter> Fresh, List<Stmt> GivenAnyValue) GivenAnyValue(IrFunction prepared, IReadOnlyList<Stmt> round)
        {
            var changed = IrWalk.LocalNames(prepared with { Parameters = [], Body = round, OuterNames = [] }, assigningDeclares: true);
            var declared = AbstractChecks.DeclaredTypes(prepared);

            void ChangedThrough(Expr reached)
            {
                foreach (var name in IrWalk.Within(reached).OfType<Name>().Select(n => n.Identifier))
                    if (!(declared.TryGetValue(name, out var type) && IsPlainValue(type) && !function.AddressTaken.Contains(name))) changed.Add(name);
            }

            foreach (var statement in IrWalk.Statements(round))
            {
                if (statement is Assign { Target: Member or ElementAccess } written) ChangedThrough(RootOf(written.Target));

                foreach (var expression in IrWalk.Expressions(statement).SelectMany(IrWalk.Within))
                {
                    switch (expression)
                    {
                        case AssignValue { Target: Member or ElementAccess } inner:
                            ChangedThrough(RootOf(inner.Target));
                            break;
                        case Call call when !ChangesNothing.Contains(CalledName(call)):
                            if (call.Callee is Member { Target: var receiver }) ChangedThrough(RootOf(receiver));
                            foreach (var argument in call.Arguments) ChangedThrough(argument.Value);
                            break;
                    }
                }
            }

            changed.Remove(Receiver ?? "");
            changed.Remove("this");
            changed.Remove(ContractText.ResultName);

            var taken = IrWalk.Statements(prepared.Body).SelectMany(IrWalk.Expressions).SelectMany(IrWalk.Within).OfType<Name>().Select(n => n.Identifier)
                .Concat(prepared.Parameters.Select(p => p.Name)).ToHashSet(StringComparer.Ordinal);
            var at = function.Span;
            var fresh = new List<IrParameter>();
            var givenAnyValue = new List<Stmt>();

            foreach (var name in changed.Order(StringComparer.Ordinal))
            {
                var named = name + IrText.DeclaredAgain;
                while (!taken.Add(named)) named += IrText.DeclaredAgain;

                var type = declared.TryGetValue(name, out var known) ? known : IsPython && AlwaysWhole(name, prepared) ? IrType.Integer : IrType.Unknown;
                fresh.Add(new IrParameter(at, named, type));
                givenAnyValue.Add(new Assign(at, new Name(at, name), new Name(at, named)));
                _changedByTheLoop.Add(name);
                _changedByTheLoop.Add(named);
            }

            return (fresh, givenAnyValue);
        }

        private static Expr RootOf(Expr reached) => reached switch
        {
            Member member => RootOf(member.Target),
            ElementAccess element => RootOf(element.Target),
            _ => reached,
        };

        private static string CalledName(Call call) => call.Callee switch
        {
            Name name => name.Identifier,
            Member member => member.MemberName,
            _ => "",
        };

        /// <summary>A type whose values are copied when handed to a call, so the call cannot change the caller's variable.</summary>
        private static bool IsPlainValue(IrType type) => type.Name is "int" or "long" or "short" or "byte" or "sbyte" or "uint" or "ulong" or "ushort" or "char"
            or "bool" or "boolean" or "double" or "float" or "decimal" or "int32" or "int64" or "int16" or "int8" or "uint8" or "uint16" or "uint32" or "uint64" or "rune";

        /// <summary>
        /// Whether a Python variable only ever holds whole numbers: every value given to it is a whole-number literal, or
        /// a sum, difference, product, floor division or remainder of whole numbers and such variables.
        /// </summary>
        private static bool AlwaysWhole(string name, IrFunction prepared)
        {
            var given = IrWalk.Statements(prepared.Body).OfType<Assign>().Where(a => a.Target is Name { Identifier: var target } && target == name).ToList();
            if (given.Count == 0) return false;

            bool Whole(Expr value, int depth) => depth < 8 && value switch
            {
                Literal { Kind: LiteralKind.Integer } => true,
                Name { Identifier: var other } when other == name => true,
                Unary { Operator: UnaryOperator.Negate, Operand: var operand } => Whole(operand, depth + 1),
                Binary { Operator: BinaryOperator.Add or BinaryOperator.Subtract or BinaryOperator.Multiply or BinaryOperator.FloorDivide or BinaryOperator.Modulo } sum =>
                    Whole(sum.Left, depth + 1) && Whole(sum.Right, depth + 1),
                Call { Callee: Name { Identifier: "len" } } => true,
                _ => false,
            };

            return given.All(assign => Whole(assign.Value, 0) && assign.Compound is null or BinaryOperator.Add or BinaryOperator.Subtract or BinaryOperator.Multiply);
        }

        /// <summary>
        /// The statements before a loop with every property asserted in them made an assumption instead: the copy that runs up
        /// to the loop checks them, and the steps after it start from where they have already held.
        /// </summary>
        private List<Stmt> Quietened(IReadOnlyList<Stmt> block) => block.Select(Quieten).ToList();

        private Stmt Quieten(Stmt statement) => statement switch
        {
            AssertThat check when _placedAt.ContainsKey(check.Span) => Assumed(check.Condition, check.Span),
            If branch => branch with { Then = Quietened(branch.Then), Else = Quietened(branch.Else) },
            Try attempt => attempt with
            {
                Body = Quietened(attempt.Body),
                Handlers = attempt.Handlers.Select(handler => handler with { Body = Quietened(handler.Body) }).ToList(),
                Else = Quietened(attempt.Else),
                Finally = Quietened(attempt.Finally),
            },
            Switch choice => choice with { Cases = choice.Cases.Select(c => c with { Body = Quietened(c.Body) }).ToList() },
            Using used => used with { Body = Quietened(used.Body) },
            _ => statement,
        };
    }
}
