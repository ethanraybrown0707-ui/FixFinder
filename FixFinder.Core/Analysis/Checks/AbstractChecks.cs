using System.Globalization;
using System.Numerics;
using System.Text.RegularExpressions;
using FixFinder.Core.Analysis.Abstract;
using FixFinder.Core.Analysis.Flow;
using FixFinder.Core.Analysis.Frontends;
using FixFinder.Core.Analysis.Ir;
using FixFinder.Core.Analysis.Slicing;
using FixFinder.Core.Analysis.Symbolic;
using FixFinder.Core.Checking;
using FixFinder.Core.LocalFixes;

namespace FixFinder.Core.Analysis.Checks;

/// <summary>Contradictions and unsafe operations, found by running each function on abstract values.</summary>
public static partial class AbstractChecks
{
    public const string FoundBy = "abstract interpretation";

    /// <summary>How many times the functions' summaries are worked out again from each other's; enough for a chain of calls.</summary>
    internal const int SummaryRounds = 3;

    /// <param name="cache">
    /// What earlier checks found in each function. A function whose code, and the code it depends on, is unchanged keeps
    /// what was found in it before; the rest are analysed afresh, and the checks across the whole program always run.
    /// </param>
    /// <param name="following">
    /// The limits on following each function's paths in this check, and what it came to: the work done, and the functions
    /// left at what abstract interpretation found. The usual limits when not given.
    /// </param>
    /// <param name="declared">
    /// The contracts the program declares explicitly - icontract, deal, JML, Code Contracts - whose requirements every call is
    /// checked against too; read from the program when not given.
    /// </param>
    /// <param name="elsewhere">
    /// For a program that is a part of a file read in parts, the functions written in its other parts: what the part's
    /// own give back is offered to them, the calls to theirs are asked for, and what theirs give back is used where known.
    /// </param>
    public static IReadOnlyList<AnalysisFinding> Run(IrProgram program, SourceText source, AnalysisCache? cache = null, PathFollowing? following = null,
        Proofs.ExplicitContracts? declared = null, MethodsElsewhere? elsewhere = null)
    {
        var findings = new List<AnalysisFinding>();
        following ??= new PathFollowing();
        var targets = new CallTargets(program);
        var effects = new Effects(program, targets);
        var leftAlone = new ArgumentsLeftAlone(program, targets);
        var ownTypes = program.Classes.Select(type => type.Name).ToHashSet(StringComparer.Ordinal);
        var summaries = new Dictionary<IrFunction, AbstractValue>(ReferenceEqualityComparer.Instance);
        var promises = new Dictionary<IrFunction, Promise>(ReferenceEqualityComparer.Instance);
        var contracts = new Dictionary<IrFunction, IReadOnlyList<Precondition>>(ReferenceEqualityComparer.Instance);
        declared ??= Proofs.ExplicitContracts.Read(program, source);
        // Nothing is followed of a variable that code written inside the function can change, as kept can be after run(names, kept.append):
        // a division by what it holds is looked at again as one by any other variable, which a test before it may have shown not to be 0.
        bool SettledByATestOfWhatOthersChange(AnalysisFinding division, Evaluator evaluator, ControlFlowGraph graph)
        {
            if (evaluator.Volatile.Count == 0 || Find(graph, division.Span) is not Binary { Right: var dividedBy }) return false;
            var changedByOthers = IrWalk.Names(dividedBy).Where(evaluator.Volatile.Contains).ToHashSet(StringComparer.Ordinal);
            if (changedByOthers.Count == 0) return false;

            var asItsOwn = evaluator.FollowingToo(changedByOthers);
            var divisors = new List<AbstractValue>();
            new FunctionChecks(graph, Fixpoint.Run(graph, asItsOwn, StartOf(graph.Function, asItsOwn)), asItsOwn, source, [], targets, effects, ContractsOf)
            {
                DivisionMade = (binary, divisor) =>
                {
                    if (binary.Span == division.Span) divisors.Add(divisor);
                },
            }.Run();

            return divisors.All(divisor => divisor.IsNumber && (divisor.SizeForgotten || !divisor.Number.Contains(0)));
        }

        IReadOnlyList<Precondition> ContractsOf(IrFunction callee) => contracts.TryGetValue(callee, out var known) ? known : contracts[callee] = Contracts.Of(callee, declared);

        // Built once for the program: which functions are written inside which is a fact about the whole program, and
        // working it out for each function separately reads the whole program once per function.
        var nesting = new Nesting(program);

        // The program's own functions that give back a file they have just opened, so a call to one opens a file at the caller.
        var elsewhereInTheProgram = Protocols.ElsewhereInTheProgram.Of(program, isAllOfIt: elsewhere is null);
        var openers = program.AllFunctions
            .Where(_ => !elsewhereInTheProgram.OpenIsItsOwn)
            .Select(function => (Function: function, Opener: Protocols.OpenerOf(function, program.Language)))
            .Where(each => each.Opener is not null)
            .ToDictionary(each => each.Function, each => each.Opener!, (IEqualityComparer<IrFunction>)ReferenceEqualityComparer.Instance);

        var constants = NumbersNamedOnce(program);
        var keys = cache is null ? null : AnalysisCache.KeysFor(program, source,
            elsewhereInTheProgram.InWords.Concat(constants.Select(constant => $"{constant.Key} is {constant.Value.ToString("R", CultureInfo.InvariantCulture)}")));
        var enumCases = EnumCases.Of(program);
        var functions = program.AllFunctions.Select(function =>
        {
            var locals = IrWalk.LocalNames(function, assigningDeclares: program.Language.AssigningDeclares());
            var evaluator = new Evaluator(program.Language)
            {
                Volatile = nesting.Volatile(function),
                Addresses = HandedAddresses.Of(function, program),
                Escaping = Scopes.Escaping(function),
                Locals = locals,
                Constants = constants,
                Within = function,
                DeclaredTypes = program.Language == SourceLanguage.Php ? WhileAsGiven(DeclaredTypes(function), function) : DeclaredTypes(function),
                OwnTypes = ownTypes,
                EnumCases = enumCases,
                References = References.Of(function, program.Language),
                CallReturns = call => targets.Resolve(call, function, locals) is { } target
                    ? !target.Overridable && summaries.TryGetValue(target.Function, out var returned) ? returned : null
                    : elsewhere is null ? null : GivenElsewhere(call, function, locals),
                LeavesArgumentAlone = (call, position) => leftAlone.LeavesAlone(call, position, function, locals),
                MayTakeSomethingFrom = (call, position) => leftAlone.MayTakeSomethingFrom(call, position, function, locals),
            };
            return (Function: function, Evaluator: evaluator, Graph: CfgBuilder.Build(function));
        }).ToList();

        // Summaries are only needed to analyse a function afresh; when every function was analysed before with the same
        // code, there is nothing to work them out for.
        var allKnown = keys is not null && functions.All(f => cache!.TryGet(keys[f.Function], canRefine: true, out _, out _));

        for (var round = 0; round < SummaryRounds && !allKnown; round++)
        {
            var changed = false;
            foreach (var (function, evaluator, graph) in functions.Where(f => Summarised(f.Function)))
            {
                var promised = Promised(graph, Fixpoint.Run(graph, evaluator, StartOf(function, evaluator)), evaluator);
                if (promised is null || summaries.TryGetValue(function, out var known) && known == promised.Summary) continue;
                summaries[function] = promised.Summary;
                promises[function] = promised;
                changed = true;
            }

            if (!changed) break;
        }

        // What each function a call names plainly gives back, offered to the other parts of a file read in parts when it says
        // more than the function's declared type does - which a call to code not read is taken to give anyway.
        if (elsewhere?.Offered is { } offer)
        {
            foreach (var (function, evaluator, _) in functions)
            {
                if (!summaries.TryGetValue(function, out var gives) || gives == evaluator.FromType(function.ReturnType)) continue;
                if (targets.KeyFromOtherParts(function) is { } key) offer(key, gives);
            }
        }

        // A call to a method the program does not hold, which another part may: asked for, and what it gives back used when known.
        AbstractValue? GivenElsewhere(Call call, IrFunction caller, IReadOnlySet<string> callerLocals)
        {
            if (targets.ElsewhereKey(call, caller, callerLocals) is not { } key) return null;
            elsewhere!.Asked?.Invoke(key);
            return elsewhere.Gives(key);
        }

        var (reused, analysed) = (0, 0);
        following.Functions = functions.Count;

        // First every function is read on its own, by abstract interpretation and the checks of one function - work that
        // grows with the code and has no limit - and only then are paths followed, function by function, while the solver's
        // work lasts: those with a mistake to settle first, then those with a step that can fail - a division, a call, a
        // look-up - and those with neither last. When the work does not run out, as in any course program, every function is
        // followed whatever the order; when it does, as in a file of thousands of functions, it is spent where it can settle
        // something rather than on whichever functions come first.
        var toFollow = new List<(IrFunction Function, Evaluator Evaluator, ControlFlowGraph Graph, List<AnalysisFinding>? Local, IReadOnlyList<AnalysisFinding>? Kept)>();
        following.Counted?.Invoke(PathFollowing.ReadingFunctions, 0, functions.Count);
        var functionsRead = 0;
        foreach (var (function, evaluator, graph) in functions)
        {
            following.ThrowIfStopped();
            following.Counted?.Invoke(PathFollowing.ReadingFunctions, functionsRead++, functions.Count);
            if (keys is not null && cache!.TryGet(keys[function], canRefine: true, out var before, out _))
            {
                findings.AddRange(before);
                following.FollowedBefore++;
                reused++;
                continue;
            }

            // Findings kept from a check that could not follow this function's paths are used again unless its paths can be
            // followed now; working them out again would give the same.
            if (keys is not null && cache!.TryGet(keys[function], canRefine: false, out var keptUnfollowed, out _))
            {
                toFollow.Add((function, evaluator, graph, null, keptUnfollowed));
                continue;
            }

            toFollow.Add((function, evaluator, graph, LocalFindings(function, evaluator, graph), null));
        }

        following.Counted?.Invoke(PathFollowing.ReadingFunctions, functions.Count, functions.Count);

        List<AnalysisFinding> LocalFindings(IrFunction function, Evaluator evaluator, ControlFlowGraph graph)
        {
            var fixpoint = Fixpoint.Run(graph, evaluator, StartOf(function, evaluator));
            var local = new List<AnalysisFinding>();
            new FunctionChecks(graph, fixpoint, evaluator, source, local, targets, effects, ContractsOf)
            {
                PromiseOf = promises.GetValueOrDefault,
                FollowedThoughDecorated = declared.OnlyContractDecorators,
                Openers = openers,
                ElsewhereInTheProgram = elsewhereInTheProgram,
                HandedOn = leftAlone,
            }.Run();
            return local;
        }

        // The work is shared out in two turns. In the first, each function that could settle something, in the order above,
        // may do an equal share of the work left among those still to be followed - so a function whose paths branch without
        // end stops at its share rather than taking the work every function after it needed, and a search needing less
        // leaves the rest to those after it. In the second, each function its share stopped is followed again from the
        // start, with all the work left up to what one function's search may do, while that is more than it had. The
        // functions that can settle nothing are followed last, each with what one function's search may do, as before.
        var ordered = toFollow.OrderBy(each => FollowingOrder(each.Function, each.Local ?? each.Kept!)).ToList();
        var settles = ordered.Select(each => FollowingCanSettle(each.Function, each.Local ?? each.Kept!)).ToList();
        following.StartFollowing(settles.Count(couldSettle => couldSettle));
        var read = new List<AnalysisFinding>?[ordered.Count];
        var refined = new IReadOnlyList<AnalysisFinding>?[ordered.Count];
        var followed = new bool[ordered.Count];
        var stoppedForShare = new bool[ordered.Count];
        var firstShare = new long[ordered.Count];
        var stillToFollow = following.CouldSettle;

        void FirstTurn(int at)
        {
            following.ThrowIfStopped();
            var (function, evaluator, graph, local, kept) = ordered[at];
            var canRefine = following.CanFollow();
            if (!canRefine) following.NotFollowed();
            if (!canRefine && kept is not null) return;

            read[at] = local ?? LocalFindings(function, evaluator, graph);
            if (!canRefine) return;

            firstShare[at] = settles[at] ? following.ShareAmong(stillToFollow--) : following.WholeSearch();
            refined[at] = SymbolicChecks.Refine(graph, evaluator, read[at]!, source, following).ToList();
            following.Followed(FollowingCanSettle(function, read[at]!));
            followed[at] = true;
            stoppedForShare[at] = following.LastStoppedForShare;
        }

        var functionsFollowed = 0;
        following.Counted?.Invoke(PathFollowing.FollowingFunctions, 0, ordered.Count);
        void FollowNext(int at)
        {
            FirstTurn(at);
            following.Counted?.Invoke(PathFollowing.FollowingFunctions, ++functionsFollowed, ordered.Count);
        }

        for (var at = 0; at < ordered.Count; at++)
            if (settles[at]) FollowNext(at);

        // Following a function again with no more work than it had would only follow the same paths again.
        var secondTurnsOutOfTime = 0;
        for (var at = 0; at < ordered.Count; at++)
        {
            if (!stoppedForShare[at]) continue;
            if (!following.CanFollow())
            {
                if (following.Work < following.MostWork) secondTurnsOutOfTime = stoppedForShare.Skip(at).Count(stopped => stopped);
                break;
            }

            if (following.WorkLeftForOneSearch <= firstShare[at]) continue;
            following.ThrowIfStopped();
            var (_, evaluator, graph, _, _) = ordered[at];
            following.Rest();
            refined[at] = SymbolicChecks.Refine(graph, evaluator, read[at]!, source, following).ToList();
            stoppedForShare[at] = following.LastStoppedForShare;
        }

        following.StoppedAtShareForTime = secondTurnsOutOfTime;
        following.StoppedAtShareForWork = stoppedForShare.Count(stopped => stopped) - secondTurnsOutOfTime;

        for (var at = 0; at < ordered.Count; at++)
            if (!settles[at]) FollowNext(at);

        following.EndSharing();

        for (var at = 0; at < ordered.Count; at++)
        {
            var (function, evaluator, graph, _, kept) = ordered[at];
            if (read[at] is null)
            {
                findings.AddRange(kept!);
                reused++;
                continue;
            }

            var uncaught = CaughtFailures.Uncaught(refined[at] ?? read[at]!, function, program, evaluator.DeclaredTypes)
                .Where(finding => finding.CheckId != "analysis-division-by-zero" || !SettledByTheCodeAround(finding, graph, nesting) && !SettledByATestOfWhatOthersChange(finding, evaluator, graph)).ToList();
            var found = WithSlices(graph, uncaught).Select(finding => finding with { Function = function.FullName }).ToList();
            findings.AddRange(found);
            analysed++;

            // One its share of the work stopped is kept as not followed, so a later check with work to spare follows it again.
            if (keys is not null) cache!.Store(keys[function], found, refined: followed[at] && !stoppedForShare[at]);
        }

        cache?.Finished(reused, analysed);

        findings = WithDivisionsNoCallMakesToldAsSuch(findings, program, functions, source, targets, effects, ContractsOf);

        findings.AddRange(EndlessRecursion.Find(
            functions.Select(f => (f.Function, f.Graph, f.Evaluator.Locals ?? (IReadOnlySet<string>)new HashSet<string>())), targets, program.Language, source,
            "following every way through each function, and the calls it makes"));

        findings.AddRange(OverwrittenBeforeRead.Find(program,
            functions.Select(f => (f.Function, f.Graph, f.Evaluator.Locals ?? (IReadOnlySet<string>)new HashSet<string>())),
            source, "following each value a variable is given to where it is read"));

        findings.AddRange(ReplacedEachTimeRound.Find(program, source, "following what each loop gives a variable that starts at 0"));
        findings.AddRange(InnerLoopSharesCounter.Find(program, "following which variable each loop counts with"));
        findings.AddRange(TwoTextsAtOnce.Find(program, source, "comparing the texts each test asks about").Where(found => !findings.Any(said => said.CheckId == found.CheckId && said.Span.Line == found.Span.Line)).ToList());
        findings.AddRange(DeclarationHidesOuter.Find(program, nesting, source, "following which variable each name means in each block"));

        findings.AddRange(FlagNeverSet.Find(program, functions.Select(f => f.Function), source,
            "following each flag from where it is set to where it is tested"));

        findings.AddRange(CountOutOfStep.Find(program, "comparing what each of a class's methods does to its fields"));

        findings.AddRange(OverrideBreaksBaseCall.Find(program, "following each call a class makes through self into the classes made from it"));

        findings.AddRange(ChangedBeforeRefusing.Find(program, "following what each method changes before it refuses"));

        findings.AddRange(CallerBeliefs.Find(program, "counting how the program's own callers use what each call gives back"));

        findings.AddRange(SameAnswerAlways.Find(program, functions.Select(f => f.Function), "reading every answer a yes-or-no function gives back"));

        findings.AddRange(new Concurrency(program, source).Check());
        findings.AddRange(new Taint(program, targets).Check());
        findings.AddRange(PerformanceChecks.Run(program, source));

        var runsOnlyIfReached = program.AllFunctions.SelectMany(function => function.RunsOnlyIfReached).ToList();

        return findings
            .Where(finding => !runsOnlyIfReached.Exists(part => EnclosingFunctions.Holds(part, finding.Span)))
            .GroupBy(f => (f.CheckId, f.Span.File, f.Span.Line))
            .Select(g => g.OrderBy(f => f.Confidence).First())
            .OrderBy(f => f.Span.File).ThenBy(f => f.Span.Line)
            .ToList();
    }

    /// <summary>
    /// The program's own constants that are numbers: names in capitals given a number written out, once, by the code at the
    /// top of a file or as a class's field, and nothing anywhere else.
    /// </summary>
    private static Dictionary<string, double> NumbersNamedOnce(IrProgram program)
    {
        var given = program.AllFunctions.SelectMany(function => IrWalk.Statements(function.Body).SelectMany(statement => statement switch
            {
                Assign { Target: Name { Identifier: var name }, Compound: null } assign => [(Name: name, Value: assign.Value, AtTheTop: function.Name == IrFunction.ModuleBody)],
                Declare { Initial: { } initial } declare => [(Name: declare.Variable, Value: initial, AtTheTop: function.Name == IrFunction.ModuleBody)],
                _ => IrWalk.GivenBy(statement).Select(name => (Name: name, Value: (Expr)new Name(statement.Span, name), AtTheTop: false)),
            }))
            .Where(each => IsNamedInCapitals(each.Name))
            .GroupBy(each => each.Name, StringComparer.Ordinal);

        return given
            .Where(each => each.Count() == 1 && each.First() is { AtTheTop: true, Value: Literal { Kind: LiteralKind.Integer or LiteralKind.Real } })
            .ToDictionary(each => each.Key, each => Convert.ToDouble(((Literal)each.First().Value).Value, CultureInfo.InvariantCulture), StringComparer.Ordinal);
    }

    private static bool IsNamedInCapitals(string name) =>
        name.Any(char.IsUpper) && name.Length > 1 && name.All(letter => char.IsUpper(letter) || letter == '_' || char.IsDigit(letter));

    /// <summary>
    /// Whether a division is by something of a function around this one's - n = len(data), data its own - that the outer
    /// function tests, and leaves on one way out of the test: if not data: raise. It ran before the inner function was made.
    /// </summary>
    private static bool SettledByTheCodeAround(AnalysisFinding division, ControlFlowGraph graph, Nesting nesting)
    {
        if (nesting.AroundIt(graph.Function).ToList() is not { Count: > 0 } around || Find(graph, division.Span) is not Binary { Right: var divisor }) return false;

        var locals = IrWalk.LocalNames(graph.Function);
        var from = IrWalk.Names(divisor).Where(name => !locals.Contains(name)).Concat(IrWalk.Statements(graph.Function.Body).OfType<Assign>()
            .Where(assign => assign.Target is Name { Identifier: var given } && IrWalk.Names(divisor).Contains(given))
            .SelectMany(assign => IrWalk.Names(assign.Value))).Where(name => !locals.Contains(name)).ToHashSet(StringComparer.Ordinal);
        if (from.Count == 0) return false;

        return around.Any(outer =>
        {
            var statements = IrWalk.Statements(outer.Body).ToList();
            var workedOutFrom = statements.OfType<Assign>().Where(assign => assign.Target is Name && IrWalk.Names(assign.Value).Any(from.Contains))
                .Select(assign => ((Name)assign.Target).Identifier).Concat(from).ToHashSet(StringComparer.Ordinal);
            return statements.OfType<If>().Any(test => IrWalk.Names(test.Condition).Any(workedOutFrom.Contains) &&
                                                       !(NeverReturning.ComesOutOf(test.Then) && NeverReturning.ComesOutOf(test.Else)));
        });
    }

    /// <summary>
    /// The order functions' paths are followed in: 0 for one with a mistake following its paths can settle - a division,
    /// a missing value, a look-up past the end or an empty list it may have - 1 for one with a step that can fail, 2 for one
    /// with neither, whose paths can settle nothing; each in the order the program has them.
    /// </summary>
    private static int FollowingOrder(IrFunction function, IReadOnlyList<AnalysisFinding> found) =>
        found.Any(finding => SymbolicChecks.CanSettle(finding.CheckId)) ? 0 : MayFailSomewhere(function) ? 1 : 2;

    /// <summary>Whether following a function's paths could settle or find anything: it has a mistake to settle or a step that can fail.</summary>
    private static bool FollowingCanSettle(IrFunction function, IReadOnlyList<AnalysisFinding> found) => FollowingOrder(function, found) < 2;

    /// <summary>
    /// Whether a function has a step that can fail whatever its values: a division or remainder, a look-up by index or key,
    /// a member of something that may be missing, a call, or a missing value written out.
    /// </summary>
    private static bool MayFailSomewhere(IrFunction function) =>
        IrWalk.Statements(function.Body).SelectMany(IrWalk.Expressions).SelectMany(IrWalk.Within).Any(expression => expression switch
        {
            Binary { Operator: BinaryOperator.Divide or BinaryOperator.FloorDivide or BinaryOperator.Modulo } => true,
            ElementAccess or Member or Call or NewObject => true,
            Literal { Kind: LiteralKind.Null } => true,
            _ => false,
        });

    /// <summary>How many calls to one function are followed into it before its division is left as found; more is not a course program's.</summary>
    private const int MostCallsFollowed = 20;

    /// <summary>
    /// A division a function makes by what its callers give it - sum(values) / len(values) - fails the program only when
    /// some call in it gives what makes the divisor zero. Each call the program makes to the function is followed into it
    /// with that call's own arguments; when none of them can make it zero, the finding stays - the function still does not
    /// check what it is given - but as a warning that says the program never gives it that, rather than as an error the
    /// program has. A function nothing calls, or one handed around as a value, keeps what was found as it was.
    /// </summary>
    private static List<AnalysisFinding> WithDivisionsNoCallMakesToldAsSuch(
        List<AnalysisFinding> findings, IrProgram program, List<(IrFunction Function, Evaluator Evaluator, ControlFlowGraph Graph)> functions,
        SourceText source, CallTargets targets, Effects effects, Func<IrFunction, IReadOnlyList<Precondition>> contractsOf)
    {
        const string division = "analysis-division-by-zero";

        var byName = functions.GroupBy(f => f.Function.FullName, StringComparer.Ordinal).ToDictionary(named => named.Key, named => named.First(), StringComparer.Ordinal);
        var dividing = findings.Where(f => f.CheckId == division && f.Function is { } name && byName.TryGetValue(name, out var found) &&
                                           found.Function.Name != IrFunction.ModuleBody && found.Function.Parameters.Count > 0)
            .Select(f => f.Function!).ToHashSet(StringComparer.Ordinal);
        if (dividing.Count == 0) return findings;

        var dividingNames = dividing.Select(name => byName[name].Function.Name).ToHashSet(StringComparer.Ordinal);

        bool CallsOneOfThem(IrFunction function) => IrWalk.Statements(function.Body).SelectMany(IrWalk.Expressions).SelectMany(IrWalk.Within).OfType<Call>()
            .Any(call => call.Callee is Name { Identifier: var called } && dividingNames.Contains(called) ||
                         call.Callee is Member { MemberName: var method } && dividingNames.Contains(method));

        // A list handed to a function is taken to be changed by it, and its length forgotten from the start; but one handed
        // only to those of these functions that change nothing they are given keeps its length up to each call.
        var changingNothing = dividing.Select(name => byName[name].Function)
            .Where(function => !effects.Of(function).Keys.Any(reached => reached.Kind == Effects.Reach.Parameter))
            .Select(function => function.Name)
            .ToHashSet(StringComparer.Ordinal);

        // What every call the program makes to those functions gives them, found by checking each function that calls one.
        var callsTo = dividing.ToDictionary(name => name, _ => new List<Dictionary<string, AbstractValue>?>(), StringComparer.Ordinal);
        foreach (var (function, evaluator, graph) in functions.Where(f => CallsOneOfThem(f.Function)))
        {
            var following = new Evaluator(evaluator.Language)
            {
                Volatile = evaluator.Volatile,
                Addresses = evaluator.Addresses,
                Escaping = Scopes.Escaping(function, changingNothing),
                Locals = evaluator.Locals,
                CallReturns = evaluator.CallReturns,
                LeavesArgumentAlone = evaluator.LeavesArgumentAlone,
                MayTakeSomethingFrom = evaluator.MayTakeSomethingFrom,
                Within = evaluator.Within,
                DeclaredTypes = evaluator.DeclaredTypes,
                OwnTypes = evaluator.OwnTypes,
                References = evaluator.References,
            };

            new FunctionChecks(graph, Fixpoint.Run(graph, following, StartOf(function, following)), following, source, [], targets, effects, contractsOf)
            {
                CallMade = (target, bound) =>
                {
                    if (callsTo.TryGetValue(target.Function.FullName, out var made)) made.Add(bound);
                },
            }.Run();
        }

        var handedAround = HandedAroundAsValues(program, dividingNames);

        bool NoCallMakesItZero(AnalysisFinding finding)
        {
            var callee = byName[finding.Function!];
            if (handedAround.Contains(callee.Function.Name) || callsTo[finding.Function!] is not { Count: > 0 and <= MostCallsFollowed } calls) return false;

            return calls.All(bound => bound is not null && NeverZero(callee, bound, finding.Span));
        }

        // The function run as one call runs it: a list it empties itself before dividing is still seen to be empty.
        bool NeverZero((IrFunction Function, Evaluator Evaluator, ControlFlowGraph Graph) callee, Dictionary<string, AbstractValue> bound, SourceSpan at)
        {
            var start = bound.Aggregate(StartOf(callee.Function, callee.Evaluator), (state, given) => callee.Evaluator.Store(state, given.Key, given.Value));
            var divisors = new List<AbstractValue>();

            new FunctionChecks(callee.Graph, Fixpoint.Run(callee.Graph, callee.Evaluator, start), callee.Evaluator, source, [], targets, effects, contractsOf)
            {
                DivisionMade = (binary, divisor) =>
                {
                    if (binary.Span == at) divisors.Add(divisor);
                },
            }.Run();

            // A division these arguments never reach is never by zero; one whose divisor cannot be bounded may be.
            return divisors.All(divisor => divisor is { IsNumber: true, Number: var range } && !range.IsTop && !range.Contains(0));
        }

        return findings.Select(finding => finding.CheckId == division && finding.Function is { } name && dividing.Contains(name) && NoCallMakesItZero(finding)
                ? finding with
                {
                    Severity = Severity.Warning,
                    Message = $"`{byName[name].Function.Name}` does not check what it is given: {finding.Message.TrimEnd('.')}. Every call this program " +
                              "makes to it gives it what keeps this from happening, so the program does not fail here",
                }
                : finding)
            .ToList();
    }

    /// <summary>The names of these functions the program uses as values - handed to sorted, stored, passed on - rather than calling.</summary>
    private static HashSet<string> HandedAroundAsValues(IrProgram program, IReadOnlySet<string> names)
    {
        // What a statement reads: the name an assignment or a loop gives a value to - a def, among them - is not a use of it.
        static IEnumerable<Expr> Read(Stmt statement) => statement switch
        {
            Assign assign => assign.Target is Name ? [assign.Value] : [assign.Value, .. IrWalk.Children(assign.Target)],
            ForEach loop => [loop.Items],
            _ => IrWalk.Expressions(statement),
        };

        var expressions = program.AllFunctions
            .SelectMany(function => IrWalk.Statements(function.Body))
            .SelectMany(Read)
            .SelectMany(IrWalk.Within)
            .ToList();

        var called = expressions.OfType<Call>().Select(call => call.Callee).ToHashSet(ReferenceEqualityComparer.Instance);

        return expressions
            .Where(expression => !called.Contains(expression))
            .Select(expression => expression switch
            {
                Name name => name.Identifier,
                Member member => member.MemberName,
                _ => null,
            })
            .OfType<string>()
            .Where(names.Contains)
            .ToHashSet(StringComparer.Ordinal);
    }

    /// <summary>Functions whose results a summary can stand for: not constructors, generators, async functions or top-level code.</summary>
    private static bool Summarised(IrFunction function) =>
        function is { IsConstructor: false, IsGenerator: false, IsAsync: false } && function.Name != IrFunction.ModuleBody &&
        function.ReturnType.Name != IrType.Nothing.Name;

    /// <summary>
    /// What a function promises it gives back: what it can return, joined over every way out, and the lines it returns on. A
    /// Python function that runs off its end returns None - unless the last thing it does is a call, which may well be one
    /// that always raises.
    /// </summary>
    private static Promise? Promised(ControlFlowGraph graph, Fixpoint fixpoint, Evaluator evaluator)
    {
        AbstractValue? joined = null;
        var returnLines = new SortedSet<int>();
        var (everyWayOutGivesAValue, returnsWithoutAValue) = (true, false);

        foreach (var block in graph.Blocks)
        {
            if (block.Terminator is not Leave leave) continue;

            var state = fixpoint.EntryOf(block.Id);
            foreach (var instruction in block.Instructions)
            {
                if (!state.IsReachable) break;
                state = evaluator.Apply(state, instruction);
            }

            if (!state.IsReachable) continue;

            AbstractValue value;
            if (leave.Value is { } returned)
            {
                value = evaluator.GivenBack(evaluator.Evaluate(returned, state));
                returnLines.Add(returned.Span.Line);
            }
            else if (evaluator.Language is SourceLanguage.Python or SourceLanguage.PowerShell or SourceLanguage.Php && !MayNotReturn(block.Instructions.LastOrDefault()))
            {
                value = AbstractValue.Null;
                returnsWithoutAValue = true;
            }
            else
            {
                // A way out that gives nothing the analysis can see - JavaScript's undefined, or a last call that may come
                // back after all - leaves what it gives open.
                everyWayOutGivesAValue = false;
                continue;
            }

            joined = joined is null ? value : joined.Join(value);
        }

        if (joined is not { IsImpossible: false, IsUnknown: false }) return null;

        // Whether it can give back nothing is decided by its own returns, before what it declares: a value each way out of it
        // gives that is known not to be nothing is a promise its callers can rely on. Anything less - a value whose
        // nothingness is not known, a way out that gives no value, a decorator that may change what calling it gives -
        // leaves it open, so a caller's own test for nothing can still succeed.
        var givesNothingNever = everyWayOutGivesAValue && joined.NullnessKnown && !joined.MayBeNull && !graph.Function.IsDecorated;

        joined = evaluator.AsDeclared(joined, graph.Function.ReturnType);
        var summary = joined.IsNull ? joined : joined.WithoutNull() with { NullnessKnown = givesNothingNever };
        return new Promise(joined, summary, givesNothingNever, returnLines.ToList(), returnsWithoutAValue);
    }

    /// <summary>A last call that may never come back: a function of the program's that could always raise, or exit.</summary>
    private static bool MayNotReturn(Instruction? last) =>
        last is EvaluateInstruction { Value: Call call } &&
        (call.Callee is Name { Identifier: var called } && !Evaluator.IsBuiltin(called) || call.CalleeName is "exit" or "quit" or "_exit" or "abort");

    /// <summary>Each finding with the lines that decide the value it is about, when more lines than its own do.</summary>
    private static IEnumerable<AnalysisFinding> WithSlices(ControlFlowGraph graph, IEnumerable<AnalysisFinding> findings)
    {
        ProgramSlicer? slicer = null;

        foreach (var finding in findings)
        {
            slicer ??= new ProgramSlicer(graph);
            var lines = slicer.LinesDeciding(finding.Span, Criterion(Find(graph, finding.Span), finding.CheckId));
            yield return lines.Count > 1 ? finding with { Slice = lines } : finding;
        }
    }

    /// <summary>The value a finding is about: the divisor, the thing used as an object, the collection taken from.</summary>
    private static IEnumerable<string> Criterion(Expr? at, string check) => (check, at) switch
    {
        ("analysis-division-by-zero", Binary division) => Variables(division.Right),
        ("analysis-null-used", Member member) => Variables(member.Target),
        ("analysis-null-used", ElementAccess element) => Variables(element.Target),
        ("analysis-null-used", MoreItems more) => Variables(more.Items),
        ("analysis-empty-collection", Call { Callee: Member member }) => Variables(member.Target),
        (_, { } expression) => Variables(expression),
        _ => [],
    };

    private static IEnumerable<string> Variables(Expr expression) => expression switch
    {
        Member { Target: Name { Identifier: "this" }, MemberName: var field } => [field],
        Name name => [name.Identifier],
        _ => IrWalk.Children(expression).SelectMany(Variables),
    };

    private static Expr? Find(ControlFlowGraph graph, SourceSpan at)
    {
        static Expr? Within(Expr expression, SourceSpan span) =>
            expression.Span == span ? expression : IrWalk.Children(expression).Select(child => Within(child, span)).FirstOrDefault(found => found is not null);

        IEnumerable<Expr> held = graph.Blocks.SelectMany(block => block.Instructions.SelectMany(instruction => instruction switch
        {
            AssignInstruction assign => new[] { assign.Target, assign.Value },
            EvaluateInstruction evaluate => [evaluate.Value],
            ForgetInstruction forget => forget.Parts,
            _ => [],
        }).Concat(block.Terminator switch
        {
            Branch branch => [branch.Condition],
            Leave { Value: { } value } => [value],
            Raise { Exception: { } thrown } => [thrown],
            _ => [],
        }));

        return held.Select(expression => Within(expression, at)).FirstOrDefault(found => found is not null);
    }

    /// <summary>The types of the parameters a function never gives another value: PHP holds a parameter to its type only as the function is called.</summary>
    private static Dictionary<string, IrType> WhileAsGiven(Dictionary<string, IrType> declared, IrFunction function)
    {
        foreach (var given in IrWalk.Statements(function.Body).SelectMany(statement => IrWalk.GivenBy(statement)
                     .Concat(IrWalk.Expressions(statement).SelectMany(IrWalk.Within).OfType<AssignValue>().Select(assigned => (assigned.Target as Name)?.Identifier ?? ""))))
            declared.Remove(given);
        return declared;
    }

    /// <summary>The type each name of a function is declared with, when it is declared with only one.</summary>
    internal static Dictionary<string, IrType> DeclaredTypes(IrFunction function) =>
        function.Parameters.Select(p => (p.Name, p.Type))
            .Concat(IrWalk.Statements(function.Body).OfType<Declare>().Select(d => (Name: d.Variable, d.Type)))
            .Where(d => !d.Type.IsUnknown)
            .GroupBy(d => d.Name)
            .Where(g => g.Select(d => d.Type).Distinct().Count() == 1)
            .ToDictionary(g => g.Key, g => g.First().Type, StringComparer.Ordinal);

    private static AbstractState StartOf(IrFunction function, Evaluator evaluator)
    {
        var state = AbstractState.Start;

        for (var i = 0; i < function.Parameters.Count; i++)
        {
            var parameter = function.Parameters[i];
            var value = i == 0 && function.Owner is not null && !function.IsStatic && evaluator.Language == SourceLanguage.Python
                ? AbstractValue.Of(ValueKind.Object)
                : parameter.Type.IsUnknown && evaluator.Language != SourceLanguage.Php ? AbstractValue.Unknown : evaluator.FromType(parameter.Type);

            if (parameter.Default is Literal { Kind: LiteralKind.Null }) value = value.Join(AbstractValue.Null);
            state = evaluator.Store(state, parameter.Name, value);
        }

        if (evaluator.Language != SourceLanguage.Python && function.Owner is not null && !function.IsStatic && function.Parameters is not [{ Name: "this" }, ..])
            state = state.With("this", Failures.ReceiverCanBeNothing(evaluator.Language)
                ? AbstractValue.Of(ValueKind.Object) with { NullnessKnown = false }
                : AbstractValue.Of(ValueKind.Object));

        return state;
    }

    private sealed partial class FunctionChecks(
        ControlFlowGraph graph, Fixpoint fixpoint, Evaluator evaluator, SourceText source, List<AnalysisFinding> findings, CallTargets targets, Effects effects,
        Func<IrFunction, IReadOnlyList<Precondition>> contractsOf)
    {
        private readonly Dictionary<SourceSpan, (bool CanBeTrue, bool CanBeFalse, BasicBlock Block, Branch Branch)> _conditions = [];

        /// <summary>What each test of a choice written with ?: - or Python's a if test else b - was found able to be, by its test's span.</summary>
        private readonly Dictionary<SourceSpan, (bool CanBeTrue, bool CanBeFalse, Conditional Choice)> _choices = [];

        /// <summary>
        /// Each test written as a value - given back, stored or passed on - that AnswerForEveryValue can work out, by its span,
        /// with whether every name it reads held only whole numbers, or for a name tested alone only true or false, wherever the
        /// test was reached.
        /// </summary>
        private readonly Dictionary<SourceSpan, (Expr Test, bool NamesFit)> _testsWrittenAsValues = [];

        /// <summary>The spans of the tests written as values said to give one answer for every value their names can have.</summary>
        private readonly HashSet<SourceSpan> _testsSaidAnswerForEveryValue = [];

        /// <summary>
        /// For each condition, the promise of one of the program's own functions that alone decides it, said - null where some
        /// way to the condition is not decided by one.
        /// </summary>
        private readonly Dictionary<SourceSpan, string?> _promisesBehind = [];

        /// <summary>What each of the program's own functions promises to give back, where that was worked out.</summary>
        public Func<IrFunction, Promise?>? PromiseOf { get; init; }

        /// <summary>
        /// Decorated functions a call is followed into all the same: those whose decorators only check the call - a contract
        /// library's - and change nothing it does. Any other decorator can, so a call to its function is not followed.
        /// </summary>
        public Func<IrFunction, bool>? FollowedThoughDecorated { get; init; }

        /// <summary>The program's own functions that give back a file they have just opened, which the caller must then close.</summary>
        public IReadOnlyDictionary<IrFunction, Protocols.Opener>? Openers { get; init; }

        /// <summary>What the rest of the program settles about each function's locks and files.</summary>
        public Protocols.ElsewhereInTheProgram? ElsewhereInTheProgram { get; init; }

        /// <summary>What the program's functions do to what they are handed, and to what they can reach without being handed it.</summary>
        public ArgumentsLeftAlone? HandedOn { get; init; }

        /// <summary>Told of each call to one of the program's own functions, with what its parameters get from here - null when that cannot be told.</summary>
        public Action<CallTarget, Dictionary<string, AbstractValue>?>? CallMade { get; init; }

        /// <summary>Told of each division, with the values its divisor can have here - null when it is not known to be a number.</summary>
        public Action<Binary, AbstractValue>? DivisionMade { get; init; }

        private bool IsPython => evaluator.Language == SourceLanguage.Python;

        /// <summary>The block and instruction being looked at; past the last instruction, the block's end.</summary>
        private (int Block, int Instruction) _at;

        private readonly Dictionary<(string Name, bool AndFields, bool AndPairs), FactsTogether?> _factsAbout = [];

        /// <summary>Whether some way here leaves a variable nothing, going by what holds together of the variables tested, then of the fields too, and then of which are the same.</summary>
        private bool CanBeNothing(string name) =>
            CanBeNothing(name, andFields: false, andPairs: false) && CanBeNothing(name, andFields: true, andPairs: false) && CanBeNothing(name, andFields: true, andPairs: true);

        private bool CanBeNothing(string name, bool andFields, bool andPairs)
        {
            if (!_factsAbout.TryGetValue((name, andFields, andPairs), out var facts)) _factsAbout[(name, andFields, andPairs)] = facts = FactsTogether.About(name, graph, fixpoint, evaluator, andFields, andPairs);
            return facts?.CanBeNothing(name, _at.Block, _at.Instruction, _testedWithin) != false;
        }

        /// <summary>The tests inside the value being looked through that came out one way for the part now looked at: the one of a != null ? a : b, for a and for b.</summary>
        private readonly List<(Expr Test, bool Holds)> _testedWithin = [];

        private void InspectWhere(Expr part, Expr test, bool holds, AbstractState state)
        {
            _testedWithin.Add((test, holds));
            Inspect(part, evaluator.Assume(state, test, holds));
            _testedWithin.RemoveAt(_testedWithin.Count - 1);
        }

        /// <summary>The program's own classes that are threads - class Worker extends Thread - whose objects start and join like one.</summary>
        private HashSet<string> ThreadClasses => _threadClasses ??= effects.Program.Classes
            .Where(c => c.Bases.Any(b => b is "Thread" or "threading.Thread"))
            .Select(c => c.Name)
            .ToHashSet(StringComparer.Ordinal);

        private HashSet<string>? _threadClasses;

        /// <summary>The opener a call runs, when it certainly runs one: a top-level or static function, not a method a class made from its own could replace.</summary>
        private Protocols.Opener? OpenerCalled(Call call) =>
            Openers is { Count: > 0 } known && targets.Resolve(call, graph.Function, evaluator.Locals ?? new HashSet<string>()) is { Overridable: false } target &&
            known.TryGetValue(target.Function, out var opener)
                ? opener
                : null;

        public void Run()
        {
            // What held before each step, for the checks that need a statement's state after the walk: which names share an object.
            var before = new Dictionary<SourceSpan, AbstractState>();

            foreach (var block in graph.Blocks)
            {
                var state = fixpoint.EntryOf(block.Id);
                if (!state.IsReachable) continue;

                _at = (block.Id, 0);
                foreach (var instruction in block.Instructions)
                {
                    before.TryAdd(instruction.Span, state);
                    if (instruction switch { AssignInstruction assign => assign.Value, EvaluateInstruction evaluate => evaluate.Value, _ => null } is { } value)
                        RecordTestsWrittenAsValues(value, state);
                    if (IsPhp && instruction is AssignInstruction { Target: not Name and var place } given)
                    {
                        CheckPhpWrite(place, state, given.Value is Binary { Left: var addedTo } && IrText.Of(addedTo) == IrText.Of(place) ? null : PhpNull.Assign);
                        Inspect(given.Value, state);
                    }
                    else
                    {
                        foreach (var expression in ExpressionsOf(instruction)) Inspect(expression, state);
                    }

                    if (IsPowerShell && instruction is AssignInstruction { Target: not Name and var written }) CheckPowerShellWrite(written, state);
                    state = evaluator.Apply(state, instruction);
                    _at = (block.Id, _at.Instruction + 1);
                    if (!state.IsReachable) break;
                }

                if (!state.IsReachable) continue;

                switch (block.Terminator)
                {
                    case Branch branch:
                        Inspect(branch.Condition, state);
                        RecordCondition(block, branch, state);
                        break;
                    case Leave { Value: { } returned }:
                        RecordTestsWrittenAsValues(returned, state);
                        Inspect(returned, state);
                        CheckReturnHint(returned, state);
                        break;
                    case Raise { Exception: { } raised }:
                        Inspect(raised, state);
                        break;
                }
            }

            ReportConditions();
            ReportEndlessLoops();
            new ChangedWhileLooping(graph, evaluator, before, targets, effects, Quote, findings.Add).Check();
            new Protocols(graph, evaluator.Language, Quote, (id, span, message, severity, confidence) => Report(id, span, message, severity, confidence, FindingKind.Logic),
                ThreadClasses, OpenerCalled, ElsewhereInTheProgram).Check();
            new ExceptionFlow(graph.Function, evaluator.Language, findings.Add).Check();
            new LoopReasoning(graph.Function, evaluator.Language, findings.Add).Check();
            new MemorySafety(graph, evaluator.Language, Quote, (id, span, message, severity, confidence) => Report(id, span, message, severity, confidence)).Check();
        }

        /// <summary>Loops whose condition nothing inside them can change: once they start, they never stop.</summary>
        private void ReportEndlessLoops()
        {
            var locals = (evaluator.Locals ?? new HashSet<string>()).Except(evaluator.Volatile).ToHashSet(StringComparer.Ordinal);

            foreach (var (loop, condition) in LoopBounds.NeverEnding(graph.Function, locals, evaluator.Addresses))
            {
                var tests = Leaves(condition).ToList();
                var head = graph.Blocks.FirstOrDefault(b => b.IsLoopHead && b.Terminator is Branch branch && tests.Contains(branch.Condition, ReferenceEqualityComparer.Instance));
                if (head is null) continue;

                var entry = fixpoint.EntryOf(head.Id);
                if (!entry.IsReachable || !evaluator.Assume(entry, condition, true).IsReachable) continue;
                if (HandedOn is { } handedOn && !evaluator.HoldsCopies && LoopBounds.MayChangeOutOfSight(loop, condition,
                        name => entry[name].IsOnly(ValueKind.Text) || evaluator.KeepsItsSize(name) || !evaluator.Escaping.Contains(name) && handedOn.IsItsOwn(name, graph.Function),
                        call => handedOn.ChangesNothing(call, graph.Function))) continue;

                var names = string.Join(" or ", IrWalk.Names(condition).Where(locals.Contains).Select(IrText.AsWritten).Distinct().Select(n => $"`{n}`"));
                Report("analysis-loop-never-ends", condition.Span, $"Nothing inside the loop changes {names}, so once `{Quote(condition)}` is true the loop never ends",
                    Severity.Error, Confidence.Likely, FindingKind.Logic);
            }
        }

        private static IEnumerable<Expr> Leaves(Expr condition) => condition switch
        {
            Unary { Operator: UnaryOperator.Not } negation => Leaves(negation.Operand),
            Binary { Operator: BinaryOperator.And or BinaryOperator.Or } both => Leaves(both.Left).Concat(Leaves(both.Right)),
            _ => [condition],
        };

        /// <summary>
        /// Names that only ever hold a value written into the code: a switch like debug = False, or a flag set to true
        /// where something is found. Whether such a name holds is the program's own business, not a mistake - and where
        /// a flag is set deep inside loops, following every value cannot always see how it gets there.
        /// </summary>
        private HashSet<string> Switches => _switches ??= IrWalk.Statements(graph.Function.Body)
            .Select(s => s switch
            {
                Assign { Target: Name name } assign => (Name: name.Identifier, Literal: assign is { Value: Literal, Compound: null }),
                Declare declare => (Name: declare.Variable, Literal: declare.Initial is Literal or null),
                _ => (Name: "", Literal: false),
            })
            .GroupBy(s => s.Name)
            .Where(g => g.Key.Length > 0 && g.All(s => s.Literal))
            .Select(g => g.Key)
            .ToHashSet(StringComparer.Ordinal);

        private HashSet<string>? _switches;

        /// <summary>Python never enforces a type hint, so checking a hinted parameter's type at run time is sensible, not redundant.</summary>
        private bool ChecksAHint(Expr condition) =>
            IsPython && condition is Call { Callee: Name { Identifier: "isinstance" }, Arguments: [{ Value: Name { Identifier: var checkedName } }, ..] } &&
            graph.Function.Parameters.Any(p => p.Name == checkedName && !p.Type.IsUnknown);

        private static IEnumerable<Expr> ExpressionsOf(Instruction instruction) => instruction switch
        {
            AssignInstruction assign => assign.Target is Name ? [assign.Value] : [assign.Value, assign.Target],
            EvaluateInstruction evaluate => [evaluate.Value],
            ForgetInstruction forget => forget.Parts,
            _ => [],
        };

        /// <param name="raises">The exception the failure raises, where the failing line alone does not show it.</param>
        private void Report(
            string id, SourceSpan span, string message, Severity severity, Confidence confidence, FindingKind kind = FindingKind.Runtime,
            IReadOnlyList<string>? raises = null) =>
            findings.Add(new AnalysisFinding(id, span, message, severity, confidence, kind, FoundBy) { Raises = raises });

        /// <summary>Whether a loop's range is one that ends before it starts, which stops a Swift program before the loop is reached.</summary>
        private bool StopsMakingItsRange(SourceSpan loop) => findings.Any(found => found.CheckId == Failures.RangeBackwards && found.Span.Line == loop.Line);

        private string Quote(Expr expression) =>
            (IsRust || IsKotlin || IsSwift) && IrText.Kept(expression) is { } kept ? kept : source.Of(expression.Span) is { Length: > 0 } text ? text : IrText.AsWritten(expression);

        /// <param name="asCallee">Whether this is what a call runs, which some languages allow on nothing.</param>
        private void Inspect(Expr expression, AbstractState state, bool asCallee = false)
        {
            if (IsRust) CheckRust(expression, state);
            if (IsKotlin) CheckKotlin(expression, state);
            if (IsSwift) CheckSwift(expression, state);
            switch (expression)
            {
                case Binary { Operator: BinaryOperator.And } both:
                    Inspect(both.Left, state);
                    InspectWhere(both.Right, both.Left, holds: true, state);
                    return;

                case Binary { Operator: BinaryOperator.Or } either:
                    Inspect(either.Left, state);
                    InspectWhere(either.Right, either.Left, holds: false, state);
                    return;

                case Conditional choice:
                    RecordChoice(choice, state);
                    Inspect(choice.Test, state);
                    InspectWhere(choice.WhenTrue, choice.Test, holds: true, state);
                    InspectWhere(choice.WhenFalse, choice.Test, holds: false, state);
                    return;

                // A comma list works out one value after another, so each is read as the assignments before it left the
                // variables: in (entry = {}, entry.hits = 0), entry is something by the time .hits is written.
                case Opaque { What: "one value then another", Parts.Count: 2 } list:
                    foreach (var value in OneAfterAnother(list))
                    {
                        Inspect(value, state);
                        state = evaluator.AfterAssignmentsIn(state, value);
                    }

                    return;

                case AssignValue { Target: not Name } stored when IsPhp:
                    if (stored.Value is Opaque { What: PhpForms.SetByTheCall }) return;
                    CheckPhpWrite(stored.Target, state, stored.Value is Binary ? null : PhpNull.Assign);
                    Inspect(stored.Value, state);
                    return;

                case Cast { Type.Name: var into, Value: Literal { Kind: LiteralKind.Text, Value: string text } } converted when IsPowerShell:
                    CheckTextMadeANumber(converted, into, text);
                    break;

                case Binary binary:
                    CheckDivision(binary, state);
                    CheckOverflow(binary, state);
                    CheckOperandTypes(binary, state);
                    break;

                case Member { Target: not Literal and var holder } when IsPhp:
                    CheckPhpNull(holder, expression, state, asCallee);
                    break;

                case ElementAccess { Target: var array } when IsPhp:
                    CheckPhpNull(array, expression, state, isCalled: false);
                    break;

                // C and C++ read through a pointer with * and ->, which the code itself shows better than a member name can.
                case Member member when member.Target is not Literal && !IsSpecialName(member.MemberName):
                    if (asCallee ? !Failures.NothingCanRunMethods(evaluator.Language) : Failures.ReadingAPropertyOfNothingFails(evaluator.Language))
                        CheckNotNull(member.Target, member, state,
                            evaluator.Language is SourceLanguage.C or SourceLanguage.Cpp ? $"reading `{Quote(member)}`"
                            : IsPowerShell ? $"calling `.{member.MemberName}()`"
                            : $"reading `.{member.MemberName}`");
                    break;

                case ElementAccess element:
                    if (!IsKotlin && !IsSwift) CheckNotNull(element.Target, element, state, "taking an item from it");
                    CheckIndex(element, state);
                    break;

                case Call call:
                    CheckCall(call, state);
                    break;

                case MoreItems more:
                    CheckIterable(more, state);
                    break;
            }

            foreach (var child in Children(expression))
                Inspect(child, state, asCallee: expression is Call call && ReferenceEquals(child, call.Callee));
        }

        /// <summary>
        /// The values of a comma list in the order they are worked out. a, b, c is read as (a, b), c, so the list is taken
        /// apart from the left, which keeps the work to one pass over a long list.
        /// </summary>
        private static List<Expr> OneAfterAnother(Opaque list)
        {
            var values = new List<Expr>();
            Expr earlier = list;
            while (earlier is Opaque { What: "one value then another", Parts: [var before, var after] })
            {
                values.Add(after);
                earlier = before;
            }

            values.Add(earlier);
            values.Reverse();
            return values;
        }

        private static bool IsSpecialName(string name) => name.Length > 4 && name.StartsWith("__", StringComparison.Ordinal) && name.EndsWith("__", StringComparison.Ordinal);

        private static IEnumerable<Expr> Children(Expr expression) => expression switch
        {
            Unary unary => [unary.Operand],
            Binary binary => [binary.Left, binary.Right],
            Call call => [call.Callee, .. call.Arguments.Select(a => a.Value)],
            Member member => [member.Target],
            ElementAccess element => [element.Target, element.Key],
            Slice slice => new[] { slice.Target, slice.Lower, slice.Upper, slice.Step }.OfType<Expr>(),
            NewObject created => created.Arguments.Select(a => a.Value),
            Cast cast => [cast.Value],
            CollectionLiteral collection => collection.Items.Concat(collection.Keys ?? []),
            AssignValue assigned => assigned.Target is Name ? [assigned.Value] : [assigned.Value, assigned.Target],
            MoreItems more => [more.Items],
            NextItem next => [next.Items],
            Opaque opaque => opaque.Parts,
            _ => [],
        };

        /// <summary>
        /// Whole-number arithmetic that passes what an int holds: two ints, each of a value the code shows, whose sum, difference
        /// or product is above 2,147,483,647 or below -2,147,483,648. Java and C# work it out as an int, and it wraps round -
        /// days * 24 * 60 * 60 * 1000 with days 365 gave 1471228928 in Java 21 and .NET 10, even stored in a long, as it is made
        /// a long only after it has wrapped. A sum written all in numbers is the logic check's in Java, and C#'s compiler
        /// refuses it (CS0220), so only arithmetic with a name in it is looked at here.
        /// </summary>
        /// <remarks>
        /// C and C++ leave what happens then undefined; gcc 13.2, building as FixFinder does, gave 1471228928 too, with no
        /// warning even with -Wall -Wextra. Go defines it: an int32 wraps round, and days as an int32 gave 1471228928, which
        /// neither go vet nor go build said anything of - Go's own int is 64 bits, and gave 31536000000.
        /// </remarks>
        private void CheckOverflow(Binary binary, AbstractState state)
        {
            if (evaluator.Language is not (SourceLanguage.Java or SourceLanguage.CSharp or SourceLanguage.C or SourceLanguage.Cpp or SourceLanguage.Go)) return;
            if (binary.Operator is not (BinaryOperator.Add or BinaryOperator.Subtract or BinaryOperator.Multiply)) return;
            if (!IsInt(binary.Left) || !IsInt(binary.Right) || !NamesSomething(binary)) return;

            var left = evaluator.Evaluate(binary.Left, state);
            var right = evaluator.Evaluate(binary.Right, state);
            if (!left.IsOnly(ValueKind.Integer) || !right.IsOnly(ValueKind.Integer) || !left.Number.IsExact || !right.Number.IsExact) return;

            var (first, second) = (new BigInteger(left.Number.Low), new BigInteger(right.Number.Low));
            var (exact, sign) = binary.Operator switch
            {
                BinaryOperator.Add => (first + second, "+"),
                BinaryOperator.Subtract => (first - second, "-"),
                _ => (first * second, "*"),
            };
            if (exact >= int.MinValue && exact <= int.MaxValue) return;

            var bits = ((exact % 4294967296) + 4294967296) % 4294967296;
            var wrapped = bits > int.MaxValue ? bits - 4294967296 : bits;
            var intNamed = evaluator.Language == SourceLanguage.Go ? "an int32" : "an int";
            var limit = exact > int.MaxValue ? $"the largest {intNamed} holds, 2,147,483,647" : $"the smallest {intNamed} holds, -2,147,483,648";

            // C and C++ leave what an int does past its limits undefined: what gcc, building as FixFinder does, was seen to do is said as that.
            var then = evaluator.Language switch
            {
                SourceLanguage.C => $"C leaves what happens then undefined, and gcc, building it as Axiom does, wraps it round to {Number(wrapped)}, with no error or warning",
                SourceLanguage.Cpp => $"C++ leaves what happens then undefined, and g++, building it as Axiom does, wraps it round to {Number(wrapped)}, with no error or warning",
                _ => $"so it wraps round to {Number(wrapped)}, with no error",
            };

            Report("analysis-integer-overflow", binary.Span,
                $"`{Quote(binary)}` is worked out as {intNamed}, and {Number(first)} {sign} {Number(second)} is {Number(exact)} - past {limit} - {then}",
                Severity.Error, Confidence.Certain, FindingKind.Logic);

            if (findings.Count > 0 && findings[^1].CheckId == "analysis-integer-overflow" && WidenedFirst(binary) is { } change)
                findings[^1] = findings[^1] with { Fix = change };
        }

        private static string Number(BigInteger value) => value.ToString("N0", CultureInfo.InvariantCulture);

        /// <summary>Whether arithmetic has a name in it - days * 24 - rather than numbers alone.</summary>
        private static bool NamesSomething(Expr expression) => expression switch
        {
            Name => true,
            Binary binary => NamesSomething(binary.Left) || NamesSomething(binary.Right),
            Unary unary => NamesSomething(unary.Operand),
            _ => false,
        };

        /// <summary>A whole number written with nothing after it - no L, U or LL, which make it another kind of number.</summary>
        [GeneratedRegex(@"^(?:0[xX][0-9a-fA-F_]+|[0-9][0-9_]*)$")]
        private static partial Regex PlainWholeNumber();

        /// <summary>
        /// Whether an expression is a 32-bit int: a whole number written with nothing after it that an int holds, a name declared
        /// a type the language works out as an int, or arithmetic on such ints. A long anywhere makes it a long.
        /// </summary>
        private bool IsInt(Expr expression) => expression switch
        {
            Literal { Kind: LiteralKind.Integer, Value: var value } number => PlainWholeNumber().IsMatch(Quote(number).Trim()) && FitsAnInt(value),
            Name { Identifier: var name } => evaluator.DeclaredTypes.TryGetValue(name, out var type) && WorkedOutAsAnInt(type.Name),
            Binary { Operator: BinaryOperator.Add or BinaryOperator.Subtract or BinaryOperator.Multiply } arithmetic => IsInt(arithmetic.Left) && IsInt(arithmetic.Right),
            Unary { Operator: UnaryOperator.Negate } negated => IsInt(negated.Operand),
            Cast { Type.Name: "int" or "Int32" } => true,
            _ => false,
        };

        private static bool FitsAnInt(object? value) => value switch
        {
            int => true,
            long whole => whole is >= int.MinValue and <= int.MaxValue,
            BigInteger whole => whole >= int.MinValue && whole <= int.MaxValue,
            double whole => whole is >= int.MinValue and <= int.MaxValue,
            _ => false,
        };

        /// <summary>
        /// The types each language works out as a 32-bit int: Java's and C#'s short and byte are made ints to work with, and so
        /// are C's short and char; Go reads its int32 as int, and works out its int16 and int8 as themselves. C's long is left
        /// out - 32 bits on Windows, 64 elsewhere - and so is every unsigned type, which wraps by a different rule.
        /// </summary>
        private bool WorkedOutAsAnInt(string type) => evaluator.Language switch
        {
            SourceLanguage.Go => type == "int",
            SourceLanguage.C or SourceLanguage.Cpp => type is "int" or "short" or "sbyte",
            _ => type is "int" or "short" or "byte" or "Int32" or "Int16",
        };

        /// <summary>
        /// The change that makes the arithmetic 64 bits from its first number, so each step after it is worked out in 64 bits
        /// and nothing wraps: in Java and C#, (long) before a name or L after a written number; in C and C++, (long long) or LL,
        /// as a long is 32 bits on Windows. In Go, int64(days) - only when every other part is a written number, which Go then
        /// takes as an int64 too: an int32 name beside an int64 is an error Go refuses to build.
        /// </summary>
        private LocalFix? WidenedFirst(Binary binary)
        {
            Expr first = binary;
            while (first is Binary { Operator: BinaryOperator.Add or BinaryOperator.Subtract or BinaryOperator.Multiply } inner) first = inner.Left;

            var span = first.Span;
            if (span.Line != binary.Span.Line || source.Line(span.File, span.Line) is not { } line || span.Column < 0 || span.Column >= line.Length) return null;

            var native = evaluator.Language is SourceLanguage.C or SourceLanguage.Cpp;
            var (cast, suffix, wide) = native ? ("(long long) ", "LL", "a long long") : ("(long) ", "L", "a long");
            var literalEnds = span.EndLine == span.Line && span.EndColumn > span.Column && span.EndColumn <= line.Length;

            var (changed, how) = (evaluator.Language, first) switch
            {
                (SourceLanguage.Go, Name) when literalEnds && OnlyNumbersBeside(binary, first) =>
                    (line[..span.Column] + "int64(" + line[span.Column..span.EndColumn] + ")" + line[span.EndColumn..], $"int64({Quote(first)})"),
                (SourceLanguage.Go, _) => (null, null),
                (_, Name) => (line[..span.Column] + cast + line[span.Column..], $"{cast.Trim()} before `{Quote(first)}`"),
                (_, Literal) when literalEnds => (line[..span.EndColumn] + suffix + line[span.EndColumn..], $"{suffix} after {Quote(first)}"),
                _ => (null, null),
            };
            if (changed is null) return null;

            var why = evaluator.Language == SourceLanguage.Go
                ? "An int64 holds whole numbers up to 9,223,372,036,854,775,807. Made an int64 from its first number, the written numbers after it are int64s too, so nothing wraps."
                : $"{char.ToUpperInvariant(wide[0])}{wide[1..]} holds whole numbers up to 9,223,372,036,854,775,807. Made {wide} from its first number, every step after it is worked out as {wide}, so nothing wraps.";

            return LocalFix.ReplaceLine("analysis-integer-overflow",
                $"Make it {(evaluator.Language == SourceLanguage.Go ? "an int64" : wide)} from the start: {how}", why, span.File, span.Line, changed);
        }

        /// <summary>Whether every part of the arithmetic but its first is a written number.</summary>
        private static bool OnlyNumbersBeside(Expr arithmetic, Expr first) => arithmetic switch
        {
            _ when ReferenceEquals(arithmetic, first) => true,
            Binary binary => OnlyNumbersBeside(binary.Left, first) && OnlyNumbersBeside(binary.Right, first),
            Literal => true,
            _ => false,
        };

        private void CheckDivision(Binary binary, AbstractState state)
        {
            if (binary.Operator is not (BinaryOperator.Divide or BinaryOperator.FloorDivide or BinaryOperator.Modulo)) return;

            var dividend = evaluator.Evaluate(binary.Left, state);

            // The left side runs first, where the language says which does: marks.Max() stops the program before marks.Count is divided by.
            var divisor = evaluator.Evaluate(binary.Right, evaluator.Language is SourceLanguage.Java or SourceLanguage.CSharp ? evaluator.AfterCalls(state, binary.Left) : state);
            DivisionMade?.Invoke(binary, divisor);
            if (IsPowerShell) CheckDividingByNothing(binary, dividend, divisor);
            if (!divisor.IsNumber) return;
            if (binary.Operator == BinaryOperator.Modulo && !dividend.IsNumber && !evaluator.WholeByType.BothSides(binary)) return;

            var integersOnly = evaluator.WholeByType.BothSides(binary) || Failures.WholeNumberDivision(evaluator.Language,
                dividend.IsOnly(ValueKind.Integer | ValueKind.Boolean), divisor.IsOnly(ValueKind.Integer | ValueKind.Boolean),
                dividend.IsOnly(ValueKind.Real), divisor.IsOnly(ValueKind.Real), binary.Left is Literal, binary.Right is Literal) ||
                IsPowerShell && divisor.IsOnly(ValueKind.Integer) && WholeWhenNothingIsWalked(binary);
            if (!IsPython && !integersOnly) return;

            var range = divisor.Number;
            var failure = Failures.DividingByZero(evaluator.Language, forWhatIsLeft: binary.Operator == BinaryOperator.Modulo);

            if (range.IsExact && range.Low == 0)
            {
                Report("analysis-division-by-zero", binary.Span,
                    $"`{Quote(binary.Right)}` is always 0 here, so `{Quote(binary)}` fails with {failure}", Severity.Error, Confidence.Certain);
            }
            else if (range.Contains(0) && !range.IsTop && !divisor.SizeForgotten && !range.StartsWhereItsTypeDoes && (range.Low == 0 || range.High == 0 || IsRust && MadeFromWhatStartsAtZero(binary.Right, state)) && binary.Right is not Literal && Followable(binary.Right) && !CountsWhatIsWalked(binary))
            {
                Report("analysis-division-by-zero", binary.Span,
                    $"`{Quote(binary.Right)}` can still be 0 here, so `{Quote(binary)}` can fail with {failure}", Severity.Error, Confidence.Possible);
            }
        }

        /// <summary>
        /// Whether a division is inside a loop over the very thing its divisor counts - <c>total = len(files)</c>, then
        /// <c>done / total</c> under <c>for file in files:</c>. The loop only goes round when there is something to go
        /// through, so the count is never 0 there.
        /// </summary>
        private bool CountsWhatIsWalked(Binary division)
        {
            if (division.Right is not Name { Identifier: var count }) return false;

            var given = IrWalk.Statements(graph.Function.Body).Select(s => s switch
            {
                Assign { Target: Name target } assigned when target.Identifier == count => (Set: true, Value: assigned.Compound is null ? assigned.Value : null),
                Declare { Initial: { } initial } declared when declared.Variable == count => (Set: true, Value: initial),
                _ => (Set: false, Value: null),
            }).Where(each => each.Set).ToList();

            return given is [{ Value: { } only }] && WhatIsMeasured(only) is { } counted &&
                   IrWalk.Statements(graph.Function.Body).OfType<ForEach>().Any(loop =>
                       IrText.Of(WhatIsWalked(loop.Items)) == IrText.Of(counted) && loop.Body.SelectMany(s => IrWalk.Statements([s])).Any(s => s.Span.Line <= division.Span.Line && s.Span.EndLine >= division.Span.Line));
        }

        /// <summary>What an expression gives the size of: files for len(files), files.Count and files.size().</summary>
        private static Expr? WhatIsMeasured(Expr size) => size switch
        {
            Call { Callee: Name { Identifier: "len" }, Arguments: [{ Value: var sized }] } => WhatIsWalked(sized),
            Member { Target: var sized, MemberName: "Count" or "Length" or "length" } => WhatIsWalked(sized),
            Call { Callee: Member { Target: var sized, MemberName: "size" or "length" or "Count" }, Arguments.Count: 0 } => WhatIsWalked(sized),
            _ => null,
        };

        /// <summary>What a loop goes through behind something that only passes on each item of it: list(files), enumerate(files), @($files).</summary>
        private static Expr WhatIsWalked(Expr items) => items switch
        {
            Call { Callee: Name { Identifier: "list" or "tuple" or "sorted" or "reversed" or "enumerate" }, Arguments: [{ Value: var inner }, ..] } => WhatIsWalked(inner),
            Opaque { What: PowerShellForms.ItemsOf or PowerShellForms.PipedIn, Parts: [var inner] } => WhatIsWalked(inner),
            _ => items,
        };

        /// <summary>Divisors built only from what this analysis can follow - names and sizes of names - so a guard on them is seen.</summary>
        private bool Followable(Expr expression) => expression switch
        {
            Name or Literal => true,
            Call { Callee: Name { Identifier: "len" }, Arguments: [{ Value: Name }] } => true,
            Member { Target: Name sized, MemberName: "length" or "Length" or "Count" } => IsOwnCollection(sized.Identifier),
            Call { Callee: Member { Target: Name sized, MemberName: "length" or "size" or "Count" }, Arguments.Count: 0 } => IsOwnCollection(sized.Identifier),
            Unary unary => Followable(unary.Operand),
            Binary binary => Followable(binary.Left) && Followable(binary.Right),
            Cast { Value: var made } when IsRust => Followable(made),
            Call { ReadsIn: ReadIn.Nothing, Arguments.Count: > 0 } => true,
            _ => false,
        };

        /// <summary>
        /// A collection the caller hands in, which can be empty, or one built here - not a copy of a field, whose size the
        /// class usually keeps above 0 on purpose.
        /// </summary>
        private bool IsOwnCollection(string name) =>
            graph.Function.Parameters.Any(p => p.Name == name) ||
            IrWalk.Statements(graph.Function.Body).Any(s => s switch
            {
                Declare { Initial: NewObject or CollectionLiteral } declare => declare.Variable == name,
                Assign { Target: Name target, Value: NewObject or CollectionLiteral } => target.Identifier == name,
                _ => false,
            });

        private void CheckOperandTypes(Binary binary, AbstractState state)
        {
            if (!IsPython) return;

            var left = evaluator.Evaluate(binary.Left, state);
            var right = evaluator.Evaluate(binary.Right, state);
            var text = left.IsOnly(ValueKind.Text) ? binary.Left : right.IsOnly(ValueKind.Text) ? binary.Right : null;
            var number = left.IsOnly(ValueKind.Integer | ValueKind.Real) ? binary.Left : right.IsOnly(ValueKind.Integer | ValueKind.Real) ? binary.Right : null;

            if (text is null || number is null || text == number) return;

            var action = binary.Operator switch
            {
                BinaryOperator.Add => "add",
                BinaryOperator.Subtract => "subtract",
                BinaryOperator.Less or BinaryOperator.LessOrEqual or BinaryOperator.Greater or BinaryOperator.GreaterOrEqual => "compare",
                _ => null,
            };

            if (action is null) return;

            Report("analysis-type-mismatch", binary.Span,
                $"`{Quote(text)}` is text and `{Quote(number)}` is a number, and Python cannot {action} them, so `{Quote(binary)}` fails with TypeError",
                Severity.Error, Confidence.Certain);
        }

        /// <param name="failsWith">What the use fails with, where that is not what using nothing always does.</param>
        private void CheckNotNull(Expr target, Expr use, AbstractState state, string doing, string? failsWith = null)
        {
            if (use is ElementAccess && Failures.NothingCanBeIndexed(evaluator.Language)) return;

            // $student.Name is $null where $student is, so calling a method on it fails for the same reason.
            if (IsPowerShell && target is Member { Target: var holder, MemberName: not ("Count" or "Length") } read && holder is Name or Member && !evaluator.IsATypeName(holder, state))
            {
                CheckNotNull(holder, use, state, $"`{Quote(read)}` is $null too, and {doing}", failsWith ?? Failures.UsingNothing(evaluator.Language, takingAnItem: use is ElementAccess));
                return;
            }

            var value = evaluator.Evaluate(target, state);
            if (value.MayBeNull && target is Name { Identifier: var used } && !CanBeNothing(used)) return;

            var none = Failures.Nothing(evaluator.Language, value.NothingIs);
            var failure = failsWith ?? Failures.UsingNothing(evaluator.Language, takingAnItem: use is ElementAccess);

            if (value.IsNull)
                Report("analysis-null-used", use.Span, $"`{Quote(target)}` is {none} here, so {doing} fails with {failure}", Severity.Error, Confidence.Certain);
            else if (value.MayBeNull)
                Report("analysis-null-used", use.Span, $"`{Quote(target)}` can be {none} here, so {doing} can fail with {failure}", Severity.Error, Confidence.Possible);
        }

        private void CheckIndex(ElementAccess element, AbstractState state)
        {
            var target = evaluator.Evaluate(element.Target, state);
            var key = evaluator.Evaluate(element.Key, state);

            if (!Failures.ReadingPastTheEndFails(evaluator.Language)) return;
            if (!target.IsOnly(ValueKind.List | ValueKind.Tuple | ValueKind.Text) || !key.IsOnly(ValueKind.Integer) || target.Length.IsEmpty) return;

            var length = target.Length;
            var ends = CppText.EndsInAZero(evaluator.Language) && target.IsOnly(ValueKind.Text) ? length.High + 1 : length.High;
            var tooBig = key.Number.Low >= ends;
            var tooSmall = IsPython ? key.Number.High < -length.High : key.Number.High < 0;
            if (!tooBig && !tooSmall) return;

            var size = length.IsExact ? $"has {length.Low} item{(length.Low == 1 ? "" : "s")}" : $"has at most {length.High} items";
            Report("analysis-index-out-of-range", element.Span,
                $"`{Quote(element.Target)}` {size} here, so `{Quote(element)}` asks for a position that does not exist - {Failures.OutsideOf(evaluator.Language, element.Target is Name { Identifier: var name } && evaluator.DeclaredTypes.TryGetValue(name, out var type) ? type : null).Failure}" +
                SharedWith(element.Target, state),
                Severity.Error, Confidence.Certain);
        }

        /// <summary>
        /// When other names hold the same list - b after b = a - a change made through one of them may be why this one is
        /// empty, and saying so turns a puzzling finding into an obvious one. The loop's own hidden copies are not named.
        /// </summary>
        private string SharedWith(Expr collection, AbstractState state)
        {
            if (collection is not Name { Identifier: var name }) return "";

            var others = state.AliasesOf(name).Where(other => !MadeNames.IsMade(other)).Order(StringComparer.Ordinal).ToList();
            if (others.Count == 0) return "";

            var named = string.Join(" and ", others.Select(other => $"`{IrText.AsWritten(other)}`"));
            var shown = IrText.AsWritten(name);
            return others.Count == 1
                ? $". {named} is the same list as `{shown}`, so a change made through {named} is made to `{shown}` too"
                : $". {named} are the same list as `{shown}`, so a change made through any of them is made to `{shown}` too";
        }

        private void CheckCall(Call call, AbstractState state)
        {
            if (targets.Resolve(call, graph.Function, evaluator.Locals ?? new HashSet<string>()) is { } target &&
                (!target.Function.IsDecorated || FollowedThoughDecorated?.Invoke(target.Function) == true) &&
                !(target.Function.Name.StartsWith("__", StringComparison.Ordinal) && target.Function.Name != "__init__"))
            {
                if (IsPython) CheckArguments(call, target);

                var bound = Bind(call, target, state);
                CallMade?.Invoke(target, bound);

                if (bound is not null)
                {
                    CheckContract(call, target, bound);
                    if (IsPython) CheckArgumentHints(call, target, bound);
                    if (IsPhp && !target.Overridable && !LeavesOutWhatIsNeeded(call, target)) CheckPhpTypes(call, target, bound);
                }
            }

            if (call.Callee is Member { Target: var owner, MemberName: var taking } && call.Arguments.Count == 0 && TakesAnItem(taking) is { } empty &&
                evaluator.Evaluate(owner, state) is var popped && popped.IsOnly(IsPowerShell ? ValueKind.Set : ValueKind.List))
            {
                if (popped.Length is { IsExact: true, Low: 0 })
                {
                    Report("analysis-empty-collection", call.Span, $"`{Quote(owner)}` is empty here, so `{Quote(call)}` fails with {empty}" + SharedWith(owner, state),
                        Severity.Error, Confidence.Certain);
                }
                // Empty on one way here and not on another - items = [], then an append only when a test passes: a size this
                // analysis knows the bounds of, from 0 to some number. One it knows nothing of - a list it was given - is not
                // reported, as nearly every pop would be.
                else if (popped.Length is { Low: 0, High: >= 1 } && !double.IsPositiveInfinity(popped.Length.High) && Followable(owner))
                {
                    Report("analysis-empty-collection", call.Span,
                        $"`{Quote(owner)}` can still be empty here, so `{Quote(call)}` can fail with {empty}" + SharedWith(owner, state),
                        Severity.Error, Confidence.Possible);
                }
            }

            if (IsPowerShell) CheckArrayKeepsItsSize(call, state);
            if (IsPhp) CheckPhpGivenNothing(call, state);
            if (!IsPython)
            {
                CheckParse(call);
                return;
            }

            if (call.Callee is not Name { Identifier: var function } || call.Arguments.Count == 0) return;

            var argument = call.Arguments[0].Value;
            var value = evaluator.Evaluate(argument, state);

            if (function == "len" && value.IsOnly(ValueKind.Integer | ValueKind.Real | ValueKind.Boolean))
                Report("analysis-type-mismatch", call.Span, $"`{Quote(argument)}` is a number, which has no length, so `{Quote(call)}` fails with TypeError",
                    Severity.Error, Confidence.Certain);

            if (function is "int" or "float" && argument is Literal { Kind: LiteralKind.Text, Value: string text } &&
                NumberText.Read(SourceLanguage.Python, text, whole: function == "int") is not NumberText.Reading.Reads and var reading)
                Report("analysis-not-a-number", call.Span, $"\"{text}\" {NotRead(reading, call)}, so `{Quote(call)}` fails with ValueError",
                    Severity.Error, Confidence.Certain);
        }

        /// <summary>
        /// Why a conversion refuses a text: it is no number at all; it has a fraction, which a whole-number conversion
        /// cannot take - int("1.5"); or it is a whole number written in a way the conversion does not read - int.Parse("1,000").
        /// </summary>
        private static string NotRead(NumberText.Reading reading, Call call) => reading switch
        {
            NumberText.Reading.NotWhole => "is not a whole number",
            NumberText.Reading.WrittenOtherwise => $"is not written the way `{IrText.AsWritten(call.Callee)}` reads a whole number",
            _ => "is not a number",
        };

        /// <summary>The error taking an item from an empty collection raises, for the calls that take one.</summary>
        private string? TakesAnItem(string method) => evaluator.Language switch
        {
            SourceLanguage.Python when method == "pop" => Failures.TakingFromEmpty(SourceLanguage.Python),
            SourceLanguage.CSharp when method is "Pop" or "Dequeue" or "Peek" or "First" or "Last" or "Single" => Failures.TakingFromEmpty(SourceLanguage.CSharp),
            SourceLanguage.PowerShell when method == "Pop" => "the error \"Stack empty.\"",
            SourceLanguage.PowerShell when method == "Dequeue" => "the error \"Queue empty.\"",
            SourceLanguage.PowerShell when method == "Peek" => Failures.TakingFromEmpty(SourceLanguage.PowerShell),
            SourceLanguage.Java when method is "pop" or "element" or "getFirst" or "getLast" or "removeFirst" or "removeLast" =>
                "a NoSuchElementException (EmptyStackException for a Stack)",
            SourceLanguage.Kotlin when method is "first" or "last" or "single" or "random" or "max" or "min" or "removeFirst" or "removeLast" => Failures.TakingFromEmpty(SourceLanguage.Kotlin),
            SourceLanguage.Swift when method is "removeFirst" or "removeLast" => Failures.TakingFromEmpty(SourceLanguage.Swift, method),
            _ => null,
        };

        /// <summary>int.Parse("abc") and Integer.parseInt("abc") - text that is written into the program and is not a number.</summary>
        private void CheckParse(Call call)
        {
            if (call.Callee is not Member { Target: Name { Identifier: var type }, MemberName: var method } ||
                call.Arguments is not [{ Value: Literal { Kind: LiteralKind.Text, Value: string text } }, ..]) return;

            var whole = (type, method) is ("int" or "long" or "short" or "Int32" or "Int64", "Parse") or ("Integer", "parseInt" or "valueOf") or ("Long", "parseLong" or "valueOf");
            var real = (type, method) is ("double" or "float" or "decimal" or "Double" or "Decimal", "Parse") or ("Double", "parseDouble" or "valueOf") or ("Float", "parseFloat");
            if (!whole && !real) return;

            if (IsPowerShell) CheckTextMadeANumber(call, type, text);
            if (evaluator.Language is not (SourceLanguage.CSharp or SourceLanguage.Java)) return;

            var reading = NumberText.Read(evaluator.Language, text, whole);
            if (reading == NumberText.Reading.Reads) return;

            var failure = evaluator.Language == SourceLanguage.CSharp ? "a FormatException" : "a NumberFormatException";
            Report("analysis-not-a-number", call.Span, $"\"{text}\" {NotRead(reading, call)}, so `{Quote(call)}` fails with {failure}",
                Severity.Error, Confidence.Certain);
        }

        /// <summary>Cross-function consistency in Python: a call must give a function exactly the arguments it takes.</summary>
        private void CheckArguments(Call call, CallTarget target)
        {
            if (call.Arguments.Any(a => a.Value is Opaque { What: IrWalk.Unpacked }) || NeverReturning.OnlySaysNotWrittenYet(target.Function)) return;

            var parameters = target.Parameters;
            var ordered = parameters.Where(p => p.Kind == ParameterKind.Normal).ToList();
            var positional = call.Arguments.Count(a => a.Name is null);
            var named = call.Arguments.Where(a => a.Name is not null).Select(a => a.Name!).ToList();
            var name = CalledName(target);
            var shown = Quote(call);

            if (positional > ordered.Count && parameters.All(p => p.Kind != ParameterKind.Rest))
            {
                var most = ordered.Count == ordered.Count(p => p.Default is null) ? $"{ordered.Count}" : $"at most {ordered.Count}";
                Report("analysis-wrong-arguments", call.Span, $"`{shown}` gives {Plural(positional, "argument")}, but `{name}` takes {most}", Severity.Error, Confidence.Certain);
                return;
            }

            foreach (var keyword in named)
            {
                if (ordered.Take(positional).Any(p => p.Name == keyword))
                {
                    Report("analysis-wrong-arguments", call.Span, $"`{shown}` gives `{keyword}` twice - once in order and once by name", Severity.Error, Confidence.Certain);
                    return;
                }

                if (!parameters.Any(p => p.Name == keyword && p.Kind is ParameterKind.Normal or ParameterKind.KeywordOnly) && parameters.All(p => p.Kind != ParameterKind.Keywords))
                {
                    Report("analysis-wrong-arguments", call.Span, $"`{shown}` names `{keyword}`, which `{name}` does not have", Severity.Error, Confidence.Certain);
                    return;
                }
            }

            var missing = ordered.Skip(positional).Concat(parameters.Where(p => p.Kind == ParameterKind.KeywordOnly))
                .Where(p => p.Default is null && !named.Contains(p.Name)).Select(p => $"`{IrText.AsWritten(p.Name)}`").ToList();
            if (missing.Count > 0)
                Report("analysis-wrong-arguments", call.Span, $"`{shown}` leaves out {string.Join(" and ", missing)}, which `{name}` needs", Severity.Error, Confidence.Certain);
        }

        private static string CalledName(CallTarget target) =>
            target.Function.Name == "__init__" && target.Function.Owner is { } made ? made : target.Function.Name;

        private static string Plural(int count, string noun) => $"{count} {noun}{(count == 1 ? "" : "s")}";

        /// <summary>The value each parameter of the called function gets, from the caller's own values; null when it cannot be told.</summary>
        private Dictionary<string, AbstractValue>? Bind(Call call, CallTarget target, AbstractState state)
        {
            if (call.Arguments.Any(a => a.Value is Opaque { What: "unpacked" })) return null;

            var parameters = target.Parameters;
            var ordered = parameters.Where(p => p.Kind == ParameterKind.Normal).ToList();
            var bound = new Dictionary<string, AbstractValue>(StringComparer.Ordinal);
            var position = 0;

            foreach (var argument in call.Arguments)
            {
                var name = argument.Name ?? (position < ordered.Count ? ordered[position++].Name : null);
                if (name is null) return null;
                bound[name] = evaluator.Evaluate(argument.Value, state);
            }

            foreach (var parameter in parameters.Where(p => !bound.ContainsKey(p.Name) && p.Kind is ParameterKind.Normal or ParameterKind.KeywordOnly))
                bound[parameter.Name] = parameter.Default is Literal given ? evaluator.Evaluate(given, AbstractState.Start) : AbstractValue.Unknown;

            return bound;
        }

        /// <summary>Contract-based verification: a call whose arguments certainly break what the called function checks for.</summary>
        private void CheckContract(Call call, CallTarget target, Dictionary<string, AbstractValue> bound)
        {
            var preconditions = contractsOf(target.Function);
            if (preconditions.Count == 0) return;

            var callee = new Evaluator(evaluator.Language)
            {
                Locals = target.Function.Parameters.Select(p => p.Name).ToHashSet(StringComparer.Ordinal),
                OwnTypes = evaluator.OwnTypes,
            };
            var state = bound.Aggregate(AbstractState.Start, (s, pair) => callee.Store(s, pair.Key, pair.Value));

            foreach (var precondition in preconditions)
            {
                if (callee.Assume(state, precondition.Failure, false).IsReachable) continue;

                if (precondition is { DeclaredBy: { } declaredBy, Written: { } written })
                {
                    Report("analysis-contract-broken", call.Span,
                        $"`{Quote(call)}` breaks what `{CalledName(target)}` requires: `{written}` ({declaredBy}) cannot hold for what it is given, {precondition.Consequence}",
                        Severity.Error, Confidence.Certain, precondition.RaisedWhenRun ? FindingKind.Runtime : FindingKind.Logic,
                        raises: precondition.RaisedWhenRun ? [precondition.Raises] : null);
                    return;
                }

                if (precondition.Takes is { } takes)
                {
                    Report("analysis-contract-broken", call.Span,
                        $"`{Quote(call)}` gives `{CalledName(target)}` what it refuses: {takes} ({Places.Line(precondition.Span, call.Span)}), so the call fails with {precondition.Raises}",
                        Severity.Error, Confidence.Certain, raises: [precondition.Raises]);
                    return;
                }

                var refused = precondition.Asserted is { } asserted ? $"when `{Quote(asserted)}` does not hold," : $"when `{Quote(precondition.Failure)}`";
                if (IsSwift)
                {
                    Report("analysis-contract-broken", call.Span, $"`{Quote(call)}` gives `{CalledName(target)}` what it refuses: {refused} the program stops there ({Places.Line(precondition.Span, call.Span)})",
                        Severity.Error, Confidence.Certain);
                    return;
                }

                if (precondition.StopsTheProgram)
                {
                    Report("analysis-contract-broken", call.Span,
                        $"`{Quote(call)}` gives `{CalledName(target)}` what it refuses: {refused} its assert stops the program " +
                        $"({Places.Line(precondition.Span, call.Span)}, unless NDEBUG is defined, which leaves asserts out)",
                        Severity.Error, Confidence.Certain, FindingKind.Runtime);
                    return;
                }

                Report("analysis-contract-broken", call.Span,
                    $"`{Quote(call)}` gives `{CalledName(target)}` what it refuses: {refused} it {(IsRust ? "panics" : $"{(IsPowerShell || IsPhp ? "throws" : "raises")} {Failures.Thrown(evaluator.Language, precondition.Raises)}")} ({Places.Line(precondition.Span, call.Span)})",
                    Severity.Error, Confidence.Certain, raises: [IsRust ? RustForms.Panic : precondition.Raises]);
                return;
            }
        }

        /// <summary>Type-driven checking: a Python hint the value given for it can never match.</summary>
        private void CheckArgumentHints(Call call, CallTarget target, Dictionary<string, AbstractValue> bound)
        {
            foreach (var parameter in target.Parameters)
            {
                if (!bound.TryGetValue(parameter.Name, out var value) || call.Arguments.All(a => a.Name != parameter.Name) &&
                    target.Parameters.Where(p => p.Kind == ParameterKind.Normal).Take(call.Arguments.Count(a => a.Name is null)).All(p => p.Name != parameter.Name)) continue;

                if (Clashes(value, parameter.Type) is { } what)
                {
                    Report("analysis-type-hint-broken", call.Span,
                        $"`{Quote(call)}` passes {what} for `{IrText.AsWritten(parameter.Name)}`, which `{CalledName(target)}` says is `{parameter.Type}`", Severity.Warning, Confidence.Likely, FindingKind.Logic);
                    return;
                }
            }
        }

        private void CheckReturnHint(Expr returned, AbstractState state)
        {
            if (IsPhp) CheckPhpReturn(returned, state);
            var hint = graph.Function.ReturnType;
            if (!IsPython || hint.IsUnknown || Clashes(evaluator.Evaluate(returned, state), hint) is not { } what) return;

            Report("analysis-type-hint-broken", returned.Span,
                $"`{graph.Function.Name}` says it returns `{(hint.Name == IrType.Nothing.Name ? "None" : hint)}`, but here it returns {what}", Severity.Warning, Confidence.Likely, FindingKind.Logic);
        }

        /// <summary>What the value is, when it is certainly none of the kinds the hint allows.</summary>
        private static string? Clashes(AbstractValue value, IrType hint)
        {
            ValueKind? allowed = hint.Name switch
            {
                "int" => ValueKind.Integer | ValueKind.Boolean,
                "float" => ValueKind.Integer | ValueKind.Real | ValueKind.Boolean,
                "str" => ValueKind.Text,
                "bool" => ValueKind.Boolean,
                "list" => ValueKind.List,
                "dict" => ValueKind.Dictionary,
                "set" or "frozenset" => ValueKind.Set,
                "tuple" => ValueKind.Tuple,
                "None" => ValueKind.Null,
                _ => null,
            };

            if (allowed is not { } kinds || value.IsUnknown || value.IsImpossible) return null;
            if (hint.Nullable) kinds |= ValueKind.Null;
            if ((kinds & (ValueKind.Integer | ValueKind.Real)) != 0) kinds |= ValueKind.Integer | ValueKind.Real | ValueKind.Boolean;
            if ((value.Kinds & kinds) != 0) return null;

            return value.Kinds switch
            {
                ValueKind.Null => "None",
                ValueKind.Text => "text",
                ValueKind.Integer or ValueKind.Real or (ValueKind.Integer | ValueKind.Real) => "a number",
                ValueKind.Boolean => "True or False",
                ValueKind.List => "a list",
                ValueKind.Dictionary => "a dictionary",
                ValueKind.Tuple => "a tuple",
                ValueKind.Set => "a set",
                _ => null,
            };
        }

        private void CheckIterable(MoreItems more, AbstractState state)
        {
            var items = evaluator.Evaluate(more.Items, state);
            var source = more.Items is Name { Identifier: var held } && MadeNames.IsMade(held) ? null : more.Items;
            var shown = source is null ? "what the loop goes through" : $"`{Quote(source)}`";

            if (items.IsNull && IsPhp)
                Report("analysis-null-used", more.Span, $"{shown} is null here, so {PhpNull.Walking.Does(shown)}", Severity.Warning, Confidence.Certain);
            else if (items.IsNull && !Failures.NothingCanBeWalked(evaluator.Language))
                Report("analysis-null-used", more.Span, $"{shown} is {Failures.Nothing(evaluator.Language)} here, so the loop cannot go through it",
                    Severity.Error, Confidence.Certain);
            else if (IsPython && items.IsOnly(ValueKind.Integer | ValueKind.Real | ValueKind.Boolean))
                Report("analysis-type-mismatch", more.Span, $"{shown} is a number, and a for loop cannot go through a number - TypeError",
                    Severity.Error, Confidence.Certain);
        }

        /// <summary>
        /// What a choice's test can be here, kept as a branch's condition is. A choice Axiom writes itself for ?? or ?. -
        /// x != null ? x : y - tests nothing the code wrote, and is left out: its test is given the choice's own span.
        /// </summary>
        private void RecordChoice(Conditional choice, AbstractState state)
        {
            if (!state.IsReachable || ReferenceEquals(choice.Test.Span, choice.Span)) return;

            var canBeTrue = evaluator.Assume(state, choice.Test, true).IsReachable;
            var canBeFalse = evaluator.Assume(state, choice.Test, false).IsReachable;
            _choices[choice.Test.Span] = _choices.TryGetValue(choice.Test.Span, out var seen)
                ? (seen.CanBeTrue || canBeTrue, seen.CanBeFalse || canBeFalse, seen.Choice)
                : (canBeTrue, canBeFalse, choice);
        }

        private void RecordCondition(BasicBlock block, Branch branch, AbstractState state)
        {
            var canBeTrue = evaluator.Assume(state, branch.Condition, true).IsReachable;
            var canBeFalse = evaluator.Assume(state, branch.Condition, false).IsReachable;

            _conditions[branch.Span] = _conditions.TryGetValue(branch.Span, out var seen)
                ? (seen.CanBeTrue || canBeTrue, seen.CanBeFalse || canBeFalse, seen.Block, seen.Branch)
                : (canBeTrue, canBeFalse, block, branch);

            var behind = PromiseBehind(branch.Condition, state);
            _promisesBehind[branch.Span] = _promisesBehind.TryGetValue(branch.Span, out var saidBefore) && saidBefore != behind ? null : behind;
        }

        /// <summary>
        /// Why a test of what one of the program's own functions gave back comes out one way only, when the function's promise
        /// alone decides it: the test compares a value written out with the call itself, or with a variable the function sets
        /// once, from the call, and that still holds just what the call gave. Null for any other test.
        /// </summary>
        private string? PromiseBehind(Expr condition, AbstractState state)
        {
            while (condition is Unary { Operator: UnaryOperator.Not, Operand: var negated }) condition = negated;
            if (PromiseOf is null || condition is not Binary { Operator: BinaryOperator.Equal or BinaryOperator.NotEqual or BinaryOperator.Is or
                    BinaryOperator.IsNot or BinaryOperator.Less or BinaryOperator.LessOrEqual or BinaryOperator.Greater or BinaryOperator.GreaterOrEqual } comparison)
                return null;

            var tested = IsWrittenOut(comparison.Right) ? comparison.Left : IsWrittenOut(comparison.Left) ? comparison.Right : null;
            var (call, setOn) = tested switch
            {
                Call direct => (direct, (int?)null),
                Name { Identifier: var name } when OnlySetting(name) is { } setting => (setting.Call, setting.Line),
                _ => (null, null),
            };

            if (call is null || targets.Resolve(call, graph.Function, evaluator.Locals ?? new HashSet<string>()) is not { Overridable: false } target ||
                PromiseOf(target.Function) is not { } promise || evaluator.Evaluate(tested!, state) != promise.Summary ||
                promise.Said(evaluator.Language) is not { } gives || promise.WhereSaid(evaluator.Language) is not { } where)
                return null;

            var callee = target.Function.Name;
            var promised = $"`{callee}` gives back {gives} - {where}";
            return setOn is { } line ? $"`{Quote(tested!)}` is what `{callee}` gave back on line {line}, and {promised}" : promised;
        }

        /// <summary>A value written out: a number, a text, true or false, None or null - or a number with a minus sign.</summary>
        private static bool IsWrittenOut(Expr expression) =>
            expression is Literal or Unary { Operator: UnaryOperator.Negate, Operand: Literal { Kind: LiteralKind.Integer or LiteralKind.Real } };

        /// <summary>
        /// The one statement in this function that sets a variable, when it sets it to what a call gives back: none of the
        /// function's parameters, loops, handlers, nor any other statement or function, sets it.
        /// </summary>
        private (Call Call, int Line)? OnlySetting(string name)
        {
            var function = graph.Function;
            if (function.Parameters.Any(parameter => parameter.Name == name) || evaluator.Volatile.Contains(name)) return null;

            var settings = IrWalk.Statements(function.Body).Where(statement => Sets(statement, name)).Take(2).ToList();
            return settings switch
            {
                [Assign { Target: Name, Value: Call call, Compound: null } setting] => (call, setting.Span.Line),
                [Declare { Initial: Call call } setting] => (call, setting.Span.Line),
                _ => null,
            };
        }

        private static bool Sets(Stmt statement, string name)
        {
            var bound = statement switch
            {
                Assign assign => IrWalk.Binds(assign.Target, name),
                Declare declare => declare.Variable == name,
                ForEach loop => IrWalk.Binds(loop.Target, name),
                Using { Variable: { } variable } => IrWalk.Binds(variable, name),
                Try attempt => attempt.Handlers.Any(handler => handler.Variable == name),
                OpaqueStmt opaque => opaque.MayAssign.Contains(name),
                _ => false,
            };

            return bound || IrWalk.Expressions(statement).SelectMany(IrWalk.Within).OfType<AssignValue>().Any(assigned => IrWalk.Binds(assigned.Target, name));
        }

        /// <summary>
        /// Keeps each test written as a value that AnswerForEveryValue can work out, with whether its names fit here. A choice's
        /// test is left to RecordChoice, and an if's or a loop's condition is a branch of its own, so neither is kept here.
        /// </summary>
        private void RecordTestsWrittenAsValues(Expr expression, AbstractState state)
        {
            switch (expression)
            {
                case Conditional choice:
                    RecordTestsWrittenAsValues(choice.WhenTrue, state);
                    RecordTestsWrittenAsValues(choice.WhenFalse, state);
                    return;

                case Binary { Operator: BinaryOperator.And or BinaryOperator.Or or BinaryOperator.Equal or BinaryOperator.NotEqual or BinaryOperator.Less
                        or BinaryOperator.LessOrEqual or BinaryOperator.Greater or BinaryOperator.GreaterOrEqual }
                    or Unary { Operator: UnaryOperator.Not } when AnswerForEveryValue.NamesRead(expression) is { } read:
                    var (numbers, truthValues) = read;
                    // A whole number cannot be NaN, nor change between two reads of one test unless something else changes it.
                    var fit = numbers.Concat(truthValues).All(name => !evaluator.Volatile.Contains(name) && !Switches.Contains(name) &&
                                                                      !IsConstantName(name)) &&
                              numbers.All(name => state[name].IsOnly(ValueKind.Integer | ValueKind.Boolean) && !state[name].OnlyAsArithmeticReadsIt) &&
                              truthValues.All(name => state[name].IsOnly(ValueKind.Boolean));
                    _testsWrittenAsValues[expression.Span] = _testsWrittenAsValues.TryGetValue(expression.Span, out var seen)
                        ? (seen.Test, seen.NamesFit && fit)
                        : (expression, fit);
                    return;
            }

            foreach (var child in Children(expression)) RecordTestsWrittenAsValues(child, state);
        }

        /// <summary>
        /// Says each test written as a value that gives one answer for every value its names can have - n > 0 || n < 10 given
        /// back is true whatever n is - on the line it is written on, where the mistake is: an or meant as an and, or the
        /// other way round, more often than not.
        /// </summary>
        private void ReportTestsWrittenAsValues()
        {
            foreach (var (span, (test, namesFit)) in _testsWrittenAsValues)
            {
                if (!namesFit || AnswerForEveryValue.Answer(test) is not { } answer || AnswerForEveryValue.NamesRead(test) is not { } read) continue;

                var (numbers, truthValues) = read;

                var names = numbers.Concat(truthValues).Select(name => $"`{IrText.AsWritten(name)}`").ToList();
                var named = names.Count == 1 ? names[0] : $"{string.Join(", ", names.Take(names.Count - 1))} and {names[^1]}";
                _testsSaidAnswerForEveryValue.Add(span);

                if (answer)
                    Report("analysis-always-true", span, $"`{Quote(test)}` is true for every value {named} can have, so it never gives false",
                        Severity.Warning, Confidence.Likely, FindingKind.Logic);
                else
                    Report("analysis-never-true", span, $"`{Quote(test)}` is false for every value {named} can have, so it never gives true",
                        Severity.Warning, Confidence.Likely, FindingKind.Logic);
            }
        }

        /// <summary>Whether a variable tested holds a test already said to give one answer for every value - said once, where it is written.</summary>
        private bool HoldsATestAlreadySaid(Expr condition) => TestHeld(condition) is { } held && _testsSaidAnswerForEveryValue.Contains(held.Test.Span);

        private void ReportConditions()
        {
            ReportTestsWrittenAsValues();

            foreach (var (span, (testedCanBeTrue, testedCanBeFalse, block, branch)) in _conditions)
            {
                if (testedCanBeTrue == testedCanBeFalse || IsDeliberateConstant(branch.Condition) || IsAskedForTheCompiler(branch.Condition) || IsNeededAnyway(branch.Condition, testedCanBeTrue) || IsBash && AsksAfterASetting(branch.Condition) ||
                    branch.Condition is Name { Identifier: var flag } && Switches.Contains(flag) || ChecksAHint(branch.Condition) ||
                    HoldsATestAlreadySaid(branch.Condition)) continue;

                // if not marks: is tested as marks, the two ways swapped; what is said is said of not marks, as written, and of
                // the code written under it - not of marks, and of the code after the if.
                var written = branch.WrittenAsNot;
                var (canBeTrue, guarded, unguarded) = written is null
                    ? (testedCanBeTrue, branch.WhenTrue, branch.WhenFalse)
                    : (testedCanBeFalse, branch.WhenFalse, branch.WhenTrue);
                var text = Quote((Expr?)written ?? branch.Condition);
                var failing = graph.Blocks[unguarded];
                var isAssert = failing.Instructions.Count == 0 && failing.Terminator is Raise { Exception: Opaque { What: "AssertionError" } };

                if (isAssert)
                {
                    if (!canBeTrue)
                        Report("analysis-assert-always-fails", span, $"`{text}` is never true here, so this assert always fails",
                            Severity.Error, Confidence.Certain, FindingKind.Logic);
                    continue;
                }

                if (branch.Condition is MoreItems) continue;

                // A loop's first test is the whole of its condition only where failing it leaves the loop: the a of a || b,
                // failing, goes on to test b, so a never true leaves the loop free to run.
                if (block.IsLoopHead)
                {
                    if (!canBeTrue && fixpoint.WayOutOf(block.Id)?.Target == unguarded && !StopsMakingItsRange(span))
                        // for (i in 5..1) asks nothing in words: what its test is written as is where the numbers end.
                        Report("analysis-loop-never-runs", span, branch.Condition is Binary { Left: Name counter, Right: var end } asked && end.Span == asked.Span
                                ? $"`{IrText.AsWritten(counter)}` would start {(asked.Operator is BinaryOperator.Less or BinaryOperator.Greater ? "at or past" : "past")} `{text}`, where the loop ends, so the loop never runs"
                                : $"`{text}` is already false when the loop is reached, so the loop never runs",
                            Severity.Warning, Confidence.Likely, FindingKind.Logic);
                    continue;
                }

                // A guard that only stops the program is written for what should never be; but one that asks an unsigned number whether it is
                // below 0 is there to catch a failure, and never does: if ((made = socket(...)) < 0) fail();
                var withoutASign = AskedIfBelowZero(branch.Condition);
                if (!canBeTrue && OnlyThrows(guarded) && withoutASign is null || canBeTrue && branch.TestsACase) continue;

                var because = (_promisesBehind.GetValueOrDefault(span) ?? TestHeldSaid(branch.Condition) ??
                    (!canBeTrue && withoutASign is { } unsigned ? $"`{IrText.AsWritten(unsigned)}` has a type that holds no number below 0" : null)) is { } reason ? $": {reason}" : "";
                if (!canBeTrue && SwitchedOn(branch) is { } given)
                    Report("analysis-never-true", span, $"{given} is never `{text}` here, so this case is never chosen",
                        Severity.Warning, Confidence.Likely, FindingKind.Logic);
                else if (!canBeTrue)
                {
                    // Code the b of a || b guards still runs where a is true.
                    var outcome = fixpoint.EntryOf(guarded).IsReachable ? "checking it changes nothing" : "the code it guards never runs";
                    Report("analysis-never-true", span, $"`{text}` can never be true here, so {outcome}{because}",
                        Severity.Warning, Confidence.Likely, FindingKind.Logic);
                }
                else
                    Report("analysis-always-true", span, $"`{text}` is always true here, so checking it changes nothing{because}",
                        Severity.Suggestion, Confidence.Likely, FindingKind.Logic);
            }

            foreach (var (span, (canBeTrue, canBeFalse, choice)) in _choices)
            {
                if (canBeTrue == canBeFalse || IsDeliberateConstant(choice.Test) || IsAskedForTheCompiler(choice.Test) || IsNeededAnyway(choice.Test, canBeTrue) || IsBash && AsksAfterASetting(choice.Test) ||
                    choice.Test is Name { Identifier: var flag } && Switches.Contains(flag) || ChecksAHint(choice.Test) ||
                    HoldsATestAlreadySaid(choice.Test)) continue;

                var text = Quote(choice.Test);
                var because = TestHeldSaid(choice.Test) is { } reason ? $": {reason}" : "";
                if (!canBeTrue)
                    Report("analysis-never-true", span, $"`{text}` can never be true here, so `{Quote(choice.WhenTrue)}` is never chosen{because}",
                        Severity.Warning, Confidence.Likely, FindingKind.Logic);
                else
                    Report("analysis-always-true", span, $"`{text}` is always true here, so `{Quote(choice.WhenFalse)}` is never chosen{because}",
                        Severity.Suggestion, Confidence.Likely, FindingKind.Logic);
            }
        }

        /// <summary>
        /// What a switch compares with the case a branch tests - its variable, or what it is given - or null for any other test. A
        /// case is written as its value alone, and the case above can still run into it.
        /// </summary>
        private string? SwitchedOn(Branch branch) => branch is { TestsACase: true, Condition: Binary { Operator: BinaryOperator.Equal } asked } && asked.Span == asked.Right.Span
            ? asked.Left is Name subject && source.Of(subject.Span) is { Length: > 0 } written && IrText.AsWritten(subject) == written ? $"`{written}`" : "What the switch is given"
            : null;

        /// <summary>
        /// What a variable tested holds, when the one statement in the function that sets it sets it to a test of its own -
        /// "it holds `n > 0 || n < 10`, from line 12" - so a finding about the variable says where its value was decided.
        /// </summary>
        private string? TestHeldSaid(Expr condition) =>
            TestHeld(condition) is { } held ? $"`{IrText.AsWritten(((Name)condition).Identifier)}` holds `{Quote(held.Test)}`, from line {held.Line}" : null;

        /// <summary>The test a variable tested holds, and the line that sets it, when the one statement in the function that sets it sets it to a test.</summary>
        private (Expr Test, int Line)? TestHeld(Expr condition)
        {
            if (condition is not Name { Identifier: var name } || graph.Function.Parameters.Any(parameter => parameter.Name == name) ||
                evaluator.Volatile.Contains(name))
                return null;

            var settings = IrWalk.Statements(graph.Function.Body).Where(statement => Sets(statement, name)).Take(2).ToList();
            var (held, line) = settings switch
            {
                [Assign { Target: Name, Value: var value, Compound: null } setting] => (value, setting.Span.Line),
                [Declare { Initial: { } value } setting] => (value, setting.Span.Line),
                _ => ((Expr?)null, 0),
            };

            var isATest = held is Unary { Operator: UnaryOperator.Not } or Binary
            {
                Operator: BinaryOperator.And or BinaryOperator.Or or BinaryOperator.Equal or BinaryOperator.NotEqual or BinaryOperator.Less
                or BinaryOperator.LessOrEqual or BinaryOperator.Greater or BinaryOperator.GreaterOrEqual,
            };
            return isATest ? (held!, line) : null;
        }

        /// <summary>The variable of a type without a sign that a test asks whether it is below 0, or that is given a value there and then asked.</summary>
        private string? AskedIfBelowZero(Expr condition)
        {
            if (condition is not Binary { Operator: BinaryOperator.Less, Left: var asked, Right: Literal { Value: 0L or 0 } }) return null;
            var name = (asked is AssignValue given ? given.Target : asked) is Name variable ? variable.Identifier : null;
            return name is not null && evaluator.DeclaredTypes.TryGetValue(name, out var type) && UnsignedNumbers.Bits(type.Name) is not null ? name : null;
        }

        /// <summary>Whether a branch does nothing but throw - a guard against the impossible, written on purpose.</summary>
        private bool OnlyThrows(int block)
        {
            var target = graph.Blocks[block];
            while (target.Instructions.Count == 0 && target.Terminator is Jump jump) target = graph.Blocks[jump.Target];
            return target.Terminator is Raise && target.Instructions.All(i => i is AssignInstruction or EvaluateInstruction { Value: NewObject or Call });
        }

        /// <summary>A name written all in capitals - DEBUG, MAX_TRIES - which holds a value chosen on purpose.</summary>
        private static bool IsConstantName(string name) => name.Length > 1 && name.All(c => char.IsUpper(c) || c == '_' || char.IsDigit(c));

        private static bool IsDeliberateConstant(Expr condition) => condition switch
        {
            Literal => true,
            Name { Identifier: var name } => IsConstantName(name),
            Unary { Operand: var inner } => IsDeliberateConstant(inner),
            _ => false,
        };
    }
}
