using System.Text.RegularExpressions;
using FixFinder.Core.Analysis.Checks;
using FixFinder.Core.Checking;
using FixFinder.Core.LocalFixes;
using FixFinder.Core.Logic;

namespace FixFinder.Core.Web;

/// <summary>
/// A site's custom properties - the --name: value its design keeps in one place - read across every stylesheet, style element
/// and style attribute read: a var() naming one nothing read defines, when everything that could define it was read; and a
/// colour written out that all but matches the colour one holds, in a stylesheet that uses or defines that custom property.
/// </summary>
public static partial class SiteChecks
{
    public const string VariableNotDefined = "web-variable-not-defined";
    public const string ColourNearAVariable = "web-colour-near-a-variable";

    /// <summary>How far apart, of 255, a colour's red, green and blue may each be from a custom property's for it to all but match it.</summary>
    public const int MostChannelDifferenceOfAlmostTheSameColour = 2;

    [GeneratedRegex(@"var\(\s*(?<name>--[A-Za-z0-9_-]+)\s*(?<fallback>,)?")]
    private static partial Regex VariableUsed();

    [GeneratedRegex(@"(?<![\w#&-])#(?:[0-9a-fA-F]{6}|[0-9a-fA-F]{3})(?![\w-])")]
    private static partial Regex HexColourWritten();

    private sealed record VariableDefined(string Name, string Value, string File, int Line);

    /// <summary>Every custom property the sources define - in a stylesheet, a style element or a style attribute - and where.</summary>
    private static List<VariableDefined> VariablesDefined(IReadOnlyList<SourceFile> sources) =>
        sources.SelectMany(source => WebSources.StyleSheetsOf(source)
                .SelectMany(sheet => sheet.Rules)
                .SelectMany(rule => rule.Declarations)
                .Where(declaration => declaration.IsCustom && declaration.HasColon)
                .Select(declaration => new VariableDefined(declaration.Property, declaration.Value.Trim(), source.Path, declaration.Line)))
            .ToList();

    /// <summary>Whether a page read could set a custom property itself: a script it runs, or an onclick-style attribute, can.</summary>
    private static bool APageRunsCode(IReadOnlyList<SourceFile> sources) =>
        sources.Select(WebSources.PageOf).OfType<HtmlPage>()
            .Any(page => page.RunsScripts || page.Elements.Any(element => element.Attributes.Any(attribute => attribute.Name.StartsWith("on", StringComparison.Ordinal))));

    /// <summary>
    /// A var() naming a custom property that no stylesheet, style element or style attribute read defines - said only where
    /// everything that could define it was read: in a whole page read, or a stylesheet one loads, when no page read runs a
    /// script or has an onclick-style attribute. A stylesheet read without a page that loads it may be given its custom
    /// properties by another stylesheet, a script, or the program showing it, as an editor's extension is, so it is left alone.
    /// </summary>
    private static IEnumerable<AnalysisFinding> VariablesNotDefined(IReadOnlyList<SourceFile> sources)
    {
        if (APageRunsCode(sources)) yield break;

        var wholePages = sources.Where(source => WebSources.PageOf(source) is { IsWholePage: true }).ToList();
        if (wholePages.Count == 0) yield break;
        var loaded = Loaded(wholePages, sources);
        var pagesSaid = wholePages.Count == 1 ? $"{Path.GetFileName(wholePages[0].Path)} or any stylesheet it loads" : "the pages read or any stylesheet they load";

        var defined = VariablesDefined(sources);
        var definedNames = defined.Select(variable => variable.Name).ToHashSet(StringComparer.Ordinal);

        foreach (var source in sources.Where(source => wholePages.Contains(source) || loaded.Contains(source.Path)))
        {
            foreach (var declaration in WebSources.StyleSheetsOf(source).SelectMany(sheet => sheet.Rules).SelectMany(rule => rule.Declarations))
            {
                foreach (Match used in VariableUsed().Matches(declaration.Value))
                {
                    var name = used.Groups["name"].Value;
                    if (definedNames.Contains(name)) continue;

                    var nearest = CssLogicPatterns.Nearest(name, definedNames) is { } meant && defined.First(variable => variable.Name == meant) is var definition
                        ? $" - `{meant}` is, on " + (Path.GetFullPath(definition.File) == Path.GetFullPath(source.Path)
                            ? $"line {definition.Line}"
                            : $"line {definition.Line} of {Path.GetRelativePath(Path.GetDirectoryName(source.Path)!, definition.File).Replace(Path.DirectorySeparatorChar, '/')}") + " -"
                        : ",";
                    var instead = used.Groups["fallback"].Success
                        ? "so browsers use the fallback written after its comma instead"
                        : $"so browsers treat `{declaration.Property}` here as unset: it takes its parent's value, or CSS's starting value for a " +
                          $"property not passed down, and no other rule's `{declaration.Property}` is used for the element instead";
                    yield return Finding(VariableNotDefined, source.Path, declaration.Line, Severity.Error,
                        $"`{name}` is not defined in {pagesSaid}{nearest} {instead}", Confidence.Likely);
                }
            }
        }
    }

    [GeneratedRegex(@"var\(\s*--[A-Za-z0-9_-]+")]
    private static partial Regex AnyVariableUsed();

    /// <summary>The properties counted as setting a colour: those whose value is a colour, and nothing more, when written as one.</summary>
    public static readonly IReadOnlySet<string> PropertiesThatTakeAColour = new HashSet<string>(StringComparer.Ordinal)
    {
        "color", "background-color", "border-color", "border-top-color", "border-right-color", "border-bottom-color", "border-left-color",
        "outline-color", "text-decoration-color", "column-rule-color", "caret-color", "accent-color", "fill", "stroke",
        "stop-color", "flood-color", "lighting-color",
    };

    /// <summary>
    /// How the stylesheets read give their colours, counted: the declarations of a colour property, how many give it through
    /// var() and from how many custom properties, and how many write out one colour with no transparency - as #, rgb() or a
    /// name - in how many different colours; or null when no stylesheet read sets a colour. Counts only; nothing is scored.
    /// </summary>
    public static string? ColoursCounted(IReadOnlyList<SourceFile> read)
    {
        var colourDeclarations = read.Where(source => WebSources.IsWeb(source.Path))
            .SelectMany(source => WebSources.StyleSheetsOf(source).SelectMany(sheet => sheet.Rules).SelectMany(rule => rule.Declarations))
            .Where(declaration => declaration.HasColon && !declaration.IsCustom && PropertiesThatTakeAColour.Contains(declaration.Property))
            .ToList();
        if (colourDeclarations.Count == 0) return null;

        // Split by a test rather than Except, which would count two declarations written alike - the same stylesheet in two
        // pages, or a minified one with every rule on its first line - as one.
        var throughVariables = colourDeclarations.Where(declaration => AnyVariableUsed().IsMatch(declaration.Value)).ToList();
        var variablesUsed = throughVariables.SelectMany(declaration => VariableUsed().Matches(declaration.Value).Select(used => used.Groups["name"].Value))
            .Distinct(StringComparer.Ordinal).Count();
        var writtenOut = colourDeclarations.Where(declaration => !AnyVariableUsed().IsMatch(declaration.Value))
            .Select(declaration => Colours.Opaque(declaration.Value)).OfType<(int, int, int)>().ToList();

        static string Counted(int count, string one, string many) => $"{count} {(count == 1 ? one : many)}";

        var said = $"Colours in the stylesheets read: {Counted(colourDeclarations.Count, "declaration sets", "declarations set")} one - " +
                   $"{throughVariables.Count} through var(), from {Counted(variablesUsed, "custom property", "custom properties")}, and " +
                   $"{writtenOut.Count} written out as one colour, in {Counted(writtenOut.Distinct().Count(), "colour", "different colours")}.";
        const string notCompared = "a keyword such as inherit or currentcolor, a see-through colour, a colour written other than as #, rgb() or a name, or more than one colour";
        var leftOver = colourDeclarations.Count - throughVariables.Count - writtenOut.Count;
        return leftOver switch
        {
            0 => said,
            1 => said + $" The other one gives {notCompared}, and is counted as neither.",
            _ => said + $" The other {leftOver} give {notCompared}, and are counted as neither.",
        };
    }

    /// <summary>
    /// A colour written out - #0067ff - within <see cref="MostChannelDifferenceOfAlmostTheSameColour"/> of 255 in each of red,
    /// green and blue of the colour a custom property holds, but not the same: one colour of the design written out by hand
    /// slightly wrong, where var() would have kept it the same. Said only in a stylesheet that uses var() of that very custom
    /// property somewhere, or defines it: one that never does has colours of its own, which can fall near another
    /// stylesheet's by chance - over VS Code's extensions, an editor's highlight colour fell within 2 of a theme colour that
    /// the editor's stylesheet never used.
    /// </summary>
    private static IEnumerable<AnalysisFinding> ColoursNearAVariable(IReadOnlyList<SourceFile> sources)
    {
        var colourVariables = VariablesDefined(sources)
            .Select(variable => (Variable: variable, Colour: Colours.Opaque(variable.Value)))
            .Where(each => each.Colour is not null)
            .Select(each => (each.Variable, Colour: each.Colour!.Value))
            .ToList();
        if (colourVariables.Count == 0) yield break;

        foreach (var source in sources)
        {
            var declarations = WebSources.StyleSheetsOf(source).SelectMany(sheet => sheet.Rules).SelectMany(rule => rule.Declarations).ToList();
            // The custom properties this stylesheet works with: those it uses through var(), and those it defines.
            var propertiesWorkedWith = declarations.SelectMany(declaration => VariableUsed().Matches(declaration.Value).Select(used => used.Groups["name"].Value))
                .Concat(declarations.Where(declaration => declaration.IsCustom).Select(declaration => declaration.Property))
                .ToHashSet(StringComparer.Ordinal);
            if (propertiesWorkedWith.Count == 0) continue;

            foreach (var declaration in declarations)
            {
                if (declaration.IsCustom || !declaration.HasColon) continue;

                foreach (Match written in HexColourWritten().Matches(declaration.Value))
                {
                    if (Colours.Opaque(written.Value) is not { } colour) continue;
                    // A colour some custom property holds exactly is one of the design's own, written out.
                    if (colourVariables.Any(each => each.Colour == colour)) continue;

                    var near = colourVariables
                        .Where(each => propertiesWorkedWith.Contains(each.Variable.Name))
                        .Where(each => Math.Abs(each.Colour.Red - colour.Red) <= MostChannelDifferenceOfAlmostTheSameColour &&
                                       Math.Abs(each.Colour.Green - colour.Green) <= MostChannelDifferenceOfAlmostTheSameColour &&
                                       Math.Abs(each.Colour.Blue - colour.Blue) <= MostChannelDifferenceOfAlmostTheSameColour)
                        .DistinctBy(each => each.Variable.Name)
                        .ToList();
                    if (near.Count != 1) continue;

                    var (variable, _) = near[0];
                    var where = Path.GetFullPath(variable.File) == Path.GetFullPath(source.Path)
                        ? $"line {variable.Line}"
                        : $"line {variable.Line} of {Path.GetRelativePath(Path.GetDirectoryName(source.Path)!, variable.File).Replace(Path.DirectorySeparatorChar, '/')}";
                    yield return Finding(ColourNearAVariable, source.Path, declaration.Line, Severity.Suggestion,
                        $"`{written.Value}` is within {MostChannelDifferenceOfAlmostTheSameColour} of 255 in each of red, green and blue of `{variable.Value}`, " +
                        $"the colour `{variable.Name}` holds on {where}, but not the same - `var({variable.Name})` would keep the two the same", Confidence.Possible);
                }
            }
        }
    }
}
