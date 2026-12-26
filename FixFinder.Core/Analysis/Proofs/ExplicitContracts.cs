using System.Text.RegularExpressions;
using FixFinder.Core.Analysis.Checks;
using FixFinder.Core.Analysis.Ir;

namespace FixFinder.Core.Analysis.Proofs;

/// <summary>
/// One condition a program declares about a function or a class: a requirement on what it is given, a promise about what it
/// gives back or leaves behind, an invariant its objects keep, or one a loop keeps.
/// </summary>
/// <param name="Condition">The condition read into the IR; null when it could not be read, and <paramref name="NotRead"/> says why.</param>
/// <param name="Written">The condition as the program writes it: "x &gt; 0", "\result &gt;= 0".</param>
/// <param name="DeclaredBy">Where it is declared, as the person would look for it: "its @require on line 3", "its JML ensures on line 7".</param>
/// <param name="Raises">What a run raises when it is broken, when something checks it as the program runs: "icontract.ViolationError"; null when nothing does.</param>
public sealed record DeclaredCondition(Expr? Condition, string Written, string DeclaredBy, SourceSpan Span, string? NotRead, string? Raises);

/// <summary>What one function declares: what it requires of its callers, and what it promises them.</summary>
public sealed record FunctionContracts(IReadOnlyList<DeclaredCondition> Requires, IReadOnlyList<DeclaredCondition> Ensures)
{
    public static FunctionContracts None { get; } = new([], []);
}

/// <summary>
/// The contracts a program declares explicitly, in the forms each language has for them - never read from a comment's
/// wording or a function's name, which may suggest an intent but promise nothing:
/// <list type="bullet">
/// <item>Python: icontract's @require, @ensure and @invariant, and deal's @pre, @post, @ensure and @inv - read only in a
/// file that imports the library, so a decorator of the program's own that happens to share a name is never taken for one.</item>
/// <item>Java: JML's requires, ensures, invariant and loop_invariant clauses, in //@ and /*@ ... @*/ comments.</item>
/// <item>C#: Code Contracts' Contract.Requires, Contract.Ensures and Contract.Invariant.</item>
/// </list>
/// </summary>
public sealed partial class ExplicitContracts
{
    private readonly Dictionary<IrFunction, FunctionContracts> _functions = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<string, List<DeclaredCondition>> _invariants = new(StringComparer.Ordinal);
    private readonly Dictionary<(string File, int Line), DeclaredCondition> _loopInvariants = [];

    public static ExplicitContracts None { get; } = new();

    public FunctionContracts Of(IrFunction function) => _functions.GetValueOrDefault(function) ?? FunctionContracts.None;

    /// <summary>The invariants a class declares its objects keep between calls of its methods.</summary>
    public IReadOnlyList<DeclaredCondition> InvariantsOf(string className) =>
        _invariants.TryGetValue(className, out var declared) ? declared : [];

    /// <summary>The invariant declared for the loop that starts on a line, when one is.</summary>
    public DeclaredCondition? LoopInvariantAt(SourceSpan loop) => _loopInvariants.GetValueOrDefault((loop.File, loop.Line));

    /// <summary>
    /// Whether every decorator a function has is a contract library's - icontract's or deal's - which checks a call and
    /// changes nothing it does, so the call can be followed into the function as if it had none.
    /// </summary>
    public bool OnlyContractDecorators(IrFunction function) => _onlyContractDecorators.Contains(function);

    private readonly HashSet<IrFunction> _onlyContractDecorators = new(ReferenceEqualityComparer.Instance);

    /// <summary>Whether the program declares any contract at all.</summary>
    public bool Any => _functions.Count > 0 || _invariants.Count > 0 || _loopInvariants.Count > 0;

    public static ExplicitContracts Read(IrProgram program, SourceText source)
    {
        var contracts = new ExplicitContracts();
        switch (program.Language)
        {
            case SourceLanguage.Python:
                contracts.ReadPython(program, source);
                break;
            case SourceLanguage.Java:
                contracts.ReadJml(program, source);
                break;
            case SourceLanguage.CSharp:
                contracts.ReadCodeContracts(program, source);
                break;
        }

        contracts.Inherit(program, source);
        return contracts;
    }

    private void Add(IrFunction function, DeclaredCondition condition, bool requires)
    {
        var known = Of(function);
        _functions[function] = requires
            ? known with { Requires = [.. known.Requires, condition] }
            : known with { Ensures = [.. known.Ensures, condition] };
    }

    private void AddInvariant(string className, DeclaredCondition condition)
    {
        if (!_invariants.TryGetValue(className, out var declared)) _invariants[className] = declared = [];
        declared.Add(condition);
    }

    private static DeclaredCondition Declared(string written, SourceSpan at, ContractSyntax syntax, string declaredBy, string? raises,
        IReadOnlyDictionary<string, string>? renamed = null)
    {
        try
        {
            return new DeclaredCondition(ContractText.Read(written, at, syntax, renamed), written.Trim(), declaredBy, at, null, raises);
        }
        catch (ContractNotRead notRead)
        {
            return new DeclaredCondition(null, written.Trim(), declaredBy, at, notRead.Message, raises);
        }
    }

    // ---- Python: icontract and deal ----

    /// <summary>Which decorator names a file's imports make icontract's or deal's, and so which library each belongs to.</summary>
    private sealed record PythonContractNames(IReadOnlyDictionary<string, (string Library, string Kind)> Names);

    [GeneratedRegex(@"^[ \t]*import\s+(icontract|deal)\b", RegexOptions.Multiline)]
    private static partial Regex ImportsTheLibrary();

    [GeneratedRegex(@"^[ \t]*from\s+(icontract|deal)\s+import\s+\(?([\w\s,]+)\)?", RegexOptions.Multiline)]
    private static partial Regex ImportsFromTheLibrary();

    private static readonly IReadOnlyDictionary<string, string> IcontractKinds = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["require"] = "require", ["ensure"] = "ensure", ["invariant"] = "invariant",
    };

    private static readonly IReadOnlyDictionary<string, string> DealKinds = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["pre"] = "require", ["post"] = "post", ["ensure"] = "ensure", ["inv"] = "invariant", ["inherit"] = "inherit",
    };

    private static PythonContractNames NamesIn(string text)
    {
        var names = new Dictionary<string, (string, string)>(StringComparer.Ordinal);

        foreach (Match imported in ImportsTheLibrary().Matches(text))
        {
            var library = imported.Groups[1].Value;
            foreach (var (name, kind) in library == "icontract" ? IcontractKinds : DealKinds) names[$"{library}.{name}"] = (library, kind);
        }

        foreach (Match imported in ImportsFromTheLibrary().Matches(text))
        {
            var library = imported.Groups[1].Value;
            var kinds = library == "icontract" ? IcontractKinds : DealKinds;
            foreach (var part in imported.Groups[2].Value.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
            {
                var words = part.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                var (original, local) = words.Length == 3 && words[1] == "as" ? (words[0], words[2]) : (words[0], words[0]);
                if (kinds.TryGetValue(original, out var kind)) names[local] = (library, kind);
            }
        }

        return new PythonContractNames(names);
    }

    private void ReadPython(IrProgram program, SourceText source)
    {
        foreach (var file in program.Files)
        {
            var lines = source.Lines(file);
            var names = NamesIn(string.Join('\n', lines));
            if (names.Names.Count == 0) continue;

            foreach (var function in program.AllFunctions.Where(f => f.Span.File == file && f.IsDecorated))
            {
                var decorators = Decorators(lines, function.Span.Line, file);
                if (decorators.Count > 0 && decorators.All(decorator => names.Names.ContainsKey(decorator.Name))) _onlyContractDecorators.Add(function);

                foreach (var decorator in decorators)
                {
                    if (!names.Names.TryGetValue(decorator.Name, out var meaning) || meaning.Kind == "invariant") continue;
                    if (meaning.Kind == "inherit")
                    {
                        _dealInherits.Add(function);
                        continue;
                    }

                    if (ReadLambda(decorator, function, meaning) is { } condition) Add(function, condition, requires: meaning.Kind == "require");
                }
            }

            foreach (var type in program.Classes.Where(c => c.Span.File == file))
            {
                foreach (var decorator in Decorators(lines, type.Span.Line, file))
                {
                    if (names.Names.TryGetValue(decorator.Name, out var inherits) && inherits.Kind == "inherit") _dealInheritingClasses.Add(type.Name);
                    if (!names.Names.TryGetValue(decorator.Name, out var meaning) || meaning.Kind != "invariant") continue;
                    if (ReadLambda(decorator, null, meaning) is { } condition) AddInvariant(type.Name, condition);
                }
            }
        }
    }

    /// <summary>A decorator above a def or class: its name, the text between its brackets, and the line it starts on.</summary>
    private sealed record Decorator(string Name, string Arguments, SourceSpan At);

    [GeneratedRegex(@"^\s*@\s*([\w.]+)\s*(\()?")]
    private static partial Regex DecoratorStart();

    /// <summary>
    /// The decorators written immediately above a def or class line, each read to its closing bracket however many lines
    /// that takes. A line above them that is not part of one ends the search.
    /// </summary>
    private static IReadOnlyList<Decorator> Decorators(IReadOnlyList<string> lines, int defLine, string file)
    {
        // From each line above that starts a decorator, read decorators forwards: the right start is the one from which they
        // run without a gap to the def line.
        for (var start = Math.Max(1, defLine - 60); start < defLine; start++)
        {
            var found = new List<Decorator>();
            var line = start;

            while (line < defLine && DecoratorStart().Match(lines[line - 1]) is { Success: true } opening)
            {
                var name = opening.Groups[1].Value;
                if (!opening.Groups[2].Success)
                {
                    found.Add(new Decorator(name, "", new SourceSpan(file, line)));
                    line++;
                    continue;
                }

                // Everything between the opening bracket and the one that closes it, on however many lines.
                var text = new System.Text.StringBuilder();
                var depth = 1;
                var startLine = line;
                var position = opening.Groups[2].Index + 1;

                while (line < defLine && depth > 0)
                {
                    var current = lines[line - 1];
                    for (; position < current.Length && depth > 0; position++)
                    {
                        var character = current[position];
                        if (character == '(') depth++;
                        else if (character == ')' && --depth == 0) break;
                        text.Append(character);
                    }

                    if (depth == 0) break;
                    text.Append(' ');
                    line++;
                    position = 0;
                }

                if (depth > 0) break;
                line++;
                found.Add(new Decorator(name, text.ToString().Trim(), new SourceSpan(file, startLine)));
            }

            if (line == defLine && found.Count > 0) return found;
        }

        return [];
    }

    /// <summary>
    /// The condition in an icontract or deal decorator: its lambda's body, with the lambda's own names read as the function's
    /// - result, or the one name of a deal post-condition, as the value given back, and deal's obj as self.
    /// </summary>
    private static DeclaredCondition? ReadLambda(Decorator decorator, IrFunction? function, (string Library, string Kind) meaning)
    {
        var arguments = TopLevelParts(decorator.Arguments);
        if (arguments.Count == 0) return null;

        var said = meaning.Library == "icontract" ? $"@{decorator.Name}" : $"@{decorator.Name}";
        var declaredBy = function is null ? $"the class's {said} on line {decorator.At.Line}" : $"its {said} on line {decorator.At.Line}";
        var raises = meaning switch
        {
            ("icontract", _) => arguments.Skip(1).Select(ErrorNamed).FirstOrDefault(named => named is not null) ?? "icontract.ViolationError",
            ("deal", "require") => "deal.PreContractError",
            ("deal", "invariant") => "deal.InvContractError",
            _ => "deal.PostContractError",
        };

        var lambda = arguments[0].Trim();
        if (!lambda.StartsWith("lambda", StringComparison.Ordinal))
            return new DeclaredCondition(null, lambda, declaredBy, decorator.At, "its condition is not written as a lambda, so Axiom cannot read it", raises);

        var colon = lambda.IndexOf(':');
        if (colon < 0) return new DeclaredCondition(null, lambda, declaredBy, decorator.At, "its lambda has no body", raises);

        var ownNames = lambda["lambda".Length..colon].Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        var body = lambda[(colon + 1)..].Trim();
        var renamed = new Dictionary<string, string>(StringComparer.Ordinal);

        foreach (var ownName in ownNames)
        {
            if (ownName.Contains('=') || ownName.StartsWith('*'))
                return new DeclaredCondition(null, body, declaredBy, decorator.At, "its lambda takes defaults or starred names, which are not supported", raises);
        }

        switch (meaning.Kind)
        {
            case "post" when ownNames.Length == 1:
                renamed[ownNames[0]] = ContractText.ResultName;
                break;
            case "invariant" when ownNames.Length == 1:
                renamed[ownNames[0]] = "self";
                break;
            case "ensure":
                renamed["result"] = ContractText.ResultName;
                break;
        }

        if (function is not null && meaning.Kind is "require" or "ensure")
        {
            var parameters = function.Parameters.Select(p => p.Name).ToHashSet(StringComparer.Ordinal);
            if (ownNames.FirstOrDefault(name => name != "result" && !parameters.Contains(name)) is { } stranger)
                return new DeclaredCondition(null, body, declaredBy, decorator.At, $"its lambda names `{stranger}`, which is not one of the function's parameters", raises);
        }

        return Declared(body, decorator.At, ContractSyntax.Python, declaredBy, raises, renamed);
    }

    private static string? ErrorNamed(string argument) =>
        argument.Trim() is var named && named.StartsWith("error", StringComparison.Ordinal) && named.IndexOf('=') is > 0 and var equals &&
        named[(equals + 1)..].Trim() is { Length: > 0 } error && Regex.IsMatch(error, @"^[\w.]+$")
            ? error
            : null;

    /// <summary>
    /// The parts of an argument list split at its own commas - not at commas inside brackets or text, nor between a lambda's
    /// parameters, which run to its colon.
    /// </summary>
    private static List<string> TopLevelParts(string arguments)
    {
        var parts = new List<string>();
        var depth = 0;
        var start = 0;
        char? quote = null;
        var inLambdaParameters = false;

        for (var position = 0; position < arguments.Length; position++)
        {
            var character = arguments[position];
            if (quote is not null)
            {
                if (character == '\\') position++;
                else if (character == quote) quote = null;
                continue;
            }

            switch (character)
            {
                case '"' or '\'':
                    quote = character;
                    break;
                case '(' or '[' or '{':
                    depth++;
                    break;
                case ')' or ']' or '}':
                    depth--;
                    break;
                case ':' when depth == 0 && inLambdaParameters:
                    inLambdaParameters = false;
                    break;
                case ',' when depth == 0 && !inLambdaParameters:
                    parts.Add(arguments[start..position]);
                    start = position + 1;
                    break;
            }

            if (depth == 0 && !inLambdaParameters && character is 'l' && arguments.AsSpan(position).StartsWith("lambda") &&
                (position == 0 || !char.IsLetterOrDigit(arguments[position - 1]) && arguments[position - 1] != '_') &&
                (position + 6 == arguments.Length || !char.IsLetterOrDigit(arguments[position + 6]) && arguments[position + 6] != '_'))
            {
                inLambdaParameters = true;
                position += 5;
            }
        }

        if (arguments[start..].Trim().Length > 0) parts.Add(arguments[start..]);
        return parts;
    }

    // ---- Java: JML ----

    /// <summary>
    /// One JML clause: its keyword, its condition, the line it starts on, and whether it starts a new specification case -
    /// written after also. Two clauses are no condition: "also" alone, which only starts a case, and "nested", for the
    /// {| |} cases inside a case, which Axiom does not read.
    /// </summary>
    private sealed record JmlClause(string Keyword, string Condition, int Line, bool StartsCase = false);

    [GeneratedRegex(@"^\s*(?<also>also\b)?\s*(?:(?:public|private|protected|static|instance|normal_behaviou?r|exceptional_behaviou?r|behaviou?r)\s+)*(?<keyword>requires|pre|ensures|post|invariant|loop_invariant|maintaining)\b\s*(?<condition>.*)$", RegexOptions.Singleline)]
    private static partial Regex JmlKeyword();

    /// <summary>A heading with no clause in it, alone where a line ends: also, a visibility, a behaviour - kept only for whether it starts a case.</summary>
    [GeneratedRegex(@"^\s*(?<also>also\b)?\s*(?:(?:public|private|protected|normal_behaviou?r|exceptional_behaviou?r|behaviou?r)\s*)*$")]
    private static partial Regex JmlHeadingAlone();

    private void ReadJml(IrProgram program, SourceText source)
    {
        foreach (var file in program.Files)
        {
            var lines = source.Lines(file);
            if (!lines.Any(line => line.Contains("//@", StringComparison.Ordinal) || line.Contains("/*@", StringComparison.Ordinal))) continue;

            var clauses = JmlClauses(lines);
            var methods = program.AllFunctions.Where(f => f.Span.File == file && f.Name != IrFunction.ModuleBody).ToList();

            // Each method's specification cases, in order: a clause after also starts the next one.
            var cases = new Dictionary<IrFunction, List<FunctionContracts>>(ReferenceEqualityComparer.Instance);
            var nested = new HashSet<IrFunction>(ReferenceEqualityComparer.Instance);

            foreach (var clause in clauses)
            {
                var at = new SourceSpan(file, clause.Line);
                var next = NextCodeLine(lines, clause.Line);

                switch (clause.Keyword)
                {
                    case "requires" or "pre" or "ensures" or "post" or "also" or "nested":
                        if (methods.FirstOrDefault(m => m.Span.Line == next) is not { } method) break;
                        if (!cases.TryGetValue(method, out var specified)) cases[method] = specified = [FunctionContracts.None];
                        if (clause.StartsCase && (specified[^1].Requires.Count > 0 || specified[^1].Ensures.Count > 0)) specified.Add(FunctionContracts.None);
                        if (clause.Keyword == "nested") nested.Add(method);
                        if (clause.Keyword is "also" or "nested") break;

                        var condition = Declared(clause.Condition, at, ContractSyntax.Jml, $"its JML {clause.Keyword} on line {clause.Line}", null);
                        specified[^1] = clause.Keyword is "requires" or "pre"
                            ? specified[^1] with { Requires = [.. specified[^1].Requires, condition] }
                            : specified[^1] with { Ensures = [.. specified[^1].Ensures, condition] };
                        break;

                    case "invariant":
                        if (program.Classes.Where(c => c.Span.File == file && c.Span.Line < clause.Line && (c.Span.EndLine == 0 || c.Span.EndLine > clause.Line))
                                .MaxBy(c => c.Span.Line) is { } type)
                            AddInvariant(type.Name, Declared(clause.Condition, at, ContractSyntax.Jml, $"the class's JML invariant on line {clause.Line}", null));
                        break;

                    case "loop_invariant" or "maintaining":
                        _loopInvariants[(file, next)] = Declared(clause.Condition, at, ContractSyntax.Jml, $"its JML {clause.Keyword} on line {clause.Line}", null);
                        break;
                }
            }

            foreach (var (method, specified) in cases)
            {
                var joined = Joined(specified, SourceLanguage.Java, ensuresHoldInEveryCase: false);
                if (nested.Contains(method)) joined = Unread(joined, "its specification has cases nested inside {| |}, which Axiom does not read");
                if (joined.Requires.Count > 0 || joined.Ensures.Count > 0) _functions[method] = joined;
            }
        }
    }

    /// <summary>
    /// Every JML clause in a file, in order: the text of each //@ line and /*@ ... @*/ comment, split into clauses at the
    /// semicolons that end them, each with the line it starts on.
    /// </summary>
    private static List<JmlClause> JmlClauses(IReadOnlyList<string> lines)
    {
        var clauses = new List<JmlClause>();
        var pending = new System.Text.StringBuilder();
        var pendingLine = 0;
        var inBlock = false;

        void Take(string text, int line)
        {
            foreach (var character in text)
            {
                if (pending.Length == 0 && char.IsWhiteSpace(character)) continue;
                if (pending.Length == 0) pendingLine = line;
                if (character == ';')
                {
                    var clauseText = pending.ToString();
                    if (clauseText.Contains("{|", StringComparison.Ordinal) || clauseText.Contains("|}", StringComparison.Ordinal))
                        clauses.Add(new JmlClause("nested", "", pendingLine));
                    else if (JmlKeyword().Match(clauseText) is { Success: true } clause)
                        clauses.Add(new JmlClause(clause.Groups["keyword"].Value, clause.Groups["condition"].Value.Trim(), pendingLine, clause.Groups["also"].Success));
                    else if (clauseText.TrimStart().StartsWith("also", StringComparison.Ordinal))
                        clauses.Add(new JmlClause("also", "", pendingLine, StartsCase: true));
                    pending.Clear();
                    continue;
                }

                pending.Append(character);
            }

            // A heading alone at the end of a line - also, normal_behavior - is not carried into the clause below it, so that
            // clause keeps its own line; only whether it starts a case is kept.
            if (pending.Length > 0 && JmlHeadingAlone().Match(pending.ToString()) is { Success: true } heading)
            {
                if (heading.Groups["also"].Success) clauses.Add(new JmlClause("also", "", pendingLine, StartsCase: true));
                pending.Clear();
                return;
            }

            pending.Append(' ');
        }

        // A part of a large file holds only its own lines, at their numbers in the file: the lines before them are not read.
        for (var index = Partitioning.WindowLines.FirstIndexHeld(lines); index < lines.Count; index++)
        {
            var line = lines[index];
            var number = index + 1;

            if (inBlock)
            {
                var end = line.IndexOf("@*/", StringComparison.Ordinal) is >= 0 and var close ? close : line.IndexOf("*/", StringComparison.Ordinal);
                var text = (end >= 0 ? line[..end] : line).TrimStart().TrimStart('@');
                Take(text, number);
                if (end >= 0)
                {
                    inBlock = false;
                    pending.Clear();
                }
                continue;
            }

            var lineComment = line.IndexOf("//@", StringComparison.Ordinal);
            var blockComment = line.IndexOf("/*@", StringComparison.Ordinal);

            if (lineComment >= 0 && (blockComment < 0 || lineComment < blockComment))
            {
                Take(line[(lineComment + 3)..], number);
            }
            else if (blockComment >= 0)
            {
                var rest = line[(blockComment + 3)..];
                var end = rest.IndexOf("@*/", StringComparison.Ordinal) is >= 0 and var close ? close : rest.IndexOf("*/", StringComparison.Ordinal);
                Take(end >= 0 ? rest[..end] : rest, number);
                inBlock = end < 0;

                // What is left of a block that closes - a modifier such as pure - is no clause, and never joins the next one.
                if (!inBlock) pending.Clear();
            }
            else if (pending.Length > 0)
            {
                pending.Clear();
            }
        }

        return clauses;
    }

    /// <summary>The first line after a comment that holds code - not a comment, an annotation or a blank line.</summary>
    private static int NextCodeLine(IReadOnlyList<string> lines, int after)
    {
        var inBlock = false;
        for (var number = after + 1; number <= lines.Count; number++)
        {
            var text = lines[number - 1].Trim();
            if (inBlock)
            {
                if (text.Contains("*/", StringComparison.Ordinal)) inBlock = false;
                continue;
            }

            if (text.Length == 0 || text.StartsWith("//", StringComparison.Ordinal) || text.StartsWith('@') && !text.StartsWith("@interface", StringComparison.Ordinal)) continue;
            if (text.StartsWith("/*", StringComparison.Ordinal))
            {
                inBlock = !text.Contains("*/", StringComparison.Ordinal);
                continue;
            }

            if (text.StartsWith('*')) continue;
            return number;
        }

        return 0;
    }

    // ---- C#: Code Contracts ----

    private void ReadCodeContracts(IrProgram program, SourceText source)
    {
        foreach (var type in program.Classes)
        {
            foreach (var method in type.Methods.Where(m => m.Body.Count > 0 && m.Body.All(s => ContractCall(s) is ("Invariant", _))))
                foreach (var statement in method.Body)
                    if (ContractCall(statement) is (_, { } condition))
                        AddInvariant(type.Name, FromCode(condition, source, $"the class's Contract.Invariant on line {condition.Span.Line}"));
        }

        foreach (var function in program.AllFunctions)
        {
            foreach (var statement in function.Body)
            {
                switch (ContractCall(statement))
                {
                    case ("Requires", { } condition):
                        Add(function, FromCode(condition, source, $"its Contract.Requires on line {condition.Span.Line}"), requires: true);
                        break;
                    case ("Ensures", { } condition):
                        Add(function, FromCode(condition, source, $"its Contract.Ensures on line {condition.Span.Line}"), requires: false);
                        break;
                }
            }
        }
    }

    /// <summary>Contract.Requires(c), Contract.Ensures(c) or Contract.Invariant(c) as a statement: which, and the condition.</summary>
    public static (string Kind, Expr? Condition)? ContractCall(Stmt statement) =>
        statement is Evaluate { Value: Call { Callee: Member { Target: Name { Identifier: "Contract" }, MemberName: var kind and ("Requires" or "Ensures" or "Invariant") }, Arguments: [var condition, ..] } }
            ? (kind, condition.Value)
            : null;

    /// <summary>A condition the C# reader has already read, with Contract.Result&lt;T&gt;() read as the value given back.</summary>
    private static DeclaredCondition FromCode(Expr condition, SourceText source, string declaredBy)
    {
        var written = source.Of(condition.Span) is { Length: > 0 } text ? text : IrText.AsWritten(condition);
        string? notRead = null;

        var read = new IrRewrite(expression =>
        {
            switch (expression)
            {
                case Call { Callee: Member { Target: Name { Identifier: "Contract" }, MemberName: "Result" } } result:
                    return new Name(result.Span, ContractText.ResultName);
                case Call { Callee: Member { Target: Name { Identifier: "Contract" }, MemberName: var other and ("OldValue" or "ValueAtReturn" or "ForAll" or "Exists") } }:
                    notRead ??= $"Contract.{other} is not supported - Axiom checks what holds at one moment, not across two";
                    return expression;
                default:
                    return expression;
            }
        }).Block([new Evaluate(condition.Span, condition)]);

        return new DeclaredCondition(notRead is null ? ((Evaluate)read[0]).Value : null, written, declaredBy, condition.Span, notRead, null);
    }
}
