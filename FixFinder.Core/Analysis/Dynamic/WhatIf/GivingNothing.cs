using System.Text.RegularExpressions;
using FixFinder.Core.LocalFixes.Rules;

namespace FixFinder.Core.Analysis.Dynamic;

/// <summary>A function that can give back nothing - null, undefined, nil, None - and a value too, with every place it gives something back.</summary>
/// <param name="ResultType">The type its header says it gives back, as written, or "" where the language does not say one.</param>
/// <param name="Missing">The word for nothing it gives back, where its code first does.</param>
internal sealed record GivesNothing(BraceFunction Function, string ResultType, string Missing, IReadOnlyList<GivenBack> Places)
{
    /// <summary>What the copy knows the function by: the line its header is on, which no other function has.</summary>
    public int Id => Function.Header;

    /// <summary>The lines it gives back nothing on.</summary>
    public IReadOnlyList<int> Lines => [.. Places.Where(place => place.Missing is not null).Select(place => place.Line).Distinct()];
}

/// <summary>A change to one line of the copy: text put in at a column, in place of so many characters of the line.</summary>
internal sealed record LineChange(int Line, int Column, int Replaced, string Text);

/// <summary>
/// How a language writes a copy of a program in which a function's first call to give something back gives back nothing
/// instead. Each value the program's functions return is passed through a function of Axiom's own, put in the copy without
/// moving a line, which prints what the function gave and the line it was called from the first time it gives anything - and
/// gives back nothing in its place in the run that is asked to, by <see cref="AskedBy"/>.
/// </summary>
internal abstract partial class GivingNothing(BraceDialect dialect)
{
    /// <summary>The environment variable that names the function to give back nothing, by <see cref="GivesNothing.Id"/>; without it, the copy does as the program does.</summary>
    public const string AskedBy = "AXIOM_WHAT_IF";

    /// <summary>What the copy prints, before the function's number, the line it was called from and what it gave.</summary>
    public const string Gave = BraceMissingValue.Marker + " gave ";

    /// <summary>What the copy prints for the line a function was called from when the call is not in the same file.</summary>
    public const int CalledFromOutside = 0;

    /// <summary>What the copy prints for the line a function was called from when it cannot tell.</summary>
    public const int NotKnown = -1;

    public BraceDialect Dialect => dialect;

    public abstract GivingBack GivesBack { get; }

    /// <summary>The language a file is written in, of those a copy can be written in - or null for any other.</summary>
    public static GivingNothing? For(string file) => Path.GetExtension(file).ToLowerInvariant() switch
    {
        ".java" => new JavaGivingNothing(JavaNullOrigin.Dialect),
        ".scala" => new ScalaGivingNothing(ScalaNullOrigin.Dialect),
        ".cs" => new CSharpGivingNothing(CSharpNullOrigin.Dialect),
        ".js" or ".mjs" or ".cjs" or ".ts" or ".mts" or ".cts" => new JavaScriptGivingNothing(JavaScriptMissingOrigin.Dialect),
        ".go" => new GoGivingNothing(GoNilOrigin.Dialect),
        ".rs" => new RustGivingNothing(RustNoneOrigin.Dialect),
        ".c" => new CGivingNothing(CNullOrigin.Dialect),
        ".cpp" or ".cc" or ".cxx" or ".c++" => new CppGivingNothing(CppDialect.Instance),
        ".php" => new PhpGivingNothing(PhpNullOrigin.Dialect),
        ".dart" => new DartGivingNothing(DartNullOrigin.Dialect),
        ".lua" => new LuaGivingNothing(LuaNilOrigin.Dialect),
        ".rb" => new RubyGivingNothing(RubyNilOrigin.Dialect),
        ".pl" => new PerlGivingNothing(PerlUndefOrigin.Dialect),
        ".ps1" => new PowerShellGivingNothing(PowerShellNullOrigin.Dialect),
        ".ex" or ".exs" => new ElixirGivingNothing(ElixirNilOrigin.Dialect),
        _ => null,
    };

    /// <summary>
    /// The file's functions that give back nothing in one place and a value in another, each with every place it gives
    /// something back - leaving out one with a place that cannot be read, and one whose header says it cannot be changed so.
    /// </summary>
    /// <param name="lines">The file's lines as written, which a header's types are read from: the blanked ones change a Rust lifetime.</param>
    public virtual IReadOnlyList<GivesNothing> FunctionsOf(IReadOnlyList<string> lines, BraceCode code)
    {
        var givers = new List<GivesNothing>();

        foreach (var function in code.Functions)
        {
            var header = code.Masked[function.Header - 1];
            if (!CanBeChanged(header, function, code) || ResultType(header, lines[function.Header - 1], function.Name) is not { } resultType) continue;
            if (code.EveryPlaceGivenBack(function, GivesBack) is not { } places || !places.Any(place => place.Missing is null)) continue;
            if (places.FirstOrDefault(place => place.Missing is not null)?.Missing is { } missing) givers.Add(new GivesNothing(function, resultType, missing, places));
        }

        return givers;
    }

    /// <summary>The copy's lines: the program's, with each function's values passed through Axiom's and no line moved.</summary>
    public IReadOnlyList<string> Copy(IReadOnlyList<string> lines, BraceCode code, IReadOnlyList<GivesNothing> functions)
    {
        var changes = functions.SelectMany(function => ChangesTo(function, lines, code)).Concat(Helpers(lines, code)).ToList();
        var copy = lines.ToArray();

        foreach (var onLine in changes.GroupBy(change => change.Line))
        {
            // From the line's end back, so a change never moves the column of one not yet made; two at one column go in as listed.
            var text = copy[onLine.Key - 1];
            foreach (var change in onLine.OrderBy(change => change.Column).Reverse())
                text = text[..change.Column] + change.Text + text[(change.Column + change.Replaced)..];
            copy[onLine.Key - 1] = text;
        }

        return copy;
    }

    /// <summary>
    /// What a run of the copy said, in the program's own names: a language whose copy gives its functions names of Axiom's own
    /// puts the program's back, so an error a run printed names only what the program has.
    /// </summary>
    public virtual string AsWritten(string said, BraceCode code) => said;

    /// <summary>Whether a function with this header gives what it returns straight to its caller: not a generator, which gives it bit by bit.</summary>
    protected virtual bool CanBeChanged(string header, BraceFunction function, BraceCode code) => true;

    /// <summary>The type the header says the function gives back; "" where the language needs none; null when a function of that type is not tried.</summary>
    /// <param name="header">The header's line with its text and comments blanked, which says where things are.</param>
    /// <param name="written">The header's line as written, as long as the blanked one, which says what they are.</param>
    protected virtual string? ResultType(string header, string written, string name) => "";

    /// <summary>What passes a value the function gives back through Axiom's function: the text put before the value and after it.</summary>
    protected abstract (string Before, string After) Passing(GivesNothing function);

    /// <summary>Axiom's own function, put where the language lets it be without moving a line.</summary>
    protected abstract IEnumerable<LineChange> Helpers(IReadOnlyList<string> lines, BraceCode code);

    /// <summary>The changes to one function: what it returns, wherever it returns a value, passed through Axiom's function.</summary>
    protected virtual IEnumerable<LineChange> ChangesTo(GivesNothing function, IReadOnlyList<string> lines, BraceCode code)
    {
        var (before, after) = Passing(function);

        foreach (var value in function.Places.Where(place => place.Missing is null).Select(place => place.Value).OfType<ValueWritten>())
        {
            yield return new LineChange(value.FirstLine, value.FirstColumn, 0, before);
            yield return new LineChange(value.LastLine, value.AfterColumn, 0, after);
        }
    }

    /// <summary>Put at the end of the file's last line of code - before a comment it ends with, which would blank it out.</summary>
    protected static LineChange AtTheEnd(BraceCode code, string helper)
    {
        var last = Enumerable.Range(1, code.Masked.Count).LastOrDefault(line => code.Masked[line - 1].Trim().Length > 0, 1);
        return new LineChange(last, code.Masked[last - 1].TrimEnd().Length, 0, helper);
    }

    /// <summary>Put before the file's first line of code, so the comments above it, which some languages read as settings, stay first.</summary>
    protected static LineChange AtTheStart(BraceCode code, string helper)
    {
        var first = Enumerable.Range(1, code.Masked.Count).FirstOrDefault(line => code.Masked[line - 1].Trim().Length > 0, 1);
        return new LineChange(first, 0, 0, helper);
    }

    /// <summary>What the header has before the function's name, with the words that are not part of a type taken off.</summary>
    /// <param name="notTheType">The words that may come before the type: public, static.</param>
    protected static string? TypeBefore(string header, string name, string notTheType)
    {
        if (NamedIn(header, name) is not { } at) return null;

        var before = Regex.Replace(header[..at], $@"^\s*(?:(?:@\w+(?:\([^)]*\))?|{notTheType})\s+)*", "").Trim();
        if (!before.StartsWith('<')) return before;

        // A method's own type parameters, <T>, come before the type it gives back.
        var depth = 0;
        for (var index = 0; index < before.Length; index++)
        {
            if (before[index] == '<') depth++;
            else if (before[index] == '>' && --depth == 0) return before[(index + 1)..].Trim();
        }

        return null;
    }

    /// <summary>Where the function's name is in its header, before its parameters - or null.</summary>
    protected static int? NamedIn(string header, string name) =>
        Regex.Match(header, $@"(?<![\w.]){Regex.Escape(name)}\s*(?:<[^()]*>|\[[^\]]*\])?\s*\(") is { Success: true } named ? named.Index : null;

    /// <summary>What the header has between the ) that closes the function's parameters and the { of its body, or null.</summary>
    protected static string? AfterParameters(string header, string written, string name)
    {
        if (NamedIn(header, name) is not { } at || Brackets.ClosingParenthesis(header, header.IndexOf('(', at)) is not { } closing) return null;
        var body = header.LastIndexOf('{');
        return body > closing ? written[(closing + 1)..body].Trim() : null;
    }
}
