namespace FixFinder.Core.Analysis.Frontends;

/// <summary>Arithmetic: what stands in $(( )), (( )), an array's brackets and the parts of a for ((.</summary>
internal sealed partial class BashSyntaxParser
{
    /// <summary>The operators between two values, those that bind least first, as Bash's manual lists them.</summary>
    private static readonly string[][] Binding =
        [["||"], ["&&"], ["|"], ["^"], ["&"], ["==", "!="], ["<=", ">=", "<", ">"], ["<<", ">>"], ["+", "-"], ["*", "/", "%"], ["**"]];

    private static readonly string[] AssigningOperators = ["<<=", ">>=", "*=", "/=", "%=", "+=", "-=", "&=", "^=", "|=", "="];

    /// <summary>Longest first, so that &lt; is not read where &lt;&lt; or &lt;= stands.</summary>
    private static readonly string[] EveryOperator =
        [.. AssigningOperators.Concat(Binding.SelectMany(level => level)).Concat(["++", "--", "!", "~", "?", ":", ",", "(", ")"]).OrderByDescending(text => text.Length)];

    /// <summary>
    /// A piece of a script read as arithmetic that the script gives a command as a word, as let "count = count + 1" does; null when it
    /// is none.
    /// </summary>
    internal static BashArithmetic? ArithmeticIn(string text, int from, int to)
    {
        var parser = new BashSyntaxParser(text) { _at = from, _arithmeticEnd = to };
        try
        {
            var value = parser.ReadArithmetic();
            parser.SkipArithmeticBlanks();
            return parser._at == to ? value : null;
        }
        catch (BashNotReadException)
        {
            return null;
        }
    }

    private int _arithmeticEnd;
    private int _arithmeticDepth;

    /// <summary>
    /// Arithmetic that starts after <paramref name="opening"/> characters and ends with <paramref name="closing"/>, and past it - or null,
    /// having read nothing, when it does not close so, as $((ls) | wc), a shell in $( ), does not.
    /// </summary>
    private BashArithmetic? TryReadArithmetic(int opening, string closing)
    {
        var start = _at;
        _at += opening;
        try
        {
            var from = _at;
            var value = ReadArithmeticUpTo(closing) ?? new BashArithmeticUnread(Place(from), Place(from), []);
            if (Take(closing)) return value;
        }
        catch (BashNotReadException)
        {
        }

        _at = start;
        return null;
    }

    /// <summary>Arithmetic up to the text that ends it, which is left to read; null when nothing stands there.</summary>
    private BashArithmetic? ReadArithmeticUpTo(string closing)
    {
        var from = _at;
        var parts = ReadArithmeticText(closing);
        var end = _at;
        if (_text.AsSpan(from, end - from).IsWhiteSpace()) return null;

        BashArithmetic? value = null;
        if (++_arithmeticDepth <= 8)
        {
            var outer = _arithmeticEnd;
            try
            {
                (_at, _arithmeticEnd) = (from, end);
                value = ReadArithmetic();
                SkipArithmeticBlanks();
                if (_at != end) value = null;
            }
            catch (BashNotReadException)
            {
                value = null;
            }

            _arithmeticEnd = outer;
        }

        _arithmeticDepth--;
        _at = end;
        return value ?? new BashArithmeticUnread(Place(from), Place(end), parts);
    }

    /// <summary>Goes to where the arithmetic ends - past brackets of its own and what is put in - keeping its text and what is put in.</summary>
    private List<BashPart> ReadArithmeticText(string closing)
    {
        var parts = new List<BashPart>();
        var plain = _at;
        var (depth, brackets, choices) = (0, 0, 0);
        while (true)
        {
            if (AtEnd) throw Refused($"`{closing}` was expected");
            var c = Now;
            if (depth == 0 && brackets == 0)
            {
                if (closing == ":" && ((c == ':' && choices == 0) || c == '}')) break;
                if (closing != ":" && Starts(closing)) break;
                if (closing == "))" && c == ')') throw Refused("`))` was expected");
            }

            if (c is '$' or '"' or '`' || (c == '\'' && closing != "}"))
            {
                AddPlain(parts, plain);
                parts.Add(ReadPart());
                plain = _at;
                continue;
            }

            if (c == '(') depth++;
            if (c == ')') depth--;
            if (c == '[') brackets++;
            if (c == ']') brackets--;
            if (c == '?') choices++;
            if (c == ':' && choices > 0) choices--;
            _at = Math.Min(_at + (c == '\\' ? 2 : 1), _text.Length);
        }

        AddPlain(parts, plain);
        return parts;
    }

    private void SkipArithmeticBlanks()
    {
        while (_at < _arithmeticEnd && (Now is ' ' or '\t' or '\n' or '\r' || SkipContinuation()))
            if (Now is ' ' or '\t' or '\n' or '\r') _at++;
    }

    private string? OperatorHere()
    {
        SkipArithmeticBlanks();
        return _at >= _arithmeticEnd ? null : EveryOperator.FirstOrDefault(found => _at + found.Length <= _arithmeticEnd && Starts(found));
    }

    private BashArithmetic ReadArithmetic()
    {
        var left = ReadArithmeticAssign();
        while (OperatorHere() == ",")
        {
            _at++;
            var right = ReadArithmeticAssign();
            left = new BashArithmeticBinary(left.Start, right.End, ",", left, right);
        }

        return left;
    }

    private BashArithmetic ReadArithmeticAssign()
    {
        var target = ReadArithmeticChoice();
        if (OperatorHere() is not { } found || !AssigningOperators.Contains(found)) return target;
        if (target is not (BashArithmeticName or BashArithmeticWord)) throw Refused($"`{found}` gives a value to something that is not a variable");

        _at += found.Length;
        var value = ReadArithmeticAssign();
        return new BashArithmeticAssign(target.Start, value.End, target, found, value);
    }

    private BashArithmetic ReadArithmeticChoice()
    {
        var test = ReadArithmeticBinary(0);
        if (OperatorHere() != "?") return test;

        _at++;
        var then = ReadArithmetic();
        if (OperatorHere() != ":") throw Refused("`:` was expected after `?`");
        _at++;
        var otherwise = ReadArithmeticAssign();
        return new BashArithmeticChoice(test.Start, otherwise.End, test, then, otherwise);
    }

    private BashArithmetic ReadArithmeticBinary(int level)
    {
        if (level == Binding.Length) return ReadArithmeticUnary();

        var left = ReadArithmeticBinary(level + 1);
        while (OperatorHere() is { } found && Binding[level].Contains(found))
        {
            _at += found.Length;

            // ** alone works from the right: 2 ** 3 ** 2 is 2 to the 9.
            var right = found == "**" ? ReadArithmeticBinary(level) : ReadArithmeticBinary(level + 1);
            left = new BashArithmeticBinary(left.Start, right.End, found, left, right);
        }

        return left;
    }

    private BashArithmetic ReadArithmeticUnary()
    {
        var found = OperatorHere();
        var start = _at;
        if (found is "++" or "--")
        {
            _at += 2;
            SkipArithmeticBlanks();
            if (StartsName(Now))
            {
                var target = ReadArithmeticValue();
                return new BashStep(Place(start), target.End, target, found == "++", false);
            }

            // --5 is the opposite of the opposite of 5.
            _at = start;
            found = found[..1];
        }

        if (found is not ("+" or "-" or "!" or "~")) return ReadArithmeticStepped();

        _at++;
        var operand = ReadArithmeticUnary();
        return new BashArithmeticUnary(Place(start), operand.End, found, operand);
    }

    private BashArithmetic ReadArithmeticStepped()
    {
        var value = ReadArithmeticValue();
        if (value is not BashArithmeticName || OperatorHere() is not ("++" or "--")) return value;

        var up = Now == '+';
        _at += 2;
        return new BashStep(value.Start, Place(_at), value, up, true);
    }

    private BashArithmetic ReadArithmeticValue()
    {
        SkipArithmeticBlanks();
        if (_at >= _arithmeticEnd) throw Refused("a value was expected");

        var start = _at;
        if (Now == '(')
        {
            _at++;
            var inside = ReadArithmetic();
            if (OperatorHere() != ")") throw Refused("`)` was expected");
            _at++;
            return inside with { Start = Place(start), End = Place(_at) };
        }

        var parts = new List<BashPart>();
        var plain = _at;
        while (_at < _arithmeticEnd)
        {
            if (Now is '$' or '"' or '\'' or '`')
            {
                AddPlain(parts, plain);
                parts.Add(ReadPart());
                plain = _at;
            }
            else if (InName(Now) || (Now is '#' or '@' && _at > start))
            {
                _at++;
            }
            else
            {
                break;
            }
        }

        AddPlain(parts, plain);
        if (parts.Count == 0) throw Refused("a value was expected");
        if (parts is not [BashPlain only]) return new BashArithmeticWord(Place(start), Place(_at), new BashWord(Place(start), Place(_at), Joined(parts)));

        if (!StartsName(only.Text[0])) return new BashNumber(only.Start, only.End, only.Text);

        if (!only.Text.All(InName)) throw Refused($"`{only.Text}` is neither a name nor a number");
        var item = _at < _arithmeticEnd && Now == '[' ? ReadSubscript() : null;
        return new BashArithmeticName(Place(start), Place(_at), only.Text, item);
    }
}
