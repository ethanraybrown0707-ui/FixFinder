namespace FixFinder.Core.Analysis.Dynamic;

/// <summary>One word, number, bracket, sign or piece of text of OCaml or F# code.</summary>
/// <param name="Line">The line it is on, 1-based.</param>
/// <param name="Column">Where on the line it starts.</param>
/// <param name="StartsItsLine">Whether nothing but space is before it on its line.</param>
internal sealed record MlToken(string Text, int Line, int Column, bool StartsItsLine)
{
    public int End => Column + Text.Length;
}

/// <summary>
/// OCaml or F# code, its text and comments blanked first, read into tokens - and which closes each bracket, and each word that
/// opens a block as a bracket does, begin to end. The two languages write names, numbers, signs and text alike.
/// </summary>
internal sealed class MlTokens
{
    private const string SignLetters = "!$%&*+-./:<=>?@^|~";

    private readonly List<MlToken> _tokens = [];
    private readonly int[] _closing;
    private bool _isInText;

    /// <param name="closers">What opens a block, and what closes it.</param>
    public MlTokens(CodeLines code, IReadOnlyDictionary<string, string> closers)
    {
        Whole = true;
        for (var line = 1; line <= code.Masked.Count; line++)
        {
            Read(code.Masked[line - 1], line);
            if (_isInText && !code.Written[line - 1].EndsWith('\\')) Whole = false;
        }

        _closing = Enumerable.Repeat(-1, _tokens.Count).ToArray();
        var open = new Stack<int>();

        for (var index = 0; index < _tokens.Count && Whole; index++)
        {
            var text = _tokens[index].Text;
            if (closers.ContainsKey(text)) open.Push(index);
            else if (closers.Values.Contains(text))
            {
                if (open.Count > 0 && closers[_tokens[open.Peek()].Text] == text) _closing[open.Pop()] = index;
                else Whole = false;
            }
        }

        if (open.Count > 0 || _isInText) Whole = false;
    }

    /// <summary>Whether everything opened is closed, and no text goes on to the next line but by a \, without which that line is not blanked: when not, the code is not read.</summary>
    public bool Whole { get; }

    public int Count => _tokens.Count;

    public MlToken this[int index] => _tokens[index];

    /// <summary>The token's text, or "" past the last.</summary>
    public string Text(int index) => index < _tokens.Count ? _tokens[index].Text : "";

    /// <summary>The token after this one at the same depth: past what closes it, for one that opens a block.</summary>
    public int Next(int index) => _closing[index] >= 0 ? _closing[index] + 1 : index + 1;

    /// <summary>What closes the token, or null for one that opens nothing.</summary>
    public int? ClosingOf(int index) => _closing[index] >= 0 ? _closing[index] : null;

    /// <summary>The first token with this text from one to before another, outside what opens between them - or null.</summary>
    public int? Find(string text, int from, int to)
    {
        for (var index = from; index < to && index < Count; index = Next(index))
            if (_tokens[index].Text == text) return index;

        return null;
    }

    private void Read(string text, int line)
    {
        var at = 0;
        var startsItsLine = true;

        // The rest of text begun on a line above is a token of its own, up to its closing quote.
        if (_isInText)
        {
            at = text.IndexOf('"');
            if (at < 0) return;
            _tokens.Add(new MlToken("\"", line, at++, false));
            (_isInText, startsItsLine) = (false, false);
        }

        while (at < text.Length)
        {
            if (char.IsWhiteSpace(text[at]))
            {
                at++;
                continue;
            }

            var end = EndOf(text, at);
            _tokens.Add(new MlToken(text[at..end], line, at, startsItsLine));
            if (text[at] == '"' && text.IndexOf('"', at + 1) < 0) _isInText = true;
            startsItsLine = false;
            at = end;
        }
    }

    private static int EndOf(string text, int at)
    {
        var letter = text[at];

        if (char.IsLetter(letter) || letter == '_')
        {
            var end = NameEnd(text, at);

            // let* and and* bind as let and and do, but give back what their sign makes of it.
            if (text[at..end] is "let" or "and")
                while (end < text.Length && SignLetters.Contains(text[end])) end++;

            return end;
        }

        if (char.IsDigit(letter))
        {
            var end = NameEnd(text, at);
            var hasAPoint = end < text.Length && text[end] == '.' && !(end + 1 < text.Length && text[end + 1] == '.');
            return hasAPoint ? NameEnd(text, end + 1) : end;
        }

        // Text, whose inside is blank, is one token; so is a character, and a type variable, 'a.
        if (letter == '"') return text.IndexOf('"', at + 1) is var closing and > 0 ? closing + 1 : text.Length;
        if (letter == '\'')
        {
            if (at + 1 < text.Length && (char.IsLetter(text[at + 1]) || text[at + 1] == '_')) return NameEnd(text, at + 1);
            return text.IndexOf('\'', at + 1) is var closing and > 0 ? closing + 1 : at + 1;
        }

        if (string.CompareOrdinal(text, at, ";;", 0, 2) == 0) return at + 2;
        if (!SignLetters.Contains(letter)) return at + 1;
        if (string.CompareOrdinal(text, at, "->", 0, 2) == 0 || string.CompareOrdinal(text, at, "<-", 0, 2) == 0) return at + 2;

        var signEnd = at;
        while (signEnd < text.Length && SignLetters.Contains(text[signEnd])) signEnd++;

        // The | before a case is a token of its own whatever follows it: |-1 -> is a case for -1.
        return letter == '|' && !(signEnd > at + 1 && text[at + 1] is '|' or '>') ? at + 1 : signEnd;
    }

    private static int NameEnd(string text, int at)
    {
        while (at < text.Length && (char.IsLetterOrDigit(text[at]) || text[at] is '_' or '\'')) at++;
        return at;
    }
}
