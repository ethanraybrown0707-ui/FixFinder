using FixFinder.Core;
using FixFinder.Core.Checking;
using FixFinder.Core.Execution;
using FixFinder.Core.Http;
using FixFinder.Core.Reporting;
using FixFinder.Core.Sources;
using Xunit.Abstractions;

namespace FixFinder.Tests;

/// <summary>
/// Why the line a PowerShell script printed its error on ran, beyond the program every language is given: ifs at the
/// script's top level, whose lines end with no semicolon, and a while - each shown with what its condition read, from a
/// copy that a trap stops at its first error. A script that writes if or else with a capital is not read, as PowerShell
/// takes If for if and the lines that read decisions look for if. In a function, the copy prints that it was called after
/// its param(...), which has to come first. Each row is what Axiom showed for the script on this
/// computer when these were written; a computer without Windows PowerShell passes them over.
/// </summary>
public class PowerShellBranchesLiveTests(ITestOutputHelper output) : IDisposable
{
    private readonly TempFolder _temp = new();

    public void Dispose()
    {
        _temp.Dispose();
        GC.SuppressFinalize(this);
    }

    /// <summary>The file, the script, the line it printed its error on, and Why this line ran, a decision to a line as the report shows it.</summary>
    public static IEnumerable<object[]> Programs =>
    [
        new object[] { "nested.ps1", "$marks = @{ Ada = 72; Alan = 45 }\n$name = \"Grace\"\n$limit = 50\nif ($name -ne \"\") {\n    $mark = $marks[$name]\n    if ($limit -gt 0) {\n        Write-Output $mark.ToString()\n    }\n}\n", 7,
            "`if ($name -ne \"\")` on line 4 was true - `$name` was `\"Grace\"`\n`if ($limit -gt 0)` on line 6 was true - `$limit` was `50`" },
        new object[] { "queue.ps1", "$queue = [System.Collections.ArrayList]@(\"a\", $null)\n$index = 0\nwhile ($index -lt $queue.Count) {\n    $item = $queue[$index]\n    Write-Output $item.ToUpper()\n    $index++\n}\n", 5,
            "`while ($index -lt $queue.Count)` on line 3 was true - `$index` was `1`, `$queue` was `[\"a\",null]`" },
        new object[] { "param_first.ps1", "function Show-Age {\n    param($Member)\n    if ($Member.Age -gt 0) {\n        Write-Output $Member.Name.ToUpper()\n    }\n}\n\nShow-Age @{ Age = 30 }\n", 4,
            "`if ($Member.Age -gt 0)` on line 3 was true - `$Member` was `{\"Age\":30}`" },
    ];

    [Theory]
    [MemberData(nameof(Programs))]
    public async Task EachDecisionIsShownWithWhatItsConditionRead(string fileName, string code, int errorLine, string why)
    {
        if (await CheckAsync(fileName, code) is not { } report) return;

        var printed = report.Findings.SingleOrDefault(finding => finding.Branches.Count > 0);
        Assert.True(printed is not null, $"no decisions among {string.Join(", ", report.Findings.Select(finding => finding.RuleId))}");

        var shown = FindingLayout.WhyThisLineRan(printed!);
        foreach (var decision in shown) output.WriteLine(decision);
        Assert.Equal(errorLine, printed!.Line);
        Assert.True(printed.CarriedOn);
        Assert.Equal(why.Split('\n'), shown);
    }

    [Fact]
    public async Task AScriptWritingIfWithACapitalHasNoDecisionsShown()
    {
        if (await CheckAsync("capital.ps1", "$name = \"Grace\"\n$found = $null\nIf ($name -ne \"\") {\n    Write-Output $found.ToUpper()\n}\n") is not { } report) return;

        var printed = Assert.Single(report.Findings, finding => finding.Error?.ErrorCode == "InvokeMethodOnNull");
        Assert.Equal(4, printed.Line);
        Assert.Empty(printed.Branches);
    }

    private async Task<CheckReport?> CheckAsync(string fileName, string code)
    {
        var program = Path.Combine(_temp.Path, fileName);
        File.WriteAllText(program, code);

        var launch = TargetFactory.FromFile(program, LiveAllowance.For(program, TimeSpan.FromMinutes(2)));
        if (!launch.Ok)
        {
            output.WriteLine($"Not run on this computer: {launch.Problem}");
            return null;
        }

        using var http = new FixFinderHttpClient();
        var report = await new ProgramChecker(http, new FixSourceRegistry()).CheckAsync(launch);
        Assert.Equal(code, File.ReadAllText(program));
        return report;
    }
}
