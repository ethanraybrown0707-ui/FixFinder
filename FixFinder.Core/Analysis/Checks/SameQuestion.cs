using FixFinder.Core.Analysis.Ir;

namespace FixFinder.Core.Analysis.Checks;

/// <summary>
/// Where a variable is given its value under a question about another - switch kind { case 1: width = 8 } - and used under a second
/// question about the same one, whether it can still be without a value there turns on how the two questions go together. Values
/// joined up over every way through do not say, so where following the paths did not settle it either, nothing is claimed. A
/// question may be about a field too, page.kind, where the function gives neither the field nor what it is a field of another value.
/// </summary>
internal static class SameQuestion
{
    /// <summary>Whether what the expression at a place turns on is given its value, and used, under questions about one thing that never changes.</summary>
    public static bool AskedWhereGivenAndWhereUsed(IrFunction function, SourceSpan at)
    {
        var culprits = new HashSet<string>(StringComparer.Ordinal);
        var askedWhereUsed = new HashSet<(string About, Stmt By)>();
        var given = new List<(string Name, Expr Value, HashSet<(string About, Stmt By)> Asked)>();
        var timesGiven = new Dictionary<string, int>(StringComparer.Ordinal);
        var fieldsGiven = new HashSet<string>(StringComparer.Ordinal);

        void Look(IReadOnlyList<Stmt> statements, HashSet<(string About, Stmt By)> asked)
        {
            foreach (var statement in statements)
            {
                foreach (var name in IrWalk.GivenBy(statement)) timesGiven[name] = timesGiven.GetValueOrDefault(name) + 1;

                foreach (var used in IrWalk.Expressions(statement).SelectMany(IrWalk.Within).Where(part => part.Span == at))
                {
                    culprits.UnionWith(used switch
                    {
                        Binary { Right: var divisor } => IrWalk.Names(divisor),
                        Member { Target: var owner } => IrWalk.Names(owner),
                        ElementAccess { Target: var list } => IrWalk.Names(list),
                        Name { Identifier: var name } => [name],
                        _ => [],
                    });
                    askedWhereUsed.UnionWith(asked);
                }

                if (statement is Assign { Compound: null, Target: Name { Identifier: var target }, Value: var value }) given.Add((target, value, asked));

                if (statement is Assign { Target: Member { MemberName: var field } }) fieldsGiven.Add(field);

                // In C, C++ and JavaScript giving a value is itself a value: small = page.
                foreach (var assigned in IrWalk.Expressions(statement).SelectMany(IrWalk.Within).OfType<AssignValue>())
                {
                    if (assigned.Target is Name { Identifier: var name }) given.Add((name, assigned.Value, asked));
                    if (assigned.Target is Member { MemberName: var written }) fieldsGiven.Add(written);
                }

                var question = statement switch
                {
                    If branch => branch.Condition,
                    Switch choice => choice.Subject,
                    _ => null,
                };
                var within = question is null ? asked : [.. asked, .. IrWalk.Names(question).Concat(FieldsIn(question)).Select(about => (about, statement))];
                foreach (var inside in IrWalk.Blocks(statement)) Look(inside, within);
            }
        }

        Look(function.Body, []);

        var parameters = function.Parameters.Select(parameter => parameter.Name).ToHashSet(StringComparer.Ordinal);
        bool GivenOnce(string name) => timesGiven.GetValueOrDefault(name) + (parameters.Contains(name) || name == "this" ? 1 : 0) == 1;

        bool NeverChanges(string about) => about.Split('.') is [var holder, .. { Length: > 0 } fields] ? GivenOnce(holder) && !fields.Any(fieldsGiven.Contains) : about != "this" && GivenOnce(about);

        // Under one if, or the branches of one chain of them, nothing goes together but what the code there says itself.
        bool AskedApart(HashSet<(string About, Stmt By)> whereGiven, string about)
        {
            var givenBy = whereGiven.Where(each => each.About == about).Select(each => each.By).ToHashSet(ReferenceEqualityComparer.Instance);
            return givenBy.Count > 0 && !askedWhereUsed.Any(each => each.About == about && givenBy.Contains(each.By));
        }

        var questions = askedWhereUsed.Select(each => each.About).Distinct().Where(about => !culprits.Contains(about) && NeverChanges(about)).ToList();
        return given.Any(each => culprits.Contains(each.Name) && !IsNothing(each.Value) && questions.Any(about => AskedApart(each.Asked, about)));
    }

    /// <summary>The fields a question reads, page.kind, but not the methods it calls.</summary>
    private static IEnumerable<string> FieldsIn(Expr question)
    {
        var called = IrWalk.Within(question).OfType<Call>().Select(call => call.Callee).ToHashSet(ReferenceEqualityComparer.Instance);
        return IrWalk.Within(question).OfType<Member>().Where(member => !called.Contains(member)).Select(PathOf).OfType<string>();
    }

    private static string? PathOf(Expr expression) => expression switch
    {
        Name name => name.Identifier,
        Member member when PathOf(member.Target) is { } holder => $"{holder}.{member.MemberName}",
        _ => null,
    };

    private static bool IsNothing(Expr value) => value is Literal { Kind: LiteralKind.Null } or Literal { Value: 0L or 0.0 };
}
