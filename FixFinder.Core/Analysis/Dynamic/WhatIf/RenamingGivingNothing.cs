using System.Text.RegularExpressions;

namespace FixFinder.Core.Analysis.Dynamic;

/// <summary>
/// The copy for a language whose functions give back what their last expression gives - Elixir, Erlang, F# and OCaml - so
/// there is no return to pass a value through. The function is given a name of Axiom's own where it is written, and a function
/// of the old name, put after it without moving a line, passes whatever it gives back through Axiom's own function. So the
/// first call to give back a value is told as the program runs, whichever clause and branch gave it, as it is for the
/// languages whose returns are passed through one by one.
/// </summary>
/// <remarks>
/// Which functions are tried is read from where they end: the last expression of a body, and of each branch it ends with. One
/// with the word for nothing written where one ends, and something else where another ends, is tried. Nothing more is guessed:
/// nothing given without the word written - by a library call, say - is not said to be one of its places.
/// </remarks>
internal abstract partial class RenamingGivingNothing : GivingNothing
{
    /// <summary>The name a function is given in the copy, by its number.</summary>
    protected static string InnerName(int id) => $"axiom_inner_{id}";

    [GeneratedRegex(@"\baxiom_inner_(?<id>\d+)\b")]
    private static partial Regex InnerNames();

    public override string AsWritten(string said, CodeLines code)
    {
        var names = FunctionsOf(code).ToDictionary(function => function.Id, function => function.Function.Name);
        return InnerNames().Replace(said, inner => names.GetValueOrDefault(int.Parse(inner.Groups["id"].Value), inner.Value));
    }

    /// <summary>
    /// The functions of these that give back nothing in one place and something else in another. The copy knows a function by
    /// the line it starts on, so of two that start on one line neither is tried.
    /// </summary>
    protected static IReadOnlyList<GivesNothing> Givers(IEnumerable<(string Name, int Header, int End, string Missing, IReadOnlyList<GivenBack> Places)> functions) =>
    [
        .. functions
            .GroupBy(function => function.Header)
            .Where(onLine => onLine.Count() == 1)
            .Select(onLine => onLine.Single())
            .Where(function => function.Places.Any(place => place.Missing is not null) && function.Places.Any(place => place.Missing is null))
            .Select(function => new GivesNothing(new BraceFunction(function.Name, function.Header, function.End, []), "", function.Missing,
                [.. function.Places.OrderBy(place => place.Line).ThenBy(place => place.Column)]))
            .OrderBy(function => function.Id),
    ];

    /// <summary>The names of so many parameters, each starting as the language has a variable's name start.</summary>
    protected static IReadOnlyList<string> Parameters(int count, string start) => [.. Enumerable.Range(1, count).Select(number => start + number)];
}
