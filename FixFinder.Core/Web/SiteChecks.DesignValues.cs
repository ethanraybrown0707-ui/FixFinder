using System.Globalization;
using System.Text.RegularExpressions;
using FixFinder.Core.LocalFixes;

namespace FixFinder.Core.Web;

/// <summary>
/// The rest of a design's values counted the way <see cref="ColoursCounted"/> counts its colours - font sizes, font families,
/// spacing, corner radii and shadows: for each, how many declarations set one, how many through var() and from how many
/// custom properties, and how many different values the rest write out. Counts only; nothing is scored, as any score would
/// be a number made up.
/// </summary>
public static partial class SiteChecks
{
    /// <summary>
    /// One kind of design value: what it is called, the properties that set it, how the values a declaration writes out are
    /// read - none when it writes out only a keyword - and the words its note uses.
    /// </summary>
    private sealed record DesignValueKind(
        string Called, string DeclarationsOf, IReadOnlySet<string> Properties, Func<string, IReadOnlyList<string>> ValuesWritten,
        string OneValue, string ManyValues, string LeftOverGive);

    private static readonly IReadOnlySet<string> CssWideKeywords = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "inherit", "initial", "unset", "revert", "revert-layer",
    };

    private static readonly DesignValueKind[] DesignValueKinds =
    [
        new("Font sizes", "of font-size", new HashSet<string>(StringComparer.Ordinal) { "font-size" },
            value => CssWideKeywords.Contains(value.Trim()) ? [] : [Normalised(value)],
            "size", "different sizes", "only a keyword such as inherit"),
        new("Font families", "of font-family", new HashSet<string>(StringComparer.Ordinal) { "font-family" },
            value => CssWideKeywords.Contains(value.Trim()) ? [] : [FontList(value)],
            "list of fonts", "different lists of fonts", "only a keyword such as inherit"),
        new("Spacing", "of a margin, padding or gap", new HashSet<string>(StringComparer.Ordinal)
            {
                "margin", "margin-top", "margin-right", "margin-bottom", "margin-left", "margin-block", "margin-block-start",
                "margin-block-end", "margin-inline", "margin-inline-start", "margin-inline-end", "padding", "padding-top",
                "padding-right", "padding-bottom", "padding-left", "padding-block", "padding-block-start", "padding-block-end",
                "padding-inline", "padding-inline-start", "padding-inline-end", "gap", "row-gap", "column-gap", "grid-gap",
                "grid-row-gap", "grid-column-gap",
            },
            LengthsWritten, "length", "different lengths", "only 0, auto or a keyword"),
        new("Corner radii", "of a border radius", new HashSet<string>(StringComparer.Ordinal)
            {
                "border-radius", "border-top-left-radius", "border-top-right-radius", "border-bottom-right-radius",
                "border-bottom-left-radius", "border-start-start-radius", "border-start-end-radius", "border-end-start-radius",
                "border-end-end-radius",
            },
            LengthsWritten, "length", "different lengths", "only 0 or a keyword"),
        new("Shadows", "of box-shadow or text-shadow", new HashSet<string>(StringComparer.Ordinal) { "box-shadow", "text-shadow" },
            value => value.Trim().Equals("none", StringComparison.OrdinalIgnoreCase) || CssWideKeywords.Contains(value.Trim()) ? [] : [Normalised(value)],
            "shadow", "different shadows", "none or a keyword"),
    ];

    [GeneratedRegex(@"^(?<number>[+-]?(?:\d+\.?\d*|\.\d+))(?<unit>[a-zA-Z]+|%)$")]
    private static partial Regex LengthWritten();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Spaces();

    /// <summary>A value as it is compared: in small letters, with each run of spaces made one.</summary>
    private static string Normalised(string value) => Spaces().Replace(value.Trim().ToLowerInvariant(), " ");

    /// <summary>A font-family list as it is compared: each name without its quotes, in small letters, joined by ", ".</summary>
    private static string FontList(string value) =>
        string.Join(", ", value.Split(',').Select(font => Normalised(font).Trim('"', '\'', ' ')).Where(font => font.Length > 0));

    /// <summary>
    /// The lengths a spacing or radius value writes out, 0 left out as it is no step of a scale: each token of 10px 2rem, or the
    /// whole value when it works one out, as calc(1rem + 2px) does.
    /// </summary>
    private static IReadOnlyList<string> LengthsWritten(string value)
    {
        if (value.Contains('(')) return CssWideKeywords.Contains(value.Trim()) ? [] : [Normalised(value)];

        return value.Split([' ', '\t', '/'], StringSplitOptions.RemoveEmptyEntries)
            .Select(token => LengthWritten().Match(token))
            .Where(length => length.Success && double.Parse(length.Groups["number"].Value, CultureInfo.InvariantCulture) != 0)
            .Select(length => length.Value.ToLowerInvariant())
            .ToList();
    }

    /// <summary>
    /// A note for each kind of design value the stylesheets read set at least once, in the order font sizes, font families,
    /// spacing, corner radii, shadows - each counting its declarations, those through var() and from how many custom
    /// properties, and the different values the rest write out.
    /// </summary>
    public static IEnumerable<string> DesignValuesCounted(IReadOnlyList<SourceFile> read)
    {
        var declarations = read.Where(source => WebSources.IsWeb(source.Path))
            .SelectMany(source => WebSources.StyleSheetsOf(source).SelectMany(sheet => sheet.Rules).SelectMany(rule => rule.Declarations))
            .Where(declaration => declaration.HasColon && !declaration.IsCustom)
            .ToList();

        static string Counted(int count, string one, string many) => $"{count} {(count == 1 ? one : many)}";

        foreach (var kind in DesignValueKinds)
        {
            var ofThisKind = declarations.Where(declaration => kind.Properties.Contains(declaration.Property)).ToList();
            if (ofThisKind.Count == 0) continue;

            var throughVariables = ofThisKind.Where(declaration => AnyVariableUsed().IsMatch(declaration.Value)).ToList();
            var variablesUsed = throughVariables.SelectMany(declaration => VariableUsed().Matches(declaration.Value).Select(used => used.Groups["name"].Value))
                .Distinct(StringComparer.Ordinal).Count();
            var writtenOut = ofThisKind.Where(declaration => !AnyVariableUsed().IsMatch(declaration.Value))
                .Select(declaration => kind.ValuesWritten(declaration.Value)).Where(values => values.Count > 0).ToList();
            var differentValues = writtenOut.SelectMany(values => values).Distinct(StringComparer.Ordinal).Count();

            var said = $"{kind.Called} in the stylesheets read: {Counted(ofThisKind.Count, "declaration", "declarations")} {kind.DeclarationsOf} - " +
                       $"{throughVariables.Count} through var(), from {Counted(variablesUsed, "custom property", "custom properties")}, and " +
                       $"{writtenOut.Count} written out, in {Counted(differentValues, kind.OneValue, kind.ManyValues)}.";
            var leftOver = ofThisKind.Count - throughVariables.Count - writtenOut.Count;
            yield return leftOver switch
            {
                0 => said,
                1 => said + $" The other one gives {kind.LeftOverGive}, and is counted as neither.",
                _ => said + $" The other {leftOver} give {kind.LeftOverGive}, and are counted as neither.",
            };
        }
    }
}
