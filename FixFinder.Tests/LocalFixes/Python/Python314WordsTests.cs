using FixFinder.Core.LocalFixes;
using FixFinder.Core.LocalFixes.Rules;
using FixFinder.Core.Parsing;
using FixFinder.Core.Sources;

namespace FixFinder.Tests;

/// <summary>
/// Mistakes Python 3.14 words in its own way, each with what Python 3.14.11 printed for it: what a list was put in as well as that it
/// cannot be hashed, how many values there were to unpack, and nothing of what asyncio.run was given. And except ValueError, e: -
/// which every Python 3 before it refused to read - is two types to catch, so that it stops only when something is raised. Then the
/// methods of other languages, for which Python 3.15.3 has suggestions of its own, some of them for another method than is meant.
/// </summary>
public class Python314WordsTests : IDisposable
{
    private readonly TempFolder _temp = new();

    public void Dispose()
    {
        _temp.Dispose();
        GC.SuppressFinalize(this);
    }

    /// <summary>The program, what Python 3.14.11 printed - or 3.15.3, for the last of them - the rule about it, and the line it is changed to have.</summary>
    public static TheoryData<string, string, string, string> Mistakes => new()
    {
        {
            "seen = set()\nseen.add([1, 2])\nprint(seen)\n",
            "  File \"{file}\", line 2, in <module>\n    seen.add([1, 2])\n    ~~~~~~~~^^^^^^^^\nTypeError: cannot use 'list' as a set element (unhashable type: 'list')",
            "python-unhashable-list", "seen.add((1, 2))"
        },
        {
            "class Point:\n    def __init__(self, x):\n        self.x = x\n\n    def __eq__(self, other):\n        return self.x == other.x\n\n\nseen = {Point(1)}\nprint(len(seen))\n",
            "  File \"{file}\", line 9, in <module>\n    seen = {Point(1)}\n           ^^^^^^^^^^\nTypeError: cannot use 'Point' as a set element (unhashable type: 'Point')",
            "python-hash-with-eq", "        return hash(self.x)"
        },
        {
            "class Point:\n    def __init__(self, x):\n        self.x = x\n\n    def __eq__(self, other):\n        return self.x == other.x\n\n\nnames = {Point(1): \"start\"}\nprint(len(names))\n",
            "  File \"{file}\", line 9, in <module>\n    names = {Point(1): \"start\"}\n            ^^^^^^^^^^^^^^^^^^^\nTypeError: cannot use 'Point' as a dict key (unhashable type: 'Point')",
            "python-hash-with-eq", "        return hash(self.x)"
        },
        {
            "import asyncio\n\n\nasync def fetch():\n    return 1\n\n\nasync def main():\n    print(await asyncio.gather([fetch(), fetch()]))\n\n\nasyncio.run(main())\n",
            "  File \"{file}\", line 12, in <module>\n    asyncio.run(main())\n  File \"{file}\", line 9, in main\n    print(await asyncio.gather([fetch(), fetch()]))\nTypeError: cannot use 'list' as a dict key (unhashable type: 'list')",
            "python-gather-list", "    print(await asyncio.gather(fetch(), fetch()))"
        },
        {
            "import asyncio\n\n\nasync def main():\n    print(\"here\")\n\n\nasyncio.run(main)\n",
            "  File \"{file}\", line 8, in <module>\n    asyncio.run(main)\nTypeError: An asyncio.Future, a coroutine or an awaitable is required",
            "python-coroutine-not-called", "asyncio.run(main())"
        },
        {
            "marks = {\"ada\": 90, \"bob\": 70, \"cat\": 80}\nfor name, mark in marks:\n    print(name, mark)\n",
            "  File \"{file}\", line 2, in <module>\n    for name, mark in marks:\n        ^^^^^^^^^^\nValueError: too many values to unpack (expected 2, got 3)",
            "python-loop-unpack", "for name, mark in marks.items():"
        },
        {
            "try:\n    int(\"x\")\nexcept ValueError, e:\n    print(e)\n",
            "  File \"{file}\", line 3, in <module>\n    except ValueError, e:\n                       ^\nNameError: name 'e' is not defined",
            "python-except-comma", "except ValueError as e:"
        },
        {
            "try:\n    int(\"x\")\nexcept ValueError, TypeError as e:\n    print(e)\n",
            "  File \"{file}\", line 3\n    except ValueError, TypeError as e:\n           ^^^^^^^^^^^^^^^^^^^^^^^^^^\nSyntaxError: multiple exception types must be parenthesized when using 'as'",
            "python-except-comma", "except (ValueError, TypeError) as e:"
        },
        {
            "marks = [70]\nmarks.push(80)\n",
            "  File \"{file}\", line 2, in <module>\n    marks.push(80)\n    ^^^^^^^^^^\nAttributeError: 'list' object has no attribute 'push'. Did you mean '.append'?",
            "python-foreign-method", "marks.append(80)"
        },
        {
            "marks = [70]\nmarks.add(80)\n",
            "  File \"{file}\", line 2, in <module>\n    marks.add(80)\n    ^^^^^^^^^\nAttributeError: 'list' object has no attribute 'add'. Did you mean to use a 'set' object?",
            "python-foreign-method", "marks.append(80)"
        },
        {
            "name = \"ada\"\nprint(name.toUpper())\n",
            "  File \"{file}\", line 2, in <module>\n    print(name.toUpper())\n          ^^^^^^^^^^^^\nAttributeError: 'str' object has no attribute 'toUpper'. Did you mean '.isupper' instead of '.toUpper'?",
            "python-foreign-method", "print(name.upper())"
        },
        {
            "marks = [70, 80]\nmarks.removeAt(0)\n",
            "  File \"{file}\", line 2, in <module>\n    marks.removeAt(0)\n    ^^^^^^^^^^^^^^\nAttributeError: 'list' object has no attribute 'removeAt'. Did you mean '.remove' instead of '.removeAt'?",
            "python-foreign-method", "marks.pop(0)"
        },
        {
            "class Dog:\n    def __str__(self):\n        return 5\n\n\nprint(Dog())\n",
            "  File \"{file}\", line 6, in <module>\n    print(Dog())\n    ~~~~~^^^^^^^\nTypeError: Dog.__str__() must return a str, not int",
            "python-dunder-str-return", "        return str(5)"
        },
        {
            "import datetime\n\nprint(datetime.now())\n",
            "  File \"{file}\", line 3, in <module>\n    print(datetime.now())\n          ^^^^^^^^^^^^\nAttributeError: module 'datetime' has no attribute 'now'. Did you mean '.datetime.now' instead of '.now'?",
            "python-datetime-class", "print(datetime.datetime.now())"
        },
    };

    [Theory]
    [MemberData(nameof(Mistakes))]
    public void AMistakePython314WordsInItsOwnWayIsPutRight(string program, string printed, string ruleId, string expected)
    {
        var change = ChangeFor(program, printed);

        Assert.NotNull(change);
        Assert.Equal(ruleId, change.RuleId);
        Assert.Contains(expected, change.NewLines);
    }

    /// <summary>A name that is not there, where the line has no except with a comma, is not that mistake.</summary>
    [Fact]
    public void ANameThatIsNotThereElsewhereIsNotTakenForAnExceptWithAComma() =>
        Assert.Null(ChangeFor("try:\n    int(\"x\")\nexcept ValueError, TypeError:\n    print(e)\n",
            "  File \"{file}\", line 4, in <module>\n    print(e)\n          ^\nNameError: name 'e' is not defined"));

    /// <summary>What Python 3.15.3 suggests is read with the dot it writes before a name, and a type it says to use is not taken for one.</summary>
    [Theory]
    [InlineData("'dict' object has no attribute 'value'. Did you mean '.values' instead of '.value'?", "values")]
    [InlineData("'Out' object has no attribute 'area'. Did you mean '.inner.area' instead of '.area'?", "inner.area")]
    [InlineData("'tuple' object has no attribute 'append'. Did you mean to use a 'list' object?", null)]
    // Names the rules know better: toUpper makes capitals, and isupper only asks whether there are any.
    [InlineData("'str' object has no attribute 'toUpper'. Did you mean: 'isupper'?", null)]
    [InlineData("'str' object has no attribute 'toUpper'. Did you mean '.isupper' instead of '.toUpper'?", null)]
    [InlineData("'dict' object has no attribute 'getOrDefault'. Did you mean: 'setdefault'?", null)]
    public void WhatPythonSuggestsIsReadWhereTheRulesDoNotKnowBetter(string message, string? suggested)
    {
        var frame = new ErrorFrame { Order = 0, File = Path.Combine(_temp.Path, "app.py"), Line = 2, RawLine = "" };
        var error = new ParsedError { LanguageId = "python", Confidence = 90, RawText = message, FirstLineSequence = 1, ExceptionType = "AttributeError", Message = message, Frames = [frame], CulpritFrame = frame };

        Assert.Equal(suggested, RuntimeSuggestion.Read(error)?.Right);
    }

    private LocalFix? ChangeFor(string program, string printed)
    {
        var file = Path.Combine(_temp.Path, "app.py");
        File.WriteAllText(file, program);

        var heading = printed.Contains("SyntaxError", StringComparison.Ordinal) ? "" : "Traceback (most recent call last):\n";
        var lines = Fixtures.FromText(heading + printed.Replace("{file}", file, StringComparison.Ordinal));
        var error = new ParserRegistry().Parse(lines);
        Assert.NotNull(error);

        var context = new LocalFixContext { Error = error, SourceRoot = _temp.Path, Output = lines };
        ILocalFixRule[] rules =
        [
            new PythonUnhashableList(), new PythonHashWithEq(), new PythonGatherList(), new PythonCoroutineNotCalled(), new PythonLoopUnpack(), new PythonExceptComma(),
            new PythonForeignMethod(), new PythonDatetimeClass(), new PythonDunderStrReturn(),
        ];
        return rules.Select(rule => rule.Propose(context)).FirstOrDefault(change => change is not null);
    }

    /// <summary>
    /// A process started at the top of a file on Linux, as Python 3.14 said it on GitHub's Ubuntu: the new process's error, then the program's own,
    /// whose connection to it closed. The start of the first was not kept, so here it is the line of the program that it came from.
    /// </summary>
    [Fact]
    public void AProcessStartedAtTheTopOfAFileIsRecognisedOnLinux()
    {
        var file = Path.Combine(_temp.Path, "app.py");
        File.WriteAllText(file, "from multiprocessing import Process\n\n\ndef work(n):\n    print(\"working on\", n)\n\n\np = Process(target=work, args=(1,))\np.start()\np.join()\n");
        var printed = $"Traceback (most recent call last):\n  File \"{file}\", line 9, in <module>\n    p.start()\n" +
                      File.ReadAllText(Path.Combine(Fixtures.Root, "StackTraces", "python", "process-without-main-guard-linux.txt")).ReplaceLineEndings("\n").Replace("{FILE}", file, StringComparison.Ordinal);
        var said = Fixtures.FromText(printed);
        var error = new ParserRegistry().Parse(said)!;

        foreach (string[] roots in new string[][] { [_temp.Path], [] })
        {
            CulpritFrameSelector.Select(error, roots);
            var fix = new PythonMainGuard().Propose(new LocalFixContext { Error = error, Output = said, SourceRoot = _temp.Path });

            Assert.NotNull(fix);
            Assert.Equal(["if __name__ == \"__main__\":", "    p = Process(target=work, args=(1,))", "    p.start()", "    p.join()"], fix.NewLines);
        }
    }
}
