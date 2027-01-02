using System.Text.RegularExpressions;

namespace FixFinder.Core.Analysis.Partitioning;

/// <summary>What a part of a Python file needs to know of a class it holds members of but not the start of.</summary>
/// <param name="Index">Its place among the file's classes, in the order they start.</param>
/// <param name="Name">Its name.</param>
/// <param name="DeclaredOn">The line its class statement starts on, after its decorators.</param>
/// <param name="Declaration">The lines of its decorators and its class statement.</param>
public sealed record PythonClassOutline(int Index, string Name, int DeclaredOn, IReadOnlyList<KeptLine> Declaration) : IClassOutline
{
    /// <summary>The statements directly in its body that give a name of the class a value or a type, those too long to keep left out.</summary>
    public List<IReadOnlyList<KeptLine>> Fields { get; } = [];

    /// <summary>How many functions are written directly in its body, __init__ left out - as <see cref="Checks.ClassTooBig"/> counts them.</summary>
    public int Methods { get; set; }
}

/// <summary>
/// Reads a Python file a line at a time, never holding more of it than the statement being read, to know where it can be cut:
/// before any statement written directly in the file, or directly in a class that is itself written directly in one - never
/// inside a function, a block, a text or a bracket, before an else, elif, except or finally, before the first statement of a
/// class, or between a decorator and what it decorates. A text is read as Python 3.12 reads it, an f-string's holes as code of their own, with quotes of their own;
/// what older versions accept is read the same way. It keeps the names the file binds too, for a call from one part to a
/// function of another, and which of its functions always raise.
/// </summary>
internal sealed partial class PythonMemberReader
{
    private enum Open { Bracket, Text, Hole, Format }

    /// <summary>Something open where the reader is: a bracket, a text, the hole of an f-string, or the format after a hole's colon.</summary>
    private readonly record struct Frame(Open Kind, char Quote = '\0', bool Triple = false, bool HasHoles = false, bool Raw = false);

    /// <summary>A class whose body may still be going on, and how far its statement and its body are indented; -1 before the body's first line.</summary>
    private sealed record OpenClass(PythonClassOutline Outline, int Indent)
    {
        public int BodyIndent { get; set; } = -1;
    }

    private enum Keeping { Nothing, Decorator, Class, Import, Field }

    /// <summary>The most characters of a statement kept for the parts that do not hold it.</summary>
    private const int LongestKept = 4_000;

    /// <summary>The most characters of the file's imports kept, all of them together.</summary>
    private const int MostImportCharacters = 64 * 1024;

    /// <summary>The most names of a statement held while it is read, in case an = after them binds them; past it, they are taken as bound.</summary>
    private const int MostNamesHeld = 1_000;

    /// <summary>
    /// Words of Python's own that only ever start a statement: at the start of a line inside a bracket, they show the bracket
    /// was never closed - a mistake Python says, which must not have the rest of the file read as inside it.
    /// </summary>
    private static readonly HashSet<string> OnlyStartAStatement = new(StringComparer.Ordinal)
    {
        "def", "class", "import", "return", "while", "with", "try", "raise", "assert", "del", "pass", "break", "continue", "global", "nonlocal", "except", "finally",
    };

    private readonly List<Frame> _open = [];
    private readonly List<OpenClass> _classes = [];
    private readonly List<PythonClassOutline> _outlines = [];
    private readonly List<IReadOnlyList<KeptLine>> _imports = [];
    private readonly List<KeptLine> _decorators = [];
    private List<KeptLine> _statement = [];
    private Keeping _keeping;
    private int _statementIndent;
    private bool _joinedToTheNext;
    private bool _afterADecorator;
    private bool _afterADefinition;

    /// <summary>How far the outermost function being read is indented; -1 outside every function.</summary>
    private int _functionIndent = -1;

    /// <summary>
    /// The outermost function being read: where its name is bound, the blocks open in it, its body outermost, and whether
    /// anything in it may bring it back.
    /// </summary>
    private sealed record FunctionRead(string BoundIn, string Name)
    {
        private readonly Stack<BlockRead> _open = new();
        private bool _bodyRaises;

        public bool MayComeBack { get; set; }

        /// <summary>Reads no more of the function, and says whether each way through its body raises.</summary>
        public bool End()
        {
            CloseDownTo(-1);
            return _bodyRaises && !MayComeBack;
        }

        /// <summary>A statement starts with a word, so far in: in the block open there, or in a new one.</summary>
        public void Starts(string word, int indent, bool raises)
        {
            CloseDownTo(indent);
            if (_open.Count == 0 || _open.Peek().Indent < indent) _open.Push(new BlockRead(indent));
            _open.Peek().Starts(word, raises);
        }

        private void CloseDownTo(int indent)
        {
            while (_open.Count > 0 && _open.Peek().Indent > indent)
            {
                var raises = _open.Pop().AlwaysRaises;
                if (_open.Count > 0) _open.Peek().ArmRaises = raises;
                else _bodyRaises = raises;
            }
        }
    }

    /// <summary>
    /// A block of a function's code by whether a statement of it always raises, and nothing after that runs: a raise, or an if
    /// whose every way - the if, each elif and the else it has - is such a block. A way written on the line of its if is taken as
    /// one that goes on.
    /// </summary>
    private sealed class BlockRead(int indent)
    {
        private bool _raises, _isAnIf, _hasAnElse, _waysBeforeRaise;

        public int Indent => indent;

        /// <summary>Whether the block just read inside this one, a way of its if, always raises.</summary>
        public bool ArmRaises { get; set; }

        public bool AlwaysRaises => _raises || _isAnIf && _hasAnElse && _waysBeforeRaise && ArmRaises;

        public void Starts(string word, bool raises)
        {
            if (_isAnIf && word is "elif" or "else")
            {
                _waysBeforeRaise &= ArmRaises;
                _hasAnElse = word is "else";
            }
            else
            {
                (_raises, _isAnIf, _hasAnElse, _waysBeforeRaise) = (AlwaysRaises || raises, word is "if", false, true);
            }

            ArmRaises = false;
        }
    }

    private FunctionRead? _function;

    /// <summary>Whether the statement before the one being read is a decorator, wherever it is written.</summary>
    private bool _decorated, _startsWithAnAt;

    // The names of the statement being read: those an = after them would bind, whether each further one is bound as it is read
    // - after import, as, for, del, global - and where. Read only outside functions, but for global.
    private readonly List<ulong> _namesHeld = [];
    private bool _bindsWhatFollows;
    private bool _bindsUntilIn;
    private bool _afterImport;
    private string _boundIn = NamesBound.InTheFile;

    private readonly HashSet<string> _importsKept = new(StringComparer.Ordinal);
    private long _importCharacters;

    public int LinesRead { get; private set; }

    /// <summary>Every class written directly in the file, or directly in another that is.</summary>
    public IReadOnlyList<PythonClassOutline> Classes => _outlines;

    /// <summary>The import statements written directly in the file, each once.</summary>
    public IReadOnlyList<IReadOnlyList<KeptLine>> Imports => _imports;

    /// <summary>Whether an import was too long to keep, or one too many, so a part may use a name it is not shown the import of.</summary>
    public bool ImportsLeftOut { get; private set; }

    /// <summary>The names the file binds, in itself and in each class.</summary>
    public NamesBound Names { get; } = new();

    /// <summary>Whether the file imports every name of some module, by from ... import *: any name may be one of them.</summary>
    public bool ImportsEveryNameOfAModule { get; private set; }

    /// <summary>Whether it does so inside an if, a try or a with, where no part but the one that holds it is shown it.</summary>
    public bool ImportsEveryNameInABlock { get; private set; }

    /// <summary>Whether the file can be cut before the line just read: after <see cref="LastLineOfCode"/>, so what is written above a statement stays with it.</summary>
    public bool CanCutBefore { get; private set; }

    /// <summary>Whether the statement before the one the line just read starts is a function or a class, whole.</summary>
    public bool AfterADefinition { get; private set; }

    /// <summary>Whether the line just read holds code, or part of a statement: not one that is blank, or a comment alone.</summary>
    public bool HeldCode => _lineOfCode == LinesRead;

    /// <summary>The last line before the one just read that holds code, or part of a statement.</summary>
    public int LastLineOfCode { get; private set; }

    /// <summary>The classes the statement the line just read starts is written in, by their places, outermost first.</summary>
    public IReadOnlyList<int> OpenClasses() => [.. _classes.Take(_classesRoundTheStatement).Select(open => open.Outline.Index)];

    /// <summary>Whether a text, a bracket or a line joined to the next is still open: at the file's end, a mistake in how it is written.</summary>
    public bool InsideAStatement => _open.Count > 0 || _joinedToTheNext;

    private int _lineOfCode;

    /// <summary>How many classes the statement was written in as it started: a class statement ends on its own line with its class one more.</summary>
    private int _classesRoundTheStatement;

    public void Read(string line)
    {
        LinesRead++;
        LastLineOfCode = _lineOfCode;
        CanCutBefore = false;

        var from = 0;
        if (InsideAStatement && !_joinedToTheNext && ABracketWasNeverClosed(line))
        {
            _open.Clear();
            EndStatement();
        }

        if (!InsideAStatement)
        {
            var indent = IndentOf(line, out from);
            if (from == line.Length || line[from] == '#') return;
            StartStatement(line, from, indent);
        }

        _lineOfCode = LinesRead;
        if (_keeping != Keeping.Nothing) _statement.Add(new KeptLine(line, LinesRead));
        ReadCode(line, from);
        if (!InsideAStatement) EndStatement();
    }

    /// <summary>A call that ends the program, which comes back no more than a raise does.</summary>
    [GeneratedRegex(@"^\s*(?:sys\.exit|os\._exit)\s*\(")]
    private static partial Regex EndsTheProgram();

    /// <summary>Whether a line shows that what is open round it was never closed, by starting as only a statement can. A text of three quotes may hold any line.</summary>
    private bool ABracketWasNeverClosed(string line)
    {
        foreach (var open in _open)
            if (open is { Kind: Open.Text, Triple: true }) return false;
        IndentOf(line, out var from);
        return from < line.Length && char.IsAsciiLetterLower(line[from]) && OnlyStartAStatement.Contains(WordAt(line, from));
    }

    /// <summary>How far a line is indented, a tab going to the next multiple of 8 as Python counts it, and where its first character after that is.</summary>
    private static int IndentOf(string line, out int from)
    {
        var indent = 0;
        for (from = 0; from < line.Length; from++)
        {
            if (line[from] == ' ') indent++;
            else if (line[from] == '\t') indent += 8 - indent % 8;
            else if (line[from] == '\f') indent = 0;
            else break;
        }

        return indent;
    }

    private void StartStatement(string line, int from, int indent)
    {
        while (_classes.Count > 0 && indent <= _classes[^1].Indent) _classes.RemoveAt(_classes.Count - 1);
        var startsAClassBody = _classes.Count > 0 && _classes[^1].BodyIndent < 0;
        if (startsAClassBody) _classes[^1].BodyIndent = indent;
        _classesRoundTheStatement = _classes.Count;

        _keeping = Keeping.Nothing;
        (_decorated, _startsWithAnAt) = (_startsWithAnAt, line[from] == '@');
        if (_functionIndent >= 0 && indent <= _functionIndent) EndFunction();
        var word = WordAt(line, from);
        _function?.Starts(word, indent, raises: word is "raise" && !line.Contains("NotImplementedError", StringComparison.Ordinal) || word is "sys" or "os" && EndsTheProgram().IsMatch(line));

        var defines = word is "def" or "class" || word is "async" && WordAt(line, SkipSpaces(line, from + word.Length)) is "def";
        StartNames(line, from, indent, word, defines);

        if (indent != (_classes.Count == 0 ? 0 : _classes[^1].BodyIndent)) return;
        if (word is "else" or "elif" or "except" or "finally") return;

        CanCutBefore = !_afterADecorator && !startsAClassBody;
        AfterADefinition = _afterADefinition;
        _statementIndent = indent;
        _statement = [];

        _afterADefinition = defines;
        _afterADecorator = line[from] == '@';
        _keeping = _afterADecorator ? Keeping.Decorator
            : word is "class" ? Keeping.Class
            : _classes.Count == 0 && word is "import" or "from" ? Keeping.Import
            : _classes.Count > 0 && word.Length > 0 && !defines && GivesAName(line, from + word.Length) ? Keeping.Field
            : Keeping.Nothing;

        if (defines && word is not "class")
        {
            _decorators.Clear();
            if (_classes.Count > 0 && NameAfter("def", line, from) != "__init__") _classes[^1].Outline.Methods++;
        }
    }

    /// <summary>
    /// Ends the function being read. Where a statement of its body always raises, with no return and no yield anywhere in it - a
    /// function inside it counted, to be sure - each call of it raises.
    /// </summary>
    private void EndFunction()
    {
        if (_function is { } ending && ending.End()) Names.AlwaysRaises(ending.BoundIn, ending.Name);
        _function = null;
        _functionIndent = -1;
    }

    /// <summary>Says there are no more lines, so what the last function does is known.</summary>
    public void EndTheFile()
    {
        if (!InsideAStatement) EndFunction();
    }

    /// <summary>The name a def or a class statement gives what it defines.</summary>
    private static string NameAfter(string keyword, string line, int from) =>
        WordAt(line, SkipSpaces(line, line.IndexOf(keyword, from, StringComparison.Ordinal) + keyword.Length));

    /// <summary>Starts reading the names a statement binds: a def or class binds its own at once.</summary>
    private void StartNames(string line, int from, int indent, string word, bool defines)
    {
        _namesHeld.Clear();
        _bindsUntilIn = _afterImport = false;
        _bindsWhatFollows = word is "case";
        _boundIn = _classes.Count == 0 ? NamesBound.InTheFile : _classes[^1].Outline.Name;
        if (!defines) return;

        var name = NameAfter(word is "class" ? "class" : "def", line, from);
        if (word is "class") Names.BindClass(name);
        if (_functionIndent >= 0) return;
        Names.Bind(_boundIn, NamesBound.HashOf(name));
        if (word is "class") return;
        _functionIndent = indent;

        // What decorates a function may catch what it raises, and an async one raises only once it is waited for.
        _function = new FunctionRead(_boundIn, name) { MayComeBack = _decorated || word is "async" };
    }

    /// <summary>Reads a word of code outside every text: one that says the names after it are bound, a name one of those bound, or one an = after it may bind.</summary>
    private void ReadWord(ReadOnlySpan<char> word)
    {
        if (word is "global")
        {
            _bindsWhatFollows = true;
            _boundIn = NamesBound.InTheFile;
            return;
        }

        if (_function is { } function && word is "return" or "yield") function.MayComeBack = true;
        if (_functionIndent >= 0 && !_bindsWhatFollows) return;

        switch (word)
        {
            case "import":
                _bindsWhatFollows = _afterImport = true;
                return;
            case "as" or "del":
                _bindsWhatFollows = true;
                return;
            case "for" when _open.Count == 0:
                _bindsWhatFollows = _bindsUntilIn = true;
                return;
            case "in" when _bindsUntilIn:
                _bindsWhatFollows = _bindsUntilIn = false;
                return;
        }

        var name = NamesBound.HashOf(word);
        if (_bindsWhatFollows) Names.Bind(_boundIn, name);
        else if (_namesHeld.Count < MostNamesHeld) _namesHeld.Add(name);
        else Names.Bind(_boundIn, name);
    }

    /// <summary>Reads an = outside every text: one that gives a value to the names before it binds them, and := the name just before it.</summary>
    private void ReadEquals(string line, int at)
    {
        if (_functionIndent >= 0 || at + 1 < line.Length && line[at + 1] == '=') return;
        var before = at > 0 ? line[at - 1] : ' ';
        if (before == ':' && _namesHeld.Count > 0 && _open.Count > 0) Names.Bind(_boundIn, _namesHeld[^1]);
        if (_open.Count > 0) return;

        // ==, !=, <= and >= compare; <<= and >>= give a value, as += does.
        var compares = before is '=' or '!' || before is '<' or '>' && !(at > 1 && line[at - 2] == before);
        if (compares) return;
        foreach (var name in _namesHeld) Names.Bind(_boundIn, name);
        _namesHeld.Clear();
    }

    private void EndStatement()
    {
        switch (_keeping)
        {
            case Keeping.Decorator:
                _decorators.AddRange(_statement);
                break;

            case Keeping.Class:
                var declared = _statement[0];
                var outline = new PythonClassOutline(_outlines.Count, NameAfter("class", declared.Text, 0), declared.Line, [.. _decorators, .. _statement]);
                _outlines.Add(outline);
                _classes.Add(new OpenClass(outline, _statementIndent));
                _decorators.Clear();
                break;

            case Keeping.Import:
                KeepImport();
                break;

            case Keeping.Field when _statement.Sum(kept => kept.Text.Length) <= LongestKept:
                _classes[^1].Outline.Fields.Add(_statement);
                break;
        }

        _keeping = Keeping.Nothing;
        _statement = [];
    }

    /// <summary>Keeps the import just read for the parts that do not hold it, unless the file makes the same one before.</summary>
    private void KeepImport()
    {
        var characters = _statement.Sum(kept => (long)kept.Text.Length);
        if (characters > LongestKept || _importCharacters + characters > MostImportCharacters) ImportsLeftOut = true;
        else if (_importsKept.Add(string.Join('\n', _statement.Select(kept => kept.Text.Trim()))))
        {
            _importCharacters += characters;
            _imports.Add(_statement);
        }
    }

    /// <summary>Whether what follows a statement's first word gives it a value or a type: = but not ==, or a colon.</summary>
    private static bool GivesAName(string line, int from)
    {
        var next = SkipSpaces(line, from);
        return next < line.Length && (line[next] == ':' || line[next] == '=' && (next + 1 == line.Length || line[next + 1] != '='));
    }

    private static int SkipSpaces(string line, int from)
    {
        while (from < line.Length && line[from] is ' ' or '\t') from++;
        return from;
    }

    private static bool IsNamePart(char character) => char.IsLetterOrDigit(character) || character == '_';

    private static string WordAt(string line, int from)
    {
        var end = from;
        while (end < line.Length && IsNamePart(line[end])) end++;
        return line[from..end];
    }

    /// <summary>Reads a line's characters from <paramref name="from"/>, keeping what they open and close.</summary>
    private void ReadCode(string line, int from)
    {
        _joinedToTheNext = false;
        var at = from;
        while (at < line.Length)
        {
            var inside = _open.Count == 0 ? (Frame?)null : _open[^1];
            at = inside switch
            {
                { Kind: Open.Text } text => ReadText(line, at, text),
                { Kind: Open.Format } => ReadFormat(line, at),
                _ => ReadCharacter(line, at, inside),
            };
            if (at < 0) return;
        }

        // A text of one quote ends with its line unless a \ joins the next: one left open is a mistake the parser says, and
        // is let go of here so the lines after it are read as the code they are.
        if (!_joinedToTheNext && _open.Count > 0 && _open[^1] is { Kind: Open.Text, Triple: false }) _open.RemoveAt(_open.Count - 1);
    }

    /// <summary>Reads one character of code; gives where the next is, or -1 when the rest of the line is a comment.</summary>
    private int ReadCharacter(string line, int at, Frame? inside)
    {
        if (IsNamePart(line[at]))
        {
            var end = at + 1;
            while (end < line.Length && IsNamePart(line[end])) end++;

            // The letters before a quote say what kind of text it opens, and name nothing.
            var opensAText = end < line.Length && end - at <= 2 && line[end] is '"' or '\'';
            if (!opensAText && inside is null or { Kind: Open.Bracket }) ReadWord(line.AsSpan(at, end - at));
            return end;
        }

        switch (line[at])
        {
            case '=' when inside is null or { Kind: Open.Bracket }:
                ReadEquals(line, at);
                break;
            case '*' when _afterImport:
                ImportsEveryNameOfAModule = true;
                if (_keeping != Keeping.Import) ImportsEveryNameInABlock = true;
                break;
            case ';' when inside is null:
                _namesHeld.Clear();
                _bindsWhatFollows = _bindsUntilIn = _afterImport = false;
                break;
            case '#':
                return -1;
            case '"' or '\'':
                return OpenText(line, at);
            case '(' or '[' or '{':
                _open.Add(new Frame(Open.Bracket));
                break;
            case ')' or ']' when inside is { Kind: Open.Bracket }:
            case '}' when inside is not null:
                _open.RemoveAt(_open.Count - 1);
                break;
            case ':' when inside is { Kind: Open.Hole }:
                _open[^1] = new Frame(Open.Format);
                break;
            case '\\' when at == line.Length - 1:
                _joinedToTheNext = true;
                break;
        }

        return at + 1;
    }

    /// <summary>Opens the text whose first quote is at <paramref name="at"/>, by the letters before it: r, b, u, f and t in either case.</summary>
    private int OpenText(string line, int at)
    {
        var quote = line[at];
        var prefix = at;
        while (prefix > 0 && IsNamePart(line[prefix - 1])) prefix--;
        var letters = at - prefix <= 2 ? line.AsSpan(prefix, at - prefix) : [];
        var triple = at + 2 < line.Length && line[at + 1] == quote && line[at + 2] == quote;
        _open.Add(new Frame(Open.Text, quote, triple, letters.ContainsAny("fFtT"), letters.ContainsAny('r', 'R')));
        return at + (triple ? 3 : 1);
    }

    private int ReadText(string line, int at, Frame text)
    {
        var character = line[at];
        if (character == '\\')
        {
            if (at == line.Length - 1)
            {
                _joinedToTheNext = !text.Triple;
                return line.Length;
            }

            // In an f-string a \ does not keep a { from opening a hole, but \N{DASH} names a character.
            if (text.HasHoles && line[at + 1] == '{') return at + 1;
            if (text is { HasHoles: true, Raw: false } && line[at + 1] == 'N' && at + 2 < line.Length && line[at + 2] == '{')
                return line.IndexOf('}', at) is var named && named > 0 ? named + 1 : line.Length;
            return at + 2;
        }

        if (character == text.Quote && (!text.Triple || at + 2 < line.Length && line[at + 1] == text.Quote && line[at + 2] == text.Quote))
        {
            _open.RemoveAt(_open.Count - 1);
            return at + (text.Triple ? 3 : 1);
        }

        if (text.HasHoles && character == '{')
        {
            if (at + 1 < line.Length && line[at + 1] == '{') return at + 2;
            _open.Add(new Frame(Open.Hole));
        }

        return at + 1;
    }

    private int ReadFormat(string line, int at)
    {
        if (line[at] == '{') _open.Add(new Frame(Open.Hole));
        else if (line[at] == '}') _open.RemoveAt(_open.Count - 1);
        return at + 1;
    }
}
