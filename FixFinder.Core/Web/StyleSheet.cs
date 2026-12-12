using System.Text;

namespace FixFinder.Core.Web;

/// <summary>
/// A declaration as it is written: its property in lower case, its value without !important, whether it was marked
/// !important, the line it starts on, and the text as written. <paramref name="HasColon"/> is false for text with no colon -
/// <c>color red</c> - which is no declaration a browser reads.
/// </summary>
public sealed record CssDeclaration(string Property, string Value, bool Important, int Line, string Written, bool HasColon)
{
    /// <summary>Whether it is a custom property - --name - whose value can be anything at all.</summary>
    public bool IsCustom => Property.StartsWith("--", StringComparison.Ordinal);

    /// <summary>Whether it is a browser's own, prefixed property: -webkit-, -moz-, -ms-, -o-.</summary>
    public bool IsPrefixed => Property.StartsWith('-') && !IsCustom;
}

/// <summary>What a block of declarations is for: elements a selector picks, a step of an animation, or an at-rule's own settings.</summary>
public enum CssRuleKind { Style, Keyframe, Descriptors }

/// <summary>
/// A rule: its selector - or, for a keyframe or an at-rule's settings, what is written before its { - the line that is on, the
/// at-rules it is inside (@media screen and (max-width: 600px)), the rule it is nested in, and its declarations.
/// </summary>
public sealed class CssRule
{
    public required string Selector { get; init; }

    public required int Line { get; init; }

    public required CssRuleKind Kind { get; init; }

    /// <summary>The at-rules it is inside, outermost first, each as written: @media (max-width: 600px).</summary>
    public required IReadOnlyList<string> Inside { get; init; }

    public CssRule? NestedIn { get; init; }

    public List<CssDeclaration> Declarations { get; } = [];

    /// <summary>Whether the rule is inside a @media rule.</summary>
    public bool IsInMedia => Inside.Any(atRule => atRule.StartsWith("@media", StringComparison.OrdinalIgnoreCase));

    /// <summary>The line its } is on, or null when it is never closed.</summary>
    public int? ClosedOnLine { get; internal set; }

    /// <summary>Whether a browser drops the whole rule, as a } that closed nothing is read as part of its selector.</summary>
    public bool DroppedForStrayBrace { get; internal set; }
}

/// <summary>A } at the top of a stylesheet that closes nothing, and the rule it spoils: browsers read the } as part of that rule's selector.</summary>
public sealed record StrayCloseBrace(int Line, CssRule? Spoiled);

/// <summary>A { that is never closed, and the first rule written after it, which browsers read as inside it.</summary>
public sealed record UnclosedBlock(string Opener, int Line, CssRule? FirstInside, int? FirstDeclarationAfterLine);

/// <summary>
/// A url(...) or an @import, with the address it names and its line - and, for one of several a browser chooses between,
/// the number of their group: a font's src lists formats to try in turn, and image-set() images for different screens.
/// </summary>
public sealed record CssReference(string Address, int Line, int? Alternatives = null);

/// <summary>
/// A stylesheet read as a browser reads one - rules, at-rules and declarations, with comments, text in quotes and url(...)
/// kept whole - and each brace that is never closed or closes nothing.
/// </summary>
/// <remarks>
/// The rules are those of CSS Syntax Module Level 3: a } at the top of a stylesheet is read as part of the next rule's
/// selector, which spoils it; a { that the stylesheet never closes is closed at its end, so what is written after it is read
/// as inside it; a declaration runs to its ; - so one that is missing joins two declarations into one value - and a rule
/// inside a rule is a nested rule. The at-rules whose blocks hold rules (@media, @supports, @layer, @container, @scope,
/// @document, @starting-style) are read into; @keyframes holds the steps of an animation; and @font-face, @page,
/// @counter-style, @property and the like hold settings of their own, not properties.
/// </remarks>
public sealed class StyleSheet
{
    private static readonly IReadOnlySet<string> AtRulesOfRules = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "media", "supports", "layer", "container", "scope", "document", "-moz-document", "starting-style",
    };

    private static readonly IReadOnlySet<string> AtRulesOfSteps = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "keyframes", "-webkit-keyframes", "-moz-keyframes", "-o-keyframes",
    };

    private readonly List<CssRule> _rules = [];
    private readonly List<StrayCloseBrace> _strayBraces = [];
    private readonly List<UnclosedBlock> _unclosed = [];
    private readonly List<CssReference> _references = [];

    /// <summary>Every rule, nested ones included, in the order they are written.</summary>
    public IReadOnlyList<CssRule> Rules => _rules;

    public IReadOnlyList<StrayCloseBrace> StrayCloseBraces => _strayBraces;

    public IReadOnlyList<UnclosedBlock> UnclosedBlocks => _unclosed;

    /// <summary>Every address the stylesheet names: each @import, and each url(...).</summary>
    public IReadOnlyList<CssReference> References => _references;

    /// <summary>Every declaration of every style rule, with the rule it is in.</summary>
    public IEnumerable<(CssRule Rule, CssDeclaration Declaration)> StyleDeclarations =>
        _rules.Where(rule => rule.Kind != CssRuleKind.Descriptors).SelectMany(rule => rule.Declarations.Select(declaration => (rule, declaration)));

    /// <summary>A stylesheet, or a style element's text starting on <paramref name="firstLine"/>.</summary>
    public static StyleSheet Read(string css, int firstLine = 1) => new Reader(css, firstLine).ReadSheet();

    /// <summary>The declarations of a style attribute, read as one rule whose selector is the element it is on.</summary>
    public static StyleSheet ReadDeclarations(string declarations, int line, string element) => new Reader(declarations, line).ReadAttribute(element);

    private sealed class Reader(string css, int firstLine)
    {
        private readonly StyleSheet _sheet = new();
        private readonly string _text = Blanked(css);
        private int _at;
        private int _line = firstLine;

        /// <summary>The CSS with each comment's characters turned to spaces - its line ends kept - so nothing in one is read.</summary>
        private static string Blanked(string css)
        {
            var blanked = new StringBuilder(css.Length);
            var index = 0;
            while (index < css.Length)
            {
                if (css[index] is '"' or '\'')
                {
                    var quote = css[index];
                    blanked.Append(quote);
                    index++;
                    while (index < css.Length && css[index] != quote && css[index] != '\n')
                    {
                        if (css[index] == '\\' && index + 1 < css.Length)
                        {
                            blanked.Append(css[index]).Append(css[index + 1]);
                            index += 2;
                            continue;
                        }

                        blanked.Append(css[index++]);
                    }

                    if (index < css.Length && css[index] == quote) blanked.Append(css[index++]);
                    continue;
                }

                if (css[index] == '/' && index + 1 < css.Length && css[index + 1] == '*')
                {
                    var end = css.IndexOf("*/", index + 2, StringComparison.Ordinal);
                    var stop = end < 0 ? css.Length : end + 2;
                    for (; index < stop; index++) blanked.Append(css[index] == '\n' ? '\n' : ' ');
                    continue;
                }

                blanked.Append(css[index++]);
            }

            return blanked.ToString();
        }

        public StyleSheet ReadSheet()
        {
            ReadRules([], null, top: true);
            return _sheet;
        }

        public StyleSheet ReadAttribute(string element)
        {
            var rule = new CssRule { Selector = element, Line = _line, Kind = CssRuleKind.Style, Inside = [] };
            _sheet._rules.Add(rule);
            ReadDeclarationsInto(rule, [], untilEnd: true);
            return _sheet;
        }

        private void Step()
        {
            if (_text[_at] == '\n') _line++;
            _at++;
        }

        private void SkipSpaces()
        {
            while (_at < _text.Length && char.IsWhiteSpace(_text[_at])) Step();
        }

        /// <summary>
        /// Reads up to the first of <paramref name="stops"/> outside brackets and quotes - or the end - and gives back what it read
        /// and the character it stopped at, which is not read.
        /// </summary>
        private (string Read, char Stopped) ReadUntil(string stops)
        {
            var start = _at;
            var depth = 0;

            while (_at < _text.Length)
            {
                var character = _text[_at];

                if (character is '"' or '\'')
                {
                    Step();
                    while (_at < _text.Length && _text[_at] != character && _text[_at] != '\n')
                    {
                        if (_text[_at] == '\\' && _at + 1 < _text.Length) Step();
                        Step();
                    }

                    if (_at < _text.Length && _text[_at] == character) Step();
                    continue;
                }

                if (character is '(' or '[') depth++;
                else if (character is ')' or ']' && depth > 0) depth--;
                else if (depth == 0 && stops.Contains(character)) return (_text[start.._at], character);

                Step();
            }

            return (_text[start.._at], '\0');
        }

        /// <summary>Reads rules until the } that closes the block they are in - or, at the top, the end of the stylesheet.</summary>
        /// <returns>Whether a } closed the block.</returns>
        private bool ReadRules(IReadOnlyList<string> inside, CssRule? nestedIn, bool top, CssRuleKind kind = CssRuleKind.Style)
        {
            while (true)
            {
                SkipSpaces();
                if (_at >= _text.Length) return false;

                if (_text[_at] == '}')
                {
                    if (!top)
                    {
                        Step();
                        return true;
                    }

                    // A } at the top closes nothing: CSS reads it into the next rule's selector, and drops that rule.
                    var braceLine = _line;
                    Step();
                    var spoiled = ReadRule(inside, nestedIn, kind);
                    if (spoiled is not null) spoiled.DroppedForStrayBrace = true;
                    _sheet._strayBraces.Add(new StrayCloseBrace(braceLine, spoiled));
                    continue;
                }

                if (_text[_at] == '@')
                {
                    ReadAtRule(inside, nestedIn);
                    continue;
                }

                if (_text[_at] == ';')
                {
                    Step();
                    continue;
                }

                ReadRule(inside, nestedIn, kind);
            }
        }

        /// <summary>A rule: its selector, up to its {, and its block. Null when the stylesheet ends before a { - nothing a browser keeps.</summary>
        private CssRule? ReadRule(IReadOnlyList<string> inside, CssRule? nestedIn, CssRuleKind kind)
        {
            SkipSpaces();
            var line = _line;
            var (selector, stopped) = ReadUntil("{");
            if (stopped != '{') return null;

            var rule = new CssRule { Selector = Normalised(selector), Line = line, Kind = kind, Inside = inside, NestedIn = nestedIn };
            _sheet._rules.Add(rule);
            var openLine = _line;
            Step();
            ReadDeclarationsInto(rule, inside, untilEnd: false, openLine);
            return rule;
        }

        private void ReadAtRule(IReadOnlyList<string> inside, CssRule? nestedIn)
        {
            var line = _line;
            Step();
            var nameStart = _at;
            while (_at < _text.Length && (char.IsAsciiLetterOrDigit(_text[_at]) || _text[_at] == '-')) Step();
            var name = _text[nameStart.._at];
            var (prelude, stopped) = ReadUntil(";{}");
            var written = Normalised($"@{name} {prelude}");

            if (name.Equals("import", StringComparison.OrdinalIgnoreCase) && Address(prelude) is { } imported)
                _sheet._references.Add(new CssReference(imported, line));
            else
                AddUrls(prelude, line);

            if (stopped != '{')
            {
                if (stopped == ';') Step();
                return;
            }

            var openLine = _line;
            Step();

            // Inside a rule - CSS Nesting - @media and the like hold declarations for the rule's own elements, and rules nested in it.
            if (AtRulesOfRules.Contains(name) && nestedIn is not null)
            {
                var forTheSameElements = new CssRule { Selector = nestedIn.Selector, Line = line, Kind = nestedIn.Kind, Inside = [.. inside, written], NestedIn = nestedIn };
                _sheet._rules.Add(forTheSameElements);
                ReadDeclarationsInto(forTheSameElements, [.. inside, written], untilEnd: false, openLine, opener: written);
                return;
            }

            if (AtRulesOfRules.Contains(name))
            {
                var startedAt = _sheet._rules.Count;
                if (!ReadRules([.. inside, written], nestedIn, top: false)) Unclosed(written, openLine, startedAt);
                return;
            }

            if (AtRulesOfSteps.Contains(name))
            {
                var startedAt = _sheet._rules.Count;
                if (!ReadRules([.. inside, written], nestedIn, top: false, CssRuleKind.Keyframe)) Unclosed(written, openLine, startedAt);
                return;
            }

            var settings = new CssRule { Selector = written, Line = line, Kind = CssRuleKind.Descriptors, Inside = inside, NestedIn = nestedIn };
            _sheet._rules.Add(settings);
            ReadDeclarationsInto(settings, inside, untilEnd: false, openLine);
        }

        /// <summary>
        /// The declarations of a block, up to its } - and the rules nested in it. A declaration runs to its ; or the block's },
        /// and a { before either makes it the selector of a nested rule.
        /// </summary>
        /// <param name="opener">What is written before the block's {, when it is not the rule's selector: a nested @media's prelude.</param>
        private void ReadDeclarationsInto(CssRule rule, IReadOnlyList<string> inside, bool untilEnd, int openLine = 0, string? opener = null)
        {
            var startedAt = _sheet._rules.Count;
            var firstDeclarationLine = (int?)null;

            while (true)
            {
                SkipSpaces();
                if (_at >= _text.Length)
                {
                    if (!untilEnd) Unclosed(opener ?? rule.Selector, openLine, startedAt, firstDeclarationLine, rule);
                    return;
                }

                var character = _text[_at];
                if (character == '}' && !untilEnd)
                {
                    rule.ClosedOnLine = _line;
                    Step();
                    return;
                }

                if (character == ';')
                {
                    Step();
                    continue;
                }

                if (character == '@' && !untilEnd)
                {
                    ReadAtRule(inside, rule);
                    continue;
                }

                var line = _line;
                var (written, stopped) = ReadUntil(untilEnd ? ";" : ";{}");

                if (stopped == '{')
                {
                    var nested = new CssRule { Selector = Normalised(written), Line = line, Kind = rule.Kind, Inside = inside, NestedIn = rule };
                    _sheet._rules.Add(nested);
                    var nestedOpen = _line;
                    Step();
                    ReadDeclarationsInto(nested, inside, untilEnd: false, nestedOpen);
                    continue;
                }

                if (written.Trim().Length > 0)
                {
                    var declaration = Declaration(written, line);
                    rule.Declarations.Add(declaration);
                    firstDeclarationLine ??= line;
                    // A browser takes the first of a font's files it can use, and one of image-set()'s - not every one.
                    var choosesOne = rule.Kind == CssRuleKind.Descriptors && declaration.Property == "src" ||
                                     declaration.Value.Contains("image-set(", StringComparison.OrdinalIgnoreCase);
                    AddUrls(declaration.Value, line, choosesOne ? ++_alternativeGroups : null);
                }

                if (stopped == ';') Step();
            }
        }

        /// <summary>A block the stylesheet never closes, and the first rule - or declaration - written after its opening, read as inside it.</summary>
        private void Unclosed(string opener, int line, int rulesBefore, int? firstDeclarationLine = null, CssRule? self = null)
        {
            var firstInside = _sheet._rules.Skip(rulesBefore).FirstOrDefault(each => each != self);
            _sheet._unclosed.Add(new UnclosedBlock(opener, line, firstInside, firstDeclarationLine));
        }

        private static CssDeclaration Declaration(string written, int line)
        {
            var text = written.Trim();
            var colon = text.IndexOf(':');
            if (colon < 0) return new CssDeclaration(text.ToLowerInvariant(), "", false, line, text, false);

            var property = text[..colon].Trim();
            var value = text[(colon + 1)..].Trim();
            var important = false;

            var bang = value.LastIndexOf('!');
            if (bang >= 0 && value[(bang + 1)..].Trim().Equals("important", StringComparison.OrdinalIgnoreCase))
            {
                important = true;
                value = value[..bang].TrimEnd();
            }

            return new CssDeclaration(property.StartsWith("--", StringComparison.Ordinal) ? property : property.ToLowerInvariant(), value, important, line, text, true);
        }

        private int _alternativeGroups;

        private void AddUrls(string text, int line, int? alternatives = null)
        {
            var from = 0;
            while (true)
            {
                var url = text.IndexOf("url(", from, StringComparison.OrdinalIgnoreCase);
                if (url < 0) return;
                var close = text.IndexOf(')', url);
                if (close < 0) return;
                var address = text[(url + 4)..close].Trim().Trim('"', '\'').Trim();
                var linesBefore = text[..url].Count(character => character == '\n');
                if (address.Length > 0) _sheet._references.Add(new CssReference(address, line + linesBefore, alternatives));
                from = close + 1;
            }
        }

        /// <summary>The address of an @import: in quotes, or in url(...).</summary>
        private static string? Address(string prelude)
        {
            var text = prelude.Trim();
            if (text.StartsWith("url(", StringComparison.OrdinalIgnoreCase) && text.IndexOf(')') is var close and > 4)
                return text[4..close].Trim().Trim('"', '\'').Trim();
            if (text.Length > 1 && text[0] is '"' or '\'' && text.IndexOf(text[0], 1) is var end and > 0) return text[1..end];
            return null;
        }

        /// <summary>A selector or prelude with its runs of spaces and line ends made one space.</summary>
        private static string Normalised(string written) => string.Join(' ', written.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
    }
}
