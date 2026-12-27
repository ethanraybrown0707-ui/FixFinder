using System.Text.RegularExpressions;

namespace FixFinder.Core.Analysis.Dynamic;

/// <summary>Go's copy: each value passed through a function of Axiom's own with the type the function gives back, after the program's last line.</summary>
internal sealed partial class GoGivingNothing(BraceDialect dialect) : GivingNothing(dialect)
{
    public override GivingBack GivesBack { get; } = new(["nil"]);

    /// <summary>One result without a name: (value, err) gives back two, and a named one can be given back without saying it.</summary>
    protected override string? ResultType(string header, string written, string name) =>
        AfterParameters(header, written, name) is { Length: > 0 } result && !result.StartsWith('(') ? result : null;

    protected override (string Before, string After) Passing(GivesNothing function) => ($"fixFinderGave[{function.ResultType}]({function.Id}, nil, ", ")");

    protected override IEnumerable<LineChange> Helpers(IReadOnlyList<string> lines, BraceCode code)
    {
        var showing = Dialect.Additions(code.Masked).ToList();
        if (showing is not [var (packageLine, imports), var (_, showFunctions)]) yield break;

        yield return new LineChange(packageLine, code.Masked[packageLine - 1].TrimEnd().Length, 0, imports + "; import (fixFinderRuntime \"runtime\"; fixFinderSync \"sync\")");
        yield return AtTheEnd(code, showFunctions +
            "; var fixFinderAlready = map[int]bool{}; var fixFinderOneAtATime fixFinderSync.Mutex" +
            "; func fixFinderGave[T any](function int, nothing T, value T) T { fixFinderOneAtATime.Lock(); defer fixFinderOneAtATime.Unlock(); " +
            "shown := fixFinderShow(value); if shown == \"nil\" || fixFinderAlready[function] { return value }; fixFinderAlready[function] = true; " +
            "_, ours, _, _ := fixFinderRuntime.Caller(1); _, theirs, line, known := fixFinderRuntime.Caller(2); " +
            "if !known { line = -1 } else if ours != theirs { line = 0 }; " +
            $"fixFinderFmt.Fprintln(fixFinderOs.Stderr, \"{BraceMissingValue.Marker} gave\", function, line, fixFinderStrings.ReplaceAll(shown, \"\\n\", \" \")); " +
            $"if fixFinderOs.Getenv(\"{AskedBy}\") == fixFinderStrconv.Itoa(function) {{ return nothing }}; return value }}");
    }
}

/// <summary>
/// Rust's copy: each Option passed through a function of Axiom's own after the program's last line. #[track_caller] on the
/// function says which line called it.
/// </summary>
internal sealed partial class RustGivingNothing(BraceDialect dialect) : GivingNothing(dialect)
{
    public override GivingBack GivesBack { get; } = new(["None"], LastLineGivesBack: true, ValueAlone: OneValue(), NotOneValue: AMacro());

    /// <summary>A name, or Some( ) with what it holds.</summary>
    [GeneratedRegex(@"^(?:[a-z_]\w*|Some\(.*\))$")]
    private static partial Regex OneValue();

    /// <summary>A ?, which gives back None itself from inside the value.</summary>
    [GeneratedRegex(@"\?")]
    private static partial Regex AMacro();

    [GeneratedRegex(@"(?<!\w)(?:async|const|extern)\s")]
    private static partial Regex AnotherKind();

    protected override bool CanBeChanged(string header, BraceFunction function, BraceCode code) =>
        !AnotherKind().IsMatch(header) && !Enumerable.Range(function.Header, function.End - function.Header).Any(line => code.Masked[line - 1].Contains('?'));

    protected override string? ResultType(string header, string written, string name)
    {
        var result = AfterParameters(header, written, name) ?? "";
        var where = result.IndexOf(" where ", StringComparison.Ordinal);
        if (where >= 0) result = result[..where];
        return result.StartsWith("->", StringComparison.Ordinal) && result[2..].Trim() is var type && type.StartsWith("Option<", StringComparison.Ordinal) ? type : null;
    }

    protected override (string Before, string After) Passing(GivesNothing function) =>
        ($"{{ let fixfinder_value: {function.ResultType} = ",
         $"; let fixfinder_shown = {Dialect.Shown("", "fixfinder_value")}; let fixfinder_caller = std::panic::Location::caller(); " +
         $"fixfinder_gave({function.Id}, if fixfinder_caller.file() == file!() {{ fixfinder_caller.line() }} else {{ 0 }}, fixfinder_shown, fixfinder_value) }}");

    protected override IEnumerable<LineChange> ChangesTo(GivesNothing function, IReadOnlyList<string> lines, BraceCode code)
    {
        var header = code.Masked[function.Function.Header - 1];
        return base.ChangesTo(function, lines, code).Prepend(new LineChange(function.Function.Header, header.Length - header.TrimStart().Length, 0, "#[track_caller] "));
    }

    protected override IEnumerable<LineChange> Helpers(IReadOnlyList<string> lines, BraceCode code)
    {
        foreach (var (_, showing) in Dialect.Additions(code.Masked))
        {
            yield return AtTheEnd(code, showing +
                " static FIXFINDER_ALREADY: std::sync::Mutex<Vec<u32>> = std::sync::Mutex::new(Vec::new());" +
                " fn fixfinder_gave<T>(function: u32, line: u32, shown: String, value: Option<T>) -> Option<T> {" +
                " if value.is_none() { return value; }" +
                " { let mut already = FIXFINDER_ALREADY.lock().unwrap(); if already.contains(&function) { return value; } already.push(function); }" +
                $" eprintln!(\"{Gave}{{}} {{}} {{}}\", function, line, shown.replace('\\n', \" \"));" +
                $" if std::env::var(\"{AskedBy}\").ok() == Some(function.to_string()) {{ None }} else {{ value }} }}");
        }
    }
}

/// <summary>C's copy: each pointer returned held in a variable of the function's type first. C keeps no lines a running program can read, so none is said.</summary>
internal class CGivingNothing(BraceDialect dialect) : GivingNothing(dialect)
{
    public override GivingBack GivesBack { get; } = new(["NULL"]);

    protected override string? ResultType(string header, string written, string name) =>
        TypeBefore(header, name, "static|inline|extern|__inline__") is { Length: > 0 } type && type.EndsWith('*') ? type : null;

    protected override (string Before, string After) Passing(GivesNothing function) =>
        ($"{{ {function.ResultType} axiom_value = ",
         $"; if (axiom_value != 0 && axiom_gives_nothing({function.Id}, {(Dialect.Shows(function.ResultType) ? Dialect.Shown(function.ResultType, "axiom_value") : "\"an address\"")})) " +
         "return 0; return axiom_value; }");

    /// <summary>In place of the whole return, its ; too: a return is one statement, and stays one, in braces, under an if without them.</summary>
    protected override IEnumerable<LineChange> ChangesTo(GivesNothing function, IReadOnlyList<string> lines, BraceCode code)
    {
        var (before, after) = Passing(function);

        foreach (var place in function.Places.Where(place => place.Missing is null))
        {
            if (place.Value is not { } value) continue;
            yield return new LineChange(place.Line, place.Column, "return".Length, before);
            var semicolon = code.Masked[value.LastLine - 1].IndexOf(';', value.AfterColumn);
            yield return new LineChange(value.LastLine, value.AfterColumn, semicolon < 0 ? 0 : semicolon + 1 - value.AfterColumn, after);
        }
    }

    protected override IEnumerable<LineChange> Helpers(IReadOnlyList<string> lines, BraceCode code)
    {
        yield return new LineChange(1, 0, 0, "static int axiom_gives_nothing(int axiom_function, const char *axiom_shown); " + Dialect.BeforeTheFirstLine);

        foreach (var (line, helpers) in Dialect.Additions(code.Masked))
        {
            yield return new LineChange(line, code.Masked[line - 1].TrimEnd().Length, 0, helpers +
                "\n#include <stdlib.h>\n#include <string.h>\n" +
                "static int axiom_gives_nothing(int axiom_function, const char *axiom_shown)\n{\n" +
                "    static int axiom_already[256];\n    static int axiom_count_already = 0;\n    int axiom_at;\n" +
                $"    const char *axiom_asked = getenv(\"{AskedBy}\");\n" +
                "    for (axiom_at = 0; axiom_at < axiom_count_already; axiom_at++) if (axiom_already[axiom_at] == axiom_function) return 0;\n" +
                "    if (axiom_count_already < 256) axiom_already[axiom_count_already++] = axiom_function;\n" +
                $"    axiom_say(\"{Gave}\", axiom_whole(axiom_function), \" -1 \", axiom_shown, (const char *)0);\n" +
                "    return axiom_asked != 0 && atoi(axiom_asked) == axiom_function;\n}\n");
        }
    }
}

/// <summary>
/// C++'s copy: C's, for a function or a method whose header says it gives back a pointer and whose own returns give back
/// nullptr or NULL in one place and a value in another - leaving out one with a lambda written in it, whose returns are the
/// lambda's own. A template's pointer, T *, is held as any other: the copy's variable is written inside the template, where
/// T is known.
/// </summary>
internal sealed partial class CppGivingNothing(BraceDialect dialect) : CGivingNothing(dialect)
{
    public override GivingBack GivesBack { get; } = new(["nullptr", "NULL"]);

    /// <summary>A lambda's start: what it captures in [ ], then its parameters, its body or mutable - [&amp;](int id) or [] {.</summary>
    [GeneratedRegex(@"\[[^\[\]]*\]\s*(?:\(|\{|mutable\b)")]
    private static partial Regex ALambda();

    /// <summary>The classes a method is written for, between its type and its name: the List:: of Node *List::find.</summary>
    [GeneratedRegex(@"(?:\b[A-Za-z_]\w*(?:\s*<[^<>]*>)?\s*::\s*)+$")]
    private static partial Regex ClassesOfTheName();

    protected override bool CanBeChanged(string header, BraceFunction function, BraceCode code) =>
        !Enumerable.Range(function.Header, function.End - function.Header + 1).Any(line => ALambda().IsMatch(code.Masked[line - 1]));

    protected override string? ResultType(string header, string written, string name)
    {
        if (TypeBefore(WithoutTemplateParameters(header), name, @"static|inline|extern|virtual|constexpr|explicit|friend|\[\[[\w:, ]+\]\]") is not { Length: > 0 } before)
            return null;

        var type = ClassesOfTheName().Replace(before, "").Trim();
        return type.EndsWith('*') ? type : null;
    }

    /// <summary>
    /// The header with the template &lt;typename T&gt; it starts with blanked, as that names the template's types and is not the
    /// type the function gives back - read to the &gt; that closes it, past any &lt; &gt; inside it.
    /// </summary>
    private static string WithoutTemplateParameters(string header)
    {
        var start = header.Length - header.TrimStart().Length;
        if (!header.AsSpan(start).StartsWith("template") || header.IndexOf('<', start) is not (>= 0 and var opening)) return header;

        var depth = 0;
        for (var at = opening; at < header.Length; at++)
        {
            if (header[at] == '<') depth++;
            else if (header[at] == '>' && --depth == 0) return new string(' ', at + 1) + header[(at + 1)..];
        }

        return header;
    }
}
