using FixFinder.Core;
using FixFinder.Core.Analysis.Checks;
using FixFinder.Core.Analysis.Dynamic;
using FixFinder.Core.Analysis.Frontends;
using FixFinder.Core.Analysis.Solver;
using FixFinder.Core.Checking;
using FixFinder.Core.Execution;

namespace FixFinder.Tests;

/// <summary>
/// What the analyses predicted of a PHP function, tried for real: the function is called with the witness's values from a copy of
/// its file that holds only what the call can come to run, and only a run that fails, or warns, as predicted on the predicted line
/// makes the finding certain. The words each certain finding carries are those PHP 8.4.29 was seen to give.
/// </summary>
public class PhpConfirmationTests : IDisposable
{
    private readonly TempFolder _temp = new();

    public void Dispose()
    {
        _temp.Dispose();
        GC.SuppressFinalize(this);
    }

    /// <summary>A file the program under test would make, were the code that makes it run.</summary>
    private string Trace => Path.Combine(_temp.Path, "trace.txt");

    private async Task<AnalysisFinding?> TriedAsync(string code, string checkId, Func<AnalysisFinding, AnalysisFinding>? changed = null)
    {
        if (TargetFactory.FindOnPath("php") is not { } php) return null;

        var path = Path.Combine(_temp.Path, "marks.php");
        await File.WriteAllTextAsync(path, "<?php\n" + code.ReplaceLineEndings("\n") + "\n");
        var program = await PhpFrontend.ReadAsync([path]);
        Assert.Empty(program.Problems);

        var found = Assert.Single(AbstractChecks.Run(program, new SourceText()), finding => finding.CheckId == checkId);
        return Assert.Single(await PhpConfirmation.ConfirmAsync([changed is null ? found : changed(found)], program, php, CancellationToken.None));
    }

    public static TheoryData<string, string, string> Certain => new()
    {
        { """
          function average(array $marks): float
          {
              return array_sum($marks) / count($marks);
          }
          echo average([40, 60]);
          """, "analysis-division-by-zero", "Running `average([])` stopped with DivisionByZeroError: Division by zero on line 4." },
        { """
          namespace Shop\Till;
          final class Report
          {
              public static function left(int $sweets, array $children, string $label = "left"): int
              {
                  return $sweets % count($children);
              }
          }
          """, "analysis-division-by-zero", "Running `Report::left(1, [])` stopped with DivisionByZeroError: Modulo by zero on line 7." },
        { """
          function best(array $marks): int
          {
              return max($marks);
          }
          """, "analysis-empty-collection",
          "Running `best([])` stopped with ValueError: max(): Argument #1 ($value) must contain at least one element on line 4." },
        { """
          class User { public string $name = "Ada"; }
          function named(?User $user): ?string
          {
              return $user->name;
          }
          """, "analysis-null-used", "Running `named(null)` gave the warning \"Attempt to read property \"name\" on null\" on line 5." },
        { """
          function total(?array $marks): int
          {
              $total = 0;
              foreach ($marks as $mark) {
                  $total += $mark;
              }
              return $total;
          }
          """, "analysis-null-used", "Running `total(null)` gave the warning \"foreach() argument must be of type array|object, null given\" on line 5." },
    };

    [Theory]
    [MemberData(nameof(Certain))]
    public async Task APredictedFailureIsRunAndBecomesCertain(string code, string checkId, string said)
    {
        if (await TriedAsync(code, checkId) is not { } finding) return;

        Assert.Equal(said, finding.Confirmation);
        Assert.Equal(Confidence.Certain, finding.Confidence);
    }

    [Fact]
    public async Task TheProgramsOwnLinesNeverRun()
    {
        var code = $$"""
            function share(int $total, array $people): float
            {
                return $total / count($people);
            }
            file_put_contents('{{Trace}}', "the program ran");
            echo share(12, ["Ada", "Sam"]);
            """;
        if (await TriedAsync(code, "analysis-division-by-zero") is not { } division) return;

        Assert.Equal(Confidence.Certain, division.Confidence);
        Assert.False(File.Exists(Trace));
    }

    [Fact]
    public async Task ACallThatDoesNotFailIsHeldAgainstTheFinding()
    {
        const string code = "function share(array $people): float\n{\n    return 6 / count($people);\n}";
        static AnalysisFinding WithTwoPeople(AnalysisFinding finding) => finding with
        {
            WitnessValues = [.. finding.WitnessValues!.Select(value => value with { Value = Rational.FromDouble(2) })],
        };
        if (await TriedAsync(code, "analysis-division-by-zero", WithTwoPeople) is not { } division) return;

        Assert.Equal(Confidence.Possible, division.Confidence);
        Assert.Equal("Running `share([1, 1])`, with every value it was worked out to fail with, went to its end with no error or warning.", division.Contested);
    }

    /// <summary>What a function's file holds, and whether all that the function can come to run only works out values.</summary>
    public static TheoryData<string, bool> Reaches => new()
    {
        { "function tried() { return strtoupper('a') . count([1]); }", true },
        { "function tried() { touch('a'); }", false },
        { "function tried() { \\touch('a'); }", false },
        { "function tried() { `echo a`; }", false },
        { "function tried() { eval('1;'); }", false },
        { "function tried() { include 'a.php'; }", false },
        { "function tried() { $how = 'touch'; $how('a'); }", false },
        { "function tried() { array_map('touch', ['a']); }", false },
        { "function tried() { return array_map(fn ($a) => $a * 2, [1]); }", true },
        { "function tried() { return array_map(fn ($a) => touch($a), ['a']); }", false },
        { "function tried() { usort($rows, 'helped'); }\nfunction helped($a, $b) { touch('a'); return 0; }", false },
        { "function tried() { helped(); }\nfunction helped() { touch('a'); }", false },
        { "function tried() { helped(); }\nfunction helped() { return 1; }", true },
        { "function other() { touch('a'); }\nfunction tried() { return 1; }", true },
        { "function tried() { global $total; return $total; }", false },
        { "function tried() { return $_GET['a']; }", false },
        { "class Kept { public function __destruct() { touch('a'); } }\nfunction tried() { $kept = new Kept(); }", false },
        { "class Kept { public function __toString(): string { touch('a'); return ''; } }\nfunction tried() { return 'a' . new Kept(); }", false },
        { "class Kept { public function size() { return 1; } }\nfunction tried() { return (new Kept())->size(); }", true },
        { "function tried() { return new DateTime(); }", true },
        { "function tried() { return new SplFileObject('a', 'w'); }", false },
        { "function tried() { sleep(5); }", false },

        // Only the copy ends.
        { "function tried() { exit; }", true },
    };

    [Theory]
    [MemberData(nameof(Reaches))]
    public void OnlyAFunctionThatWorksOutValuesIsCalled(string code, bool called)
    {
        var reach = PhpReach.Of("a.php", "<?php\n" + code + "\n");
        Assert.NotNull(reach);
        var target = reach.Called("tried");
        Assert.NotNull(target);
        Assert.Equal(called, reach.OnlyWhatRuns(target) is not null);
    }

    /// <summary>The copy holds what the call can come to run, on the lines it is on, and nothing else of the file.</summary>
    [Fact]
    public void TheCopyHoldsOnlyWhatTheCallRuns()
    {
        var reach = PhpReach.Of("a.php", "<?php\necho 'first';\nfunction other() { touch('a'); }\nfunction tried() { return helped(); }\nfunction helped() { return 1; }\ntried();\n")!;

        var copy = reach.OnlyWhatRuns(reach.Called("tried")!)!.Split('\n');
        Assert.Equal(["function tried() { return helped(); }", "function helped() { return 1; }"], copy.Where(line => line.Contains("function", StringComparison.Ordinal)).Select(line => line.Trim()));
        Assert.Contains("function tried", copy[3], StringComparison.Ordinal);
        Assert.DoesNotContain(copy, line => line.Contains("echo", StringComparison.Ordinal) || line.Contains("touch", StringComparison.Ordinal));
    }
}
