using System.Diagnostics;
using System.Reflection;
using System.Text;
using FixFinder.Core.Analysis.Ir;
using FixFinder.Core.Analysis.Recognition;
using FixFinder.Core.Analysis.ResourceBudgets;
using FixFinder.Core.Analysis.Scheduling;
using FixFinder.Core.Analysis.SourceIndexing;
using FixFinder.Core.Checking;
using FixFinder.Core.Engine;
using FixFinder.Core.LocalFixes;
using FixFinder.Core.Logic;
using Xunit;

namespace FixFinder.Tests.Analysis;

/// <summary>
/// A file past 2 MB is read and checked like any other - no longer passed over whole - its checks sharing out their time,
/// and what they could not finish said; the pieces that make that so, each on its own.
/// </summary>
public sealed class LargeFileTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "axiom-large-file-tests", Guid.NewGuid().ToString("N"));

    public LargeFileTests() => Directory.CreateDirectory(_folder);

    public void Dispose()
    {
        try { Directory.Delete(_folder, recursive: true); }
        catch (IOException) { }
    }

    /// <summary>A Java class of many small methods, past 2 MB, with one string compared by == on a line given back.</summary>
    private string LargeJavaFile(out int lineOfTheMistake)
    {
        var code = new StringBuilder("public class Big {\n");
        var line = 2;
        lineOfTheMistake = 0;
        for (var method = 0; code.Length < 2_400_000; method++)
        {
            code.Append($"    static int work{method}(int n) {{\n        int total = n + {method};\n        return total * 2;\n    }}\n");
            line += 4;
            if (method != 9_000) continue;
            code.Append("    static boolean same(String typed) {\n        return typed == \"yes\";\n    }\n");
            lineOfTheMistake = line + 1;
            line += 3;
        }

        code.Append("}\n");
        var path = Path.Combine(_folder, "Big.java");
        File.WriteAllText(path, code.ToString());
        return path;
    }

    [Fact]
    public void AFilePastTwoMegabytesIsReadWhole()
    {
        var path = LargeJavaFile(out _);

        var source = SourceFile.Read(path);

        Assert.NotNull(source);
        Assert.True(source.ByteLength > SourceFile.LargeFrom);
        Assert.True(source.IsLarge);
        Assert.Equal(File.ReadAllLines(path).Length, source.Count);
    }

    [Fact]
    public void AFileReadAgainUnchangedGivesBackTheSameLines()
    {
        var path = Path.Combine(_folder, "same.py");
        File.WriteAllText(path, "x = 1\nprint(x)\n");

        var first = SourceFile.Read(path);
        var second = SourceFile.Read(path);

        Assert.Same(first, second);
        Assert.Equal(first!.ContentHash, second!.ContentHash);
    }

    [Fact]
    public void AFileChangedSinceItWasReadIsReadAgain()
    {
        var path = Path.Combine(_folder, "changed.py");
        File.WriteAllText(path, "x = 1\n");
        var before = SourceFile.Read(path);

        File.WriteAllText(path, "x = 2\n");
        var after = SourceFile.Read(path);

        Assert.NotSame(before, after);
        Assert.Equal("x = 2", after!.Lines[0]);
    }

    [Fact]
    public void AFilePastTheLargestReadIsStillPassedOver()
    {
        var path = Path.Combine(_folder, "dump.txt.py");
        using (var stream = File.Create(path)) stream.SetLength(SourceFile.LargestRead + 1);

        Assert.Null(SourceFile.Read(path));
    }

    [Fact]
    public void ALargeFilesLogicChecksFindWhatTheyWouldInASmallOne()
    {
        var path = LargeJavaFile(out var lineOfTheMistake);
        var source = SourceFile.Read(path)!;

        var scan = LogicPatterns.ScanCounted(source, budget: new LargeFileBudget { MaxConcurrentUnits = 2, MaxUnitTimeSeconds = 600 });

        Assert.True(scan.Large);
        Assert.Contains(scan.Findings, finding => finding.PatternId == "logic-java-string-equals" && finding.Line == lineOfTheMistake);
        Assert.Empty(scan.OutOfTime);
    }

    [Fact]
    public void ALargeFilesChecksReportInTheSameOrderWhateverFinishesFirst()
    {
        var path = LargeJavaFile(out _);
        var source = SourceFile.Read(path)!;

        var oneAtATime = LogicPatterns.ScanCounted(source, budget: new LargeFileBudget { MaxConcurrentUnits = 1, MaxUnitTimeSeconds = 600 });
        var severalAtOnce = LogicPatterns.ScanCounted(source, budget: new LargeFileBudget { MaxConcurrentUnits = 4, MaxUnitTimeSeconds = 600 });

        Assert.Equal(oneAtATime.Findings.Select(finding => (finding.PatternId, finding.Line)), severalAtOnce.Findings.Select(finding => (finding.PatternId, finding.Line)));
    }

    [Fact]
    public void TheSchedulerGivesBackOutcomesInTheOrderTheWorkWasGiven()
    {
        var units = Enumerable.Range(0, 12)
            .Select(number => new WorkUnit<int>($"unit {number}", number % 3, _ =>
            {
                Thread.Sleep((12 - number) * 5);
                return number * 10;
            }))
            .ToList();

        var outcomes = new UnitScheduler { MostAtOnce = 4 }.Run(units);

        Assert.Equal(Enumerable.Range(0, 12).Select(number => number * 10), outcomes.Select(outcome => outcome.Result));
        Assert.All(outcomes, outcome => Assert.Equal(UnitEnd.Finished, outcome.End));
    }

    [Fact]
    public void TheSchedulerNeverRunsMoreAtOnceThanAllowed()
    {
        var running = 0;
        var mostSeen = 0;
        var units = Enumerable.Range(0, 20)
            .Select(number => new WorkUnit<int>($"unit {number}", 0, _ =>
            {
                var now = Interlocked.Increment(ref running);
                InterlockedMax(ref mostSeen, now);
                Thread.Sleep(20);
                Interlocked.Decrement(ref running);
                return number;
            }))
            .ToList();

        new UnitScheduler { MostAtOnce = 3 }.Run(units);

        Assert.InRange(mostSeen, 1, 3);
    }

    private static void InterlockedMax(ref int target, int value)
    {
        int before;
        do before = Volatile.Read(ref target);
        while (value > before && Interlocked.CompareExchange(ref target, value, before) != before);
    }

    [Fact]
    public void WorkStillGoingWhenItsTimeRunsOutIsLeftOutAndNamed()
    {
        using var release = new ManualResetEventSlim();
        var units = new List<WorkUnit<int>>
        {
            new("quick", 0, _ => 1),
            new("stuck", 0, stop =>
            {
                release.Wait(TimeSpan.FromSeconds(30));
                return 2;
            }),
        };
        var clock = Stopwatch.StartNew();

        var outcomes = new UnitScheduler { MostAtOnce = 2, MostTimeEach = TimeSpan.FromMilliseconds(300) }.Run(units);
        release.Set();

        Assert.Equal(UnitEnd.Finished, outcomes[0].End);
        Assert.Equal(UnitEnd.RanOutOfTime, outcomes[1].End);
        Assert.Equal("stuck", outcomes[1].Id);
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(20));
    }

    [Fact]
    public void WorkThatThrowsIsKeptApartFromTheRest()
    {
        var units = new List<WorkUnit<int>>
        {
            new("throws", 0, _ => throw new InvalidOperationException("broken check")),
            new("fine", 0, _ => 7),
        };

        var outcomes = new UnitScheduler { MostAtOnce = 2 }.Run(units);

        Assert.Equal(UnitEnd.Failed, outcomes[0].End);
        Assert.Equal("broken check", outcomes[0].Why);
        Assert.Equal(7, outcomes[1].Result);
    }

    [Fact]
    public void CancellingStartsNothingMore()
    {
        using var stop = new CancellationTokenSource();
        stop.Cancel();
        var started = 0;
        var units = Enumerable.Range(0, 5).Select(number => new WorkUnit<int>($"unit {number}", 0, _ => Interlocked.Increment(ref started))).ToList();

        var outcomes = new UnitScheduler { MostAtOnce = 2 }.Run(units, stop.Token);

        Assert.Equal(0, started);
        Assert.All(outcomes, outcome => Assert.Equal(UnitEnd.Cancelled, outcome.End));
    }

    [Fact]
    public void TheIndexFindsEachLineByItsOffsetAndBack()
    {
        var path = Path.Combine(_folder, "crlf.py");
        File.WriteAllBytes(path, Encoding.UTF8.GetBytes("a = 1\r\nnamé = 'é'\r\nprint(a)\r\n"));
        var source = SourceFile.Read(path)!;

        var index = SourceIndex.Of(source);

        Assert.Equal("\r\n", index.LineEnding);
        Assert.Equal(3, index.LineCount);
        Assert.Equal(0, index.OffsetOf(1));
        Assert.Equal(7, index.OffsetOf(2));
        Assert.Equal(7 + "namé = 'é'".Length + 2, index.OffsetOf(3));
        Assert.Equal((2, 4), index.PositionOf(index.OffsetOf(2, 4)));
        Assert.Equal(-1, index.OffsetOf(4));
        Assert.True(index.ByteLength > index.TextLength - 2);
    }

    [Fact]
    public void TheIndexHoldsEachFunctionAsAUnitWithItsOwnHash()
    {
        var path = Path.Combine(_folder, "units.py");
        File.WriteAllText(path, "def first(a):\n    return a\n\n\ndef second(b):\n    return b * 2\n");
        var source = SourceFile.Read(path)!;
        IrFunction Function(string name, int line, int endLine) =>
            new(new SourceSpan(path, line, 0, endLine), name, null, [new IrParameter(SourceSpan.None, "a", IrType.Unknown)], IrType.Unknown, []);
        var program = new IrProgram(SourceLanguage.Python, [path], [], [Function("first", 1, 2), Function("second", 5, 6)], []);

        var index = SourceIndex.Of(source, program);

        Assert.Equal(["units.py#first", "units.py#second"], index.Units.Select(unit => unit.UnitId));
        Assert.Equal(UnitKind.Function, index.Units[0].Kind);
        Assert.NotEqual(index.Units[0].ContentHash, index.Units[1].ContentHash);
        Assert.Equal("second", index.UnitAt(6)!.SymbolId);
        Assert.Null(index.UnitAt(3));
    }

    [Fact]
    public void ABudgetOutsideItsRangesIsPutBackToTheDefaults()
    {
        var defaults = LargeFileBudget.Default;

        var mended = new LargeFileBudget { MaxConcurrentUnits = 0, MaxUnitTimeSeconds = 1, MaxAnalysisMemoryMB = 10, MaxSolverWork = 5 }.WithinRanges();

        Assert.Equal(defaults.MaxConcurrentUnits, mended.MaxConcurrentUnits);
        Assert.Equal(defaults.MaxUnitTimeSeconds, mended.MaxUnitTimeSeconds);
        Assert.Equal(defaults.MaxAnalysisMemoryMB, mended.MaxAnalysisMemoryMB);
        Assert.Equal(defaults.MaxSolverWork, mended.MaxSolverWork);
    }

    [Fact]
    public void TheBudgetChosenIsKeptWithThePreferences()
    {
        var file = Path.Combine(_folder, "preferences.json");
        var preferences = new Preferences { LargeFiles = new LargeFileBudget { MaxConcurrentUnits = 3, MaxUnitTimeSeconds = 120, MaxAnalysisMemoryMB = 1024, MaxSolverWork = 4_000_000 } };

        Assert.True(preferences.Save(file));
        var loaded = Preferences.Load(file);

        Assert.Equal(3, loaded.LargeFiles.MaxConcurrentUnits);
        Assert.Equal(120, loaded.LargeFiles.MaxUnitTimeSeconds);
        Assert.Equal(1024, loaded.LargeFiles.MaxAnalysisMemoryMB);
        Assert.Equal(4_000_000, loaded.LargeFiles.MaxSolverWork);
    }

    [Fact]
    public void OnlyALargeFileIsGivenALineSayingHowFarItsPathsWereFollowed()
    {
        var large = LargeJavaFile(out _);
        var small = Path.Combine(_folder, "small.py");
        File.WriteAllText(small, "print(1)\n");
        var program = new IrProgram(SourceLanguage.Java, [large], [], [], []);
        var following = new FixFinder.Core.Analysis.Checks.PathFollowing { Functions = 40 };

        Assert.Null(Coverage.DeepAnalysisSaid(following, program, [small]));
        Assert.Equal("Deep analysis coverage of Big.java: 40 functions and blocks of top-level code were read; none of them holds a possible mistake or " +
                     "a step that can fail, so no paths needed following.", Coverage.DeepAnalysisSaid(following, program, [large]));
    }

    /// <summary>
    /// The pairs of functions named to undo each other are now looked up by name rather than asked of every pair; for any
    /// set of names the pairs found are the same, in the same order, as asking every pair.
    /// </summary>
    [Fact]
    public void FunctionsNamedToUndoEachOtherArePairedAsAskingEveryPairWould()
    {
        var recognition = typeof(AlgorithmRecognition);
        var possiblePartners = recognition.GetMethod("PossiblePartners", BindingFlags.NonPublic | BindingFlags.Static)!;
        var undoing = recognition.GetMethod("Undoing", BindingFlags.NonPublic | BindingFlags.Static)!;
        string[] words = ["encrypt", "decrypt", "encode", "decode", "to", "from", "int", "roman", "message", "pack", "unpack", "json", "text"];
        var random = new Random(20261221);

        for (var trial = 0; trial < 300; trial++)
        {
            var names = Enumerable.Range(0, random.Next(2, 14))
                .Select(_ => (random.Next(4) == 0 ? "_" : "") + string.Join("_", Enumerable.Range(0, random.Next(1, 4)).Select(_ => words[random.Next(words.Length)])))
                .Distinct()
                .ToList();
            var functions = names.Select((name, place) => new IrFunction(new SourceSpan("pairs.py", place + 1), name, null,
                [new IrParameter(SourceSpan.None, "value", IrType.Unknown)], IrType.Unknown, [])).ToList();

            var everyPair = new List<(int, int)>();
            for (var earlier = 0; earlier < functions.Count; earlier++)
                for (var later = earlier + 1; later < functions.Count; later++)
                    if (undoing.Invoke(null, [functions[earlier], functions[later]]) is not null) everyPair.Add((earlier, later));

            var partners = (List<int>[])possiblePartners.Invoke(null, [functions])!;
            var lookedUp = new List<(int, int)>();
            for (var earlier = 0; earlier < functions.Count; earlier++)
                foreach (var later in partners[earlier])
                    if (undoing.Invoke(null, [functions[earlier], functions[later]]) is not null) lookedUp.Add((earlier, later));

            Assert.Equal(everyPair, lookedUp);
        }
    }

    /// <summary>
    /// The functions written inside each function are now grouped once per program rather than found by looking through
    /// every function for each; for any program the functions found inside each one are the same as looking through them all.
    /// </summary>
    [Fact]
    public void TheFunctionsWrittenInsideEachAreThoseLookingThroughEveryFunctionFinds()
    {
        string[] names = ["outer", "helper", "inner", "run", "<module>", "total"];
        string?[] owners = [null, null, "Shop", "Cart"];
        var random = new Random(20261221);

        for (var trial = 0; trial < 300; trial++)
        {
            IrFunction Made(int place) =>
                new IrFunction(new SourceSpan("nested.py", place + 1), names[random.Next(names.Length)], owners[random.Next(owners.Length)], [], IrType.Unknown, [])
                {
                    EnclosedBy = random.Next(3) switch
                    {
                        0 => null,
                        1 => names[random.Next(names.Length)],
                        _ => $"{owners[random.Next(1, owners.Length)]}.{names[random.Next(names.Length)]}",
                    },
                };
            var functions = Enumerable.Range(0, random.Next(1, 12)).Select(Made).ToList();
            var methods = Enumerable.Range(0, random.Next(0, 6)).Select(place => Made(100 + place)).ToList();
            var program = new IrProgram(SourceLanguage.Python, ["nested.py"], [new IrClass(SourceSpan.None, "Shop", [], [], methods)], functions, []);

            foreach (var function in program.AllFunctions)
            {
                var lookingThroughAll = program.AllFunctions
                    .Where(other => !ReferenceEquals(other, function) && (other.EnclosedBy == function.Name || other.EnclosedBy == function.FullName))
                    .ToHashSet(ReferenceEqualityComparer.Instance);
                var grouped = FunctionIndex.Within(program, function).ToList();

                Assert.Equal(lookingThroughAll.Count, grouped.Count);
                Assert.All(grouped, nested => Assert.Contains(nested, lookingThroughAll));
            }
        }
    }

    /// <summary>
    /// A block of comments is blank once masked, and a pattern run over a file's lines joined, a line's leading space running
    /// on through every blank line after it, was tried again from each: unittest's import and a thread's name were looked for
    /// that way, and on 30,000 lines of comments the check never ended. Every check of such a file ends in its time, and the
    /// two find what they look for.
    /// </summary>
    [Fact]
    public void ALargeBlockOfCommentsLeavesEveryPythonCheckEndingInItsTime()
    {
        var code = new StringBuilder("""
            import threading
            import unittest


            class Checks:
                def test_total(self):
                    self.assertEqual(sum([1, 2]), 3)


            def work():
                print("working")


            worker = threading.Thread(target=work)
            worker.run()

            """);
        for (var commentLine = 0; commentLine < 30_000; commentLine++) code.Append("# ").Append('-', 72).Append('\n');
        var path = Path.Combine(_folder, "commented.py");
        File.WriteAllText(path, code.ToString().ReplaceLineEndings("\n"));
        var source = SourceFile.Read(path)!;
        Assert.True(source.IsLarge);

        var scan = LogicPatterns.ScanCounted(source, budget: new LargeFileBudget { MaxConcurrentUnits = 2, MaxUnitTimeSeconds = 60 });

        Assert.Empty(scan.OutOfTime);
        Assert.Contains(scan.Findings, finding => finding.PatternId == "logic-python-test-class-not-testcase" && finding.Line == 5);
        Assert.Contains(scan.Findings, finding => finding.PatternId == "logic-python-thread-run" && finding.Line == 15);
    }

    /// <summary>
    /// Ruby's check of a whole-number average looks for each line giving the two numbers a value, and it looked with a line's
    /// leading space running on through every blank line after it - a block of comments is blank once masked. It ends in its
    /// time beside 30,000 lines of comments, and still finds the average.
    /// </summary>
    [Fact]
    public void ALargeBlockOfCommentsLeavesEveryRubyCheckEndingInItsTime()
    {
        var code = new StringBuilder("""
            total = 0
            count = 0
            [70, 85].each do |mark|
              total += mark
              count += 1
            end
            average = total / count
            puts average

            """);
        for (var commentLine = 0; commentLine < 30_000; commentLine++) code.Append("# ").Append('-', 72).Append('\n');
        var path = Path.Combine(_folder, "commented.rb");
        File.WriteAllText(path, code.ToString().ReplaceLineEndings("\n"));
        var source = SourceFile.Read(path)!;
        Assert.True(source.IsLarge);

        var scan = LogicPatterns.ScanCounted(source, budget: new LargeFileBudget { MaxConcurrentUnits = 2, MaxUnitTimeSeconds = 60 });

        Assert.Empty(scan.OutOfTime);
        Assert.Contains(scan.Findings, finding => finding.PatternId == "logic-ruby-integer-average" && finding.Line == 7);
    }

    /// <summary>A Python file past 2 MB of plain assignments, quick for the logic checks to read.</summary>
    private SourceFile LargePythonFile(string name)
    {
        var code = new StringBuilder();
        for (var line = 0; code.Length < 2_200_000; line++) code.Append($"value_{line} = {line} + 1\n");
        var path = Path.Combine(_folder, name);
        File.WriteAllText(path, code.ToString());
        return SourceFile.Read(path)!;
    }

    /// <summary>
    /// Each reading of a large file for a fix holds as much memory as the check's own reading of the program, so they take
    /// turns: never two at once, and none before the check's own reading has finished.
    /// </summary>
    [Fact]
    public async Task ALargeFileIsReadForItsFixesOneAtATimeAndOnlyAfterTheChecksOwnReading()
    {
        var first = LargePythonFile("first.py");
        var second = LargePythonFile("second.py");
        var checksOwnReading = new TaskCompletionSource();
        var readingNow = 0;
        var mostAtOnce = 0;
        var readings = 0;
        Task<IrProgram>? CountedReading(IReadOnlyList<string> files)
        {
            var now = Interlocked.Increment(ref readingNow);
            InterlockedMax(ref mostAtOnce, now);
            Interlocked.Increment(ref readings);
            Thread.Sleep(300);
            Interlocked.Decrement(ref readingNow);
            return null;
        }

        var readingFirst = FixEffects.ReadAsync(first, first.Lines, CountedReading, CancellationToken.None, checksOwnReading.Task);
        var readingSecond = FixEffects.ReadAsync(second, second.Lines, CountedReading, CancellationToken.None, checksOwnReading.Task);
        // Long enough for both files' logic checks and readings to have finished, had they not waited.
        await Task.Delay(3000);
        var readBeforeTheChecksOwnFinished = Volatile.Read(ref readings);
        var finishedBeforeIt = readingFirst.IsCompleted || readingSecond.IsCompleted;
        checksOwnReading.SetResult();
        await Task.WhenAll(readingFirst, readingSecond);

        Assert.Equal(0, readBeforeTheChecksOwnFinished);
        Assert.False(finishedBeforeIt);
        Assert.Equal(2, readings);
        Assert.Equal(1, mostAtOnce);
        Assert.NotNull(readingFirst.Result);
        Assert.NotNull(readingSecond.Result);
    }
}
