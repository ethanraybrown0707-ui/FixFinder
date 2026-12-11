using FixFinder.Core;
using FixFinder.Core.Checking;
using FixFinder.Core.Execution;
using FixFinder.Core.Http;
using FixFinder.Core.Reporting;
using FixFinder.Core.Sources;
using Xunit.Abstractions;

namespace FixFinder.Tests;

/// <summary>
/// Why the line a Scala program stopped on ran, for the program every language is given: describe(21, readings) passes over
/// an if and an else if, both false as temperature is 21, into the else, where a while reads one item past the end of an
/// array. Each decision is shown with what its condition read, printed by a copy of the program. Kept apart from
/// BraceBranchesLiveTests so the job with Scala CLI installed runs it. The row is what Axiom showed on this computer when it
/// was written; a computer without Scala CLI passes it over.
/// </summary>
public class ScalaBranchesLiveTests(ITestOutputHelper output) : IDisposable
{
    private readonly TempFolder _temp = new();

    public void Dispose()
    {
        _temp.Dispose();
        GC.SuppressFinalize(this);
    }

    [Fact]
    public async Task EachDecisionIsShownWithWhatItsConditionRead()
    {
        const string code = "object Weather {\n  def describe(temperature: Int, readings: Array[Int]): Int = {\n    if (temperature < 0) {\n      return readings(0)\n    } else if (temperature < 15) {\n      return readings(1)\n    } else {\n      var index = 0\n      var total = 0\n      while (index <= readings.length) {\n        total += readings(index)\n        index += 1\n      }\n      total\n    }\n  }\n\n  def main(args: Array[String]): Unit = {\n    println(describe(21, Array(3, 4, 5)))\n  }\n}\n";
        var program = Path.Combine(_temp.Path, "Weather.scala");
        File.WriteAllText(program, code);

        var launch = TargetFactory.FromFile(program, LiveAllowance.For(program, TimeSpan.FromMinutes(3)));
        if (!launch.Ok)
        {
            output.WriteLine($"Not run on this computer: {launch.Problem}");
            return;
        }

        using var http = new FixFinderHttpClient();
        var report = await new ProgramChecker(http, new FixSourceRegistry()).CheckAsync(launch);
        var stopped = report.Findings.SingleOrDefault(finding => finding.Branches.Count > 0);
        Assert.True(stopped is not null, $"no decisions among {string.Join(", ", report.Findings.Select(finding => finding.RuleId))}");

        var shown = FindingLayout.WhyThisLineRan(stopped!);
        foreach (var decision in shown) output.WriteLine(decision);
        Assert.Equal(11, stopped!.Line);
        Assert.Equal("`if (temperature < 0)` on line 3 was false - `temperature` was `21`\n`else if (temperature < 15)` on line 5 was false - `temperature` was `21`\n`else` on line 7 ran, as the conditions above it were false\n`while (index <= readings.length)` on line 10 was true - `index` was `3`, `readings` was `Array(3, 4, 5)`".Split('\n'), shown);
        Assert.Equal(code, File.ReadAllText(program));
    }
}
