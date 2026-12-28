using System.Text.RegularExpressions;
using FixFinder.Core.Analysis.Ir;

namespace FixFinder.Core.Analysis;

/// <summary>What can be told from a search's own pattern, written out in the call.</summary>
public static class PatternTexts
{
    /// <summary>Texts of different kinds: a pattern that matches at the start of every one of them, and of nothing at all, needs nothing of the text.</summary>
    private static readonly IReadOnlyList<string> Samples = ["", "a", "Z", "0", " ", "\n", "\u0001", "\u00e9", "(", "-"];

    /// <summary>What a pattern asks of the text round a match, which can fail however empty the match may be.</summary>
    private static readonly IReadOnlyList<string> AsksOfWhatIsAround = ["$", "(?=", "(?!", "(?<", "\\b", "\\B", "\\Z", "\\z", "(?("];

    /// <summary>
    /// Whether <c>re.match(pattern, text)</c> or <c>re.search(pattern, text)</c> finds something in any text, so what it
    /// gives back is never None: the pattern, written out in the call, matches nothing at all - <c>\s*</c>, <c>(\d+)?</c> -
    /// and asks nothing of the text round it. <c>re.fullmatch</c> has the whole text to match, so it is not one.
    /// </summary>
    public static bool AlwaysFindSomething(Call call) =>
        call is { Callee: Member { MemberName: "match" or "search" }, Arguments: [{ Name: null, Value: Literal { Value: string pattern } }, ..] } && MatchesNothingAtAll(pattern);

    private static bool MatchesNothingAtAll(string pattern)
    {
        if (AsksOfWhatIsAround.Any(asked => pattern.Contains(asked, StringComparison.Ordinal))) return false;

        try
        {
            var read = new Regex(pattern.Replace("(?P<", "(?<", StringComparison.Ordinal), RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(50));
            return Samples.All(sample => read.Match(sample) is { Success: true, Index: 0 });
        }
        catch (Exception unreadable) when (unreadable is ArgumentException or RegexMatchTimeoutException)
        {
            return false;
        }
    }
}
