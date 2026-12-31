namespace FixFinder.Core.Analysis.Frontends;

/// <summary>
/// Reads a Bash script into its tree, as Bash's own manual gives its grammar. Bash keeps its tree to itself - bash -n says only
/// whether a script reads - so this is a reader of Axiom's own, which was held against another, mvdan's sh, over whole projects.
/// </summary>
/// <remarks>
/// What a character means in a script turns on where it stands: # starts a comment only where a word could start, and if is a
/// word like any other but at a command's start. So the script is read character by character, each construct by a method of its own.
/// </remarks>
internal sealed partial class BashSyntaxParser
{
    private static readonly HashSet<string> CommandWords = new(StringComparer.Ordinal)
    {
        "if", "then", "elif", "else", "fi", "while", "until", "do", "done", "for", "select", "case", "esac", "function", "{", "}", "[[", "!", "time", "coproc",
    };

    /// <summary>The words that end the commands before them, and can start none.</summary>
    private static readonly HashSet<string> Closers = new(StringComparer.Ordinal) { "then", "elif", "else", "fi", "do", "done", "esac", "}" };

    private static readonly HashSet<string> Declarers = new(StringComparer.Ordinal) { "local", "declare", "typeset", "export", "readonly" };

    private readonly string _text;

    /// <summary>For text a backslash was taken out of, as in `...`: where each of its characters stands in the script.</summary>
    private readonly int[]? _places;

    private readonly List<PendingLines> _pending = [];
    private int _at;
    private int _depth;

    /// <summary>The character that ends the commands being read, where it is not a word: ) for $( ... ), ` for `...`.</summary>
    private char _closing;

    private sealed record PendingLines(string End, bool Quoted, bool TabsLeftOut, int Operator, Action<BashWord, bool> Found);

    private BashSyntaxParser(string text, int[]? places = null)
    {
        _text = text;
        _places = places;
    }

    /// <summary>Reads a whole script, or throws <see cref="BashNotReadException"/> with the place it could not be read past.</summary>
    public static IReadOnlyList<BashStatement> Read(string text) => new BashSyntaxParser(text).ReadAll();

    private IReadOnlyList<BashStatement> ReadAll()
    {
        var statements = ReadStatements();
        SkipBlanksAndLines();
        if (_at < _text.Length) throw Refused($"`{Here()}` closes nothing");
        return statements;
    }

    // ---- where things stand ----

    private int Place(int at) => _places is null ? at : at < _places.Length ? _places[at] : _places.Length == 0 ? 0 : _places[^1] + 1;

    private char Now => _at < _text.Length ? _text[_at] : '\0';

    private char After(int count = 1) => _at + count < _text.Length ? _text[_at + count] : '\0';

    private bool AtEnd => _at >= _text.Length;

    private bool Starts(string what) => string.CompareOrdinal(_text, _at, what, 0, what.Length) == 0;

    private string Here()
    {
        var end = _at;
        while (end < _text.Length && end - _at < 20 && !char.IsWhiteSpace(_text[end])) end++;
        return end == _at ? (AtEnd ? "the end of the file" : "the end of the line") : _text[_at..end];
    }

    private BashNotReadException Refused(string why, int? at = null) => new(why, Place(at ?? _at));

    private bool Take(string what)
    {
        if (!Starts(what)) return false;
        _at += what.Length;
        return true;
    }

    private void Expect(string what, string inPlaceOf)
    {
        if (!Take(what)) throw Refused($"`{what}` was expected {inPlaceOf}, not `{Here()}`");
    }

    // ---- between words ----

    private bool SkipContinuation()
    {
        if (Now != '\\' || After() is not ('\n' or '\r')) return false;
        if (After() == '\r' && After(2) != '\n') return false;
        _at += After() == '\r' ? 3 : 2;
        return true;
    }

    private void SkipBlanks()
    {
        while (!AtEnd)
        {
            if (Now is ' ' or '\t' || (Now == '\r' && After() is '\n' or '\0')) _at++;
            else if (!SkipContinuation()) break;
        }
    }

    /// <summary>Blanks, and a comment to the end of its line.</summary>
    private void SkipBlanksAndComment()
    {
        SkipBlanks();
        if (Now != '#') return;
        while (!AtEnd && Now != '\n' && !(_closing == '`' && Now == '`')) _at++;
    }

    private void SkipBlanksAndLines()
    {
        while (true)
        {
            SkipBlanksAndComment();
            if (Now != '\n' || AtEnd) return;
            EndLine();
        }
    }

    /// <summary>Goes past a line's end, and reads the lines any &lt;&lt;END on it asked for.</summary>
    private void EndLine()
    {
        _at++;
        if (_pending.Count == 0) return;

        var asked = _pending.ToList();
        _pending.Clear();
        foreach (var lines in asked) ReadLines(lines);
    }

    /// <summary>
    /// The lines of a &lt;&lt;END, up to a line that is END alone. With no quotes round END, what is written $name and $( ... ) in them
    /// is put in, as in double quotes; with quotes, they are text as they stand.
    /// </summary>
    private void ReadLines(PendingLines asked)
    {
        var from = _at;
        var bodyEnd = -1;
        while (_at < _text.Length)
        {
            var lineEnd = _text.IndexOf('\n', _at);
            var stop = lineEnd < 0 ? _text.Length : lineEnd;
            var line = _text[_at..stop].TrimEnd('\r');
            if (asked.TabsLeftOut) line = line.TrimStart('\t');
            if (line == asked.End)
            {
                bodyEnd = _at;
                _at = lineEnd < 0 ? _text.Length : lineEnd;
                break;
            }

            // In $( ... ) and `...`, what closes them may stand on END's own line.
            if (_closing != '\0' && line.StartsWith(asked.End, StringComparison.Ordinal) && line[asked.End.Length..].TrimStart().StartsWith(_closing))
            {
                bodyEnd = _at;
                _at = _text.IndexOf(asked.End, _at, StringComparison.Ordinal) + asked.End.Length;
                break;
            }

            _at = lineEnd < 0 ? _text.Length : lineEnd + 1;
        }

        var ended = bodyEnd >= 0;
        if (!ended) bodyEnd = _text.Length;
        var after = _at;

        BashWord body;
        if (asked.Quoted)
        {
            body = new BashWord(Place(from), Place(bodyEnd), [new BashSingleQuoted(Place(from), Place(bodyEnd), _text[from..bodyEnd], false)]);
        }
        else
        {
            _at = from;
            body = new BashWord(Place(from), Place(bodyEnd), ReadQuotedParts(bodyEnd, inLines: true));
        }

        _at = after;
        asked.Found(body, !ended);
    }

    // ---- commands ----

    /// <summary>The commands up to one of the words that ends them, the character that closes what they stand in, or the end.</summary>
    private List<BashStatement> ReadStatements()
    {
        if (++_depth > 200) throw Refused("it is nested more than 200 deep");

        var statements = new List<BashStatement>();
        while (true)
        {
            SkipBlanksAndLines();
            if (AtEnd || EndsCommands()) break;

            var statement = ReadAndOr();
            SkipBlanksAndComment();
            if (Now == '&' && After() != '&')
            {
                _at++;
                statement = statement with { Background = true, End = Place(_at) };
            }
            else if (Now == ';' && After() is not (';' or '&'))
            {
                _at++;
            }
            else if (!AtEnd && Now != '\n' && !EndsCommands())
            {
                throw Refused($"`{Here()}` cannot stand here");
            }

            statements.Add(statement);
        }

        _depth--;
        return statements;
    }

    private bool EndsCommands()
    {
        if (Now == ')' || (Now == ';' && After() is ';' or '&' && Now == ';')) return true;
        if (_closing == '`' && Now == '`') return true;
        return PlainWordHere() is { } word && Closers.Contains(word);
    }

    /// <summary>The plain word that stands here, up to what ends a word; null when it holds quotes or something put in.</summary>
    private string? PlainWordHere()
    {
        var end = _at;
        while (end < _text.Length && !EndsWord(_text[end]))
        {
            if (_text[end] is '$' or '"' or '\'' or '\\' or '`') return _closing == '`' && _text[end] == '`' && end > _at ? _text[_at..end] : null;
            end++;
        }

        return end == _at ? null : _text[_at..end].TrimEnd('\r');
    }

    private static bool EndsWord(char c) => c is ' ' or '\t' or '\n' or '|' or '&' or ';' or '(' or ')' or '<' or '>' or '\0';

    private bool TakeWord(string word)
    {
        SkipBlanks();
        if (PlainWordHere() != word) return false;
        _at += word.Length;
        return true;
    }

    private void ExpectWord(string word, string of, int opened)
    {
        SkipBlanksAndLines();
        if (!TakeWord(word)) throw Refused($"`{word}` was expected for the `{of}` on line {LineOf(opened)}, not `{Here()}`");
    }

    private int LineOf(int at)
    {
        var line = 1;
        for (var index = 0; index < at && index < _text.Length; index++)
            if (_text[index] == '\n') line++;
        return line;
    }

    private BashStatement ReadAndOr()
    {
        var left = ReadPipeline();
        while (true)
        {
            SkipBlanks();
            var both = Starts("&&");
            if (!both && !Starts("||")) return left;

            _at += 2;
            SkipBlanksAndLines();
            var right = ReadPipeline();
            left = new BashStatement(left.Start, right.End, new BashAndOr(left.Start, right.End, left, both, right), []);
        }
    }

    private BashStatement ReadPipeline()
    {
        SkipBlanks();
        var start = _at;
        var negated = false;
        while (PlainWordHere() == "!")
        {
            _at++;
            negated = !negated;
            SkipBlanks();
        }

        var first = ReadCommand();
        var commands = new List<BashStatement> { first };
        while (true)
        {
            SkipBlanks();
            if (Now != '|' || After() == '|') break;

            _at += After() == '&' ? 2 : 1;
            SkipBlanksAndLines();
            commands.Add(ReadCommand());
        }

        var end = commands[^1].End;
        var statement = commands.Count == 1 ? first : new BashStatement(first.Start, end, new BashPipeline(first.Start, end, commands), []);
        return negated ? statement with { Negated = !statement.Negated, Start = Place(start) } : statement;
    }

    private BashStatement ReadCommand()
    {
        SkipBlanks();
        var start = _at;
        if (AtEnd) throw Refused("a command was expected before the end of the file");

        var word = PlainWordHere();
        BashCommand? command = word switch
        {
            "if" => ReadIf(),
            "while" => ReadWhile(until: false),
            "until" => ReadWhile(until: true),
            "for" => ReadFor(),
            "select" => ReadSelect(),
            "case" => ReadCase(),
            "{" => ReadGroup(),
            "function" => ReadFunction(),
            "[[" => ReadTestCommand(),
            "time" or "coproc" => ReadPrefixed(word),
            _ when Now == '(' => ReadParenthesised(),
            _ => null,
        };

        if (command is null && word is not null && Closers.Contains(word)) throw Refused($"`{word}` closes nothing");
        if (command is null) return ReadSimple();

        var redirects = new List<BashRedirect>();
        while (true)
        {
            SkipBlanks();
            if (!TryReadRedirect(redirects)) break;
        }

        return new BashStatement(Place(start), redirects.Count > 0 ? Math.Max(redirects[^1].End, command.End) : command.End, command, redirects);
    }

    private BashIf ReadIf()
    {
        var opened = _at;
        var branches = new List<BashBranch>();
        IReadOnlyList<BashStatement>? otherwise = null;
        var word = "if";
        while (true)
        {
            var from = _at;
            _at += word.Length;
            var test = ReadSome(word, from);
            ExpectWord("then", word, from);
            var body = ReadSome("then", from);
            branches.Add(new BashBranch(Place(from), body[^1].End, test, body));

            if (PlainWordHere() == "elif")
            {
                word = "elif";
                continue;
            }

            if (TakeWord("else")) otherwise = ReadSome("else", opened);
            ExpectWord("fi", "if", opened);
            return new BashIf(Place(opened), Place(_at), branches, otherwise);
        }
    }

    /// <summary>The commands after a word that needs at least one.</summary>
    private List<BashStatement> ReadSome(string after, int opened)
    {
        var statements = ReadStatements();
        return statements.Count > 0 ? statements : throw Refused($"a command was expected after the `{after}` on line {LineOf(opened)}, not `{Here()}`");
    }

    private BashWhile ReadWhile(bool until)
    {
        var opened = _at;
        var word = until ? "until" : "while";
        _at += word.Length;
        var test = ReadSome(word, opened);
        var body = ReadLoopBody(word, opened);
        return new BashWhile(Place(opened), Place(_at), until, test, body);
    }

    private List<BashStatement> ReadLoopBody(string word, int opened)
    {
        SkipBlanksAndLines();

        // for name in words; { ...; } is not in the manual, but Bash reads it.
        if (word is "for" or "select" && PlainWordHere() == "{") return [.. ReadGroup().Body];

        ExpectWord("do", word, opened);
        var body = ReadSome("do", opened);
        ExpectWord("done", word, opened);
        return body;
    }

    private BashCommand ReadFor()
    {
        var opened = _at;
        _at += "for".Length;
        SkipBlanks();
        if (Starts("((")) return ReadCountedFor(opened);
        return ReadForWords("for", opened);
    }

    private BashFor ReadSelect()
    {
        var opened = _at;
        _at += "select".Length;
        SkipBlanks();
        return ReadForWords("select", opened);
    }

    private BashFor ReadForWords(string word, int opened)
    {
        var name = PlainWordHere() ?? throw Refused($"a variable's name was expected after `{word}`, not `{Here()}`");
        _at += name.Length;

        List<BashWord>? words = null;
        SkipBlanksAndLines();
        if (TakeWord("in"))
        {
            words = [];
            while (true)
            {
                SkipBlanksAndComment();
                if (AtEnd || Now is '\n' or ';') break;
                words.Add(ReadWord() ?? throw Refused($"`{Here()}` cannot stand among the words of the `{word}` on line {LineOf(opened)}"));
            }
        }

        SkipBlanks();
        if (Now == ';' && After() != ';') _at++;
        var body = ReadLoopBody(word, opened);
        return new BashFor(Place(opened), Place(_at), name, words, body, word == "select");
    }

    private BashCountedFor ReadCountedFor(int opened)
    {
        _at += 2;
        var first = ReadArithmeticUpTo(";");
        Expect(";", "after the first part of the `for ((`");
        var test = ReadArithmeticUpTo(";");
        Expect(";", "after the test of the `for ((`");
        var from = _at;
        var step = ReadArithmeticUpTo("))");
        if (step is BashArithmeticUnread { Parts: var parts } && parts.Any(part => part is BashPlain plain && plain.Text.Contains(';')))
            throw Refused("a `for ((` has three parts, with a `;` between them", from);
        Expect("))", "to end the `for ((`");
        SkipBlanks();
        if (Now == ';' && After() != ';') _at++;
        var body = ReadLoopBody("for", opened);
        return new BashCountedFor(Place(opened), Place(_at), first, test, step, body);
    }

    private BashCase ReadCase()
    {
        var opened = _at;
        _at += "case".Length;
        SkipBlanks();
        var subject = ReadWord() ?? throw Refused($"a word was expected after `case`, not `{Here()}`");
        ExpectWord("in", "case", opened);

        var choices = new List<BashChoice>();
        while (true)
        {
            SkipBlanksAndLines();
            if (TakeWord("esac")) break;
            if (AtEnd) throw Refused($"`esac` was expected for the `case` on line {LineOf(opened)}, not `{Here()}`");

            var from = _at;
            if (Now == '(') _at++;
            var patterns = new List<BashWord>();
            while (true)
            {
                SkipBlanks();
                patterns.Add(ReadWord() ?? throw Refused($"a pattern was expected, not `{Here()}`"));
                SkipBlanks();
                if (Now != '|') break;
                _at++;
            }

            Expect(")", "after the pattern");
            var body = ReadStatements();
            var bodyEnd = _at;
            var ending = Take(";;&") ? ";;&" : Take(";;") ? ";;" : Take(";&") ? ";&" : "";
            choices.Add(new BashChoice(Place(from), Place(bodyEnd), patterns, body, ending));
            if (ending.Length > 0) continue;

            ExpectWord("esac", "case", opened);
            break;
        }

        return new BashCase(Place(opened), Place(_at), subject, choices);
    }

    private BashGroup ReadGroup()
    {
        var opened = _at;
        _at++;
        var body = ReadSome("{", opened);
        ExpectWord("}", "{", opened);
        return new BashGroup(Place(opened), Place(_at), body, false);
    }

    /// <summary>( ... ), a shell of its own - or (( ... )), arithmetic, unless what follows does not close as arithmetic does.</summary>
    private BashCommand ReadParenthesised()
    {
        var opened = _at;
        if (After() == '(' && TryReadArithmetic(2, "))") is { } value) return new BashArithmeticCommand(Place(opened), Place(_at), value);

        _at = opened + 1;
        var body = ReadInside(')', "(", opened);
        if (body.Count == 0) throw Refused("a command was expected inside `( )`");
        return new BashGroup(Place(opened), Place(_at), body, true);
    }

    /// <summary>The commands up to the character that closes them, and past it.</summary>
    private List<BashStatement> ReadInside(char closing, string opening, int opened)
    {
        var outer = _closing;
        _closing = closing;
        var body = ReadStatements();
        _closing = outer;
        if (Now != closing) throw Refused($"`{closing}` was expected for the `{opening}` on line {LineOf(opened)}, not `{Here()}`");
        _at++;
        return body;
    }

    private BashFunction ReadFunction()
    {
        var opened = _at;
        _at += "function".Length;
        SkipBlanks();
        var name = PlainWordHere() ?? throw Refused($"a name was expected after `function`, not `{Here()}`");
        _at += name.Length;
        SkipBlanks();
        if (Now == '(')
        {
            _at++;
            SkipBlanks();
            Expect(")", "after the function's `(`");
        }

        return ReadFunctionBody(opened, name);
    }

    private BashFunction ReadFunctionBody(int opened, string name)
    {
        SkipBlanksAndLines();
        var at = _at;
        var body = ReadCommand();
        if (body.Command is BashSimple or BashFunction) throw Refused($"`{{` was expected to start `{name}`", at);
        return new BashFunction(Place(opened), body.End, name, body);
    }

    private BashTestCommand ReadTestCommand()
    {
        var opened = _at;
        _at += 2;
        var test = ReadTestEither();
        SkipBlanksAndLines();
        if (PlainWordHere() != "]]") throw Refused($"`]]` was expected for the `[[` on line {LineOf(opened)}, not `{Here()}`");
        _at += 2;
        return new BashTestCommand(Place(opened), Place(_at), test);
    }

    private BashPrefixed ReadPrefixed(string word)
    {
        var opened = _at;
        _at += word.Length;
        SkipBlanks();
        if (word == "time" && PlainWordHere() == "-p") _at += 2;
        SkipBlanks();
        if (AtEnd || Now is '\n' or ';' or ')' or '|' or '&') return new BashPrefixed(Place(opened), Place(_at), word, null);

        var of = word == "time" ? ReadPipeline() : ReadCommand();
        return new BashPrefixed(Place(opened), of.End, word, of);
    }

    /// <summary>A command of words, with the values given before it and where its output goes - or name() and a function's body.</summary>
    private BashStatement ReadSimple()
    {
        var start = _at;
        var end = _at;
        var assignments = new List<BashAssignment>();
        var declared = new List<BashAssignment>();
        var words = new List<BashWord>();
        var redirects = new List<BashRedirect>();
        while (true)
        {
            SkipBlanks();
            if (AtEnd || Now == '#') break;
            if (TryReadRedirect(redirects))
            {
                end = _at;
                continue;
            }

            var declares = words.Count > 0 && words[0].Plain is { } command && Declarers.Contains(command);
            if ((words.Count == 0 || declares) && TryReadAssignment(arraysOnly: false) is { } assignment)
            {
                (words.Count == 0 ? assignments : declared).Add(assignment);
                end = _at;
                continue;
            }

            if (ReadWord() is not { } word) break;
            words.Add(word);
            end = _at;

            if (words.Count > 1 || assignments.Count > 0 || redirects.Count > 0) continue;
            SkipBlanks();
            if (Now != '(') continue;

            var name = _text[start..end];
            var open = _at++;
            SkipBlanks();
            if (Now != ')') throw Refused($"`{Here()}` cannot stand after `{name}(`", open);
            _at++;
            var function = ReadFunctionBody(start, name);
            return new BashStatement(function.Start, function.End, function, []);
        }

        if (words.Count == 0 && assignments.Count == 0 && redirects.Count == 0) throw Refused($"a command was expected, not `{Here()}`");
        return new BashStatement(Place(start), Place(end), new BashSimple(Place(start), Place(end), assignments, words) { Declared = declared }, redirects);
    }

    // ---- values given to variables ----

    private static bool StartsName(char c) => c == '_' || char.IsAsciiLetter(c);

    private static bool InName(char c) => c == '_' || char.IsAsciiLetterOrDigit(c);

    /// <summary>name=, name+= or name[item]=, and what it is given; null, having read nothing, when it is none of these.</summary>
    private BashAssignment? TryReadAssignment(bool arraysOnly)
    {
        var start = _at;
        if (!StartsName(Now)) return null;
        while (InName(Now)) _at++;
        var name = _text[start.._at];

        BashSubscript? item = null;
        if (Now == '[')
        {
            var bracket = _at;
            try
            {
                item = ReadSubscript();
            }
            catch (BashNotReadException)
            {
                RequireBracketCloses(bracket);
                _at = start;
                return null;
            }
        }

        var adds = Now == '+' && After() == '=';
        if (!adds && Now != '=')
        {
            _at = start;
            return null;
        }

        _at += adds ? 2 : 1;
        if (Now == '(' && item is null)
        {
            var items = ReadItems();
            return new BashAssignment(Place(start), Place(_at), name, null, adds, null) { Items = items };
        }

        var value = AtEnd || EndsWord(Now) && !(Now is '<' or '>' && After() == '(') ? null : ReadWord();
        return new BashAssignment(Place(start), Place(_at), name, item, adds, value);
    }

    /// <summary>Where a [ could start an item's place, Bash reads on to the ] that closes it, past line ends, and refuses a script that has none.</summary>
    private void RequireBracketCloses(int bracket)
    {
        var depth = 0;
        for (_at = bracket; !AtEnd;)
        {
            var c = Now;
            if (c is '$' or '"' or '\'' or '`')
            {
                ReadPart();
                continue;
            }

            if (c == '[') depth++;
            _at += c == '\\' ? 2 : 1;
            if (c == ']' && --depth == 0) return;
        }

        throw Refused($"`]` was expected for the `[` on line {LineOf(bracket)}", bracket);
    }

    private List<BashItem> ReadItems()
    {
        var opened = _at;
        _at++;
        var items = new List<BashItem>();
        while (true)
        {
            SkipBlanksAndLines();
            if (Now == ')')
            {
                _at++;
                return items;
            }

            var start = _at;
            BashSubscript? key = null;
            if (Now == '[')
            {
                try
                {
                    key = ReadSubscript();
                    if (Now == '=') _at++;
                    else (key, _at) = (null, start);
                }
                catch (BashNotReadException)
                {
                    RequireBracketCloses(start);
                    (key, _at) = (null, start);
                }
            }

            var value = key is not null && (AtEnd || char.IsWhiteSpace(Now) || Now == ')')
                ? new BashWord(Place(_at), Place(_at), [])
                : ReadWord() ?? throw Refused($"`)` was expected for the `(` on line {LineOf(opened)}, not `{Here()}`");
            items.Add(new BashItem(Place(start), Place(_at), key, value));
        }
    }

    /// <summary>[ ... ] after a name: what is in the brackets, as text, and as arithmetic where it reads as some.</summary>
    private BashSubscript ReadSubscript()
    {
        var opened = _at++;
        var from = _at;
        if (Now is '@' or '*' && After() == ']')
        {
            var all = new BashPlain(Place(from), Place(from + 1), Now.ToString());
            _at += 2;
            return new BashSubscript(Place(opened), Place(_at), all.Text, null, new BashWord(all.Start, all.End, [all]));
        }

        var parts = new List<BashPart>();
        var depth = 0;
        var plain = _at;
        while (true)
        {
            if (AtEnd || Now == '\n') throw Refused("`]` was expected", opened);
            if (Now == ']' && depth == 0) break;
            if (Now is '$' or '"' or '\'' or '`')
            {
                AddPlain(parts, plain);
                parts.Add(ReadPart()!);
                plain = _at;
                continue;
            }

            if (Now == '[') depth++;
            if (Now == ']') depth--;
            _at += Now == '\\' ? 2 : 1;
        }

        AddPlain(parts, plain);
        var end = _at;
        var word = new BashWord(Place(from), Place(end), parts);
        _at = from;
        var worked = ReadArithmeticUpTo("]");
        _at = end + 1;
        return new BashSubscript(Place(opened), Place(_at), _text[from..end], worked, word);
    }

    private void AddPlain(List<BashPart> parts, int from)
    {
        if (_at > from) parts.Add(new BashPlain(Place(from), Place(_at), _text[from.._at]));
    }

    // ---- where output goes and input comes from ----

    private static readonly string[] RedirectOperators = ["&>>", "&>", "<<<", "<<-", "<<", "<>", "<&", ">>", ">&", ">|", "<", ">"];

    private bool TryReadRedirect(List<BashRedirect> redirects)
    {
        var start = _at;
        string? stream = null;
        if (char.IsAsciiDigit(Now))
        {
            while (char.IsAsciiDigit(Now)) _at++;
            stream = _text[start.._at];
        }
        else if (Now == '{')
        {
            _at++;
            while (InName(Now)) _at++;
            if (Now == '}') _at++;
            stream = _text[start.._at];
        }

        var found = Now is '<' or '>' || (stream is null && Now == '&' && After() == '>')
            ? RedirectOperators.FirstOrDefault(Starts)
            : null;
        if (found is null || (found is "<" or ">" && After() == '(' && stream is null))
        {
            _at = start;
            return false;
        }

        _at += found.Length;
        SkipBlanks();
        var target = ReadWord() ?? throw Refused($"a file or a word was expected after `{found}`, not `{Here()}`");
        var index = redirects.Count;
        redirects.Add(new BashRedirect(Place(start), Place(_at), stream, found, target));
        if (found is not ("<<" or "<<-")) return true;

        var quoted = target.Parts.Any(part => part is BashSingleQuoted or BashDoubleQuoted || (part is BashPlain plain && plain.Text.Contains('\\')));
        _pending.Add(new PendingLines(WithoutQuotes(target), quoted, found == "<<-", start,
            (lines, neverEnded) => redirects[index] = redirects[index] with { Lines = lines, NeverEnded = neverEnded }));
        return true;
    }

    /// <summary>A word as Bash reads it once its quotes are taken off, for a word nothing is put into.</summary>
    internal static string WithoutQuotes(BashWord word) => string.Concat(word.Parts.Select(WithoutQuotes));

    private static string WithoutQuotes(BashPart part) => part switch
    {
        BashPlain plain => WithoutBackslashes(plain.Text),
        BashSingleQuoted single => single.Text,
        BashDoubleQuoted both => string.Concat(both.Parts.Select(inside => inside is BashPlain text ? text.Text : WithoutQuotes(inside))),
        BashParameter { Braced: false } parameter => "$" + parameter.Name,
        BashPatternGroup group => group.Text,
        _ => "",
    };

    private static string WithoutBackslashes(string text)
    {
        if (!text.Contains('\\')) return text;
        var kept = new System.Text.StringBuilder();
        for (var index = 0; index < text.Length; index++)
        {
            if (text[index] == '\\' && index + 1 < text.Length) index++;
            kept.Append(text[index]);
        }

        return kept.ToString();
    }
}
