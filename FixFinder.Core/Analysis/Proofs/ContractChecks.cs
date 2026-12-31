using FixFinder.Core.Analysis.Abstract;
using FixFinder.Core.Analysis.Checks;
using FixFinder.Core.Analysis.Flow;
using FixFinder.Core.Analysis.Ir;
using FixFinder.Core.Analysis.Symbolic;
using FixFinder.Core.Checking;

namespace FixFinder.Core.Analysis.Proofs;

/// <summary>
/// Contract validation across functions, for contracts a program declares explicitly - icontract or deal decorators, JML,
/// Code Contracts - and never contracts read from comments or names: a requirement no call can meet, and an override that
/// asks more of its callers than the method it overrides, or promises them less. Each is decided by the solver with
/// inputs to show it, and is reported only with those inputs. An override is compared only where its contracts stand
/// alone - Python's, unless icontract's DBC or deal's @inherit joins them; where they are joined with the inherited ones,
/// as JML and Code Contracts always join them, the override is held to the inherited promises by <see cref="PropertyProver"/>.
/// </summary>
public static class ContractChecks
{
    public const string FoundBy = "contract validation";

    private const int WrittenColumn = 1_000_000;

    public static IReadOnlyList<AnalysisFinding> Run(IrProgram program, ExplicitContracts contracts, Nesting nesting, IReadOnlySet<string> ownTypes)
    {
        if (!contracts.Any) return [];

        var findings = new List<AnalysisFinding>();

        foreach (var function in program.AllFunctions)
        {
            var declared = contracts.Of(function);
            if (declared.Requires.Count > 0 && declared.Requires.All(r => r.Condition is not null) && NeverMet(function, declared.Requires, program, nesting, ownTypes))
            {
                var written = string.Join(" and ", declared.Requires.Select(r => $"`{r.Written}`"));
                findings.Add(new AnalysisFinding("analysis-contract-impossible", declared.Requires[0].Span,
                    $"`{IrText.AsWritten(function.Name)}` requires {written} ({declared.Requires[0].DeclaredBy}), which no values can meet, so every call to it is refused",
                    Severity.Error, Confidence.Certain, FindingKind.Logic, FoundBy) { Function = function.FullName });
            }
        }

        foreach (var type in program.Language == SourceLanguage.Python ? program.Classes : [])
        {
            foreach (var method in type.Methods.Where(m => !m.IsStatic && !m.IsConstructor))
            {
                if (ExplicitContracts.Overridden(program, type, method) is not { } overridden) continue;
                var (baseClass, baseMethod) = overridden;
                var own = contracts.Of(method);
                var inherited = contracts.Of(baseMethod);

                // icontract's DBC joins an override's requirements to the inherited ones with or, and its promises with and,
                // so it compares nothing itself - except that it refuses, as the class is defined, an override adding
                // requirements to a method with none: there is nothing to join them to.
                if (contracts.IsBuiltOnDbc(type))
                {
                    if (own.Requires.Count > 0 && inherited.Requires.Count == 0)
                    {
                        var added = string.Join(" and ", own.Requires.Select(r => $"`{r.Written}`"));
                        findings.Add(new AnalysisFinding("analysis-contract-strengthened", own.Requires[0].Span,
                            $"`{type.Name}.{IrText.AsWritten(method.Name)}` requires {added}, but `{baseClass.Name}.{IrText.AsWritten(baseMethod.Name)}`, which it overrides, " +
                            $"requires nothing - and icontract will not let an override in a class built on icontract.DBC add requirements to a method with none, " +
                            $"so defining `{type.Name}` raises TypeError",
                            Severity.Error, Confidence.Certain, FindingKind.Runtime, FoundBy) { Function = method.FullName, Raises = ["TypeError"] });
                    }

                    continue;
                }

                if (contracts.InheritsContracts(method)) continue;

                if (own.Requires.Count > 0 && own.Requires.All(r => r.Condition is not null) && inherited.Requires.All(r => r.Condition is not null) &&
                    Refuted(method, baseMethod, assumed: inherited.Requires, assumedAreOwn: false, asserted: own.Requires, program, nesting, ownTypes) is { } refused)
                {
                    var asked = string.Join(" and ", own.Requires.Select(r => $"`{r.Written}`"));
                    var baseAsks = inherited.Requires.Count == 0 ? "asks nothing" : $"asks only {string.Join(" and ", inherited.Requires.Select(r => $"`{r.Written}`"))}";
                    findings.Add(new AnalysisFinding("analysis-contract-strengthened", own.Requires[0].Span,
                        $"`{type.Name}.{IrText.AsWritten(method.Name)}` requires {asked}, more than `{baseClass.Name}.{IrText.AsWritten(baseMethod.Name)}`, which {baseAsks}: " +
                        $"when {Said(refused)}, a call meets what `{baseClass.Name}` asks but not what `{type.Name}` asks - and code written for `{baseClass.Name}` knows only what " +
                        $"`{baseClass.Name}` asks, so it can give a `{type.Name}` values its own requirement rules out",
                        Severity.Warning, Confidence.Certain, FindingKind.Logic, FoundBy) { Function = method.FullName, Witness = Said(refused) });
                }

                if (inherited.Ensures.Count > 0 && inherited.Ensures.All(e => e.Condition is not null) && own.Ensures.All(e => e.Condition is not null) && own.Ensures.Count > 0 &&
                    Refuted(method, baseMethod, assumed: own.Ensures, assumedAreOwn: true, asserted: inherited.Ensures, program, nesting, ownTypes) is { } weaker)
                {
                    var promised = string.Join(" and ", own.Ensures.Select(e => $"`{e.Written}`"));
                    var basePromises = string.Join(" and ", inherited.Ensures.Select(e => $"`{e.Written}`"));
                    findings.Add(new AnalysisFinding("analysis-contract-weakened", own.Ensures[0].Span,
                        $"`{type.Name}.{IrText.AsWritten(method.Name)}` promises {promised}, less than `{baseClass.Name}.{IrText.AsWritten(baseMethod.Name)}` promises ({basePromises}): " +
                        $"when {Said(weaker)}, what `{type.Name}` promises allows a result that what `{baseClass.Name}` promises rules out, so it no longer guarantees what code written for `{baseClass.Name}` relies on",
                        Severity.Warning, Confidence.Certain, FindingKind.Logic, FoundBy) { Function = method.FullName, Witness = Said(weaker) });
                }
            }
        }

        return findings;
    }

    /// <summary>A witness as the finding says it, with the value a promise is about called the result rather than by Axiom's own name for it.</summary>
    private static string Said(Witness witness) => witness.ToString().Replace($"`{ContractText.ResultName}`", "the result", StringComparison.Ordinal);

    /// <summary>Whether no values of a function's parameters meet all of its requirements: asserting that they are not all met can never fail.</summary>
    private static bool NeverMet(IrFunction function, IReadOnlyList<DeclaredCondition> requires, IrProgram program, Nesting nesting, IReadOnlySet<string> ownTypes)
    {
        var at = new SourceSpan(function.Span.File, function.Span.Line, WrittenColumn);
        var allMet = requires.Select(r => r.Condition!).Aggregate((left, right) => new Binary(at, BinaryOperator.And, left, right));
        var asking = function with { Body = [new AssertThat(at, new Unary(at, UnaryOperator.Not, allMet), null)] };
        var (report, search) = Follow(asking, at, program, nesting, ownTypes, function);
        return report.Complete && search is { CanFail: false, Inexact: null } && search.RuledOut.All(way => way.Inexact is null && way.PastLimits is null) && search.RuledOut.Count > 0;
    }

    /// <summary>
    /// Values for which every condition <paramref name="assumed"/> holds and some condition <paramref name="asserted"/> does not,
    /// with the overriding method's parameters named as the overridden one names them; null when there are none, or when
    /// they cannot be shown with inputs that can be trusted.
    /// </summary>
    /// <param name="assumedAreOwn">Whether the assumed conditions are the overriding method's - written in its parameters' names - rather than the overridden one's.</param>
    private static Witness? Refuted(IrFunction method, IrFunction baseMethod, IReadOnlyList<DeclaredCondition> assumed, bool assumedAreOwn,
        IReadOnlyList<DeclaredCondition> asserted, IrProgram program, Nesting nesting, IReadOnlySet<string> ownTypes)
    {
        var renames = method.Parameters.Zip(baseMethod.Parameters).Where(pair => pair.First.Name != pair.Second.Name)
            .ToDictionary(pair => pair.First.Name, pair => pair.Second.Name, StringComparer.Ordinal);
        var rename = new IrRewrite(expression => expression is Name { Identifier: var name } && renames.TryGetValue(name, out var renamed) ? new Name(expression.Span, renamed) : expression);

        Expr InBaseNames(DeclaredCondition condition, bool isOwn) => isOwn ? rename.Expression(condition.Condition!) : condition.Condition!;

        var at = new SourceSpan(baseMethod.Span.File, baseMethod.Span.Line, WrittenColumn);
        var body = new List<Stmt>();
        foreach (var condition in assumed)
            body.Add(new If(at, new Unary(at, UnaryOperator.Not, InBaseNames(condition, assumedAreOwn)), [new Return(at, null)], []));
        var allAsserted = asserted.Select(c => InBaseNames(c, !assumedAreOwn)).Aggregate((left, right) => new Binary(at, BinaryOperator.And, left, right));
        body.Add(new AssertThat(at, allAsserted, null));

        var parameters = baseMethod.Parameters.ToList();
        if (assumed.Concat(asserted).Any(c => IrWalk.Within(c.Condition!).Any(e => e is Name { Identifier: ContractText.ResultName })))
            parameters.Add(new IrParameter(at, ContractText.ResultName, baseMethod.ReturnType));

        var asking = baseMethod with { Parameters = parameters, Body = body, Owner = null, IsStatic = true };
        var (report, search) = Follow(asking, at, program, nesting, ownTypes, baseMethod);
        return search is { CanFail: true, Witness: { IsComplete: true } witness, Untrusted: null, Inexact: null } ? witness : null;
    }

    private static (SymbolicReport Report, AssertionSearch? Search) Follow(IrFunction asking, SourceSpan assertion, IrProgram program, Nesting nesting,
        IReadOnlySet<string> ownTypes, IrFunction original)
    {
        var graph = CfgBuilder.Build(asking);
        var locals = IrWalk.LocalNames(asking, assigningDeclares: program.Language.AssigningDeclares());
        var report = new SymbolicExecutor(graph, program.Language, locals, nesting.Volatile(original), AbstractChecks.DeclaredTypes(asking))
        {
            KeepsProofs = true,
            Addresses = HandedAddresses.Of(asking, program),
            OwnTypes = ownTypes,
        }.Explore();
        return (report, report.Assertions.GetValueOrDefault(assertion));
    }
}
