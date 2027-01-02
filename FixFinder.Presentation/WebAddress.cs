namespace FixFinder.Presentation;

/// <summary>Opening a page of the web, and only that.</summary>
public static class WebAddress
{
    /// <summary>
    /// Opens an address where it is one of the web's. Some come from pages other people wrote, so what each is is looked at here rather than
    /// trusted: handing any address to the system is handing somebody else the choice of what runs. Why it was not opened, or null.
    /// </summary>
    public static string? OpenIn(IDesktop desktop, string address) =>
        Uri.TryCreate(address, UriKind.Absolute, out var page) && page.Scheme is "http" or "https"
            ? desktop.Open(page!.AbsoluteUri)
            : $"That link is not an ordinary web address, so it was not opened: {address}";
}
