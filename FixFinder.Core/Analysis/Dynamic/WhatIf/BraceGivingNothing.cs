using System.Text.RegularExpressions;
using FixFinder.Core.LocalFixes.Rules;

namespace FixFinder.Core.Analysis.Dynamic;

/// <summary>
/// A copy for a language whose functions return what they give back: each value they return is passed through Axiom's
/// function where it is written, which <see cref="BraceCode"/> says of every return.
/// </summary>
internal abstract class BraceGivingNothing(BraceDialect dialect) : GivingNothing
{
    public BraceDialect Dialect => dialect;

    public abstract GivingBack GivesBack { get; }

    public override bool BuildsTheCopyWithACrashReport => dialect.BuildsTheCopyWithACrashReport;

    protected override IReadOnlyList<string> Blanked(IReadOnlyList<string> lines) => dialect.Blanked(lines);

    /// <summary>
    /// The file's functions that give back nothing in one place and a value in another, each with every place it gives
    /// something back - leaving out one with a place that cannot be read, and one whose header says it cannot be changed so.
    /// </summary>
    public override IReadOnlyList<GivesNothing> FunctionsOf(CodeLines code)
    {
        var givers = new List<GivesNothing>();
        var read = new BraceCode(dialect, code.Written, code.Masked);

        foreach (var function in read.Functions)
        {
            // A header's types are read from the line as written: the blanked one changes a Rust lifetime.
            var header = code.Masked[function.Header - 1];
            if (!CanBeChanged(header, function, code) || ResultType(header, code.Written[function.Header - 1], function.Name) is not { } resultType) continue;
            if (read.EveryPlaceGivenBack(function, GivesBack) is not { } places || !places.Any(place => place.Missing is null)) continue;
            if (places.FirstOrDefault(place => place.Missing is not null)?.Missing is { } missing) givers.Add(new GivesNothing(function, resultType, missing, places));
        }

        return givers;
    }

    /// <summary>Whether a function with this header gives what it returns straight to its caller: not a generator, which gives it bit by bit.</summary>
    protected virtual bool CanBeChanged(string header, BraceFunction function, CodeLines code) => true;

    /// <summary>The type the header says the function gives back; "" where the language needs none; null when a function of that type is not tried.</summary>
    /// <param name="header">The header's line with its text and comments blanked, which says where things are.</param>
    /// <param name="written">The header's line as written, as long as the blanked one, which says what they are.</param>
    protected virtual string? ResultType(string header, string written, string name) => "";

    /// <summary>What passes a value the function gives back through Axiom's function: the text put before the value and after it.</summary>
    protected abstract (string Before, string After) Passing(GivesNothing function);

    /// <summary>The changes to one function: what it returns, wherever it returns a value, passed through Axiom's function.</summary>
    protected override IEnumerable<LineChange> ChangesTo(GivesNothing function, CodeLines code)
    {
        var (before, after) = Passing(function);

        foreach (var value in function.Places.Where(place => place.Missing is null).Select(place => place.Value).OfType<ValueWritten>())
        {
            yield return new LineChange(value.FirstLine, value.FirstColumn, 0, before);
            yield return new LineChange(value.LastLine, value.AfterColumn, 0, after);
        }
    }

    /// <summary>What the header has before the function's name, with the words that are not part of a type taken off.</summary>
    /// <param name="notTheType">The words that may come before the type: public, static.</param>
    protected static string? TypeBefore(string header, string name, string notTheType)
    {
        if (NamedIn(header, name) is not { } at) return null;

        var before = Regex.Replace(header[..at], $@"^\s*(?:(?:@\w+(?:\([^)]*\))?|{notTheType})\s+)*", "").Trim();
        if (!before.StartsWith('<')) return before;

        // A method's own type parameters, <T>, come before the type it gives back.
        var depth = 0;
        for (var index = 0; index < before.Length; index++)
        {
            if (before[index] == '<') depth++;
            else if (before[index] == '>' && --depth == 0) return before[(index + 1)..].Trim();
        }

        return null;
    }

    /// <summary>Where the function's name is in its header, before its parameters - or null.</summary>
    protected static int? NamedIn(string header, string name) =>
        Regex.Match(header, $@"(?<![\w.]){Regex.Escape(name)}\s*(?:<[^()]*>|\[[^\]]*\])?\s*\(") is { Success: true } named ? named.Index : null;

    /// <summary>What the header has between the ) that closes the function's parameters and the { of its body, or null.</summary>
    protected static string? AfterParameters(string header, string written, string name)
    {
        if (NamedIn(header, name) is not { } at || Brackets.ClosingParenthesis(header, header.IndexOf('(', at)) is not { } closing) return null;
        var body = header.LastIndexOf('{');
        return body > closing ? written[(closing + 1)..body].Trim() : null;
    }
}
