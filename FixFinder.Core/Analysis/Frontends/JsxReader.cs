namespace FixFinder.Core.Analysis.Frontends;

/// <summary>One attribute of a JSX element: its name - none for a spread, {...props} - where it is, and the text of a quoted value.</summary>
public sealed record JsxAttribute(string? Name, int Line, int Column, string? QuotedValue, bool IsSpread, bool HasExpression);

/// <summary>
/// One JSX element or fragment as written: its name - empty for a fragment, &lt;&gt; - where its &lt; is, where its name is, its
/// attributes and the elements inside it, and the offsets of its first and last characters.
/// </summary>
public sealed class JsxElement
{
    public required string Name { get; init; }
    public required int Line { get; init; }
    public required int Column { get; init; }
    public required int NameLine { get; init; }
    public required int NameColumn { get; init; }
    public required int Start { get; init; }
    public int End { get; internal set; }
    public bool IsSelfClosing { get; internal set; }

    /// <summary>Whether its opening tag was written to its end, the &gt; or /&gt;.</summary>
    public bool OpeningTagEnded { get; internal set; }

    /// <summary>Whether its &lt; was written in another element's text, where JSX reads every &lt; as a tag's.</summary>
    public bool WrittenInText { get; init; }
    public JsxElement? Parent { get; init; }
    public List<JsxAttribute> Attributes { get; } = [];
    public List<JsxElement> Children { get; } = [];

    public bool IsFragment => Name.Length == 0;

    /// <summary>
    /// Whether the name is a value of the program's - a component, Card or menu.Item - rather than an element of the page's,
    /// div or svg:rect: JSX takes a name starting with a capital, or with a dot in it, as one.
    /// </summary>
    public bool IsComponent => Name.Length > 0 && !Name.Contains(':') && (char.IsUpper(Name[0]) || Name[0] is '_' or '$' || Name.Contains('.'));
}

/// <summary>
/// A mistake in a file's JSX, said in the words TypeScript's compiler uses, with its error's number and where it puts it, and
/// the element it is in.
/// </summary>
public sealed record JsxProblem(string Code, string Message, int Line, int Column, JsxElement? Element)
{
    /// <summary>The closing tag the problem is about, as its name was written - &lt;/h2&gt; - and its line; none at the file's end.</summary>
    public string? Closing { get; init; }
    public int? ClosingLine { get; init; }

    /// <summary>For two elements side by side, the second.</summary>
    public JsxElement? Beside { get; init; }

    /// <summary>For a sign written in text, the sign: &gt; or }.</summary>
    public char? Sign { get; init; }

    /// <summary>What was written where JSX takes something else - none when the file ends there.</summary>
    public char? Found { get; init; }

    /// <summary>For a mistake in an attribute's value, the attribute's name.</summary>
    public string? Attribute { get; init; }

    /// <summary>The offset of the &lt; that started the tag the problem is in.</summary>
    public int? LessThanAt { get; init; }

    /// <summary>Whether that &lt; was written straight after a lone =, as =&lt; - less than or equal written the wrong way round.</summary>
    public bool LessThanAfterEquals { get; init; }

    /// <summary>Whether no name follows the &lt;, written in the element's text, where a tag's name must come.</summary>
    public bool NoName { get; init; }

    /// <summary>A tag's name written ending in a dot, menu. - none for any other problem.</summary>
    public string? NameEndingInDot { get; init; }
}

/// <summary>What was read of a file's JSX: each JSX expression, the first problem in each, and the file as JavaScript.</summary>
public sealed class JsxRead
{
    /// <summary>Each JSX expression's outermost element, in the order written - those inside another's {} included.</summary>
    public required IReadOnlyList<JsxElement> Expressions { get; init; }

    /// <summary>
    /// Whether a tag was written in it to its end - &lt;p&gt;, &lt;Card /&gt;, &lt;&gt; - which a &lt; JavaScript cannot read, as in
    /// count =&lt;limit, never is.
    /// </summary>
    public bool HasATagWritten => Expressions.Any(element => element.OpeningTagEnded);

    /// <summary>The first problem in each JSX expression written outside any other - what follows one is its knock-on.</summary>
    public required IReadOnlyList<JsxProblem> Problems { get; init; }

    /// <summary>
    /// The file with each JSX expression written as an array of the same width - its &lt; a [, its last &gt; a ], the code in each
    /// {} where it was with a comma after it, a component's name kept with a comma after it, and every other character a space -
    /// so every line and column is where it was; null when the JSX has a problem or could not be read, and there is no
    /// JavaScript to read.
    /// </summary>
    public required string? AsJavaScript { get; init; }

    /// <summary>The lines, counted from 1, on which the JavaScript differs from the file.</summary>
    public required IReadOnlySet<int> LinesWithJsx { get; init; }

    /// <summary>The line the JSX could not be read on, when there is one: from it on, the file was not read.</summary>
    public required int? NotReadFrom { get; init; }
}

/// <summary>
/// Reads the JSX in a JavaScript or TypeScript file by the JSX grammar - facebook.github.io/jsx - and the JavaScript around it
/// as JsLexer does: a &lt; starts JSX only where a value is expected, as a / starts a pattern there. In a .tsx file, &lt;T,&gt; and
/// &lt;T extends ...&gt; start a generic function's types instead, and so does a &lt;T&gt; that cannot be read as JSX, as in the type
/// &lt;T&gt;(item: T) =&gt; T. Text that is not JavaScript at all is read to its end all the same, deep nesting given up on.
/// </summary>
public sealed class JsxReader
{
    /// <summary>How deep JSX and the code inside it are followed - past it, the file is taken as not read.</summary>
    private const int DeepestFollowed = 400;

    private static readonly HashSet<string> KeywordsBeforeAValue = new(StringComparer.Ordinal)
    {
        "return", "typeof", "instanceof", "in", "of", "new", "delete", "void", "throw", "case", "do", "else", "yield", "await",
        "export", "default", "extends",
    };

    private readonly string _text;
    private readonly bool _typeScript;
    private readonly char[] _asJavaScript;
    private readonly int[] _lineStarts;
    private readonly bool[] _lineChanged;
    private readonly List<JsxElement> _expressions = [];
    private readonly List<JsxProblem> _problems = [];
    private JsxProblem? _problemInThisExpression;
    private int _expressionsOpen;
    private bool _gaveUp;
    private int _gaveUpAt = -1;
    private int _depth;

    private JsxReader(string text, bool typeScript)
    {
        _text = text;
        _typeScript = typeScript;
        _asJavaScript = text.ToCharArray();
        var starts = new List<int> { 0 };
        for (var index = 0; index < text.Length; index++)
            if (text[index] == '\n') starts.Add(index + 1);
        _lineStarts = [.. starts];
        _lineChanged = new bool[_lineStarts.Length + 1];
    }

    /// <summary>Reads a file's text; typeScript for a .tsx file, whose &lt;T,&gt; is a generic's.</summary>
    public static JsxRead Read(string text, bool typeScript)
    {
        var reader = new JsxReader(text, typeScript);
        reader.ReadJavaScript(0, stopAtClosingBrace: false);
        var readWhole = reader._problems.Count == 0 && !reader._gaveUp;
        return new JsxRead
        {
            Expressions = reader._expressions,
            Problems = reader._problems,
            AsJavaScript = readWhole ? new string(reader._asJavaScript) : null,
            LinesWithJsx = Enumerable.Range(1, reader._lineStarts.Length).Where(line => reader._lineChanged[line]).ToHashSet(),
            NotReadFrom = reader._gaveUp ? reader.PlaceOf(Math.Clamp(reader._gaveUpAt, 0, Math.Max(text.Length - 1, 0))).Line : null,
        };
    }

    /// <summary>Whether a file is one whose JSX is read: .jsx, or .tsx.</summary>
    public static bool IsJsx(string path) => Path.GetExtension(path).ToLowerInvariant() is ".jsx" or ".tsx";

    /// <summary>Whether a JavaScript file's text has JSX written in it: a tag written to its end.</summary>
    public static bool HasJsx(string text) => text.Contains('<') && Read(text, typeScript: false).HasATagWritten;

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<(string Path, DateTime Written, long Length), bool> HeldBefore = new();

    /// <summary>
    /// Whether the file is JSX: a .jsx or .tsx file, or a JavaScript one with JSX written in it - as Create React App writes a
    /// component, in a .js file - which Node.js cannot run, and a build tool turns into JavaScript first. Read once for each
    /// version of a file.
    /// </summary>
    public static bool HoldsJsx(string path)
    {
        if (IsJsx(path)) return true;
        if (Path.GetExtension(path).ToLowerInvariant() is not (".js" or ".mjs" or ".cjs")) return false;

        try
        {
            var file = new FileInfo(path);
            if (!file.Exists) return false;
            return HeldBefore.GetOrAdd((file.FullName, file.LastWriteTimeUtc, file.Length), _ => HasJsx(File.ReadAllText(file.FullName)));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>Whether a file is TypeScript with JSX in it, .tsx.</summary>
    public static bool IsTsx(string path) => Path.GetExtension(path).Equals(".tsx", StringComparison.OrdinalIgnoreCase);

    private char At(int index) => index >= 0 && index < _text.Length ? _text[index] : '\0';

    private (int Line, int Column) PlaceOf(int offset)
    {
        var line = Array.BinarySearch(_lineStarts, offset);
        if (line < 0) line = ~line - 1;
        return (line + 1, offset - _lineStarts[line] + 1);
    }

    private static bool IsNameStart(char character) => char.IsLetter(character) || character is '_' or '$';

    private static bool IsNamePart(char character) => char.IsLetterOrDigit(character) || character is '_' or '$';

    /// <summary>What came before, as far as telling a value from the start of one: a / or a &lt; after a value divides or compares.</summary>
    private enum Before { Nothing, Value, Operator }

    /// <summary>
    /// Reads JavaScript from an offset to the end of the text - or, inside JSX's {} or a template's ${}, to the } that closes
    /// it, whose offset is given back - and each JSX expression in it.
    /// </summary>
    private int ReadJavaScript(int at, bool stopAtClosingBrace)
    {
        if (++_depth > DeepestFollowed)
        {
            GiveUp(at);
            _depth--;
            return _text.Length;
        }

        var braces = 0;
        var before = Before.Nothing;
        var braceOpened = at - 1;
        try
        {
            while (at < _text.Length && !_gaveUp)
            {
                var character = _text[at];
                if (char.IsWhiteSpace(character))
                {
                    at++;
                    continue;
                }

                if (character == '/' && At(at + 1) is '/' or '*')
                {
                    at = SkipSpaceAndComments(at);
                    continue;
                }

                if (character is '\'' or '"')
                {
                    at = AfterQuoted(at);
                    before = Before.Value;
                    continue;
                }

                if (character == '`')
                {
                    at = AfterTemplate(at);
                    before = Before.Value;
                    continue;
                }

                if (character == '/' && before != Before.Value)
                {
                    at = AfterPattern(at);
                    before = Before.Value;
                    continue;
                }

                if (IsNameStart(character))
                {
                    var start = at;
                    while (at < _text.Length && IsNamePart(_text[at])) at++;
                    before = KeywordsBeforeAValue.Contains(_text[start..at]) ? Before.Operator : Before.Value;
                    continue;
                }

                if (char.IsDigit(character) || character == '.' && char.IsDigit(At(at + 1)))
                {
                    while (at < _text.Length && (IsNamePart(_text[at]) || _text[at] == '.')) at++;
                    before = Before.Value;
                    continue;
                }

                if (character == '<' && before != Before.Value && At(at + 1) == '/')
                {
                    // </ where a value goes starts no JavaScript and no element - TypeScript's compiler says a value was looked for,
                    // in words that depend on where - so what is wrong is not said, and nothing after it is read.
                    GiveUp(at);
                    return _text.Length;
                }

                if (character == '<' && before != Before.Value && StartsJsx(at))
                {
                    if (ReadExpression(at) is { } afterExpression)
                    {
                        at = afterExpression;
                        before = Before.Value;
                        continue;
                    }

                    before = Before.Operator;
                    at++;
                    continue;
                }

                if (character == '{')
                {
                    braces++;
                    before = Before.Operator;
                    at++;
                    continue;
                }

                if (character == '}')
                {
                    if (braces == 0 && stopAtClosingBrace) return at;
                    braces--;
                    before = Before.Value;
                    at++;
                    continue;
                }

                if (character is ')' or ']')
                {
                    before = Before.Value;
                    at++;
                    continue;
                }

                if (character is '+' or '-' && At(at + 1) == character)
                {
                    at += 2;
                    continue;
                }

                before = Before.Operator;
                at++;
            }

            // A { in JSX never closed: what is wrong in the JavaScript inside it is not read, so nothing is said of the element.
            if (stopAtClosingBrace) GiveUp(braceOpened);
            return _text.Length;
        }
        finally
        {
            _depth--;
        }
    }

    private int AfterQuoted(int at)
    {
        var quote = _text[at++];
        while (at < _text.Length && _text[at] != quote && _text[at] != '\n')
            at += _text[at] == '\\' ? 2 : 1;
        return Math.Min(at + 1, _text.Length);
    }

    private int AfterTemplate(int at)
    {
        at++;
        while (at < _text.Length && _text[at] != '`' && !_gaveUp)
        {
            if (_text[at] == '\\')
            {
                at += 2;
                continue;
            }

            if (_text[at] == '$' && At(at + 1) == '{')
            {
                at = ReadJavaScript(at + 2, stopAtClosingBrace: true) + 1;
                continue;
            }

            at++;
        }

        return Math.Min(at + 1, _text.Length);
    }

    private int AfterPattern(int at)
    {
        at++;
        var inClass = false;
        while (at < _text.Length && _text[at] != '\n')
        {
            var character = _text[at];
            if (character == '\\')
            {
                at += 2;
                continue;
            }

            if (character == '[') inClass = true;
            else if (character == ']') inClass = false;
            else if (character == '/' && !inClass) break;
            at++;
        }

        at++;
        while (at < _text.Length && IsNamePart(_text[at])) at++;
        return Math.Min(at, _text.Length);
    }

    /// <summary>
    /// Whether a &lt; where a value is expected starts JSX: a name or a fragment's &gt; follows it - but not, in TypeScript, a
    /// generic's types, told apart as TypeScript's own compiler tells them in a .tsx file: a name followed by a comma or an
    /// =, &lt;T,&gt; or &lt;T = Item,&gt;, or by extends and then anything but =, &gt; or /, &lt;T extends Item&gt; - const before
    /// the name skipped, &lt;const T,&gt;.
    /// </summary>
    private bool StartsJsx(int at)
    {
        var next = At(at + 1);
        if (next == '>') return true;
        if (!IsNameStart(next)) return false;
        if (!_typeScript) return true;

        var nameStart = at + 1;
        var afterName = AfterWord(nameStart);
        if (_text[nameStart..afterName] == "const" && char.IsWhiteSpace(At(afterName)))
        {
            nameStart = SkipSpaceAndComments(afterName);
            afterName = AfterWord(nameStart);
        }

        var following = SkipSpaceAndComments(afterName);
        if (At(following) is ',' or '=') return false;
        if (_text.AsSpan(following).StartsWith("extends") && !IsNamePart(At(following + 7)))
            return At(SkipSpaceAndComments(following + 7)) is '=' or '>' or '/';
        return true;
    }

    private int AfterWord(int at)
    {
        while (at < _text.Length && IsNamePart(_text[at])) at++;
        return at;
    }

    /// <summary>
    /// Reads a JSX expression - and one written beside it, which JSX does not allow - giving back the offset after it; or null
    /// for a .tsx &lt;T&gt; that cannot be read as JSX, left to be read as a generic's types.
    /// </summary>
    private int? ReadExpression(int at)
    {
        var outside = _expressionsOpen == 0;
        if (outside) _problemInThisExpression = null;
        var (expressionsBefore, problemsBefore) = (_expressions.Count, _problems.Count);

        _expressionsOpen++;
        var (element, after, _) = ReadElement(at, parent: null);
        _expressionsOpen--;

        if (_typeScript && outside && (_problemInThisExpression is not null || _gaveUp) && LooksLikeTypes(at))
        {
            // <T>(item: T) => T is a type: everything read of it as JSX is taken back.
            for (var offset = at; offset < Math.Min(after, _text.Length); offset++) _asJavaScript[offset] = _text[offset];
            _expressions.RemoveRange(expressionsBefore, _expressions.Count - expressionsBefore);
            _problems.RemoveRange(problemsBefore, _problems.Count - problemsBefore);
            _problemInThisExpression = null;
            _gaveUp = false;
            _gaveUpAt = -1;
            return null;
        }

        if (element is null)
        {
            // Nothing could be read as an element - a name ending in a dot - though what is wrong there is kept.
            if (outside && _problemInThisExpression is { } withoutElement) _problems.Add(withoutElement);
            if (outside) _problemInThisExpression = null;
            return after;
        }

        _expressions.Insert(expressionsBefore, element);
        Write(at, '[');
        if (after - 1 > at) Write(after - 1, ']');

        // JSX expressions must have one parent element: one written straight after another is read, to say so at the first.
        var next = SkipSpaceAndComments(after);
        if (At(next) == '<' && StartsJsx(next))
        {
            var problemBeside = _problemInThisExpression;
            _expressionsOpen++;
            var (beside, afterBeside, _) = ReadElement(next, parent: null);
            _expressionsOpen--;
            if (beside is not null && problemBeside is null)
            {
                _problemInThisExpression = null;
                Report(new JsxProblem("TS2657", "JSX expressions must have one parent element.", element.Line, element.Column, element) { Beside = beside });
            }

            after = afterBeside;
        }

        if (outside && _problemInThisExpression is { } problem) _problems.Add(problem);
        if (outside) _problemInThisExpression = null;
        return after;
    }

    /// <summary>Whether a .tsx &lt; starts what reads as a generic function's types: &lt;T&gt; with a ( straight after its &gt;.</summary>
    private bool LooksLikeTypes(int at)
    {
        var afterName = at + 1;
        while (afterName < _text.Length && IsNamePart(_text[afterName])) afterName++;
        return At(afterName) == '>' && At(afterName + 1) == '(';
    }

    /// <summary>
    /// The offset after the types a .tsx element can be given straight after its name - &lt;List&lt;Item&gt; items={items} /&gt; - or
    /// the offset given, when there are none; the end of the text when they are never closed.
    /// </summary>
    private int AfterTypeArguments(int at)
    {
        if (!_typeScript || At(at) != '<') return at;
        var open = 0;
        for (var offset = at; offset < _text.Length; offset++)
        {
            if (_text[offset] == '<') open++;
            else if (_text[offset] == '>' && _text[offset - 1] != '=' && --open == 0) return offset + 1;
        }

        return _text.Length;
    }

    /// <summary>Stops reading the JSX, at an offset: the file is not read from there.</summary>
    private void GiveUp(int at)
    {
        if (!_gaveUp) _gaveUpAt = at;
        _gaveUp = true;
    }

    private int SkipSpaceAndComments(int at)
    {
        while (at < _text.Length)
        {
            if (char.IsWhiteSpace(_text[at]))
            {
                at++;
                continue;
            }

            if (_text[at] == '/' && At(at + 1) == '/')
            {
                while (at < _text.Length && _text[at] != '\n') at++;
                continue;
            }

            if (_text[at] == '/' && At(at + 1) == '*')
            {
                var end = _text.IndexOf("*/", at + 2, StringComparison.Ordinal);
                at = end < 0 ? _text.Length : end + 2;
                continue;
            }

            break;
        }

        return at;
    }

    /// <summary>Only the first problem of an expression is kept: what follows it is read as the compiler would, and is its knock-on.</summary>
    private void Report(JsxProblem problem) => _problemInThisExpression ??= problem with { LessThanAfterEquals = IsAfterEquals(problem.LessThanAt) };

    /// <summary>What is written at an offset; none past the file's end.</summary>
    private char? FoundAt(int offset) => offset < _text.Length ? _text[offset] : null;

    /// <summary>Whether the &lt; at an offset is written straight after a lone =, as in count =&lt;limit.</summary>
    private bool IsAfterEquals(int? lessThan) =>
        lessThan is { } at && At(at - 1) == '=' && At(at - 2) is not ('=' or '!' or '<' or '>');

    private void Write(int offset, char replacement)
    {
        if (offset < 0 || offset >= _asJavaScript.Length || _text[offset] is '\n' or '\r') return;
        _asJavaScript[offset] = replacement;
        if (replacement != _text[offset]) _lineChanged[PlaceOf(offset).Line] = true;
    }

    /// <summary>Spaces in the JavaScript for the markup from one offset up to another - each line's end kept.</summary>
    private void Blank(int from, int to)
    {
        for (var offset = Math.Max(from, 0); offset < Math.Min(to, _asJavaScript.Length); offset++) Write(offset, ' ');
    }

    private int ReadName(int at)
    {
        while (at < _text.Length && (IsNamePart(_text[at]) || _text[at] is '-' or ':' or '.')) at++;
        return at;
    }

    /// <summary>
    /// Reads one element from its &lt;: its name, attributes and what is inside it, to the &gt; that ends it. Gives back the
    /// element, the offset after it, and - when its closing tag was its parent's, so it has none of its own - that tag's offset.
    /// </summary>
    private (JsxElement? Element, int After, int? ParentsClosingTag) ReadElement(int at, JsxElement? parent, bool isAttributeValue = false)
    {
        // In an element's text, a < starts a tag even with space after it, as TypeScript's compiler reads it.
        var writtenInText = parent is not null && !isAttributeValue;
        var nameStart = writtenInText ? SkipSpaceAndComments(at + 1) : at + 1;
        if (!IsNameStart(At(nameStart)) && At(nameStart) != '>')
        {
            if (writtenInText)
            {
                var (line, column) = PlaceOf(nameStart);
                Report(new JsxProblem("TS1003", "Identifier expected.", line, column, parent) { Found = FoundAt(nameStart), LessThanAt = at, NoName = true });
            }

            GiveUp(at);
            return (null, _text.Length, null);
        }

        if (++_depth > DeepestFollowed)
        {
            GiveUp(at);
            _depth--;
            return (null, _text.Length, null);
        }

        try
        {
            var nameEnd = At(nameStart) == '>' ? nameStart : ReadName(nameStart);
            var (line, column) = PlaceOf(at);
            var (nameLine, nameColumn) = PlaceOf(nameStart);
            if (nameEnd > nameStart && _text[nameEnd - 1] == '.')
            {
                // A name ending in a dot: TypeScript's compiler looks for the name after it.
                var (afterLine, afterColumn) = PlaceOf(nameEnd);
                Report(new JsxProblem("TS1003", "Identifier expected.", afterLine, afterColumn, parent)
                {
                    Found = FoundAt(nameEnd), LessThanAt = at, NameEndingInDot = _text[nameStart..nameEnd],
                });
                GiveUp(nameEnd);
                return (null, _text.Length, null);
            }

            var element = new JsxElement
            {
                Name = _text[nameStart..nameEnd], Line = line, Column = column, NameLine = nameLine, NameColumn = nameColumn, Start = at, Parent = parent,
                WrittenInText = writtenInText,
            };
            if (!isAttributeValue) parent?.Children.Add(element);

            Blank(at, nameStart);
            if (!element.IsComponent) Blank(nameStart, nameEnd);
            var afterTypes = AfterTypeArguments(nameEnd);
            Blank(nameEnd, afterTypes);

            var tagEnd = element.IsFragment ? nameStart : ReadAttributes(element, afterTypes);
            if (_gaveUp) return (element, _text.Length, null);
            if (tagEnd >= _text.Length)
            {
                // The file ends inside the opening tag: TypeScript's compiler looks for its / there.
                var (endLine, endColumn) = PlaceOf(_text.Length);
                Report(new JsxProblem("TS1005", "'/' expected.", endLine, endColumn, element) { LessThanAt = at });
                GiveUp(_text.Length);
                return (element, _text.Length, null);
            }

            if (_text[tagEnd] == '/')
            {
                var close = SkipSpaceAndComments(tagEnd + 1);
                if (At(close) != '>')
                {
                    var (closeLine, closeColumn) = PlaceOf(close);
                    Report(new JsxProblem("TS1005", "'>' expected.", closeLine, closeColumn, element) { Found = FoundAt(close), LessThanAt = at });
                    GiveUp(close);
                    return (element, _text.Length, null);
                }

                Blank(tagEnd, close + 1);
                CommaAfterComponent(element, nameEnd, close);
                element.IsSelfClosing = true;
                element.OpeningTagEnded = true;
                element.End = close;
                return (element, close + 1, null);
            }

            element.OpeningTagEnded = true;
            Blank(tagEnd, tagEnd + 1);
            CommaAfterComponent(element, nameEnd, tagEnd);
            return ReadChildren(element, tagEnd + 1);
        }
        finally
        {
            _depth--;
        }
    }

    /// <summary>
    /// A comma after a component's name, which stays as the value it is: at the first space the opening tag was written as after
    /// the name - never a line's end.
    /// </summary>
    private void CommaAfterComponent(JsxElement element, int nameEnd, int tagEnd)
    {
        if (!element.IsComponent) return;
        for (var offset = nameEnd; offset <= tagEnd && offset < _text.Length; offset++)
        {
            if (_text[offset] is '\n' or '\r' || _asJavaScript[offset] != ' ') continue;
            Write(offset, ',');
            return;
        }
    }

    /// <summary>Reads an element's attributes up to the / or &gt; that ends its opening tag, giving back that character's offset.</summary>
    private int ReadAttributes(JsxElement element, int at)
    {
        while (at < _text.Length && !_gaveUp)
        {
            var next = SkipSpaceAndComments(at);
            Blank(at, next);
            at = next;
            if (at >= _text.Length || _text[at] is '/' or '>') return at;

            var (line, column) = PlaceOf(at);
            if (_text[at] == '{')
            {
                // {...props}: the spread stays as it is, in the array.
                Write(at, ' ');
                var closing = ReadJavaScript(at + 1, stopAtClosingBrace: true);
                Write(closing, ',');
                element.Attributes.Add(new JsxAttribute(null, line, column, null, IsSpread: true, HasExpression: true));
                at = closing + 1;
                continue;
            }

            if (!IsNameStart(_text[at]))
            {
                // Neither an attribute nor the tag's end: TypeScript's compiler looks for an attribute's name there.
                Report(new JsxProblem("TS1003", "Identifier expected.", line, column, element) { Found = _text[at], LessThanAt = element.Start });
                GiveUp(at);
                return _text.Length;
            }

            var nameEnd = ReadName(at);
            var name = _text[at..nameEnd];
            Blank(at, nameEnd);
            var equalsAt = SkipSpaceAndComments(nameEnd);
            if (At(equalsAt) != '=')
            {
                element.Attributes.Add(new JsxAttribute(name, line, column, null, IsSpread: false, HasExpression: false));
                at = nameEnd;
                continue;
            }

            var value = SkipSpaceAndComments(equalsAt + 1);
            Blank(nameEnd, value);
            switch (At(value))
            {
                case '"' or '\'':
                    // A quoted value can run over lines, and a \ in it is only a \.
                    var end = _text.IndexOf(_text[value], value + 1);
                    if (end < 0)
                    {
                        var (endLine, endColumn) = PlaceOf(_text.Length);
                        Report(new JsxProblem("TS1002", "Unterminated string literal.", endLine, endColumn, element)
                        {
                            Found = _text[value], Attribute = name, LessThanAt = element.Start,
                        });
                        GiveUp(value);
                        return _text.Length;
                    }

                    element.Attributes.Add(new JsxAttribute(name, line, column, _text[(value + 1)..end], IsSpread: false, HasExpression: false));
                    Blank(value, end + 1);
                    at = end + 1;
                    break;
                case '{':
                    Write(value, ' ');
                    var closing = ReadJavaScript(value + 1, stopAtClosingBrace: true);
                    Write(closing, ',');
                    element.Attributes.Add(new JsxAttribute(name, line, column, null, IsSpread: false, HasExpression: true));
                    at = closing + 1;
                    break;
                case '<' when IsNameStart(At(value + 1)) || At(value + 1) == '>':
                    var (_, afterElement, _) = ReadElement(value, element, isAttributeValue: true);
                    element.Attributes.Add(new JsxAttribute(name, line, column, null, IsSpread: false, HasExpression: true));
                    at = afterElement;
                    break;
                default:
                    // Neither quotes, braces nor an element: TypeScript's compiler takes no other value.
                    var (valueLine, valueColumn) = PlaceOf(value);
                    Report(new JsxProblem("TS1145", "'{' or JSX element expected.", valueLine, valueColumn, element)
                    {
                        Found = FoundAt(value), Attribute = name, LessThanAt = element.Start,
                    });
                    GiveUp(value);
                    return _text.Length;
            }
        }

        return Math.Min(at, _text.Length);
    }

    /// <summary>Reads what is inside an element - text, {} and elements - to its closing tag, as TypeScript's compiler reads it.</summary>
    private (JsxElement? Element, int After, int? ParentsClosingTag) ReadChildren(JsxElement element, int at)
    {
        while (!_gaveUp)
        {
            if (at >= _text.Length)
            {
                if (element.IsFragment)
                    Report(new JsxProblem("TS17014", "JSX fragment has no corresponding closing tag.", element.Line, element.Column, element));
                else
                    Report(new JsxProblem("TS17008", $"JSX element '{element.Name}' has no corresponding closing tag.", element.NameLine, element.NameColumn, element));
                element.End = _text.Length - 1;
                return (element, _text.Length, null);
            }

            var character = _text[at];
            if (character == '<' && At(at + 1) == '/')
                return Closed(element, at);

            if (character == '<')
            {
                var (child, afterChild, parentsClosingTag) = ReadElement(at, element);
                if (child is null) return (element, _text.Length, null);
                if (parentsClosingTag is { } closingTag) return Closed(element, closingTag);
                at = afterChild;
                continue;
            }

            if (character == '{')
            {
                Write(at, ' ');
                var closing = ReadJavaScript(at + 1, stopAtClosingBrace: true);
                Write(closing, ',');
                at = closing + 1;
                continue;
            }

            if (character is '>' or '}')
            {
                var (line, column) = PlaceOf(at);
                Report(character == '>'
                    ? new JsxProblem("TS1382", "Unexpected token. Did you mean `{'>'}` or `&gt;`?", line, column, element) { Sign = '>' }
                    : new JsxProblem("TS1381", "Unexpected token. Did you mean `{'}'}` or `&rbrace;`?", line, column, element) { Sign = '}' });
            }

            Write(at, ' ');
            at++;
        }

        return (element, _text.Length, null);
    }

    /// <summary>
    /// Reads a closing tag at an offset for an element. One not of its name is its parent's when it is of the parent's name - the
    /// element then has none of its own - and else is taken as the element's own, as TypeScript's compiler takes them.
    /// </summary>
    private (JsxElement? Element, int After, int? ParentsClosingTag) Closed(JsxElement element, int at)
    {
        var nameStart = SkipSpaceAndComments(at + 2);
        var nameEnd = At(nameStart) == '>' ? nameStart : ReadName(nameStart);
        var name = _text[nameStart..nameEnd];
        var end = SkipSpaceAndComments(nameEnd);
        var (nameLine, nameColumn) = PlaceOf(nameStart);

        if (name != element.Name)
        {
            var closing = $"</{name}>";
            if (!element.IsFragment && element.Parent is { IsFragment: false } parent && name == parent.Name)
            {
                Report(new JsxProblem("TS17008", $"JSX element '{element.Name}' has no corresponding closing tag.", element.NameLine, element.NameColumn, element)
                {
                    Closing = closing, ClosingLine = nameLine,
                });
                element.End = at - 1;
                return (element, at, at);
            }

            Report(element.IsFragment
                ? new JsxProblem("TS17015", "Expected corresponding closing tag for JSX fragment.", nameLine, nameColumn, element) { Closing = closing, ClosingLine = nameLine }
                : name.Length == 0
                    ? new JsxProblem("TS1003", "Identifier expected.", nameLine, nameColumn, element) { Closing = closing, ClosingLine = nameLine }
                    : new JsxProblem("TS17002", $"Expected corresponding JSX closing tag for '{element.Name}'.", nameLine, nameColumn, element) { Closing = closing, ClosingLine = nameLine });
        }

        if (At(end) != '>')
        {
            var (endLine, endColumn) = PlaceOf(end);
            Report(new JsxProblem("TS1005", "'>' expected.", endLine, endColumn, element) { Found = FoundAt(end), Closing = $"</{name}", ClosingLine = nameLine });
            GiveUp(end);
            return (element, _text.Length, null);
        }

        Blank(at, end + 1);
        element.End = end;
        return (element, end + 1, null);
    }
}
