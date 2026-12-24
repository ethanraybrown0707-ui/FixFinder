using FixFinder.Core.Logic;
using FixFinder.Core.Web.Rendering;

namespace FixFinder.Core.Web;

/// <summary>
/// Every check of a page, a stylesheet or an app's components, family by family, each family's ids read from the list its own
/// class keeps of its checks - so a check added to that list is a frontend check without being written down again here. A precise
/// fix's evidence says one of them found its finding, and axiom --fix-rules counts them under Frontend; a framework's own are
/// sent to no documentation, as MDN documents the HTML, CSS and pages the others are about, and not the frameworks. A family
/// whose checks read a site's or an app's files together, or draw the page, says what found their findings, and the evidence
/// beside a finding says that as it is rather than as values followed through the code.
/// </summary>
/// <remarks>
/// The next framework's checks are a new family here, which says whether they are a framework's own and what found their
/// findings. FrontendChecksTests fails on a check of a page, a stylesheet or a component that no family holds - found without
/// any list of them: every <see cref="WebPattern"/>, every logic check that reads a kind of file Axiom only reads, and every
/// check id the classes of FixFinder.Core.Web name - and on a family of checks that are not logic checks with nothing said
/// to have found their findings, or a FoundBy the classes of FixFinder.Core.Web keep that no family says.
/// </remarks>
public static class FrontendChecks
{
    /// <summary>One family of frontend checks: what they are about, whether they are a framework's own, what found their findings, and their ids.</summary>
    /// <param name="About">What the family's checks read, as a reader would name it.</param>
    /// <param name="IsFrameworksOwn">
    /// Whether its checks are about a framework - its components, its classes, or an app's components read together - rather than
    /// about the HTML, CSS and pages MDN documents.
    /// </param>
    /// <param name="FoundBy">
    /// What its checks' findings say found them - the reading of a site's or an app's files together, or the page drawn - for
    /// a family whose checks are not logic checks; none for a family of logic checks, as their findings name no more than the
    /// check that matched.
    /// </param>
    public sealed record Family(string About, bool IsFrameworksOwn, string? FoundBy, IReadOnlyList<string> Ids);

    /// <summary>Every family: those about the HTML, CSS and pages MDN documents first, then the frameworks' own.</summary>
    public static IReadOnlyList<Family> Families { get; } =
    [
        new("a page's HTML", IsFrameworksOwn: false, FoundBy: null, IdsOf(HtmlLogicPatterns.All)),
        new("a stylesheet's CSS", IsFrameworksOwn: false, FoundBy: null, IdsOf(CssLogicPatterns.All)),
        new("a Sass stylesheet", IsFrameworksOwn: false, FoundBy: null, IdsOf(SassLogicPatterns.All)),
        new("a site's pages and stylesheets read together", IsFrameworksOwn: false, SiteChecks.FoundBy, SiteChecks.All),
        new("the links of a site's pages", IsFrameworksOwn: false, SiteNavigation.FoundBy, SiteNavigation.All),
        new("a page drawn and measured in a browser", IsFrameworksOwn: false, DrawnPageChecks.FoundByDrawing, DrawnPageChecks.All),
        new("JSX", IsFrameworksOwn: true, FoundBy: null, IdsOf(JsxLogicPatterns.All)),
        new("React's components", IsFrameworksOwn: true, FoundBy: null, IdsOf(ReactLogicPatterns.All)),
        new("Vue's components", IsFrameworksOwn: true, FoundBy: null, IdsOf(VueLogicPatterns.All)),
        new("Angular's components", IsFrameworksOwn: true, FoundBy: null, IdsOf(AngularLogicPatterns.All)),
        new("Tailwind's classes", IsFrameworksOwn: true, FoundBy: null, IdsOf(TailwindLogicPatterns.All)),
        new("an app's components read together", IsFrameworksOwn: true, ComponentChecks.FoundBy, ComponentChecks.All),
    ];

    private static readonly HashSet<string> EveryId = Families.SelectMany(family => family.Ids).ToHashSet(StringComparer.Ordinal);

    private static readonly HashSet<string> FrameworksOwnIds =
        Families.Where(family => family.IsFrameworksOwn).SelectMany(family => family.Ids).ToHashSet(StringComparer.Ordinal);

    private static readonly HashSet<string> FamiliesFoundBy =
        Families.Select(family => family.FoundBy).OfType<string>().ToHashSet(StringComparer.Ordinal);

    /// <summary>Whether a rule is one of the checks of a page, a stylesheet or an app's components.</summary>
    public static bool IsFrontend(string ruleId) => EveryId.Contains(ruleId);

    /// <summary>Whether a rule is one of a framework's own checks: a check of a family that is a framework's own.</summary>
    public static bool IsFrameworksOwn(string ruleId) => FrameworksOwnIds.Contains(ruleId);

    /// <summary>
    /// Whether what a finding says found it is a family's: the reading of a site's or an app's files together, or the page drawn
    /// and measured - never a way of following values through the code.
    /// </summary>
    public static bool IsAFamilysFoundBy(string foundBy) => FamiliesFoundBy.Contains(foundBy);

    private static string[] IdsOf(IEnumerable<ILogicPattern> checks) => [.. checks.Select(check => check.Id)];
}
