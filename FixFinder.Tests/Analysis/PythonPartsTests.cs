using System.Text;
using System.Text.Json;
using FixFinder.Core;
using FixFinder.Core.Analysis.Checks;
using FixFinder.Core.Analysis.Frontends;
using FixFinder.Core.Analysis.Ir;
using FixFinder.Core.Analysis.Partitioning;
using FixFinder.Core.Analysis.Profiling;
using FixFinder.Core.Analysis.ResourceBudgets;
using FixFinder.Core.Checking;
using FixFinder.Core.Execution;
using FixFinder.Core.Http;
using FixFinder.Core.Sources;
using Xunit;

namespace FixFinder.Tests.Analysis;

/// <summary>
/// A Python file too large to read whole is read in parts: cut only between statements written directly in the file or in a
/// class, each part read with the file's own imports and class statements round it, and everything found said at the file's
/// own lines - so a part finds what the whole file finds there, and claims nothing another part shows to be wrong.
/// </summary>
public sealed class PythonPartsTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "axiom-python-parts-tests", Guid.NewGuid().ToString("N"));

    public PythonPartsTests() => Directory.CreateDirectory(_folder);

    public void Dispose()
    {
        try { Directory.Delete(_folder, recursive: true); }
        catch (IOException) { }
    }

    /// <summary>Every kind of statement, and every way a line can look like one and be part of another: in a text, a bracket, an f-string's hole, after a \.</summary>
    private const string EveryKindOfStatement = """"
        #!/usr/bin/env python3
        """The file's own text.
        def not_a_function(): pass
        """
        from __future__ import annotations
        import os, sys
        from collections import (
            OrderedDict,
            defaultdict as grouped,
        )

        LIMIT = 10
        NAMES = [
            "one",
        "two", ]
        total = 1 + \
            2

        # a comment above a decorated class
        @staticmethod
        # and one between a decorator and what it decorates
        @(lambda made: made)
        class Orders(dict,
                     metaclass=type):
            """The class's text
        class NotOne: pass
            """
            size: int = 0
            label = f"{'a' if size else "b"} {{ not a hole }} {size:>{LIMIT}} \N{DASH}"
            pattern = rf'\{size}'

            def __init__(self):
                self.count = 0
                def inside():
                    return """
        def not_this(): pass
        """
                self.inside = inside

            @property
            def big(self): return self.count > LIMIT

            class Line:
                price = 0

                async def total(self):
                    return self.price
            after = 1

        class Empty: pass
        class AlsoEmpty: count = 1; other = 2
        try:
            import json
        except ImportError:
            json = None
        finally:
            pass

        if LIMIT:
            def chosen(): return 1
        elif total:
            def chosen(): return 2
        else:
            def chosen(): return 3
        for name in NAMES: print(name)
        else: print('done')

        async def fetch(): return b'\'' + br'\''; x = 1
        with open(os.devnull) as nothing, \
             open(os.devnull) as again:
        	pass
        text = f'''
        {
            total
        }
        def not_here(): pass
        '''; more = 1
        if __name__ == "__main__":
            print(Orders().big)
        """";

    /// <summary>
    /// Says, by Python's own parser, where a file can be cut: after each statement written directly in the file or in a class,
    /// when the next starts on a line of its own - with the classes the next is in, every class outlined and every import.
    /// </summary>
    private const string CutsByPythonsParser = """
        import ast, json, sys, warnings
        warnings.simplefilter("ignore")

        def starts(statement):
            return min([statement.lineno] + [decorator.lineno for decorator in getattr(statement, "decorator_list", [])])

        def cuts_of(path):
            with open(path, encoding="utf-8-sig") as handle:
                tree = ast.parse(handle.read())
            cuts, classes, imports = [], [], []

            def read(statements, around):
                for number, statement in enumerate(statements):
                    on_a_line_of_its_own = number == 0 or statements[number - 1].end_lineno < starts(statement)
                    if number and on_a_line_of_its_own:
                        cuts.append([statements[number - 1].end_lineno, ".".join(around)])
                    if not on_a_line_of_its_own:
                        continue
                    if isinstance(statement, ast.ClassDef):
                        methods = sum(isinstance(member, (ast.FunctionDef, ast.AsyncFunctionDef)) and member.name != "__init__" for member in statement.body)
                        starts_below = statement.body[0].lineno > statement.lineno
                        classes.append([statement.name, statement.lineno, methods if starts_below else 0])
                        if starts_below:
                            read(statement.body, around + [statement.name])
                    if not around and isinstance(statement, (ast.Import, ast.ImportFrom)):
                        imports.append(statement.lineno)

            read(tree.body, [])
            return {"cuts": cuts, "classes": classes, "imports": imports}

        with open(sys.argv[2], "w", encoding="utf-8") as said:
            for path in open(sys.argv[1], encoding="utf-8").read().splitlines():
                try:
                    entry = cuts_of(path)
                except (SyntaxError, ValueError, RecursionError):
                    entry = {}
                entry["path"] = path
                said.write(json.dumps(entry) + "\n")
        """;

    private async Task<List<JsonElement>> CutsPythonSaysAsync(string python, IReadOnlyList<string> files)
    {
        var (script, listing, said) = (Path.Combine(_folder, "cuts.py"), Path.Combine(_folder, "cuts.files"), Path.Combine(_folder, "cuts.said"));
        await File.WriteAllTextAsync(script, CutsByPythonsParser);
        await File.WriteAllLinesAsync(listing, files);
        var run = await new TargetRunner().RunAsync(new TargetSpec
        {
            ExecutablePath = python, Arguments = $"-X utf8 \"{script}\" \"{listing}\" \"{said}\"", WorkingDirectory = _folder, Timeout = TimeSpan.FromMinutes(3),
        }, CancellationToken.None);
        Assert.True(run.ExitCode == 0, string.Join("\n", run.Lines.Select(line => line.Text)));
        return [.. (await File.ReadAllLinesAsync(said)).Select(line => JsonDocument.Parse(line).RootElement)];
    }

    /// <summary>What Python's parser and the outline say of a file, side by side, or null for a file Python's parser does not read.</summary>
    private static async Task<(string ByPython, string ByTheOutline)?> CutsSideBySideAsync(JsonElement byPython)
    {
        if (!byPython.TryGetProperty("cuts", out var cuts)) return null;

        // One line a part: cut at every place a cut can be made.
        var outline = await PythonFileOutline.ReadAsync(byPython.GetProperty("path").GetString()!, 1, 1, CancellationToken.None);
        var cutsFound = outline.Parts.SkipLast(1).Select((part, index) =>
            $"[{part.LastLine},{string.Join('.', part.OpenAtEnd.Select(open => outline.Classes[open].Name))}]");
        var classesFound = outline.Classes.Select(found => $"[{found.Name},{found.DeclaredOn},{found.Methods}]");

        static string Plain(JsonElement listed) => string.Join(' ', listed.EnumerateArray().Select(each => System.Text.RegularExpressions.Regex.Unescape(each.GetRawText()).Replace("\"", "").Replace(" ", ""))
            .OrderBy(each => int.Parse(each.Trim('[', ']').Split(',').First(piece => int.TryParse(piece, out _)))));
        return ($"{Plain(cuts)} | {Plain(byPython.GetProperty("classes"))} | open at the end: False",
            $"{string.Join(' ', cutsFound)} | {string.Join(' ', classesFound)} | open at the end: {outline.EndedOpen}");
    }

    [Fact]
    public async Task AFileIsCutWherePythonsOwnParserSaysOneStatementEndsAndTheNextStarts()
    {
        if (PythonFrontend.FindInterpreter() is not { } python) return;
        var file = Path.Combine(_folder, "orders.py");
        await File.WriteAllTextAsync(file, EveryKindOfStatement);

        var said = Assert.Single(await CutsPythonSaysAsync(python, [file]));
        if (await CutsSideBySideAsync(said) is not { } sideBySide) return; // Before Python 3.12, the quotes inside the f-string's hole are a mistake.

        Assert.Equal(sideBySide.ByPython, sideBySide.ByTheOutline);
        Assert.Contains("Orders.Line", sideBySide.ByTheOutline, StringComparison.Ordinal);
    }

    /// <summary>Python's own library, about a thousand files written by many hands, cut everywhere it can be: each cut is where Python's parser says one can be made.</summary>
    [Fact]
    public async Task EveryFileOfPythonsOwnLibraryIsCutWherePythonsParserSays()
    {
        if (PythonFrontend.FindInterpreter() is not { } python) return;
        var files = await LibraryFilesAsync(python);

        var different = new System.Collections.Concurrent.ConcurrentBag<string>();
        var compared = 0;
        await Parallel.ForEachAsync(await CutsPythonSaysAsync(python, files), async (said, _) =>
        {
            if (await CutsSideBySideAsync(said) is not { } sideBySide) return;
            Interlocked.Increment(ref compared);
            if (sideBySide.ByPython != sideBySide.ByTheOutline)
                different.Add($"{said.GetProperty("path").GetString()}\n  Python:  {FromTheDifference(sideBySide.ByPython, sideBySide.ByTheOutline)}\n  outline: {FromTheDifference(sideBySide.ByTheOutline, sideBySide.ByPython)}");
        });

        Assert.True(different.IsEmpty, $"{different.Count} of {compared} files:\n" + string.Join('\n', different.Take(5)));
        Assert.True(compared > 200);

        static string FromTheDifference(string said, string other)
        {
            var same = said.Zip(other).TakeWhile(pair => pair.First == pair.Second).Count();
            return said[Math.Max(0, same - 100)..Math.Min(said.Length, same + 200)];
        }
    }

    [Theory]
    [InlineData(1)]
    [InlineData(9)]
    public async Task EveryPartReadsAsPythonAndHoldsTheFunctionsTheWholeFileHoldsAtTheSameLines(int linesPerPart)
    {
        if (PythonFrontend.FindInterpreter() is not { } python) return;
        var file = Path.Combine(_folder, "orders.py");

        // Without the one line only Python 3.12 and later read.
        await File.WriteAllTextAsync(file, string.Join('\n', EveryKindOfStatement.Split('\n').Where(line => !line.Contains("not a hole", StringComparison.Ordinal))) +
                                           "\n" + ManyFunctions(60, out _));
        var whole = await PythonFrontend.ReadAsync([file], python);
        Assert.Empty(whole.Problems);

        var outline = await PythonFileOutline.ReadAsync(file, linesPerPart, PartitionedAnalysis.CharactersPerPart, CancellationToken.None);
        var programs = await ReadPartsAsync(file, outline, python);

        Assert.All(programs, read => Assert.Empty(read.Program.Problems));
        static bool Declared(IrFunction function) => function.Name != IrFunction.ModuleBody && !function.Name.StartsWith('<');
        var inParts = programs.SelectMany(read => read.Program.AllFunctions.Where(function => Declared(function) && read.Part.Holds(function.Span.Line))
            .Select(function => (function.FullName, function.Span.Line, function.Span.EndLine))).Order().ToList();
        var inTheWhole = whole.AllFunctions.Where(Declared).Select(function => (function.FullName, function.Span.Line, function.Span.EndLine)).Order().ToList();
        Assert.True(inTheWhole.Count > 60);
        Assert.Equal(inTheWhole, inParts);
    }

    private async Task<List<(FilePart Part, IrProgram Program)>> ReadPartsAsync(string file, FileOutline outline, string python)
    {
        var lines = await File.ReadAllLinesAsync(file);
        var parts = new Dictionary<string, FilePart>(StringComparer.OrdinalIgnoreCase);
        foreach (var plan in outline.Parts)
        {
            var part = outline.PartOf(plan, lines[(plan.FirstLine - 1)..plan.LastLine]);
            var partFile = Path.GetFullPath(Path.Combine(Directory.CreateDirectory(Path.Combine(_folder, $"part-{plan.Number}")).FullName, Path.GetFileName(file)));
            await File.WriteAllTextAsync(partFile, string.Join('\n', part.Written()) + "\n");
            parts[partFile] = part;
        }

        var programs = await PythonFrontend.ReadPartsAsync([.. parts.Keys], python, path => (Path.GetFullPath(file), parts[path].FileLineOf), StageClock.None, "");
        return [.. parts.Select(entry => (entry.Value, programs[entry.Key]))];
    }

    /// <summary>Many small functions, each with a different number in it, and one dividing by zero, whose line is given back.</summary>
    private static string ManyFunctions(int count, out int divisionByZeroLine)
    {
        var code = new StringBuilder("import math\n\n\n");
        var line = 4;
        divisionByZeroLine = 0;
        for (var function = 0; function < count; function++)
        {
            code.Append($"def work{function}(x):\n    y = x + {function}\n");
            line += 2;
            if (function == count * 3 / 4)
            {
                code.Append("    zero = 0\n    y = y / zero\n");
                divisionByZeroLine = line + 1;
                line += 2;
            }

            code.Append("    return math.floor(y * 2)\n\n\n");
            line += 3;
        }

        return code.ToString();
    }

    private static LargeFileBudget InPartsOfAThousandLines => new() { Profile = ResourceProfile.Custom, LinesPerPart = 1_000, PartsAtOnce = 4 };

    private static Task<PartsRead> InPartsAsync(string file, string python) =>
        PartitionedAnalysis.ReadAsync(file, InPartsOfAThousandLines, new PythonPartsReader(python), null, PartitionedAnalysis.ReportedUncompiled, null, null, CancellationToken.None);

    [Fact]
    public async Task ReadInPartsAMistakeIsFoundAtTheFilesOwnLine()
    {
        if (PythonFrontend.FindInterpreter() is not { } python) return;
        var file = Path.Combine(_folder, "orders.py");
        await File.WriteAllTextAsync(file, ManyFunctions(2_000, out var divisionByZeroLine));

        var read = await InPartsAsync(file, python);

        Assert.True(read.Parts > 5);
        var division = Assert.Single(read.Findings, finding => finding.RuleId == "analysis-division-by-zero");
        Assert.Equal(divisionByZeroLine, division.Line);
        Assert.Equal(Path.GetFullPath(file), division.File);
        Assert.Empty(read.Problems);
        var lines = read.Lines.ToString("N0", System.Globalization.CultureInfo.InvariantCulture);
        Assert.Contains($"{lines} of its {lines} lines were read", read.FilesSaid, StringComparison.Ordinal);
        Assert.Contains("logic checks for Python read each", string.Join('\n', read.LogicChecksSaid), StringComparison.Ordinal);
        Assert.DoesNotContain("Java", string.Join('\n', [read.FilesSaid, .. read.LogicChecksSaid, .. read.ValuesSaid, .. read.NotFollowedSaid]), StringComparison.Ordinal);
    }

    /// <summary>
    /// A mistake in how a file is written stops Python at its line, whether it is reading the file or one of its parts: a check
    /// that does both says it once, on its line, and what the other parts hold is still found.
    /// </summary>
    [Fact]
    public async Task AMistakeInHowAFileReadInPartsIsWrittenIsSaidOnce()
    {
        if (PythonFrontend.FindInterpreter() is null) return;
        var code = ManyFunctions(26_000, out var divisionByZeroLine);
        var noColonOn = code.Count(character => character == '\n') + 1;
        var file = Path.Combine(_folder, "orders.py");
        await File.WriteAllTextAsync(file, code + "def last(x)\n    return x\n");
        Assert.True(new FileInfo(file).Length > 1024 * 1024);
        var launch = TargetFactory.FromFile(file);
        Assert.True(launch.Ok, launch.Problem);

        using var http = new FixFinderHttpClient();
        var checker = new ProgramChecker(http, new FixSourceRegistry())
        {
            Language = CodeLanguage.Of(file)!,
            LargeFiles = new LargeFileBudget { Profile = ResourceProfile.Custom, ReadPythonInPartsFromMB = 1, LinesPerPart = 20_000, PartsAtOnce = 2 },
        };
        var report = await checker.CheckCodeAsync(launch);

        Assert.Contains(report.Notes, note => note.StartsWith("orders.py was read in ", StringComparison.Ordinal));
        Assert.Equal(noColonOn, Assert.Single(report.Findings, finding => finding.Kind == FindingKind.Syntax).Line);
        Assert.Equal(divisionByZeroLine, Assert.Single(report.Findings, finding => finding.RuleId == "analysis-division-by-zero").Line);
        Assert.Contains(report.Coverage.NotLookedFor, said => said.Contains("through 1 part of orders.py: it could not be read", StringComparison.Ordinal));
    }

    /// <summary>A file whose first lines and last lines are far apart, with small functions between them: what is at the top and at the bottom is in different parts.</summary>
    private static string FarApart(string top, string bottom, out int bottomsFirstLine)
    {
        var code = new StringBuilder(top);
        for (var function = 0; function < 1_500; function++) code.Append($"def work{function}(x):\n    return x + {function}\n\n");
        bottomsFirstLine = code.ToString().Count(character => character == '\n') + 1;
        return code.Append(bottom).ToString();
    }

    private static async Task<List<int>> DivisionsByZeroReadWholeAsync(string file, string python) =>
        [.. AbstractChecks.Run(await PythonFrontend.ReadAsync([file], python), new SourceText())
            .Where(found => found.CheckId == "analysis-division-by-zero").Select(found => found.Span.Line).Order()];

    private static List<int> DivisionsByZeroIn(PartsRead read) =>
        [.. read.Findings.Where(finding => finding.RuleId == "analysis-division-by-zero").Select(finding => finding.Line ?? 0).Order()];

    /// <summary>
    /// What a function gives back is known to the calls other parts make to it, when its name can stand for nothing else in the
    /// file. Whatever the file does with the name, the parts find what the whole file finds.
    /// </summary>
    [Theory]
    [InlineData("def per_box():\n    return 0\n\n", true)]
    [InlineData("def per_box():\n    return 4\n\n", false)]
    [InlineData("def per_box():\n    return 0\n\n\ndef per_box():\n    return 4\n\n", false)]
    [InlineData("def per_box():\n    return 0\n\n\nper_box = len\n", false)]
    [InlineData("def per_box():\n    return 0\n\n\ndef change():\n    global per_box\n    per_box = max\n\n", false)]
    [InlineData("def per_box():\n    return 0\n\n\nif len('a'):\n    from math import floor as per_box\n", false)]
    [InlineData("def per_box():\n    return 0\n\n\nfor per_box in (max, min):\n    pass\n", false)]
    [InlineData("class Shop:\n    def per_box(self):\n        return 0\n\n", false)]
    public async Task ACallToAFunctionInAnotherPartKnowsWhatItGivesBackOnlyWhenItsNameStandsForNothingElse(string top, bool dividesByZero)
    {
        if (PythonFrontend.FindInterpreter() is not { } python) return;
        var file = Path.Combine(_folder, "shop.py");
        await File.WriteAllTextAsync(file, FarApart(top, "def boxes(items):\n    each = per_box()\n    return items / each\n", out var bottomsFirstLine));

        var whole = await DivisionsByZeroReadWholeAsync(file, python);
        var read = await InPartsAsync(file, python);

        Assert.Equal(dividesByZero ? [bottomsFirstLine + 2] : [], whole);
        Assert.Equal(whole, DivisionsByZeroIn(read));
    }

    /// <summary>
    /// A function in another part that always raises never comes back to the call, so what follows is not reached with the 0 it
    /// was called for. One that can come back - by a return, by what decorates it, or in a class made from this one - does.
    /// </summary>
    [Theory]
    [InlineData("def refuse():\n    log = 'none'\n    raise ValueError(log)\n\n", false)]
    [InlineData("def refuse():\n    if len('a'):\n        raise ValueError('none')\n    else:\n        raise TypeError('none')\n\n", false)]
    [InlineData("def refuse():\n    if len('a'):\n        print('a')\n        raise ValueError('none')\n    elif len('b'):\n        if len('c'):\n            raise KeyError('c')\n        else:\n            raise KeyError('b')\n    else:\n        raise TypeError('none')\n\n", false)]
    [InlineData("def refuse():\n    if len('a'):\n        print('a')\n    else:\n        raise TypeError('none')\n\n", true)]
    [InlineData("def refuse():\n    if len('a'):\n        raise ValueError('none')\n    elif len('b'):\n        raise TypeError('none')\n\n", true)]
    [InlineData("def refuse():\n    if len('a'):\n        raise ValueError('none')\n    else:\n        raise TypeError('none')\n    print('b')\n\n", false)]
    [InlineData("def refuse():\n    if len('a'):\n        return 1\n    raise ValueError('none')\n\n", true)]
    [InlineData("def refuse():\n    if len('a'): return 1\n    raise ValueError('none')\n\n", true)]
    [InlineData("def refuse():\n    if len('a'):\n        raise ValueError('none')\n\n", true)]
    [InlineData("def refuse():\n    try:\n        raise ValueError('none')\n    except ValueError:\n        pass\n\n", true)]
    [InlineData("def refuse():\n    raise NotImplementedError\n\n", true)]
    [InlineData("import sys\n\n\ndef refuse(why=''):\n    print('none')\n    if why:\n        print(why)\n    sys.exit(2)\n\n", false)]
    [InlineData("import sys\n\n\ndef refuse():\n    if len('a'):\n        sys.exit(2)\n\n", true)]
    [InlineData("def quiet(function):\n    return lambda: None\n\n\n@quiet\ndef refuse():\n    raise ValueError('none')\n\n", true)]
    public async Task ACallToAFunctionInAnotherPartThatAlwaysRaisesIsTheEndOfTheWay(string top, bool dividesByZero)
    {
        if (PythonFrontend.FindInterpreter() is not { } python) return;
        const string call = "def share(total, count):\n    if count == 0:\n        refuse()\n    return total / count\n";
        var file = Path.Combine(_folder, "shop.py");
        await File.WriteAllTextAsync(file, FarApart(top, call, out var callsFirstLine));

        Assert.Equal(dividesByZero ? [callsFirstLine + 3] : [], await DivisionsByZeroReadWholeAsync(file, python));
        Assert.Equal(dividesByZero ? [callsFirstLine + 3] : [], DivisionsByZeroIn(await InPartsAsync(file, python)));
    }

    /// <summary>The same of a method of the class a part goes on with, and of the only one that is kept of it: its class's statement.</summary>
    [Fact]
    public async Task AMethodInAnotherPartThatAlwaysRaisesIsTheEndOfTheWay()
    {
        if (PythonFrontend.FindInterpreter() is not { } python) return;
        static string Methods(int from) => string.Concat(Enumerable.Range(from, 750).Select(number => $"    def work{number}(self, x):\n        return x + {number}\n\n"));
        var code = "class Shop:\n    def refuse(self):\n        raise ValueError('none')\n\n    def note(self):\n        print('none')\n\n" + Methods(0) + Methods(750) +
                   "    def share(self, total, count):\n        if count == 0:\n            self.refuse()\n        return total / count\n\n" +
                   "    def split(self, total, count):\n        if count == 0:\n            self.note()\n        return total / count\n";
        var file = Path.Combine(_folder, "shop.py");
        await File.WriteAllTextAsync(file, code);

        var read = await InPartsAsync(file, python);
        Assert.True(read.Parts > 1);
        Assert.Equal([code.Count(character => character == '\n')], DivisionsByZeroIn(read));
    }

    /// <summary>A part that holds one function of a name does not take a call to run it when another part gives the name to something else.</summary>
    [Theory]
    [InlineData("def per_box():\n    return 4\n\n")]
    [InlineData("per_box = len\n")]
    [InlineData("class Late:\n    def go(self):\n        global per_box\n        per_box = max\n\n")]
    [InlineData("try:\n    from shapes import *\nexcept ImportError:\n    pass\n")]
    [InlineData("from shapes import *\n")]
    public async Task ANameBoundAgainInAnotherPartIsNotTakenForTheFunctionThisPartHolds(string boundAgain)
    {
        if (PythonFrontend.FindInterpreter() is not { } python) return;
        var file = Path.Combine(_folder, "shop.py");
        const string dividesByWhatItGivesBack = "def per_box():\n    return 0\n\n\ndef boxes(items):\n    each = per_box()\n    return items / each\n\n\n";
        await File.WriteAllTextAsync(file, FarApart(dividesByWhatItGivesBack, boundAgain, out _));

        Assert.Empty(await DivisionsByZeroReadWholeAsync(file, python));
        Assert.Empty(DivisionsByZeroIn(await InPartsAsync(file, python)));
    }

    /// <summary>A mistake in how the code is written is said once, at the file's own line, by the name of Python's own error - whatever it does to the lines after it.</summary>
    [Theory]
    [InlineData("def broken(x):\n    return (x +\n\n", 2)]
    [InlineData("def broken(x)\n    return x\n\n", 1)]
    [InlineData("def broken(x):\n  return x\n    y = 1\n\n", 3)]
    [InlineData("LABEL = \"never closed\nSIZE = 1\n", 1)]
    public async Task AMistakeInHowTheCodeIsWrittenIsSaidOnceAtItsOwnLine(string mistake, int lineOfIt)
    {
        if (PythonFrontend.FindInterpreter() is not { } python) return;
        var after = new StringBuilder(mistake);
        for (var function = 0; function < 1_500; function++) after.Append($"def later{function}(x):\n    return x + {function}\n\n");
        var file = Path.Combine(_folder, "orders.py");
        await File.WriteAllTextAsync(file, FarApart("", after.ToString(), out var firstLineOfIt));

        var whole = await PythonFrontend.ReadAsync([file], python);
        var read = await InPartsAsync(file, python);

        var problem = Assert.Single(read.Problems);
        Assert.Equal(firstLineOfIt + lineOfIt - 1, problem.Line);
        Assert.Contains($"line {problem.Line}: ", Assert.Single(whole.Problems), StringComparison.Ordinal);
        Assert.Matches("^(SyntaxError|IndentationError): ", problem.Message);
        Assert.True(read.Parts > 5, $"{read.Parts} parts: what was left open must not have the rest of the file read as inside it.");
    }

    [Fact]
    public async Task ALargePythonFileIsCheckedInPartsWithEachFixCompiledInThePartItIsIn()
    {
        if (PythonFrontend.FindInterpreter() is null) return;
        var code = ManyFunctions(16_000, out _) + "def same(typed):\n    return typed is \"yes\"\n";
        var file = Path.Combine(_folder, "orders.py");
        await File.WriteAllTextAsync(file, code);
        Assert.True(new FileInfo(file).Length > 1024 * 1024);
        var launch = TargetFactory.FromFile(file);
        Assert.True(launch.Ok, launch.Problem);

        using var http = new FixFinderHttpClient();
        var checker = new ProgramChecker(http, new FixSourceRegistry())
        {
            Language = CodeLanguage.Of(file)!,
            LargeFiles = new LargeFileBudget { Profile = ResourceProfile.Custom, ReadPythonInPartsFromMB = 1, LinesPerPart = 20_000, PartsAtOnce = 2 },
        };
        var report = await checker.CheckCodeAsync(launch);

        var note = Assert.Single(report.Notes, said => said.StartsWith("orders.py was read in ", StringComparison.Ordinal));
        Assert.Contains("compiled, up to ", note, StringComparison.Ordinal);
        Assert.Contains("in a copy of the part it is in", note, StringComparison.Ordinal);
        var comparedByIdentity = Assert.Single(report.Findings, finding => finding.Line == code.Count(character => character == '\n') && finding.Fix is not null);
        Assert.Equal(StageResult.Passed, comparedByIdentity.Verified.ResultOf(VerificationStage.Compiled));
        Assert.Contains(report.Findings, finding => finding.RuleId == "analysis-division-by-zero");
    }

    /// <summary>
    /// Python's own library, each file cut after every statement: what the logic checks say of a part, its whole file says
    /// there too - or, for a claim turning on a name no other line holds, another line holds it, and nothing is said.
    /// </summary>
    [Fact]
    public async Task ThePartsOfPythonsLibraryAreSaidNothingOfThatTheirWholeFileIsNot()
    {
        if (PythonFrontend.FindInterpreter() is not { } python) return;
        var onlyInParts = new System.Collections.Concurrent.ConcurrentBag<string>();
        await Parallel.ForEachAsync((await LibraryFilesAsync(python)).Where(file => new FileInfo(file).Length < 200_000), async (file, stop) =>
        {
            var whole = FixFinder.Core.Logic.LogicPatterns.Scan(FixFinder.Core.LocalFixes.SourceFile.Read(file)!).Select(found => (found.PatternId, found.Line)).ToHashSet();
            var outline = await PythonFileOutline.ReadAsync(file, 1, PartitionedAnalysis.CharactersPerPart, stop);
            var lines = await File.ReadAllLinesAsync(file, stop);
            var folder = Directory.CreateDirectory(Path.Combine(_folder, Guid.NewGuid().ToString("N"))).FullName;
            var partFile = Path.Combine(folder, Path.GetFileName(file));
            foreach (var plan in outline.Parts)
            {
                var part = outline.PartOf(plan, lines[(plan.FirstLine - 1)..plan.LastLine]);
                await File.WriteAllTextAsync(partFile, string.Join('\n', part.Written()) + "\n", stop);
                foreach (var found in FixFinder.Core.Logic.LogicPatterns.Scan(FixFinder.Core.LocalFixes.SourceFile.ReadOnce(partFile)!))
                {
                    var line = part.FileLineOf(found.Line);
                    if (!part.Holds(line) || whole.Contains((found.PatternId, line)) || SaidOnceAFile.Contains(found.PatternId)) continue;
                    var outside = lines.Where((_, at) => at + 1 < plan.FirstLine || at + 1 > plan.LastLine).ToList();
                    if (found.NamedOnNoOtherLine.Any(name => outside.Any(other => System.Text.RegularExpressions.Regex.IsMatch(other, $@"(?<!\w){name}(?!\w)")))) continue;
                    onlyInParts.Add($"{found.PatternId} {file}:{line} {found.Message}");
                }
            }
        });

        Assert.True(onlyInParts.IsEmpty, $"{onlyInParts.Count}:\n" + string.Join('\n', onlyInParts.Order().Take(20)));
    }

    /// <summary>The checks that say a thing of the first line it is true of in a file, and so of the first in each part.</summary>
    private static readonly HashSet<string> SaidOnceAFile = ["logic-python-shadowed-builtin"];

    private async Task<List<string>> LibraryFilesAsync(string python)
    {
        var asked = await new TargetRunner().RunAsync(new TargetSpec
        {
            ExecutablePath = python, Arguments = "-c \"import sysconfig; print(sysconfig.get_paths()['stdlib'])\"", WorkingDirectory = _folder, Timeout = TimeSpan.FromSeconds(30),
        }, CancellationToken.None);
        var library = asked.Lines.Select(line => line.Text.Trim()).FirstOrDefault(Directory.Exists);
        Assert.NotNull(library);
        List<string> files = [.. Directory.EnumerateFiles(library, "*.py", SearchOption.AllDirectories).Where(file => new FileInfo(file).Length < 2 * 1024 * 1024).Order(StringComparer.Ordinal)];
        Assert.True(files.Count > 200);
        return files;
    }

    /// <summary>Everything the checks and the analyses find in a file read in parts of 60 lines, the file read as one part finds.</summary>
    [Fact]
    public async Task WhatIsFoundInPartsOfPythonsLibraryIsFoundInTheWholeFile()
    {
        if (PythonFrontend.FindInterpreter() is not { } python) return;
        var files = (await LibraryFilesAsync(python)).Where(file => new FileInfo(file).Length is > 8_000 and < 60_000).ToList();
        files = [.. files.Where((_, at) => at % Math.Max(1, files.Count / 48) == 0)];

        async Task<PartsRead> ReadInPartsOfAsync(string file, int lines) =>
            await PartitionedAnalysis.ReadAsync(file, new LargeFileBudget { Profile = ResourceProfile.Custom, LinesPerPart = lines, PartsAtOnce = 2 }, new PythonPartsReader(python),
                null, PartitionedAnalysis.ReportedUncompiled, null, null, CancellationToken.None);
        var onlyInParts = new System.Collections.Concurrent.ConcurrentBag<string>();
        await Parallel.ForEachAsync(files, new ParallelOptions { MaxDegreeOfParallelism = Math.Max(1, Environment.ProcessorCount / 3) }, async (file, _) =>
        {
            var (whole, parts) = (await ReadInPartsOfAsync(file, 1_000_000), await ReadInPartsOfAsync(file, 60));
            Assert.Equal(whole.Problems.Count, parts.Problems.Count);
            var foundWhole = whole.Findings.Select(found => (found.RuleId, found.Line)).ToHashSet();
            foreach (var found in parts.Findings.Where(found => !foundWhole.Contains((found.RuleId, found.Line)) && !SaidOnceAFile.Contains(found.RuleId)))
                onlyInParts.Add($"{found.RuleId} {file}:{found.Line} {found.Title}");
        });

        Assert.True(onlyInParts.IsEmpty, $"{onlyInParts.Count}:\n" + string.Join('\n', onlyInParts.Order().Take(30)));
    }

    /// <summary>
    /// A search on every pass is slow in a list and quick in a set, and which it is may be written in another part: nothing is
    /// said of it then, and the report says so. A name no part gives a value is still said to be one Axiom cannot see.
    /// </summary>
    [Fact]
    public async Task ASearchOfWhatAnotherPartDefinesIsCountedAndNotSaid()
    {
        if (PythonFrontend.FindInterpreter() is not { } python) return;
        var filler = string.Concat(Enumerable.Range(0, 120).Select(number => $"def filler_{number}(value):\n    return value + {number}\n\n\n"));
        var code = "KNOWN = {'a', 'b'}\nEXTRA = KNOWN | {'c'}\n\n\n" + filler +
                   "def counted(words, others, wide):\n    kept = 0\n    allowed = EXTRA if wide else KNOWN\n    for word in words:\n        if word in KNOWN:\n            kept += 1\n" +
                   "        if word in others:\n            kept += 1\n        if word in allowed:\n            kept += 1\n    return kept\n";
        var file = Path.Combine(_folder, "words.py");
        await File.WriteAllTextAsync(file, code);

        var read = await PartitionedAnalysis.ReadAsync(file, new LargeFileBudget { Profile = ResourceProfile.Custom, LinesPerPart = 60, PartsAtOnce = 2 },
            new PythonPartsReader(python), null, PartitionedAnalysis.ReportedUncompiled, null, null, CancellationToken.None);

        Assert.True(read.Parts > 1);
        var searched = Assert.Single(read.Findings, finding => finding.RuleId == "analysis-repeated-search");
        Assert.Equal(code.Split('\n').ToList().FindIndex(line => line.Contains("in others:")) + 1, searched.Line);
        Assert.Contains(read.NotFollowedSaid, said => said.StartsWith("2 possible slow searches in words.py were left out", StringComparison.Ordinal));
    }

    /// <summary>A Python file is read in parts from the size set for Python, a Java file from the size set for Java, and a notebook's script never.</summary>
    [Fact]
    public async Task EachLanguageIsReadInPartsFromTheSizeSetForIt()
    {
        var budget = new LargeFileBudget { ReadInPartsFromMB = 2, ReadPythonInPartsFromMB = 1 };
        async Task<string> OfABitOverOneMegabyte(string name)
        {
            var file = Path.Combine(_folder, name);
            await File.WriteAllBytesAsync(file, new byte[1024 * 1024 + 1]);
            return file;
        }

        Assert.True(PartitionedAnalysis.ReadsInParts(await OfABitOverOneMegabyte("big.py"), budget));
        Assert.False(PartitionedAnalysis.ReadsInParts(await OfABitOverOneMegabyte("Big.java"), budget));
        Assert.False(PartitionedAnalysis.ReadsInParts(await OfABitOverOneMegabyte("big" + NotebookScript.ScriptEnding), budget));
        Assert.False(PartitionedAnalysis.ReadsInParts(await OfABitOverOneMegabyte("big.js"), budget));
        Assert.True(LargeFileBudget.Default.ReadPythonInPartsFromMB <= LargeFileBudget.Default.ReadInPartsFromMB);
    }
}
