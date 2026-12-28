using FixFinder.Core.Analysis.Frontends;
using FixFinder.Core.Analysis.Ir;
using FixFinder.Core.Checking;

namespace FixFinder.Core.Analysis.Checks;

/// <summary>
/// Interprocedural analysis across a class and the classes made from it, in Python: a method of a class calls another of
/// its own methods through self - <c>self.area()</c> - and a class made from it overrides that method with parameters the
/// call does not fill - <c>def area(self, scale)</c>. Whenever the calling method runs on an object of the subclass, the
/// call reaches the override and Python raises TypeError. Java, C# and the other compiled languages refuse such an
/// override when they compile; JavaScript fills a missing argument with undefined, which is a different mistake.
/// </summary>
internal static class OverrideBreaksBaseCall
{
    public const string CheckId = "analysis-override-breaks-call";

    public static IEnumerable<AnalysisFinding> Find(IrProgram program, string foundBy)
    {
        if (program.Language != SourceLanguage.Python) yield break;

        var classes = program.Classes.GroupBy(c => c.Name, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
        var reported = new HashSet<(string, string)>();

        foreach (var baseClass in program.Classes)
        {
            foreach (var caller in baseClass.Methods.Where(m => !m.IsStatic && !m.IsDecorated && m.Parameters.Count > 0))
            {
                var self = caller.Parameters[0].Name;
                var calls = RunForEveryObject(caller.Body, self).SelectMany(IrWalk.Within).OfType<Call>()
                    .Where(call => call.Callee is Member { Target: Name { Identifier: var target } } && target == self)
                    .Where(call => call.Arguments.All(a => a.Value is not Opaque { What: "unpacked" }));

                foreach (var call in calls)
                {
                    var called = ((Member)call.Callee).MemberName;

                    foreach (var (subclass, chain) in SubclassesOf(baseClass, classes))
                    {
                        // The subclass runs the base's own calling method - neither it nor any class between them defines it again -
                        // and the nearest definition of the called method is the subclass's own.
                        if (chain.Any(c => c.Methods.Any(m => m.Name == caller.Name))) continue;
                        if (subclass.Methods.FirstOrDefault(m => m.Name == called) is not { } overriding || overriding.IsStatic || overriding.IsDecorated) continue;
                        if (Refused(overriding, call, subclass.Name) is not { } typeError) continue;
                        if (!reported.Add((subclass.Name, called))) continue;

                        var overridden = BaseDefinition(baseClass, called, classes);
                        var baseAccepts = overridden is not null && Refused(overridden, call, baseClass.Name) is null
                            ? $", which `{baseClass.Name}.{called}` accepts"
                            : "";

                        yield return new AnalysisFinding(CheckId, overriding.Span,
                            $"`{subclass.Name}.{called}` takes {Parameters(overriding)}, but `{baseClass.Name}.{caller.Name}` calls `{IrText.AsWritten(call)}` on line {call.Span.Line}{baseAccepts} - " +
                            $"so when `{caller.Name}` runs on a `{subclass.Name}`, Python raises TypeError: {typeError}",
                            Severity.Error, Confidence.Likely, FindingKind.Runtime, foundBy)
                        {
                            Function = overriding.FullName,
                            Raises = ["TypeError"],
                        };
                    }
                }
            }
        }
    }

    /// <summary>
    /// The expressions of a method that run whichever class its object is of: not those under a test of the object itself -
    /// if self.kind == "text": - or after one that leaves, as a class made from this one may be the very thing it tells apart.
    /// </summary>
    private static IEnumerable<Expr> RunForEveryObject(IReadOnlyList<Stmt> block, string self)
    {
        foreach (var statement in block)
        {
            foreach (var expression in IrWalk.Expressions(statement))
                if (!IrWalk.Within(expression).Any(part => part is Conditional or Binary { Operator: BinaryOperator.And or BinaryOperator.Or } && IrWalk.Names(FirstTested(part)).Contains(self)))
                    yield return expression;

            var testsTheObject = statement is If branch && IrWalk.Names(branch.Condition).Contains(self) || statement is While loop && IrWalk.Names(loop.Condition).Contains(self);
            if (testsTheObject)
            {
                if (statement is If told && !(NeverReturning.ComesOutOf(told.Then) && NeverReturning.ComesOutOf(told.Else))) yield break;
                continue;
            }

            foreach (var inner in IrWalk.Blocks(statement))
            foreach (var expression in RunForEveryObject(inner, self))
                yield return expression;
        }
    }

    private static Expr FirstTested(Expr choice) => choice is Conditional conditional ? conditional.Test : ((Binary)choice).Left;

    /// <summary>Every class made from a class, directly or not, with the classes from it up to the first, the subclass last.</summary>
    private static IEnumerable<(IrClass Subclass, List<IrClass> Chain)> SubclassesOf(IrClass baseClass, IReadOnlyDictionary<string, IrClass> classes)
    {
        var found = new List<(IrClass, List<IrClass>)>();
        var pending = new Queue<(IrClass Class, List<IrClass> Chain)>([(baseClass, [])]);
        var seen = new HashSet<string>(StringComparer.Ordinal) { baseClass.Name };

        while (pending.TryDequeue(out var at))
        {
            foreach (var made in classes.Values.Where(c => c.Bases.Contains(at.Class.Name) && seen.Add(c.Name)))
            {
                var chain = (List<IrClass>)[.. at.Chain, made];
                found.Add((made, chain));
                pending.Enqueue((made, chain));
            }
        }

        return found;
    }

    /// <summary>The method of that name the base class has: its own, or the nearest class it is made from.</summary>
    private static IrFunction? BaseDefinition(IrClass baseClass, string name, IReadOnlyDictionary<string, IrClass> classes)
    {
        var pending = new Queue<IrClass>([baseClass]);
        var seen = new HashSet<string>(StringComparer.Ordinal);

        while (pending.TryDequeue(out var at))
        {
            if (!seen.Add(at.Name)) continue;
            if (at.Methods.FirstOrDefault(m => m.Name == name) is { } own) return own;
            foreach (var further in at.Bases) if (classes.TryGetValue(further, out var next)) pending.Enqueue(next);
        }

        return null;
    }

    private static string Parameters(IrFunction method)
    {
        var named = method.Parameters.Skip(1).Select(p => p.Kind switch
        {
            ParameterKind.Rest => $"*{p.Name}",
            ParameterKind.Keywords => $"**{p.Name}",
            _ => p.Default is null ? p.Name : $"{p.Name}=...",
        }).ToList();
        return named.Count == 0 ? "no arguments" : $"`{string.Join(", ", named)}`";
    }

    /// <summary>
    /// What Python's TypeError says when a call through self reaches a method that cannot take what it gives - too many
    /// arguments, a keyword it has no parameter for, or a parameter with no default left out - as Python 3.10 and later
    /// word it; null when the method takes the call.
    /// </summary>
    private static string? Refused(IrFunction method, Call call, string className)
    {
        var parameters = method.Parameters.Skip(1).ToList();
        var positional = parameters.Where(p => p.Kind == ParameterKind.Normal).ToList();
        var givenPositionally = call.Arguments.Count(a => a.Name is null);
        var givenByName = call.Arguments.Where(a => a.Name is not null).Select(a => a.Name!).ToList();
        var takesRest = parameters.Any(p => p.Kind == ParameterKind.Rest);
        var takesKeywords = parameters.Any(p => p.Kind == ParameterKind.Keywords);
        var qualified = $"{className}.{method.Name}()";

        if (givenPositionally > positional.Count && !takesRest)
        {
            var takes = positional.Count + 1;
            var required = positional.Count(p => p.Default is null) + 1;
            var takesSaid = required == takes ? $"{takes}" : $"from {required} to {takes}";
            return $"{qualified} takes {takesSaid} positional argument{(takes == 1 && required == takes ? "" : "s")} but {givenPositionally + 1} were given";
        }

        if (givenByName.FirstOrDefault(name => parameters.All(p => p.Name != name || p.Kind is ParameterKind.Rest or ParameterKind.Keywords)) is { } unexpected && !takesKeywords)
            return $"{qualified} got an unexpected keyword argument '{unexpected}'";

        var missing = positional.Skip(givenPositionally).Where(p => p.Default is null && !givenByName.Contains(p.Name)).Select(p => p.Name).ToList();
        if (missing.Count > 0) return $"{qualified} missing {missing.Count} required positional argument{(missing.Count == 1 ? "" : "s")}: {Listed(missing)}";

        var missingByName = parameters.Where(p => p.Kind == ParameterKind.KeywordOnly && p.Default is null && !givenByName.Contains(p.Name)).Select(p => p.Name).ToList();
        if (missingByName.Count > 0) return $"{qualified} missing {missingByName.Count} required keyword-only argument{(missingByName.Count == 1 ? "" : "s")}: {Listed(missingByName)}";

        return null;
    }

    /// <summary>Names as Python's TypeError lists them: 'a', 'a' and 'b', or 'a', 'b', and 'c'.</summary>
    private static string Listed(IReadOnlyList<string> names)
    {
        var quoted = names.Select(n => $"'{n}'").ToList();
        return quoted.Count switch
        {
            1 => quoted[0],
            2 => $"{quoted[0]} and {quoted[1]}",
            _ => $"{string.Join(", ", quoted.Take(quoted.Count - 1))}, and {quoted[^1]}",
        };
    }
}
