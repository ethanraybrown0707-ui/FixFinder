using System.Text.RegularExpressions;
using FixFinder.Core.Analysis.Frontends;
using FixFinder.Core.Execution;
using FixFinder.Core.LocalFixes;
using FixFinder.Core.Parsing;
using FixFinder.Core.Parsing.Parsers;

namespace FixFinder.Core.Checking;

/// <summary>
/// What the errors a Bash script's run printed say of the run. Bash goes on to the next line after most errors, so a script that
/// ends with a failing code did not, for that, stop where it met one: the code is its last command's.
/// </summary>
internal static partial class BashRunErrors
{
    /// <summary>What Bash prints as it ends a script: a name with no value, under set -u.</summary>
    [GeneratedRegex(@"^(?<name>[^:\s]+): unbound variable$")]
    private static partial Regex Unbound();

    [GeneratedRegex(@"^(?<name>\w+): ")]
    private static partial Regex StartsWithAName();

    /// <summary>A program's message about a file: its name, and the system's own words for what was wrong.</summary>
    [GeneratedRegex(@"^(?<program>[\w.+-]+): (?<said>.*\b(?<why>No such file or directory|Permission denied|Is a directory|Not a directory|File exists|Directory not empty))\s*$")]
    private static partial Regex AboutAFile();

    /// <summary>
    /// Every error a run printed, in order: Bash's own, which name their line, and those of the programs the script started, which
    /// do not. One of those is given the line of the only command in the script it can be from, and left out when there are more.
    /// </summary>
    public static IReadOnlyList<ParsedError> In(IReadOnlyList<CapturedLine> lines, string scriptFile)
    {
        var said = BashParser.RunErrors(lines);
        if (!lines.Any(line => line.Stream == StreamKind.StdErr && AboutAFile().IsMatch(line.Text))) return said;
        if (SourceFile.Read(scriptFile) is not { } source || BashScript.Of(source) is not { } script) return said;

        var commands = script.Everything.OfType<BashSimple>().Where(command => command.Words.Count > 0).ToList();

        // What another file, or a command named by a value, starts cannot be told from this script; nor what it prints itself.
        if (commands.Any(command => command.Named is null or "source" or "." or "eval" or "exec")) return said;

        var placed = new List<ParsedError>();
        foreach (var line in lines.Where(line => line.Stream == StreamKind.StdErr))
        {
            if (AboutAFile().Match(line.Text) is not { Success: true } message || message.Groups["program"].Value is var program && script.Functions.ContainsKey(program)) continue;
            if (script.Text.Contains(message.Groups["why"].Value, StringComparison.Ordinal)) continue;
            if (OnlyOneItCanBeFrom(script, commands, program, message.Groups["said"].Value) is not { } command) continue;

            var frame = new ErrorFrame { Order = 0, File = scriptFile, Line = script.LineOf(command.Start), RawLine = line.Text };
            placed.Add(new ParsedError
            {
                LanguageId = "bash", Confidence = 80, RawText = line.Text, FirstLineSequence = line.Sequence,
                ExceptionType = BashParser.RuntimeError, Message = line.Text.Trim(), Frames = [frame], CulpritFrame = frame,
            });
        }

        return placed.Count == 0 ? said : [.. said.Concat(placed).OrderBy(error => error.FirstLineSequence)];
    }

    private static BashSimple? OnlyOneItCanBeFrom(BashScript script, IReadOnlyList<BashSimple> commands, string program, string said)
    {
        var itsOwn = commands.Where(command => command.Named!.Split('/')[^1] == program).ToList();
        if (itsOwn is [var only]) return only;

        // Of several, the one given the file the message names, when no other was.
        var given = itsOwn.Where(command => command.Words.Skip(1).Any(word => word.Plain is { Length: > 1 } plain && !plain.StartsWith('-') && NamesIt(said, plain))).ToList();
        return given is [var named] && itsOwn.All(command => ReferenceEquals(command, named) || command.Words.Skip(1).All(word => word.Plain is not null)) ? named : null;

        static bool NamesIt(string said, string file) => Regex.IsMatch(said, $@"(?<![\w./-]){Regex.Escape(file)}(?![\w/-])");
    }

    /// <summary>
    /// Whether Bash went on past an error. It does past all but these: a name with no value, under set -u; <c>${name:?}</c> with
    /// none; and, under set -e, a command that failed where nothing asked whether it would.
    /// </summary>
    public static bool GoesOnAfter(ParsedError error, string scriptFile)
    {
        if (error is not { LanguageId: "bash", ExceptionType: BashParser.RuntimeError, Message: { } message }) return false;
        if (Unbound().IsMatch(message)) return false;

        var frame = LocalFixContext.OwnFrame(error);
        if (frame?.Line is not { } line || SourceFile.Read(scriptFile) is not { } source || BashScript.Of(source) is not { } script) return true;
        if (frame.File is { } named && !string.Equals(Path.GetFileName(named), Path.GetFileName(scriptFile), StringComparison.OrdinalIgnoreCase)) return true;

        return !AsksForAValue(script, line, message) && !StopsAtAFailure(script) || script.Covering<BashStatement>(line).Any(statement => IsAskedAbout(script, statement));
    }

    /// <summary>Whether the script ended itself: the message is the one <c>${name:?message}</c> prints where the variable has no value.</summary>
    public static bool IsItsOwnCheck(ParsedError error, string scriptFile) =>
        error is { LanguageId: "bash", ExceptionType: BashParser.RuntimeError, Message: { } message } && LocalFixContext.OwnFrame(error)?.Line is { } line &&
        SourceFile.Read(scriptFile) is { } source && BashScript.Of(source) is { } script && AsksForAValue(script, line, message);

    private static bool AsksForAValue(BashScript script, int line, string message) => StartsWithAName().Match(message) is { Success: true } starts &&
        script.Covering<BashParameter>(line).Any(parameter => parameter.Name == starts.Groups["name"].Value && parameter.Operator is ":?" or "?");

    [GeneratedRegex(@"\A#!.*\bbash\s+-\w*e")]
    private static partial Regex AsksToOnItsFirstLine();

    /// <summary>set -e, set -euo pipefail or set -o errexit: the script ends at the first command that fails.</summary>
    private static bool StopsAtAFailure(BashScript script) =>
        AsksToOnItsFirstLine().IsMatch(script.Text) ||
        script.Everything.OfType<BashSimple>().Any(command => command.Named == "set" && command.Words.Skip(1).Any(word =>
            word.Plain is { } option && (option == "errexit" || option.StartsWith('-') && !option.StartsWith("--", StringComparison.Ordinal) && option.Contains('e'))));

    /// <summary>
    /// Whether the script asks how a statement went - it is what an if or a loop asks, it is before || or &amp;&amp;, or it is in a function
    /// something asks that of - so that set -e lets it fail.
    /// </summary>
    private static bool IsAskedAbout(BashScript script, BashStatement statement)
    {
        var asked = script.Everything.SelectMany<BashNode, BashNode>(node => node switch
        {
            BashBranch branch => branch.Test,
            BashWhile loop => loop.Test,
            BashAndOr either => [either.Left],
            BashStatement { Negated: true } not => [not],
            _ => [],
        }).ToList();
        if (asked.Any(part => part.Start <= statement.Start && part.End >= statement.End)) return true;

        var inside = script.Functions.Values.Where(function => function.Start <= statement.Start && function.End >= statement.End).Select(function => function.Name).ToHashSet(StringComparer.Ordinal);
        return inside.Count > 0 && asked.SelectMany(BashScript.Within).OfType<BashSimple>().Any(command => command.Named is { } called && inside.Contains(called));
    }
}
