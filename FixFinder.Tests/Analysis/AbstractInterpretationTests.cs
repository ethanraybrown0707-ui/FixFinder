using FixFinder.Core.Analysis.Checks;
using FixFinder.Core.Analysis.Frontends;
using FixFinder.Core.Checking;

namespace FixFinder.Tests;

/// <summary>
/// Abstract interpretation of Python: each mistake is found on its line, and each shape of correct code that once
/// raised a false alarm in the standard library stays quiet.
/// </summary>
public class AbstractInterpretationTests : IDisposable
{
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

    private static int LineOf(string code, string marker) =>
        code.ReplaceLineEndings("\n").Split('\n').Select((text, i) => (text, i)).First(l => l.text.Contains(marker, StringComparison.Ordinal)).i + 1;

    [Theory]
    // Every call gives it a list with something in: the function still does not check, but this program never fails there.
    [InlineData(false, "def average(values):\n    return sum(values) / len(values)\n\n\nmarks = [70, 65, 58]\nprint(average(marks))\nprint(average([1, 2]))\n")]
    // What was typed may be nothing, so the list one call gives it may be empty.
    [InlineData(true, "def average(values):\n    return sum(values) / len(values)\n\n\nwords = input().split()\nprint(average([len(word) for word in words]))\n")]
    // It empties the one-item list it is given before it divides.
    [InlineData(true, "def average_without_top(values):\n    values.remove(max(values))\n    return sum(values) / len(values)\n\n\nprint(average_without_top([5]))\n")]
    // Handed to sorted to call, with lists that cannot be seen from here.
    [InlineData(true, "def average(values):\n    return sum(values) / len(values)\n\n\ngroups = [[1, 2], [3]]\nprint(average([4]))\nprint(sorted(groups, key=average))\n")]
    // Kept in a dictionary and called from there, where the call made through it cannot be followed.
    [InlineData(true, "def average(values):\n    return sum(values) / len(values)\n\n\noperations = {\"mean\": average}\nprint(average([4]))\nprint(operations[\"mean\"]([]))\n")]
    // Nothing in the program calls it, so what it will be given is not known.
    [InlineData(true, "def average(values):\n    return sum(values) / len(values)\n")]
    public async Task ADivisionByWhatAFunctionIsGivenIsAnErrorOnlyWhenACallCanMakeItZero(bool anError, string code)
    {
        if (await Analyse(code) is not { } findings) return;

        var division = Assert.Single(findings, f => f.CheckId == "analysis-division-by-zero");
        Assert.Equal(anError ? Severity.Error : Severity.Warning, division.Severity);
        Assert.Equal(!anError, division.Message.EndsWith("Every call this program makes to it gives it what keeps this from happening, so the program does not fail here", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("analysis-division-by-zero", "Possible", "def average(values):\n    total = 0\n    count = 0\n    for v in values:\n        total += v\n        count += 1\n    return total / count\n", "total / count")]
    [InlineData("analysis-division-by-zero", "Certain", "def f():\n    zero = 0\n    return 10 / zero\n", "10 / zero")]
    [InlineData("analysis-null-used", "Possible", "def label(score):\n    message = None\n    if score > 90:\n        message = 'top'\n    return message.upper()\n", "message.upper()")]
    [InlineData("analysis-null-used", "Possible", "import re\n\ndef first(text):\n    found = re.match('a', text)\n    return found.group(0)\n", "found.group")]
    [InlineData("analysis-null-used", "Certain", "def f():\n    value = None\n    return value.strip()\n", "value.strip()")]
    [InlineData("analysis-type-mismatch", "Certain", "def describe(age):\n    return 'Age: ' + 30\n", "'Age: ' + 30")]
    [InlineData("analysis-type-mismatch", "Certain", "def f():\n    for x in 5:\n        print(x)\n", "for x in 5")]
    [InlineData("analysis-never-true", "Likely", "def grade(mark):\n    if mark > 100 and mark < 0:\n        return 'impossible'\n    return 'ok'\n", "mark > 100")]
    [InlineData("analysis-always-true", "Likely", "def grade(mark):\n    if mark >= 50:\n        return 'pass'\n    elif mark < 50:\n        return 'fail'\n", "elif mark < 50")]
    [InlineData("analysis-index-out-of-range", "Certain", "def f():\n    points = [3, 5, 8]\n    return points[3]\n", "points[3]")]
    [InlineData("analysis-empty-collection", "Possible", "def take(flag):\n    items = []\n    if flag:\n        items.append(1)\n    return items.pop()\n", "items.pop()")]
    [InlineData("analysis-empty-collection", "Certain", "def f():\n    stack = []\n    return stack.pop()\n", "stack.pop()")]
    [InlineData("analysis-loop-never-runs", "Likely", "def f():\n    n = 0\n    while n > 0:\n        n -= 1\n    return n\n", "while n > 0")]
    [InlineData("analysis-assert-always-fails", "Certain", "def f():\n    n = 3\n    assert n > 5\n    return n\n", "assert n > 5")]
    [InlineData("analysis-not-a-number", "Certain", "def f():\n    return int('abc')\n", "int('abc')")]
    [InlineData("analysis-not-a-number", "Certain", "def f():\n    return int('1.5')\n", "int('1.5')")]
    public async Task EachMistakeIsFoundOnItsLine(string check, string confidence, string code, string marker)
    {
        if (await Analyse(code) is not { } findings) return;

        var finding = findings.SingleOrDefault(f => f.CheckId == check);
        Assert.True(finding is not null, $"{check} not found; found: {string.Join("; ", findings.Select(f => f.CheckId))}");
        Assert.Equal(LineOf(code, marker), finding!.Span.Line);
        Assert.Equal(Enum.Parse<Confidence>(confidence), finding.Confidence);
        Assert.StartsWith(AbstractChecks.FoundBy, finding.FoundBy);
    }

    [Theory]
    [InlineData("a guard on the collection", "def average(values):\n    if not values:\n        return 0\n    return sum(values) / len(values)\n")]
    [InlineData("a guard on a collection a generator walks", "def average(values):\n    if not values:\n        return 0\n    return sum(value for value in values) / len(values)\n")]
    [InlineData("infinity written as text", "def f():\n    return float('inf'), float('-Infinity'), float('nan')\n")]
    [InlineData("numbers written with spaces and underscores", "def f():\n    return int(' 1_000 ') + float('1_000.5')\n")]
    [InlineData("a guard on a collection a comprehension walks", "def average(values):\n    if not values:\n        return 0\n    return sum([value * 2 for value in values]) / len(values)\n")]
    [InlineData("a guard on the count", "def f(total, count):\n    if count > 0:\n        return total / count\n    return 0\n")]
    [InlineData("a strict guard on a decimal", "def f(alpha):\n    if alpha <= 0.0:\n        raise ValueError('alpha')\n    return 1.0 / alpha\n")]
    [InlineData("a list changed through its bound method", "def f(items):\n    parts = []\n    add = parts.append\n    for item in items:\n        add(item)\n    if len(parts) == 2:\n        return parts\n    return None\n")]
    [InlineData("a variable changed by a nested function", "def f(items):\n    found = False\n    def mark():\n        nonlocal found\n        found = True\n    mark()\n    if found:\n        return 1\n    return 0\n")]
    [InlineData("a default taken with or", "def capwords(s, sep=None):\n    return (sep or ' ').join(s.split(sep))\n")]
    [InlineData("a global set up by a call", "_db = None\n\ndef init():\n    global _db\n    _db = object()\n\ndef guess(url):\n    if _db is None:\n        init()\n    return _db.guess(url)\n")]
    [InlineData("an equality test on something unknown", "def f(maxsize):\n    if maxsize == 0:\n        return 0\n    elif maxsize is None:\n        return 1\n    return 2\n")]
    [InlineData("an object's own truth value", "class Amount:\n    def is_zero(self):\n        if not self:\n            return True\n        return False\n")]
    [InlineData("a check repeated inside a lock", "import threading\n_lock = threading.Lock()\n_order = None\n\ndef f():\n    global _order\n    if _order is None:\n        with _lock:\n            if _order is None:\n                _order = []\n    return _order\n")]
    [InlineData("a run-time check of a type hint", "def set_flags(flags: str):\n    if not isinstance(flags, str):\n        raise TypeError('flags')\n    return flags\n")]
    [InlineData("an attribute every object has", "def f():\n    return None.__class__\n")]
    [InlineData("the last item of a list of unknown length", "def last(items):\n    return items[-1]\n")]
    [InlineData("a pop from a list the function is given", "def take(items):\n    return items.pop()\n")]
    [InlineData("a pop the list's items guard", "def take(flag):\n    items = []\n    if flag:\n        items.append(1)\n    if items:\n        return items.pop()\n    return None\n")]
    [InlineData("a pop after an append on every way", "def take(flag):\n    items = []\n    if flag:\n        items.append(1)\n    else:\n        items.append(2)\n    return items.pop()\n")]
    [InlineData("a switch set once", "def f():\n    debug = False\n    if debug:\n        print('debugging')\n    return 1\n")]
    // What the second loop sets is carried round it: best < 0 was said always true when the first loop's way out was not
    // looked at again, so the second loop was gone round once.
    [InlineData("a search after a loop that fills a list", "def largest():\n    seen = []\n    i = 0\n    while i < 4:\n        seen.append(i)\n        i += 1\n    best = -1\n    i = 0\n    while i < 4:\n        if best < 0 or seen[i] > best:\n            best = seen[i]\n        i += 1\n    return best\n")]
    public async Task CorrectCodeIsLeftAlone(string shape, string code)
    {
        if (await Analyse(code) is not { } findings) return;

        Assert.True(findings.Count == 0, $"{shape}: {string.Join("; ", findings.Select(f => $"{f.CheckId} line {f.Span.Line}: {f.Message}"))}");
    }

    /// <summary>
    /// if not marks: is tested as marks, with its two ways swapped - and is said as written, of the code written under it: with
    /// marks empty, not marks is always true; with marks holding an item, the code under it never runs.
    /// </summary>
    [Theory]
    [InlineData("def f():\n    marks = []\n    if not marks:\n        return 0\n    return 1\n", "analysis-always-true", "`not marks` is always true here, so checking it changes nothing")]
    [InlineData("def f():\n    marks = [1]\n    if not marks:\n        return 0\n    return 1\n", "analysis-never-true", "`not marks` can never be true here, so the code it guards never runs")]
    public async Task AConditionWrittenWithNotIsSaidAsWritten(string code, string check, string message)
    {
        if (await Analyse(code) is not { } findings) return;

        var condition = Assert.Single(findings, finding => finding.CheckId == check);
        Assert.Equal((3, message), (condition.Span.Line, condition.Message));
    }

    /// <summary>One side of an or that is never true leaves the other to decide, so the code under the if still runs; of an and, it does not.</summary>
    [Theory]
    [InlineData("or", "`mark < 0` can never be true here, so checking it changes nothing")]
    [InlineData("and", "`mark < 0` can never be true here, so the code it guards never runs")]
    public async Task HalfOfAConditionIsSaidToDecideOnlyWhatItDoes(string joined, string message)
    {
        if (await Analyse($"def label(mark: int, extra: int):\n    if mark < 0:\n        return 'none'\n    if extra > 50 {joined} mark < 0:\n        return 'pass'\n    return 'fail'\n") is not { } findings) return;

        Assert.Equal(message, Assert.Single(findings, finding => finding.CheckId == "analysis-never-true").Message);
    }

    /// <summary>
    /// A list empty on one way to a pop and not on another is found as possibly empty - and then shown to fail, with the input
    /// that takes the program down the empty way given as an example of it: "for example when `flag` is False".
    /// </summary>
    [Fact]
    public async Task AListEmptyOnOneWayIsShownEmptyForTheInputThatTakesThatWay()
    {
        if (await Analyse("def take(flag):\n    items = []\n    if flag:\n        items.append(1)\n    return items.pop()\n") is not { } findings) return;

        var empty = Assert.Single(findings, finding => finding.CheckId == "analysis-empty-collection");
        Assert.Equal("`flag` is False", empty.Witness);
        Assert.Equal("On one way through the code `items` is always empty here - for example when `flag` is False - so `items.pop()` fails with IndexError", empty.Message);
    }

    /// <summary>
    /// A number typed in a test that assigns it is the same number on the way the test chooses: count is what was typed,
    /// and is not 0 where 10 / count is worked out. Typing -1 prints -10.0 with Python 3.13. Following each way used to
    /// leave count at the 0 it held before, and said `10 / count` failed when the number typed was -1.
    /// </summary>
    [Fact]
    public async Task ANumberTypedInATestThatAssignsItIsTheNumberOnTheWayItChooses()
    {
        const string code = "def ratio():\n    count = 0\n    return 10 / count if (count := int(input())) != 0 else 0\n\n\nprint(ratio())\n";
        if (await Analyse(code) is not { } findings) return;

        Assert.DoesNotContain(findings, finding => finding.CheckId == "analysis-division-by-zero");
    }

    /// <summary>
    /// The same test the wrong way round divides by the number typed only when it is 0, which typing 0 shows: Python 3.13
    /// stops with "ZeroDivisionError: division by zero". The way the test chooses holds of the number worked out again.
    /// </summary>
    [Fact]
    public async Task ANumberTypedInATestThatAssignsItIsHeldToTheWayChosen()
    {
        const string code = "def ratio():\n    count = 0\n    return 10 / count if (count := int(input())) == 0 else 0\n\n\nprint(ratio())\n";
        if (await Analyse(code) is not { } findings) return;

        var division = Assert.Single(findings, finding => finding.CheckId == "analysis-division-by-zero");
        Assert.Equal(3, division.Span.Line);
        Assert.Equal(Confidence.Certain, division.Confidence);
    }
}
