using FixFinder.Core.Analysis.Checks;
using FixFinder.Core.Analysis.Frontends;

namespace FixFinder.Tests;

/// <summary>
/// A guard against an empty list holds across a call to one of the program's own functions that only looks at the list,
/// and is lost across one that can change it. And what was worked out about a list's length while a test inside one line
/// was decided is what the rest of the line uses, so no witness gives a list a length below 0.
/// </summary>
public class GuardsKeptAcrossCallsTests : IDisposable
{
    private const string Division = "analysis-division-by-zero";

    private const string TotalByLoop = "def total(prices):\n    result = 0\n    for price in prices:\n        result += price\n    return result\n\n\n";

    private readonly TempFolder _temp = new();

    public void Dispose()
    {
        _temp.Dispose();
        GC.SuppressFinalize(this);
    }

    private async Task<IReadOnlyList<AnalysisFinding>?> Analyse(string code)
    {
        if (PythonFrontend.FindInterpreter() is not { } python) return null;

        var path = Path.Combine(_temp.Path, "app.py");
        await File.WriteAllTextAsync(path, code.ReplaceLineEndings("\n"));
        var program = await PythonFrontend.ReadAsync([path], python);
        Assert.Empty(program.Problems);
        return AbstractChecks.Run(program, new SourceText());
    }

    private static string Said(IEnumerable<AnalysisFinding> findings) =>
        string.Join("; ", findings.Select(finding => $"{finding.CheckId} line {finding.Span.Line}: {finding.Message}"));

    [Theory]
    [InlineData("an if guard, then a helper that adds the list up",
        TotalByLoop + "def average(prices):\n    if len(prices) == 0:\n        return 0\n    return total(prices) / len(prices)\n\n\nprint(average([]))\n")]
    [InlineData("a guard written as a conditional, around a helper that adds the list up",
        TotalByLoop + "def average(prices):\n    return (total(prices) / len(prices) if len(prices) != 0 else 0)\n\n\nprint(average([]))\n")]
    [InlineData("a truth guard, then a helper that adds the list up",
        TotalByLoop + "def average(prices):\n    if not prices:\n        return 0\n    return total(prices) / len(prices)\n\n\nprint(average([]))\n")]
    [InlineData("a guard written as a conditional, around a helper that reads the first item",
        "def first(prices):\n    return prices[0]\n\n\ndef average(prices):\n    return (first(prices) / len(prices) if len(prices) != 0 else 0)\n\n\nprint(average([4]))\n")]
    [InlineData("a guard written as a conditional, measured for the first time in its test",
        "import random\n\n\ndef average(prices):\n    return (sum(prices) / len(prices) if len(prices) != 0 else 0) + random.choice(prices)\n\n\nprint(average([4]))\n")]
    [InlineData("a helper that only calls another helper that changes nothing",
        "def add(left, right):\n    return left + right\n\n\ndef total(prices):\n    result = 0\n    for price in prices:\n        result = add(result, price)\n    return result\n\n\n" +
        "def average(prices):\n    if len(prices) == 0:\n        return 0\n    return total(prices) / len(prices)\n\n\nprint(average([4]))\n")]
    [InlineData("a helper that calls itself",
        "def total(prices, at=0):\n    return 0 if at >= len(prices) else prices[at] + total(prices, at + 1)\n\n\n" +
        "def average(prices):\n    if len(prices) == 0:\n        return 0\n    return total(prices) / len(prices)\n\n\nprint(average([4]))\n")]
    [InlineData("a helper that keeps the first three",
        "def keep_three(prices):\n    del prices[3:]\n\n\ndef average(prices):\n    if len(prices) == 0:\n        return 0\n    keep_three(prices)\n    return 10 / len(prices)\n\n\nprint(average([4]))\n")]
    [InlineData("a helper that stops taking items out while there are still some",
        "def trim(prices):\n    while len(prices) > 3:\n        prices.pop()\n\n\ndef average(prices):\n    if len(prices) == 0:\n        return 0\n    trim(prices)\n    return 10 / len(prices)\n\n\nprint(average([4]))\n")]
    public async Task AGuardHoldsAcrossAHelperThatOnlyLooks(string shape, string code)
    {
        if (await Analyse(code) is not { } findings) return;

        var divisions = findings.Where(finding => finding.CheckId == Division).ToList();
        Assert.True(divisions.Count == 0, $"{shape}: {Said(divisions)}");
    }

    [Theory]
    [InlineData("a helper that empties the list",
        "def drain(prices):\n    prices.clear()\n    return 0\n\n\ndef average(prices):\n    if len(prices) == 0:\n        return 0\n    drain(prices)\n    return 10 / len(prices)\n\n\nprint(average([4]))\n")]
    [InlineData("a helper that keeps the list in another, which is emptied after",
        "def keep(prices, store):\n    store.append(prices)\n    return 0\n\n\ndef average(prices):\n    if len(prices) == 0:\n        return 0\n    saved = []\n    keep(prices, saved)\n    saved[0].clear()\n    return 10 / len(prices)\n\n\nprint(average([4]))\n")]
    [InlineData("a helper that deletes the first item",
        "def drop_first(prices):\n    del prices[0]\n\n\ndef average(prices):\n    if len(prices) == 0:\n        return 0\n    drop_first(prices)\n    return 10 / len(prices)\n\n\nprint(average([4]))\n")]
    [InlineData("a helper that deletes the whole of it by its places",
        "def drop_all(prices):\n    del prices[0:]\n\n\ndef average(prices):\n    if not prices:\n        return 0\n    drop_all(prices)\n    return 10 / len(prices)\n\n\nprint(average([4]))\n")]
    [InlineData("a helper that hands the list to another that takes an item out",
        "def drop(items):\n    items.pop()\n\n\ndef tidy(prices):\n    drop(prices)\n\n\ndef average(prices):\n    if len(prices) == 0:\n        return 0\n    tidy(prices)\n    return 10 / len(prices)\n\n\nprint(average([4]))\n")]
    [InlineData("a helper that hands the list back, emptied through what it gave back",
        "def same(prices):\n    return prices\n\n\ndef average(prices):\n    if len(prices) == 0:\n        return 0\n    alias = same(prices)\n    alias.clear()\n    return 10 / len(prices)\n\n\nprint(average([4]))\n")]
    [InlineData("a helper that empties the module's list, which is the one handed in",
        "basket = [4]\n\n\ndef drain(_):\n    basket.clear()\n    return 0\n\n\ndef average(prices):\n    if len(prices) == 0:\n        return 0\n    drain(prices)\n    return 10 / len(prices)\n\n\nprint(average(basket))\n")]
    public async Task AGuardIsLostAcrossAHelperThatCanChangeTheList(string shape, string code)
    {
        if (await Analyse(code) is not { } findings) return;

        Assert.True(findings.Any(finding => finding.CheckId == Division), $"{shape}: the division by a length the helper can change was not found; found: {Said(findings)}");
    }

    [Fact]
    public async Task AWitnessNeverGivesAListALengthBelowZero()
    {
        const string code = "def spread(prices):\n    return (10 / (len(prices) - 1) if len(prices) != 0 else 0)\n\n\nprint(spread([4, 5]))\n";
        if (await Analyse(code) is not { } findings) return;

        var division = Assert.Single(findings, finding => finding.CheckId == Division);
        Assert.Contains("`prices` has 1 item", division.Message.Replace('\'', '`'));
        Assert.DoesNotContain("-1", division.Message);
    }
}
