using FixFinder.Core.Analysis.Checks;
using FixFinder.Core.Analysis.Ir;

namespace FixFinder.Core.Analysis.Proofs;

/// <summary>
/// How an overriding method's contracts take in those of the method it overrides, as each form of contract defines it:
/// <list type="bullet">
/// <item>JML joins them as specification cases with <c>also</c>: any case's requires is enough to call it, and each case's
/// ensures must hold whenever that case's requires did.</item>
/// <item>Code Contracts passes requirements and promises down to every override, which keeps them all.</item>
/// <item>icontract does so only for classes built on icontract.DBC: an override's preconditions are joined to the inherited
/// ones with or, and its postconditions with and.</item>
/// <item>deal joins them only where @deal.inherit says so, in a way Axiom does not follow, so those contracts are not read.</item>
/// </list>
/// Everywhere else an override's contracts stand alone, and <see cref="ContractChecks"/> compares them with the inherited ones.
/// </summary>
public sealed partial class ExplicitContracts
{
    private readonly HashSet<IrFunction> _inheriting = new(ReferenceEqualityComparer.Instance);

    /// <summary>Methods and classes decorated with deal's @inherit, whose joined contracts Axiom does not follow.</summary>
    private readonly HashSet<IrFunction> _dealInherits = new(ReferenceEqualityComparer.Instance);

    private readonly HashSet<string> _dealInheritingClasses = new(StringComparer.Ordinal);

    private readonly HashSet<string> _builtOnDbc = new(StringComparer.Ordinal);

    /// <summary>Whether a Python class is built on icontract's DBC, which joins its methods' contracts with those they override.</summary>
    public bool IsBuiltOnDbc(IrClass type) => _builtOnDbc.Contains(type.Name);

    /// <summary>
    /// Whether a method's contracts were joined with those of the method it overrides, as its form of contract defines - so
    /// its own are not compared with the inherited ones as if they stood alone.
    /// </summary>
    public bool InheritsContracts(IrFunction method) => _inheriting.Contains(method);

    /// <summary>The method a method overrides: one of the same name and as many parameters in a class it inherits from, nearest first.</summary>
    internal static (IrClass Class, IrFunction Method)? Overridden(IrProgram program, IrClass type, IrFunction method)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal) { type.Name };
        var bases = new Queue<string>(type.Bases);

        while (bases.TryDequeue(out var baseName))
        {
            if (!seen.Add(baseName) || program.Classes.FirstOrDefault(c => c.Name == baseName) is not { } baseClass) continue;
            if (baseClass.Methods.FirstOrDefault(m => m.Name == method.Name && m.Parameters.Count == method.Parameters.Count && !m.IsStatic) is { } overridden)
                return (baseClass, overridden);
            foreach (var further in baseClass.Bases) bases.Enqueue(further);
        }

        return null;
    }

    /// <summary>
    /// Joins each overriding method's contracts with those it inherits, classes nearest the top first, so a method inherits
    /// what the method it overrides was itself given.
    /// </summary>
    private void Inherit(IrProgram program, SourceText source)
    {
        foreach (var type in program.Classes.OrderBy(c => InheritanceDepth(program, c, [])))
        {
            if (program.Language == SourceLanguage.Python && BuiltOnDbc(program, type, source, [])) _builtOnDbc.Add(type.Name);

            foreach (var method in type.Methods.Where(m => !m.IsStatic && !m.IsConstructor))
            {
                if (Overridden(program, type, method) is not { } overridden) continue;
                var inherited = InOwnNames(Of(overridden.Method), overridden.Method, method, $"`{overridden.Class.Name}.{IrText.AsWritten(overridden.Method.Name)}`");
                var own = Of(method);
                var inheritsAny = inherited.Requires.Count > 0 || inherited.Ensures.Count > 0;

                if (program.Language == SourceLanguage.Python && (_dealInherits.Contains(method) || _dealInheritingClasses.Contains(type.Name)))
                {
                    _functions[method] = Unread(new FunctionContracts([.. own.Requires, .. inherited.Requires], [.. own.Ensures, .. inherited.Ensures]),
                        "deal's @inherit joins it with the contracts of the method it overrides, in a way Axiom does not follow");
                    _inheriting.Add(method);
                    continue;
                }

                if (!inheritsAny) continue;

                switch (program.Language)
                {
                    case SourceLanguage.Java:
                        _functions[method] = Joined([own, inherited], program.Language, ensuresHoldInEveryCase: false);
                        _inheriting.Add(method);
                        break;

                    // An override may not add requirements of its own under Code Contracts; any it has anyway are assumed as
                    // well as the inherited ones, so no input found breaks either.
                    case SourceLanguage.CSharp:
                        _functions[method] = new FunctionContracts([.. own.Requires, .. inherited.Requires], [.. own.Ensures, .. inherited.Ensures]);
                        _inheriting.Add(method);
                        break;

                    // An override that adds requirements to a method with none is refused by icontract as its class is defined;
                    // ContractChecks reports it, and its own requirements are kept as they are.
                    case SourceLanguage.Python when _builtOnDbc.Contains(type.Name):
                        var requires = own.Requires.Count == 0 ? inherited.Requires
                            : inherited.Requires.Count == 0 ? own.Requires
                            : Joined([own with { Ensures = [] }, inherited with { Ensures = [] }], program.Language, ensuresHoldInEveryCase: true).Requires;
                        _functions[method] = new FunctionContracts(requires, [.. own.Ensures, .. inherited.Ensures]);
                        _inheriting.Add(method);
                        break;
                }
            }
        }
    }

    private static int InheritanceDepth(IrProgram program, IrClass type, HashSet<string> above)
    {
        if (!above.Add(type.Name)) return 0;
        var bases = type.Bases.Select(name => program.Classes.FirstOrDefault(c => c.Name == name)).OfType<IrClass>().ToList();
        return bases.Count == 0 ? 0 : 1 + bases.Max(baseClass => InheritanceDepth(program, baseClass, [.. above]));
    }

    /// <summary>
    /// Whether a Python class is built on icontract's DBC - inheriting it, or made by its DBCMeta - itself or through a class
    /// it inherits from. The IR keeps only the last part of a dotted base, so icontract.DBC is read from the class's own line.
    /// </summary>
    private static bool BuiltOnDbc(IrProgram program, IrClass type, SourceText source, HashSet<string> seen)
    {
        if (!seen.Add(type.Name)) return false;
        var lines = source.Lines(type.Span.File);
        var fileText = string.Join('\n', lines);
        var importsDbc = System.Text.RegularExpressions.Regex.IsMatch(fileText, @"^[ \t]*from\s+icontract\s+import\b[^\n]*\bDBC\b", System.Text.RegularExpressions.RegexOptions.Multiline);
        var classLine = type.Span.Line >= 1 && type.Span.Line <= lines.Count ? lines[type.Span.Line - 1] : "";

        if (type.Bases.Contains("DBC") && (importsDbc || classLine.Contains("icontract.DBC", StringComparison.Ordinal))) return true;
        if (classLine.Contains("icontract.DBCMeta", StringComparison.Ordinal) || importsDbc && classLine.Contains("DBCMeta", StringComparison.Ordinal)) return true;

        return type.Bases.Select(name => program.Classes.FirstOrDefault(c => c.Name == name)).OfType<IrClass>().Any(baseClass => BuiltOnDbc(program, baseClass, source, seen));
    }

    /// <summary>The overridden method's contracts in the overriding method's parameter names, each said to be inherited.</summary>
    private static FunctionContracts InOwnNames(FunctionContracts inherited, IrFunction baseMethod, IrFunction method, string inheritedFrom)
    {
        var renames = baseMethod.Parameters.Zip(method.Parameters).Where(pair => pair.First.Name != pair.Second.Name)
            .ToDictionary(pair => pair.First.Name, pair => pair.Second.Name, StringComparer.Ordinal);
        var rename = new IrRewrite(expression => expression is Name { Identifier: var name } && renames.TryGetValue(name, out var renamed) ? new Name(expression.Span, renamed) : expression);

        DeclaredCondition Inherited(DeclaredCondition condition) => condition with
        {
            Condition = condition.Condition is null ? null : rename.Expression(condition.Condition),
            DeclaredBy = $"{(condition.DeclaredBy.StartsWith("its ", StringComparison.Ordinal) ? "the " + condition.DeclaredBy[4..] : condition.DeclaredBy)} of {inheritedFrom}, which it inherits",
        };

        return new FunctionContracts([.. inherited.Requires.Select(Inherited)], [.. inherited.Ensures.Select(Inherited)]);
    }

    /// <summary>Every condition of a contract marked as not read, for the reason given.</summary>
    private static FunctionContracts Unread(FunctionContracts contracts, string why)
    {
        DeclaredCondition NotRead(DeclaredCondition condition) => condition with { Condition = null, NotRead = condition.NotRead ?? why };
        return new FunctionContracts([.. contracts.Requires.Select(NotRead)], [.. contracts.Ensures.Select(NotRead)]);
    }

    /// <summary>
    /// Several specification cases joined into the one contract they make: any case's requirements are enough to call the
    /// function, so it requires one case's or another's; and each case's promise holds whenever that case's requirements
    /// did - or, where <paramref name="ensuresHoldInEveryCase"/>, every promise holds whichever case it was called in.
    /// </summary>
    private static FunctionContracts Joined(IReadOnlyList<FunctionContracts> cases, SourceLanguage language, bool ensuresHoldInEveryCase)
    {
        var withClauses = cases.Where(c => c.Requires.Count > 0 || c.Ensures.Count > 0).ToList();
        if (withClauses.Count == 0) return FunctionContracts.None;
        if (withClauses.Count == 1) return withClauses[0];

        var (andWord, orWord) = language == SourceLanguage.Python ? (" and ", " or ") : (" && ", " || ");
        var requires = new List<DeclaredCondition>();

        // A case that requires nothing can be called with anything, and then so can the function.
        if (withClauses.All(c => c.Requires.Count > 0))
        {
            var first = withClauses[0].Requires[0];
            var written = string.Join(orWord, withClauses.Select(c => "(" + string.Join(andWord, c.Requires.Select(r => r.Written)) + ")"));
            var declaredBy = string.Join("; ", withClauses.SelectMany(c => c.Requires).Select(r => r.DeclaredBy)) + " - any one case's being enough";
            var allRead = withClauses.All(c => c.Requires.All(r => r.Condition is not null));
            var condition = allRead
                ? withClauses.Select(c => AllOf(c.Requires, first.Span)).Aggregate((left, right) => new Binary(first.Span, BinaryOperator.Or, left, right))
                : null;
            requires.Add(new DeclaredCondition(condition, written, declaredBy, first.Span, allRead ? null : "one of the requirements it joins could not be read", first.Raises));
        }

        var ensures = new List<DeclaredCondition>();
        foreach (var specificationCase in withClauses)
        {
            foreach (var promise in specificationCase.Ensures)
            {
                if (ensuresHoldInEveryCase || specificationCase.Requires.Count == 0 || promise.Condition is null)
                {
                    ensures.Add(promise);
                    continue;
                }

                var caseRequires = string.Join(" and ", specificationCase.Requires.Select(r => $"`{r.Written}`"));
                if (specificationCase.Requires.Any(r => r.Condition is null))
                {
                    ensures.Add(promise with { Condition = null, NotRead = $"the requirement of its case, {caseRequires}, could not be read" });
                    continue;
                }

                var guard = AllOf(specificationCase.Requires, promise.Span);
                ensures.Add(promise with
                {
                    Condition = new Binary(promise.Span, BinaryOperator.Or, new Unary(promise.Span, UnaryOperator.Not, guard), promise.Condition),
                    DeclaredBy = $"{promise.DeclaredBy}, for the case that requires {caseRequires}",
                });
            }
        }

        return new FunctionContracts(requires, ensures);
    }

    private static Expr AllOf(IReadOnlyList<DeclaredCondition> conditions, SourceSpan at) =>
        conditions.Select(c => c.Condition!).Aggregate((left, right) => new Binary(at, BinaryOperator.And, left, right));
}
