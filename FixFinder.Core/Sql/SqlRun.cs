using System.Text.RegularExpressions;
using FixFinder.Core.Checking;
using FixFinder.Core.Execution;
using FixFinder.Core.LocalFixes;
using FixFinder.Core.Parsing;

namespace FixFinder.Core.Sql;

/// <summary>
/// Runs a script in a database of its own, in memory and gone when it ends, as SQLite's shell runs one: a statement that is refused is said, and
/// the next one runs. What it prints is what the shell prints, and its errors are in the shell's words. The line they give is the one the mistake
/// is on, where SQLite says it; the shell's own is the one its statement starts on.
/// </summary>
internal static partial class SqlRun
{
    /// <summary>The argument that has only the errors printed, and no rows.</summary>
    public const string OnlyErrors = "--errors";

    private const int MostLinesNamed = 12;

    /// <summary>What a line of a run's output starts with that says what of the script was not run here.</summary>
    public const string NotRun = "Axiom did not run";

    /// <summary>Rows are printed up to so many lines; past them they are still worked out, and no longer printed.</summary>
    private const int MostLines = 50_000;

    private const int LongestContext = 78;
    private const int LongestBeforeTheMark = 50;
    private const int MarkTurnsAround = 25;

    /// <summary>What SQLite says of a table or a view it does not have: no such table: main.orders.</summary>
    [GeneratedRegex(@"^no such (?:table|view): (?:\w+\.)?(?<name>\S+)$")]
    internal static partial Regex NoTable();

    public static async Task<TargetRunResult> RunAsync(TargetSpec spec, ParserRegistry parsers, Action<CapturedLine>? captured, CancellationToken cancellationToken)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        limit.CancelAfter(spec.Timeout);
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var lines = new List<CapturedLine>();
        void Print(StreamKind stream, string text)
        {
            foreach (var written in text.Split('\n'))
            {
                var line = new CapturedLine(lines.Count + 1, stream, written.TrimEnd('\r'), watch.Elapsed);
                lines.Add(line);
                captured?.Invoke(line);
            }
        }

        // SQLite works in this program and not in one of its own, so that the window stays free it is given a thread.
        var (errors, notRun) = await Task.Run(() => SqlProgram.Of(spec.ExecutablePath) is { } program ? Run(program, spec.Arguments.Contains(OnlyErrors, StringComparison.Ordinal), Print, limit.Token) : (-1, 0), CancellationToken.None);
        watch.Stop();
        if (errors < 0)
        {
            const string unread = "The script could not be read from the disk.";
            return new TargetRunResult { Outcome = RunOutcome.LaunchFailed, Lines = [], Duration = watch.Elapsed, LaunchError = unread, Explanation = unread };
        }

        var outcome = cancellationToken.IsCancellationRequested ? RunOutcome.Cancelled : limit.IsCancellationRequested ? RunOutcome.TimedOut : errors > 0 ? RunOutcome.ExitedNonZero : RunOutcome.ExitedClean;
        return new TargetRunResult
        {
            Outcome = outcome,
            ExitCode = outcome is RunOutcome.Cancelled or RunOutcome.TimedOut ? null : errors > 0 ? 1 : 0,
            Lines = lines,
            Duration = watch.Elapsed,
            Error = errors > 0 ? parsers.Parse(lines) : null,
            Explanation = outcome switch
            {
                RunOutcome.TimedOut => $"It was still running after {spec.Timeout.TotalSeconds:0} seconds, so it was stopped.",
                RunOutcome.Cancelled => "It was stopped.",
                RunOutcome.ExitedNonZero => $"SQLite refused {errors} of its statements{(notRun == 0 ? " and ran the others" : $", and {notRun} could not be run here")}.",
                _ => notRun == 0 ? "SQLite ran every statement." : $"SQLite refused none of its statements, and {notRun} could not be run here.",
            },
        };
    }

    /// <summary>Runs a script as it would read with a change made in it, where the original is, and says what it was refused.</summary>
    public static async Task<CheckResult> CheckAsync(string path, string changed, TimeSpan timeout, CancellationToken cancellationToken)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        limit.CancelAfter(timeout);
        var lines = new List<CapturedLine>();
        var refused = await Task.Run(() =>
        {
            var program = SqlProgram.Of(new SqlScriptFile(path, SqlScript.Read(changed)));
            return program.NotRunBecause is not null ? -1
                : Run(program, onlyErrors: true, (stream, text) => lines.AddRange(text.Split('\n').Select(line => new CapturedLine(0, stream, line, TimeSpan.Zero))), limit.Token).Refused;
        }, CancellationToken.None);
        cancellationToken.ThrowIfCancellationRequested();
        return refused < 0 || limit.IsCancellationRequested ? CheckResult.NotRun : new CheckResult(true, refused > 0 ? 1 : 0, lines, Parsing.Parsers.SqlErrorParser.ParseAll(lines));
    }

    /// <summary>
    /// What a run of a copy with a change in it shows: that what was refused is taken now, or is not, by what SQLite said of the script before. A
    /// statement of another place may be refused that could not be reached before, which is a mistake of its own and no failure of the change.
    /// </summary>
    public static async Task<VerificationStep> JudgeAsync(SourceFile before, ParsedError refused, IReadOnlyList<CapturedLine> printed, CancellationToken cancellationToken)
    {
        var asItWas = await CheckAsync(before.Path, string.Join("\n", before.Lines), TimeSpan.FromSeconds(10), cancellationToken);
        if (!asItWas.Ran) return new VerificationStep(VerificationStage.Ran, StageResult.Inconclusive, "The copy ran. The script as it was did not run to its end in 10 seconds, so the two could not be compared.");
        var earlier = asItWas.Errors.Select(error => error.Message).ToList();
        var now = Parsing.Parsers.SqlErrorParser.ParseAll(printed).Select(error => error.Message).ToList();
        if (now.Count(message => message == refused.Message) is var same && same > 0 && same >= earlier.Count(message => message == refused.Message))
            return new VerificationStep(VerificationStage.Ran, StageResult.Failed, "The copy ran, and SQLite refused it in the same words.");

        foreach (var message in earlier) now.Remove(message);
        return now.Count > 0
            ? new VerificationStep(VerificationStage.Ran, StageResult.Inconclusive, $"The copy ran, and SQLite took this statement. It then refused one it could not get to before: {now[0]}.")
            : new VerificationStep(VerificationStage.Ran, StageResult.Passed, earlier.Count > 1 ? "The copy ran, and SQLite took this statement. What it says of the others is the same or less." : "The copy ran, and SQLite refused none of its statements.");
    }

    /// <returns>How many statements were refused, and how many could not be run here though nothing is wrong with them.</returns>
    private static (int Refused, int NotRun) Run(SqlProgram program, bool onlyErrors, Action<StreamKind, string> print, CancellationToken stop)
    {
        using var database = new SqliteDatabase(stop);
        var printed = 0;
        var printer = new SqlPrinter(line =>
        {
            if (onlyErrors || ++printed > MostLines) return;
            print(StreamKind.StdOut, printed == MostLines ? "... and more rows, which are not printed." : line);
        });

        var errors = 0;
        var (isTheChosen, endsAtAnError) = (false, false);
        var rowsRefused = new List<(SqlScriptFile File, int Line, SqliteStop Stop)>();
        var notMadeHere = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var (usesOthers, othersTables, notRunHere) = (new List<(SqlScriptFile File, int Line)>(), new List<string>(), 0);
        var fromOthers = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (file, statement) in program.InOrder)
        {
            if (stop.IsCancellationRequested) break;
            isTheChosen |= ReferenceEquals(file, program.Chosen);
            if (rowsRefused.Count > 0 && !ReferenceEquals(rowsRefused[0].File, file)) SayRowsRefused();
            if (errors > 0 && endsAtAnError) break;
            if (statement is SqlClientLine line)
            {
                if (isTheChosen && SqlShellLine.Of(line) is { Command: var command } given)
                {
                    if (command == "bail") endsAtAnError = given.IsOn;
                    else if (!Follow(given, printer, print)) print(StreamKind.StdErr, $"{NotRun} line {file.Script.LineOf(line.Span.Start)} of {file.Name}: {line.Written.Trim()}");
                }

                continue;
            }

            var answer = database.Run(file.Script.ToRun(statement), given: (columns, row) => { if (isTheChosen) printer.Row(columns, row); }, asTexts: true);
            if (isTheChosen) printer.Done(answer.Columns);
            if (answer.Stopped is not { } refused || refused.WasInterrupted && stop.IsCancellationRequested) continue;

            var at = file.Script.LineOf(statement.Span.Start);
            if (refused.IsForWantOfRoom)
            {
                notRunHere++;
                print(StreamKind.StdErr, $"{NotRun} line {at} of {file.Name} to its end: SQLite may use {SqliteDatabase.MostGigabytes} GB of memory here for all that is run in it at once, and it ran out.");
                continue;
            }

            // A script for a database that is there already is right to use its tables, and so is what comes of them in a table of its own.
            var table = NoTable().Match(refused.Message) is { Success: true } named ? named.Groups["name"].Value : null;
            var missing = SqliteExtras.NotHere(refused.Message, file.Script.Written(statement.Span), SqliteDatabase.Version!);
            if (missing is null && table is not null && (fromOthers.Contains(table) || !program.MakesItsOwnTables && program.IsKeptElsewhere(table)))
            {
                notRunHere++;
                usesOthers.Add((file, at));
                if (!fromOthers.Contains(table) && !othersTables.Contains(table, StringComparer.OrdinalIgnoreCase)) othersTables.Add(table);
                if (SqlProgram.NameMadeBy(file.Script, statement) is { } made) fromOthers.Add(made);
                continue;
            }

            // What SQLite has elsewhere and not in Windows is no mistake, and neither is asking for a table that would have been made with it.
            var needed = missing ?? (table is not null && notMadeHere.TryGetValue(table, out var maker) ? $"{table}, which {maker} was to make" : null);
            if (needed is not null)
            {
                notRunHere++;
                print(StreamKind.StdErr, $"{NotRun} line {at} of {file.Name}: it needs {needed}.");
                if (SqlProgram.NameMadeBy(file.Script, statement) is { } name) notMadeHere[name] = $"line {at} of {file.Name}";
                continue;
            }

            if (file.Import is not null)
            {
                rowsRefused.Add((file, file.Script.LineOf(statement.Span.Start), refused));
                continue;
            }

            errors++;
            print(StreamKind.StdErr, Said(file, SqlErrorPlace.Of(database, file.Script, statement, refused), statement, refused));
        }

        if (rowsRefused.Count > 0) SayRowsRefused();
        foreach (var of in usesOthers.GroupBy(each => each.File))
        {
            var lines = of.Select(each => each.Line).Distinct().Select(number => $"{number}").ToList();
            var which = lines.Count > MostLinesNamed ? $"{of.Count()} statements of {of.Key.Name}, the first on line {lines[0]}" : $"line{(lines.Count == 1 ? "" : "s")} {SqlProgram.Listed(lines)} of {of.Key.Name}";
            print(StreamKind.StdErr, $"{NotRun} {which}. {(othersTables.Count == 1 ? "The table" : "The tables")} {SqlProgram.Listed(othersTables)} " +
                                     $"{(othersTables.Count == 1 ? "is" : "are")} made by no script here, and Axiom runs a script only in an empty database of its own.");
        }

        return (errors, notRunHere);

        // The rows of a file are put in by one line of the script, and that is the line to look at.
        void SayRowsRefused()
        {
            var ((file, at, first), others) = (rowsRefused[0], rowsRefused.Count - 1);
            var import = file.Import!;
            errors++;
            print(StreamKind.StdErr, $"{Heading(import.From, import.Line.Span.Start, first)}\n  {file.Name}, line {at}{(others == 0 ? "" : $", and {others} more")}");
            rowsRefused.Clear();
        }
    }

    private static string Heading(SqlScriptFile file, int at, SqliteStop refused)
    {
        var code = refused.Code & 0xff;
        return $"{(refused.WhileRunning ? "Runtime" : "Parse")} error near line {file.Script.LineOf(at)} of {file.Name}: {refused.Message}{(code > 1 ? $" ({code})" : "")}";
    }

    /// <summary>An error in the shell's words: Parse error near line 3 of orders.sql: no such column: nme, and under it the code, with a mark at the place.</summary>
    private static string Said(SqlScriptFile file, int at, SqlStatement statement, SqliteStop refused)
    {
        var said = Heading(file, at, refused);
        if (refused.At is not { } place) return said;

        var start = Math.Max(0, place - LongestBeforeTheMark);
        var written = file.Script.ToRun(statement)[start..];
        var shown = Regex.Replace(written.Length > LongestContext ? written[..LongestContext] : written, @"\s", " ");
        var mark = place - start;
        return $"{said}\n  {shown}\n  {(mark < MarkTurnsAround ? $"{new string(' ', mark)}^--- error here" : $"{new string(' ', mark - 14)}error here ---^")}";
    }

    /// <summary>A line for the shell that says how rows are printed is followed, and one that prints anything else or writes a file is not.</summary>
    /// <returns>Whether it was followed, or is one whose absence changes nothing.</returns>
    private static bool Follow(SqlShellLine line, SqlPrinter printer, Action<StreamKind, string> print)
    {
        switch (line.Command)
        {
            case "headers":
                printer.Headers(line.IsOn);
                break;
            case "mode" when line.Given is [var mode, ..]:
                printer.Mode(mode);
                return SqlPrinter.Draws(mode);
            case "separator" when line.Given is [var separator, ..]:
                printer.Separator(separator);
                break;
            case "nullvalue" when line.Given is [var shown, ..]:
                printer.NullAs(shown);
                break;
            case "print":
                print(StreamKind.StdOut, line.Whole);
                break;
            case "once" or "output":
                return line.Given.Count == 0;
            case "backup" or "cd" or "databases" or "dump" or "fullschema" or "indexes" or "save" or "schema" or "shell" or "show" or "system" or "tables":
                return false;
        }

        return true;
    }
}
