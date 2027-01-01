using System.Text;
using FixFinder.Core;
using FixFinder.Core.Checking;
using FixFinder.Core.Checking.Guides;
using FixFinder.Core.Execution;
using FixFinder.Core.LocalFixes;
using FixFinder.Core.Logic;
using FixFinder.Core.Parsing;
using FixFinder.Core.Parsing.Parsers;
using FixFinder.Core.Sql;

namespace FixFinder.Tests;

/// <summary>
/// SQL scripts kept in Fixtures/Sql. <c>Mistakes</c> holds scripts with one slip or several, and <c>Pairs</c> two that differ in one thing: the
/// wrong one has the mistake a check is about, and the right one is put right. Beside each is told.txt, what a reader is told of it, which was
/// read through by hand. <c>Runs</c> holds scripts with what a run of them prints.
/// </summary>
internal static class SqlSamples
{
    public static string Root => Path.Combine(AppContext.BaseDirectory, "Fixtures", "Sql");

    public static string FolderOf(string set, string name) => Path.Combine(Root, set, name);

    public static IReadOnlyList<string> NamesIn(string set) => [.. Directory.EnumerateDirectories(Path.Combine(Root, set)).Select(Path.GetFileName).OfType<string>().Order(StringComparer.Ordinal)];

    public static IReadOnlyList<ILocalFixRule> Rules { get; } = [.. LocalFixEngine.Rules.Where(rule => rule.Id.StartsWith("sql-", StringComparison.Ordinal))];

    public static IReadOnlyList<ILogicPattern> Checks { get; } = [.. LogicPatterns.All.Where(check => check.Id.StartsWith("logic-sql-", StringComparison.Ordinal))];

    public static TargetRunResult Run(string script, TimeSpan? limit = null) =>
        new TargetRunner(new ParserRegistry()).RunAsync(new TargetSpec { ExecutablePath = script, WorkingDirectory = Path.GetDirectoryName(script)!, Timeout = limit ?? TimeSpan.FromSeconds(20) }, CancellationToken.None).GetAwaiter().GetResult();

    /// <summary>What SQLite refuses of a script, which refusal it comes from where it is another's doing, and the change a rule makes of each.</summary>
    public static IEnumerable<(ParsedError Error, ParsedError? Because, LocalFix? Change)> RefusedIn(string script)
    {
        foreach (var (error, because, _) in SqlRefusals.In(Run(script).Lines, script))
        {
            CulpritFrameSelector.Select(error, [Path.GetDirectoryName(script)!]);
            var context = new LocalFixContext { Error = error, SourceRoot = Path.GetDirectoryName(script)! };
            yield return (error, because, because is not null ? null : Rules.Select(rule => rule.Propose(context)).FirstOrDefault(change => change is not null));
        }
    }

    public static IReadOnlyList<LogicFinding> ClaimsIn(string script) => SourceFile.ReadOnce(script) is { } source ? [.. Checks.SelectMany(check => check.Find(source)).OrderBy(claim => claim.Line)] : [];

    /// <summary>Everything told of a script: what SQLite refuses, how it is explained and what would put it right, and then what the checks find.</summary>
    public static string ToldOf(string script)
    {
        var told = new StringBuilder();
        foreach (var (error, because, change) in RefusedIn(script))
        {
            if (because is not null)
            {
                told.Append($"line {LineOf(error)}: {error.Message}\n  comes from line {LineOf(because)}\n");
                continue;
            }

            var kind = error.ExceptionType == SqlErrorParser.SyntaxError ? FindingKind.Syntax : FindingKind.Runtime;
            told.Append($"line {LineOf(error)}: {error.Message}\n  explained as: {FirstSentence(Guidebook.For(script, kind, null, error).Explanation)}\n");
            Tell(change);
        }

        foreach (var claim in ClaimsIn(script))
        {
            told.Append($"line {claim.Line}: {claim.PatternId} ({claim.Severity}, {claim.Confidence})\n  {claim.Message}\n");
            Tell(claim.Fix);
        }

        return told.ToString();

        void Tell(LocalFix? change)
        {
            if (change is null)
            {
                told.Append("  no change\n");
                return;
            }

            told.Append($"  {change.RuleId}: {change.Title}. {change.Explanation}\n");
            foreach (var (at, line) in change.NewLines.Index()) told.Append($"    {change.StartLine + at} | {line}".TrimEnd() + "\n");
        }
    }

    private static int? LineOf(ParsedError error) => error.Frames.FirstOrDefault()?.Line;

    private static string FirstSentence(string explanation) => explanation.IndexOf(". ", StringComparison.Ordinal) is >= 0 and var end ? explanation[..(end + 1)] : explanation;
}
