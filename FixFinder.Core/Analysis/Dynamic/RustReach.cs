using FixFinder.Core.Analysis.Frontends;

namespace FixFinder.Core.Analysis.Dynamic;

/// <summary>
/// What a function of a Rust file can come to run, read before any of it is called: whether all of it stays in the program, or
/// some of it can write a file, start a program, use the network or go round Rust's own checks.
/// </summary>
/// <remarks>
/// Nothing in Rust reaches outside the program but through a few modules of the standard library, named where it is used or
/// where a <c>use</c> line brings it in, and through code marked unsafe. Whatever shares its name with something the function
/// names is taken as run by it, and so is every method of a trait and every macro of the file, which can run without being
/// named - so a function may be left uncalled that could have been called, and never the other way round.
/// </remarks>
internal sealed class RustReach
{
    /// <summary>The standard library's modules that reach outside the program, or change what the rest of it runs in.</summary>
    private static readonly HashSet<string> Outside = new(StringComparer.Ordinal) { "fs", "net", "process", "env", "os" };

    private static readonly HashSet<string> Unchecked = new(StringComparer.Ordinal) { "unsafe", "extern", "asm", "global_asm" };

    /// <summary>What brings in a file's code by a macro, or puts a function where the computer runs it before main: a file with one is never run.</summary>
    private static readonly HashSet<string> OutsideTheFile = new(StringComparer.Ordinal) { "include", "link_section", "export_name", "no_mangle" };

    private readonly string _source;
    private readonly IReadOnlyList<RustToken> _tokens;
    private readonly IReadOnlyList<RustItem> _topLevel;
    private readonly List<(string Name, RustItem Item)> _named = [];
    private readonly List<RustItem> _runUnnamed = [];
    private readonly HashSet<string> _broughtInFromOutside = new(StringComparer.Ordinal);
    private readonly bool _bringsInAllOfOne;
    private readonly bool _hasOtherFiles;

    private RustReach(string source, IReadOnlyList<RustToken> tokens, IReadOnlyList<RustItem> items)
    {
        (_source, _tokens, _topLevel) = (source, tokens, items);
        _hasOtherFiles = tokens.Any(token => OutsideTheFile.Contains(token.Text));
        foreach (var item in Everything(items))
        {
            switch (item)
            {
                case RustUse { Path: var path } use when path.Any(Outside.Contains):
                    if (use.Name == "*") _bringsInAllOfOne = true;
                    _broughtInFromOutside.Add(use.Name);
                    break;
                case RustModule { Items: null }: _hasOtherFiles = true; break;
                case RustImplementation { Trait: not null } or RustImplementation { IsTrait: true } or RustOther: _runUnnamed.Add(item); break;
                case RustFunction or RustConstant: _named.Add((item.Name, item)); break;
            }
        }
    }

    /// <summary>What a file's functions can come to run, or null for a file that cannot be read.</summary>
    public static RustReach? Of(string file, string source)
    {
        var lexer = new RustLexer(source);
        var tokens = lexer.Tokens();
        if (lexer.Problem is not null) return null;

        var parser = new RustParser(file, tokens);
        var items = parser.ParseFile();
        return parser.Problem is null ? new RustReach(source, tokens, items) : null;
    }

    /// <summary>The one function of this name at the top level of the file that can be called as it is: not main, and not one that has to be awaited.</summary>
    public RustFunction? TopLevel(string name) =>
        _topLevel.OfType<RustFunction>().Where(function => function.Name == name).ToList() is [{ Body: not null, IsAsync: false } only] && name != "main" ? only : null;

    /// <summary>Whether nothing the function can come to run reaches outside the program, and the file is all there is of it.</summary>
    public bool StaysInTheProgram(string function)
    {
        if (_hasOtherFiles || _bringsInAllOfOne) return false;

        var reached = new HashSet<RustItem>(ReferenceEqualityComparer.Instance);
        var waiting = new Queue<RustItem>(_runUnnamed.Concat(_named.Where(each => each.Name == function).Select(each => each.Item)));
        while (waiting.TryDequeue(out var item))
        {
            if (!reached.Add(item)) continue;
            if (ReachesOutside(item, out var words)) return false;
            foreach (var (name, other) in _named)
                if (words.Contains(name) && !reached.Contains(other)) waiting.Enqueue(other);
        }

        return true;
    }

    private bool ReachesOutside(RustItem item, out HashSet<string> words)
    {
        words = new HashSet<string>(StringComparer.Ordinal);
        var within = _tokens.Where(token => token.Line >= item.Span.Line && token.Line <= item.Span.EndLine).ToList();
        var bringsInItsOwn = within.Any(token => token.Text == "use");

        for (var index = 0; index < within.Count; index++)
        {
            var word = within[index].Text;
            words.Add(word);
            if (Unchecked.Contains(word) || _broughtInFromOutside.Contains(word)) return true;
            if (Outside.Contains(word) && (bringsInItsOwn || index > 0 && within[index - 1].Text == "::" || index + 1 < within.Count && within[index + 1].Text == "::")) return true;
        }

        return false;
    }

    /// <summary>The file with its own main, where it has one, by another name - on the same lines.</summary>
    public string WithoutItsMain()
    {
        if (_topLevel.OfType<RustFunction>().FirstOrDefault(function => function.Name == "main") is not { } main) return _source;

        var at = _tokens.ToList().FindIndex(token => token.Text == "main" && token.Line >= main.Span.Line && token.Line <= main.Span.EndLine);
        var lines = _source.Split('\n');
        var token = _tokens[at];
        lines[token.Line - 1] = lines[token.Line - 1].Remove(token.Column, "main".Length).Insert(token.Column, "fixfinder_program_main");
        return string.Join("\n", lines);
    }

    /// <summary>Every item of the file, those of its modules, its types' methods and its functions' own with them.</summary>
    private static IEnumerable<RustItem> Everything(IEnumerable<RustItem> items)
    {
        foreach (var item in items)
        {
            yield return item;
            var within = item switch
            {
                RustModule { Items: { } inner } => inner,
                RustImplementation implementation => implementation.Items,
                RustFunction { Body: { } body } => RustWalk.Within(body).OfType<RustBlock>().SelectMany(block => block.Statements).OfType<RustItemStatement>().Select(statement => statement.Item),
                _ => [],
            };
            foreach (var inner in Everything(within)) yield return inner;
        }
    }
}
