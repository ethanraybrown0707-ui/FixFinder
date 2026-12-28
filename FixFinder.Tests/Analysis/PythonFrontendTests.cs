using FixFinder.Core.Analysis.Flow;
using FixFinder.Core.Analysis.Frontends;
using FixFinder.Core.Analysis.Ir;

namespace FixFinder.Tests;

/// <summary>Python read by its own parser into the shared IR, and lowered into control-flow graphs.</summary>
public class PythonFrontendTests : IDisposable
{
    private readonly TempFolder _temp = new();

    public void Dispose()
    {
        _temp.Dispose();
        GC.SuppressFinalize(this);
    }

    private async Task<IrProgram?> Read(string code)
    {
        if (PythonFrontend.FindInterpreter() is not { } python) return null;

        var path = Path.Combine(_temp.Path, "app.py");
        await File.WriteAllTextAsync(path, code);
        return await PythonFrontend.ReadAsync([path], python);
    }

    private static ControlFlowGraph Graph(IrProgram program, string name) =>
        CfgBuilder.Build(program.AllFunctions.Single(f => f.Name == name));

    [Fact]
    public async Task AFunctionsParametersAndTypeHintsAreRead()
    {
        if (await Read("def grade(score: int, bonus: float = 0.5) -> str:\n    return 'A'\n") is not { } program) return;

        var grade = program.Functions.Single(f => f.Name == "grade");
        Assert.Equal(["score: int", "bonus: float"], grade.Parameters.Select(p => $"{p.Name}: {p.Type}"));
        Assert.NotNull(grade.Parameters[1].Default);
        Assert.Equal("str", grade.ReturnType.ToString());
    }

    /// <summary>
    /// A string holding half a character - "\ud800", which Python allows and writes into JSON as it is - is read as a value
    /// whose text is not known, and the rest of the file is read: .NET refused the text, and the whole reading stopped,
    /// when Python's own library was read with a file of its tests that holds one.
    /// </summary>
    [Fact]
    public async Task AStringHoldingHalfACharacterDoesNotStopTheFileBeingRead()
    {
        if (await Read("BROKEN = \"\\ud800\"\n\n\ndef share(total, people):\n    return total / people\n") is not { } program) return;

        Assert.Empty(program.Problems);
        Assert.Contains(program.Functions, function => function.Name == "share");
        var moduleBody = program.Functions.Single(function => function.Name == IrFunction.ModuleBody);
        Assert.Contains(IrWalk.Statements(moduleBody.Body).SelectMany(IrWalk.Expressions).SelectMany(IrWalk.Within),
            expression => expression is Opaque { What: "text holding half a character" });
    }

    /// <summary>
    /// A comprehension's value is read from the list its first for goes through, as before; its element, condition and
    /// later lists are kept apart with its own variables - for the calls in them - where no analysis of its value walks.
    /// </summary>
    [Fact]
    public async Task AComprehensionKeepsItsElementApartFromItsValue()
    {
        if (await Read("def doubled(values, limits):\n    return [mark(value) for value in values if value > 0 for limit in limits(value)]\n") is not { } program) return;

        var doubled = program.Functions.Single(function => function.Name == "doubled");
        var comprehension = Assert.IsType<Opaque>(Assert.IsType<Return>(Assert.Single(doubled.Body)).Value);
        Assert.Equal("list comprehension", comprehension.What);
        Assert.Equal("values", Assert.IsType<Name>(Assert.Single(comprehension.Parts)).Identifier);
        Assert.Equal(["mark(value)", "value > 0", "limits(value)"], comprehension.Apart.Select(IrText.Of));
        Assert.Equal(["value", "limit"], comprehension.BoundApart);

        // What the analyses walk is what it was: the list the comprehension goes through, and none of its own names or calls.
        Assert.Equal(["values"], IrWalk.Statements(doubled.Body).SelectMany(IrWalk.Expressions).SelectMany(IrWalk.Names));
        Assert.Equal(["<list comprehension>", "values"],IrWalk.Statements(doubled.Body).SelectMany(IrWalk.Expressions).SelectMany(IrWalk.Within).Select(IrText.Of));
    }

    /// <summary>
    /// A lambda is still a function whose value no analysis follows, holding nothing; its body is kept apart with every
    /// kind of parameter it takes - for the calls in it - where no analysis of the function around it walks. Its defaults
    /// are kept apart beside the body, not inside it, as Python works them out before the parameters are bound.
    /// </summary>
    [Fact]
    public async Task ALambdaKeepsItsBodyApartFromItsValue()
    {
        if (await Read("def order(values):\n    return sorted(values, key=lambda value, *rest, scale=2, **options: mark(value) * scale)\n") is not { } program) return;

        var order = program.Functions.Single(function => function.Name == "order");
        var sorting = Assert.IsType<Call>(Assert.IsType<Return>(Assert.Single(order.Body)).Value);
        var lambda = Assert.IsType<Opaque>(Assert.Single(sorting.Arguments, argument => argument.Name == "key").Value);
        Assert.Equal("lambda", lambda.What);
        Assert.Empty(lambda.Parts);
        Assert.Equal(["2", "<lambda body>"], lambda.Apart.Select(IrText.Of));
        Assert.Empty(lambda.BoundApart);

        var body = Assert.IsType<Opaque>(lambda.Apart[^1]);
        Assert.Equal(["mark(value) * scale"], body.Apart.Select(IrText.Of));
        Assert.Equal(["value", "scale", "rest", "options"], body.BoundApart);

        // What the analyses walk is what it was: the call to sorted and its list, and nothing of the lambda's.
        Assert.Equal(["sorted", "values"], IrWalk.Statements(order.Body).SelectMany(IrWalk.Expressions).SelectMany(IrWalk.Names));
    }

    /// <summary>
    /// A def's defaults, which Python works out as the def runs, are kept apart in the value the def gives its name - for
    /// the calls in them - and the defaults of a class's methods in the value the class statement gives; no analysis of
    /// the code around them walks them.
    /// </summary>
    [Fact]
    public async Task ADefsDefaultsAreKeptApartWhereTheDefIsWritten()
    {
        if (await Read("def report(values, limit=limit_of()):\n    return values[:limit]\n\nclass Marks:\n    def top(self, count=count_of(), *, scale=2):\n        return count\n") is not { } program) return;

        var module = program.Functions.Single(function => function.Name == IrFunction.ModuleBody);
        var defined = module.Body.Select(statement => Assert.IsType<Opaque>(Assert.IsType<Assign>(statement).Value)).ToList();
        Assert.Equal(["function", "class"], defined.Select(value => value.What));
        Assert.All(defined, value => Assert.Empty(value.Parts));
        Assert.Equal(["limit_of()"], defined[0].Apart.Select(IrText.Of));
        Assert.Equal(["count_of()", "2"], defined[1].Apart.Select(IrText.Of));

        // What the analyses walk is what it was: the names the def and the class give, and nothing of their defaults.
        Assert.Equal(["report", "Marks"], IrWalk.Statements(module.Body).SelectMany(IrWalk.Expressions).SelectMany(IrWalk.Names));
    }

    [Fact]
    public async Task AndOrAndNotBecomeOneSimpleTestPerBranch()
    {
        if (await Read("def f(a, b):\n    if a and not b:\n        return 1\n    return 2\n") is not { } program) return;

        Assert.Equal("""
            B0: if a then B3 else B2
            B1: return 1
            B2: return 2
            B3: if b then B2 else B1
            B4: end
            B5: end
            """.ReplaceLineEndings("\n"), IrText.Of(Graph(program, "f")));
    }

    [Fact]
    public async Task AForElseRunsItsElseOnlyWhenTheLoopWasNotBroken()
    {
        const string code = "def search(items, target):\n    for i in range(len(items)):\n        if items[i] == target:\n            break\n" +
                            "    else:\n        return -1\n    return i\n";
        if (await Read(code) is not { } program) return;

        Assert.Equal("""
            B0: ~items0 = range(len(items)); goto B1
            B1*: if more(~items0) then B2 else B3
            B2: i = next(~items0); if items[i] == target then B5 else B6
            B3: return -1
            B4: return i
            B5: goto B4
            B6: goto B1
            B7: end
            B8: end
            """.ReplaceLineEndings("\n"), IrText.Of(Graph(program, "search")));
    }

    [Fact]
    public async Task FinallyRunsBeforeAReturnInsideAHandlerAndBeforeAnEscapingException()
    {
        const string code = "def read(path):\n    try:\n        value = int(path)\n    except ValueError as error:\n        return None\n" +
                            "    finally:\n        print('done')\n    return value\n";
        if (await Read(code) is not { } program) return;

        var text = IrText.Of(Graph(program, "read"));
        Assert.Matches(@"error = <caught ValueError>; goto (B\d+) ! B\d+\n(?:.*\n)*\1: print\(""done""\); return null\n", text);
        Assert.Contains("print(\"done\"); raise", text);
        Assert.Contains("print(\"done\"); goto", text);
    }

    [Fact]
    public async Task AWithBlockReleasesItsResourceWhicheverWayItIsLeft()
    {
        if (await Read("def count(path):\n    with open(path) as handle:\n        return len(handle.read())\n") is not { } program) return;

        var graph = Graph(program, "count");
        var releasing = graph.Blocks.Where(b => b.Instructions.OfType<ReleaseInstruction>().Any()).ToList();

        Assert.Equal(2, releasing.Count);
        Assert.Contains(releasing, b => b.Terminator is Leave);
        Assert.Contains(releasing, b => b.Terminator is Raise);
    }

    [Fact]
    public async Task CodeAfterAReturnIsInABlockNothingReaches()
    {
        if (await Read("def f():\n    return 1\n    print('never')\n") is not { } program) return;

        var graph = Graph(program, "f");
        var reachable = graph.Reachable();
        var never = graph.Blocks.Single(b => b.Instructions.Any(i => IrText.Of(i) == "print(\"never\")"));

        Assert.DoesNotContain(never.Id, reachable);
    }

    [Fact]
    public async Task AnAssertGoesOnOnlyWhenItsConditionHolds()
    {
        if (await Read("def f(x):\n    assert x > 0, 'positive'\n    return x\n") is not { } program) return;

        var text = IrText.Of(Graph(program, "f"));
        Assert.Contains("if x > 0 then B1 else B2", text);
        Assert.Contains("B2: raise <AssertionError>", text);
    }

    [Fact]
    public async Task TheElseOfATryIsNotProtectedByItsHandlers()
    {
        const string code = "def f(x):\n    try:\n        y = int(x)\n    except ValueError:\n        y = 0\n    else:\n        y = y + 1\n    return y\n";
        if (await Read(code) is not { } program) return;

        var graph = Graph(program, "f");
        var handler = graph.Blocks.Single(b => b.Instructions.Any(i => IrText.Of(i) == "y = 0")).Id;
        var otherwise = graph.Blocks.Single(b => b.Instructions.Any(i => IrText.Of(i) == "y = y + 1"));

        Assert.DoesNotContain(handler, otherwise.ExceptionTargets);
    }

    [Fact]
    public async Task AClassKeepsItsFieldsIncludingThoseItsMethodsSetOnSelf()
    {
        const string code = "class Account:\n    rate = 0.05\n\n    def __init__(self, owner):\n        self.owner = owner\n        if owner:\n            self.balance = 0\n";
        if (await Read(code) is not { } program) return;

        var account = program.Classes.Single();
        Assert.Equal(["rate", "owner", "balance"], account.Fields.Select(f => f.Name));
        Assert.True(account.Fields[0].IsStatic);
        Assert.True(account.Methods.Single().IsConstructor);
    }

    [Fact]
    public async Task AFileThatDoesNotParseIsReportedRatherThanGuessedAt()
    {
        if (await Read("def f(:\n    pass\n") is not { } program) return;

        Assert.Empty(program.Functions);
        Assert.Contains(program.Problems, p => p.Contains("line 1", StringComparison.Ordinal));
    }
}
