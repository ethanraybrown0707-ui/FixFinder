using System.Diagnostics;
using System.Text.RegularExpressions;
using FixFinder.Core;
using FixFinder.Core.Checking;
using FixFinder.Core.Checking.Guides;
using FixFinder.Core.Execution;
using FixFinder.Core.Http;
using FixFinder.Core.LocalFixes;
using FixFinder.Core.Logic;
using FixFinder.Core.Sources;
using Xunit.Abstractions;

namespace FixFinder.Tests;

/// <summary>
/// Bash scripts checked whole, as the window checks them: read by bash -n before they run, run by bash, what Bash could not read and
/// what a command met found at their lines, with changes checked in copies; every mistake Bash says nothing of run as it is and once
/// changed; and every example a Bash guide shows read and run. A computer without Bash passes over them.
/// </summary>
public partial class BashLiveTests(ITestOutputHelper output) : IDisposable
{
    private readonly TempFolder _temp = new();

    public void Dispose()
    {
        _temp.Dispose();
        GC.SuppressFinalize(this);
    }

    private string? Bash()
    {
        if (TargetFactory.FindOnPath("bash") is { } bash)
        {
            output.WriteLine($"Checked with {ScriptLanguages.VersionOf(ScriptLanguages.Bash)}: {bash}");
            return bash;
        }

        output.WriteLine("Not run on this computer: no Bash is here.");
        return null;
    }

    private string Write(string relative, string code)
    {
        var path = Path.Combine(_temp.Path, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, code.ReplaceLineEndings("\n"));
        return path;
    }

    private async Task<CheckReport> CheckAsync(string file)
    {
        var launch = TargetFactory.FromFile(file, LiveAllowance.For(file, TimeSpan.FromMinutes(2)));
        Assert.True(launch.Ok, launch.Problem);

        using var http = new FixFinderHttpClient();
        var report = await new ProgramChecker(http, new FixSourceRegistry()) { Language = CodeLanguage.Bash }.CheckAsync(launch);

        foreach (var note in report.Notes) output.WriteLine($"note: {note}");
        foreach (var finding in report.Findings)
        {
            output.WriteLine($"{Path.GetFileName(finding.File)}:{finding.Line}: {finding.Kind} {finding.Severity} {finding.RuleId}: {finding.Title} | {finding.Verified.Summary}");
            if (finding.Fix is { } fix) output.WriteLine($"  change line {fix.StartLine} to: {string.Join(" / ", fix.NewLines)}");
            if (finding.Error is { } error) output.WriteLine("  as Bash said it:\n    " + error.RawText.Replace("\n", "\n    "));
        }

        return report;
    }

    /// <summary>What a Bash before 4, macOS's own, cannot read or do, which these would be refused for.</summary>
    private bool NeedsBash4(string code)
    {
        if (!BashPrograms.IsBefore4 || !Bash4Only().IsMatch(code)) return false;
        output.WriteLine("Not run with this Bash: it is older than what this script uses.");
        return true;
    }

    [GeneratedRegex(@"\^\^|,,\}|\[-1\]|:-1\}|;;&|;&|\$\(case ")]
    private static partial Regex Bash4Only();

    /// <summary>Runs bash here with nothing typed, and gives back what it printed and what it said went wrong.</summary>
    private static async Task<(string Printed, string Said)> RunAsync(string bash, string arguments, string folder)
    {
        using var running = Process.Start(new ProcessStartInfo(bash, arguments)
            { WorkingDirectory = folder, UseShellExecute = false, RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true })!;
        running.StandardInput.Close();
        var printed = running.StandardOutput.ReadToEndAsync();
        var said = await running.StandardError.ReadToEndAsync();
        await running.WaitForExitAsync();
        return ((await printed).Trim().ReplaceLineEndings("\n"), said.Trim().ReplaceLineEndings("\n"));
    }

    private async Task<(string Printed, string Said)> RunScriptAsync(string bash, string folder, string code) =>
        await RunAsync(bash, "main.sh", Path.GetDirectoryName(Write(Path.Combine(folder, "main.sh"), code))!);

    private static string Changed(string code, LocalFix fix)
    {
        var lines = code.TrimEnd('\n').Split('\n').ToList();
        lines.RemoveRange(fix.StartLine - 1, fix.RemoveCount);
        lines.InsertRange(fix.StartLine - 1, fix.NewLines);
        return string.Join("\n", lines) + "\n";
    }

    [Theory]
    [InlineData("for (i = 0; i < 3; i++) {\n  echo \"$i\"\n}\n", "bash-braces-for-blocks", 1, 1, "0\n1\n2")]
    [InlineData("mark=70\nif (mark > 50) {\n  echo \"passed\"\n}\n", "bash-braces-for-blocks", 2, 2, "passed")]
    [InlineData("mark=40\nif (( mark > 50 )) {\n  echo \"passed\"\n} else {\n  echo \"failed\"\n}\n", "bash-braces-for-blocks", 2, 2, "failed")]
    [InlineData("n=0\nwhile (( n < 3 )) {\n  echo \"$n\"\n  (( n++ ))\n}\n", "bash-braces-for-blocks", 2, 2, "0\n1\n2")]
    [InlineData("add() {\n  echo $(( $1 + $2 ))\n}\nadd(2, 3)\n", "bash-call-with-brackets", 4, 4, "5")]
    [InlineData("add() {\n  echo $(( $1 + $2 ))\n}\ntotal=$(add(2, 3))\necho \"$total\"\n", "bash-call-with-brackets", 4, 4, "5")]
    [InlineData("def greet() {\n  echo \"hello\"\n}\ngreet\n", "bash-function-parameters", 1, 1, "hello")]
    [InlineData("for n in 1 2 3\n  echo \"$n\"\ndone\n", "bash-missing-then-or-do", 2, 1, "1\n2\n3")]
    [InlineData("for n in 1 2; do;\n  echo \"$n\"\ndone\n", "bash-mark-after-opening", 1, 1, "1\n2")]
    [InlineData("n=0\nwhile [ \"$n\" -lt 3 ]\n  echo \"$n\"\n  n=$(( n + 1 ))\ndone\n", "bash-missing-then-or-do", 5, 2, "0\n1\n2")]
    [InlineData("total=$(( 5 + 3 )\necho \"$total\"\n", "bash-never-closed", 1, 1, "8")]
    [InlineData("mark=70\nif [[ $mark -gt 50 ]; then\n  echo \"passed\"\nfi\n", "bash-double-bracket-closed", 2, 2, "passed")]
    [InlineData("mark=70\nif [ \"$mark\" -ge 80 ]; then\n  echo \"A\"\nelif [ \"$mark\" -ge 60 ]\n  echo \"B\"\nfi\n", "bash-missing-then-or-do", 6, 4, "B")]
    [InlineData("mark=70\nif [ \"$mark\" -ge 80 ]; then\n  echo \"A\"\nelse if [ \"$mark\" -ge 60 ]; then\n  echo \"B\"\nfi\n", "bash-elif", 2, 4, "B")]
    [InlineData("greet() {\n}\ngreet\n", "bash-empty-block", 2, 2, "")]
    [InlineData("if true; then\n  # nothing yet\nfi\necho \"after\"\n", "bash-empty-block", 3, 3, "after")]
    [InlineData("func add(a, b) {\n  echo $(( a + b ))\n}\nadd 2 3\n", "bash-function-parameters", 1, 1, "5")]
    [InlineData("mark=70\nif[ \"$mark\" -gt 50 ]; then\n  echo \"passed\"\nfi\n", "bash-space-after-if", 2, 2, "passed")]
    [InlineData("marks = (70 80 90)\necho \"${marks[1]}\"\n", "bash-list-with-spaces", 1, 1, "80")]
    [InlineData("greet() {\n  echo \"hello\"\n\ngreet\n", "bash-missing-end", 1, 3, "hello")]
    [InlineData("for n in 1 2 3; do\n  echo \"$n\"\n\necho \"after\"\n", "bash-missing-end", 1, 3, "1\n2\n3\nafter")]
    [InlineData("answer=yes\ncase $answer in\n  yes) echo \"going on\" ;;\n  *) echo \"stopping\" ;;\n", "bash-missing-end", 2, 5, "going on")]
    [InlineData("mark=70\nif [ \"$mark\" -gt 50 ]; then\n  echo \"passed\"\necho \"done\"\n", "bash-missing-end", 2, 4, "passed\ndone")]
    [InlineData("answer=yes\ncase $answer in\n  yes) echo \"going on\"\n  *) echo \"stopping\" ;;\nesac\n", "bash-choice-not-ended", 4, 3, "going on")]
    [InlineData("add(a, b) {\n  echo $(( a + b ))\n}\nadd 2 3\n", "bash-function-parameters", 1, 1, "5")]
    [InlineData("name=\"Ada\necho \"Hello $name\"\necho \"done\"\n", "bash-never-closed", 3, 1, "Hello Ada\ndone")]
    [InlineData("mark=70\nif [ \"$mark\" -gt 50 ]\n  echo \"passed\"\nfi\n", "bash-missing-then-or-do", 4, 2, "passed")]
    public Task WhatBashCannotReadIsFoundBeforeItRunsAndItsChangeReadsAndRuns(string code, string rule, int line, int changedLine, string fixedPrints) =>
        FoundWithItsChange(code, rule, FindingKind.Syntax, line, changedLine, fixedPrints);

    [Theory]
    [InlineData("mark=70\nif [ \"$mark\" -gt 50 && \"$mark\" -lt 80 ]; then\n  echo \"between\"\nfi\n", "bash-test-never-closed", 2, 2, "between")]
    [InlineData("month=08\nnext=$(( month + 1 ))\necho \"$next\"\n", "bash-number-in-base-eight", 2, 2, "9")]
    [InlineData("mark=70\nif [\"$mark\" -gt 50 ]; then\n  echo \"passed\"\nfi\n", "bash-space-after-bracket", 2, 2, "passed")]
    [InlineData("if [ grep -q \"root\" /dev/null ]; then\n  echo \"found\"\nfi\necho \"after\"\n", "bash-command-in-brackets", 1, 1, "after")]
    [InlineData("price=20\ntotal=$(( price * 1.5 ))\necho \"$total\"\n", "bash-decimal-with-awk", 2, 2, "30")]
    [InlineData("price=2.50\ntotal=$(( price * 3 ))\necho \"$total\"\n", "bash-decimal-with-awk", 2, 2, "7.5")]
    [InlineData("total=150\ncount=0\naverage=$(( total / count ))\necho \"average: $average\"\n", "bash-division-guard", 3, 3, "average: 0")]
    [InlineData("number=7\ndivisor=0\nif (( number % divisor == 0 )); then\n  echo \"divides\"\nfi\n", "bash-division-guard", 3, 3, "")]
    [InlineData("count=0\n$((count++))\necho \"$count\"\n", "bash-dollar-double-brackets", 2, 2, "1")]
    [InlineData("mark=70\n$mark=80\necho \"$mark\"\n", "bash-dollar-before-assignment", 2, 2, "80")]
    [InlineData("typed=\"\"\nif [ \"$typed\" -gt 5 ]; then\n  echo \"more\"\nfi\necho \"after\"\n", "bash-integer-expected", 2, 2, "after")]
    [InlineData("greet\ngreet() {\n  echo \"hello\"\n}\n", "bash-function-made-later", 1, 1, "hello")]
    [InlineData("local count=1\necho \"$count\"\n", "bash-local-outside-function", 1, 1, "1")]
    [InlineData("name=\"Ada\"\necho \"${name.upper()}\"\n", "bash-other-languages-method", 2, 2, "ADA")]
    [InlineData("ehco \"hello\"\n", "bash-nearest-command", 1, 1, "hello")]
    [InlineData("greet() { echo \"hello\"; }\ngreat\n", "bash-nearest-command", 2, 2, "hello")]
    [InlineData("mark=70\nif [ mark -gt 50 ]; then\n  echo \"passed\"\nfi\n", "bash-integer-expected", 2, 2, "passed")]
    [InlineData("total= 5\necho \"$total\"\n", "bash-spaces-around-equals", 1, 1, "5")]
    [InlineData("total = 5\necho \"$total\"\n", "bash-spaces-around-equals", 1, 1, "5")]
    [InlineData("answer=yes\nif [ \"$answer\" -eq \"yes\" ]; then\n  echo \"going on\"\nfi\n", "bash-integer-expected", 2, 2, "going on")]
    [InlineData("set -u\ntotal=5\necho \"$totl\"\n", "bash-nearest-variable", 3, 3, "5")]
    [InlineData("name=\"Ada Lovelace\"\nif [ $name = \"Ada Lovelace\" ]; then\n  echo \"found\"\nfi\n", "bash-quote-the-value", 2, 2, "found")]
    public Task WhatACommandMetGetsItsChangeAndTheChangedScriptRunsClean(string code, string rule, int line, int changedLine, string fixedPrints) =>
        FoundWithItsChange(code, rule, FindingKind.Runtime, line, changedLine, fixedPrints);

    private async Task FoundWithItsChange(string code, string rule, FindingKind kind, int line, int changedLine, string fixedPrints)
    {
        if (Bash() is not { } bash) return;

        var report = await CheckAsync(Write(Path.Combine("checked", "main.sh"), code));

        var found = Assert.Single(report.Findings, finding => finding.RuleId == rule);
        // An old Bash says only that the script ended, and not where what was never closed began.
        var endedEarly = found.Error?.Message == "syntax error: unexpected end of file";
        Assert.Equal((kind, endedEarly ? code.Count(mark => mark == '\n') + 1 : line), (found.Kind, found.Line!.Value));
        Assert.Equal(changedLine, found.Fix?.StartLine);
        Assert.True(found.Verified.IsVerified, found.Verified.Summary);
        Assert.Equal((fixedPrints, ""), await RunScriptAsync(bash, "changed", Changed(code, found.Fix!)));
    }

    public static TheoryData<string> Read => BashShapes.Read;

    public static TheoryData<string> Refused => BashShapes.Refused;

    /// <summary>bash -n reads what Axiom's own reader is tested to read, and refuses what it is tested to refuse.</summary>
    [Theory]
    [MemberData(nameof(Read))]
    public async Task BashReadsWhatAxiomsReaderReads(string code)
    {
        if (Bash() is not { } bash || NeedsBash4(code)) return;

        Assert.Equal("", (await RunAsync(bash, "-n main.sh", Path.GetDirectoryName(Write(Path.Combine("read", "main.sh"), code + "\n"))!)).Said);
    }

    [Theory]
    [MemberData(nameof(Refused))]
    public async Task BashRefusesWhatAxiomsReaderRefuses(string code)
    {
        if (Bash() is not { } bash) return;

        Assert.NotEqual("", (await RunAsync(bash, "-n main.sh", Path.GetDirectoryName(Write(Path.Combine("refused", "main.sh"), code + "\n"))!)).Said);
    }

    public static TheoryData<string> Mistakes => BashMistake.Names;

    /// <summary>What each script printed, wrong as it is and right once changed, is what its row says it did.</summary>
    [Theory]
    [MemberData(nameof(Mistakes))]
    public async Task AMistakeBashSaysNothingOfPrintsTheRightAnswerOnceChanged(string about)
    {
        if (Bash() is not { } bash) return;

        var mistake = BashMistake.Named(about);
        var code = mistake.Code.ReplaceLineEndings("\n") + "\n";
        if (NeedsBash4(code)) return;
        Assert.Equal(mistake.Printed.Replace($"{about.Replace(' ', '-')}.sh", "main.sh"), OnOneLine(await RunScriptAsync(bash, "mistake", code)));
        if (mistake.ThenPrinted is null) return;

        var found = Assert.Single(LogicPatterns.Scan(SourceFile.Read(Path.Combine(_temp.Path, "mistake", "main.sh"))!));
        Assert.Equal(mistake.ThenPrinted, OnOneLine(await RunScriptAsync(bash, "changed", Changed(code, found.Fix!))));
    }

    private static string OnOneLine((string Printed, string Said) ran) =>
        string.Join(" / ", $"{ran.Printed}\n{ran.Said}".Replace("integer expression expected", "integer expected", StringComparison.Ordinal).Split('\n').Where(line => line.Length > 0));

    /// <summary>A script brought in with source is read with the one that was chosen, and what a command in it met is placed there.</summary>
    [Fact]
    public async Task WhatWentWrongInAScriptBroughtInIsPlacedThere()
    {
        if (Bash() is null) return;

        var stats = Write(Path.Combine("program", "stats.sh"), "average() {\n  local total=$1 count=$2\n  echo $(( total / count ))\n}\n");
        var main = Write(Path.Combine("program", "main.sh"), "source ./stats.sh\n\naverage 150 0\n");

        var report = await CheckAsync(main);

        var stopped = Assert.Single(report.Findings, finding => finding.Kind == FindingKind.Runtime);
        Assert.Equal((stats, 3), (stopped.File, stopped.Line!.Value));
        Assert.Equal("bash-division-guard", stopped.RuleId);
    }

    /// <summary>A check of its own - ${folder:?...} - is a script stopping itself, and is explained as that.</summary>
    [Fact]
    public async Task AScriptThatStopsAtItsOwnCheckIsSaidToHaveStoppedItself()
    {
        if (Bash() is null) return;

        var report = await CheckAsync(Write(Path.Combine("own", "main.sh"), "folder=$1\necho \"copying to ${folder:?give the folder to copy to}\"\necho \"done\"\n"));

        var stopped = Assert.Single(report.Findings, finding => finding.Kind == FindingKind.Runtime);
        Assert.Equal(2, stopped.Line);
        Assert.StartsWith("The script stopped itself here, on purpose.", stopped.Explanation);
        Assert.Null(stopped.Fix);
    }

    /// <summary>
    /// A folder's scripts are read by Bash and not run: what stops one starting is found with its change, what only a run would show
    /// is not, and nothing the script does is done.
    /// </summary>
    [Theory]
    [InlineData("touch made-by-the-script\nif [ -f made-by-the-script ]; then\n  echo \"made\"\n", 1)]
    [InlineData("touch made-by-the-script\nehco \"made\"\n", 0)]
    public async Task AFoldersScriptIsReadByBashAndNotRun(string code, int errors)
    {
        if (Bash() is null) return;

        var script = Write(Path.Combine("folder", "main.sh"), code);
        using var http = new FixFinderHttpClient();
        var checker = new ProgramChecker(http, new FixSourceRegistry()) { Language = CodeLanguage.Bash, NotesFirst = [ProjectScan.WhyReadAndNotRun], ReadByItsLanguage = true };

        var report = await checker.CheckCodeAsync(TargetFactory.FromFile(script));

        Assert.True(ProjectScan.IsReadAndNotRun(script));
        Assert.False(File.Exists(Path.Combine(_temp.Path, "folder", "made-by-the-script")));
        Assert.Contains(ProjectScan.WhyReadAndNotRun, report.Notes);
        var found = report.Findings.Where(finding => finding.Kind == FindingKind.Syntax).ToList();
        Assert.Equal(errors, found.Count);
        Assert.All(found, finding => Assert.Equal(("bash-missing-end", BashPrograms.IsBefore4 ? 4 : 2), (finding.RuleId, finding.Line!.Value)));
        Assert.All(found, finding => Assert.NotNull(finding.Fix));
        Assert.Equal(errors == 0 ? "No errors; it was not run" : "1 error stops it starting; it was not run", report.SyntaxSummary);
    }

    /// <summary>A script written for a shell that Bash is not is not run as if it were Bash, and the reason is said.</summary>
    [Theory]
    [InlineData("#!/usr/bin/env zsh\nprint -l one two\n", "zsh")]
    [InlineData("#!/usr/bin/fish\nset name Ada\n", "fish")]
    public void AScriptForAnotherShellIsNotRunAsBash(string code, string shell)
    {
        var launch = TargetFactory.FromFile(Write("other.sh", code));

        Assert.False(launch.Ok);
        Assert.Contains(shell, launch.Problem);
    }

    /// <summary>Every whole script a Bash guide shows reads with bash -n and runs with nothing from Bash but its output.</summary>
    [Fact]
    public async Task EveryExampleABashGuideShowsReadsAndRunsClean()
    {
        if (Bash() is not { } bash) return;

        var examples = BashGuides.All.Concat(BashPatternGuides.All).Concat(BashAnalysisGuides.All)
            .Select(entry => entry.Guide.Example).Where(example => example.Length > 0).Distinct().ToList();

        var wrong = new List<string>();
        foreach (var (example, number) in examples.Select((example, index) => (example, index + 1)))
        {
            if (NeedsBash4(example)) continue;

            var folder = Path.GetDirectoryName(Write(Path.Combine("examples", $"{number}", "main.sh"), example + "\n"))!;
            var read = await RunAsync(bash, "-n main.sh", folder);
            var ran = await RunAsync(bash, "main.sh", folder);
            if (read.Said.Length > 0 || ran.Said.Length > 0) wrong.Add($"example {number}:\n{example}\nBash said:\n{read.Said}\n{ran.Said}");
        }

        Assert.True(wrong.Count == 0, string.Join("\n\n", wrong));
        output.WriteLine($"{examples.Count} examples read and run.");
    }
}
