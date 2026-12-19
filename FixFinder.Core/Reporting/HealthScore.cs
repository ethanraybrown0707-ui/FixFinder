using FixFinder.Core.Checking;
using FixFinder.Core.LocalFixes;
using FixFinder.Core.Logic;
using FixFinder.Core.Web;
using FixFinder.Core.Web.Rendering;

namespace FixFinder.Core.Reporting;

/// <summary>The parts of a web page's health, each scored over the findings of its own checks.</summary>
public enum HealthArea
{
    /// <summary>Whether the files are written right: HTML and CSS a browser reads as meant, and files the page names that are there.</summary>
    Code,

    /// <summary>How consistently the page is styled and drawn: colours and values beside the design's own, styles that do nothing, images that do not draw.</summary>
    Visual,

    /// <summary>Whether everyone can use it: text alternatives, labels, names, contrast, the keyboard, ARIA.</summary>
    Accessibility,

    /// <summary>Whether it fits every screen: nothing wider than the screen, out of reach, cut off or drawn over another.</summary>
    Responsiveness,

    /// <summary>How someone moves through the site: pages reached, links that go somewhere, names that stay the same.</summary>
    UX,
}

/// <summary>One part of a page's health and its score.</summary>
public sealed record AreaHealth(HealthArea Area, HealthScore.Health Health)
{
    public string Said => $"{HealthScore.Name(Area)} {Health.Said}";
}

/// <summary>A part whose score fixing an action would change: from what it is to what it would be.</summary>
public sealed record AreaGain(HealthArea Area, int Now, int After)
{
    public string Said => $"{HealthScore.Name(Area)} {Now} → {After} (+{After - Now})";
}

/// <summary>
/// How healthy a program's code is, out of 100: 100 with no problem found, and less for each problem, by how bad it is
/// and how sure FixFinder is of it. Efficiency findings are not problems, and take nothing off.
/// </summary>
/// <remarks>
/// The points are FixFinder's own choice, not worked out from any study of programs. They follow what each severity
/// means: an error - the program fails, or gives the wrong answer - takes off most; a warning - it works, but not
/// reliably, or not as intended - two fifths of that; and a suggestion - it works, and there is a better way - a tenth.
/// A finding FixFinder thinks likely takes off three quarters of what a certain one does, and one it thinks possible
/// half, each rounded to a whole point; five certain errors take a program to 0. What each kind of finding took off is
/// said with the score, so the score never stands on its own.
/// </remarks>
public static class HealthScore
{
    /// <summary>The points one finding takes off, by how bad it is and how sure FixFinder is of it.</summary>
    public static int PointsFor(Severity severity, Confidence confidence) => (severity, confidence) switch
    {
        (Severity.Error, Confidence.Certain) => 20,
        (Severity.Error, Confidence.Likely) => 15,
        (Severity.Error, Confidence.Possible) => 10,
        (Severity.Warning, Confidence.Certain) => 8,
        (Severity.Warning, Confidence.Likely) => 6,
        (Severity.Warning, Confidence.Possible) => 4,
        (Severity.Suggestion, Confidence.Certain) => 2,
        (Severity.Suggestion, Confidence.Likely) => 2,
        _ => 1,
    };

    /// <summary>The findings of one kind and certainty, how many of them there are, and what each takes off.</summary>
    public sealed record Part(Severity Severity, Confidence Confidence, int Count, int Each)
    {
        public int Points => Count * Each;

        /// <summary>"2 warnings FixFinder thinks likely took off 12, 6 each".</summary>
        public string Said
        {
            get
            {
                var kind = Severity switch { Severity.Error => "error", Severity.Warning => "warning", _ => "suggestion" };
                var sure = Confidence switch
                {
                    Confidence.Certain => "Axiom is certain of",
                    Confidence.Likely => "Axiom thinks likely",
                    _ => "Axiom thinks possible",
                };
                return Count == 1
                    ? $"1 {kind} {sure} took off {Points}"
                    : $"{Count} {kind}s {sure} took off {Points}, {Each} each";
            }
        }
    }

    /// <summary>The score, and the parts of it each kind of finding took off, the worst first.</summary>
    public sealed record Health(int Score, IReadOnlyList<Part> Parts)
    {
        /// <summary>For a web page, the score of each part of its health; the score is then their mean. Empty for anything else.</summary>
        public IReadOnlyList<AreaHealth> Areas { get; init; } = [];

        /// <summary>
        /// "72 out of 100: 1 error FixFinder is certain of took off 20; 2 warnings FixFinder thinks likely took off 12, 6 each." -
        /// or, for a web page, the mean and then each part's score.
        /// </summary>
        public string Said => Areas.Count > 0
            ? $"{Score} out of 100 overall, the mean of the {Areas.Count} parts measured - {string.Join(" ", Areas.Select(area => area.Said))}"
            : Parts.Count == 0
                ? $"{Score} out of 100: no problem was found."
                : $"{Score} out of 100: {string.Join("; ", Parts.Select(part => part.Said))}.";
    }

    /// <summary>A part of a page's health as a report names it.</summary>
    public static string Name(HealthArea area) => area switch
    {
        HealthArea.Code => "Code",
        HealthArea.Visual => "Visual",
        HealthArea.Accessibility => "Accessibility",
        HealthArea.Responsiveness => "Responsiveness",
        _ => "UX",
    };

    /// <summary>The checks of each part other than Code, which is every check not named here.</summary>
    private static readonly Dictionary<string, HealthArea> AreaOfRule = new(StringComparer.Ordinal)
    {
        ["web-colour-near-a-variable"] = HealthArea.Visual, ["web-variable-not-defined"] = HealthArea.Visual, ["web-class-unused"] = HealthArea.Visual,
        ["css-rule-overridden-later"] = HealthArea.Visual, ["css-property-set-twice"] = HealthArea.Visual, ["css-z-index-unpositioned"] = HealthArea.Visual,
        ["css-z-index-far-above"] = HealthArea.Visual, ["css-unknown-colour"] = HealthArea.Visual, ["css-hex-colour-wrong-length"] = HealthArea.Visual,
        [DrawnPageChecks.ImageNotDrawn] = HealthArea.Visual,
        ["tailwind-classes-clash"] = HealthArea.Visual, ["tailwind-space-in-value"] = HealthArea.Visual, ["tailwind-class-built-from-parts"] = HealthArea.Visual,

        ["html-image-without-alt"] = HealthArea.Accessibility, ["html-control-without-label"] = HealthArea.Accessibility,
        ["html-button-without-text"] = HealthArea.Accessibility, ["html-link-without-text"] = HealthArea.Accessibility,
        ["html-label-for-nothing"] = HealthArea.Accessibility, ["html-no-language"] = HealthArea.Accessibility, ["html-no-title"] = HealthArea.Accessibility,
        ["html-heading-level-skipped"] = HealthArea.Accessibility, ["css-low-contrast"] = HealthArea.Accessibility,
        ["html-aria-role-unknown"] = HealthArea.Accessibility, ["html-aria-attribute-unknown"] = HealthArea.Accessibility,
        ["html-aria-points-to-nothing"] = HealthArea.Accessibility, ["html-aria-hidden-focusable"] = HealthArea.Accessibility,
        ["html-tabindex-positive"] = HealthArea.Accessibility, ["html-click-without-keyboard"] = HealthArea.Accessibility,
        ["css-focus-outline-removed"] = HealthArea.Accessibility,
        [DrawnPageChecks.ContrastTooLow] = HealthArea.Accessibility, [DrawnPageChecks.FocusNotVisible] = HealthArea.Accessibility,
        [DrawnPageChecks.KeyboardTrap] = HealthArea.Accessibility, [DrawnPageChecks.NoAccessibleName] = HealthArea.Accessibility,

        [DrawnPageChecks.WiderThanScreen] = HealthArea.Responsiveness, [DrawnPageChecks.ControlOutOfReach] = HealthArea.Responsiveness,
        [DrawnPageChecks.TextCutOff] = HealthArea.Responsiveness, [DrawnPageChecks.ControlsOverlap] = HealthArea.Responsiveness,
        ["css-wider-than-phone"] = HealthArea.Responsiveness, ["html-no-viewport"] = HealthArea.Responsiveness,
        ["css-fixed-height-clips"] = HealthArea.Responsiveness, ["css-moved-off-screen"] = HealthArea.Responsiveness,

        [SiteNavigation.Orphaned] = HealthArea.UX, [SiteNavigation.Unreachable] = HealthArea.UX, [SiteNavigation.Deep] = HealthArea.UX,
        [SiteNavigation.MissingPart] = HealthArea.UX, [SiteNavigation.GoesNowhere] = HealthArea.UX, [SiteNavigation.FormGoesNowhere] = HealthArea.UX,
        [SiteNavigation.NamedDifferently] = HealthArea.UX, [SiteNavigation.DeadEnd] = HealthArea.UX,
    };

    /// <summary>The part of a page's health a finding's check belongs to.</summary>
    public static HealthArea AreaOf(string? ruleId) => ruleId is not null && AreaOfRule.TryGetValue(ruleId, out var area) ? area : HealthArea.Code;

    /// <summary>
    /// The parts of health a check of a file measures: all five for a page, as its links are read and it is drawn; four for a
    /// stylesheet, which has no links to follow; for a Vue component, Code and - as its template is read by the checks of a
    /// page's elements - Accessibility, with Visual and Responsiveness too when it has a style block for CSS's checks to read;
    /// and Code alone for anything else, whose score is the one score there was before.
    /// </summary>
    public static IReadOnlyList<HealthArea> AreasMeasured(string? chosenFile) =>
        chosenFile is null ? [HealthArea.Code]
        : WebSources.IsHtml(chosenFile) ? [HealthArea.Code, HealthArea.Visual, HealthArea.Accessibility, HealthArea.Responsiveness, HealthArea.UX]
        : WebSources.IsCss(chosenFile) || chosenFile.EndsWith(".scss", StringComparison.OrdinalIgnoreCase)
            ? [HealthArea.Code, HealthArea.Visual, HealthArea.Accessibility, HealthArea.Responsiveness]
        : VueFile.IsVue(chosenFile) ? AreasOfComponent(chosenFile)
            : [HealthArea.Code];

    private static IReadOnlyList<HealthArea> AreasOfComponent(string componentFile)
    {
        if (SourceFile.Read(componentFile) is not { } component) return [HealthArea.Code];
        var blocks = VueFile.BlocksOf(component);
        var areas = new List<HealthArea> { HealthArea.Code };
        if (blocks.Any(block => block.Kind == "template" && !block.LoadsAnotherFile)) areas.Add(HealthArea.Accessibility);
        if (VueFile.StylesOf(component).Any()) areas.AddRange([HealthArea.Visual, HealthArea.Responsiveness]);
        return areas.Order().ToList();
    }

    /// <summary>
    /// The health of a check of a file: for a page or a stylesheet, each part scored as <see cref="Of(IEnumerable{Finding})"/>
    /// scores, over its own checks' findings, and the mean of the parts measured, rounded to a whole point; for anything else
    /// the one score.
    /// </summary>
    public static Health Of(IEnumerable<Finding> findings, string? chosenFile)
    {
        var counted = findings.ToList();
        var measured = AreasMeasured(chosenFile);
        if (measured.Count == 1) return Of(counted);

        var areas = measured.Union(counted.Where(finding => finding.Kind != FindingKind.Performance).Select(finding => AreaOf(finding.RuleId)))
            .Order()
            .Select(area => new AreaHealth(area, Of(counted.Where(finding => AreaOf(finding.RuleId) == area))))
            .ToList();
        var overall = (int)Math.Round(areas.Average(area => area.Health.Score), MidpointRounding.AwayFromZero);
        return new Health(overall, Of(counted).Parts) { Areas = areas };
    }

    /// <summary>The health of a check's findings: 100 less what each problem takes off, and never below 0.</summary>
    public static Health Of(IEnumerable<Finding> findings)
    {
        var parts = findings.Where(finding => finding.Kind != FindingKind.Performance)
            .GroupBy(finding => (finding.Severity, finding.Confidence))
            .OrderBy(group => group.Key.Severity).ThenBy(group => group.Key.Confidence)
            .Select(group => new Part(group.Key.Severity, group.Key.Confidence, group.Count(), PointsFor(group.Key.Severity, group.Key.Confidence)))
            .ToList();

        return new Health(Math.Max(0, 100 - parts.Sum(part => part.Points)), parts);
    }
}
