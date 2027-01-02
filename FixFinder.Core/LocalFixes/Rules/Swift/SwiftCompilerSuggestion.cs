using System.Text.RegularExpressions;
using FixFinder.Core.Execution;
using FixFinder.Core.Parsing;
using FixFinder.Core.Parsing.Parsers;

namespace FixFinder.Core.LocalFixes.Rules;

/// <summary>
/// The change swiftc itself suggests, made as it describes it. One given with the message is made as it stands, unless what stands on the
/// line shows it is not what was meant; of those given as notes, which are ways to choose between, only one that changes no meaning is made.
/// One with a blank in it is never made, nor one that only quietens a warning, nor a ! that stops the program where there is nothing.
/// </summary>
public sealed partial class SwiftCompilerSuggestion : ILocalFixRule
{
    public string Id => "swift-compiler-suggestion";

    /// <summary>What swiftc says of a note's change that is worth making.</summary>
    [GeneratedRegex(@"^change 'let' to 'var'|^mark method 'mutating'|^did you mean to use 'try'\?$|^add 'async' to function|^chain the optional using")]
    private static partial Regex WorthMaking();

    /// <summary>
    /// What a change given with its message does not put right: text mixed with numbers made "anything", a closure's value thrown away
    /// unread, or a name nothing uses taken out of sight.
    /// </summary>
    [GeneratedRegex(@"^heterogeneous collection|^contextual type for closure|never used|is unused")]
    private static partial Regex OnlyQuietens();

    [GeneratedRegex(@"^\s*(?:\}\s*)?(?:else\s+)?(?:if|while|guard)\b")]
    private static partial Regex IsATest();

    [GeneratedRegex(@"^[-+*/%?:.=<>&|!]")]
    private static partial Regex StartsWithASign();

    public LocalFix? Propose(LocalFixContext context)
    {
        if (context.Error is not { LanguageId: "swift", Suggestions.Count: > 0 } error || SwiftCode.Where(context) is not { } at) return null;

        foreach (var suggestion in error.Suggestions.Where(each => IsWorthMaking(each, error.Message ?? "", at)))
        {
            var files = suggestion.Edits.Select(edit => edit.File).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            if (files.Count != 1 || SourceOf(context, files[0]) is not { } source || !SwiftProgram.IsSwift(source.Path)) continue;

            var said = suggestion.Said.Split('\n')[0];
            var isItsOwn = suggestion.Certainty == SuggestionCertainty.Certain;
            var made = SuggestedEdits.Made(source, suggestion, ColumnsOf.Bytes, Id, isItsOwn ? "Make the change Swift suggests" : $"Do as Swift suggests: {said}",
                $"The Swift compiler itself gives this change{(isItsOwn ? " with its message" : $" - {said}")}, and Axiom checked a copy with it to see that it builds.");
            if (made is not null) return made;
        }

        return null;
    }

    private static bool IsWorthMaking(SuggestedChange suggestion, string message, SwiftCode.Place at)
    {
        if (suggestion.Certainty == SuggestionCertainty.Possible)
        {
            // A let that is given its value twice is not made right by letting it change.
            return WorthMaking().IsMatch(suggestion.Said) && !message.StartsWith("immutable value", StringComparison.Ordinal);
        }

        if (suggestion.Certainty != SuggestionCertainty.Certain || OnlyQuietens().IsMatch(message)) return false;

        var rest = at.Masked[Math.Min(at.Start, at.Masked.Length)..].TrimStart();

        // A ; between a value and a sign would part one sum into two.
        if (message.StartsWith("consecutive statements", StringComparison.Ordinal)) return !StartsWithASign().IsMatch(rest);

        // Where nothing follows on the line, what is missing is the bracket that closes it, and a comma would take in the next line.
        if (message.StartsWith("expected ',' separator", StringComparison.Ordinal)) return rest.Length > 0;

        // Outside a test, a number where a true or false should be is usually the wrong answer, not one to compare with 0.
        if (message.Contains("cannot be used as a boolean", StringComparison.Ordinal)) return IsATest().IsMatch(at.Masked);

        // An empty case is most often two cases meant to share what comes next, which a break would leave out.
        if (message.StartsWith("'case' label", StringComparison.Ordinal)) return at.Code.Skip(at.Number).FirstOrDefault(line => line.Trim().Length > 0)?.Trim() is "}";

        return true;
    }

    private static SourceFile? SourceOf(LocalFixContext context, string named)
    {
        if (context.Frame?.File is { } errorFile && Path.GetFileName(errorFile).Equals(Path.GetFileName(named), StringComparison.OrdinalIgnoreCase)) return context.Read(errorFile);
        return context.Read(named);
    }
}
