using FixFinder.Core.Analysis.Checks;
using FixFinder.Core.Analysis.Dynamic;
using FixFinder.Core.Analysis.Frontends;
using FixFinder.Core.Analysis.Ir;
using FixFinder.Core.Analysis.Solver;
using FixFinder.Core.Analysis.Symbolic;
using FixFinder.Core.Checking;
using FixFinder.Core.LocalFixes;

namespace FixFinder.Tests;

/// <summary>What the analyses predict of a PowerShell function, tried by calling it - and what is never called.</summary>
public sealed class PowerShellConfirmationTests : IDisposable
{
    private const string Mean = """
        function Get-Mean([int[]]$Marks) {
            $sum = 0
            foreach ($mark in $Marks) { $sum += $mark }
            return $sum / $Marks.Count
        }
        """;

    private readonly string _folder = Directory.CreateTempSubdirectory("fixfinder-powershell-tried").FullName;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private string Script => Path.Combine(_folder, "script.ps1");

    /// <summary>A file the script under test would make, were the code that makes it run.</summary>
    private string Trace => Path.Combine(_folder, "trace.txt");

    private async Task<(IReadOnlyList<AnalysisFinding> Findings, IrProgram Program, string PowerShell)?> FoundInAsync(string code)
    {
        if (PowerShellFrontend.FindPowerShell() is not { } powerShell) return null;
        await File.WriteAllTextAsync(Script, code.Replace("TRACE", Trace));
        var program = await PowerShellFrontend.ReadAsync([Script], powerShell);
        Assert.Empty(program.Problems);
        return (AbstractChecks.Run(program, new SourceText()), program, powerShell);
    }

    private async Task<AnalysisFinding?> TriedAsync(string code, string checkId, Func<AnalysisFinding, AnalysisFinding>? changed = null)
    {
        if (await FoundInAsync(code) is not var (findings, program, powerShell)) return null;
        var found = Assert.Single(findings, finding => finding.CheckId == checkId);
        return Assert.Single(await PowerShellConfirmation.ConfirmAsync([changed is null ? found : changed(found)], program, powerShell, CancellationToken.None));
    }

    [Fact]
    public async Task ADivisionByAnEmptyListsCountIsRunAndBecomesCertain()
    {
        if (await TriedAsync(Mean, "analysis-division-by-zero") is not { } division) return;
        Assert.Equal(Confidence.Certain, division.Confidence);
        Assert.Equal("Running `Get-Mean -Marks @()` gave the error \"Attempted to divide by zero.\" on line 4.", division.Confirmation);
    }

    [Fact]
    public async Task ACallOnNothingIsRunWithNothingAndBecomesCertain()
    {
        const string code = """
            function Get-Label($Person) {
                if ($null -eq $Person) { Write-Host 'nobody there' }
                return $Person.ToString()
            }
            """;
        if (await TriedAsync(code, "analysis-null-used") is not { } nothing) return;
        Assert.Equal(Confidence.Certain, nothing.Confidence);
        Assert.Equal("Running `Get-Label -Person $null` gave the error \"You cannot call a method on a null-valued expression.\" on line 3.", nothing.Confirmation);
    }

    [Fact]
    public async Task TheScriptsOwnTopLevelCodeNeverRuns()
    {
        if (await TriedAsync("Set-Content -Path 'TRACE' -Value 'the script ran'\n" + Mean, "analysis-division-by-zero") is not { } division) return;
        Assert.Equal(Confidence.Certain, division.Confidence);
        Assert.Contains("on line 5.", division.Confirmation, StringComparison.Ordinal);
        Assert.False(File.Exists(Trace));
    }

    [Theory]
    [InlineData("Set-Content -Path 'TRACE' -Value $sum")]
    [InlineData("[IO.File]::WriteAllText('TRACE', 'made')")]
    [InlineData("'made' > 'TRACE'")]
    [InlineData("& ('Set-' + 'Content') 'TRACE' 'made'")]
    [InlineData("Save-Trace")]
    [InlineData("${TRACE} = 'made'")]
    [InlineData("(New-Object IO.StreamWriter 'TRACE').Dispose()")]
    [InlineData("$ExecutionContext.InvokeCommand.InvokeScript(\"Set-Content 'TRACE' 'made'\")")]
    public async Task AFunctionThatDoesMoreThanWorkOutValuesIsNeverCalled(string doing)
    {
        var code = $$"""
            function Save-Trace { Set-Content -Path 'TRACE' -Value 'made' }
            function Get-Mean([int[]]$Marks) {
                $sum = 0
                foreach ($mark in $Marks) { $sum += $mark }
                {{doing}}
                return $sum / $Marks.Count
            }
            """;
        if (await TriedAsync(code, "analysis-division-by-zero") is not { } division) return;
        Assert.Null(division.Confirmation);
        Assert.Null(division.Contested);
        Assert.False(File.Exists(Trace));
    }

    [Fact]
    public async Task ACallThatGivesNoErrorIsHeldAgainstTheFinding()
    {
        static AnalysisFinding WithTwoMarks(AnalysisFinding finding) => finding with { WitnessValues = [finding.WitnessValues![0] with { Value = Rational.FromDouble(2) }] };
        if (await TriedAsync(Mean, "analysis-division-by-zero", WithTwoMarks) is not { } division) return;
        Assert.Equal(Confidence.Possible, division.Confidence);
        Assert.Equal("Running `Get-Mean -Marks @(0, 0)`, with every value it was worked out to fail with, went to its end with no error.", division.Contested);
    }

    [Fact]
    public async Task AnErrorTheFunctionCatchesIsNeitherShownNorHeldAgainstTheFinding()
    {
        const string caught = "\nfunction Get-Share([int[]]$Marks) {\n    try { return 1 / $Marks.Count } catch { return 0 }\n}\n";
        if (await TriedAsync(Mean + caught, "analysis-division-by-zero", finding => finding with { Function = "Get-Share" }) is not { } division) return;
        Assert.Null(division.Confirmation);
        Assert.Null(division.Contested);
    }

    [Fact]
    public async Task TheSameCallIsMadeAgainWithAFix()
    {
        if (await FoundInAsync(Mean + "\nGet-Mean 1, 2\n") is not var (findings, program, powerShell)) return;
        var division = Assert.Single(findings, finding => finding.CheckId == "analysis-division-by-zero");

        var guarded = LocalFix.ReplaceLine("test", "c", "c", Script, 4, "    if ($Marks.Count -eq 0) { return 0 }; return $sum / $Marks.Count");
        var asItWas = LocalFix.ReplaceLine("test", "c", "c", Script, 4, "    return ($sum / $Marks.Count)");
        var outside = LocalFix.ReplaceLine("test", "c", "c", Script, 6, "Get-Mean 1, 2, 3");
        Task<CalledAgain?> Again(LocalFix fix) => PowerShellConfirmation.CallAgainAsync(division, program, [fix], powerShell, CancellationToken.None);

        Assert.Equal(new CalledAgain(RunAgainOutcome.RunsToItsEnd, "`Get-Mean -Marks @()` now gives no error"), await Again(guarded));
        Assert.Equal(new CalledAgain(RunAgainOutcome.StillFails, "`Get-Mean -Marks @()` still gives the error \"Attempted to divide by zero.\""), await Again(asItWas));
        Assert.Equal(RunAgainOutcome.NotRun, (await Again(outside))!.Outcome);
    }
}
