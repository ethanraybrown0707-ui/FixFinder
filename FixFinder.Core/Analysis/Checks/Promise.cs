using System.Globalization;
using FixFinder.Core.Analysis.Abstract;
using FixFinder.Core.Analysis.Ir;

namespace FixFinder.Core.Analysis.Checks;

/// <summary>
/// What one of the program's own functions promises its callers it gives back - its postcondition - worked out from every
/// way out of it: <paramref name="Gives"/>, the values its returns can give, joined; <paramref name="Summary"/>, what a
/// call to it is taken to give where it is called, which leaves out whether it gives nothing unless
/// <paramref name="NeverGivesNothing"/> - every way out gives a value known not to be nothing; <paramref name="ReturnLines"/>,
/// the lines it returns a value on; and <paramref name="ReturnsWithoutAValue"/>, whether it can also return without one,
/// which in Python gives back None.
/// </summary>
/// <remarks>
/// The values are worked out over every way through the function, so each value it can give back is among them - though
/// some among them may never be given. What is said of them is said as a bound - "of 0 or more", "never None" - which is
/// true of every value it gives back for that reason.
/// </remarks>
public sealed record Promise(AbstractValue Gives, AbstractValue Summary, bool NeverGivesNothing, IReadOnlyList<int> ReturnLines, bool ReturnsWithoutAValue)
{
    /// <summary>
    /// What the function gives back, in words: "None or a whole number of 0 or more", "a whole number of -1 or more, never
    /// None". Null when it can give back more kinds of value than are worth naming, or kinds with no plain name.
    /// </summary>
    public string? Said(SourceLanguage language)
    {
        var kinds = KindsSaid(language);
        if (kinds is null) return null;

        var each = Gives.MayBeNull ? kinds.Prepend(NothingSaid(language, Gives.KnownNothing)).ToList() : kinds;
        if (each.Count == 0) return null;

        var listed = each.Count == 1 ? each[0] : string.Join(", ", each.SkipLast(1)) + " or " + each[^1];
        return NeverGivesNothing && language != SourceLanguage.Bash ? $"{listed}, never {NothingSaid(language, NothingKind.NullOrUndefined)}" : listed;
    }

    /// <summary>The language's word for nothing - in JavaScript, which has two, the one it is, or both when either could be.</summary>
    private static string NothingSaid(SourceLanguage language, NothingKind kind) =>
        language == SourceLanguage.JavaScript && kind == NothingKind.NullOrUndefined ? "null or undefined" : Failures.Nothing(language, kind);

    /// <summary>Where it returns: "it returns on lines 4 and 5", and in Python "and None where it returns without a value".</summary>
    public string? WhereSaid(SourceLanguage language)
    {
        if (ReturnLines.Count == 0) return null;

        var lines = ReturnLines.Select(line => line.ToString(CultureInfo.InvariantCulture)).ToList();
        var listed = lines.Count == 1
            ? $"on line {lines[0]}"
            : $"on lines {string.Join(", ", lines.SkipLast(1))} and {lines[^1]}";
        return ReturnsWithoutAValue
            ? $"it returns a value {listed}, and {Failures.Nothing(language)} where it returns without one"
            : $"it returns {listed}";
    }

    /// <summary>Each kind of value other than nothing it can give back, in words - null when one has no plain name.</summary>
    private List<string>? KindsSaid(SourceLanguage language)
    {
        var kinds = Gives.Kinds & ~ValueKind.Null;
        var said = new List<string>();
        var numbers = kinds & (ValueKind.Integer | ValueKind.Real);

        // A yes or no shares the numbers' bounds, which then say nothing plain of either.
        if (numbers != 0 && (kinds & ValueKind.Boolean) != 0) return null;

        if (numbers != 0)
        {
            said.Add(NumberSaid(whole: (kinds & ValueKind.Real) == 0, Gives.Number));
            kinds &= ~numbers;
        }
        else if ((kinds & ValueKind.Boolean) != 0 && Gives.Number.IsExact)
        {
            var truth = Gives.Number.Low != 0;
            said.Add(language == SourceLanguage.Python ? (truth ? "True" : "False") : (truth ? "true" : "false"));
            kinds &= ~ValueKind.Boolean;
        }

        foreach (var (kind, words) in Named(language))
        {
            if ((kinds & kind) == 0) continue;
            said.Add(words);
            kinds &= ~kind;
        }

        return kinds == ValueKind.Nothing && said.Count <= 3 ? said : null;
    }

    private static IEnumerable<(ValueKind Kind, string Words)> Named(SourceLanguage language) =>
    [
        (ValueKind.Boolean, language == SourceLanguage.Python ? "True or False" : "true or false"),
        (ValueKind.Text, "text"),
        (ValueKind.List, "a list"),
        (ValueKind.Tuple, "a tuple"),
        (ValueKind.Dictionary, "a dictionary"),
        (ValueKind.Set, "a set"),
        (ValueKind.Object, "an object"),
    ];

    /// <summary>A number and the bounds on it, where they are plain: "a whole number of 0 or more", "a number from 1 to 5", "0".</summary>
    private static string NumberSaid(bool whole, Interval range)
    {
        var noun = whole ? "a whole number" : "a number";
        if (range.IsEmpty || range.IsTop) return noun;

        var (low, high) = (Plain(range.Low), Plain(range.High));
        return (low, high) switch
        {
            ({ } only, { }) when range.IsExact => only,
            ({ } from, { } to) => $"{noun} from {from} to {to}",
            ({ } from, null) when range.High >= Unbounded => $"{noun} of {from} or more",
            (null, { } to) when range.Low <= -Unbounded => $"{noun} of {to} or less",
            _ => noun,
        };
    }

    /// <summary>
    /// Past this, a bound is the most a type can hold - JavaScript's largest number, a long's - not one the program set, and
    /// is left unsaid: "of -1 or more" is as true of every value given back, and says what matters.
    /// </summary>
    private const double Unbounded = 1e15;

    /// <summary>A bound as written, when it is an ordinary number - not an infinity, nor too large or too small a fraction to write.</summary>
    private static string? Plain(double bound) =>
        double.IsNaN(bound) || Math.Abs(bound) >= Unbounded || bound != 0 && Math.Abs(bound) < 1e-9
            ? null
            : bound.ToString("0.############", CultureInfo.InvariantCulture);
}
