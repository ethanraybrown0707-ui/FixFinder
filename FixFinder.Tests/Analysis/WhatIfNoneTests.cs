using FixFinder.Core;
using FixFinder.Core.Analysis.Dynamic;
using FixFinder.Core.Analysis.Frontends;
using FixFinder.Core.Checking;
using FixFinder.Core.Execution;
using FixFinder.Core.Http;
using FixFinder.Core.Sources;

namespace FixFinder.Tests;

/// <summary>
/// What a Python program does when a function or method of its own that can give back None does so: which can, read from
/// their own returns; a copy of the program run with the first value one of its calls gave back made None; and what came of
/// it in words. The rows are what the runs gave on this computer when these were written; one without Python passes them over.
/// </summary>
public class WhatIfNoneTests : IDisposable
{
    private readonly TempFolder _temp = new();

    public void Dispose()
    {
        _temp.Dispose();
        GC.SuppressFinalize(this);
    }

    /// <summary>The file, the program, and what was said of its one function that can give back None.</summary>
    public static IEnumerable<object[]> Programs =>
    [
        new object[] { "members.py", "def find_member(team, name):\n    for member in team:\n        if member[\"name\"] == name:\n            return member\n    return None\n\n\ndef describe(team, name):\n    member = find_member(team, name)\n    return member[\"name\"].upper() + \" is \" + str(member[\"age\"])\n\n\nteam = [{\"name\": \"Ada\", \"age\": 36}, {\"name\": \"Alan\", \"age\": 41}]\nprint(describe(team, \"Ada\"))\n", "`find_member` gives back None on line 5, `return None`. In a copy of the program in which its call on line 9, which gave back `{'name': 'Ada', 'age': 36}`, gave back None instead, the program stopped on line 10 with TypeError: 'NoneType' object is not subscriptable - as it is, it runs to its end." },
        new object[] { "checked.py", "def first_even(numbers):\n    for number in numbers:\n        if number % 2 == 0:\n            return number\n    return None\n\n\nfound = first_even([3, 4, 5])\nif found is None:\n    print(\"no even number\")\nelse:\n    print(\"first even:\", found)\n", "`first_even` gives back None on line 5, `return None`. In a copy of the program in which its call on line 8, which gave back `4`, gave back None instead, the program still ran to its end without an error." },
        new object[] { "never.py", "def first_even(numbers):\n    for number in numbers:\n        if number % 2 == 0:\n            return number\n    return\n\n\nprint(first_even([1, 3, 5]))\n", "`first_even` gives back None on line 5, `return`. None of its calls gave back anything else when the program ran, so None in place of a value was not tried." },
        new object[] { "teams.py", "class Team:\n    def __init__(self, names):\n        self.names = names\n\n    def find(self, wanted):\n        for name in self.names:\n            if name == wanted:\n                return name\n        return None\n\n\nteam = Team([\"Ada\", \"Alan\"])\nprint(team.find(\"Ada\").upper())\n", "`Team.find` gives back None on line 9, `return None`. In a copy of the program in which its call on line 13, which gave back `'Ada'`, gave back None instead, the program stopped on line 13 with AttributeError: 'NoneType' object has no attribute 'upper' - as it is, it runs to its end." },
    ];

    [Theory]
    [MemberData(nameof(Programs))]
    public async Task WhatTheProgramDidWithNoneIsSaid(string fileName, string code, string said)
    {
        if (PythonFrontend.FindInterpreter() is not { } python) return;

        var tried = await WhatIfNone.TryAsync(python, Written(fileName, code), "", CancellationToken.None);

        Assert.Equal([said], tried);
    }

    /// <summary>A whole check of a program that runs to its end gives what was tried in its report, as the check's own runs saw it.</summary>
    [Fact]
    public async Task ACheckOfAProgramThatRunsToItsEndSaysWhatItDidWithNone()
    {
        if (PythonFrontend.FindInterpreter() is null) return;

        var (fileName, code, said) = ((string)Programs.First()[0], (string)Programs.First()[1], (string)Programs.First()[2]);
        var path = Written(fileName, code);
        using var http = new FixFinderHttpClient();

        var report = await new ProgramChecker(http, new FixSourceRegistry()) { Language = CodeLanguage.Python }.CheckAsync(TargetFactory.FromFile(path));

        Assert.Equal([said], report.WhatIf);
    }

    /// <summary>The copy is given what was typed into the program; with nothing typed, the program stops at input() as it is, so nothing is tried.</summary>
    [Theory]
    [InlineData("ada\n", "`lookup` gives back None on line 4, `return None`. In a copy of the program in which its call on line 9, which gave back `70`, gave back None instead, the program stopped on line 10 with TypeError: unsupported operand type(s) for +: 'NoneType' and 'int' - as it is, it runs to its end.")]
    [InlineData("", null)]
    public async Task WhatWasTypedInIsTypedIntoTheCopyToo(string typed, string? said)
    {
        if (PythonFrontend.FindInterpreter() is not { } python) return;

        var tried = await WhatIfNone.TryAsync(python, Written("typed.py", "def lookup(marks, name):\n    if name in marks:\n        return marks[name]\n    return None\n\n\nmarks = {\"ada\": 70, \"alan\": 64}\nwanted = input(\"Whose mark? \").strip().lower()\nmark = lookup(marks, wanted)\nprint(wanted, \"got\", mark + 5)\n"), typed, CancellationToken.None);

        Assert.Equal(said is null ? [] : [said], tried);
    }

    /// <summary>A program that stops with an error as it is has nothing tried: what a copy did could not be told from what it does.</summary>
    [Fact]
    public async Task AProgramThatStopsAsItIsHasNothingTried()
    {
        if (PythonFrontend.FindInterpreter() is not { } python) return;

        var code = "def find(names, wanted):\n    for name in names:\n        if name == wanted:\n            return name\n    return None\n\n\nprint(find([\"Ada\"], \"Ada\").upper())\nprint(1 / 0)\n";

        Assert.Empty(await WhatIfNone.TryAsync(python, Written("stops.py", code), "", CancellationToken.None));
    }

    /// <summary>
    /// Only a function of the file's top level, or a method of a class there, whose own returns give back a value and also
    /// None: not one that only ever gives back None, not a generator, and not counting the returns of a function written inside it.
    /// </summary>
    [Fact]
    public async Task OnlyAFunctionWhoseOwnReturnsGiveBackAValueAndNoneCanGiveBackNone()
    {
        if (PythonFrontend.FindInterpreter() is not { } python) return;

        var code = string.Join("\n",
            "def both(x):",
            "    if x:",
            "        return x",
            "    return None",
            "",
            "def only_none(x):",
            "    print(x)",
            "    return",
            "",
            "def inner_only(x):",
            "    def helper():",
            "        return None",
            "    return helper",
            "",
            "def bare(x):",
            "    if x > 1:",
            "        return",
            "    return x * 2",
            "",
            "class Team:",
            "    def find(self, x):",
            "        if x:",
            "            return x",
            "        return None",
            "",
            "def each(x):",
            "    if not x:",
            "        return None",
            "    yield x",
            "    return x",
            "");

        var givers = await PythonProbe.GiversOfNoneAsync(python, Written("kinds.py", code), TimeSpan.FromSeconds(30), CancellationToken.None);

        Assert.NotNull(givers);
        Assert.Equal([("both", new[] { 4 }), ("bare", new[] { 17 }), ("Team.find", new[] { 24 })], givers!.Select(giver => (giver.Function, giver.Lines.ToArray())));
    }

    /// <summary>What is said for each way a copy can end, from what its run recorded.</summary>
    [Theory]
    [InlineData(null, null, null, false, false, "`find` gives back None on line 2, `return None`. A copy of the program in which the first of its calls to give back something else gave back None instead did not end within 10 seconds, so what it would do was not seen.")]
    [InlineData(7, "AttributeError", 12, false, false, "`find` gives back None on line 2, `return None`. In a copy of the program in which its call on line 7, which gave back `'Ada'`, gave back None instead, the program stopped on line 12 with AttributeError: it failed - as it is, it runs to its end.")]
    [InlineData(null, "AttributeError", null, false, false, "`find` gives back None on line 2, `return None`. In a copy of the program in which its first call to give back a value, made from outside this file, which gave back `'Ada'`, gave back None instead, the program stopped, outside this file, with AttributeError: it failed - as it is, it runs to its end.")]
    [InlineData(7, null, null, true, true, "`find` gives back None on line 2, `return None`. In a copy of the program in which its call on line 7, which gave back `'Ada'`, gave back None instead, the program ended by calling exit, as it does as it is.")]
    [InlineData(7, null, null, true, false, "`find` gives back None on line 2, `return None`. In a copy of the program in which its call on line 7, which gave back `'Ada'`, gave back None instead, the program ended by calling exit - as it is, it runs to its end without calling it.")]
    [InlineData(7, null, null, false, true, "`find` gives back None on line 2, `return None`. In a copy of the program in which its call on line 7, which gave back `'Ada'`, gave back None instead, the program ran to its end without an error - as it is, it ends by calling exit.")]
    public void EachWayACopyEndsIsSaid(int? calledOn, string? error, int? stoppedOn, bool copyExited, bool exitsAsItIs, string said)
    {
        var giver = new GivesNone("find", [2]);
        Trace? run = error is null && calledOn is null && !copyExited
            ? null
            : new Trace([], false, error, error is null ? null : "it failed", stoppedOn, new Dictionary<string, string>())
            {
                Forced = new ForcedNone(calledOn, "'Ada'"),
                Exited = copyExited,
            };

        Assert.Equal(said, WhatIfNone.Said(giver, run, ["def find(name):", "    return None"], exitsAsItIs));
    }

    private string Written(string fileName, string code)
    {
        var path = Path.Combine(_temp.Path, fileName);
        File.WriteAllText(path, code);
        return path;
    }
}
