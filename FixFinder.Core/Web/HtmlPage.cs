using System.Text;
using System.Text.RegularExpressions;

namespace FixFinder.Core.Web;

/// <summary>An attribute as it is written in a tag: its name in lower case, its value - null when it is written with none - and its line.</summary>
public sealed record HtmlAttribute(string Name, string? Value, int Line)
{
    /// <summary>
    /// The attribute a framework's binding sets, when this is one - alt for Vue's :alt and v-bind:alt, and for Angular's [alt],
    /// [attr.alt] and bind-alt; for for Angular's [htmlFor] - whose value is worked out while the page runs, so is not known
    /// here. Null for an attribute written as itself.
    /// </summary>
    public string? Bound
    {
        get
        {
            var bound = Name switch
            {
                _ when Name.StartsWith("v-bind:", StringComparison.Ordinal) => VueModifiersOff(Name["v-bind:".Length..]),
                _ when Name.StartsWith(':') => VueModifiersOff(Name[1..]),
                _ when Name.StartsWith("[attr.", StringComparison.Ordinal) && Name.EndsWith(']') => Name["[attr.".Length..^1],
                _ when Name.StartsWith('[') && !Name.StartsWith("[(", StringComparison.Ordinal) && Name.EndsWith(']') => Name[1..^1],
                _ when Name.StartsWith("bind-attr.", StringComparison.Ordinal) => Name["bind-attr.".Length..],
                _ when Name.StartsWith("bind-", StringComparison.Ordinal) => Name["bind-".Length..],
                _ => null,
            };
            return bound == "htmlfor" ? "for" : bound is { Length: > 0 } ? bound : null;
        }
    }

    /// <summary>The event a framework's listener waits for, when this is one: click for Vue's @click and v-on:click, and Angular's (click) and on-click.</summary>
    public string? Listens =>
        Name.StartsWith('@') ? VueModifiersOff(Name[1..])
        : Name.StartsWith("v-on:", StringComparison.Ordinal) ? VueModifiersOff(Name["v-on:".Length..])
        : Name.StartsWith('(') && Name.EndsWith(')') && !Name.Contains('[') ? Name[1..^1]
        : Name.StartsWith("on-", StringComparison.Ordinal) ? Name["on-".Length..]
        : null;

    /// <summary>A Vue name with its modifiers taken off: click for click.prevent, value for value.prop.</summary>
    private static string VueModifiersOff(string name) => name.Split('.')[0];
}

/// <summary>
/// Whose template a page's text is: a page's own HTML, as a browser reads it; an Angular component's template, where an
/// element whose name HTML does not have - a component - may close itself with /&gt;; or a Vue component's, where any may.
/// </summary>
public enum TemplateSyntax
{
    Html,
    Angular,
    Vue,
}

/// <summary>
/// An element of a page, as its tags are written: its name in lower case - but as written for a Vue template's component,
/// whose name starts with a capital: Button is not HTML's button - its attributes, the line its start tag is on, the element
/// it is written inside, and the text written inside it.
/// </summary>
public sealed class HtmlElement
{
    private readonly StringBuilder _text = new();

    public required string Name { get; init; }

    public required IReadOnlyList<HtmlAttribute> Attributes { get; init; }

    public required int Line { get; init; }

    public HtmlElement? Parent { get; init; }

    public List<HtmlElement> Children { get; } = [];

    /// <summary>
    /// The blocks of an Angular template it is written inside that may not be drawn - @if (...) { }, @else { }, @case (...) { } -
    /// each by where in the template it starts.
    /// </summary>
    public IReadOnlyList<int> BlocksOnACondition { get; init; } = [];

    /// <summary>Whether its start tag ended with /&gt;.</summary>
    public bool WrittenSelfClosing { get; init; }

    /// <summary>The line of the end tag that closed it, when one did.</summary>
    public int? ClosedOnLine { get; internal set; }

    /// <summary>All the text written inside it, its children's included, with each character reference - &amp;nbsp; - read as the character it stands for.</summary>
    public string Text => System.Net.WebUtility.HtmlDecode(_text.ToString());

    internal void AddText(string text) => _text.Append(text);

    public bool Has(string attribute) => Attributes.Any(each => each.Name == attribute);

    /// <summary>Whether a framework's binding sets the attribute - :alt, [alt], [attr.alt] - to a value only known as the page runs.</summary>
    public bool Binds(string attribute) => Attributes.Any(each => each.Bound == attribute);

    /// <summary>Whether the attribute is there, written as itself or set by a framework's binding.</summary>
    public bool HasOrBinds(string attribute) => Has(attribute) || Binds(attribute);

    /// <summary>The value of the first attribute of that name - the one browsers keep - or null when it has none or is not there.</summary>
    public string? Attribute(string attribute) => Attributes.FirstOrDefault(each => each.Name == attribute)?.Value;

    public IEnumerable<HtmlElement> Ancestors()
    {
        for (var above = Parent; above is not null; above = above.Parent) yield return above;
    }

    public IEnumerable<HtmlElement> Descendants()
    {
        foreach (var child in Children)
        {
            yield return child;
            foreach (var below in child.Descendants()) yield return below;
        }
    }
}

/// <summary>
/// An element whose end tag is missing, and where the browser ended it instead: at another element's end tag, at a start tag
/// that ends it, or at the end of the file.
/// </summary>
/// <param name="EndedBy">The tag that ended it, as written - &lt;/section&gt; - or null at the end of the file.</param>
public sealed record NeverClosed(HtmlElement Element, string? EndedBy, int EndedOnLine);

/// <summary>An end tag with no element of its name open to close.</summary>
public sealed record ClosesNothing(string Name, int Line);

/// <summary>
/// A paragraph a block ended before the paragraph's own end tag: a p cannot hold a div, a list, a table or another p, so a
/// browser ends the paragraph where the block starts - and the &lt;/p&gt; written for it, finding no paragraph open, makes a
/// second one, empty.
/// </summary>
/// <param name="Block">The block that ended the paragraph, as named in its start tag: div.</param>
/// <param name="EndTagLine">The line of the &lt;/p&gt; that then found no paragraph open.</param>
public sealed record ParagraphEndedByABlock(HtmlElement Paragraph, string Block, int BlockLine, int EndTagLine);

/// <summary>
/// A page read as a browser reads its tags - start and end tags, attributes, comments, the doctype, and the text of script and
/// style elements left as it is - into the elements they make, with each end tag that is missing, and each that closes nothing.
/// </summary>
/// <remarks>
/// It follows the parts of the HTML standard's rules that decide which element a tag ends: elements that never have an end
/// tag (img, br, input); end tags HTML lets a page leave out, which the next tag or the end of the element around them
/// supplies (p, li, td, option); and the elements an end tag cannot reach past - a table, a cell - when it looks for the
/// element it closes. What it does not follow is how a browser then moves elements about to make a table or a link whole; so
/// the elements are as the page writes them, which is what a mistake in them is said in.
/// </remarks>
public sealed partial class HtmlPage
{
    /// <summary>Elements with no end tag at all.</summary>
    public static readonly IReadOnlySet<string> VoidElements = new HashSet<string>(StringComparer.Ordinal)
    {
        "area", "base", "br", "col", "embed", "hr", "img", "input", "link", "meta", "source", "track", "wbr", "param", "keygen",
    };

    /// <summary>
    /// The elements of the HTML standard's index of elements, with those it lists as obsolete that browsers still read - every
    /// name a page's own element can have; any other is a component or a custom element.
    /// </summary>
    public static readonly IReadOnlySet<string> HtmlElementNames = new HashSet<string>(StringComparer.Ordinal)
    {
        "a", "abbr", "address", "area", "article", "aside", "audio", "b", "base", "bdi", "bdo", "blockquote", "body", "br", "button",
        "canvas", "caption", "cite", "code", "col", "colgroup", "data", "datalist", "dd", "del", "details", "dfn", "dialog", "div", "dl",
        "dt", "em", "embed", "fieldset", "figcaption", "figure", "footer", "form", "h1", "h2", "h3", "h4", "h5", "h6", "head", "header",
        "hgroup", "hr", "html", "i", "iframe", "img", "input", "ins", "kbd", "label", "legend", "li", "link", "main", "map", "mark",
        "menu", "meta", "meter", "nav", "noscript", "object", "ol", "optgroup", "option", "output", "p", "picture", "pre", "progress",
        "q", "rp", "rt", "ruby", "s", "samp", "script", "search", "section", "select", "selectedcontent", "slot", "small", "source", "span",
        "strong", "style", "sub", "summary", "sup", "table", "tbody", "td", "template", "textarea", "tfoot", "th", "thead", "time",
        "title", "tr", "track", "u", "ul", "var", "video", "wbr",
        "acronym", "applet", "basefont", "bgsound", "big", "blink", "center", "dir", "font", "frame", "frameset", "image", "isindex",
        "keygen", "listing", "marquee", "menuitem", "multicol", "nextid", "nobr", "noembed", "noframes", "param", "plaintext", "rb",
        "rtc", "spacer", "strike", "tt", "xmp",
    };

    /// <summary>Elements whose end tag HTML lets a page leave out, which browsers supply without saying anything.</summary>
    private static readonly IReadOnlySet<string> EndTagMayBeLeftOut = new HashSet<string>(StringComparer.Ordinal)
    {
        "html", "head", "body", "p", "li", "dt", "dd", "option", "optgroup", "rb", "rp", "rt", "rtc", "tr", "td", "th", "thead",
        "tbody", "tfoot", "colgroup", "caption",
    };

    /// <summary>The elements whose start tag ends a p that is open.</summary>
    private static readonly IReadOnlySet<string> EndsAParagraph = new HashSet<string>(StringComparer.Ordinal)
    {
        "address", "article", "aside", "blockquote", "center", "details", "dialog", "dir", "div", "dl", "fieldset", "figcaption",
        "figure", "footer", "form", "h1", "h2", "h3", "h4", "h5", "h6", "header", "hgroup", "hr", "main", "menu", "nav", "ol", "p",
        "pre", "search", "section", "summary", "table", "ul", "listing", "plaintext", "xmp",
    };

    /// <summary>Elements an end tag looking for its element stops at: past one of these, the element is not open for it.</summary>
    private static readonly IReadOnlySet<string> ScopeEdges = new HashSet<string>(StringComparer.Ordinal)
    {
        "html", "table", "td", "th", "caption", "template", "object", "applet", "marquee", "svg", "math",
    };

    private static readonly IReadOnlySet<string> Headings = new HashSet<string>(StringComparer.Ordinal) { "h1", "h2", "h3", "h4", "h5", "h6" };

    /// <summary>
    /// The elements the HTML standard calls special: an end tag of any other element does not reach past one of them, and a
    /// list item or a definition does not end one open past one - but for address, div and p.
    /// </summary>
    private static readonly IReadOnlySet<string> Special = new HashSet<string>(StringComparer.Ordinal)
    {
        "address", "applet", "area", "article", "aside", "base", "basefont", "bgsound", "blockquote", "body", "br", "button", "caption",
        "center", "col", "colgroup", "dd", "details", "dir", "div", "dl", "dt", "embed", "fieldset", "figcaption", "figure", "footer",
        "form", "frame", "frameset", "h1", "h2", "h3", "h4", "h5", "h6", "head", "header", "hgroup", "hr", "html", "iframe", "img",
        "input", "keygen", "li", "link", "listing", "main", "marquee", "menu", "meta", "nav", "noembed", "noframes", "noscript",
        "object", "ol", "p", "param", "plaintext", "pre", "script", "search", "section", "select", "source", "style", "summary",
        "table", "tbody", "td", "template", "textarea", "tfoot", "th", "thead", "title", "tr", "track", "ul", "wbr", "xmp",
    };

    /// <summary>
    /// The formatting elements, whose end tag a browser makes work even from inside a block they hold, rebuilding the elements
    /// around it - so such an end tag still ends its element.
    /// </summary>
    private static readonly IReadOnlySet<string> Formatting = new HashSet<string>(StringComparer.Ordinal)
    {
        "a", "b", "big", "code", "em", "font", "i", "nobr", "s", "small", "strike", "strong", "tt", "u",
    };

    /// <summary>Elements whose text is read as it is, up to their own end tag, with nothing in it read as a tag.</summary>
    private static readonly IReadOnlySet<string> RawText = new HashSet<string>(StringComparer.Ordinal) { "script", "style", "textarea", "title", "xmp", "noembed" };

    private readonly List<HtmlElement> _elements = [];
    private readonly List<NeverClosed> _neverClosed = [];
    private readonly List<ClosesNothing> _closesNothing = [];
    private readonly List<ParagraphEndedByABlock> _paragraphsEndedByABlock = [];
    private readonly List<(HtmlElement Element, string Text, int Line, int Column)> _rawTexts = [];

    /// <summary>Every element, in the order the page writes them.</summary>
    public IReadOnlyList<HtmlElement> Elements => _elements;

    public IReadOnlyList<NeverClosed> NeverClosedElements => _neverClosed;

    public IReadOnlyList<ClosesNothing> EndTagsClosingNothing => _closesNothing;

    public IReadOnlyList<ParagraphEndedByABlock> ParagraphsEndedByABlock => _paragraphsEndedByABlock;

    /// <summary>Whose template the page was read as: a page's own HTML, or an Angular or a Vue component's.</summary>
    public TemplateSyntax Syntax { get; private set; }

    /// <summary>Whether the page's syntax lets this element close itself with /&gt;: any in a Vue template, one HTML does not have in an Angular one.</summary>
    public bool LetsCloseItself(string name) =>
        Syntax == TemplateSyntax.Vue || (Syntax == TemplateSyntax.Angular && (!HtmlElementNames.Contains(name) || NotKnownToAngular.Contains(name)));

    /// <summary>The obsolete elements Angular's compiler has no name for, so lets close themselves as it does a component.</summary>
    private static readonly IReadOnlySet<string> NotKnownToAngular = new HashSet<string>(StringComparer.Ordinal)
    {
        "acronym", "applet", "basefont", "bgsound", "big", "blink", "center", "image", "isindex", "multicol", "nextid", "nobr", "noembed",
        "noframes", "plaintext", "spacer", "strike", "tt", "xmp",
    };

    /// <summary>The line of &lt;!DOCTYPE html&gt;, when the page starts with one before its first element.</summary>
    public int? DoctypeLine { get; private set; }

    /// <summary>Whether the page is a whole one - it has an html, head or body tag - rather than a part of one, kept to be put in another.</summary>
    public bool IsWholePage => _elements.Any(element => element.Name is "html" or "head" or "body");

    /// <summary>The CSS of each style element, with the line and column it starts at.</summary>
    public IEnumerable<(string Css, int Line, int Column)> StyleSheets =>
        _rawTexts.Where(each => each.Element.Name == "style").Select(each => (each.Text, each.Line, each.Column));

    /// <summary>Whether the page runs a script of its own: a script element, or one it loads.</summary>
    public bool RunsScripts => _elements.Any(element => element.Name == "script" && element.Attribute("type")?.Trim().ToLowerInvariant() is null or "" or "module" or "text/javascript" or "application/javascript");

    public IEnumerable<HtmlElement> ElementsNamed(string name) => _elements.Where(element => element.Name == name);

    public static HtmlPage Read(IReadOnlyList<string> lines) => Read(lines, TemplateSyntax.Html);

    /// <summary>A page read as the template it is: Angular's and Vue's let a tag close itself with /&gt;, as HTML's does not.</summary>
    public static HtmlPage Read(IReadOnlyList<string> lines, TemplateSyntax syntax) => new Reader(string.Join("\n", lines), syntax).Read();

    /// <summary>The start of a block of an Angular template: @if (tasks.length) {, @else {, @for (task of tasks; track task.id) {.</summary>
    [GeneratedRegex(@"\G@(?<kind>if|else|switch|case|default|for|empty|defer|placeholder|loading|error)\b(?:[^(){}<@]|\((?:[^()]|\((?:[^()]|\([^()]*\))*\))*\))*\{")]
    private static partial Regex AngularBlock();

    /// <summary>Reads the page's text one tag at a time, keeping the elements open as a browser does.</summary>
    private sealed class Reader(string text, TemplateSyntax syntax)
    {
        private readonly HtmlPage _page = new();
        private readonly List<HtmlElement> _open = [];

        /// <summary>The blocks of an Angular template open here: where each starts, and whether it is one that may not be drawn.</summary>
        private readonly List<(int Start, bool MayNotBeDrawn)> _blocks = [];

        /// <summary>
        /// The paragraphs blocks' start tags ended, most recent last, each with the block that ended it: a &lt;/p&gt; that finds
        /// no paragraph open was written for the most recent of them whose parent is still open.
        /// </summary>
        private readonly List<(HtmlElement Paragraph, string Block, int Line)> _paragraphsEndedByBlocks = [];
        private int _at;
        private int _line = 1;

        public HtmlPage Read()
        {
            _page.Syntax = syntax;
            var textStart = 0;

            while (_at < text.Length)
            {
                if (text[_at] != '<')
                {
                    if (syntax == TemplateSyntax.Angular && ReadsAngularsOwn()) continue;
                    Advance(1);
                    continue;
                }

                if (textStart < _at) AddText(text[textStart.._at]);

                if (StartsWith("<!--")) SkipPast("-->", 4);
                else if (StartsWithIgnoringCase("<!doctype")) ReadDoctype();
                else if (StartsWith("<!") || StartsWith("<?")) SkipPast(">", 2);
                else if (StartsWith("</") && _at + 2 < text.Length && char.IsAsciiLetter(text[_at + 2])) ReadEndTag();
                else if (_at + 1 < text.Length && char.IsAsciiLetter(text[_at + 1])) ReadStartTag();
                else Advance(1);

                textStart = _at;
            }

            if (textStart < _at) AddText(text[textStart..]);

            // At the end of the file, every element still open that needs an end tag of its own never had one.
            foreach (var element in _open.AsEnumerable().Reverse())
                if (!EndTagMayBeLeftOut.Contains(element.Name)) _page._neverClosed.Add(new NeverClosed(element, null, _line));

            return _page;
        }

        /// <summary>Reads past what only an Angular template has in its text: {{ a value }}, and the start or the end of a block.</summary>
        private bool ReadsAngularsOwn()
        {
            if (StartsWith("{{"))
            {
                SkipPast("}}", 2);
                return true;
            }

            if (text[_at] == '@' && AngularBlock().Match(text, _at) is { Success: true } block)
            {
                _blocks.Add((_at, block.Groups["kind"].Value is not ("for" or "switch")));
                Advance(block.Length);
                return true;
            }

            if (text[_at] != '}' || _blocks.Count == 0) return false;

            _blocks.RemoveAt(_blocks.Count - 1);
            Advance(1);
            return true;
        }

        private void AddText(string written)
        {
            foreach (var element in _open) element.AddText(written);
        }

        private bool StartsWith(string what) => string.CompareOrdinal(text, _at, what, 0, what.Length) == 0;

        private bool StartsWithIgnoringCase(string what) =>
            _at + what.Length <= text.Length && string.Compare(text, _at, what, 0, what.Length, StringComparison.OrdinalIgnoreCase) == 0;

        private void Advance(int count)
        {
            for (var step = 0; step < count && _at < text.Length; step++)
            {
                if (text[_at] == '\n') _line++;
                _at++;
            }
        }

        private void SkipPast(string end, int from)
        {
            Advance(from);
            var found = text.IndexOf(end, _at, StringComparison.Ordinal);
            Advance(found < 0 ? text.Length - _at : found - _at + end.Length);
        }

        private void ReadDoctype()
        {
            if (_page._elements.Count == 0 && _page.DoctypeLine is null) _page.DoctypeLine = _line;
            SkipPast(">", 2);
        }

        private string ReadName()
        {
            var start = _at;
            while (_at < text.Length && !char.IsWhiteSpace(text[_at]) && text[_at] is not ('/' or '>')) Advance(1);
            var written = text[start.._at];
            return syntax == TemplateSyntax.Vue && char.IsAsciiLetterUpper(written[0]) ? written : written.ToLowerInvariant();
        }

        private void SkipSpaces()
        {
            while (_at < text.Length && char.IsWhiteSpace(text[_at])) Advance(1);
        }

        private void ReadStartTag()
        {
            var tagLine = _line;
            Advance(1);
            var name = ReadName();
            var attributes = new List<HtmlAttribute>();
            var selfClosing = false;

            while (_at < text.Length)
            {
                SkipSpaces();
                if (_at >= text.Length) break;
                if (text[_at] == '>')
                {
                    Advance(1);
                    break;
                }

                if (text[_at] == '/')
                {
                    Advance(1);
                    if (_at < text.Length && text[_at] == '>')
                    {
                        selfClosing = true;
                        Advance(1);
                        break;
                    }

                    continue;
                }

                var attributeLine = _line;
                var nameStart = _at;
                Advance(1);
                while (_at < text.Length && !char.IsWhiteSpace(text[_at]) && text[_at] is not ('/' or '>' or '=')) Advance(1);
                var attributeName = text[nameStart.._at].ToLowerInvariant();
                SkipSpaces();
                string? value = null;

                if (_at < text.Length && text[_at] == '=')
                {
                    Advance(1);
                    SkipSpaces();
                    if (_at < text.Length && text[_at] is '"' or '\'')
                    {
                        var quote = text[_at];
                        Advance(1);
                        var valueStart = _at;
                        var close = text.IndexOf(quote, _at);
                        Advance(close < 0 ? text.Length - _at : close - _at);
                        value = text[valueStart.._at];
                        Advance(1);
                    }
                    else
                    {
                        var valueStart = _at;
                        while (_at < text.Length && !char.IsWhiteSpace(text[_at]) && text[_at] != '>') Advance(1);
                        value = text[valueStart.._at];
                    }
                }

                // A browser reads &amp; and &#x2d; in a value as the characters they stand for - & and - - before anything uses it.
                attributes.Add(new HtmlAttribute(attributeName, value is null ? null : System.Net.WebUtility.HtmlDecode(value), attributeLine));
            }

            Start(name, attributes, tagLine, selfClosing);
        }

        private void Start(string name, List<HtmlAttribute> attributes, int line, bool selfClosing)
        {
            var insideForeign = _open.Any(open => open.Name is "svg" or "math");

            if (!insideForeign) EndWhatThisStartEnds(name, line);

            var element = new HtmlElement
            {
                Name = name, Attributes = attributes, Line = line, Parent = _open.LastOrDefault(), WrittenSelfClosing = selfClosing,
                BlocksOnACondition = _blocks.Where(block => block.MayNotBeDrawn).Select(block => block.Start).ToList(),
            };
            element.Parent?.Children.Add(element);
            _page._elements.Add(element);

            // In SVG and MathML a / at the end of a tag closes it; in HTML it is ignored, so a div written <div/> is left open. A
            // Vue template closes any element written so, and an Angular one an element HTML does not have - a component.
            if (VoidElements.Contains(name) || selfClosing && (insideForeign || name is "svg" or "math" || ClosesItself(name))) return;

            _open.Add(element);

            if (RawText.Contains(name)) ReadRawText(element);
        }

        private bool ClosesItself(string name) => _page.LetsCloseItself(name);

        /// <summary>The text of a script, style, textarea or title, up to its own end tag, which closes it.</summary>
        private void ReadRawText(HtmlElement element)
        {
            var startLine = _line;
            var startColumn = _at - (text.LastIndexOf('\n', Math.Max(0, _at - 1)) + 1);
            var start = _at;
            var close = start;

            while (true)
            {
                close = text.IndexOf("</" + element.Name, close, StringComparison.OrdinalIgnoreCase);
                if (close < 0) break;
                var after = close + 2 + element.Name.Length;
                if (after >= text.Length || char.IsWhiteSpace(text[after]) || text[after] is '>' or '/') break;
                close = after;
            }

            var end = close < 0 ? text.Length : close;
            var inside = text[start..end];
            Advance(end - start);
            element.AddText(inside);
            foreach (var open in _open.Where(open => open != element)) open.AddText(inside);
            _page._rawTexts.Add((element, inside, startLine, startColumn));

            if (close >= 0) ReadEndTag();
        }

        /// <summary>
        /// What a start tag ends before it begins: an open p for a block that cannot be inside one, the list item before the
        /// next, the definition before the next, an option before the next, the cell or row before the next, and a heading
        /// left open when the next begins.
        /// </summary>
        private void EndWhatThisStartEnds(string name, int line)
        {
            // A page with no doctype is drawn in quirks mode, where a table does not end the paragraph it is written in.
            if (EndsAParagraph.Contains(name) && !(name == "table" && _page.DoctypeLine is null))
            {
                // Remembered, so that a </p> written for the paragraph further on is known to have been meant for it.
                if (OpenInScope("p", ScopeEdges.Append("button")) is { } paragraph) _paragraphsEndedByBlocks.Add((paragraph, name, line));
                EndOpenInScope("p", name, line, ScopeEdges.Append("button"));
            }

            if (name == "li") EndOpenItem(["li"], name, line);
            if (name is "dt" or "dd") EndOpenItem(["dt", "dd"], name, line);

            if (name is "option" or "optgroup" && TopIs("option")) EndTop(name, line);
            if (name == "optgroup" && TopIs("optgroup")) EndTop(name, line);

            // A cell, a row or a part of a table ends the cell, the row and the part before it.
            if (name is "td" or "th" or "tr" or "tbody" or "thead" or "tfoot")
            {
                if (TopIs("td") || TopIs("th")) EndTop(name, line);
                if (name is not ("td" or "th") && TopIs("tr")) EndTop(name, line);
                if (name is "tbody" or "thead" or "tfoot" && (TopIs("tbody") || TopIs("thead") || TopIs("tfoot"))) EndTop(name, line);
            }

            // A heading started while one is open ends it: browsers do not put one heading inside another.
            if (Headings.Contains(name) && _open.LastOrDefault() is { } top && Headings.Contains(top.Name))
            {
                _open.RemoveAt(_open.Count - 1);
                _page._neverClosed.Add(new NeverClosed(top, $"<{name}>", line));
            }
        }

        private bool TopIs(string name) => _open.Count > 0 && _open[^1].Name == name;

        private void EndTop(string startedBy, int line)
        {
            var top = _open[^1];
            _open.RemoveAt(_open.Count - 1);
            if (!EndTagMayBeLeftOut.Contains(top.Name)) _page._neverClosed.Add(new NeverClosed(top, $"<{startedBy}>", line));
        }

        /// <summary>The nearest open element of that name a tag can reach, below the first of the edges - or null when none can be reached.</summary>
        private HtmlElement? OpenInScope(string name, IEnumerable<string> edges)
        {
            var stops = edges.ToHashSet(StringComparer.Ordinal);
            for (var index = _open.Count - 1; index >= 0; index--)
            {
                if (_open[index].Name == name) return _open[index];
                if (stops.Contains(_open[index].Name)) return null;
            }

            return null;
        }

        /// <summary>Ends the nearest open element of that name the start tag can reach, and every element opened inside it.</summary>
        private void EndOpenInScope(string name, string startedBy, int line, IEnumerable<string> edges)
        {
            var stops = edges.ToHashSet(StringComparer.Ordinal);
            for (var index = _open.Count - 1; index >= 0; index--)
            {
                if (_open[index].Name == name)
                {
                    PopTo(index, $"<{startedBy}>", line);
                    return;
                }

                if (stops.Contains(_open[index].Name)) return;
            }
        }

        /// <summary>
        /// Ends the list item - or definition - a new one follows: the nearest open one, unless a special element other than
        /// address, div or p is open inside it, as then the new one is inside that element instead.
        /// </summary>
        private void EndOpenItem(string[] names, string startedBy, int line)
        {
            for (var index = _open.Count - 1; index >= 0; index--)
            {
                if (names.Contains(_open[index].Name))
                {
                    PopTo(index, $"<{startedBy}>", line);
                    return;
                }

                if (Special.Contains(_open[index].Name) && _open[index].Name is not ("address" or "div" or "p")) return;
            }
        }

        private void ReadEndTag()
        {
            var tagLine = _line;
            Advance(2);
            var name = ReadName();
            SkipPast(">", 0);

            // An end tag for an element with none - </br>, </img> - is not an element's end; nor do </body> and </html> close
            // anything: browsers keep reading what comes after them into the body.
            if (VoidElements.Contains(name) || name is "body" or "html") return;

            // Which open element it ends: any heading, for a heading's end tag; one of its own name otherwise.
            Func<HtmlElement, bool> ends = Headings.Contains(name) ? open => Headings.Contains(open.Name) : open => open.Name == name;

            // How far down it looks: past a table, a cell and the like for a special element's end tag - and for a list
            // item's, past a list, for a paragraph's, past a button; past any special element for any other - but a formatting
            // element's end tag, which a browser makes work from inside a block, ends its element there too.
            IReadOnlySet<string> stops = name switch
            {
                "li" => ScopeEdges.Concat(["ul", "ol"]).ToHashSet(StringComparer.Ordinal),
                "p" => ScopeEdges.Append("button").ToHashSet(StringComparer.Ordinal),
                _ when ScopeEdges.Contains(name) => new HashSet<string>(StringComparer.Ordinal) { "html", "template" },
                _ when Special.Contains(name) => ScopeEdges,
                _ => Special,
            };

            for (var index = _open.Count - 1; index >= 0; index--)
            {
                if (ends(_open[index]))
                {
                    PopTo(index + 1, $"</{name}>", tagLine);
                    var closed = _open[index];
                    closed.ClosedOnLine = tagLine;
                    _open.RemoveAt(index);
                    if (closed.Name != name) _page._neverClosed.Add(new NeverClosed(closed, $"</{name}>", tagLine));
                    return;
                }

                if (stops.Contains(_open[index].Name))
                {
                    if (Formatting.Contains(name) && _open.FindLastIndex(index, open => open.Name == name) is var deeper and >= 0)
                    {
                        _open[deeper].ClosedOnLine = tagLine;
                        _open.RemoveAt(deeper);
                        return;
                    }

                    break;
                }
            }

            // A </p> with no p open makes an empty paragraph. After a block ended one, it is the end tag written for that one -
            // unless the element that paragraph was in has closed since, as then no </p> here could be meant for it.
            while (name == "p" && _paragraphsEndedByBlocks.Count > 0)
            {
                var ended = _paragraphsEndedByBlocks[^1];
                _paragraphsEndedByBlocks.RemoveAt(_paragraphsEndedByBlocks.Count - 1);
                if (ended.Paragraph.Parent is { } around && !_open.Contains(around)) continue;

                _page._paragraphsEndedByABlock.Add(new ParagraphEndedByABlock(ended.Paragraph, ended.Block, ended.Line, tagLine));
                return;
            }

            _page._closesNothing.Add(new ClosesNothing(name, tagLine));
        }

        /// <summary>Ends every element open from <paramref name="index"/> up, each that needed an end tag of its own said to have had none.</summary>
        private void PopTo(int index, string endedBy, int line)
        {
            for (var top = _open.Count - 1; top >= index; top--)
            {
                var element = _open[top];
                _open.RemoveAt(top);
                if (!EndTagMayBeLeftOut.Contains(element.Name)) _page._neverClosed.Add(new NeverClosed(element, endedBy, line));
            }
        }
    }
}
