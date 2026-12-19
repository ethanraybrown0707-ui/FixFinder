using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using FixFinder.Core.Checking;
using FixFinder.Core.Engine;
using FixFinder.Core.Analysis.Frontends;

namespace FixFinder.Tests;

/// <summary>
/// FixFinder's findings as the lines an editor reads. What matters is that an editor really does read them, so the
/// MSBuild lines are held to the pattern VS Code itself uses, copied from its source rather than written from memory.
/// </summary>
/// <remarks>
/// In the collection that runs on its own, because a check from the command line applies the time a run is given, which
/// every other test shares - and a test's short limit must never reach a program another test is running alongside.
/// </remarks>
[Collection(SharedLanguageStandards.Name)]
public class CommandLineTests : IDisposable
{
    /// <summary>
    /// VS Code's built-in $msCompile pattern, verbatim from src/vs/workbench/contrib/tasks/common/problemMatcher.ts in
    /// microsoft/vscode (fetched 2026-09-25). Groups: 1 file, 2 location, 4 severity, 5 code, 6 message. Visual Studio
    /// and Rider read the same MSBuild format.
    /// </summary>
    private static readonly Regex MsCompile = new(
        @"^\s*(?:\s*\d+>)?(\S.*?)(?:\((\d+|\d+,\d+|\d+,\d+,\d+,\d+)\))?\s*:\s+(?:(\S+)\s+)?((?:fatal +)?error|warning|info)\s+(\w+\d+)?\s*:\s*(.*)$");

    private readonly TempFolder _temp = new();

    public void Dispose()
    {
        _temp.Dispose();
        GC.SuppressFinalize(this);
    }

    private static Finding Found(Severity severity, string file = @"C:\work\marks.py", string title = "Dividing by something that can be zero",
        string explanation = "`len(marks)` can still be 0 here") => new()
    {
        Kind = FindingKind.Runtime,
        Severity = severity,
        Confidence = Confidence.Possible,
        File = file,
        Line = 12,
        Title = title,
        Explanation = explanation,
        WhyItMatters = "why",
        SuggestedFix = "fix",
        CorrectedExample = "",
        RuleId = "analysis-division-by-zero",
    };

    [Theory]
    [InlineData(Severity.Error, "error")]
    [InlineData(Severity.Warning, "warning")]
    [InlineData(Severity.Suggestion, "info")]
    public void VsCodeReadsEveryFindingAsTheProblemItIs(Severity severity, string expected)
    {
        var line = DiagnosticLines.Line(Found(severity), DiagnosticFormat.MsBuild);
        var read = MsCompile.Match(line);

        Assert.True(read.Success, $"VS Code's $msCompile does not read: {line}");
        Assert.Equal(@"C:\work\marks.py", read.Groups[1].Value);
        Assert.Equal("12", read.Groups[2].Value);
        Assert.Equal(expected, read.Groups[4].Value);
        Assert.Equal(DiagnosticLines.Code("analysis-division-by-zero"), read.Groups[5].Value);
        Assert.Contains("Dividing by something that can be zero", read.Groups[6].Value, StringComparison.Ordinal);
        Assert.Contains("[analysis-division-by-zero]", read.Groups[6].Value, StringComparison.Ordinal);
    }

    /// <summary>OneDrive folders and "My Documents" have spaces in them, and the file still has to be found.</summary>
    [Fact]
    public void APathWithSpacesInItIsStillReadAsTheWholePath()
    {
        var file = @"C:\Users\student\OneDrive\My Coursework\week 3\marks.py";
        var read = MsCompile.Match(DiagnosticLines.Line(Found(Severity.Error, file), DiagnosticFormat.MsBuild));

        Assert.True(read.Success);
        Assert.Equal(file, read.Groups[1].Value);
    }

    /// <summary>An editor reads one line at a time, so an explanation over several lines would be cut at the first break.</summary>
    [Fact]
    public void AnExplanationOverSeveralLinesBecomesOne()
    {
        var line = DiagnosticLines.Line(Found(Severity.Error, explanation: "First part.\nSecond part.\r\nThird part."), DiagnosticFormat.MsBuild);

        Assert.DoesNotContain('\n', line);
        Assert.DoesNotContain('\r', line);
        Assert.Contains("Third part", MsCompile.Match(line).Groups[6].Value, StringComparison.Ordinal);
    }

    [Fact]
    public void ATitleThatAlreadyEndsASentenceIsNotGivenASecondFullStop()
    {
        var line = DiagnosticLines.Line(Found(Severity.Error, title: "Something went wrong."), DiagnosticFormat.MsBuild);

        Assert.DoesNotContain("..", line, StringComparison.Ordinal);
    }

    /// <summary>The code is worked out from the rule's name, so a rule keeps its code from one run and one version to the next.</summary>
    [Fact]
    public void ARuleHasTheSameCodeEveryTime()
    {
        var codes = Enumerable.Range(0, 5).Select(_ => DiagnosticLines.Code("analysis-null-used")).Distinct().ToList();

        Assert.Single(codes);
        Assert.Matches(@"^\w+\d+$", codes[0]);
        Assert.NotEqual(DiagnosticLines.Code("analysis-null-used"), DiagnosticLines.Code("analysis-division-by-zero"));
    }

    [Theory]
    [InlineData(Severity.Error, "error")]
    [InlineData(Severity.Warning, "warning")]
    [InlineData(Severity.Suggestion, "note")]
    public void TheGccFormIsFileLineColumnSeverityMessage(Severity severity, string expected)
    {
        var line = DiagnosticLines.Line(Found(severity), DiagnosticFormat.Gcc);
        var read = Regex.Match(line, @"^(?<file>.+):(?<line>\d+):(?<column>\d+): (?<severity>error|warning|note): (?<message>.+)$");

        Assert.True(read.Success, line);
        Assert.Equal(@"C:\work\marks.py", read.Groups["file"].Value);
        Assert.Equal("12", read.Groups["line"].Value);
        Assert.Equal(expected, read.Groups["severity"].Value);
    }

    [Fact]
    public void TheJsonCarriesEverythingAFindingSays()
    {
        using var read = JsonDocument.Parse(DiagnosticLines.Json([Found(Severity.Warning)]));
        var finding = read.RootElement[0];

        Assert.Equal(@"C:\work\marks.py", finding.GetProperty("file").GetString());
        Assert.Equal(12, finding.GetProperty("line").GetInt32());
        Assert.Equal("warning", finding.GetProperty("severity").GetString());
        Assert.Equal("analysis-division-by-zero", finding.GetProperty("rule").GetString());
        Assert.Equal("Not tested", finding.GetProperty("verified").GetString());
    }

    [Theory]
    [InlineData]
    [InlineData("--help")]
    public async Task AskingForHelpPrintsHowToUseIt(params string[] args)
    {
        var output = new StringWriter();
        var errors = new StringWriter();

        var code = await CommandLine.RunAsync(args, output, errors);

        Assert.Equal(CommandLine.CouldNotCheck, code);
        Assert.Contains("usage: axiom", errors.ToString(), StringComparison.Ordinal);
        Assert.Equal("", output.ToString());
    }

    /// <summary>Anything wrong with the command line is said plainly, and never printed where an editor reads problems.</summary>
    [Theory]
    [InlineData("marks.py", "--format", "xml")]
    [InlineData("marks.py", "--level", "expert")]
    [InlineData("marks.py", "--language", "cobol")]
    [InlineData("marks.py", "--format")]
    [InlineData("one.py", "two.py")]
    [InlineData("marks.py", "--colour", "blue")]
    [InlineData("marks.py", "--restore", "sometimes")]
    public async Task AMistakenCommandLineIsExplainedNotChecked(params string[] args)
    {
        var output = new StringWriter();
        var errors = new StringWriter();

        var code = await CommandLine.RunAsync(args, output, errors);

        Assert.Equal(CommandLine.CouldNotCheck, code);
        Assert.StartsWith("axiom: ", errors.ToString(), StringComparison.Ordinal);
        Assert.Equal("", output.ToString());
    }

    /// <summary>
    /// A check applies the time a run is given to the setting everything shares, and has to put it back: anything running
    /// it in-process would otherwise be left giving every run whatever the command line or the preferences said.
    /// </summary>
    [Fact]
    public async Task ACheckPutsTheSharedTimeLimitBackAsItFoundIt()
    {
        var before = Core.Execution.TargetFactory.RunTimeLimit;
        var distinctive = TimeSpan.FromSeconds(17);

        try
        {
            Core.Execution.TargetFactory.RunTimeLimit = distinctive;

            await CommandLine.RunAsync([Path.Combine(_temp.Path, "not-there.py"), "--time-limit", "5"], new StringWriter(), new StringWriter());

            Assert.Equal(distinctive, Core.Execution.TargetFactory.RunTimeLimit);
        }
        finally
        {
            Core.Execution.TargetFactory.RunTimeLimit = before;
        }
    }

    [Fact]
    public async Task AProgramThatIsNotThereIsSaidToBeUncheckable()
    {
        var errors = new StringWriter();

        var code = await CommandLine.RunAsync([Path.Combine(_temp.Path, "not-there.py")], new StringWriter(), errors);

        Assert.Equal(CommandLine.CouldNotCheck, code);
        Assert.Contains("There is no file", errors.ToString(), StringComparison.Ordinal);
    }

    /// <summary>
    /// The whole thing, for real: a program checked, its mistake printed as a line VS Code reads, and the exit code a
    /// build step can stop on. Only findings reach standard output; what is said about the run goes to standard error.
    /// </summary>
    [Fact]
    public async Task ARealProgramsMistakeArrivesAsALineVsCodeReads()
    {
        if (PythonFrontend.FindInterpreter() is null) return;

        var file = Path.Combine(_temp.Path, "share.py");
        await File.WriteAllTextAsync(file, "def share(prize, winners):\n    return prize / winners\n\nprint(share(120, 0))\n");

        var output = new StringWriter();
        var errors = new StringWriter();

        var code = await CommandLine.RunAsync([file], output, errors);

        Assert.Equal(CommandLine.FoundErrors, code);

        var lines = output.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(l => l.TrimEnd('\r')).ToList();
        Assert.NotEmpty(lines);
        Assert.All(lines, line => Assert.True(MsCompile.IsMatch(line), $"not a line VS Code reads: {line}"));
        Assert.Contains(lines, line => MsCompile.Match(line).Groups[4].Value == "error");

        Assert.Contains("syntax:", errors.ToString(), StringComparison.Ordinal);
    }

    /// <summary>What the check saw, listed under its ids where a person reads, and cited by id in the JSON an editor reads.</summary>
    [Fact]
    public async Task TheEvidenceIsListedAndEachFindingCitesItInTheJson()
    {
        if (PythonFrontend.FindInterpreter() is null) return;

        var file = Path.Combine(_temp.Path, "share.py");
        await File.WriteAllTextAsync(file, "def share(prize, winners):\n    return prize / winners\n\nprint(share(120, 0))\n");

        var output = new StringWriter();
        var errors = new StringWriter();

        var code = await CommandLine.RunAsync([file, "--format", "json"], output, errors);

        Assert.Equal(CommandLine.FoundErrors, code);
        Assert.Contains("evidence: EV-1, the program's own run: The program stopped on line 2 with ZeroDivisionError: division by zero.", errors.ToString(),
            StringComparison.Ordinal);

        using var read = JsonDocument.Parse(output.ToString());
        var crash = read.RootElement.EnumerateArray().First(finding => finding.GetProperty("line").GetInt32() == 2);
        Assert.Equal("EV-1", crash.GetProperty("evidence")[0].GetProperty("id").GetString());
        Assert.StartsWith("Rests on EV-1", crash.GetProperty("restsOn").GetString(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("0")]
    [InlineData("3601")]
    [InlineData("a minute")]
    public async Task ATimeLimitThatIsNotOneIsRefused(string given)
    {
        var errors = new StringWriter();

        var code = await CommandLine.RunAsync([Path.Combine(_temp.Path, "marks.py"), "--time-limit", given], new StringWriter(), errors);

        Assert.Equal(CommandLine.CouldNotCheck, code);
        Assert.Contains($"'{given}' is not a time limit - give a number of seconds from 1 to 3600", errors.ToString(), StringComparison.Ordinal);
    }

    /// <summary>A program stopped at the time given on the command line, and the time the window shares put back afterwards.</summary>
    [Fact]
    public async Task TheTimeLimitGivenStopsTheRunAndIsPutBack()
    {
        if (PythonFrontend.FindInterpreter() is null) return;

        var file = Path.Combine(_temp.Path, "wait.py");
        await File.WriteAllTextAsync(file, "import time\ntime.sleep(30)\nprint('done')\n");
        var before = Core.Execution.TargetFactory.RunTimeLimit;

        var output = new StringWriter();
        var started = DateTime.UtcNow;
        await CommandLine.RunAsync([file, "--time-limit", "2"], output, new StringWriter());

        Assert.Contains("It was still running after 2 seconds", output.ToString(), StringComparison.Ordinal);
        Assert.True(DateTime.UtcNow - started < TimeSpan.FromSeconds(25), "the run was not stopped at the time given");
        Assert.Equal(before, Core.Execution.TargetFactory.RunTimeLimit);
    }

    /// <summary>The report saved as the window saves it, with the program's mistake in it, and the findings still printed as lines.</summary>
    [Fact]
    public async Task TheWholeReportCanBeSavedAsAWebPage()
    {
        if (PythonFrontend.FindInterpreter() is null) return;

        var file = Path.Combine(_temp.Path, "share.py");
        await File.WriteAllTextAsync(file, "def share(prize, winners):\n    return prize / winners\n\nprint(share(120, 0))\n");
        var page = Path.Combine(_temp.Path, "report.html");

        var output = new StringWriter();
        var errors = new StringWriter();

        var code = await CommandLine.RunAsync([file, "--html", page], output, errors);

        Assert.Equal(CommandLine.FoundErrors, code);
        Assert.NotEmpty(output.ToString().Trim());
        Assert.Contains($"report: saved to {page}", errors.ToString(), StringComparison.Ordinal);

        var html = await File.ReadAllTextAsync(page);
        Assert.Contains("<title>Axiom report - share.py</title>", html, StringComparison.Ordinal);
        Assert.Contains("ZeroDivisionError", html, StringComparison.Ordinal);
        Assert.Contains("share.py  ·  line 2", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AProgramWithNothingWrongExitsCleanly()
    {
        if (PythonFrontend.FindInterpreter() is null) return;

        var file = Path.Combine(_temp.Path, "fine.py");
        await File.WriteAllTextAsync(file, "print('hello')\n");

        var output = new StringWriter();

        var code = await CommandLine.RunAsync([file], output, new StringWriter());

        Assert.Equal(CommandLine.NothingWrong, code);
        Assert.Equal("", output.ToString().Trim());
    }

    /// <summary>
    /// Axiom's messages hold × and → (a size such as 1920×1080, a health gain such as 84 → 100), and they reach a file as
    /// UTF-8 bytes. The messages here are the ones printed for a value the command line does not take.
    /// </summary>
    [Theory]
    [InlineData("--time-limit", "×")]
    [InlineData("--restore", "→")]
    public async Task AMessageHoldingSymbolsReachesTheOutputAsUtf8Bytes(string option, string value)
    {
        using var outputBytes = new MemoryStream();
        using var errorBytes = new MemoryStream();

        var code = await CommandLine.RunAsync(
            [Path.Combine(_temp.Path, "marks.py"), option, value],
            CommandLineOutput.Utf8Writer(outputBytes), CommandLineOutput.Utf8Writer(errorBytes));

        Assert.Equal(CommandLine.CouldNotCheck, code);
        var written = errorBytes.ToArray();
        Assert.True(written.AsSpan().IndexOf(Encoding.UTF8.GetBytes(value)) >= 0, $"the UTF-8 bytes of '{value}' are not in the output");
        Assert.Contains($"'{value}' is not", Encoding.UTF8.GetString(written), StringComparison.Ordinal);
    }

    /// <summary>Choosing the command line's output leaves the console's code page as it was, for the commands after it.</summary>
    [Fact]
    public void ChoosingTheOutputDoesNotChangeTheConsoleCodePage()
    {
        var before = Console.OutputEncoding.CodePage;

        _ = CommandLineOutput.ForProcess();

        Assert.Equal(before, Console.OutputEncoding.CodePage);
    }

    /// <summary>
    /// A console that refuses the text - here, a handle that is not a console - hands it to the writer it falls back to,
    /// unchanged, and everything after the refusal goes there too.
    /// </summary>
    [Fact]
    public void TextTheConsoleRefusesGoesToTheFallbackWriterIntact()
    {
        if (!OperatingSystem.IsWindows()) return;

        var fallback = new StringWriter();
        var writer = new ConsoleUnicodeWriter(IntPtr.Zero, fallback);

        writer.WriteLine("desktop (1920×1080)");
        writer.Write("Accessibility 84 → 100");

        Assert.Equal("desktop (1920×1080)" + Environment.NewLine + "Accessibility 84 → 100", fallback.ToString());
    }
}
