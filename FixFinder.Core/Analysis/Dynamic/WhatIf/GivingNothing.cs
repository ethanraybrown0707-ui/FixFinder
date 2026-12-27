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
internal abstract class GivingNothing
{
    /// <summary>The environment variable that names the function to give back nothing, by <see cref="GivesNothing.Id"/>; without it, the copy does as the program does.</summary>
    public const string AskedBy = "AXIOM_WHAT_IF";

    /// <summary>What the copy prints, before the function's number, the line it was called from and what it gave.</summary>
    public const string Gave = BraceMissingValue.Marker + " gave ";

    /// <summary>What the copy prints for the line a function was called from when the call is not in the same file.</summary>
    public const int CalledFromOutside = 0;

    /// <summary>What the copy prints for the line a function was called from when it cannot tell.</summary>
    public const int NotKnown = -1;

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
        ".erl" => new ErlangGivingNothing(),
        ".fsx" => new FSharpGivingNothing(),
        ".ml" => new OCamlGivingNothing(),
        _ => null,
    };

    /// <summary>The file's lines, blanked as the language writes its text and comments.</summary>
    public CodeLines Read(IReadOnlyList<string> lines) => new(lines, Blanked(lines));

    protected abstract IReadOnlyList<string> Blanked(IReadOnlyList<string> lines);

    /// <summary>Whether the copy is built with Axiom's crash report: C's and C++'s, which stop on a null pointer without a word.</summary>
    public virtual bool BuildsTheCopyWithACrashReport => false;

    /// <summary>The file's functions that give back nothing in one place and a value in another, in the order they are written.</summary>
    public abstract IReadOnlyList<GivesNothing> FunctionsOf(CodeLines code);

    /// <summary>The copy's lines: the program's, with each function's values passed through Axiom's and no line moved.</summary>
    public IReadOnlyList<string> Copy(CodeLines code, IReadOnlyList<GivesNothing> functions)
    {
        var changes = functions.SelectMany(function => ChangesTo(function, code)).Concat(Helpers(code)).ToList();
        var copy = code.Written.ToArray();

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
    public virtual string AsWritten(string said, CodeLines code) => said;

    /// <summary>Axiom's own function, put where the language lets it be without moving a line.</summary>
    protected abstract IEnumerable<LineChange> Helpers(CodeLines code);

    /// <summary>The changes to one function, so what it gives back passes through Axiom's function.</summary>
    protected abstract IEnumerable<LineChange> ChangesTo(GivesNothing function, CodeLines code);

    /// <summary>Put at the end of the file's last line of code - before a comment it ends with, which would blank it out.</summary>
    protected static LineChange AtTheEnd(CodeLines code, string helper)
    {
        var last = Enumerable.Range(1, code.Masked.Count).LastOrDefault(line => code.Masked[line - 1].Trim().Length > 0, 1);
        return new LineChange(last, code.Masked[last - 1].TrimEnd().Length, 0, helper);
    }

    /// <summary>Where a line's code starts: past the end of a comment begun above it, too, which its blanked line has as space.</summary>
    protected static int IndentationOf(string masked) => masked.Trim().Length == 0 ? 0 : masked.Length - masked.TrimStart().Length;

    /// <summary>Put before the file's first line of code, so the comments above it, which some languages read as settings, stay first.</summary>
    protected static LineChange AtTheStart(CodeLines code, string helper)
    {
        var first = Enumerable.Range(1, code.Masked.Count).FirstOrDefault(line => code.Masked[line - 1].Trim().Length > 0, 1);
        return new LineChange(first, IndentationOf(code.Masked[first - 1]), 0, helper);
    }
}
