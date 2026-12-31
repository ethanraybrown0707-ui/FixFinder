using System.Text;
using System.Text.RegularExpressions;

namespace FixFinder.Core.Analysis.Partitioning;

/// <summary>
/// Reads a Java file one line at a time, as Java's own parser reads it - its comments, strings, characters and text blocks
/// passed over - and keeps track of where each member of each class starts and ends: a field, a method, a constructor, an
/// initialiser, or a class written inside one. After each line it says whether the file can be cut there, between two
/// members, so that a part of it holds whole members only; and it keeps an outline of every class - how it is declared, its
/// fields, how many methods it has - for each part to be read with.
/// </summary>
public sealed partial class JavaMemberReader
{
    /// <summary>The most characters of a member's declaration kept, to read what kind of member it is: longer ones are field initialisers, as a rule.</summary>
    private const int MostDeclarationCharacters = 8_000;

    /// <summary>A field's declaration longer than this is kept without its initialiser, which a part needs only to know the field is there.</summary>
    public const int LongestFieldKeptWhole = 300;

    /// <summary>The most characters kept of the file's package and imports.</summary>
    private const int MostPrologueCharacters = 64 * 1024;

    /// <summary>A brace that is open: a class's body, or any other - a method's, an initialiser's, an array's.</summary>
    private sealed record OpenBrace(bool IsClassBody, int ClassIndex)
    {
        /// <summary>For an enum's body, whether its constants are still being read: no cut falls among them.</summary>
        public bool ReadingEnumConstants { get; set; }
    }

    /// <summary>What can change the reading inside a method's body: a brace, a quote, or the start of a comment.</summary>
    private static readonly System.Buffers.SearchValues<char> MattersInsideABody = System.Buffers.SearchValues.Create("{}\"'/");

    private readonly List<OpenBrace> _openBraces = [];
    private readonly List<JavaClassOutline> _classes = [];
    private readonly StringBuilder _prologue = new();
    private readonly StringBuilder _declaration = new();

    private bool _insideBlockComment;
    private bool _insideTextBlock;

    // The member being read at the level of the innermost class body, if any.
    private bool _memberStarted;
    private int _memberFirstLine;
    private int _parenthesesOpen;
    private bool _equalsSeen;
    private bool _parenthesisBeforeEquals;
    private int _equalsAt = -1;
    private bool _declarationCut;
    private string? _methodName;

    /// <summary>
    /// How many methods of each name each class still open has, by the class's index - kept only while it is open, so the
    /// memory is that of the classes open at once, and the names written more than once are kept with the class as it closes.
    /// </summary>
    private readonly Dictionary<int, Dictionary<string, int>> _methodNamesOfOpenClasses = [];

    // The methods of each open class by name and how many parameters each takes - "perBox/1" - and "perBox/*" for one that
    // takes a variable number, or whose parameters could not be counted.
    private readonly Dictionary<int, Dictionary<string, int>> _methodsByArgumentsOfOpenClasses = [];

    // The parameters of the method whose declaration is being read, counted while its own parentheses are open: the commas
    // between them outside any type's angle brackets, whether anything is written between the parentheses at all, and
    // whether its last takes a variable number of arguments. Its count is known once they close; null when it could not be.
    private bool _countingParameters;
    private int _commasBetweenParameters;
    private int _angleBracketsOpen;
    private bool _parameterWritten;
    private bool _takesVariableArguments;
    private int? _parameterCount;
    private bool _somethingEndedOnThisLine;

    // The method whose body is being read, a line at a time: whether the last statement read directly in the body throws,
    // whether anything in it may bring it back to what called it, and whether the line before ended a statement - so an if's
    // throw on a line of its own is not taken for one that always runs.
    private bool _endsInAThrow;
    private bool _mayComeBack;
    private bool _afterAStatement;

    /// <summary>The number of the last line read.</summary>
    public int LinesRead { get; private set; }

    /// <summary>Every class read so far, in the order their bodies opened.</summary>
    public IReadOnlyList<JavaClassOutline> Classes => _classes;

    /// <summary>The file's package and imports, on one line, as a part that starts after them needs them.</summary>
    public string Prologue => _prologue.ToString();

    /// <summary>Whether the file's package and imports were longer than Axiom keeps.</summary>
    public bool PrologueCut { get; private set; }

    /// <summary>The line the package and imports start on.</summary>
    public int PrologueLine { get; private set; } = 1;

    /// <summary>
    /// Whether the file can be cut after the last line read: no member, comment or text block is open, and the innermost brace
    /// is a class's body (or none is open) whose enum constants, if any, have been read.
    /// </summary>
    public bool CanCutHere =>
        !_memberStarted && !_insideBlockComment && !_insideTextBlock && _parenthesesOpen == 0 &&
        (_openBraces.Count == 0 || _openBraces[^1] is { IsClassBody: true, ReadingEnumConstants: false });

    /// <summary>
    /// Whether the file is best cut after the last line read: it can be, and a member, a class's declaration or a class ended
    /// on it - so the comments and annotations before a member stay with it, in the part that holds it.
    /// </summary>
    public bool EndsAMember => CanCutHere && _somethingEndedOnThisLine;

    /// <summary>The classes whose bodies are open after the last line read, outermost first, by their place in <see cref="Classes"/>.</summary>
    public IReadOnlyList<int> OpenClasses() => [.. _openBraces.Where(brace => brace.IsClassBody).Select(brace => brace.ClassIndex)];

    /// <summary>How many braces are open after the last line read - all of them class bodies when the file can be cut there.</summary>
    public int BracesOpen => _openBraces.Count;

    /// <summary>Reads the next line of the file.</summary>
    public void Read(string line)
    {
        LinesRead++;
        _somethingEndedOnThisLine = false;
        FollowTheMethodsEnd(line);
        var at = 0;

        while (at < line.Length)
        {
            if (_insideBlockComment)
            {
                var end = line.IndexOf("*/", at, StringComparison.Ordinal);
                if (end < 0) return;
                _insideBlockComment = false;
                at = end + 2;
                Keep(' ');
                continue;
            }

            if (_insideTextBlock)
            {
                at = PastTextBlockEnd(line, at);
                continue;
            }

            // Inside a method's body only braces, quotes and comments matter here, so the characters between them are passed over at once.
            if (!AtMemberLevel && (_declarationCut || !_memberStarted))
            {
                var next = line.AsSpan(at).IndexOfAny(MattersInsideABody);
                if (next < 0) break;
                at += next;
            }

            var character = line[at];

            if (character == '/' && at + 1 < line.Length && line[at + 1] == '/')
                break;

            if (character == '/' && at + 1 < line.Length && line[at + 1] == '*')
            {
                _insideBlockComment = true;
                at += 2;
                continue;
            }

            if (character == '"' && at + 2 < line.Length && line[at + 1] == '"' && line[at + 2] == '"')
            {
                StartMemberHere();
                // A text block's lines cannot be put on one line - its opening quotes must end theirs - so a declaration holding one is not kept whole.
                _declarationCut = true;
                _insideTextBlock = true;
                at = PastTextBlockEnd(line, at + 3);
                continue;
            }

            if (character is '"' or '\'')
            {
                StartMemberHere();
                var end = PastQuoted(line, at, character);
                Keep(line.AsSpan(at, end - at));
                at = end;
                continue;
            }

            if (char.IsWhiteSpace(character))
            {
                Keep(' ');
                at++;
                continue;
            }

            Significant(character, line, at);
            at++;
        }

        Keep(' ');
    }

    /// <summary>
    /// Keeps, of a method whose body is open where a line starts, whether it always throws: its last statement is a throw
    /// written directly in its body, and no return is anywhere in it. A throw that is not at the start of its line is not
    /// seen, and leaves the method one that may come back.
    /// </summary>
    private void FollowTheMethodsEnd(string line)
    {
        if (AtMemberLevel || !_parenthesisBeforeEquals || _equalsSeen || _mayComeBack || _insideBlockComment || _insideTextBlock) return;
        var code = line.AsSpan().Trim();
        if (code.IsEmpty || code.StartsWith("//")) return;

        if (code.Contains("return", StringComparison.Ordinal)) _mayComeBack = true;
        var directlyInTheBody = _openBraces.Count > 1 && _openBraces[^2].IsClassBody;
        if (directlyInTheBody && _afterAStatement && code[0] != '}') _endsInAThrow = code.StartsWith("throw ") && !SaysNotWrittenYet(code);
        _afterAStatement = EndsAStatement(code);
    }

    /// <summary>A body opened: what follows its brace on the line is read for what may bring the method back.</summary>
    private void StartFollowingTheMethod(ReadOnlySpan<char> restOfTheLine)
    {
        _endsInAThrow = false;
        _mayComeBack = restOfTheLine.Contains("return", StringComparison.Ordinal);
        _afterAStatement = restOfTheLine.Trim() is var rest && (rest.IsEmpty || rest.StartsWith("//") || EndsAStatement(rest));
    }

    private static bool EndsAStatement(ReadOnlySpan<char> code) =>
        code[^1] is ';' or '{' or '}' && !code.Contains("//", StringComparison.Ordinal) && !code.Contains("/*", StringComparison.Ordinal);

    /// <summary>Whether a throw says only that a method is not written yet, so the one that runs is a class's made from this one.</summary>
    private static bool SaysNotWrittenYet(ReadOnlySpan<char> thrown) =>
        thrown.Contains("UnsupportedOperationException", StringComparison.Ordinal) || thrown.Contains("NotImplementedException", StringComparison.Ordinal);

    /// <summary>Where a quoted string or character ends - after its closing quote, or at the end of the line if it has none.</summary>
    private static int PastQuoted(string line, int start, char quote)
    {
        var at = start + 1;
        while (at < line.Length)
        {
            if (line[at] == '\\') { at += 2; continue; }
            if (line[at] == quote) return at + 1;
            at++;
        }

        return line.Length;
    }

    /// <summary>Reads a text block's text up to its closing three quotes, or to the end of the line when they are on a later one.</summary>
    private int PastTextBlockEnd(string line, int at)
    {
        while (at < line.Length)
        {
            if (line[at] == '\\') { at += 2; continue; }
            if (at + 2 < line.Length && line[at] == '"' && line[at + 1] == '"' && line[at + 2] == '"')
            {
                _insideTextBlock = false;
                Keep("\"\"\"");
                return at + 3;
            }

            at++;
        }

        Keep(line.AsSpan(Math.Min(at, line.Length)));
        return line.Length;
    }

    /// <summary>Whether the innermost open brace is a class's body - or none is open - so a character here belongs to one of its members.</summary>
    private bool AtMemberLevel => _openBraces.Count == 0 || _openBraces[^1].IsClassBody;

    /// <summary>Reads a character that is code - not a comment, and not white space - where it stands in the members.</summary>
    private void Significant(char character, string line, int at)
    {
        StartMemberHere();

        if (!AtMemberLevel)
        {
            // An initialiser's braces - an array's, an anonymous class's - are kept with its field, so the field is kept as written.
            Keep(character);
            if (character == '{') _openBraces.Add(new OpenBrace(false, -1));
            else if (character == '}') CloseBrace();
            return;
        }

        SignificantAtMemberLevel(character, line, at);
    }

    /// <summary>Starts a member at the code read now, when it is at a class body's level - or the file's - and no member is being read.</summary>
    private void StartMemberHere()
    {
        if (AtMemberLevel && !_memberStarted)
        {
            _memberStarted = true;
            _memberFirstLine = LinesRead;
            _parenthesesOpen = 0;
            _equalsSeen = false;
            _parenthesisBeforeEquals = false;
            _equalsAt = -1;
            _declarationCut = false;
            _methodName = null;
            _countingParameters = false;
            _takesVariableArguments = false;
            _parameterCount = null;
            _endsInAThrow = false;
            _mayComeBack = false;
            _declaration.Clear();
        }
    }

    /// <summary>Reads a character of a member's declaration, at a class body's level: what it says of the member's kind and end.</summary>
    private void SignificantAtMemberLevel(char character, string line, int at)
    {
        if (_countingParameters) CountParameters(character, line, at);

        switch (character)
        {
            case '(' or '[':
                if (character == '(' && _parenthesesOpen == 0 && !_equalsSeen && !_parenthesisBeforeEquals && !NamesAnAnnotation(_declaration))
                {
                    _parenthesisBeforeEquals = true;
                    _methodName = LastWord(_declaration);
                    _countingParameters = true;
                    _commasBetweenParameters = 0;
                    _angleBracketsOpen = 0;
                    _parameterWritten = false;
                }

                _parenthesesOpen++;
                Keep(character);
                break;
            case ')' or ']':
                _parenthesesOpen = Math.Max(0, _parenthesesOpen - 1);
                Keep(character);
                break;
            case '=' when _parenthesesOpen == 0 && !IsPartOfAnOperator(line, at):
                if (!_equalsSeen) _equalsAt = _declaration.Length;
                _equalsSeen = true;
                Keep(character);
                break;
            case ';' when _parenthesesOpen == 0:
                Keep(character);
                EndMemberAtSemicolon();
                break;
            case ',' when _parenthesesOpen == 0 && _openBraces.Count > 0 && _openBraces[^1].ReadingEnumConstants:
                Keep(character);
                break;
            case '{':
                Keep(character);
                OpenBraceAtMemberLevel();
                StartFollowingTheMethod(line.AsSpan(at + 1));
                break;
            case '}':
                // A class's body closes - the member being read, if any, ends with it: an enum's last constants with no ; after them.
                if (_memberStarted && _openBraces.Count > 0 && _openBraces[^1].ReadingEnumConstants) KeepEnumConstants();
                if (_memberStarted) Abandon();
                _memberStarted = false;
                CloseBrace();
                break;
            default:
                Keep(character);
                break;
        }
    }

    /// <summary>
    /// Reads a character between a method's own parentheses, before the switch above counts it: a comma outside a type's
    /// angle brackets - Map&lt;String, Integer&gt; is one parameter - is between two parameters, and what an annotation's own
    /// parentheses hold is passed over. Anything a parameter list cannot hold leaves the method's parameters uncounted.
    /// </summary>
    private void CountParameters(char character, string line, int at)
    {
        if (_parenthesesOpen != 1) return;
        switch (character)
        {
            case ')':
                _parameterCount = _parameterWritten ? _commasBetweenParameters + 1 : 0;
                _countingParameters = false;
                return;
            case '<':
                _angleBracketsOpen++;
                break;
            case '>':
                _angleBracketsOpen = Math.Max(0, _angleBracketsOpen - 1);
                break;
            case ',' when _angleBracketsOpen == 0:
                _commasBetweenParameters++;
                break;
            case '.' when at + 2 < line.Length && line[at + 1] == '.' && line[at + 2] == '.':
                _takesVariableArguments = true;
                break;
            case '{' or '}' or ';' or '=':
                _countingParameters = false;
                return;
        }

        _parameterWritten = true;
    }

    /// <summary>Whether an = is part of ==, !=, &lt;=, &gt;=, or a compound assignment, rather than an initialiser's.</summary>
    private static bool IsPartOfAnOperator(string line, int at) =>
        at + 1 < line.Length && line[at + 1] == '=' ||
        at > 0 && "=!<>+-*/%&|^".Contains(line[at - 1]);

    /// <summary>A { read where a member is declared: a class's body opening, or any other brace a member holds.</summary>
    private void OpenBraceAtMemberLevel()
    {
        var declaration = _declaration.ToString();

        if (_parenthesesOpen == 0 && !_equalsSeen && !_declarationCut && IsClassDeclaration(declaration) &&
            !(_openBraces.Count > 0 && _openBraces[^1].ReadingEnumConstants))
        {
            var isEnum = EnumDeclaration().IsMatch(declaration);
            var classIndex = _classes.Count;
            _classes.Add(new JavaClassOutline(classIndex, NameOf(declaration), OneLine(declaration), _memberFirstLine,
                _openBraces.Count > 0 && _openBraces[^1].IsClassBody ? _openBraces[^1].ClassIndex : -1) { IsEnum = isEnum });
            _openBraces.Add(new OpenBrace(true, classIndex) { ReadingEnumConstants = isEnum });
            _memberStarted = false;
            _somethingEndedOnThisLine = true;
            return;
        }

        // A method's, a constructor's or an initialiser's body: nothing more of the member is needed, as only a field is kept whole.
        // A brace inside an annotation's values - @SuppressWarnings({"a", "b"}) - is no body: the declaration goes on after it.
        if (!_equalsSeen && _parenthesesOpen == 0) _declarationCut = true;
        _openBraces.Add(new OpenBrace(false, -1));
    }

    /// <summary>A } read: the innermost brace closes, and with it, at a class body's level, the member it held may end.</summary>
    private void CloseBrace()
    {
        if (_openBraces.Count == 0) return;
        var closed = _openBraces[^1];
        _openBraces.RemoveAt(_openBraces.Count - 1);

        if (closed.IsClassBody)
        {
            var closing = _classes[closed.ClassIndex];
            closing.MethodNamesWrittenMoreThanOnce = _methodNamesOfOpenClasses.Remove(closed.ClassIndex, out var counted)
                ? counted.Where(name => name.Value > 1).Select(name => name.Key).ToHashSet(StringComparer.Ordinal)
                : new HashSet<string>(StringComparer.Ordinal);
            closing.OverloadsNotToldApart = _methodsByArgumentsOfOpenClasses.Remove(closed.ClassIndex, out var countedByArguments)
                ? countedByArguments.Where(method => method.Value > 1 || method.Key.EndsWith("/*", StringComparison.Ordinal))
                    .Select(method => method.Key).ToHashSet(StringComparer.Ordinal)
                : new HashSet<string>(StringComparer.Ordinal);
            _somethingEndedOnThisLine = true;
            _memberStarted = false;
            return;
        }

        // Back at a class body's level: a method's, a constructor's or an initialiser's body ends its member, and an
        // initialiser of a field - an array's, or an anonymous class's - goes on to the field's ;.
        if (AtMemberLevel && _memberStarted && _parenthesesOpen == 0 && !_equalsSeen)
        {
            if (_openBraces.Count > 0 && _openBraces[^1].ReadingEnumConstants) return;
            if (_parenthesisBeforeEquals) CountMethod();
            EndMember();
        }
    }

    /// <summary>A ; at a class body's level: a field's end, an abstract method's, or - in an enum - its constants'.</summary>
    private void EndMemberAtSemicolon()
    {
        if (_openBraces.Count > 0 && _openBraces[^1].ReadingEnumConstants)
        {
            KeepEnumConstants();
            _openBraces[^1].ReadingEnumConstants = false;
            EndMember();
            return;
        }

        if (_openBraces.Count == 0)
        {
            // The package and the imports, before the file's first class.
            if (_classes.Count == 0) KeepInPrologue(OneLine(_declaration.ToString()));
            EndMember();
            return;
        }

        if (_parenthesisBeforeEquals) CountMethod();
        else KeepField();
        EndMember();
    }

    /// <summary>Keeps the names of an enum's constants, where all that is written of them was kept: SMALL("s"), LARGE("l").</summary>
    private void KeepEnumConstants()
    {
        if (_declarationCut) return;

        var constants = new List<string>();
        var (depth, name, wanted) = (0, new StringBuilder(), true);
        foreach (var character in _declaration.ToString().Append(','))
        {
            if (character is '(' or '{' or '[') depth++;
            else if (character is ')' or '}' or ']') depth--;
            else if (depth > 0) continue;
            else if (character is ',' or ';')
            {
                if (name.Length > 0) constants.Add(name.ToString());
                (name, wanted) = (new StringBuilder(), true);
            }
            else if (character == '@') return;
            else if (wanted && (char.IsLetterOrDigit(character) || character is '_' or '$')) name.Append(character);
            else if (name.Length > 0) wanted = false;
        }

        _classes[_openBraces[^1].ClassIndex].Constants = constants;
    }

    private void EndMember()
    {
        _memberStarted = false;
        _somethingEndedOnThisLine = true;
    }

    /// <summary>A member left unfinished when its class's body closed - an enum's constants with no ; after them.</summary>
    private void Abandon() => _somethingEndedOnThisLine = true;

    private void CountMethod()
    {
        if (_openBraces.Count == 0 || !_openBraces[^1].IsClassBody) return;
        var owner = _classes[_openBraces[^1].ClassIndex];
        if (_methodName is { Length: > 0 } name && name == owner.Name)
        {
            owner.Constructors++;
            return;
        }

        owner.Methods++;
        if (!_methodNamesOfOpenClasses.TryGetValue(owner.Index, out var counted)) _methodNamesOfOpenClasses[owner.Index] = counted = new Dictionary<string, int>(StringComparer.Ordinal);
        var named = _methodName ?? "";
        counted[named] = counted.GetValueOrDefault(named) + 1;

        if (!_methodsByArgumentsOfOpenClasses.TryGetValue(owner.Index, out var countedByArguments))
            _methodsByArgumentsOfOpenClasses[owner.Index] = countedByArguments = new Dictionary<string, int>(StringComparer.Ordinal);
        var byArguments = _parameterCount is { } parameters && !_takesVariableArguments ? $"{named}/{parameters}" : $"{named}/*";
        countedByArguments[byArguments] = countedByArguments.GetValueOrDefault(byArguments) + 1;
        if (_endsInAThrow && !_mayComeBack) owner.AlwaysThrow.Add(byArguments);
    }

    /// <summary>Keeps a field's declaration in its class's outline: whole when short, and without its initialiser when long.</summary>
    private void KeepField()
    {
        if (_openBraces.Count == 0 || !_openBraces[^1].IsClassBody) return;
        var owner = _classes[_openBraces[^1].ClassIndex];
        var declaration = _declaration.ToString();

        if (!_declarationCut && declaration.Length <= LongestFieldKeptWhole)
        {
            owner.Fields.Add(new JavaFieldOutline(OneLine(declaration), _memberFirstLine));
        }
        else if (_equalsAt > 0)
        {
            owner.Fields.Add(new JavaFieldOutline(OneLine(declaration[.._equalsAt]) + ";", _memberFirstLine));
            owner.FieldsShortened++;
        }
        else
        {
            owner.FieldsLeftOut++;
        }
    }

    private void KeepInPrologue(string statement)
    {
        if (_prologue.Length + statement.Length + 1 > MostPrologueCharacters)
        {
            PrologueCut = true;
            return;
        }

        if (_prologue.Length > 0) _prologue.Append(' ');
        else PrologueLine = _memberFirstLine;
        _prologue.Append(statement);
    }

    private void Keep(char character)
    {
        if (!_memberStarted || _declarationCut) return;
        if (_declaration.Length >= MostDeclarationCharacters) { _declarationCut = true; return; }
        _declaration.Append(character);
    }

    private void Keep(ReadOnlySpan<char> text)
    {
        if (!_memberStarted || _declarationCut) return;
        if (_declaration.Length + text.Length > MostDeclarationCharacters) { _declarationCut = true; return; }
        _declaration.Append(text);
    }

    private void Keep(string text) => Keep(text.AsSpan());

    /// <summary>The last word of a declaration so far - before a (, the method's name.</summary>
    private static string? LastWord(StringBuilder declaration)
    {
        var end = declaration.Length;
        while (end > 0 && char.IsWhiteSpace(declaration[end - 1])) end--;
        var start = end;
        while (start > 0 && (char.IsLetterOrDigit(declaration[start - 1]) || declaration[start - 1] is '_' or '$')) start--;
        return end > start ? declaration.ToString(start, end - start) : null;
    }

    /// <summary>Whether a declaration so far ends with an annotation's name - @Deprecated, @a.b.Named - so a ( after it opens the annotation's values, not a method's parameters.</summary>
    private static bool NamesAnAnnotation(StringBuilder declaration)
    {
        var at = declaration.Length;
        while (at > 0 && char.IsWhiteSpace(declaration[at - 1])) at--;
        while (at > 0 && (char.IsLetterOrDigit(declaration[at - 1]) || declaration[at - 1] is '_' or '$' or '.')) at--;
        return at > 0 && declaration[at - 1] == '@';
    }

    /// <summary>Text on one line, its runs of spaces made one.</summary>
    private static string OneLine(string text) => Spaces().Replace(text, " ").Trim();

    /// <summary>Whether a member's declaration up to its { declares a class, an interface, an enum, a record or an annotation type.</summary>
    private static bool IsClassDeclaration(string declaration)
    {
        var withoutStrings = Quoted().Replace(declaration, "\"\"");
        return ClassKeyword().IsMatch(withoutStrings) || RecordDeclaration().IsMatch(withoutStrings);
    }

    private static string NameOf(string declaration)
    {
        var withoutStrings = Quoted().Replace(declaration, "\"\"");
        var named = ClassKeyword().Match(withoutStrings);
        if (named.Success) return named.Groups["name"].Value;
        var record = RecordDeclaration().Match(withoutStrings);
        return record.Success ? record.Groups["name"].Value : "";
    }

    [GeneratedRegex(@"(?<![.\w$])(?:class|interface|enum)\s+(?<name>[A-Za-z_$][\w$]*)")]
    private static partial Regex ClassKeyword();

    [GeneratedRegex(@"(?<![.\w$])record\s+(?<name>[A-Za-z_$][\w$]*)\s*[<(]")]
    private static partial Regex RecordDeclaration();

    [GeneratedRegex(@"(?<![.\w$])enum\s+[A-Za-z_$]")]
    private static partial Regex EnumDeclaration();

    [GeneratedRegex(@"""(?:\\.|[^""\\])*""|'(?:\\.|[^'\\])*'")]
    private static partial Regex Quoted();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Spaces();
}

/// <summary>A field's declaration on one line, and the line it starts on - so a part holding that line is not given it twice.</summary>
public sealed record JavaFieldOutline(string Text, int Line);

/// <summary>
/// What a part of a Java file needs to know of a class it holds members of but not the start of: how it is declared, and its
/// fields - so a method using a field declared in another part reads it as the field it is.
/// </summary>
/// <param name="Index">Its place among the file's classes, in the order their bodies open.</param>
/// <param name="Name">Its name, as declared.</param>
/// <param name="Declaration">Its declaration up to and with its {, on one line, its comments left out.</param>
/// <param name="DeclaredOn">The line its declaration starts on.</param>
/// <param name="EnclosingIndex">The class it is declared in, or -1 for a class of the file's own.</param>
public sealed record JavaClassOutline(int Index, string Name, string Declaration, int DeclaredOn, int EnclosingIndex) : IClassOutline
{
    /// <summary>
    /// Whether it is an enum: its constants come first, so no part starts among them, and a part that starts after them has
    /// to say they ended - with a ; - before its other members.
    /// </summary>
    public bool IsEnum { get; init; }

    /// <summary>For an enum, the names of its constants, or none where not all of what is written of them was kept.</summary>
    public IReadOnlyList<string> Constants { get; set; } = [];

    /// <summary>Its fields' declarations, each on one line - a long one without its initialiser.</summary>
    public List<JavaFieldOutline> Fields { get; } = [];

    /// <summary>How many of its fields were too long to keep whole, and were kept without their initialisers.</summary>
    public int FieldsShortened { get; set; }

    /// <summary>How many of its fields were too long to keep at all.</summary>
    public int FieldsLeftOut { get; set; }

    /// <summary>How many methods it has, its constructors left out - as <see cref="Checks.ClassTooBig"/> counts them.</summary>
    public int Methods { get; set; }

    /// <summary>Its methods that never come back, as each call of one throws: "refuse/1".</summary>
    public HashSet<string> AlwaysThrow { get; } = new(StringComparer.Ordinal);

    /// <summary>How many constructors it has.</summary>
    public int Constructors { get; set; }

    /// <summary>
    /// The names of its methods written more than once - overloads - known once its body has closed; null while it is open,
    /// or when the file ends before it closes.
    /// </summary>
    public IReadOnlySet<string>? MethodNamesWrittenMoreThanOnce { get; set; }

    /// <summary>
    /// The methods a call by name and number of arguments could take for another, known once its body has closed: as
    /// "perBox/1", each name written more than once with as many parameters; as "perBox/*", each name with a method that
    /// takes a variable number of arguments, or whose parameters could not be counted. Null while it is open, or when the
    /// file ends before it closes.
    /// </summary>
    public IReadOnlySet<string>? OverloadsNotToldApart { get; set; }
}
