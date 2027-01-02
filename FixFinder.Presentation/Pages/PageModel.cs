namespace FixFinder.Presentation;

/// <summary>The contents of a page, made from what the session holds, and read again each time the page is shown.</summary>
public abstract class PageModel(AnalysisSession session) : Observable
{
    protected AnalysisSession Session { get; } = session;

    /// <summary>Reads everything the page shows again.</summary>
    public virtual void Refresh() => AllChanged();
}
