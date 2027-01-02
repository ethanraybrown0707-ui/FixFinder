using FixFinder.Core.Analysis.Ir;
using FixFinder.Core.Checking;

namespace FixFinder.Core.Analysis.Checks;

/// <summary>
/// A method that changes its object and then refuses: <c>self.balance -= amount</c>, and only then
/// <c>if self.balance &lt; 0: raise ValueError</c>. The error stops the method, but the change has already been made and
/// nothing puts it back, so a caller that catches the error is left with the object changed by the very call it refused -
/// an incomplete rollback. Found in Python, Java, C# and JavaScript methods: a field of the object is given a value worked
/// out from what the method is given, the test that refuses reads that field, and the way that refuses does not give it
/// its old value back. A count kept up by 1 - attempts += 1 before refusing a fourth try - is kept on purpose, and left alone.
/// Only state the object already held counts: a change that works from the field's old value, or a field the object is
/// given before the method runs - set by a constructor in Python, declared in Java and C#. A method a constructor calls is
/// left alone too: the object is still being made, and when it refuses, the object is never made at all.
/// </summary>
internal static class ChangedBeforeRefusing
{
    public const string CheckId = "analysis-changed-before-refusing";

    public static IEnumerable<AnalysisFinding> Find(IrProgram program, string foundBy)
    {
        if (program.Language is not (SourceLanguage.Python or SourceLanguage.Java or SourceLanguage.Kotlin or SourceLanguage.CSharp or SourceLanguage.JavaScript or SourceLanguage.PowerShell or SourceLanguage.Php or
            SourceLanguage.Swift)) yield break;

        foreach (var type in program.Classes)
        {
            var fields = type.Fields.Where(f => !f.IsStatic).Select(f => f.Name).ToHashSet(StringComparer.Ordinal);
            var constructors = type.Methods.Where(m => m.IsConstructor).ToList();
            var heldBefore = program.Language is SourceLanguage.Java or SourceLanguage.Kotlin or SourceLanguage.CSharp or SourceLanguage.PowerShell or SourceLanguage.Php or SourceLanguage.Swift
                ? fields
                : constructors.SelectMany(constructor => SetBy(constructor, program.Language)).ToHashSet(StringComparer.Ordinal);

            foreach (var method in type.Methods.Where(m => !m.IsStatic && !m.IsConstructor && m.Parameters.Count > (program.Language == SourceLanguage.Python ? 1 : 0)))
            {
                if (constructors.Any(constructor => Calls(constructor, method.Name, program.Language))) continue;

                var receiver = program.Language == SourceLanguage.Python ? method.Parameters[0].Name : "this";
                var given = method.Parameters.Select(p => p.Name).Where(n => n != receiver).ToHashSet(StringComparer.Ordinal);
                var locals = IrWalk.LocalNames(method, assigningDeclares: program.Language.AssigningDeclares());
                var changed = new Dictionary<string, (SourceSpan At, string Written)>(StringComparer.Ordinal);

                string? FieldOf(Expr target) => target switch
                {
                    Member { Target: Name { Identifier: var owner }, MemberName: var field } when owner == receiver => field,
                    Name { Identifier: var bare } when program.Language is SourceLanguage.Java or SourceLanguage.Kotlin or SourceLanguage.CSharp && fields.Contains(bare) && !locals.Contains(bare) => bare,
                    _ => null,
                };

                foreach (var statement in method.Body)
                {
                    if (statement is Assign assign && FieldOf(assign.Target) is { } field && WorkedOutFrom(assign, given) &&
                        (heldBefore.Contains(field) || assign.Compound is not null || IrWalk.Within(assign.Value).Any(read => FieldOf(read) == field)))
                    {
                        changed[field] = (assign.Span, IrText.AsWritten(assign.Target));
                        continue;
                    }

                    if (statement is not If guard || Refusal(guard) is not var (refusing, thrown)) continue;

                    var tested = IrWalk.Within(guard.Condition).Select(FieldOf).OfType<string>().Distinct().Where(changed.ContainsKey).ToList();
                    var putBack = refusing.OfType<Assign>().Select(a => FieldOf(a.Target)).OfType<string>().ToHashSet(StringComparer.Ordinal);
                    if (tested.FirstOrDefault(f => !putBack.Contains(f)) is not { } leftChanged) continue;

                    var (changedAt, shown) = changed[leftChanged];
                    var raises = Failures.Thrown(program.Language, Raised(thrown));
                    var caught = raises == "an error" ? "the error" : raises;
                    yield return new AnalysisFinding(CheckId, thrown.Span,
                        $"`{IrText.AsWritten(method.Name)}` changes `{shown}` on line {changedAt.Line} and then {(program.Language == SourceLanguage.Python ? "raises" : "throws")} " +
                        $"{raises} on line {thrown.Span.Line} without putting it back, so a caller that catches {caught} finds `{shown}` already changed by the call that was refused",
                        Severity.Warning, Confidence.Likely, FindingKind.Logic, foundBy)
                    {
                        Function = method.FullName,
                    };
                    break;
                }
            }
        }
    }

    /// <summary>
    /// Whether a field's new value comes from what the method is given: x = amount, x += amount, x = x - amount. A count
    /// moved by 1 is not, nor a value written out in the code.
    /// </summary>
    private static bool WorkedOutFrom(Assign assign, IReadOnlySet<string> given)
    {
        if (assign.Compound is not null && assign.Value is Literal) return false;
        return IrWalk.Within(assign.Value).OfType<Name>().Any(n => given.Contains(n.Identifier));
    }

    /// <summary>The fields a constructor gives a value: self.name = ... in Python, this.name = ... in JavaScript.</summary>
    private static IEnumerable<string> SetBy(IrFunction constructor, SourceLanguage language)
    {
        var receiver = language == SourceLanguage.Python ? constructor.Parameters.FirstOrDefault()?.Name : "this";
        return IrWalk.Statements(constructor.Body).OfType<Assign>()
            .Select(assign => assign.Target is Member { Target: Name { Identifier: var owner }, MemberName: var field } && owner == receiver ? field : null)
            .OfType<string>();
    }

    /// <summary>Whether a constructor calls one of its object's own methods: self.name(...) or this.name(...), or name(...) in Java, Kotlin and C#.</summary>
    private static bool Calls(IrFunction constructor, string methodName, SourceLanguage language)
    {
        var receiver = language == SourceLanguage.Python ? constructor.Parameters.FirstOrDefault()?.Name : "this";
        return IrWalk.Statements(constructor.Body).SelectMany(IrWalk.Expressions).SelectMany(IrWalk.Within).OfType<Call>().Any(call => call.Callee switch
        {
            Member { Target: Name { Identifier: var owner }, MemberName: var called } => owner == receiver && called == methodName,
            Name { Identifier: var called } => language is SourceLanguage.Java or SourceLanguage.Kotlin or SourceLanguage.CSharp && called == methodName,
            _ => false,
        });
    }

    /// <summary>
    /// The statements of a guard's way that refuses - ending in raise or throw with no else, or Swift's <c>guard left >= 0 else { throw }</c>,
    /// which is read as an if with nothing but an else - and the raise itself.
    /// </summary>
    private static (IReadOnlyList<Stmt> Refusing, Throw Thrown)? Refusal(If guard) =>
        guard is { Else.Count: 0, Then: [.., Throw { Exception: not null } thrown] } ? (guard.Then, thrown)
        : guard is { Then.Count: 0, Else: [.., Throw { Exception: not null } refused] } ? (guard.Else, refused)
        : null;

    private static string Raised(Throw thrown) => thrown.Exception switch
    {
        NewObject created => created.Type.Name,
        Call { CalleeName: { } name } => name,
        Name name => name.Identifier,
        _ => "an error",
    };
}
