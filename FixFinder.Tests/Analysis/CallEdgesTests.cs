using FixFinder.Core.Analysis.Frontends;
using FixFinder.Core.Analysis.Proofs;

namespace FixFinder.Tests;

/// <summary>
/// The edges of what whole-program reasoning follows, as the coverage says them: calls outside the program, calls sharing
/// a name with the program's own functions that could not be tied to one, calls to a method a class made from its own could replace,
/// calls through a variable, and the functions that call themselves.
/// </summary>
public class CallEdgesTests : IDisposable
{
    private readonly TempFolder _temp = new();

    public void Dispose()
    {
        _temp.Dispose();
        GC.SuppressFinalize(this);
    }

    private async Task<OutsideCalls.Seen?> Python(string code)
    {
        if (PythonFrontend.FindInterpreter() is not { } python) return null;
        var path = Path.Combine(_temp.Path, "sample.py");
        await File.WriteAllTextAsync(path, code.ReplaceLineEndings("\n"));
        return OutsideCalls.Of(await PythonFrontend.ReadAsync([path], python));
    }

    private const string EveryEdge = """
        class Shape:
            def area(self):
                return 0

            def report(self):
                return self.area() * 2


        class Square(Shape):
            def __init__(self, side):
                self.side = side

            def area(self):
                return self.side * self.side


        def is_even(n):
            return True if n == 0 else is_odd(n - 1)


        def is_odd(n):
            return False if n == 0 else is_even(n - 1)


        def apply(step, value):
            return step(value)


        print(Square(3).report(), is_even(4), apply(abs, -2), len("abc"))
        """;

    [Fact]
    public async Task EachEdgeOfWhatIsFollowedIsCountedApart()
    {
        if (await Python(EveryEdge) is not { } seen) return;

        Assert.Equal(2, seen.Calls);
        Assert.Equal([("len", 1), ("print", 1)], seen.Functions);
        Assert.Equal([("report", 1)], seen.OwnNotTied);
        Assert.Equal(1, seen.ReplaceableCalls);
        Assert.Equal(1, seen.ReplacedCalls);
        Assert.Equal(1, seen.ThroughVariables);
        Assert.Equal(["is_even", "is_odd"], seen.CallingThemselves);
    }

    [Fact]
    public async Task TheCoverageSaysEachEdgeAndWhatWasDoneWithIt()
    {
        if (await Python(EveryEdge) is not { } seen) return;
        var said = OutsideCalls.Said(seen);

        Assert.NotNull(said);
        Assert.Contains("2 calls to 2 functions from its language's library or code not given - len (1), print (1) - were not followed into", said);
        Assert.Contains("1 call shares a name with one of the program's own functions but could not be tied to it", said);
        Assert.Contains("1 call goes to a method a class made from its own could replace, and a class of the program does: which one runs depends on the object", said);
        Assert.Contains("1 call goes through a variable holding what is called - a function or class passed in or worked out - so which one runs is not known", said);
        Assert.Contains("`is_even`, `is_odd` call themselves, directly or round a ring: such a call is followed only by a summary", said);
        Assert.Contains("in at most 3 rounds, never call by call.", said);
    }

    [Theory]
    [InlineData("def factorial(n):\n    return 1 if n <= 1 else n * factorial(n - 1)\n\n\nfactorial(3)\n", new[] { "factorial" })]
    [InlineData("def inner(n):\n    return n + 1\n\n\ndef outer(n):\n    return inner(n) * 2\n\n\nouter(3)\n", new string[0])]
    public async Task OnlyFunctionsOnARingOfCallsCallThemselves(string code, string[] callingThemselves)
    {
        if (await Python(code) is not { } seen) return;

        Assert.Equal(callingThemselves, seen.CallingThemselves);
    }

    [Fact]
    public async Task AProgramThatCallsNothingHasNoEdgesToSay()
    {
        if (await Python("def twice(n):\n    return n * 2\n") is not { } seen) return;

        Assert.Null(OutsideCalls.Said(seen));
    }

    [Fact]
    public async Task AMethodNoClassReplacesIsSaidAsOneThatCouldBe()
    {
        const string code = "class Account:\n    def fee(self):\n        return 2\n\n    def total(self):\n        return self.fee() + 1\n";
        if (await Python(code) is not { } seen) return;

        Assert.Equal((1, 0), (seen.ReplaceableCalls, seen.ReplacedCalls));
        Assert.Contains("1 call goes to a method a class made from its own could replace, though no class of the program does", OutsideCalls.Said(seen));
    }
}
