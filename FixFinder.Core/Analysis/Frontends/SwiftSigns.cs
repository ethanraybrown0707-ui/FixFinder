namespace FixFinder.Core.Analysis.Frontends;

/// <summary>How tightly each of Swift's signs between two values binds, those a program makes up among them.</summary>
internal sealed class SwiftSigns
{
    private enum Binds { Left, Right, Neither }

    private const int Lowest = 0;
    private const int Assigning = 10;
    private const int Arrow = 15;
    private const int Choosing = 20;
    private const int Unsaid = 30;
    private const int Or = 40;
    private const int And = 50;
    private const int Comparing = 60;
    private const int OrElse = 70;
    private const int Casting = 80;
    private const int Ranging = 90;
    private const int Adding = 100;
    private const int Multiplying = 110;
    private const int Shifting = 120;

    private static readonly Dictionary<string, int> Groups = new(StringComparer.Ordinal)
    {
        ["AssignmentPrecedence"] = Assigning, ["FunctionArrowPrecedence"] = Arrow, ["TernaryPrecedence"] = Choosing, ["DefaultPrecedence"] = Unsaid,
        ["LogicalDisjunctionPrecedence"] = Or, ["LogicalConjunctionPrecedence"] = And, ["ComparisonPrecedence"] = Comparing, ["NilCoalescingPrecedence"] = OrElse,
        ["CastingPrecedence"] = Casting, ["RangeFormationPrecedence"] = Ranging, ["AdditionPrecedence"] = Adding, ["MultiplicationPrecedence"] = Multiplying,
        ["BitwiseShiftPrecedence"] = Shifting,
    };

    private readonly Dictionary<string, (int Level, Binds Binds)> _own = new(StringComparer.Ordinal);

    /// <summary>The signs a program's files make up: infix operator **: MultiplicationPrecedence, and groups of their own.</summary>
    public static SwiftSigns In(params IReadOnlyList<SwiftToken>[] files)
    {
        var signs = new SwiftSigns();
        var groups = new Dictionary<string, (int Level, Binds Binds)>(StringComparer.Ordinal);
        foreach (var tokens in files)
        {
            for (var at = 0; at + 2 < tokens.Count; at++)
            {
                if (tokens[at] is not { Kind: SwiftTokenKind.Name, Text: "precedencegroup" }) continue;

                var (level, binds) = (Unsaid, Binds.Neither);
                for (var within = at + 2; within + 2 < tokens.Count && tokens[within].Text != "}"; within++)
                {
                    var (word, said) = (tokens[within].Text, tokens[within + 2].Text);
                    if (word == "associativity") binds = said switch { "left" => Binds.Left, "right" => Binds.Right, _ => Binds.Neither };
                    else if (word == "higherThan") level = LevelOf(said, groups) + 5;
                    else if (word == "lowerThan") level = LevelOf(said, groups) - 5;
                }

                groups[tokens[at + 1].Text] = (level, binds);
            }

            for (var at = 1; at + 1 < tokens.Count; at++)
            {
                if (tokens[at] is not { Kind: SwiftTokenKind.Name, Text: "operator" } || tokens[at - 1].Text != "infix") continue;

                var group = at + 3 < tokens.Count && tokens[at + 2].Text == ":" ? tokens[at + 3].Text : "DefaultPrecedence";
                signs._own[tokens[at + 1].Text] = groups.TryGetValue(group, out var own) ? own : (Groups.GetValueOrDefault(group, Unsaid), BindsAt(Groups.GetValueOrDefault(group, Unsaid)));
            }
        }

        return signs;
    }

    private static int LevelOf(string group, Dictionary<string, (int Level, Binds Binds)> own) => own.TryGetValue(group, out var found) ? found.Level : Groups.GetValueOrDefault(group, Unsaid);

    private static Binds BindsAt(int level) => level switch
    {
        Assigning or Arrow or Choosing or OrElse => Binds.Right,
        Or or And or Casting or Adding or Multiplying => Binds.Left,
        _ => Binds.Neither,
    };

    private (int Level, Binds Binds) Of(string sign)
    {
        if (_own.TryGetValue(sign, out var own)) return own;

        var level = sign switch
        {
            "=" or "+=" or "-=" or "*=" or "/=" or "%=" or "&=" or "|=" or "^=" or "<<=" or ">>=" or "&+=" or "&-=" or "&*=" or "&<<=" or "&>>=" or "||=" or "&&=" or "??=" => Assigning,
            "->" => Arrow,
            "?" => Choosing,
            "||" => Or,
            "&&" => And,
            "<" or "<=" or ">" or ">=" or "==" or "!=" or "===" or "!==" or "~=" or ".==" or ".!=" or ".<" or ".<=" or ".>" or ".>=" => Comparing,
            "??" => OrElse,
            "is" or "as" or "as?" or "as!" => Casting,
            "..." or "..<" => Ranging,
            "+" or "-" or "&+" or "&-" or "|" or "^" or ".&" or ".|" or ".^" => Adding,
            "*" or "/" or "%" or "&*" or "&" => Multiplying,
            "<<" or ">>" or "&<<" or "&>>" => Shifting,
            _ => Unsaid,
        };
        return (level, BindsAt(level));
    }

    /// <summary>Whether a sign gives its place a value: = and +=.</summary>
    public static bool Assigns(string sign) => new SwiftSigns().Of(sign).Level == Assigning;

    /// <summary>
    /// Puts together values with a sign between each two: 1 + 2 * 3 as 1 + (2 * 3).
    /// </summary>
    /// <param name="joined">What a value, a sign and a value are together, by the place of the sign.</param>
    public T Joined<T>(IReadOnlyList<T> values, IReadOnlyList<string> between, Func<T, int, T, T> joined)
    {
        var at = 0;
        T From(int lowest)
        {
            var left = values[at];
            while (at < between.Count && Of(between[at]) is var (level, binds) && level >= lowest)
            {
                var sign = at++;

                // What stands after as and is is a type, which ends there: a as Int + b is (a as Int) + b.
                var right = level == Casting ? values[at] : From(binds == Binds.Right ? level : level + 1);
                left = joined(left, sign, right);
            }

            return left;
        }

        return From(Lowest);
    }
}
