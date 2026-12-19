using System.Globalization;
using FixFinder.Core.Analysis.Abstract;
using FixFinder.Core.Analysis.Checks;
using FixFinder.Core.Analysis.Flow;
using FixFinder.Core.Analysis.Ir;
using FixFinder.Core.Analysis.Solver;
using FixFinder.Core.Analysis.Symbolic;
using FixFinder.Core.Checking;

namespace FixFinder.Core.Analysis.Proofs;

public static partial class PropertyProver
{
    /// <summary>
    /// One followed copy of a function: the whole of it, or one step of the induction that cuts its loop.
    /// </summary>
    /// <param name="FromAssumedState">
    /// For a step that starts from a state the loop's invariant allows rather than from the function's start, that state,
    /// said: a way that breaks a property there may start from a state no run reaches, so it shows nothing. Null for the start.
    /// </param>
    /// <param name="CountsForProof">Whether a proof rests on it: false for the whole function once its loop is cut, whose failures still count.</param>
    private sealed record Part(SymbolicReport Report, string? FromAssumedState, bool CountsForProof = true)
    {
        public SymbolTable Symbols => Report.Symbols ?? new SymbolTable();
    }

    /// <summary>A way to an assertion's failure that no input can take, with the symbols its question is written in.</summary>
    private sealed record WayRuledOut(RuledOutWay Way, SymbolTable Symbols);

    /// <summary>
    /// Proving the properties of one function: its copy with each property written in as an assertion, followed once, and
    /// each property settled from what was found at its assertions.
    /// </summary>
    private sealed partial class Proving(
        IrProgram program, IrFunction function, IReadOnlyList<Property> properties, ExplicitContracts contracts, Nesting nesting,
        IReadOnlySet<string> ownTypes, SourceText source, ExternalSolver? solver, ProofBudget budget)
    {
        /// <summary>Where each property is written into a copy - an assert where it is, a promise before every return.</summary>
        private readonly Dictionary<SourceSpan, Property> _placedAt = [];

        /// <summary>The conditions assumed as the copy starts - the declared requirements, the class's invariants - each said.</summary>
        private readonly List<string> _assumed = [];

        /// <summary>The object's fields given to the copy as parameters, as "self.balance": any value they may hold as a method starts.</summary>
        private readonly List<string> _fieldsGiven = [];

        /// <summary>The variables a cut loop changes, which start each step of its induction holding any value the invariant allows.</summary>
        private readonly HashSet<string> _changedByTheLoop = new(StringComparer.Ordinal);

        /// <summary>Why inputs found to break a property may not be ones the function accepts: a requirement Axiom could not read.</summary>
        private string? _requirementsUnread;

        /// <summary>Turns the object's fields in an expression into the variables the copy reads them as; unchanged when they are not renamed.</summary>
        private Func<Expr, Expr> _renamed = expression => expression;

        private int _placed;

        private SourceLanguage Language => program.Language;

        private bool IsPython => Language == SourceLanguage.Python;

        /// <summary>What the object a method runs on is called in it: Python's first parameter, or this.</summary>
        private string? Receiver => function.Owner is null || function.IsStatic ? null
            : IsPython ? function.Parameters.FirstOrDefault()?.Name
            : "this";

        private IrClass? Owner => function.Owner is { } owner ? program.Classes.FirstOrDefault(type => type.Name == owner) : null;

        private string Named => $"`{IrText.AsWritten(function.Name)}`";

        public IEnumerable<Settled> Run()
        {
            var fieldsRead = FieldsReadByProperties();
            var escapes = fieldsRead.Count > 0 ? WhereReceiverEscapes() : null;
            var checkedProperties = properties.Select(property =>
                escapes is not null && property.Condition is { } condition && FieldsIn(condition).FirstOrDefault() is { } field
                    ? property with
                    {
                        CannotBeSettled = $"{Named} {escapes}, which may change `{Receiver}.{field}`, and Axiom does not follow that call here",
                    }
                    : property).ToList();

            var prepared = Prepared(checkedProperties, renameFields: escapes is null);
            var whole = new Part(Follow(prepared), null);
            var cut = !whole.Report.Complete || checkedProperties.Any(p => p.Kind == PropertyKind.LoopInvariant) ? CutLoop(prepared, checkedProperties) : null;
            var cutIsUsed = !whole.Report.Complete && cut is { Holds: true };

            foreach (var property in checkedProperties)
            {
                if (property.Kind == PropertyKind.LoopInvariant)
                {
                    yield return SettleLoopInvariant(property, cut, whole);
                    continue;
                }

                IReadOnlyList<Part> parts = cutIsUsed ? [whole with { CountsForProof = false }, .. cut!.Parts] : [whole];
                yield return Settle(property, parts, cutIsUsed ? cut : null, cut);
            }
        }

        private Settled SettleLoopInvariant(Property property, LoopCut? cut, Part whole)
        {
            if (property.NotChecked is { } notChecked) return Ending(property, ProofOutcome.Unsupported, $"Not checked: {notChecked}.", [whole], [], null, []);
            if (property.CannotBeSettled is { } unsettled) return Ending(property, ProofOutcome.Inconclusive, $"Neither shown nor broken: {unsettled}.", [whole], [], null, []);
            if (cut?.InvariantSettled is { } settled && cut.InvariantProperty == property) return settled;

            return Ending(property, ProofOutcome.Inconclusive,
                $"Neither shown nor broken: {cut?.WhyNot ?? "Axiom checks a loop invariant by cutting the loop with it, and could not here"}.", [whole], [], null, []);
        }

        // ---- the copy ----

        /// <summary>
        /// The copy of the function that is followed: its requirements and, for a method, its class's invariants assumed as it
        /// starts; each assert written as a call made an assert; each promise asserted before every return and where the
        /// function can run off its end; and the object's fields, when the properties read them, read and written as variables
        /// of their own and given as parameters - any value they may hold as the method starts.
        /// </summary>
        private IrFunction Prepared(IReadOnlyList<Property> checkedProperties, bool renameFields)
        {
            var at = function.Span;
            var atReturns = checkedProperties.Where(p => p.Kind is PropertyKind.Postcondition or PropertyKind.Invariant && p.Condition is not null && p.NotChecked is null).ToList();
            var prefix = new List<Stmt>();

            if (function.IsConstructor && !IsPython && Owner is { } type)
                foreach (var field in type.Fields.Where(f => !f.IsStatic))
                    prefix.Add(new Assign(at, new Member(at, new Name(at, "this"), field.Name), field.Initial ?? DefaultOf(field.Type, at)));

            foreach (var requirement in contracts.Of(function).Requires)
            {
                if (requirement.Condition is not { } condition)
                {
                    _requirementsUnread ??= $"its requirement `{requirement.Written}` ({requirement.DeclaredBy}) could not be read, so the inputs found may be ones it refuses";
                    continue;
                }

                prefix.Add(Assumed(condition, at));
                _assumed.Add($"`{requirement.Written}` holds as it is called ({requirement.DeclaredBy})");
            }

            if (!function.IsConstructor && function.Owner is { } owner && !function.IsStatic)
            {
                foreach (var invariant in contracts.InvariantsOf(owner).Where(i => i.Condition is not null))
                {
                    prefix.Add(Assumed(invariant.Condition!, at));
                    _assumed.Add($"`{invariant.Written}` holds as it starts ({invariant.DeclaredBy})");
                }
            }

            foreach (var property in checkedProperties.Where(p => p.Kind == PropertyKind.Assertion)) _placedAt[property.At] = property;

            var body = Rewritten(function.Body, atReturns);
            var suffix = new List<Stmt>();
            if (atReturns.Count > 0 && CanRunOffTheEnd(function.Body))
            {
                var end = new SourceSpan(at.File, Math.Max(at.EndLine, LastLine(function.Body)));
                if (IsPython || Language == SourceLanguage.JavaScript) suffix.Add(new Assign(end, new Name(end, ContractText.ResultName), new Literal(end, LiteralKind.Null, null)));
                suffix.AddRange(atReturns.Select(property => (Stmt)new AssertThat(Place(property, end.Line), property.Condition!, null)));
            }

            var copy = function with { Body = [.. prefix, .. body, .. suffix] };
            if (!renameFields || Receiver is null) return copy;

            var fieldNames = FieldNames();
            var rewrite = new IrRewrite(expression => FieldOf(expression, fieldNames, copy) is { } field ? new Name(expression.Span, $"{Receiver}.{field}") : expression);
            _renamed = rewrite.Expression;
            var renamed = rewrite.Function(copy);
            if (function.IsConstructor) return renamed;

            var given = IrWalk.Statements(renamed.Body).SelectMany(IrWalk.Expressions).SelectMany(IrWalk.Within)
                .OfType<Name>().Select(name => name.Identifier).Where(name => name.StartsWith(Receiver + ".", StringComparison.Ordinal))
                .Distinct().Order(StringComparer.Ordinal).ToList();
            _fieldsGiven.AddRange(given);

            var parameters = renamed.Parameters.Concat(given.Select(name =>
                new IrParameter(at, name, Owner?.Fields.FirstOrDefault(f => $"{Receiver}.{f.Name}" == name)?.Type ?? IrType.Unknown))).ToList();
            return renamed with { Parameters = parameters };
        }

        /// <summary>A condition assumed from here on: a way on which it does not hold leaves the copy, and is not followed further.</summary>
        private static Stmt Assumed(Expr condition, SourceSpan at) =>
            new If(at, new Unary(at, UnaryOperator.Not, condition), [new Return(at, null)], []);

        private SourceSpan Place(Property property, int line)
        {
            var span = new SourceSpan(function.Span.File, line, WrittenColumn + _placed++);
            _placedAt[span] = property;
            return span;
        }

        private static Expr DefaultOf(IrType type, SourceSpan at) => type.Name switch
        {
            "int" or "long" or "short" or "byte" or "sbyte" or "uint" or "ulong" or "ushort" or "char" => new Literal(at, LiteralKind.Integer, 0L),
            "double" or "float" or "decimal" => new Literal(at, LiteralKind.Real, 0.0),
            "bool" or "boolean" => new Literal(at, LiteralKind.Boolean, false),
            _ => new Literal(at, LiteralKind.Null, null),
        };

        /// <summary>
        /// The function's statements with each assert written as a call made an assert, Code Contracts' declarations taken
        /// out - they declare and do not run - and before each return, its value kept as the result and every promise asserted.
        /// </summary>
        private List<Stmt> Rewritten(IReadOnlyList<Stmt> block, IReadOnlyList<Property> atReturns)
        {
            var rewritten = new List<Stmt>();

            foreach (var statement in block)
            {
                switch (statement)
                {
                    case Evaluate { Value: Call call } when AssertionCall(call, program) is var (condition, _):
                        rewritten.Add(new AssertThat(call.Span, condition, null));
                        break;
                    case var _ when ExplicitContracts.ContractCall(statement) is not null:
                        break;
                    case Evaluate { Value: Call { Callee: Member { Target: Name { Identifier: "Contract" }, MemberName: "EnsuresOnThrow" } } }:
                        break;
                    case Return leave when atReturns.Count > 0:
                        Expr? given = null;
                        if (leave.Value is { } value)
                        {
                            rewritten.Add(new Assign(leave.Span, new Name(leave.Span, ContractText.ResultName), value));
                            given = new Name(leave.Span, ContractText.ResultName);
                        }

                        rewritten.AddRange(atReturns.Select(property => (Stmt)new AssertThat(Place(property, leave.Span.Line), property.Condition!, null)));
                        rewritten.Add(new Return(leave.Span, given));
                        break;
                    default:
                        rewritten.Add(Nested(statement, atReturns));
                        break;
                }
            }

            return rewritten;
        }

        private Stmt Nested(Stmt statement, IReadOnlyList<Property> atReturns) => statement switch
        {
            If branch => branch with { Then = Rewritten(branch.Then, atReturns), Else = Rewritten(branch.Else, atReturns) },
            While loop => loop with { Body = Rewritten(loop.Body, atReturns), Else = Rewritten(loop.Else, atReturns) },
            For loop => loop with { Body = Rewritten(loop.Body, atReturns) },
            ForEach loop => loop with { Body = Rewritten(loop.Body, atReturns), Else = Rewritten(loop.Else, atReturns) },
            Try attempt => attempt with
            {
                Body = Rewritten(attempt.Body, atReturns),
                Handlers = attempt.Handlers.Select(handler => handler with { Body = Rewritten(handler.Body, atReturns) }).ToList(),
                Else = Rewritten(attempt.Else, atReturns),
                Finally = Rewritten(attempt.Finally, atReturns),
            },
            Switch choice => choice with { Cases = choice.Cases.Select(c => c with { Body = Rewritten(c.Body, atReturns) }).ToList() },
            Using used => used with { Body = Rewritten(used.Body, atReturns) },
            Labeled labeled => labeled with { Body = Rewritten(labeled.Body, atReturns) },
            _ => statement,
        };

        /// <summary>Whether a function's last statement can be passed - the function runs off its end - rather than returning or raising.</summary>
        private static bool CanRunOffTheEnd(IReadOnlyList<Stmt> body) => body.Count == 0 || body[^1] switch
        {
            Return or Throw => false,
            If branch => branch.Else.Count == 0 || CanRunOffTheEnd(branch.Then) || CanRunOffTheEnd(branch.Else),
            _ => true,
        };

        private static int LastLine(IReadOnlyList<Stmt> body) => body.Count == 0 ? 0 : Math.Max(body[^1].Span.EndLine, body[^1].Span.Line);

        // ---- the object's fields ----

        private HashSet<string> FieldNames()
        {
            var names = Owner?.Fields.Where(f => !f.IsStatic).Select(f => f.Name).ToHashSet(StringComparer.Ordinal) ?? new HashSet<string>(StringComparer.Ordinal);
            if (Receiver is { } receiver)
                foreach (var member in IrWalk.Statements(function.Body).SelectMany(IrWalk.Expressions).SelectMany(IrWalk.Within)
                             .Concat(properties.Select(p => p.Condition).OfType<Expr>().SelectMany(IrWalk.Within)).OfType<Member>())
                    if (member.Target is Name { Identifier: var target } && target == receiver) names.Add(member.MemberName);
            return names;
        }

        /// <summary>
        /// The field an expression reads or writes: self.x or this.x, and in Java and C# a field's bare name where no local
        /// variable or parameter of the function hides it.
        /// </summary>
        private string? FieldOf(Expr expression, IReadOnlySet<string> fields, IrFunction copy) => expression switch
        {
            Member { Target: Name { Identifier: var target }, MemberName: var field } when target == Receiver && fields.Contains(field) => field,
            Name { Identifier: var bare } when !IsPython && fields.Contains(bare) && !LocalsOf(copy).Contains(bare) => bare,
            _ => null,
        };

        private HashSet<string>? _locals;

        private HashSet<string> LocalsOf(IrFunction copy) => _locals ??= IrWalk.LocalNames(copy, assigningDeclares: IsPython);

        private HashSet<string> FieldsReadByProperties() =>
            properties.Select(p => p.Condition).OfType<Expr>().SelectMany(FieldsIn).ToHashSet(StringComparer.Ordinal);

        private IEnumerable<string> FieldsIn(Expr condition)
        {
            if (Receiver is null) return [];
            var fields = FieldNames();
            var locals = function.Parameters.Select(p => p.Name).ToHashSet(StringComparer.Ordinal);
            return IrWalk.Within(condition).Select(expression => expression switch
            {
                Member { Target: Name { Identifier: var target }, MemberName: var field } when target == Receiver => field,
                Name { Identifier: var bare } when !IsPython && fields.Contains(bare) && !locals.Contains(bare) => bare,
                _ => null,
            }).OfType<string>().Distinct();
        }

        /// <summary>
        /// Where the object a method runs on can be changed by code the proof does not follow: a method of its own called on it,
        /// or the object itself handed to other code. Said as "calls `self.deposit(5)`"; null when it never escapes.
        /// </summary>
        private string? WhereReceiverEscapes()
        {
            var receiver = Receiver;
            var ownMethods = Owner?.Methods.Where(m => !m.IsStatic).Select(m => m.Name).ToHashSet(StringComparer.Ordinal) ?? [];

            foreach (var expression in IrWalk.Statements(function.Body).SelectMany(IrWalk.Expressions).SelectMany(IrWalk.Within))
            {
                switch (expression)
                {
                    case Call { Callee: Member { Target: Name { Identifier: var target } } } call when target == receiver:
                        return $"calls `{Quote(call)}`";
                    case Call { Callee: Name { Identifier: var called } } call when !IsPython && ownMethods.Contains(called):
                        return $"calls `{Quote(call)}`";
                    case Call call when call.Arguments.Any(a => a.Value is Name { Identifier: var handed } && handed == receiver):
                        return $"hands itself to `{Quote(call)}`";
                    case NewObject made when made.Arguments.Any(a => a.Value is Name { Identifier: var handed } && handed == receiver):
                        return $"hands itself to `{Quote(made)}`";
                }
            }

            return null;
        }

        private string Quote(Expr expression) => source.Of(expression.Span) is { Length: > 0 } text && expression.Span.Column < WrittenColumn ? text : IrText.AsWritten(expression);

        // ---- following and settling ----

        /// <summary>Every property of the function, each neither shown nor broken, for the reason it was not checked.</summary>
        public IEnumerable<Settled> NotReached(string why) =>
            properties.Select(property => Ending(property, ProofOutcome.Inconclusive, $"Neither shown nor broken: {why}.", [], [], null, []));

        private SymbolicReport Follow(IrFunction copy)
        {
            var graph = CfgBuilder.Build(copy);
            var locals = IrWalk.LocalNames(copy, assigningDeclares: IsPython);
            locals.Add(ContractText.ResultName);

            return new SymbolicExecutor(graph, Language, locals, nesting.Volatile(function), AbstractChecks.DeclaredTypes(copy))
            {
                KeepsProofs = true,
                Quoted = Quote,
                OwnTypes = ownTypes,
                Addresses = HandedAddresses.Of(copy, program),
                MostTime = budget.ForOne,
            }.Explore();
        }

        /// <summary>
        /// What checking a property came to, from every copy it was followed in: broken by inputs found on a way from the
        /// function's start that nothing approximated; proven when every way to its failure in every copy a proof rests on
        /// was ruled out, each copy followed to its end, nothing on those ways inexact and no sum on them able to pass its
        /// limits; otherwise neither, with the reason.
        /// </summary>
        private Settled Settle(Property property, IReadOnlyList<Part> parts, LoopCut? usedCut, LoopCut? triedCut)
        {
            var whole = parts[0];
            if (property.NotChecked is { } notChecked) return Ending(property, ProofOutcome.Unsupported, $"Not checked: {notChecked}.", parts, [], null, []);
            if (property.CannotBeSettled is { } unsettled) return Ending(property, ProofOutcome.Inconclusive, $"Neither shown nor broken: {unsettled}.", parts, [], null, []);

            var placed = parts.SelectMany(part => _placedAt.Where(pair => pair.Value == property && part.Report.Assertions.ContainsKey(pair.Key))
                .Select(pair => (Part: part, Span: pair.Key, Search: part.Report.Assertions[pair.Key]))).ToList();
            var ruledOut = placed.Where(p => p.Part.CountsForProof).SelectMany(p => p.Search.RuledOut.Select(way => new WayRuledOut(way, p.Part.Symbols))).ToList();
            var inexact = placed.Select(p => p.Search.Inexact).Concat(ruledOut.Select(r => r.Way.Inexact)).FirstOrDefault(said => said is not null);

            if (inexact is not null)
                return Ending(property, ProofOutcome.Unsupported,
                    $"Not checked: the way to it works with {inexact}, and Axiom's numbers are exact, so floating-point rounding is not modelled.", parts, ruledOut, null, []);

            var failingWays = placed.Where(p => p.Search.CanFail).ToList();
            if (failingWays.Count > 0)
            {
                var failing = failingWays.FirstOrDefault(p => p.Part.FromAssumedState is null && p.Search is { Witness.IsComplete: true, Untrusted: null });
                if (failing.Search is null) failing = failingWays.FirstOrDefault(p => p.Part.FromAssumedState is null);
                if (failing.Search is null) failing = failingWays[0];

                if (failing.Part.FromAssumedState is { } assumedState)
                    return Ending(property, ProofOutcome.Inconclusive,
                        $"Neither shown nor broken: a way that breaks it starts from {assumedState}, and Axiom cannot tell whether any run reaches that state.",
                        parts, ruledOut, null, []);

                if (failing.Search is { Witness: { IsComplete: true } witness, Untrusted: null } && _requirementsUnread is null)
                    return Broken(property, witness, failing.Search, failing.Span.Line, failing.Part, parts, ruledOut);

                return Ending(property, ProofOutcome.Inconclusive,
                    $"Neither shown nor broken: {_requirementsUnread ?? failing.Search.Untrusted ?? WhyNotPinned(failing.Search, failing.Part.Symbols)}.", parts, ruledOut, null, []);
            }

            if (parts.FirstOrDefault(p => p.CountsForProof && !p.Report.Complete) is { } stopped)
                return Ending(property, ProofOutcome.Inconclusive, $"Neither shown nor broken: {Stopped(stopped.Report, ReferenceEquals(stopped, whole) ? triedCut : null)}.", parts, ruledOut, null, []);

            if (ruledOut.Select(r => r.Way.PastLimits).FirstOrDefault(said => said is not null) is { } passes)
                return Ending(property, ProofOutcome.Inconclusive, $"Neither shown nor broken: on a way to it {passes}, {PastLimitsNotCovered}.", parts, ruledOut, null, []);

            return Ending(property, ProofOutcome.Proven, ProvenSaid(property, placed.Count == 0), parts, ruledOut, null, [], usedCut);
        }

        private string LanguageName => Language switch
        {
            SourceLanguage.CSharp => "C#",
            SourceLanguage.Cpp => "C++",
            SourceLanguage.JavaScript => "JavaScript",
            _ => Language.ToString(),
        };

        private string Given => _assumed.Count == 0 ? "" : ", given what it assumes as it starts";

        /// <summary>What a sum past its type's limits does in this language, which Axiom's exact numbers do not follow.</summary>
        private string PastLimitsNotCovered => Language switch
        {
            SourceLanguage.JavaScript => "and past 2⁵³ JavaScript rounds whole numbers where Axiom's stay exact, so a run that goes past it is not covered",
            SourceLanguage.C or SourceLanguage.Cpp => $"and a signed whole number that overflows is undefined behaviour in {LanguageName}, which Axiom's exact numbers do not follow, so a run in which it overflows is not covered",
            _ => $"and {LanguageName}'s whole numbers wrap round past their limits where Axiom's stay exact, so a run in which it wraps is not covered",
        };

        private string ProvenSaid(Property property, bool neverReached)
        {
            if (neverReached && property.Kind != PropertyKind.LoopInvariant) return $"No way through {Named} reaches it, so it can never be broken there.";

            return property.Kind switch
            {
                PropertyKind.Assertion => $"Whenever line {property.At.Line} is reached, `{property.Written}` holds{Given}.",
                PropertyKind.Postcondition when ReadsResult(property) => $"Whenever {Named} gives back a value, `{property.Written}` holds of it{Given}.",
                PropertyKind.Postcondition => $"Whenever {Named} finishes, `{property.Written}` holds{Given}.",
                PropertyKind.Invariant when function.IsConstructor => $"{Named} leaves `{property.Written}` true whenever it finishes.",
                PropertyKind.LoopInvariant =>
                    $"It holds as the loop on line {property.Loop?.Line ?? property.At.Line} starts, and one time round from any state where it holds keeps it, so it holds every time the loop's test is reached{Given}.",
                _ => $"If `{property.Written}` holds as {Named} starts, it still holds whenever {Named} finishes{(_assumed.Count > 1 ? ", given what else it assumes" : "")}.",
            };
        }

        private static bool ReadsResult(Property property) =>
            property.Condition is { } condition && IrWalk.Within(condition).Any(e => e is Name { Identifier: ContractText.ResultName });

        /// <summary>Why a way that breaks a property gives no inputs to show it with.</summary>
        private static string WhyNotPinned(AssertionSearch failing, SymbolTable symbols)
        {
            var outside = failing.FailingConstraints.SelectMany(c => c.Term.Symbols).Distinct()
                .Select(id => symbols[id]).Where(symbol => symbol.Origin is SymbolOrigin.Outside or SymbolOrigin.Approximation)
                .Select(symbol => symbol.Origin == SymbolOrigin.Approximation ? "a value Axiom approximated" : symbol.Describes).Distinct().ToList();

            return outside.Count > 0
                ? $"a way that breaks it turns on {Listed(outside)}, which Axiom does not follow here, so it cannot say which inputs take that way"
                : "a way that breaks it was found, but not inputs that certainly take it";
        }

        private string Stopped(SymbolicReport report, LoopCut? triedCut)
        {
            var limits = report.StoppedForTime
                ? $"following {Named} stopped at its time guard, after {report.Paths} ways"
                : $"following {Named} stopped at one of its limits after {report.Paths} ways - a loop is followed exactly only as many times round as its bound says when that is fixed";
            return triedCut?.WhyNot is { } whyNoCut ? $"{limits}, and it could not be cut with an invariant: {whyNoCut}" : limits;
        }

        private Settled Broken(Property property, Witness witness, AssertionSearch failing, int failingLine, Part failingPart, IReadOnlyList<Part> parts, IReadOnlyList<WayRuledOut> ruledOut)
        {
            var where = property.Kind switch
            {
                PropertyKind.Assertion => $"on line {property.At.Line}",
                PropertyKind.LoopInvariant => $"as the loop on line {property.Loop?.Line ?? failingLine} starts",
                _ => $"as {Named} finishes on line {failingLine}",
            };
            var consequence = property.Consequence.Length > 0 ? $", {property.Consequence}" : "";
            var explained = $"{Witness.WhenStartingASentence(witness.ToString())}, `{property.Written}` does not hold {where}{consequence}.";
            var way = failing.FailingWay.Select(constraint => Readable(constraint, failingPart.Symbols)).Distinct().ToList();
            var proof = Ending(property, ProofOutcome.Counterexample, explained, parts, ruledOut, (failing, failingPart.Symbols), way);
            if (proof.Proof.Outcome != ProofOutcome.Counterexample) return proof;

            var span = property.Kind == PropertyKind.Assertion ? property.At : new SourceSpan(function.Span.File, failingLine);
            var finding = new AnalysisFinding("analysis-property-broken", span,
                $"`{property.Written}` ({property.DeclaredBy}) does not hold {where} {Witness.When(witness.ToString())}{consequence}",
                Severity.Error, Confidence.Likely, property.Runs ? FindingKind.Runtime : FindingKind.Logic, FoundBy)
            {
                Witness = witness.ToString(),
                WitnessValues = _fieldsGiven.Count == 0 && property.Kind == PropertyKind.Assertion ? witness.Values : null,
                WitnessIsComplete = witness.IsComplete && _fieldsGiven.Count == 0,
                Function = function.FullName,
                Raises = property.Raises is { } raises ? [raises] : null,
            };

            return proof with { Finding = finding };
        }

        private Settled Ending(Property property, ProofOutcome outcome, string explained, IReadOnlyList<Part> parts, IReadOnlyList<WayRuledOut> ruledOut,
            (AssertionSearch Search, SymbolTable Symbols)? failing, IReadOnlyList<string> way, LoopCut? usedCut = null)
        {
            var asking = $"is there a way to line {property.At.Line} on which `{property.Written}` does not hold?";
            var questions = ruledOut.Where(r => !r.Way.ByTheCodeAlone && r.Way.Asked.Count > 0).ToList();
            var kept = questions.Take(MostQuestionsKept).Select(r => SmtLib.Write(r.Way.Asked, r.Symbols, asking)).ToList();
            var failingQuestion = failing is { Search.FailingConstraints.Count: > 0 } found ? SmtLib.Write(found.Search.FailingConstraints, found.Symbols, asking) : null;
            var settledByTheCode = ruledOut.Count(r => r.Way.ByTheCodeAlone);

            var (solversSaid, disagree) = SolversSaid(outcome, questions.Count, settledByTheCode, kept, failingQuestion);
            if (disagree is not null)
            {
                outcome = ProofOutcome.Inconclusive;
                explained = $"Neither shown nor broken: {disagree}.";
            }

            IReadOnlyList<string> questionsKept = failingQuestion is not null && outcome == ProofOutcome.Counterexample ? [failingQuestion] : kept;
            var proof = new PropertyProof(property.Kind, outcome, IrText.AsWritten(function.FullName), property.At, property.Written, property.DeclaredBy, explained,
                Assumptions(parts, outcome, ruledOut, usedCut), questionsKept, solversSaid, outcome == ProofOutcome.Counterexample ? failing?.Search.Witness : null,
                outcome == ProofOutcome.Counterexample ? way : [])
            {
                QuestionsAsked = questions.Count,
            };
            return new Settled(proof, null);
        }

        private (string Said, string? Disagree) SolversSaid(ProofOutcome outcome, int asked, int byTheCode, IReadOnlyList<string> kept, string? failingQuestion)
        {
            var own = outcome switch
            {
                ProofOutcome.Counterexample => "Axiom's own solver found the inputs (sat).",
                ProofOutcome.Proven when asked == 0 && byTheCode == 0 => "No way reached it, so the solver was asked nothing.",
                ProofOutcome.Proven when asked == 0 => $"Every way to it was settled by the code alone ({Counted(byTheCode, "way")}), so the solver was asked nothing.",
                ProofOutcome.Proven => $"Axiom's own solver: {Counted(asked, "question")}, none with an answer (unsat){(byTheCode > 0 ? $"; {Counted(byTheCode, "more way")} settled by the code alone" : "")}.",
                _ => "",
            };

            if (outcome is ProofOutcome.Inconclusive or ProofOutcome.Unsupported) return (own, null);
            if (solver is null) return ($"{own} No other SMT solver (Z3 or cvc5) is installed here to check it independently.".Trim(), null);

            var toAsk = outcome == ProofOutcome.Counterexample ? 1 : kept.Count;
            if (toAsk > budget.SolverQuestionsLeft)
                return ($"{own} {solver.Version} was not asked: the {MostSolverQuestions} questions one check sends it were used up.", null);
            budget.SolverQuestionsLeft -= toAsk;

            if (outcome == ProofOutcome.Counterexample && failingQuestion is not null)
            {
                return solver.Ask(failingQuestion) switch
                {
                    SolverAnswer.Sat => ($"{own} {solver.Version} also found the same way can be taken (sat).", null),
                    SolverAnswer.Unsat => (own, $"Axiom's solver and {solver.Version} disagree about whether the way that breaks it can be taken, so neither answer is taken"),
                    var other => ($"{own} {solver.Version} could not decide the same question ({AnswerWord(other)}).", null),
                };
            }

            if (kept.Count == 0) return (own, null);

            var answers = kept.Select(solver.Ask).ToList();
            if (answers.Contains(SolverAnswer.Sat))
                return (own, $"Axiom's solver and {solver.Version} disagree about one of the questions, so neither answer is taken");

            var undecided = answers.Count(answer => answer != SolverAnswer.Unsat);
            var checkedHow = kept.Count < asked ? $"the first {kept.Count} of the {asked} questions" : kept.Count == 1 ? "the question" : $"all {kept.Count} questions";
            return undecided == 0
                ? ($"{own} {solver.Version} agreed on {checkedHow} (unsat).", null)
                : ($"{own} {solver.Version} agreed on {kept.Count - undecided} of {checkedHow} and could not decide {undecided} ({AnswerWord(answers.First(a => a != SolverAnswer.Unsat))}).", null);
        }

        private static string AnswerWord(SolverAnswer answer) => answer == SolverAnswer.Timeout
            ? $"it ran out of its {ExternalSolver.MostTime.TotalSeconds.ToString(CultureInfo.InvariantCulture)} seconds"
            : "it answered unknown";

        private List<string> Assumptions(IReadOnlyList<Part> parts, ProofOutcome outcome, IReadOnlyList<WayRuledOut> ruledOut, LoopCut? usedCut)
        {
            var said = new List<string>(_assumed);

            if (usedCut is { Holds: true, Invariant: { } invariant })
                said.Add($"The loop on line {usedCut.Line} keeps `{invariant}` each time round - shown, not assumed: it holds as the loop starts, and one time round from any state where it holds keeps it");

            foreach (var field in _fieldsGiven)
                said.Add($"`{IrText.AsWritten(field)}` may hold any value{(_assumed.Count > 0 ? " those allow" : "")} as {Named} starts");

            foreach (var name in parts.SelectMany(p => p.Report.TakenAsNumbers).Where(n => !_changedByTheLoop.Contains(n)).Distinct().Order(StringComparer.Ordinal))
                said.Add(Language switch
                {
                    SourceLanguage.Python => $"`{IrText.AsWritten(name)}` has no declared type and is worked out as a number, so it is taken to be one, worked out exactly - a float's rounding, NaN and infinity are not covered",
                    SourceLanguage.JavaScript => $"`{IrText.AsWritten(name)}` has no declared type and is worked out as a number, so it is taken to be a whole number - a fraction, NaN or an infinity is not covered",
                    _ => $"`{IrText.AsWritten(name)}` has no declared type and is worked out as a number, so it is taken to be one",
                });

            var changedByTheLoop = _changedByTheLoop.Select(name => $"`{IrText.AsWritten(name)}`").ToHashSet(StringComparer.Ordinal);
            var asked = ruledOut.SelectMany(r => r.Way.Asked.SelectMany(c => c.Term.Symbols).Distinct().Select(id => r.Symbols[id])).ToList();
            foreach (var value in asked.Where(symbol => symbol.Origin == SymbolOrigin.Outside && !changedByTheLoop.Contains(symbol.Describes)).Select(symbol => symbol.Describes).Distinct())
                said.Add($"{value} is taken to be any value, as Axiom does not follow what gives it here");

            if (asked.Any(symbol => symbol.Origin == SymbolOrigin.Approximation))
                said.Add("A product of two unknowns, or a division by one, is taken to be any value - more values than it can really have, so a proof still holds");

            if (outcome == ProofOutcome.Proven && !IsPython && parts.Sum(p => p.Report.SumsWatched) > 0)
                said.Add($"Every sum on the ways to it was checked not to pass the limits of {LanguageName}'s whole numbers");
            if (outcome == ProofOutcome.Proven && IsPython)
                said.Add("Python's whole numbers have no limits, so no sum can overflow");

            said.Add("It shows what holds each time it is reached - not that the function always gets there, or always finishes");
            return said;
        }

        // ---- saying constraints ----

        /// <summary>A constraint in the program's names, its positive side on the left: "`b` &gt; `a`", "`n` &lt;= 3".</summary>
        private static string Readable(Constraint constraint, SymbolTable symbols)
        {
            var term = constraint.Term;
            var left = new List<string>();
            var right = new List<string>();

            foreach (var (id, coefficient) in term.Coefficients)
            {
                var name = symbols[id].Describes;
                var size = coefficient.Sign < 0 ? -coefficient : coefficient;
                var part = size == Rational.One ? name : $"{size}·{name}";
                (coefficient.Sign > 0 ? left : right).Add(part);
            }

            if (term.Constant.Sign > 0) left.Add(term.Constant.ToString());
            if (term.Constant.Sign < 0) right.Add((-term.Constant).ToString());

            var leftSaid = left.Count == 0 ? "0" : string.Join(" + ", left);
            var rightSaid = right.Count == 0 ? "0" : string.Join(" + ", right);
            var relation = constraint.Relation switch
            {
                Solver.Relation.LessOrEqual => "<=",
                Solver.Relation.Less => "<",
                Solver.Relation.Equal => "==",
                _ => "!=",
            };

            return $"{leftSaid} {relation} {rightSaid}";
        }

        private static string Counted(int count, string thing) => $"{count} {thing}{(count == 1 ? "" : "s")}";

        private static string Listed(IReadOnlyList<string> items) =>
            items.Count == 1 ? items[0] : $"{string.Join(", ", items.Take(items.Count - 1))} and {items[^1]}";
    }
}
