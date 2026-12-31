namespace FixFinder.Core.Analysis.Frontends;

/// <summary>Words, what is put into them, and the questions [[ ... ]] asks of them.</summary>
internal sealed partial class BashSyntaxParser
{
    /// <summary>One word, up to a blank or a character that ends one outside quotes; null, having read nothing, where none stands.</summary>
    private BashWord? ReadWord()
    {
        var start = _at;
        var parts = new List<BashPart>();
        var plain = _at;
        while (!AtEnd)
        {
            var c = Now;
            if (_closing == '`' && c == '`') break;
            if (c is '<' or '>' && After() == '(')
            {
                AddPlain(parts, plain);
                parts.Add(ReadProcessFile());
                plain = _at;
            }
            else if (c is '?' or '*' or '+' or '@' or '!' && After() == '(')
            {
                AddPlain(parts, plain);
                parts.Add(ReadPatternGroup());
                plain = _at;
            }
            else if (EndsWord(c) || (c == '\r' && After() is '\n' or '\0'))
            {
                break;
            }
            else if (c is '$' or '"' or '\'' or '`')
            {
                AddPlain(parts, plain);
                parts.Add(ReadPart());
                plain = _at;
            }
            else if (c == '\\')
            {
                AddPlain(parts, plain);
                if (SkipContinuation())
                {
                    plain = _at;
                    continue;
                }

                plain = _at;
                _at = Math.Min(_at + 2, _text.Length);
            }
            else
            {
                _at++;
            }
        }

        AddPlain(parts, plain);
        return parts.Count == 0 ? null : new BashWord(parts[0].Start, parts[^1].End, Joined(parts));
    }

    /// <summary>Plain text that stands side by side, as a part of its own for each backslash, made one.</summary>
    private static List<BashPart> Joined(List<BashPart> parts)
    {
        var joined = new List<BashPart>();
        foreach (var part in parts)
        {
            if (part is BashPlain next && joined.Count > 0 && joined[^1] is BashPlain last) joined[^1] = new BashPlain(last.Start, next.End, last.Text + next.Text);
            else joined.Add(part);
        }

        return joined;
    }

    private BashProcessFile ReadProcessFile()
    {
        var opened = _at;
        var written = Now == '>';
        _at += 2;
        var body = ReadInside(')', written ? ">(" : "<(", opened);
        return new BashProcessFile(Place(opened), Place(_at), body, written);
    }

    /// <summary>@(a|b) and the rest: the pattern as it is written, up to the ) that closes it.</summary>
    private BashPatternGroup ReadPatternGroup()
    {
        var opened = _at;
        _at += 2;
        var depth = 1;
        while (true)
        {
            if (AtEnd) throw Refused($"`)` was expected for the `{_text[opened]}(` on line {LineOf(opened)}");
            var c = Now;
            if (c is '$' or '"' or '\'' or '`')
            {
                ReadPart();
                continue;
            }

            if (c == '(') depth++;
            _at += c == '\\' ? 2 : 1;
            if (c == ')' && --depth == 0) return new BashPatternGroup(Place(opened), Place(_at), _text[opened.._at]);
        }
    }

    /// <summary>What stands at a $, a quote or a `: text in quotes, or what is put in.</summary>
    private BashPart ReadPart(bool inQuotes = false)
    {
        var start = _at;
        switch (Now)
        {
            case '\'':
                return ReadSingleQuoted(start, dollar: false);

            case '"':
                _at++;
                return ReadDoubleQuoted(start);

            case '`':
                return ReadBackticks(inQuotes);
        }

        var next = After();
        if (next == '\'' && !inQuotes)
        {
            _at++;
            return ReadSingleQuoted(start, dollar: true);
        }

        if (next == '"' && !inQuotes)
        {
            _at += 2;
            return ReadDoubleQuoted(start);
        }

        if (next == '{') return ReadBraced(inQuotes);

        if (next == '(')
        {
            if (After(2) == '(' && TryReadArithmetic(3, "))") is { } value) return new BashWorkedOut(Place(start), Place(_at), value);

            _at = start + 2;
            var body = ReadInside(')', "$(", start);
            return new BashCommandOutput(Place(start), Place(_at), body, false);
        }

        if (next == '[')
        {
            return TryReadArithmetic(2, "]") is { } old
                ? new BashWorkedOut(Place(start), Place(_at), old)
                : throw Refused($"`]` was expected for the `$[` on line {LineOf(start)}", start);
        }

        if (StartsName(next))
        {
            _at++;
            while (InName(Now)) _at++;
            return new BashParameter(Place(start), Place(_at), _text[(start + 1).._at], false);
        }

        if (char.IsAsciiDigit(next) || next is '@' or '*' or '#' or '?' or '-' or '$' or '!')
        {
            _at += 2;
            return new BashParameter(Place(start), Place(_at), next.ToString(), false);
        }

        _at++;
        return new BashPlain(Place(start), Place(_at), "$");
    }

    private BashSingleQuoted ReadSingleQuoted(int start, bool dollar)
    {
        var from = ++_at;
        while (!AtEnd && Now != '\'') _at += dollar && Now == '\\' ? 2 : 1;
        if (AtEnd) throw Refused($"the `'` on line {LineOf(start)} is never closed", start);

        var text = _text[from.._at];
        _at++;
        return new BashSingleQuoted(Place(start), Place(_at), text, dollar);
    }

    private BashDoubleQuoted ReadDoubleQuoted(int start)
    {
        var parts = ReadQuotedParts(_text.Length, inLines: false);
        if (AtEnd) throw Refused($"the `\"` on line {LineOf(start)} is never closed", start);
        _at++;
        return new BashDoubleQuoted(Place(start), Place(_at), parts);
    }

    /// <summary>What stands between double quotes, up to the one that closes them - or, for the lines of a &lt;&lt;END, up to their end.</summary>
    private List<BashPart> ReadQuotedParts(int stop, bool inLines)
    {
        var parts = new List<BashPart>();
        var plain = _at;
        while (_at < stop)
        {
            var c = Now;
            if (c == '"' && !inLines) break;
            if (c is '$' or '`')
            {
                AddPlain(parts, plain);
                parts.Add(ReadPart(inQuotes: true));
                plain = _at;
            }
            else
            {
                _at = Math.Min(_at + (c == '\\' ? 2 : 1), _text.Length);
            }
        }

        AddPlain(parts, plain);
        return Joined(parts);
    }

    /// <summary>`...`: its commands, read where they stand - or, where a backslash is taken off before Bash reads them, from the text without it.</summary>
    private BashCommandOutput ReadBackticks(bool inQuotes)
    {
        var opened = _at;
        var end = opened + 1;
        var escaped = false;
        while (end < _text.Length && _text[end] != '`')
        {
            if (_text[end] == '\\' && end + 1 < _text.Length)
            {
                escaped |= _text[end + 1] is '`' or '\\' or '$' || (inQuotes && _text[end + 1] == '"');
                end++;
            }

            end++;
        }

        if (end >= _text.Length) throw Refused($"the `` ` `` on line {LineOf(opened)} is never closed", opened);

        if (!escaped)
        {
            _at++;
            var body = ReadInside('`', "`", opened);
            return new BashCommandOutput(Place(opened), Place(_at), body, true);
        }

        var kept = new System.Text.StringBuilder();
        var places = new List<int>();
        for (var index = opened + 1; index < end; index++)
        {
            if (_text[index] == '\\' && (_text[index + 1] is '`' or '\\' or '$' || (inQuotes && _text[index + 1] == '"'))) index++;
            kept.Append(_text[index]);
            places.Add(Place(index));
        }

        var inner = new BashSyntaxParser(kept.ToString(), [.. places]) { _depth = _depth }.ReadAll();
        _at = end + 1;
        return new BashCommandOutput(Place(opened), Place(_at), inner, true);
    }

    private static readonly string[] BracedOperators =
        [":-", ":=", ":?", ":+", "##", "%%", "//", "/#", "/%", "^^", ",,", "-", "=", "?", "+", "#", "%", "/", "^", ",", "@", ":"];

    /// <summary>${ ... }: a value, with what is done to it.</summary>
    private BashParameter ReadBraced(bool inQuotes)
    {
        var opened = _at;
        _at += 2;

        var asked = BashAsked.Value;
        if (Now == '#' && (StartsName(After()) || (char.IsAsciiDigit(After()) || IsSpecial(After())) && ClosesAfterDigits(_at + 1)))
        {
            asked = BashAsked.Length;
            _at++;
        }
        else if (Now == '!' && (InName(After()) || After() is '#' or '@' or '*'))
        {
            asked = BashAsked.Indirect;
            _at++;
        }

        var from = _at;
        if (StartsName(Now))
        {
            while (InName(Now)) _at++;
        }
        else if (char.IsAsciiDigit(Now))
        {
            while (char.IsAsciiDigit(Now)) _at++;
        }
        else if (IsSpecial(Now))
        {
            _at++;
        }

        var name = _text[from.._at];
        if (name.Length == 0) return ReadUnknownBraced(opened, name);

        BashSubscript? item = null;
        if (Now == '[')
        {
            try
            {
                item = ReadSubscript();
            }
            catch (BashNotReadException)
            {
                return ReadUnknownBraced(opened, name);
            }
        }

        if (asked == BashAsked.Indirect && Now is '*' or '@' && After() == '}')
        {
            asked = BashAsked.NamesStarting;
            _at++;
        }

        var parameter = new BashParameter(Place(opened), 0, name, true) { Asked = asked, Item = item };
        if (Now == '}')
        {
            _at++;
            return parameter with { End = Place(_at) };
        }

        if (BracedOperators.FirstOrDefault(Starts) is not { } found) return ReadUnknownBraced(opened, name);

        _at += found.Length;
        switch (found)
        {
            case ":":
                var start = ReadArithmeticUpTo(":");
                var count = Now == ':' ? ReadCount() : null;
                parameter = parameter with { Operator = found, From = start, Count = count };
                break;

            case "@":
                parameter = parameter with { Operator = "@" + Now };
                _at++;
                break;

            case "/" or "//" or "/#" or "/%":
                var pattern = ReadBracedWord(upToSlash: true, singleQuotesQuote: true);
                var replacement = Now == '/' ? ReadReplacement() : null;
                parameter = parameter with { Operator = found, First = pattern, Second = replacement };
                break;

            default:
                var isPattern = found is "#" or "##" or "%" or "%%" or "^" or "^^" or "," or ",,";
                parameter = parameter with { Operator = found, First = ReadBracedWord(upToSlash: false, isPattern || !inQuotes) };
                break;
        }

        if (Now != '}') return ReadUnknownBraced(opened, name);
        _at++;
        return parameter with { End = Place(_at) };
    }

    private BashArithmetic? ReadCount()
    {
        _at++;
        return ReadArithmeticUpTo("}");
    }

    /// <summary>What ${name/pattern/this} puts in: single quotes quote here inside double quotes too, as Bash 5.3 printed.</summary>
    private BashWord ReadReplacement()
    {
        _at++;
        return ReadBracedWord(upToSlash: false, singleQuotesQuote: true);
    }

    private static bool IsSpecial(char c) => c is '@' or '*' or '#' or '?' or '-' or '$' or '!';

    private bool ClosesAfterDigits(int at)
    {
        if (IsSpecial(_text[at])) return at + 1 < _text.Length && _text[at + 1] is '}' or '[';
        while (at < _text.Length && char.IsAsciiDigit(_text[at])) at++;
        return at < _text.Length && _text[at] == '}';
    }

    /// <summary>
    /// ${ ... } that asks for nothing Bash knows, such as ${name.upper()}: Bash reads the script and says "bad substitution" when it
    /// reaches the line, so it is kept, as one with the operator "bad".
    /// </summary>
    private BashParameter ReadUnknownBraced(int opened, string name)
    {
        _at = opened + 2;
        var word = ReadBracedWord(upToSlash: false, singleQuotesQuote: true);
        if (Now != '}') throw Refused($"`}}` was expected for the `${{` on line {LineOf(opened)}", opened);
        _at++;
        return new BashParameter(Place(opened), Place(_at), name, true) { Operator = "bad", First = word };
    }

    /// <summary>A word inside ${ ... }, up to the } that closes it - blanks and line ends are part of it.</summary>
    private BashWord ReadBracedWord(bool upToSlash, bool singleQuotesQuote)
    {
        var start = _at;
        var parts = new List<BashPart>();
        var plain = _at;
        while (!AtEnd && Now != '}' && !(upToSlash && Now == '/' && _at > start))
        {
            if (Now is '$' or '"' or '`' || (Now == '\'' && singleQuotesQuote))
            {
                AddPlain(parts, plain);
                parts.Add(ReadPart());
                plain = _at;
            }
            else if (Now is '<' or '>' && After() == '(' && singleQuotesQuote)
            {
                AddPlain(parts, plain);
                parts.Add(ReadProcessFile());
                plain = _at;
            }
            else
            {
                _at = Math.Min(_at + (Now == '\\' ? 2 : 1), _text.Length);
            }
        }

        AddPlain(parts, plain);
        return new BashWord(Place(start), Place(_at), Joined(parts));
    }

    // ---- [[ ... ]] ----

    private static readonly HashSet<string> QuestionsOfOne = new(StringComparer.Ordinal)
    {
        "-a", "-b", "-c", "-d", "-e", "-f", "-g", "-h", "-k", "-p", "-r", "-s", "-t", "-u", "-w", "-x", "-G", "-L", "-N", "-O", "-S", "-o", "-v", "-R", "-z", "-n",
    };

    private static readonly HashSet<string> QuestionsOfTwo = new(StringComparer.Ordinal)
    {
        "=", "==", "!=", "=~", "-eq", "-ne", "-lt", "-le", "-gt", "-ge", "-nt", "-ot", "-ef",
    };

    private BashTest ReadTestEither()
    {
        var left = ReadTestBoth();
        while (true)
        {
            SkipBlanksAndLines();
            if (!Starts("||")) return left;
            _at += 2;
            var right = ReadTestBoth();
            left = new BashTestBoth(left.Start, right.End, false, left, right);
        }
    }

    private BashTest ReadTestBoth()
    {
        var left = ReadTestNot();
        while (true)
        {
            SkipBlanksAndLines();
            if (!Starts("&&")) return left;
            _at += 2;
            var right = ReadTestNot();
            left = new BashTestBoth(left.Start, right.End, true, left, right);
        }
    }

    private BashTest ReadTestNot()
    {
        SkipBlanksAndLines();
        var start = _at;
        if (PlainWordHere() == "!")
        {
            _at++;
            var of = ReadTestNot();
            return new BashTestNot(Place(start), of.End, of);
        }

        if (Now == '(')
        {
            _at++;
            var inside = ReadTestEither();
            SkipBlanksAndLines();
            Expect(")", "inside the `[[`");
            return inside;
        }

        var first = ReadTestWord();
        SkipBlanks();
        if (first.Plain is { } question && QuestionsOfOne.Contains(question) && !EndsTest() && TwoAskedHere() is null)
        {
            var of = ReadTestWord();
            return new BashTestOne(Place(start), Place(_at), question, of);
        }

        if (TwoAskedHere() is not { } asked) return new BashTestWord(first.Start, first.End, first);

        _at += asked.Length;
        SkipBlanks();
        var second = asked == "=~" ? ReadRegularExpression() : ReadTestWord();
        return new BashTestTwo(Place(start), Place(_at), asked, first, second);
    }

    private bool EndsTest() => AtEnd || Now is '\n' or ')' || Starts("&&") || Starts("||") || PlainWordHere() == "]]";

    private string? TwoAskedHere() =>
        Now is '<' or '>' && After() != '(' ? Now.ToString() : PlainWordHere() is { } word && QuestionsOfTwo.Contains(word) ? word : null;

    private BashWord ReadTestWord()
    {
        SkipBlanks();
        return PlainWordHere() == "]]" ? throw Refused("a word was expected before `]]`") : ReadWord() ?? throw Refused($"`{Here()}` cannot stand inside `[[ ]]`");
    }

    /// <summary>What follows =~: a regular expression, where ( and | are its own, up to a blank outside its brackets.</summary>
    private BashWord ReadRegularExpression()
    {
        var start = _at;
        var parts = new List<BashPart>();
        var plain = _at;
        var depth = 0;
        while (!AtEnd && !(depth == 0 && Now is ' ' or '\t' or '\n'))
        {
            var c = Now;
            if (c is '$' or '"' or '\'' or '`')
            {
                AddPlain(parts, plain);
                parts.Add(ReadPart());
                plain = _at;
                continue;
            }

            if (c == '(') depth++;
            if (c == ')' && depth-- == 0) break;
            _at = Math.Min(_at + (c == '\\' ? 2 : 1), _text.Length);
        }

        AddPlain(parts, plain);
        return parts.Count > 0 ? new BashWord(Place(start), Place(_at), Joined(parts)) : throw Refused("a pattern was expected after `=~`");
    }
}
