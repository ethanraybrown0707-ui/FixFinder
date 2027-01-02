using System.Text.RegularExpressions;
using FixFinder.Core.Execution;
using FixFinder.Core.Parsing;

namespace FixFinder.Core.LocalFixes.Rules;

/// <summary>
/// The change rustc itself suggests with an error or a warning, made as rustc describes it. rustc marks each suggestion
/// with how sure it is: one it is sure of is made as it stands; one it is not sure of is made only when it is a name it
/// thinks was meant, the use line for the one item it found, or the "{}" a println! is missing. One with a blank in it -
/// todo!(), /* i32 */ - is never made, and nor is one that only quietens a warning: an _ in front of an unused name, or
/// let _ = in front of a value thrown away. Every change is compiled in a copy before it is offered, as every rule's is.
/// </summary>
public sealed partial class RustCompilerSuggestion : ILocalFixRule
{
    public string Id => "rust-compiler-suggestion";

    /// <summary>What rustc says of a change it is not sure of, when the change is one worth making: a name, an import, a "{}".</summary>
    [GeneratedRegex(@"similar name|^consider importing this (?:struct|enum|function|trait|type alias|module|macro|constant|unit struct)\b|you might be missing a string literal")]
    private static partial Regex WorthMakingThoughUnsure();

    /// <summary>What rustc says of a change that only quietens a warning rather than correcting anything.</summary>
    [GeneratedRegex(@"^if this is intentional|let _ = \.\.\.|^remove the whole")]
    private static partial Regex OnlyQuietens();

    public LocalFix? Propose(LocalFixContext context)
    {
        if (context.Error.LanguageId != "rust" || context.Error.Suggestions.Count == 0) return null;

        foreach (var suggestion in context.Error.Suggestions)
        {
            if (!WorthMaking(suggestion)) continue;
            if (Made(context, suggestion) is { } fix) return fix;
        }

        return null;
    }

    private static bool WorthMaking(SuggestedChange suggestion) => suggestion.Certainty switch
    {
        SuggestionCertainty.Certain => !OnlyQuietens().IsMatch(suggestion.Said),
        SuggestionCertainty.Possible => WorthMakingThoughUnsure().IsMatch(suggestion.Said),
        _ => false,
    };

    /// <summary>The suggestion's edits made to the lines they are on, as one change - or null when they are not all in one file here.</summary>
    private LocalFix? Made(LocalFixContext context, SuggestedChange suggestion)
    {
        var files = suggestion.Edits.Select(edit => edit.File).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (files.Count != 1 || SourceOf(context, files[0]) is not { } source || !RustProgram.IsRust(source.Path)) return null;

        var said = suggestion.Said.Length == 0 ? "make this change" : suggestion.Said;

        return SuggestedEdits.Made(source, suggestion, ColumnsOf.Characters, Id, $"Do as rustc suggests: {said}",
            suggestion.Certainty == SuggestionCertainty.Certain
                ? $"rustc itself suggests this change, and marks it as right as it stands: {said}."
                : $"rustc itself suggests this change - {said} - and Axiom compiled it in a copy to see that it builds.");
    }

    /// <summary>The file an edit is in: the error's own file when it is that one, as rustc named it from where it ran.</summary>
    private static SourceFile? SourceOf(LocalFixContext context, string named)
    {
        if (context.Frame?.File is { } errorFile &&
            Path.GetFullPath(errorFile).EndsWith(named.Replace('/', Path.DirectorySeparatorChar), StringComparison.OrdinalIgnoreCase))
            return context.Read(errorFile);

        return context.Read(named);
    }
}
