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

/// <summary>A page drawn at one size: what was measured in it, and the picture of its first screen - or why it could not be drawn.</summary>
public sealed record DrawnAtSize(
    ScreenSize Size, int ScreenWidth, int PageWidth, IReadOnlyList<StickingOut> StickingOut, IReadOnlyList<OutOfReach> OutOfReach,
    IReadOnlyList<CutOff> CutOff, IReadOnlyList<Covered> Covered, byte[]? FirstScreen, ScreenChange? Change, string? Problem)
{
    public static DrawnAtSize NotDrawn(ScreenSize size, string problem) => new(size, 0, 0, [], [], [], [], null, null, problem);
}

/// <summary>
/// A page drawn at each size, in the browser named: how many alert, confirm or prompt dialogs it opened over its loads, each
/// closed with OK, and each internet address it asked for, which was blocked.
/// </summary>
public sealed record DrawnPage(string Page, string Browser, IReadOnlyList<DrawnAtSize> Sizes, int DialogsClosed, IReadOnlyList<string> Blocked);

/// <summary>
/// Draws a page in a Chromium browser at each of the four sizes and measures it there - the page loaded fresh at each size,
/// so its scripts and media queries see that size, with nothing fetched from the internet: every http, https and WebSocket
/// address is blocked, so only the page's own files are drawn. Each size's first screen is pictured before it is measured,
/// and compared with the picture of the last check's, when there is one.
/// </summary>
public static class PageDrawing
{
    /// <summary>How long a page has to load and be drawn at each size before it is given up on, unless another time is given.</summary>
    public static readonly TimeSpan LoadingTime = TimeSpan.FromSeconds(20);

    /// <summary>The addresses blocked, so that drawing a page fetches nothing from the internet.</summary>
    private static readonly string[] Blocked = ["http://*", "https://*", "ws://*", "wss://*"];

    /// <summary>
    /// Draws the page at each size. <paramref name="lastScreens"/> holds the picture of each size's first screen from the
    /// last check, to compare with. Throws a <see cref="DevToolsException"/> when the browser cannot be started.
    /// </summary>
    public static async Task<DrawnPage> DrawAsync(
        string browser, string page, IReadOnlyDictionary<ScreenSize, byte[]> lastScreens, CancellationToken cancellationToken, TimeSpan? loadingTime = null)
    {
        var timeEachSize = loadingTime ?? LoadingTime;
        await using var drawing = await DevToolsBrowser.StartAsync(browser, cancellationToken);
        var target = await drawing.SendAsync("Target.createTarget", new JsonObject { ["url"] = "about:blank" }, cancellationToken: cancellationToken);
        var attached = await drawing.SendAsync("Target.attachToTarget",
            new JsonObject { ["targetId"] = target["targetId"]!.GetValue<string>(), ["flatten"] = true }, cancellationToken: cancellationToken);
        var session = attached["sessionId"]!.GetValue<string>();

        // Each address asked for, by request, so that a request the block stopped is known by its address.
        var asked = new System.Collections.Concurrent.ConcurrentDictionary<string, string>();
        var blocked = new System.Collections.Concurrent.ConcurrentDictionary<string, byte>();
        var dialogsClosed = 0;
        drawing.EventSent += (method, from, sent) =>
        {
            if (from != session) return;
            if (method == "Network.requestWillBeSent" && sent["requestId"]?.GetValue<string>() is { } request && sent["request"]?["url"]?.GetValue<string>() is { } url)
                asked[request] = url;
            if (method == "Network.loadingFailed" && sent["blockedReason"] is not null && sent["requestId"]?.GetValue<string>() is { } stopped && asked.TryGetValue(stopped, out var address))
                blocked.TryAdd(address, 0);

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
        };

        await drawing.SendAsync("Page.enable", session: session, cancellationToken: cancellationToken);
        await drawing.SendAsync("Network.enable", session: session, cancellationToken: cancellationToken);
        await drawing.SendAsync("Network.setBlockedURLs", new JsonObject { ["urls"] = new JsonArray(Blocked.Select(address => (JsonNode)address).ToArray()) },
            session, cancellationToken);

        var address = new Uri(Path.GetFullPath(page)).AbsoluteUri;
        var sizes = new List<DrawnAtSize>();
        foreach (var size in ScreenSize.FourSizes)
        {
            var drawn = await DrawAtSizeAsync(drawing, session, address, size, lastScreens.GetValueOrDefault(size), timeEachSize, cancellationToken);
            sizes.Add(drawn);
            // A page that never finished loading holds the browser, so the sizes after it are not tried.
            if (drawn.Problem is not null && drawn.FirstScreen is null)
            {
                sizes.AddRange(ScreenSize.FourSizes.Skip(sizes.Count).Select(after => DrawnAtSize.NotDrawn(after, $"not drawn, as the page did not draw at {size.Said}")));
                break;
            }
        }

        return new DrawnPage(page, Browsers.NameOf(browser), sizes, dialogsClosed, [.. blocked.Keys.Order(StringComparer.Ordinal)]);
    }

    private static async Task<DrawnAtSize> DrawAtSizeAsync(
        DevToolsBrowser drawing, string session, string address, ScreenSize size, byte[]? lastScreen, TimeSpan timeEachSize, CancellationToken cancellationToken)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        limit.CancelAfter(timeEachSize);
        try
        {
            await drawing.SendAsync("Emulation.setDeviceMetricsOverride", new JsonObject
            {
                ["width"] = size.Width, ["height"] = size.Height, ["deviceScaleFactor"] = 1, ["mobile"] = size.IsMobile,
            }, session, limit.Token);

            var loaded = drawing.NextEvent("Page.loadEventFired", session);
            var navigated = await drawing.SendAsync("Page.navigate", new JsonObject { ["url"] = address }, session, limit.Token);
            if (navigated["errorText"]?.GetValue<string>() is { Length: > 0 } error) return DrawnAtSize.NotDrawn(size, $"the browser could not open it ({error})");
            await loaded.WaitAsync(limit.Token);

            // Two frames and a moment, so that what the page does as it loads is drawn before it is pictured.
            await EvaluateAsync(drawing, session, "new Promise(done => requestAnimationFrame(() => requestAnimationFrame(() => setTimeout(done, 150))))", limit.Token);
            var screen = await drawing.SendAsync("Page.captureScreenshot", new JsonObject { ["format"] = "png" }, session, limit.Token);
            var firstScreen = Convert.FromBase64String(screen["data"]!.GetValue<string>());

            var measured = await EvaluateAsync(drawing, session, MeasuringScript, limit.Token) as JsonObject
                           ?? throw new DevToolsException("The measuring script gave back nothing.");
            var change = await ChangeSinceAsync(drawing, session, lastScreen, firstScreen, limit.Token);
            return Read(size, measured, firstScreen, change);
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

    /// <summary>
    /// How the first screen changed since the last check's picture of it: the pixels that differ and the box they lie in, with
    /// the smallest element drawn over the whole box - or null when there is no last picture, or nothing changed.
    /// </summary>
    private static async Task<ScreenChange?> ChangeSinceAsync(
        DevToolsBrowser drawing, string session, byte[]? lastScreen, byte[] firstScreen, CancellationToken cancellationToken)
    {
        if (lastScreen is null || PngPixels.Read(lastScreen) is not { } before || PngPixels.Read(firstScreen) is not { } now) return null;
        if (PngPixels.Compare(before, now) is not { } changed) return null;

        var (left, top, right, bottom) = (changed.Left, changed.Top, changed.Right, changed.Bottom);
        var drawnThere = await EvaluateAsync(drawing, session, $$"""
            (() => {
              window.scrollTo(0, 0);
              const box = { left: {{left}}, top: {{top}}, right: {{right}}, bottom: {{bottom}} };
              let smallest = null, smallestArea = Infinity;
              for (const el of document.querySelectorAll('body, body *')) {
                const r = el.getBoundingClientRect();
                if (r.left > box.left || r.top > box.top || r.right < box.right || r.bottom < box.bottom) continue;
                const area = r.width * r.height;
                if (area < smallestArea) { smallest = el; smallestArea = area; }
              }
              return smallest && smallest !== document.body ? {{DescribeFunction}}(smallest) : null;
            })()
            """, cancellationToken);

        return new ScreenChange(changed.Count, now.Width * now.Height, left, top, right, bottom, drawnThere is JsonObject element ? ReadElement(element) : null);
    }

    private static DrawnAtSize Read(ScreenSize size, JsonObject measured, byte[] firstScreen, ScreenChange? change)
    {
        static int Number(JsonNode? node) => node is null ? 0 : (int)Math.Round(node.GetValue<double>());
        static IEnumerable<JsonObject> Each(JsonNode? list) => (list as JsonArray ?? []).OfType<JsonObject>();

        return new DrawnAtSize(size, Number(measured["screenWidth"]), Number(measured["pageWidth"]),
            Each(measured["stickingOut"]).Select(each => new StickingOut(ReadElement(each["element"]!.AsObject()), Number(each["right"]))).ToList(),
            Each(measured["outOfReach"]).Select(each => new OutOfReach(ReadElement(each["element"]!.AsObject()), Number(each["left"]), Number(each["top"]),
                Number(each["width"]), Number(each["height"]))).ToList(),
            Each(measured["cutOff"]).Select(each => new CutOff(ReadElement(each["element"]!.AsObject()), Number(each["across"]), Number(each["lines"]))).ToList(),
            Each(measured["covered"]).Select(each => new Covered(ReadElement(each["under"]!.AsObject()), ReadElement(each["over"]!.AsObject()),
                Number(each["width"]), Number(each["height"]))).ToList(),
            firstScreen, change, null);
    }

    private static DrawnElement ReadElement(JsonObject element) => new(
        element["tag"]!.GetValue<string>(),
        element["id"]?.GetValue<string>(),
        (element["classes"] as JsonArray ?? []).Select(name => name!.GetValue<string>()).ToList(),
        element["text"]?.GetValue<string>() ?? "",
        element["alike"] is JsonValue alike ? (int)alike.GetValue<double>() : 1);

    /// <summary>The script describing an element as <see cref="DrawnElement"/> reads it.</summary>
    private const string DescribeFunction = """
        (el => ({
          tag: el.tagName.toLowerCase(),
          id: el.id || null,
          classes: [...el.classList],
          text: (text => text.length > 40 ? text.slice(0, 39) + '…' : text)(
            String(el.getAttribute('aria-label') || el.innerText || el.value || el.getAttribute('alt') || el.getAttribute('title') || '').trim().replace(/\s+/g, ' ')),
          alike: [...document.getElementsByTagName(el.tagName)]
            .filter(other => [...other.classList].sort().join(' ') === [...el.classList].sort().join(' ')).length
        }))
        """;

    /// <summary>
    /// The script that measures a drawn page: how wide it is against its screen, and - five of each at most - the elements
    /// where it starts being wider, the controls out of reach, the text cut off and the controls drawn over each other.
    /// Transitions and animations are stopped first, so that each is measured where it comes to rest.
    /// </summary>
    private const string MeasuringScript = $$"""
        (() => {
          const describe = {{DescribeFunction}};
          const still = document.createElement('style');
          still.textContent = '*, *::before, *::after { transition: none !important; animation: none !important; }';
          document.documentElement.appendChild(still);
          window.scrollTo(0, 0);

          const root = document.documentElement;
          const screenWidth = root.clientWidth;
          const skipped = new Set(['script', 'style', 'template', 'noscript', 'head', 'meta', 'link', 'title', 'br', 'wbr', 'base']);
          const style = el => getComputedStyle(el);
          const shown = el => {
            const s = style(el);
            if (s.display === 'none' || s.visibility === 'hidden' || s.visibility === 'collapse' || parseFloat(s.opacity) === 0) return false;
            const r = el.getBoundingClientRect();
            return r.width > 1 && r.height > 1;
          };
          const clipsAcross = el => style(el).overflowX !== 'visible';
          const insideAClip = el => {
            for (let around = el.parentElement; around && around !== document.body && around !== root; around = around.parentElement)
              if (clipsAcross(around) || style(around).position === 'fixed') return true;
            return false;
          };
          const elements = [...document.querySelectorAll('body, body *')].filter(el =>
            !skipped.has(el.tagName.toLowerCase()) && !(el instanceof SVGElement && el.tagName.toLowerCase() !== 'svg') && el !== still);

          const stickingOut = [];
          if (root.scrollWidth > screenWidth + 1) {
            for (const el of elements) {
              if (stickingOut.length >= 5) break;
              if (!shown(el) || insideAClip(el) || style(el).position === 'fixed') continue;
              const right = el.getBoundingClientRect().right + window.scrollX;
              if (right <= screenWidth + 1) continue;
              const parent = el.parentElement;
              if (parent && parent !== root && shown(parent) && parent.getBoundingClientRect().right + window.scrollX > screenWidth + 1) continue;
              stickingOut.push({ element: describe(el), right });
            }
          }

          const controls = elements.filter(el =>
            el.matches('a[href], button, input:not([type=hidden]), select, textarea, summary, [role=button], [role=link], [tabindex]:not([tabindex="-1"])') && shown(el));

          const outOfReach = [];
          for (const el of controls) {
            if (outOfReach.length >= 5) break;
            const r = el.getBoundingClientRect();
            const left = r.left + window.scrollX, top = r.top + window.scrollY;
            if (left >= -1 && top >= -1) continue;
            if (insideAClip(el)) continue;
            // A link kept off the page until it is focused - a "skip to content" link - is meant to be there.
            el.focus({ preventScroll: true });
            const focused = el.getBoundingClientRect();
            const comesBack = focused.left + window.scrollX >= -1 && focused.top + window.scrollY >= -1;
            el.blur();
            window.scrollTo(0, 0);
            if (comesBack) continue;
            outOfReach.push({ element: describe(el), left, top, width: r.width, height: r.height });
          }

          const cutOff = [];
          for (const el of elements) {
            if (cutOff.length >= 5) break;
            if (!shown(el)) continue;
            const s = style(el);
            const across = s.overflowX === 'hidden' || s.overflowX === 'clip';
            const down = s.overflowY === 'hidden' || s.overflowY === 'clip';
            if (!across && !down) continue;
            if (s.textOverflow === 'ellipsis' || (s.webkitLineClamp && s.webkitLineClamp !== 'none')) continue;
            const box = el.getBoundingClientRect();
            const left = box.left + el.clientLeft, top = box.top + el.clientTop;
            const right = left + el.clientWidth, bottom = top + el.clientHeight;
            let hiddenAcross = 0, linesHidden = 0;
            for (const node of el.childNodes) {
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
            cutOff.push({ element: describe(el), across: hiddenAcross > 4 ? hiddenAcross : 0, lines: linesHidden });
          }

          const covered = [];
          const sizable = controls.filter(el => { const r = el.getBoundingClientRect(); return r.width >= 4 && r.height >= 4; }).slice(0, 300);
          for (let i = 0; i < sizable.length && covered.length < 5; i++) {
            for (let j = i + 1; j < sizable.length && covered.length < 5; j++) {
              const a = sizable[i], b = sizable[j];
              if (a.contains(b) || b.contains(a)) continue;
              const ra = a.getBoundingClientRect(), rb = b.getBoundingClientRect();
              const width = Math.min(ra.right, rb.right) - Math.max(ra.left, rb.left);
              const height = Math.min(ra.bottom, rb.bottom) - Math.max(ra.top, rb.top);
              if (width < 4 || height < 4) continue;
              const smaller = Math.min(ra.width * ra.height, rb.width * rb.height);
              if (width * height < smaller / 4) continue;
              // Whichever is drawn on top where they meet covers the other there.
              const pageX = Math.max(ra.left, rb.left) + width / 2 + window.scrollX;
              const pageY = Math.max(ra.top, rb.top) + height / 2 + window.scrollY;
              window.scrollTo(Math.max(0, pageX - innerWidth / 2), Math.max(0, pageY - innerHeight / 2));
              const hit = document.elementFromPoint(pageX - window.scrollX, pageY - window.scrollY);
              window.scrollTo(0, 0);
              if (!hit) continue;
              if (a.contains(hit) && !b.contains(hit)) covered.push({ under: describe(b), over: describe(a), width, height });
              else if (b.contains(hit) && !a.contains(hit)) covered.push({ under: describe(a), over: describe(b), width, height });
            }
          }

          still.remove();
          return { screenWidth, pageWidth: root.scrollWidth, stickingOut, outOfReach, cutOff, covered };
        })()
        """;
}
