using FixFinder.Core.Logic;
using FixFinder.Core.Web.Rendering;

namespace FixFinder.Core.Web;

/// <summary>
/// Every check of a page, a stylesheet or an app's components, family by family, each family's ids read from the list its own
/// class keeps of its checks - so a check added to that list is a frontend check without being written down again here. A precise
/// fix's evidence says one of them found its finding, and axiom --fix-rules counts them under Frontend; a framework's own are
/// sent to no documentation, as MDN documents the HTML, CSS and pages the others are about, and not the frameworks.
/// </summary>
/// <remarks>
/// The next framework's checks are a new family here, which says whether they are a framework's own. FrontendChecksTests fails
/// on a check of a page, a stylesheet or a component that no family holds - found without any list of them: every
/// <see cref="WebPattern"/>, every logic check that reads a kind of file Axiom only reads, and every check id the classes of
/// FixFinder.Core.Web name.
/// </remarks>
public static class FrontendChecks
{
    /// <summary>One family of frontend checks: what they are about, whether they are a framework's own, and their ids.</summary>
    /// <param name="About">What the family's checks read, as a reader would name it.</param>
    /// <param name="IsFrameworksOwn">
    /// Whether its checks are about a framework - its components, its classes, or an app's components read together - rather than
    /// about the HTML, CSS and pages MDN documents.
    /// </param>
    public sealed record Family(string About, bool IsFrameworksOwn, IReadOnlyList<string> Ids);

    /// <summary>Every family: those about the HTML, CSS and pages MDN documents first, then the frameworks' own.</summary>
    public static IReadOnlyList<Family> Families { get; } =
    [
        new("a page's HTML", IsFrameworksOwn: false, IdsOf(HtmlLogicPatterns.All)),
        new("a stylesheet's CSS", IsFrameworksOwn: false, IdsOf(CssLogicPatterns.All)),
        new("a Sass stylesheet", IsFrameworksOwn: false, IdsOf(SassLogicPatterns.All)),
        new("a site's pages and stylesheets read together", IsFrameworksOwn: false, SiteChecks.All),
        new("the links of a site's pages", IsFrameworksOwn: false, SiteNavigation.All),
        new("a page drawn and measured in a browser", IsFrameworksOwn: false, DrawnPageChecks.All),
        new("JSX", IsFrameworksOwn: true, IdsOf(JsxLogicPatterns.All)),
        new("React's components", IsFrameworksOwn: true, IdsOf(ReactLogicPatterns.All)),
        new("Vue's components", IsFrameworksOwn: true, IdsOf(VueLogicPatterns.All)),
        new("Angular's components", IsFrameworksOwn: true, IdsOf(AngularLogicPatterns.All)),
        new("Tailwind's classes", IsFrameworksOwn: true, IdsOf(TailwindLogicPatterns.All)),
        new("an app's components read together", IsFrameworksOwn: true, ComponentChecks.All),
    ];

    private static readonly HashSet<string> EveryId = Families.SelectMany(family => family.Ids).ToHashSet(StringComparer.Ordinal);

    private static readonly HashSet<string> FrameworksOwnIds =
        Families.Where(family => family.IsFrameworksOwn).SelectMany(family => family.Ids).ToHashSet(StringComparer.Ordinal);

    /// <summary>Whether a rule is one of the checks of a page, a stylesheet or an app's components.</summary>
    public static bool IsFrontend(string ruleId) => EveryId.Contains(ruleId);

    /// <summary>Whether a rule is one of a framework's own checks: a check of a family that is a framework's own.</summary>
    public static bool IsFrameworksOwn(string ruleId) => FrameworksOwnIds.Contains(ruleId);

    private static string[] IdsOf(IEnumerable<ILogicPattern> checks) => [.. checks.Select(check => check.Id)];
}
