using System.Globalization;
using System.Text.RegularExpressions;
using FixFinder.Core.Checking;
using FixFinder.Core.LocalFixes;
using FixFinder.Core.Web;

namespace FixFinder.Core.Logic;

/// <summary>
/// Mistakes in CSS - in a stylesheet, a page's style elements or its style attributes - read without a browser: what a browser
/// skips (a property CSS does not have, a length with no unit, a colour that is not one, a declaration with no colon, two
/// declarations run together by a missing ;, a rule a stray } spoils, rules a { that is never closed takes in) and what has an
/// effect other than the one written (a declaration a later one overrides, a z-index that cannot work, a width wider than a
/// phone, text too faint on its background, content cut off or moved off the screen).
/// </summary>
/// <remarks>
/// What a browser skips is what CSS Syntax Module Level 3 and each property's definition say it skips. The properties and
/// colours known are the W3C's own lists, in <see cref="CssVocabulary"/>. A contrast is worked out with WCAG 2.2's formula
/// for relative luminance, from colours written as #hex, a name or rgb() in the rule itself; a colour from anywhere else is
/// not guessed at.
/// </remarks>
public static partial class CssLogicPatterns
{
    private static readonly IReadOnlySet<string> StyleFiles = CodePattern.Files(".css", ".html", ".htm");

    /// <summary>A phone screen's width, in CSS pixels: 390, as the iPhone 12, 13 and 14 are - and many phones are narrower.</summary>
    public const int PhoneWidth = 390;

    /// <summary>The contrast WCAG 2.2 asks of ordinary text, at its AA level, and of large text.</summary>
    public const double OrdinaryTextContrast = 4.5, LargeTextContrast = 3.0;

    private static WebPattern Pattern(string id, Func<string, SourceFile, IEnumerable<LogicFinding>> find, Severity severity, Confidence confidence = Confidence.Certain) =>
        new(id, StyleFiles, find, severity, confidence);

    public static IReadOnlyList<ILogicPattern> All { get; } =
    [
        Pattern("css-unknown-property", UnknownProperty, Severity.Error),
        Pattern("css-no-colon", NoColon, Severity.Error),
        Pattern("css-length-without-unit", LengthWithoutUnit, Severity.Error),
        Pattern("css-hex-colour-wrong-length", HexColourWrongLength, Severity.Error),
        Pattern("css-unknown-colour", UnknownColour, Severity.Error),
        Pattern("css-missing-semicolon", MissingSemicolon, Severity.Error),
        Pattern("css-block-never-closed", BlockNeverClosed, Severity.Error),
        Pattern("css-brace-closes-nothing", BraceClosesNothing, Severity.Error),
        Pattern("css-property-set-twice", PropertySetTwice, Severity.Warning),
        Pattern("css-rule-overridden-later", RuleOverriddenLater, Severity.Suggestion),
        Pattern("css-wider-than-phone", WiderThanPhone, Severity.Warning, Confidence.Likely),
        Pattern("css-z-index-unpositioned", ZIndexUnpositioned, Severity.Suggestion, Confidence.Possible),
        Pattern("css-z-index-far-above", ZIndexFarAbove, Severity.Suggestion),
        Pattern("css-moved-off-screen", MovedOffScreen, Severity.Suggestion),
        Pattern("css-fixed-height-clips", FixedHeightClips, Severity.Suggestion, Confidence.Likely),
        Pattern("css-low-contrast", LowContrast, Severity.Warning),
        Pattern("css-focus-outline-removed", FocusOutlineRemoved, Severity.Warning, Confidence.Likely),
    ];

    private static IEnumerable<(CssRule Rule, CssDeclaration Declaration)> Declarations(SourceFile source) =>
        WebSources.StyleSheetsOf(source).SelectMany(sheet => sheet.StyleDeclarations);

    /// <summary>A declaration as it is quoted in a message: whole when short, its property alone when long.</summary>
    private static string Quoted(CssDeclaration declaration) =>
        declaration.Written.Length <= 60 && !declaration.Written.Contains('\n') ? $"`{declaration.Written}`" : $"`{declaration.Property}`";

    [GeneratedRegex(@"^[a-z][a-z0-9-]*$")]
    private static partial Regex PropertyName();

    /// <summary>A property name CSS does not have - colour, widht - which a browser skips, with the nearest it has when one is near.</summary>
    private static IEnumerable<LogicFinding> UnknownProperty(string id, SourceFile source)
    {
        foreach (var (_, declaration) in Declarations(source))
        {
            if (!declaration.HasColon || declaration.IsCustom || declaration.IsPrefixed || !PropertyName().IsMatch(declaration.Property)) continue;
            if (CssVocabulary.Properties.Contains(declaration.Property)) continue;

            var nearest = Nearest(declaration.Property, CssVocabulary.Properties);
            yield return new LogicFinding(id, declaration.Line,
                $"`{declaration.Property}` is not a CSS property, so browsers skip {Quoted(declaration)}" +
                (nearest is null ? "" : $" - the nearest property is `{nearest}`"), null);
        }
    }

    /// <summary>A known property and a value with no colon between them - color red - which is no declaration a browser reads.</summary>
    private static IEnumerable<LogicFinding> NoColon(string id, SourceFile source)
    {
        foreach (var (_, declaration) in Declarations(source))
        {
            if (declaration.HasColon) continue;
            var words = declaration.Written.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (words.Length < 2 || !CssVocabulary.Properties.Contains(words[0].ToLowerInvariant())) continue;

            yield return new LogicFinding(id, declaration.Line,
                $"`{declaration.Written}` has no colon between `{words[0]}` and its value, so browsers skip it", null);
        }
    }

    /// <summary>Properties whose value is a length - or a percentage - alone, never a bare number.</summary>
    private static readonly IReadOnlySet<string> LengthProperties = new HashSet<string>(StringComparer.Ordinal)
    {
        "width", "height", "min-width", "min-height", "max-width", "max-height", "inline-size", "block-size", "min-inline-size",
        "min-block-size", "max-inline-size", "max-block-size", "top", "right", "bottom", "left", "margin-top", "margin-right",
        "margin-bottom", "margin-left", "padding-top", "padding-right", "padding-bottom", "padding-left", "font-size",
        "letter-spacing", "word-spacing", "text-indent", "border-top-width", "border-right-width", "border-bottom-width",
        "border-left-width", "outline-width", "outline-offset", "flex-basis", "column-width", "row-gap", "column-gap",
        "margin", "padding", "inset", "gap", "border-width", "border-radius", "border-spacing",
    };

    [GeneratedRegex(@"^[+-]?(?:\d+\.?\d*|\.\d+)$")]
    private static partial Regex BareNumber();

    /// <summary>A length property given a number other than 0 with no unit - width: 100 - which a page with a doctype skips.</summary>
    private static IEnumerable<LogicFinding> LengthWithoutUnit(string id, SourceFile source)
    {
        foreach (var (_, declaration) in Declarations(source))
        {
            if (!declaration.HasColon || !LengthProperties.Contains(declaration.Property)) continue;

            var parts = declaration.Value.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            var bare = parts.FirstOrDefault(part => BareNumber().IsMatch(part) && double.Parse(part, CultureInfo.InvariantCulture) != 0);
            if (bare is null || parts.Any(part => part.Contains('(') || part == "/")) continue;

            yield return new LogicFinding(id, declaration.Line,
                $"`{bare}` in {Quoted(declaration)} has no unit, so browsers skip the declaration in any page with <!DOCTYPE html> - " +
                "a length other than 0 needs one, such as px", null);
        }
    }

    /// <summary>The value with what is in quotes and in url(...) taken out, so a # in either is not read as a colour.</summary>
    private static string OutsideTextAndUrls(string value) => UrlOrText().Replace(value, " ");

    [GeneratedRegex(@"url\([^)]*\)|""[^""]*""|'[^']*'", RegexOptions.IgnoreCase)]
    private static partial Regex UrlOrText();

    [GeneratedRegex(@"#(?<digits>[0-9a-zA-Z]+)")]
    private static partial Regex Hash();

    /// <summary>A # colour whose digits are not 3, 4, 6 or 8 hexadecimal ones - #12345, #ggg - which is no colour.</summary>
    private static IEnumerable<LogicFinding> HexColourWrongLength(string id, SourceFile source)
    {
        foreach (var (_, declaration) in Declarations(source))
        {
            if (!declaration.HasColon || declaration.IsCustom) continue;

            foreach (Match hash in Hash().Matches(OutsideTextAndUrls(declaration.Value)))
            {
                var digits = hash.Groups["digits"].Value;
                if (digits.All(Uri.IsHexDigit) && digits.Length is 3 or 4 or 6 or 8) continue;

                yield return new LogicFinding(id, declaration.Line,
                    $"`{hash.Value}` is not a colour - one is 3, 4, 6 or 8 hexadecimal digits, 0 to 9 and a to f, after the # - so browsers skip {Quoted(declaration)}",
                    null);
                break;
            }
        }
    }

    /// <summary>Properties whose value is one colour alone.</summary>
    private static readonly IReadOnlySet<string> ColourProperties = new HashSet<string>(StringComparer.Ordinal)
    {
        "color", "background-color", "border-top-color", "border-right-color", "border-bottom-color", "border-left-color",
        "text-decoration-color", "column-rule-color", "text-emphasis-color", "flood-color", "lighting-color", "stop-color",
    };

    [GeneratedRegex(@"^[a-zA-Z]+$")]
    private static partial Regex OneWord();

    /// <summary>A colour property given a word that is no colour - grren, lightgrey's misspellings - which a browser skips.</summary>
    private static IEnumerable<LogicFinding> UnknownColour(string id, SourceFile source)
    {
        foreach (var (_, declaration) in Declarations(source))
        {
            if (!declaration.HasColon || !ColourProperties.Contains(declaration.Property) || !OneWord().IsMatch(declaration.Value)) continue;

            var word = declaration.Value.ToLowerInvariant();
            if (CssVocabulary.IsColourWord(word) || CssVocabulary.EveryPropertysWords.Contains(word)) continue;

            var nearest = Nearest(word, CssVocabulary.NamedColours.Keys.ToHashSet());
            yield return new LogicFinding(id, declaration.Line,
                $"`{declaration.Value}` is not a colour, so browsers skip {Quoted(declaration)}" + (nearest is null ? "" : $" - the nearest colour name is `{nearest}`"),
                null);
        }
    }

    [GeneratedRegex(@"\n[ \t]*(?<property>-?[a-zA-Z][a-zA-Z0-9-]*)[ \t]*:")]
    private static partial Regex NextDeclarationOnItsOwnLine();

    /// <summary>
    /// A declaration whose value runs on to the next line's property - a ; missing at the end of a line - so the two are read
    /// as one value, which neither property takes, and both are skipped.
    /// </summary>
    private static IEnumerable<LogicFinding> MissingSemicolon(string id, SourceFile source)
    {
        foreach (var (_, declaration) in Declarations(source))
        {
            if (!declaration.HasColon || declaration.IsCustom) continue;
            if (NextDeclarationOnItsOwnLine().Match(declaration.Written) is not { Success: true } next) continue;

            var nextProperty = next.Groups["property"].Value.ToLowerInvariant();
            if (!CssVocabulary.Properties.Contains(nextProperty)) continue;

            var lineWithoutSemicolon = declaration.Line + declaration.Written[..next.Index].Count(character => character == '\n');
            yield return new LogicFinding(id, lineWithoutSemicolon,
                $"this line has no ; at its end, so `{declaration.Property}` and `{nextProperty}` on the line after are read as one declaration, " +
                $"and browsers skip both", null);
        }
    }

    /// <summary>A { never closed, with rules written after it - which a browser reads as inside it.</summary>
    private static IEnumerable<LogicFinding> BlockNeverClosed(string id, SourceFile source)
    {
        foreach (var sheet in WebSources.StyleSheetsOf(source))
        {
            foreach (var block in sheet.UnclosedBlocks)
            {
                if (block.FirstInside is not { } first) continue;

                yield return new LogicFinding(id, block.Line,
                    $"the {{ of `{Shortened(block.Opener)}` on this line is never closed, so `{Shortened(first.Selector)}` on line {first.Line} " +
                    "and every rule after it are read as inside it", null);
            }
        }
    }

    /// <summary>A } at the top of a stylesheet that closes nothing: browsers read it as part of the next rule's selector, and skip that rule.</summary>
    private static IEnumerable<LogicFinding> BraceClosesNothing(string id, SourceFile source)
    {
        foreach (var sheet in WebSources.StyleSheetsOf(source))
        {
            foreach (var brace in sheet.StrayCloseBraces)
            {
                if (brace.Spoiled is not { } spoiled) continue;

                yield return new LogicFinding(id, brace.Line,
                    $"this }} closes nothing, so browsers read it as part of the next rule's selector and skip that rule - `{Shortened(spoiled.Selector)}` on line {spoiled.Line}",
                    null);
            }
        }
    }

    /// <summary>
    /// A value every browser reads the same: no function - var(), calc(), a gradient - and no browser's own prefixed word. A
    /// value with a colon in it is two declarations a missing ; ran together, which no browser reads at all.
    /// </summary>
    private static bool Plain(CssDeclaration declaration) =>
        declaration.HasColon && !declaration.IsCustom && !declaration.IsPrefixed && !declaration.Value.Contains('(') && !declaration.Value.Contains(':') &&
        !declaration.Value.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Any(word => word.StartsWith('-') && !char.IsDigit(word.ElementAtOrDefault(1)) && word.ElementAtOrDefault(1) != '.');

    /// <summary>
    /// Words and units CSS added after 2010 - grid, flex, sticky, dvh - which a later declaration may be written in on purpose,
    /// after one an older browser knows, for the older browser to fall back on.
    /// </summary>
    private static readonly string[] NewerWords =
    [
        "grid", "inline-grid", "flex", "inline-flex", "contents", "flow-root", "sticky", "fit-content", "min-content", "max-content",
        "clip", "start", "end", "match-parent", "initial", "unset", "revert", "revert-layer", "dvh", "svh", "lvh", "dvw", "svw", "lvw", "dvb", "svb", "lvb", "dvi", "svi", "lvi", "cqw", "cqh", "cqi", "cqb", "cqmin", "cqmax",
    ];

    [GeneratedRegex(@"[a-z-]+$")]
    private static partial Regex TrailingWord();

    /// <summary>Whether a value is written in a word or unit CSS added after 2010, so the declaration before it may be a fallback.</summary>
    private static bool MayHaveAFallbackBefore(CssDeclaration declaration) =>
        declaration.Value.ToLowerInvariant().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)
            .Any(word => NewerWords.Contains(word) || NewerWords.Contains(TrailingWord().Match(word).Value));

    /// <summary>
    /// A property set twice in one rule, to values every browser reads: one of them - the earlier, unless only it is !important
    /// - has no effect. A second value that is a function or a prefixed word can be a fallback, and is left alone.
    /// </summary>
    private static IEnumerable<LogicFinding> PropertySetTwice(string id, SourceFile source)
    {
        foreach (var sheet in WebSources.StyleSheetsOf(source))
        {
            foreach (var rule in sheet.Rules.Where(rule => rule.Kind != CssRuleKind.Descriptors))
            {
                foreach (var sameProperty in rule.Declarations.Where(Plain).GroupBy(declaration => declaration.Property).Where(group => group.Count() > 1))
                {
                    // The one that wins is the last !important one, or the last of all when none is.
                    var settings = sameProperty.ToList();
                    var wins = settings.LastOrDefault(declaration => declaration.Important) ?? settings[^1];
                    if (MayHaveAFallbackBefore(wins)) continue;

                    foreach (var loses in settings.Where(declaration => declaration != wins))
                    {
                        yield return new LogicFinding(id, loses.Line,
                            $"`{loses.Property}` is set again on line {wins.Line} of this rule, so {Quoted(loses)} has no effect - " +
                            (wins.Important && !loses.Important ? $"{Quoted(wins)} wins, as it is !important" : $"{Quoted(wins)} wins, as it comes later"), null);
                    }
                }
            }
        }
    }

    /// <summary>
    /// The same selector styled twice in the same place - the same @media, the same layer - where both set one property to a
    /// value every browser reads: the earlier has no effect, as the later wins between two selectors that are the same.
    /// </summary>
    private static IEnumerable<LogicFinding> RuleOverriddenLater(string id, SourceFile source)
    {
        foreach (var sheet in WebSources.StyleSheetsOf(source))
        {
            // Rules for the same selector in the same place, each with the next of them - grouped first, so a stylesheet of
            // thousands of rules is read once rather than once for each rule.
            var samePlaceAndSelector = sheet.Rules
                .Where(rule => rule.Kind == CssRuleKind.Style && rule.NestedIn is null && !rule.DroppedForStrayBrace && !rule.Selector.StartsWith('<'))
                .GroupBy(rule => (rule.Selector, Inside: string.Join("\n", rule.Inside)))
                .Where(group => group.Count() > 1)
                .SelectMany(group => group.Zip(group.Skip(1)))
                .OrderBy(pair => pair.First.Line);

            foreach (var (earlier, later) in samePlaceAndSelector)
            {
                foreach (var declaration in earlier.Declarations.Where(Plain))
                {
                    var again = later.Declarations.Where(Plain).LastOrDefault(each => each.Property == declaration.Property);
                    if (again is null || declaration.Important && !again.Important || MayHaveAFallbackBefore(again)) continue;
                    if (earlier.Declarations.Where(Plain).Last(each => each.Property == declaration.Property) != declaration) continue;

                    yield return new LogicFinding(id, declaration.Line,
                        $"`{Shortened(earlier.Selector)}` sets `{declaration.Property}` again on line {again.Line}, so {Quoted(declaration)} here has no effect - " +
                        "the later rule wins", null);
                }
            }
        }
    }

    [GeneratedRegex(@"^(?<number>\d+(?:\.\d+)?)px$", RegexOptions.IgnoreCase)]
    private static partial Regex Pixels();

    /// <summary>
    /// A width or min-width in pixels wider than a phone, outside any @media rule - with no @media rule in the stylesheet
    /// changing the width of the same selector, and, for a width, no max-width keeping it narrower: a min-width wins over a
    /// max-width, so none keeps a min-width narrower - so on a phone the element cannot fit.
    /// </summary>
    private static IEnumerable<LogicFinding> WiderThanPhone(string id, SourceFile source)
    {
        foreach (var sheet in WebSources.StyleSheetsOf(source))
        {
            // The selectors some rule keeps narrower with max-width, and those an @media rule gives another width.
            var keptNarrower = sheet.Rules.Where(other => other.Declarations.Any(declaration => declaration.Property == "max-width"))
                .Select(other => other.Selector).ToHashSet(StringComparer.Ordinal);
            var changedForSmallScreens = sheet.Rules.Where(other => other.IsInMedia && other.Declarations.Any(declaration => declaration.Property is "width" or "min-width"))
                .Select(other => other.Selector).ToHashSet(StringComparer.Ordinal);

            foreach (var rule in sheet.Rules.Where(rule => rule.Kind == CssRuleKind.Style && !rule.IsInMedia && !rule.Selector.StartsWith('<')))
            {
                if (changedForSmallScreens.Contains(rule.Selector)) continue;

                foreach (var declaration in rule.Declarations.Where(declaration => declaration.Property is "width" or "min-width"))
                {
                    if (declaration.Property == "width" && keptNarrower.Contains(rule.Selector)) continue;
                    if (Pixels().Match(declaration.Value) is not { Success: true } pixels) continue;
                    if (double.Parse(pixels.Groups["number"].Value, CultureInfo.InvariantCulture) <= PhoneWidth) continue;

                    yield return new LogicFinding(id, declaration.Line,
                        $"{Quoted(declaration)} is wider than a phone screen {PhoneWidth} pixels across, and no @media rule here changes it, " +
                        "so in a page made for phones - with a viewport meta tag - it cannot fit on such a phone", null);
                }
            }
        }
    }

    [GeneratedRegex(@"[.#]?-?[_a-zA-Z][\w-]*")]
    private static partial Regex SimpleName();

    /// <summary>
    /// The names in the part of each selector that picks the element itself - its last compound: .card in .list .card:hover,
    /// with the element's type and its id - each written as in the selector.
    /// </summary>
    private static IEnumerable<string> NamesOfTheElement(string selectorList) =>
        selectorList.Split(',').SelectMany(selector =>
        {
            var last = Regex.Split(selector.Trim(), @"\s*[\s>+~]\s*").LastOrDefault() ?? "";
            var withoutPseudo = Regex.Replace(last, @"::?[a-zA-Z-]+(?:\([^)]*\))?|\[[^\]]*\]", " ");
            return SimpleName().Matches(withoutPseudo).Select(match => match.Value);
        });

    /// <summary>
    /// A z-index for elements nothing in the stylesheet positions or lays out as flex or grid items: z-index does nothing for an
    /// element that is neither positioned nor a flex or grid item. An element counts as positioned when any rule that sets
    /// position names a class, id or type of it - .card is, when .card:hover or .list .card is; and as a possible flex or grid
    /// item when the stylesheet lays anything out as flex or grid, as the element could be inside it.
    /// </summary>
    private static IEnumerable<LogicFinding> ZIndexUnpositioned(string id, SourceFile source)
    {
        foreach (var sheet in WebSources.StyleSheetsOf(source))
        {
            var laysOutFlexOrGrid = sheet.StyleDeclarations.Any(each => each.Declaration.Property == "display" &&
                each.Declaration.Value.ToLowerInvariant().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Any(word => word is "flex" or "inline-flex" or "grid" or "inline-grid"));
            if (laysOutFlexOrGrid) continue;

            var positionedNames = sheet.Rules
                .Where(rule => rule.Declarations.Any(declaration => declaration.Property == "position" && declaration.Value.Trim().ToLowerInvariant() is not ("static" or "")))
                .SelectMany(rule => NamesOfTheElement(rule.Selector))
                .ToHashSet(StringComparer.Ordinal);

            foreach (var rule in sheet.Rules.Where(rule => rule.Kind == CssRuleKind.Style && rule.NestedIn is null && !rule.Selector.StartsWith('<')))
            {
                var names = NamesOfTheElement(rule.Selector).ToList();
                if (names.Count == 0 || names.Any(positionedNames.Contains)) continue;

                foreach (var declaration in rule.Declarations.Where(declaration => declaration.Property == "z-index" && declaration.Value.Trim() != "auto"))
                {
                    yield return new LogicFinding(id, declaration.Line,
                        $"{Quoted(declaration)} does nothing unless the element is positioned - given position: relative, absolute, fixed or sticky - " +
                        $"or is a flex or grid item, and no rule in this stylesheet positions `{Shortened(rule.Selector)}` or lays anything out as flex or grid", null);
                }
            }
        }
    }

    /// <summary>A z-index of 1000 or more, more than ten times every other z-index in the stylesheet.</summary>
    private static IEnumerable<LogicFinding> ZIndexFarAbove(string id, SourceFile source)
    {
        foreach (var sheet in WebSources.StyleSheetsOf(source))
        {
            var zIndexes = sheet.StyleDeclarations
                .Where(each => each.Declaration.Property == "z-index" && int.TryParse(each.Declaration.Value.Trim(), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out _))
                .Select(each => (each.Declaration, Value: int.Parse(each.Declaration.Value.Trim(), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture)))
                .ToList();

            foreach (var (declaration, value) in zIndexes)
            {
                var others = zIndexes.Where(other => other.Declaration != declaration).Select(other => other.Value).ToList();
                if (value < 1000 || others.Count == 0) continue;

                var nextLargest = others.Max();
                if ((long)value <= 10L * Math.Max(nextLargest, 1)) continue;

                yield return new LogicFinding(id, declaration.Line,
                    $"{Quoted(declaration)} is more than ten times every other z-index in this stylesheet - the next largest is {nextLargest}", null);
            }
        }
    }

    [GeneratedRegex(@"^-(?<number>\d{4,})(?:\.\d+)?px$", RegexOptions.IgnoreCase)]
    private static partial Regex FarNegativePixels();

    /// <summary>How far off the screen counts as moved off it: 5000 pixels, further than a screen is wide.</summary>
    private const int FarOffScreen = 5000;

    /// <summary>
    /// A position or indent of -5000px or more - left: -9999px - which moves the element off the screen: it is not seen, but a
    /// screen reader still reads it. left, top and right move only a positioned element, so for them the rule must position it.
    /// </summary>
    private static IEnumerable<LogicFinding> MovedOffScreen(string id, SourceFile source)
    {
        foreach (var (rule, declaration) in Declarations(source))
        {
            if (declaration.Property is not ("left" or "right" or "top" or "text-indent" or "margin-left" or "margin-top")) continue;
            if (FarNegativePixels().Match(declaration.Value.Trim()) is not { Success: true } far) continue;
            if (int.Parse(far.Groups["number"].Value, CultureInfo.InvariantCulture) < FarOffScreen) continue;

            var moves = declaration.Property is "text-indent" or "margin-left" or "margin-top" ||
                        rule.Declarations.Any(each => each.Property == "position" && each.Value.Trim().ToLowerInvariant() is "absolute" or "fixed" or "relative");
            if (!moves) continue;

            var direction = declaration.Property switch { "right" => "to the right", "top" or "margin-top" => "up", _ => "to the left" };
            yield return new LogicFinding(id, declaration.Line,
                $"{Quoted(declaration)} moves it {far.Groups["number"].Value} pixels {direction}, off the screen: no one sees it there, but a screen reader still reads it out",
                null);
        }
    }

    [GeneratedRegex(@"^\d+(?:\.\d+)?(?:px|em|rem|pt|cm|mm|in)$", RegexOptions.IgnoreCase)]
    private static partial Regex FixedLength();

    /// <summary>A fixed height with overflow hidden or clip in the same rule: whatever needs more room is cut off, with no way to scroll to it.</summary>
    private static IEnumerable<LogicFinding> FixedHeightClips(string id, SourceFile source)
    {
        foreach (var sheet in WebSources.StyleSheetsOf(source))
        {
            foreach (var rule in sheet.Rules.Where(rule => rule.Kind == CssRuleKind.Style))
            {
                var clipped = rule.Declarations.LastOrDefault(declaration => declaration.Property is "overflow" or "overflow-y" &&
                    declaration.Value.Trim().ToLowerInvariant() is "hidden" or "clip");
                var height = rule.Declarations.LastOrDefault(declaration => declaration.Property is "height" or "max-height" && FixedLength().IsMatch(declaration.Value.Trim()));
                if (clipped is null || height is null) continue;

                // A height of 1px or none, with clip or clip-path, is the way to hide something from the eye but not from a
                // screen reader - written to cut everything off.
                var hiddenOnPurpose = Pixels().Match(height.Value.Trim()) is { Success: true } pixels && double.Parse(pixels.Groups["number"].Value, CultureInfo.InvariantCulture) <= 1 ||
                                      rule.Declarations.Any(declaration => declaration.Property is "clip" or "clip-path");
                if (hiddenOnPurpose) continue;

                yield return new LogicFinding(id, height.Line,
                    $"{Quoted(height)} with {Quoted(clipped)} cuts off anything that needs more than {height.Value.Trim()}, with no scroll bar to reach it", null);
            }
        }
    }

    /// <summary>
    /// Text and background colours set in the same rule whose contrast is below what WCAG 2.2 asks of ordinary text, 4.5 to 1 -
    /// worked out exactly from the two colours, each written as #hex, a colour name or rgb() with no transparency.
    /// </summary>
    private static IEnumerable<LogicFinding> LowContrast(string id, SourceFile source)
    {
        foreach (var sheet in WebSources.StyleSheetsOf(source))
        {
            foreach (var rule in sheet.Rules.Where(rule => rule.Kind == CssRuleKind.Style))
            {
                var text = rule.Declarations.LastOrDefault(declaration => declaration.Property == "color");
                var background = rule.Declarations.LastOrDefault(declaration => declaration.Property is "background-color" or "background");
                if (text is null || background is null) continue;

                // A line across the page - hr - has no text, and is given the same colour and background to draw it in one colour.
                if (rule.Selector.Split(',').All(selector => Regex.IsMatch(selector.Trim(), @"(?:^|[\s>+~])hr$", RegexOptions.IgnoreCase))) continue;

                // An image behind the text - a picture or a gradient - is what the text is read against, not the colour.
                var imageBehind = rule.Declarations.Any(declaration => declaration.Property == "background-image" && declaration.Value.Trim().ToLowerInvariant() != "none" ||
                                                                       declaration.Property == "background" && declaration.Value.Contains('('));
                if (imageBehind) continue;
                if (Colours.Opaque(text.Value) is not { } foreground || Colours.Opaque(background.Value) is not { } behind) continue;

                var ratio = Colours.Contrast(foreground, behind);
                if (ratio >= OrdinaryTextContrast) continue;

                var shown = Math.Floor(ratio * 100) / 100;
                yield return new LogicFinding(id, text.Line,
                    $"`{text.Value.Trim()}` text on `{background.Value.Trim()}` has a contrast of {shown.ToString("0.00", CultureInfo.InvariantCulture)} to 1 - " +
                    (ratio >= LargeTextContrast
                        ? "WCAG 2.2 asks for 4.5 to 1 for ordinary text, so this is enough only for large text"
                        : "WCAG 2.2 asks for 4.5 to 1 for ordinary text, and 3 to 1 even for large text"), null);
            }
        }
    }

    /// <summary>A selector or prelude short enough to quote: the first 50 characters of a long one.</summary>
    private static string Shortened(string selector) => selector.Length <= 50 ? selector : selector[..50].TrimEnd() + "...";

    /// <summary>
    /// The one word of <paramref name="known"/> nearest <paramref name="word"/> - at most two letters added, taken away, changed
    /// or swapped - or null when none is that near, or two are as near as each other.
    /// </summary>
    internal static string? Nearest(string word, IEnumerable<string> known)
    {
        var best = int.MaxValue;
        string? nearest = null;
        var tied = false;

        foreach (var candidate in known)
        {
            if (Math.Abs(candidate.Length - word.Length) > 2) continue;
            var distance = Distance(word, candidate);
            if (distance < best)
            {
                (best, nearest, tied) = (distance, candidate, false);
            }
            else if (distance == best)
            {
                tied = true;
            }
        }

        return best <= 2 && best < word.Length && !tied ? nearest : null;
    }

    /// <summary>How many letters must be added, taken away, changed or swapped with the next to make one word the other.</summary>
    private static int Distance(string from, string to)
    {
        var rows = new int[from.Length + 1, to.Length + 1];
        for (var row = 0; row <= from.Length; row++) rows[row, 0] = row;
        for (var column = 0; column <= to.Length; column++) rows[0, column] = column;

        for (var row = 1; row <= from.Length; row++)
        {
            for (var column = 1; column <= to.Length; column++)
            {
                var change = from[row - 1] == to[column - 1] ? 0 : 1;
                rows[row, column] = Math.Min(Math.Min(rows[row - 1, column] + 1, rows[row, column - 1] + 1), rows[row - 1, column - 1] + change);
                if (row > 1 && column > 1 && from[row - 1] == to[column - 2] && from[row - 2] == to[column - 1])
                    rows[row, column] = Math.Min(rows[row, column], rows[row - 2, column - 2] + 1);
            }
        }

        return rows[from.Length, to.Length];
    }

    /// <summary>The properties that draw how a focused element looks, other than its outline: a rule setting one draws a focus indicator of its own.</summary>
    private static bool DrawsAnIndicator(CssDeclaration declaration) =>
        declaration.Property is "box-shadow" or "color" or "transform" or "filter" or "text-decoration" or "text-decoration-line" or "text-underline-offset"
        || declaration.Property.StartsWith("border", StringComparison.Ordinal) || declaration.Property.StartsWith("background", StringComparison.Ordinal)
        || (declaration.Property == "outline" && !IsNoOutline(declaration))
        || (declaration.Property is "outline-style" or "outline-width" && !IsNoOutline(declaration));

    /// <summary>Whether a declaration takes the outline away: outline or outline-style none, or an outline or outline-width of 0.</summary>
    private static bool IsNoOutline(CssDeclaration declaration)
    {
        var value = declaration.Value.Replace("!important", "", StringComparison.OrdinalIgnoreCase).Trim().ToLowerInvariant();
        return declaration.Property switch
        {
            "outline" => value is "none" or "0" or "0px" || value.Split(' ', StringSplitOptions.RemoveEmptyEntries).Contains("none"),
            "outline-style" => value == "none",
            "outline-width" => value is "0" or "0px",
            _ => false,
        };
    }

    /// <summary>
    /// An outline taken away from a focused element - a:focus { outline: none } - with nothing else in the stylesheet drawing a
    /// focus indicator for it: the ring a browser draws round the control the keyboard is on goes, so someone using the
    /// keyboard cannot see where they are. :focus:not(:focus-visible), which takes it away only for a mouse, is left alone.
    /// </summary>
    private static IEnumerable<LogicFinding> FocusOutlineRemoved(string id, SourceFile source)
    {
        foreach (var sheet in WebSources.StyleSheetsOf(source))
        {
            var focusRules = sheet.Rules.Where(rule => rule.Kind == CssRuleKind.Style).Select(rule => (Rule: rule, Parts: FocusParts(rule.Selector))).Where(each => each.Parts.Count > 0).ToList();
            var drawnElsewhere = focusRules.Where(each => each.Rule.Declarations.Any(DrawsAnIndicator)).SelectMany(each => each.Parts.Select(BaseOf)).ToHashSet(StringComparer.Ordinal);

            foreach (var (rule, parts) in focusRules)
            {
                if (rule.Declarations.LastOrDefault(declaration => declaration.Property is "outline" or "outline-style" or "outline-width") is not { } removed || !IsNoOutline(removed)) continue;
                if (rule.Declarations.Any(DrawsAnIndicator)) continue;
                var bare = parts.Where(part => !drawnElsewhere.Contains(BaseOf(part))).ToList();
                if (bare.Count == 0) continue;

                yield return new LogicFinding(id, removed.Line,
                    $"{Quoted(removed)} takes away the ring browsers draw round a focused control, on `{string.Join(", ", bare)}`, and nothing in this " +
                    "stylesheet draws another for it - so someone using the keyboard cannot see which control they are on; draw one instead, with a " +
                    "box-shadow or a border in `:focus-visible`, or keep the outline", null);
            }
        }
    }

    /// <summary>The parts of a selector, between its commas, that style a focused element - :focus or :focus-visible, not :focus-within, and not :focus:not(:focus-visible).</summary>
    private static List<string> FocusParts(string selector) =>
        [.. selector.Split(',').Select(part => part.Trim())
            .Where(part => Regex.IsMatch(part, @":focus(?:-visible)?(?![-\w])") && !part.Contains(":not(:focus-visible)", StringComparison.Ordinal))];

    /// <summary>A focus selector with its focus taken off - a:focus as a - so that rules for the same element can be matched.</summary>
    private static string BaseOf(string part) => Regex.Replace(part, @":focus(?:-visible)?(?![-\w])", "").Trim();
}

/// <summary>Colours read from CSS and the contrast between two, as WCAG 2.2 works it out.</summary>
public static partial class Colours
{
    [GeneratedRegex(@"^#(?<digits>[0-9a-fA-F]{3}|[0-9a-fA-F]{6})$")]
    private static partial Regex OpaqueHex();

    [GeneratedRegex(@"^rgba?\(\s*(?<r>\d{1,3})\s*[,\s]\s*(?<g>\d{1,3})\s*[,\s]\s*(?<b>\d{1,3})\s*(?:[,/]\s*(?<alpha>[\d.]+%?)\s*)?\)$", RegexOptions.IgnoreCase)]
    private static partial Regex Rgb();

    /// <summary>A colour with no transparency, as its red, green and blue from 0 to 255 - or null for anything else, or anything not one colour alone.</summary>
    public static (int Red, int Green, int Blue)? Opaque(string value)
    {
        var written = value.Trim();

        if (OpaqueHex().Match(written) is { Success: true } hex)
        {
            var digits = hex.Groups["digits"].Value;
            if (digits.Length == 3) digits = string.Concat(digits.Select(digit => $"{digit}{digit}"));
            return (Convert.ToInt32(digits[..2], 16), Convert.ToInt32(digits[2..4], 16), Convert.ToInt32(digits[4..], 16));
        }

        if (Rgb().Match(written) is { Success: true } rgb)
        {
            if (rgb.Groups["alpha"].Success && rgb.Groups["alpha"].Value is not ("1" or "1.0" or "100%")) return null;
            var (red, green, blue) = (int.Parse(rgb.Groups["r"].Value), int.Parse(rgb.Groups["g"].Value), int.Parse(rgb.Groups["b"].Value));
            return red > 255 || green > 255 || blue > 255 ? null : (red, green, blue);
        }

        return CssVocabulary.NamedColours.TryGetValue(written.ToLowerInvariant(), out var named) ? Opaque(named) : null;
    }

    /// <summary>WCAG 2.2's relative luminance of a colour: each channel made linear, then weighted 0.2126, 0.7152 and 0.0722.</summary>
    public static double Luminance((int Red, int Green, int Blue) colour)
    {
        static double Linear(int channel)
        {
            var share = channel / 255.0;
            return share <= 0.04045 ? share / 12.92 : Math.Pow((share + 0.055) / 1.055, 2.4);
        }

        return 0.2126 * Linear(colour.Red) + 0.7152 * Linear(colour.Green) + 0.0722 * Linear(colour.Blue);
    }

    /// <summary>WCAG 2.2's contrast ratio of two colours: the lighter's luminance and 0.05, over the darker's and 0.05.</summary>
    public static double Contrast((int, int, int) first, (int, int, int) second)
    {
        var (lighter, darker) = (Luminance(first), Luminance(second)) is var (a, b) && a >= b ? (a, b) : (Luminance(second), Luminance(first));
        return (lighter + 0.05) / (darker + 0.05);
    }
}

/// <summary>
/// A check of a web page's or a stylesheet's files, rated once for everything it finds. Every one is a frontend check, of one of
/// <see cref="Web.FrontendChecks"/>' families: FrontendChecksTests fails on one that is in none.
/// </summary>
internal sealed class WebPattern(
    string id, IReadOnlySet<string> extensions, Func<string, SourceFile, IEnumerable<LogicFinding>> find, Severity severity, Confidence confidence) : ILogicPattern
{
    public string Id => id;

    public IReadOnlySet<string> Extensions => extensions;

    public IEnumerable<LogicFinding> Find(SourceFile source) =>
        find(id, source).Select(finding => finding with { Severity = severity, Confidence = confidence }).ToList();


}
