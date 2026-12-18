using FixFinder.Core.Analysis.Checks;
using FixFinder.Core.Analysis.Frontends;
using FixFinder.Core.Analysis.Ir;

namespace FixFinder.Tests;

/// <summary>
/// The advanced engines' checks, each with a program it reports and one it does not: a lock let go when it is not held,
/// an override the base class calls with the wrong arguments, a change made before a call is refused, a result checked for
/// nothing everywhere but one place, and the order of two threads' steps that loses an update. Every message a language
/// gives that is quoted was taken from a run: Python 3.13, Java 21, .NET 10 and Go.
/// </summary>
public class AdvancedChecksTests : IDisposable
{
    private readonly TempFolder _temp = new();

    public void Dispose()
    {
        _temp.Dispose();
        GC.SuppressFinalize(this);
    }

    private async Task<IReadOnlyList<AnalysisFinding>?> Python(string code)
    {
        if (PythonFrontend.FindInterpreter() is not { } python) return null;
        var path = Path.Combine(_temp.Path, "sample.py");
        await File.WriteAllTextAsync(path, code.ReplaceLineEndings("\n"));
        return AbstractChecks.Run(await PythonFrontend.ReadAsync([path], python), new SourceText());
    }

    private async Task<IReadOnlyList<AnalysisFinding>> CSharp(string code)
    {
        var path = Path.Combine(_temp.Path, "Sample.cs");
        await File.WriteAllTextAsync(path, code.ReplaceLineEndings("\n"));
        return AbstractChecks.Run(await CSharpFrontend.ReadAsync([path]), new SourceText());
    }

    private async Task<IReadOnlyList<AnalysisFinding>> JavaScript(string code)
    {
        var path = Path.Combine(_temp.Path, "sample.js");
        await File.WriteAllTextAsync(path, code.ReplaceLineEndings("\n"));
        return AbstractChecks.Run(await JavaScriptFrontend.ReadAsync([path]), new SourceText());
    }

    private async Task<IReadOnlyList<AnalysisFinding>?> Java(string code, string className)
    {
        if (JavaFrontend.FindTools() is not { } tools) return null;
        var path = Path.Combine(_temp.Path, className + ".java");
        await File.WriteAllTextAsync(path, code.ReplaceLineEndings("\n"));
        return AbstractChecks.Run(await JavaFrontend.ReadAsync([path], tools.Javac, tools.Java), new SourceText());
    }

    private async Task<IReadOnlyList<AnalysisFinding>?> Go(string code)
    {
        var folder = Path.Combine(_temp.Path, "gomodule");
        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, "main.go");
        await File.WriteAllTextAsync(path, code.ReplaceLineEndings("\n"));
        if (GoFrontend.FindGo(path) is not { } go) return null;
        return AbstractChecks.Run(await GoFrontend.ReadAsync([path], go), new SourceText());
    }

    private static string Summary(IEnumerable<AnalysisFinding> findings) => string.Join("\n", findings.Select(f => $"{f.CheckId} line {f.Span.Line}: {f.Message}"));

    // ---- A lock let go when it is not held ----

    [Theory]
    [InlineData("    lock.acquire()\n    lock.release()\n    lock.release()\n", true)]
    [InlineData("    lock.acquire()\n    lock.release()\n    lock.acquire()\n    lock.release()\n", false)]
    public async Task APythonLockReleasedWhenItIsNotHeldIsReported(string body, bool reported)
    {
        if (await Python("import threading\n\nlock = threading.Lock()\n\n\ndef work():\n" + body) is not { } findings) return;
        var released = findings.Where(f => f.CheckId == "analysis-lock-released-twice").ToList();

        Assert.Equal(reported, released.Count == 1);
        if (reported) Assert.Contains("RuntimeError", released[0].Message);
    }

    [Theory]
    [InlineData("Monitor.Enter(gate);\n        Monitor.Exit(gate);\n        Monitor.Exit(gate);", true)]
    [InlineData("Monitor.Enter(gate);\n        Monitor.Exit(gate);", false)]
    public async Task ACSharpMonitorExitedWhenItIsNotHeldIsReported(string body, bool reported)
    {
        var findings = await CSharp("using System.Threading;\n\nclass App\n{\n    static readonly object gate = new();\n\n    static void Work()\n    {\n        " + body + "\n    }\n}\n");
        var released = findings.Where(f => f.CheckId == "analysis-lock-released-twice").ToList();

        Assert.Equal(reported, released.Count == 1);
        if (reported) Assert.Contains("SynchronizationLockException", released[0].Message);
    }

    [Fact]
    public async Task AJavaLockUnlockedWhenItIsNotHeldIsReported()
    {
        const string code = """
            import java.util.concurrent.locks.ReentrantLock;

            public class Twice {
                private final ReentrantLock lock = new ReentrantLock();

                public void work() {
                    lock.lock();
                    lock.unlock();
                    lock.unlock();
                }

                public static void main(String[] args) {
                    new Twice().work();
                }
            }
            """;
        if (await Java(code, "Twice") is not { } findings) return;

        var released = Assert.Single(findings, f => f.CheckId == "analysis-lock-released-twice");
        Assert.Contains("IllegalMonitorStateException", released.Message);
    }

    [Fact]
    public async Task AGoMutexUnlockedWhenItIsNotLockedIsReported()
    {
        const string code = """
            package main

            import "sync"

            var mu sync.Mutex

            func work() {
            	mu.Lock()
            	mu.Unlock()
            	mu.Unlock()
            }

            func main() {
            	work()
            }
            """;
        if (await Go(code) is not { } findings) return;

        var released = Assert.Single(findings, f => f.CheckId == "analysis-lock-released-twice");
        Assert.Contains("fatal error: sync: unlock of unlocked mutex", released.Message);
    }

    // ---- An override the base class calls with the wrong arguments ----

    private const string Shapes = """
        class Shape:
            def describe(self):
                return "area " + str(self.area({CALLED}))

            def area(self{BASE}):
                return 0


        class Square(Shape):
            def area(self{OVERRIDE}):
                return 4
        """;

    [Theory]
    [InlineData("", "", ", scale", "Square.area() missing 1 required positional argument: 'scale'")]
    [InlineData("", "", ", a, b, c", "Square.area() missing 3 required positional arguments: 'a', 'b', and 'c'")]
    [InlineData("1, 2", ", a, b", "", "Square.area() takes 1 positional argument but 3 were given")]
    [InlineData("size=2", ", size", "", "Square.area() got an unexpected keyword argument 'size'")]
    public async Task AnOverrideTheBaseClassCallsWithTheWrongArgumentsSaysPythonsOwnTypeError(string called, string baseParameters, string overrideParameters, string error)
    {
        var code = Shapes.Replace("{CALLED}", called).Replace("{BASE}", baseParameters).Replace("{OVERRIDE}", overrideParameters);
        if (await Python(code) is not { } findings) return;

        var broken = Assert.Single(findings, f => f.CheckId == "analysis-override-breaks-call");
        Assert.Contains(error, broken.Message);
    }

    [Theory]
    [InlineData("", "", ", scale=1")]
    [InlineData("", "", "")]
    [InlineData("1", ", scale", ", scale")]
    public async Task AnOverrideTheBaseClassCallsTheRightWayIsNotReported(string called, string baseParameters, string overrideParameters)
    {
        var code = Shapes.Replace("{CALLED}", called).Replace("{BASE}", baseParameters).Replace("{OVERRIDE}", overrideParameters);
        if (await Python(code) is not { } findings) return;

        Assert.DoesNotContain(findings, f => f.CheckId == "analysis-override-breaks-call");
    }

    [Fact]
    public async Task ASubclassThatReplacesTheCallingMethodTooIsNotReported()
    {
        var code = Shapes.Replace("{CALLED}", "").Replace("{BASE}", "").Replace("{OVERRIDE}", ", scale") +
                   "\n    def describe(self):\n        return str(self.area(2))\n";
        if (await Python(code) is not { } findings) return;

        Assert.DoesNotContain(findings, f => f.CheckId == "analysis-override-breaks-call");
    }

    // ---- A change made before a call is refused ----

    [Theory]
    [InlineData("        self.balance -= amount\n        if self.balance < 0:\n            raise ValueError(\"not enough\")\n", true)]
    [InlineData("        remaining = self.balance - amount\n        if remaining < 0:\n            raise ValueError(\"not enough\")\n        self.balance = remaining\n", false)]
    [InlineData("        self.balance -= amount\n        if self.balance < 0:\n            self.balance += amount\n            raise ValueError(\"not enough\")\n", false)]
    public async Task APythonMethodThatChangesAFieldThenRefusesTheCallIsReported(string body, bool reported)
    {
        var code = "class Account:\n    def __init__(self):\n        self.balance = 0\n\n    def withdraw(self, amount):\n" + body;
        if (await Python(code) is not { } findings) return;
        var changed = findings.Where(f => f.CheckId == "analysis-changed-before-refusing").ToList();

        Assert.Equal(reported, changed.Count == 1);
        if (reported) Assert.Contains("`self.balance`", changed[0].Message);
    }

    [Fact]
    public async Task AMethodAConstructorCallsIsLeftAloneAsTheObjectIsStillBeingMade()
    {
        const string code = """
            class Reader:
                def __init__(self, file):
                    self.initfp(file)

                def initfp(self, file):
                    self._file = open(file)
                    if self._file.readable() is False:
                        raise ValueError("cannot read it")
            """;
        if (await Python(code) is not { } findings) return;

        Assert.DoesNotContain(findings, f => f.CheckId == "analysis-changed-before-refusing");
    }

    [Theory]
    [InlineData("        self.limit = amount\n        if self.limit < 0:\n            raise ValueError(\"negative\")\n", "", false)]
    [InlineData("        self.limit = amount\n        if self.limit < 0:\n            raise ValueError(\"negative\")\n", "        self.limit = 0\n", true)]
    public async Task OnlyAFieldTheObjectAlreadyHeldCounts(string body, string setInConstructor, bool reported)
    {
        var code = "class Account:\n    def __init__(self):\n        self.name = \"\"\n" + setInConstructor + "\n    def set_limit(self, amount):\n" + body;
        if (await Python(code) is not { } findings) return;

        Assert.Equal(reported, findings.Any(f => f.CheckId == "analysis-changed-before-refusing"));
    }

    [Theory]
    [InlineData("balance -= amount;\n        if (balance < 0) throw new InvalidOperationException(\"not enough\");", true)]
    [InlineData("if (balance - amount < 0) throw new InvalidOperationException(\"not enough\");\n        balance -= amount;", false)]
    public async Task ACSharpMethodThatChangesAFieldThenThrowsIsReported(string body, bool reported)
    {
        var findings = await CSharp("using System;\n\nclass Account\n{\n    private int balance;\n\n    public void Withdraw(int amount)\n    {\n        " + body + "\n    }\n}\n");
        var changed = findings.Where(f => f.CheckId == "analysis-changed-before-refusing").ToList();

        Assert.Equal(reported, changed.Count == 1);
        if (reported) Assert.Contains("throws", changed[0].Message);
    }

    // ---- A result checked for nothing everywhere but one place ----

    private const string Lookups = """
        function findUser(name) {
            return name === "admin" ? { email: "admin@example.org" } : null;
        }

        function first(name) {
            const user = findUser(name);
            if (user === null) return "";
            return user.email;
        }

        function second(name) {
            const user = findUser(name);
            if (user === null) return "";
            return user.email;
        }

        function third(name) {
            const user = findUser(name);
            if (user === null) return "";
            return user.email;
        }

        function fourth(name) {
            const user = findUser(name);
            return {LAST};
        }
        """;

    [Theory]
    [InlineData("user.email", true)]
    [InlineData("user", false)]
    public async Task AResultTheOtherCallersCheckUsedUncheckedIsReported(string last, bool reported)
    {
        var findings = await JavaScript(Lookups.Replace("{LAST}", last));
        var unchecked_ = findings.Where(f => f.CheckId == "analysis-caller-unchecked").ToList();

        Assert.True(reported == (unchecked_.Count == 1), Summary(findings));
        if (reported) Assert.Contains("3", unchecked_[0].Message);
    }

    [Fact]
    public async Task TwoCheckedPlacesAreTooFewToSayTheResultMustBeChecked()
    {
        var code = Lookups.Replace("{LAST}", "user.email");
        code = code.Remove(code.IndexOf("function third", StringComparison.Ordinal), code.IndexOf("function fourth", StringComparison.Ordinal) - code.IndexOf("function third", StringComparison.Ordinal));
        var findings = await JavaScript(code);

        Assert.DoesNotContain(findings, f => f.CheckId == "analysis-caller-unchecked");
    }

    // ---- The order of two threads' steps that loses an update ----

    [Fact]
    public async Task ALostUpdateGivesTheOrderOfStepsThatLosesIt()
    {
        var findings = await CSharp("using System.Threading;\nusing System.Threading.Tasks;\nclass App\n{\n    static int Sum(int[] values)\n    {\n        int total = 0;\n" +
                                    "        Parallel.For(0, values.Length, i => { total += values[i]; });\n        return total;\n    }\n}\n");
        var lost = Assert.Single(findings, f => f.CheckId == "analysis-lost-update");

        Assert.NotNull(lost.Schedule);
        Assert.StartsWith("Every order two threads' steps can run in was tried", lost.Schedule![0]);
        Assert.Contains(lost.Schedule, step => step.StartsWith("1. thread A reads `total`: 0", StringComparison.Ordinal));
        Assert.EndsWith("one thread wholly after the other ends at 2.", lost.Schedule[^1]);
    }

    [Fact]
    public async Task AnUpdateUnderALockHasNoScheduleBecauseItIsNotLost()
    {
        var findings = await CSharp("using System.Threading;\nusing System.Threading.Tasks;\nclass App\n{\n    static readonly object gate = new();\n    static int Sum(int[] values)\n    {\n        int total = 0;\n" +
                                    "        Parallel.For(0, values.Length, i => { lock (gate) { total += values[i]; } });\n        return total;\n    }\n}\n");

        Assert.DoesNotContain(findings, f => f.CheckId == "analysis-lost-update");
    }

    [Theory]
    [InlineData(BinaryOperator.Add, 3, "ends at 6.")]
    [InlineData(BinaryOperator.Multiply, 2, "ends at 4.")]
    public void EverySixOrdersAreTriedFromTheStartingValue(BinaryOperator op, long by, string sequential)
    {
        var at = new SourceSpan("App.cs", 1);
        var target = new Name(at, "count");
        var update = new Assign(at, target, new Literal(at, LiteralKind.Integer, by), op);

        var schedule = LostUpdateSchedules.Losing(update, target, null);

        Assert.NotNull(schedule);
        Assert.Contains("of the 6 lose an update", schedule![0]);
        Assert.EndsWith(sequential, schedule[^1]);
    }
}
