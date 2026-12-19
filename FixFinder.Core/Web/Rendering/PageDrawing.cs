using System.Diagnostics;
using System.Text.Json.Nodes;

namespace FixFinder.Core.Web.Rendering;

/// <summary>A screen a page is drawn on: its name and its size in CSS pixels.</summary>
public sealed record ScreenSize(string Name, int Width, int Height)
{
    /// <summary>The four the Visual Analysis Engine's roadmap names: a desktop, a laptop, a tablet held upright and a phone.</summary>
    public static readonly IReadOnlyList<ScreenSize> FourSizes =
    [
        new("desktop", 1920, 1080), new("laptop", 1366, 768), new("tablet", 768, 1024), new("phone", 390, 844),
    ];

    /// <summary>Drawn as a phone or tablet does - honouring the page's viewport meta tag - below this width: the tablet and the phone.</summary>
    public const int NarrowestDesktop = 1024;

    public bool IsMobile => Width < NarrowestDesktop;

    /// <summary>The size as a report says it: "phone (390×844)".</summary>
    public string Said => $"{Name} ({Width}×{Height})";

    /// <summary>The size as a file is named for it: "390x844".</summary>
    public string FileName => $"{Width}x{Height}";
}

/// <summary>
/// An element of a drawn page, as the browser holds it: its name, id and classes, the first words of its text, and how many
/// elements of the drawn page have the same name and classes as it, itself included.
/// </summary>
public sealed record DrawnElement(string Tag, string? Id, IReadOnlyList<string> Classes, string Text, int Alike = 1)
{
    /// <summary>The same element, drawn at another size, is known by how it is said and how many are like it.</summary>
    public string Key => $"{Said}|{Alike}";

    /// <summary>The element as a selector would name it - button#buy.primary - and its first words, when it has any.</summary>
    public string Said => $"`{Tag}{(Id is { Length: > 0 } ? "#" + Id : "")}{string.Concat(Classes.Select(name => "." + name))}`" +
                          (Text.Length > 0 ? $" \"{Text}\"" : "");
}

/// <summary>An element reaching past the right of the screen while the element it is in does not: where a page starts being wider than its screen.</summary>
public sealed record StickingOut(DrawnElement Element, int Right);

/// <summary>A control - a link, button or field - wholly or partly left of or above the page, where no one can scroll to it.</summary>
public sealed record OutOfReach(DrawnElement Element, int Left, int Top, int Width, int Height);

/// <summary>An element whose own text its box hides, as its overflow is hidden: by how many pixels across, and how many of its lines below.</summary>
public sealed record CutOff(DrawnElement Element, int HiddenAcross, int LinesHidden);

/// <summary>Two controls drawn over each other, the one on top hiding part of the one under it.</summary>
public sealed record Covered(DrawnElement Under, DrawnElement Over, int Width, int Height);

/// <summary>Where a page's first screen changed since it was last drawn at a size: how many pixels, the box they lie in, and the element drawn there.</summary>
public sealed record ScreenChange(int PixelsChanged, int PixelsInAll, int Left, int Top, int Right, int Bottom, DrawnElement? DrawnThere);

/// <summary>
/// Text drawn in too little contrast with what is behind it: the contrast ratio, the ratio WCAG 2.2 asks of text its size,
/// and the two colours as drawn - the text's laid over what is behind it.
/// </summary>
public sealed record LowContrast(DrawnElement Element, double Ratio, double Needed, string Text, string Background);

/// <summary>An image of the page's own the browser could not draw, though its file was asked for: the element, and the address it names.</summary>
public sealed record BrokenImage(DrawnElement Element, string Address);

/// <summary>
/// A change of style followed to the declarations that gave it: which change - its group's key, see
/// <see cref="VisualChanges.GroupKeyOf"/> - the property followed, the trace, and each step's value as the copy of its file
/// kept at the last check holds it and as its file holds it now - null where there is no copy, or no such declaration.
/// </summary>
public sealed record TracedChange(string GroupKey, string Property, StyleTraced Trace, IReadOnlyList<string?> WasBefore, IReadOnlyList<string?> IsNow);

/// <summary>A control whose being focused by the keyboard changes nothing drawn of it - none of the pixels around it.</summary>
public sealed record FocusNotShown(DrawnElement Element);

/// <summary>An element the browser gives a role that needs a name - a button, a link, a field, an image - and no name to say for it.</summary>
public sealed record Unnamed(DrawnElement Element, string Role);

/// <summary>A page drawn at one size: what was measured in it, and the picture of its first screen - or why it could not be drawn.</summary>
public sealed record DrawnAtSize(
    ScreenSize Size, int ScreenWidth, int PageWidth, IReadOnlyList<StickingOut> StickingOut, IReadOnlyList<OutOfReach> OutOfReach,
    IReadOnlyList<CutOff> CutOff, IReadOnlyList<Covered> Covered, byte[]? FirstScreen, ScreenChange? Change, string? Problem)
{
    public static DrawnAtSize NotDrawn(ScreenSize size, string problem) => new(size, 0, 0, [], [], [], [], null, null, problem);

    /// <summary>The elements drawn, as kept for the next check to compare with.</summary>
    public IReadOnlyList<SnappedElement> Elements { get; init; } = [];

    /// <summary>The first screen against the last check's, pixel by pixel - null when there is no last picture.</summary>
    public PixelComparison? Comparison { get; init; }

    /// <summary>The elements against the last check's - null when the last check kept none at this size.</summary>
    public ElementChanges? ElementChanges { get; init; }

    /// <summary>The text drawn in too little contrast, the lowest first - ten at most - and how many there were in all.</summary>
    public IReadOnlyList<LowContrast> LowContrast { get; init; } = [];

    public int LowContrastCount { get; init; }

    /// <summary>The text whose contrast could not be measured: over a picture or a gradient, see-through, blended or filtered, or in a colour CSS writes another way.</summary>
    public int ContrastNotMeasured { get; init; }

    /// <summary>The page's own images the browser could not draw.</summary>
    public IReadOnlyList<BrokenImage> BrokenImages { get; init; } = [];

    /// <summary>The changes of style followed to the declarations that gave them, at this size.</summary>
    public IReadOnlyList<TracedChange> Traces { get; init; } = [];
}

/// <summary>
/// A page drawn at each size, in the browser named: how many alert, confirm or prompt dialogs it opened over its loads, each
/// closed with OK, and each internet address it asked for, which was blocked.
/// </summary>
public sealed record DrawnPage(string Page, string Browser, IReadOnlyList<DrawnAtSize> Sizes, int DialogsClosed, IReadOnlyList<string> Blocked)
{
    /// <summary>The Windows version it was drawn on.</summary>
    public string System { get; init; } = Snapshots.ThisSystem;

    /// <summary>The page's own files it loaded - its stylesheets, scripts and images - by their full paths.</summary>
    public IReadOnlyList<string> LoadedFiles { get; init; } = [];

    /// <summary>What the last check kept of its drawing, which it was compared with - null when it was not drawn before.</summary>
    public SnapshotTaken? Last { get; init; }

    /// <summary>The controls the Tab key reached, at the first size drawn, whose being focused changed nothing drawn.</summary>
    public IReadOnlyList<FocusNotShown> FocusNotShown { get; init; } = [];

    /// <summary>How many controls the Tab key reached, one after another, before it left the page or came round again.</summary>
    public int ControlsTabbed { get; init; }

    /// <summary>The control the Tab key could not move on from, when one held it.</summary>
    public DrawnElement? KeyboardTrap { get; init; }

    /// <summary>The elements the browser gives a role that needs a name, with no name - from its own accessibility tree.</summary>
    public IReadOnlyList<Unnamed> Unnamed { get; init; } = [];

    /// <summary>Why the keyboard and the accessibility tree were not looked at, when they were not.</summary>
    public string? AccessibilityNotLooked { get; init; }
}

/// <summary>
/// Draws a page in a Chromium browser at each of the four sizes and measures it there - the page loaded fresh at each size,
/// so its scripts and media queries see that size, with nothing fetched from the internet: every http, https and WebSocket
/// address is blocked, so only the page's own files are drawn. Each size's first screen is pictured before it is measured,
/// and compared with the picture of the last check's, when there is one; a size whose picture changed is drawn a second time,
/// so that what the page changes itself is set apart. At the first size the Tab key is pressed through its controls, and
/// the browser's accessibility tree read.
/// </summary>
public static class PageDrawing
{
    /// <summary>How long a page has to load and be drawn at each size before it is given up on, unless another time is given.</summary>
    public static readonly TimeSpan LoadingTime = TimeSpan.FromSeconds(20);

    /// <summary>The most times the Tab key is pressed through a page's controls.</summary>
    public const int MostTabbed = 40;

    /// <summary>The most changes of style followed to their declarations on one page.</summary>
    public const int MostTraced = 8;

    /// <summary>The addresses blocked, so that drawing a page fetches nothing from the internet.</summary>
    private static readonly string[] Blocked = ["http://*", "https://*", "ws://*", "wss://*"];

    /// <summary>The roles the browser gives elements that need a name to be said by a screen reader.</summary>
    private static readonly HashSet<string> RolesNeedingAName = new(StringComparer.OrdinalIgnoreCase)
    {
        "button", "link", "checkbox", "combobox", "image", "img", "listbox", "menuitem", "menuitemcheckbox", "menuitemradio",
        "radio", "searchbox", "slider", "spinbutton", "switch", "tab", "textbox", "treeitem",
    };

    /// <summary>
    /// Draws the page at each size. <paramref name="lastScreens"/> holds the picture of each size's first screen from the
    /// last check, to compare with. Throws a <see cref="DevToolsException"/> when the browser cannot be started.
    /// </summary>
    public static Task<DrawnPage> DrawAsync(
        string browser, string page, IReadOnlyDictionary<ScreenSize, byte[]> lastScreens, CancellationToken cancellationToken, TimeSpan? loadingTime = null) =>
        DrawAsync(browser, page, new KeptDrawing(lastScreens, new Dictionary<ScreenSize, IReadOnlyList<SnappedElement>>(), null, ""), cancellationToken, loadingTime);

    /// <summary>Draws the page at each size, comparing it with what the last check kept of its drawing.</summary>
    public static async Task<DrawnPage> DrawAsync(string browser, string page, KeptDrawing last, CancellationToken cancellationToken, TimeSpan? loadingTime = null) =>
        (await DrawPagesAsync(browser, [page], _ => last, cancellationToken, loadingTime)).Single();

    /// <summary>
    /// Draws each page at each size in one browser, comparing each with what the last check kept of it. Throws a
    /// <see cref="DevToolsException"/> when the browser cannot be started. Pages after <paramref name="allPagesTime"/> has gone
    /// by are not drawn, and are left out of what is given back.
    /// </summary>
    public static async Task<IReadOnlyList<DrawnPage>> DrawPagesAsync(
        string browser, IReadOnlyList<string> pages, Func<string, KeptDrawing> lastOf, CancellationToken cancellationToken,
        TimeSpan? loadingTime = null, TimeSpan? allPagesTime = null)
    {
        await using var drawing = await DevToolsBrowser.StartAsync(browser, cancellationToken);
        var drawn = new List<DrawnPage>();
        var clock = Stopwatch.StartNew();
        foreach (var page in pages)
        {
            if (drawn.Count > 0 && allPagesTime is { } allowed && clock.Elapsed > allowed) break;
            drawn.Add(await DrawOneAsync(drawing, browser, page, lastOf(page), loadingTime ?? LoadingTime, cancellationToken));
        }

        return drawn;
    }

    private static async Task<DrawnPage> DrawOneAsync(
        DevToolsBrowser drawing, string browser, string page, KeptDrawing last, TimeSpan timeEachSize, CancellationToken cancellationToken)
    {
        var target = await drawing.SendAsync("Target.createTarget", new JsonObject { ["url"] = "about:blank" }, cancellationToken: cancellationToken);
        var targetId = target["targetId"]!.GetValue<string>();
        var attached = await drawing.SendAsync("Target.attachToTarget", new JsonObject { ["targetId"] = targetId, ["flatten"] = true }, cancellationToken: cancellationToken);
        var session = attached["sessionId"]!.GetValue<string>();

        // Each address asked for, by request, so that a request the block stopped is known by its address.
        var asked = new System.Collections.Concurrent.ConcurrentDictionary<string, string>();
        var blocked = new System.Collections.Concurrent.ConcurrentDictionary<string, byte>();
        var loaded = new System.Collections.Concurrent.ConcurrentDictionary<string, byte>(StringComparer.OrdinalIgnoreCase);
        var dialogsClosed = 0;
        void Watch(string method, string? from, JsonObject sent)
        {
            if (from != session) return;
            if (method == "Network.requestWillBeSent" && sent["requestId"]?.GetValue<string>() is { } request && sent["request"]?["url"]?.GetValue<string>() is { } url)
            {
                asked[request] = url;
                if (Uri.TryCreate(url, UriKind.Absolute, out var address) && address.IsFile) loaded.TryAdd(address.LocalPath, 0);
            }

            if (method == "Network.loadingFailed" && sent["blockedReason"] is not null && sent["requestId"]?.GetValue<string>() is { } stopped && asked.TryGetValue(stopped, out var blockedAddress))
                blocked.TryAdd(blockedAddress, 0);

            // A dialog stops the page until it is answered, so each is closed with OK as it opens.
            if (method != "Page.javascriptDialogOpening") return;
            Interlocked.Increment(ref dialogsClosed);
            _ = Task.Run(async () =>
            {
                try
                {
                    await drawing.SendAsync("Page.handleJavaScriptDialog", new JsonObject { ["accept"] = true }, session);
                }
                catch (DevToolsException)
                {
                    // The page went on without it.
                }
            });
        }

        drawing.EventSent += Watch;
        try
        {
            await drawing.SendAsync("Page.enable", session: session, cancellationToken: cancellationToken);
            await drawing.SendAsync("Network.enable", session: session, cancellationToken: cancellationToken);
            await drawing.SendAsync("Network.setBlockedURLs", new JsonObject { ["urls"] = new JsonArray(Blocked.Select(address => (JsonNode)address).ToArray()) },
                session, cancellationToken);
            var trace = await StyleTrace.StartAsync(drawing, session, cancellationToken);

            var address = new Uri(Path.GetFullPath(page)).AbsoluteUri;
            var sizes = new List<DrawnAtSize>();
            var tracedGroups = new HashSet<string>(StringComparer.Ordinal);
            IReadOnlyList<FocusNotShown> focusNotShown = [];
            IReadOnlyList<Unnamed> unnamed = [];
            var tabbed = 0;
            DrawnElement? trap = null;
            string? accessibilityNotLooked = null;
            foreach (var size in ScreenSize.FourSizes)
            {
                var drawnThere = await DrawAtSizeAsync(drawing, session, address, page, size, last, trace, tracedGroups, timeEachSize, cancellationToken);
                sizes.Add(drawnThere);
                // A page that never finished loading holds the browser, so the sizes after it are not tried.
                if (drawnThere.Problem is not null && drawnThere.FirstScreen is null)
                {
                    sizes.AddRange(ScreenSize.FourSizes.Skip(sizes.Count).Select(after => DrawnAtSize.NotDrawn(after, $"not drawn, as the page did not draw at {size.Said}")));
                    break;
                }

                if (sizes.Count != 1) continue;
                try
                {
                    using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                    limit.CancelAfter(timeEachSize);
                    (focusNotShown, tabbed, trap) = await TabThroughAsync(drawing, session, limit.Token);
                    unnamed = await UnnamedAsync(drawing, session, limit.Token);
                }
                catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
                {
                    accessibilityNotLooked = $"pressing Tab through it and reading its accessibility tree took more than {timeEachSize.TotalSeconds:0.#} seconds";
                }
                catch (DevToolsException ex)
                {
                    accessibilityNotLooked = $"the browser stopped while it was pressed through with Tab ({ex.Message})";
                }
            }

            return new DrawnPage(page, Browsers.NameOf(browser), sizes, dialogsClosed, [.. blocked.Keys.Order(StringComparer.Ordinal)])
            {
                LoadedFiles = [.. loaded.Keys.Where(File.Exists).Order(StringComparer.OrdinalIgnoreCase)],
                Last = last.Taken,
                FocusNotShown = focusNotShown,
                ControlsTabbed = tabbed,
                KeyboardTrap = trap,
                Unnamed = unnamed,
                AccessibilityNotLooked = accessibilityNotLooked,
            };
        }
        finally
        {
            drawing.EventSent -= Watch;
            try
            {
                await drawing.SendAsync("Target.closeTarget", new JsonObject { ["targetId"] = targetId }, cancellationToken: CancellationToken.None);
            }
            catch (DevToolsException)
            {
                // The browser closes it with itself.
            }
        }
    }

    private static async Task<DrawnAtSize> DrawAtSizeAsync(
        DevToolsBrowser drawing, string session, string address, string page, ScreenSize size, KeptDrawing last, StyleTrace trace,
        HashSet<string> tracedGroups, TimeSpan timeEachSize, CancellationToken cancellationToken)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        limit.CancelAfter(timeEachSize);
        try
        {
            await drawing.SendAsync("Emulation.setDeviceMetricsOverride", new JsonObject
            {
                ["width"] = size.Width, ["height"] = size.Height, ["deviceScaleFactor"] = 1, ["mobile"] = size.IsMobile,
            }, session, limit.Token);
            await HideFadingScrollbarsAsync(drawing, session, size, limit.Token);

            if (await LoadAndPictureAsync(drawing, session, address, limit.Token) is { Problem: { } problem }) return DrawnAtSize.NotDrawn(size, problem);
            var firstScreen = (await LoadAndPictureAgainAsync(drawing, session, limit.Token))!;

            var measured = await EvaluateAsync(drawing, session, MeasuringScript, limit.Token) as JsonObject
                           ?? throw new DevToolsException("The measuring script gave back nothing.");
            var elements = Each(measured["snapped"]).Select(ReadSnapped).ToList();

            var lastScreen = last.Screens.GetValueOrDefault(size);
            PixelComparison? comparison = null;
            if (lastScreen is not null && PngPixels.Read(lastScreen) is { } before && PngPixels.Read(firstScreen) is { } now)
            {
                comparison = PixelDifference.Compare(before, now);
                // Drawn a second time, so that the pixels the page changes itself - a clock, an animation - are set apart.
                if (comparison is { Changed: true }
                    && await LoadAndPictureAsync(drawing, session, address, limit.Token) is { Problem: null }
                    && await LoadAndPictureAgainAsync(drawing, session, limit.Token) is { } again && PngPixels.Read(again) is { } nowAgain)
                    comparison = PixelDifference.Compare(before, now, nowAgain);
            }

            var elementChanges = last.Elements.TryGetValue(size, out var lastElements) ? ElementSnapshot.Compare(lastElements, elements) : null;
            var traces = elementChanges is null ? [] : await TraceAsync(trace, page, elementChanges, last, tracedGroups, limit.Token);

            return Read(size, measured, firstScreen, ChangeOf(comparison, elements)) with
            {
                Elements = elements,
                Comparison = comparison,
                ElementChanges = elementChanges,
                Traces = traces,
            };
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return DrawnAtSize.NotDrawn(size, $"the page did not finish loading and drawing within {timeEachSize.TotalSeconds:0.#} seconds");
        }
        catch (DevToolsException ex)
        {
            return DrawnAtSize.NotDrawn(size, $"the browser stopped drawing it ({ex.Message})");
        }
    }

    /// <summary>
    /// Hides the scrollbars at a tablet's and a phone's size, where they are drawn over the page, take no room in it and fade
    /// out by themselves a moment after it loads - so two pictures of an unchanged page would differ by how far one had faded.
    /// At a desktop's and a laptop's size they take room beside the page and do not fade, and are drawn as they are.
    /// </summary>
    private static async Task HideFadingScrollbarsAsync(DevToolsBrowser drawing, string session, ScreenSize size, CancellationToken cancellationToken)
    {
        try
        {
            await drawing.SendAsync("Emulation.setScrollbarsHidden", new JsonObject { ["hidden"] = size.IsMobile }, session, cancellationToken);
        }
        catch (DevToolsException)
        {
            // A browser without the command draws its scrollbars as before, and a picture taken as one fades can differ.
        }
    }

    /// <summary>Loads the page afresh, waiting for its load event - or says why it could not.</summary>
    private static async Task<(string? Problem, bool Loaded)> LoadAndPictureAsync(DevToolsBrowser drawing, string session, string address, CancellationToken cancellationToken)
    {
        var loaded = drawing.NextEvent("Page.loadEventFired", session);
        var navigated = await drawing.SendAsync("Page.navigate", new JsonObject { ["url"] = address }, session, cancellationToken);
        if (navigated["errorText"]?.GetValue<string>() is { Length: > 0 } error) return ($"the browser could not open it ({error})", false);
        await loaded.WaitAsync(cancellationToken);
        return (null, true);
    }

    /// <summary>Waits two frames and a moment, so that what the page does as it loads is drawn, and pictures its first screen.</summary>
    private static async Task<byte[]?> LoadAndPictureAgainAsync(DevToolsBrowser drawing, string session, CancellationToken cancellationToken)
    {
        await EvaluateAsync(drawing, session, "new Promise(done => requestAnimationFrame(() => requestAnimationFrame(() => setTimeout(done, 150))))", cancellationToken);
        var screen = await drawing.SendAsync("Page.captureScreenshot", new JsonObject { ["format"] = "png" }, session, cancellationToken);
        return Convert.FromBase64String(screen["data"]!.GetValue<string>());
    }

    /// <summary>
    /// The first change of each kind of style at this size followed to the declarations that gave it - a group not followed
    /// at an earlier size - up to <see cref="MostTraced"/> for the page; each step's value then and now read from the copy
    /// of its file kept at the last check and from the file itself.
    /// </summary>
    private static async Task<IReadOnlyList<TracedChange>> TraceAsync(
        StyleTrace trace, string page, ElementChanges changes, KeptDrawing last, HashSet<string> tracedGroups, CancellationToken cancellationToken)
    {
        var traced = new List<TracedChange>();
        foreach (var change in changes.Restyled.GroupBy(VisualChanges.GroupKeyOf).Select(group => (Key: group.Key, First: group.First())))
        {
            if (tracedGroups.Count >= MostTraced || !tracedGroups.Add(change.Key)) continue;

            var followed = await trace.FollowAsync(StyleTrace.FindingScript(change.First.Element), change.First.Property, page, cancellationToken);
            var wasBefore = followed.Steps.Select(step => StyleTrace.ValueIn(last.CopyOf(step.File), step)).ToList();
            var isNow = followed.Steps.Select(step => StyleTrace.ValueIn(ReadNow(step.File), step)).ToList();
            traced.Add(new TracedChange(change.Key, change.First.Property, followed, wasBefore, isNow));
        }

        return traced;
    }

    private static string? ReadNow(string file)
    {
        try
        {
            return File.Exists(file) ? File.ReadAllText(file) : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>The change as the earlier report said it: every pixel counted, in one box, with the smallest element drawn over the whole box.</summary>
    private static ScreenChange? ChangeOf(PixelComparison? comparison, IReadOnlyList<SnappedElement> elements)
    {
        if (comparison is not { Changed: true }) return null;

        var (left, top, right, bottom) = (comparison.Areas.Min(area => area.Left), comparison.Areas.Min(area => area.Top),
            comparison.Areas.Max(area => area.Right), comparison.Areas.Max(area => area.Bottom));
        var drawnThere = elements
            .Where(element => element.Tag != "body" && element.Left <= left && element.Top <= top && element.Left + element.Width >= right && element.Top + element.Height >= bottom)
            .MinBy(element => element.Width * element.Height);
        return new ScreenChange(comparison.Counted + comparison.FaintKept, comparison.PixelsInAll, left, top, right, bottom, drawnThere?.Drawn);
    }

    /// <summary>
    /// Presses Tab through the page's controls, up to <see cref="MostTabbed"/> times, and for each the Tab key reaches says
    /// whether being focused changed how it is drawn: first by its styles - and those of its ::before, its ::after and the
    /// element around it - that draw a focus indicator, and, when none changed, by the pixels around it, focused and not.
    /// Stops when focus leaves the page, comes round to a control again, enters a frame, or does not move.
    /// </summary>
    private static async Task<(IReadOnlyList<FocusNotShown> NotShown, int Tabbed, DrawnElement? Trap)> TabThroughAsync(
        DevToolsBrowser drawing, string session, CancellationToken cancellationToken)
    {
        await drawing.SendAsync("Emulation.setFocusEmulationEnabled", new JsonObject { ["enabled"] = true }, session, cancellationToken);
        await EvaluateAsync(drawing, session, "(() => { window.scrollTo(0, 0); if (document.activeElement) document.activeElement.blur(); window.__axiomSeen = new Set(); window.__axiomFocused = null; return null; })()", cancellationToken);

        var notShown = new List<FocusNotShown>();
        var tabbed = 0;
        for (var press = 0; press < MostTabbed; press++)
        {
            foreach (var kind in new[] { "keyDown", "keyUp" })
            {
                await drawing.SendAsync("Input.dispatchKeyEvent", new JsonObject
                {
                    ["type"] = kind, ["key"] = "Tab", ["code"] = "Tab", ["windowsVirtualKeyCode"] = 9, ["nativeVirtualKeyCode"] = 9,
                }, session, cancellationToken);
            }

            if (await EvaluateAsync(drawing, session, FocusedScript, cancellationToken) is not JsonObject focused) break;
            if (focused["again"]?.GetValue<bool>() == true || focused["frame"]?.GetValue<bool>() == true) break;
            if (focused["same"]?.GetValue<bool>() == true)
            {
                // Only a page with more controls than the one holding focus can trap it.
                return (notShown, tabbed, focused["others"]?.GetValue<double>() > 1 ? ReadElement(focused["element"]!.AsObject()) : null);
            }

            tabbed++;
            if (focused["shows"]?.GetValue<bool>() == true) continue;

            var box = (Left: Number(focused["left"]) - 4, Top: Number(focused["top"]) - 4, Right: Number(focused["right"]) + 4, Bottom: Number(focused["bottom"]) + 4);
            var withFocus = await PictureAsync(drawing, session, cancellationToken);
            await EvaluateAsync(drawing, session, "(() => { window.__axiomFocused.blur(); return new Promise(done => requestAnimationFrame(() => requestAnimationFrame(done))); })()", cancellationToken);
            var withoutFocus = await PictureAsync(drawing, session, cancellationToken);
            await EvaluateAsync(drawing, session, "(() => { window.__axiomFocused.focus({ preventScroll: true }); return new Promise(done => requestAnimationFrame(() => requestAnimationFrame(done))); })()", cancellationToken);

            if (withFocus is not null && withoutFocus is not null && !DifferWithin(withFocus, withoutFocus, box))
                notShown.Add(new FocusNotShown(ReadElement(focused["element"]!.AsObject())));
        }

        return (notShown, tabbed, null);
    }

    private static async Task<Pixels?> PictureAsync(DevToolsBrowser drawing, string session, CancellationToken cancellationToken)
    {
        var screen = await drawing.SendAsync("Page.captureScreenshot", new JsonObject { ["format"] = "png" }, session, cancellationToken);
        return PngPixels.Read(Convert.FromBase64String(screen["data"]!.GetValue<string>()));
    }

    /// <summary>Whether any pixel of two pictures of the screen differs within a box, kept inside the screen.</summary>
    private static bool DifferWithin(Pixels first, Pixels second, (int Left, int Top, int Right, int Bottom) box)
    {
        if (first.Width != second.Width || first.Height != second.Height) return true;
        for (var row = Math.Max(0, box.Top); row <= Math.Min(first.Height - 1, box.Bottom); row++)
        {
            for (var column = Math.Max(0, box.Left); column <= Math.Min(first.Width - 1, box.Right); column++)
            {
                var at = (row * first.Width + column) * 4;
                if (!first.Rgba.AsSpan(at, 4).SequenceEqual(second.Rgba.AsSpan(at, 4))) return true;
            }
        }

        return false;
    }

    /// <summary>The elements the browser's accessibility tree gives a role that needs a name, and no name - ten at most.</summary>
    private static async Task<IReadOnlyList<Unnamed>> UnnamedAsync(DevToolsBrowser drawing, string session, CancellationToken cancellationToken)
    {
        await drawing.SendAsync("Accessibility.enable", session: session, cancellationToken: cancellationToken);
        var tree = await drawing.SendAsync("Accessibility.getFullAXTree", new JsonObject(), session, cancellationToken);
        var unnamed = new List<Unnamed>();
        foreach (var node in (tree["nodes"] as JsonArray ?? []).OfType<JsonObject>())
        {
            if (unnamed.Count >= 10) break;
            if (node["ignored"]?.GetValue<bool>() == true) continue;
            var role = node["role"]?["value"]?.GetValue<string>() ?? "";
            if (!RolesNeedingAName.Contains(role)) continue;
            if (node["name"]?["value"]?.GetValue<string>() is { } name && name.Trim().Length > 0) continue;
            if (node["backendDOMNodeId"] is not JsonValue backend) continue;

            var resolved = await drawing.SendAsync("DOM.resolveNode", new JsonObject { ["backendNodeId"] = backend.GetValue<int>() }, session, cancellationToken);
            if (resolved["object"]?["objectId"]?.GetValue<string>() is not { } objectId) continue;
            var described = await drawing.SendAsync("Runtime.callFunctionOn", new JsonObject
            {
                ["functionDeclaration"] = $"function () {{ return {DescribeFunction}(this); }}", ["objectId"] = objectId, ["returnByValue"] = true,
            }, session, cancellationToken);
            if (described["result"]?["value"] is JsonObject element) unnamed.Add(new Unnamed(ReadElement(element), role));
        }

        return unnamed;
    }

    /// <summary>Runs a script in the page and gives back its value, waiting for it when it is a promise.</summary>
    private static async Task<JsonNode?> EvaluateAsync(DevToolsBrowser drawing, string session, string script, CancellationToken cancellationToken)
    {
        var evaluated = await drawing.SendAsync("Runtime.evaluate", new JsonObject
        {
            ["expression"] = script, ["awaitPromise"] = true, ["returnByValue"] = true,
        }, session, cancellationToken);
        if (evaluated["exceptionDetails"] is JsonObject thrown)
            throw new DevToolsException($"a script measuring the page failed: {thrown["exception"]?["description"]?.GetValue<string>() ?? thrown["text"]?.GetValue<string>()}");
        return evaluated["result"]?["value"]?.DeepClone();
    }

    private static int Number(JsonNode? node) => node is null ? 0 : (int)Math.Round(node.GetValue<double>());

    private static double Decimal(JsonNode? node) => node?.GetValue<double>() ?? 0;

    private static IEnumerable<JsonObject> Each(JsonNode? list) => (list as JsonArray ?? []).OfType<JsonObject>();

    private static DrawnAtSize Read(ScreenSize size, JsonObject measured, byte[] firstScreen, ScreenChange? change) =>
        new DrawnAtSize(size, Number(measured["screenWidth"]), Number(measured["pageWidth"]),
            Each(measured["stickingOut"]).Select(each => new StickingOut(ReadElement(each["element"]!.AsObject()), Number(each["right"]))).ToList(),
            Each(measured["outOfReach"]).Select(each => new OutOfReach(ReadElement(each["element"]!.AsObject()), Number(each["left"]), Number(each["top"]),
                Number(each["width"]), Number(each["height"]))).ToList(),
            Each(measured["cutOff"]).Select(each => new CutOff(ReadElement(each["element"]!.AsObject()), Number(each["across"]), Number(each["lines"]))).ToList(),
            Each(measured["covered"]).Select(each => new Covered(ReadElement(each["under"]!.AsObject()), ReadElement(each["over"]!.AsObject()),
                Number(each["width"]), Number(each["height"]))).ToList(),
            firstScreen, change, null)
        {
            LowContrast = Each(measured["lowContrast"]).Select(each => new LowContrast(ReadElement(each["element"]!.AsObject()), Decimal(each["ratio"]),
                Decimal(each["needed"]), each["text"]?.GetValue<string>() ?? "", each["background"]?.GetValue<string>() ?? "")).ToList(),
            LowContrastCount = Number(measured["lowContrastCount"]),
            ContrastNotMeasured = Number(measured["contrastNotMeasured"]),
            BrokenImages = Each(measured["snapped"]).Where(each => each["imageBroken"]?.GetValue<bool>() == true)
                .Select(each => new BrokenImage(ReadElement(each), each["source"]?.GetValue<string>() ?? "")).ToList(),
        };

    private static DrawnElement ReadElement(JsonObject element) => new(
        element["tag"]!.GetValue<string>(),
        element["id"]?.GetValue<string>(),
        (element["classes"] as JsonArray ?? []).Select(name => name!.GetValue<string>()).ToList(),
        element["text"]?.GetValue<string>() ?? "",
        element["alike"] is JsonValue alike ? (int)alike.GetValue<double>() : 1);

    private static SnappedElement ReadSnapped(JsonObject element)
    {
        var drawn = ReadElement(element);
        var styles = (element["styles"] as JsonObject ?? []).ToDictionary(pair => pair.Key, pair => pair.Value?.GetValue<string>() ?? "", StringComparer.Ordinal);
        return new SnappedElement(drawn.Tag, drawn.Id, drawn.Classes, drawn.Text, drawn.Alike, Number(element["occurrence"]),
            Decimal(element["left"]), Decimal(element["top"]), Decimal(element["width"]), Decimal(element["height"]), styles,
            element["imageBroken"]?.GetValue<bool>() == true);
    }

    /// <summary>The script describing an element as <see cref="DrawnElement"/> reads it.</summary>
    private const string DescribeFunction = """
        (element => ({
          tag: element.tagName.toLowerCase(),
          id: element.id || null,
          classes: [...element.classList],
          text: (text => text.length > 40 ? text.slice(0, 39) + '…' : text)(
            String(element.getAttribute('aria-label') || element.innerText || element.value || element.getAttribute('alt') || element.getAttribute('title') || '').trim().replace(/\s+/g, ' ')),
          alike: [...document.getElementsByTagName(element.tagName)]
            .filter(other => [...other.classList].sort().join(' ') === [...element.classList].sort().join(' ')).length
        }))
        """;

    /// <summary>
    /// The script reading the control the Tab key reached: null when focus left the page; whether it is the one focused before
    /// - the key did not move it - or one reached before, or a frame; and whether being focused changed any style that draws a
    /// focus indicator, of it, its ::before and ::after, or the element around it - its outline, shadow, border, background,
    /// colour, underline, opacity or transform - with its box on the screen.
    /// </summary>
    private const string FocusedScript = $$"""
        (() => {
          const describe = {{DescribeFunction}};
          const element = document.activeElement;
          if (!element || element === document.body || element === document.documentElement) return null;
          const same = element === window.__axiomFocused;
          const again = !same && window.__axiomSeen.has(element);
          window.__axiomSeen.add(element);
          window.__axiomFocused = element;
          const box = element.getBoundingClientRect();
          const drawnWith = ['outline-style', 'outline-width', 'outline-color', 'box-shadow', 'border-top-color', 'border-right-color',
            'border-bottom-color', 'border-left-color', 'border-top-width', 'border-bottom-width', 'background-color', 'color',
            'text-decoration-line', 'opacity', 'transform'];
          const looks = (target, pseudo) => {
            const computed = getComputedStyle(target, pseudo);
            const values = Object.fromEntries(drawnWith.map(property => [property, computed.getPropertyValue(property)]));
            if (values['outline-style'] === 'none' || values['outline-width'] === '0px') { values['outline-width'] = ''; values['outline-color'] = ''; values['outline-style'] = 'none'; }
            return JSON.stringify(values);
          };
          const parts = [[element, null], [element, '::before'], [element, '::after']];
          if (element.parentElement) parts.push([element.parentElement, null]);
          const focusedLooks = parts.map(([target, pseudo]) => looks(target, pseudo));
          element.blur();
          const unfocusedLooks = parts.map(([target, pseudo]) => looks(target, pseudo));
          element.focus({ preventScroll: true });
          const shows = focusedLooks.some((value, index) => value !== unfocusedLooks[index]);
          const others = document.querySelectorAll('a[href], button, input:not([type=hidden]), select, textarea, summary, [tabindex]:not([tabindex="-1"])').length;
          return { element: describe(element), same, again, frame: element.tagName === 'IFRAME', shows, others,
                   left: box.left, top: box.top, right: box.right, bottom: box.bottom };
        })()
        """;

    /// <summary>
    /// The script that measures a drawn page: how wide it is against its screen; five of each at most of the elements where it
    /// starts being wider, the controls out of reach, the text cut off and the controls drawn over each other; the text
    /// drawn in too little contrast, by WCAG 2.2's contrast ratio; and each element drawn - up to
    /// <see cref="ElementSnapshot.MostKept"/> - with its box and styles, for the next check to compare with. Transitions and
    /// animations are stopped first, so that each is measured where it comes to rest.
    /// </summary>
    private static readonly string MeasuringScript = $$"""
        (() => {
          const describe = {{DescribeFunction}};
          const still = document.createElement('style');
          still.textContent = '*, *::before, *::after { transition: none !important; animation: none !important; }';
          document.documentElement.appendChild(still);
          window.scrollTo(0, 0);

          const root = document.documentElement;
          const screenWidth = root.clientWidth;
          const skipped = new Set(['script', 'style', 'template', 'noscript', 'head', 'meta', 'link', 'title', 'br', 'wbr', 'base']);
          const style = element => getComputedStyle(element);
          const shown = element => {
            const computed = style(element);
            if (computed.display === 'none' || computed.visibility === 'hidden' || computed.visibility === 'collapse' || parseFloat(computed.opacity) === 0) return false;
            const box = element.getBoundingClientRect();
            return box.width > 1 && box.height > 1;
          };
          const clipsAcross = element => style(element).overflowX !== 'visible';
          const insideAClip = element => {
            for (let around = element.parentElement; around && around !== document.body && around !== root; around = around.parentElement)
              if (clipsAcross(around) || style(around).position === 'fixed') return true;
            return false;
          };
          const elements = [...document.querySelectorAll('body, body *')].filter(element =>
            !skipped.has(element.tagName.toLowerCase()) && !(element instanceof SVGElement && element.tagName.toLowerCase() !== 'svg') && element !== still);

          const stickingOut = [];
          if (root.scrollWidth > screenWidth + 1) {
            for (const element of elements) {
              if (stickingOut.length >= 5) break;
              if (!shown(element) || insideAClip(element) || style(element).position === 'fixed') continue;
              const right = element.getBoundingClientRect().right + window.scrollX;
              if (right <= screenWidth + 1) continue;
              const parent = element.parentElement;
              if (parent && parent !== root && shown(parent) && parent.getBoundingClientRect().right + window.scrollX > screenWidth + 1) continue;
              stickingOut.push({ element: describe(element), right });
            }
          }

          const controls = elements.filter(element =>
            element.matches('a[href], button, input:not([type=hidden]), select, textarea, summary, [role=button], [role=link], [tabindex]:not([tabindex="-1"])') && shown(element));

          const outOfReach = [];
          for (const element of controls) {
            if (outOfReach.length >= 5) break;
            const box = element.getBoundingClientRect();
            const left = box.left + window.scrollX, top = box.top + window.scrollY;
            if (left >= -1 && top >= -1) continue;
            if (insideAClip(element)) continue;
            // A link kept off the page until it is focused - a "skip to content" link - is meant to be there.
            element.focus({ preventScroll: true });
            const focused = element.getBoundingClientRect();
            const comesBack = focused.left + window.scrollX >= -1 && focused.top + window.scrollY >= -1;
            element.blur();
            window.scrollTo(0, 0);
            if (comesBack) continue;
            outOfReach.push({ element: describe(element), left, top, width: box.width, height: box.height });
          }

          const cutOff = [];
          for (const element of elements) {
            if (cutOff.length >= 5) break;
            if (!shown(element)) continue;
            const computed = style(element);
            const across = computed.overflowX === 'hidden' || computed.overflowX === 'clip';
            const down = computed.overflowY === 'hidden' || computed.overflowY === 'clip';
            if (!across && !down) continue;
            if (computed.textOverflow === 'ellipsis' || (computed.webkitLineClamp && computed.webkitLineClamp !== 'none')) continue;
            const box = element.getBoundingClientRect();
            const left = box.left + element.clientLeft, top = box.top + element.clientTop;
            const right = left + element.clientWidth, bottom = top + element.clientHeight;
            let hiddenAcross = 0, linesHidden = 0;
            for (const node of element.childNodes) {
              if (node.nodeType !== Node.TEXT_NODE || !node.textContent.trim()) continue;
              const range = document.createRange();
              range.selectNodeContents(node);
              for (const line of range.getClientRects()) {
                if (across) hiddenAcross = Math.max(hiddenAcross, line.right - right, left - line.left);
                // A line more than half outside the box is one no one can read.
                const outside = Math.max(0, line.bottom - bottom) + Math.max(0, top - line.top);
                if (down && line.height > 0 && outside > line.height / 2) linesHidden++;
              }
            }
            if (hiddenAcross <= 4 && linesHidden === 0) continue;
            cutOff.push({ element: describe(element), across: hiddenAcross > 4 ? hiddenAcross : 0, lines: linesHidden });
          }

          // Each control's boxes as drawn - one for each line a link wrapped onto, as its one box around them all would take in
          // the text of the lines between.
          const covered = [];
          const boxesOf = element => {
            const boxes = [...element.getClientRects()].filter(box => box.width >= 1 && box.height >= 1);
            return boxes.length > 0 ? boxes : [element.getBoundingClientRect()];
          };
          const areaOf = boxes => boxes.reduce((sum, box) => sum + box.width * box.height, 0);
          const sizable = controls.filter(element => { const box = element.getBoundingClientRect(); return box.width >= 4 && box.height >= 4; }).slice(0, 300)
            .map(element => ({ element, boxes: boxesOf(element) }));
          for (let firstIndex = 0; firstIndex < sizable.length && covered.length < 5; firstIndex++) {
            for (let secondIndex = firstIndex + 1; secondIndex < sizable.length && covered.length < 5; secondIndex++) {
              const { element: first, boxes: firstBoxes } = sizable[firstIndex], { element: second, boxes: secondBoxes } = sizable[secondIndex];
              if (first.contains(second) || second.contains(first)) continue;
              let width = 0, height = 0, meetLeft = 0, meetTop = 0;
              for (const firstBox of firstBoxes) {
                for (const secondBox of secondBoxes) {
                  const across = Math.min(firstBox.right, secondBox.right) - Math.max(firstBox.left, secondBox.left);
                  const down = Math.min(firstBox.bottom, secondBox.bottom) - Math.max(firstBox.top, secondBox.top);
                  if (across < 4 || down < 4 || across * down <= width * height) continue;
                  [width, height, meetLeft, meetTop] = [across, down, Math.max(firstBox.left, secondBox.left), Math.max(firstBox.top, secondBox.top)];
                }
              }
              if (width < 4 || height < 4) continue;
              const smaller = Math.min(areaOf(firstBoxes), areaOf(secondBoxes));
              if (width * height < smaller / 4) continue;
              // Whichever is drawn on top where they meet covers the other there.
              const pageX = meetLeft + width / 2 + window.scrollX;
              const pageY = meetTop + height / 2 + window.scrollY;
              window.scrollTo(Math.max(0, pageX - innerWidth / 2), Math.max(0, pageY - innerHeight / 2));
              const hit = document.elementFromPoint(pageX - window.scrollX, pageY - window.scrollY);
              window.scrollTo(0, 0);
              if (!hit) continue;
              if (first.contains(hit) && !second.contains(hit)) covered.push({ under: describe(second), over: describe(first), width, height });
              else if (second.contains(hit) && !first.contains(hit)) covered.push({ under: describe(first), over: describe(second), width, height });
            }
          }

          // Text in too little contrast with what is behind it, by WCAG 2.2's contrast ratio. What is behind is worked out from
          // the background colours of the elements it is in, laid one over another on white - and not measured when one of them
          // has a picture or a gradient, is see-through as a whole, is blended or filtered, or the text has a shadow.
          const colourOf = text => {
            const match = /^rgba?\(([^)]*)\)$/.exec(String(text).trim());
            if (!match) return null;
            const parts = match[1].split(/[\s,\/]+/).filter(Boolean).map(part => part.endsWith('%') ? parseFloat(part) / 100 : parseFloat(part));
            if (parts.length < 3 || parts.some(Number.isNaN)) return null;
            return [parts[0], parts[1], parts[2], parts.length > 3 ? parts[3] : 1];
          };
          const over = (top, under) => [0, 1, 2].map(channel => top[channel] * top[3] + under[channel] * (1 - top[3])).concat([1]);
          const behind = element => {
            const layers = [];
            for (let around = element; around; around = around.parentElement) {
              const computed = style(around);
              if (computed.backgroundImage !== 'none' || parseFloat(computed.opacity) < 1 || computed.mixBlendMode !== 'normal' || computed.filter !== 'none'
                  || (computed.backdropFilter && computed.backdropFilter !== 'none')) return null;
              const colour = colourOf(computed.backgroundColor);
              if (!colour) return null;
              if (colour[3] > 0) layers.push(colour);
              if (colour[3] >= 1) break;
            }
            let colour = [255, 255, 255, 1];
            for (let layer = layers.length - 1; layer >= 0; layer--) colour = over(layers[layer], colour);
            return colour;
          };
          const luminance = colour => {
            const channel = value => { value /= 255; return value <= 0.04045 ? value / 12.92 : Math.pow((value + 0.055) / 1.055, 2.4); };
            return 0.2126 * channel(colour[0]) + 0.7152 * channel(colour[1]) + 0.0722 * channel(colour[2]);
          };
          const hex = colour => '#' + colour.slice(0, 3).map(value => Math.round(value).toString(16).padStart(2, '0')).join('');
          const lowContrast = [];
          let contrastNotMeasured = 0;
          for (const element of elements) {
            if (!shown(element)) continue;
            if (![...element.childNodes].some(node => node.nodeType === Node.TEXT_NODE && node.textContent.trim())) continue;
            if (element.closest('button:disabled, input:disabled, select:disabled, textarea:disabled, fieldset:disabled, [aria-disabled=true]')) continue;
            const computed = style(element);
            const text = colourOf(computed.webkitTextFillColor || computed.color);
            const under = behind(element);
            if (!text || !under || computed.textShadow !== 'none') { contrastNotMeasured++; continue; }
            if (text[3] === 0) continue;
            const drawn = over(text, under);
            const [lighter, darker] = [luminance(drawn), luminance(under)].sort((one, other) => other - one);
            const ratio = (lighter + 0.05) / (darker + 0.05);
            const size = parseFloat(computed.fontSize), weight = parseInt(computed.fontWeight, 10) || 400;
            const needed = size >= 24 || (size >= 18.66 && weight >= 700) ? 3 : 4.5;
            if (ratio < needed) lowContrast.push({ element: describe(element), ratio, needed, text: hex(drawn), background: hex(under) });
          }
          lowContrast.sort((one, other) => one.ratio - other.ratio);

          // Each element drawn, with its box and styles, for the next check to compare with: which of those written like it
          // - same name, id and classes - it is, counted in the page's order.
          const properties = [{{string.Join(", ", ElementSnapshot.Properties.Select(property => $"'{property}'"))}}];
          const occurrence = new Map(), counts = new Map();
          for (const element of elements) {
            const key = element.tagName + '#' + (element.id || '') + '.' + [...element.classList].sort().join('.');
            const count = (counts.get(key) || 0) + 1;
            counts.set(key, count);
            occurrence.set(element, count);
          }
          const snapped = [];
          for (const element of elements) {
            if (snapped.length >= {{ElementSnapshot.MostKept}}) break;
            if (!shown(element)) continue;
            const box = element.getBoundingClientRect();
            const computed = style(element);
            const styles = {};
            for (const property of properties) styles[property] = computed.getPropertyValue(property);
            const source = element.tagName === 'IMG' ? (element.currentSrc || element.src || '') : '';
            snapped.push(Object.assign(describe(element), {
              occurrence: occurrence.get(element), left: box.left + window.scrollX, top: box.top + window.scrollY, width: box.width, height: box.height, styles,
              imageBroken: element.tagName === 'IMG' && element.complete && element.naturalWidth === 0 && /^(file|data):/i.test(source), source }));
          }

          still.remove();
          return { screenWidth, pageWidth: root.scrollWidth, stickingOut, outOfReach, cutOff, covered,
                   lowContrast: lowContrast.slice(0, 10), lowContrastCount: lowContrast.length, contrastNotMeasured, snapped };
        })()
        """;
}
