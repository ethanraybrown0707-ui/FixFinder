using FixFinder.Core.Analysis.Frontends;
using FixFinder.Core.Analysis.Recognition;
using FixFinder.Core.Checking;
using FixFinder.Core.Execution;

namespace FixFinder.Tests;

/// <summary>
/// A test of whether a number is even or odd - named for one, taking the number's remainder after dividing by 2 - called
/// with the numbers from 0 to 10 and from -1 to -5 in Python, JavaScript and Java. In Python -1 % 2 is 1, so an odd test of
/// n % 2 == 1 is right there; in JavaScript and Java -1 % 2 is -1, as both give it run on their own, so the same test says
/// -1 is not odd. A name of neither, or of both, and a function of two numbers are not recognised.
/// </summary>
public class ParityTrialTests : IDisposable
{
    private readonly TempFolder _temp = new();

    public void Dispose()
    {
        _temp.Dispose();
        GC.SuppressFinalize(this);
    }

    /// <summary>The program's recognised algorithms called by its own language; null when this computer has not got it.</summary>
    private async Task<AlgorithmTrial.Outcome?> TriedAsync(string fileName, string code)
    {
        var path = Path.Combine(_temp.Path, fileName);
        await File.WriteAllTextAsync(path, code);

        if (fileName.EndsWith(".py", StringComparison.Ordinal))
        {
            if (PythonFrontend.FindInterpreter() is not { } python) return null;
            var read = await PythonFrontend.ReadAsync([path], python);
            return await AlgorithmTrial.TryAsync(AlgorithmRecognition.Of(read), read, python, CancellationToken.None);
        }

        if (fileName.EndsWith(".java", StringComparison.Ordinal))
        {
            if (JavaFrontend.FindTools() is not { } jdk) return null;
            var compiled = await JavaFrontend.ReadAsync([path], jdk.Javac, jdk.Java);
            return await AlgorithmTrial.TryAsync(AlgorithmRecognition.Of(compiled), compiled, jdk.Javac, CancellationToken.None, jdk.Java);
        }

        if (TargetFactory.FindOnPath("node") is not { } node) return null;
        var program = await JavaScriptFrontend.ReadAsync([path]);
        return await AlgorithmTrial.TryAsync(AlgorithmRecognition.Of(program), program, node, CancellationToken.None);
    }

    private static IEnumerable<string> FindingsOf(AlgorithmTrial.Outcome outcome) =>
        outcome.Findings.Select(finding => $"{finding.Line} {finding.RuleId}: {finding.Title} | {finding.Found}");

    private const string RightlyEven = "Called with every number from 0 to 10 and from -1 to -5, it said which were even and which were not, every one right.";
    private const string RightlyOdd = "Called with every number from 0 to 10 and from -1 to -5, it said which were odd and which were not, every one right.";

    /// <summary>In Python an odd test of n % 2 == 1 is right, as -1 % 2 is 1 there; an even test of the same is wrong at 0.</summary>
    [Fact]
    public async Task APythonOddTestOfARemainderOfOneIsRightAndAnEvenTestOfItIsNot()
    {
        const string code = "def is_even(n):\n    return n % 2 == 0\n\n\ndef is_odd(n):\n    return n % 2 == 1\n\n\n" +
                            "def is_even_backwards(n):\n    return n % 2 == 1\n";
        if (await TriedAsync("parity.py", code) is not { } outcome) return;

        Assert.Equal([
            $"is_even: {RightlyEven}",
            $"is_odd: {RightlyOdd}",
            "is_even_backwards: Called with 0, `is_even_backwards` gave False - but 0 is even.",
        ], outcome.Seen.Select(seen => $"{seen.Function}: {seen.Tried ?? "not tried"}"));
        Assert.Equal([
            "10 algorithm-parity-wrong: `is_even_backwards` does not say rightly which numbers are even | Called with 0, `is_even_backwards` gave False - but 0 is even.",
        ], FindingsOf(outcome));
    }

    [Fact]
    public async Task AJavaScriptOddTestOfARemainderOfOneIsWrongForNumbersBelowZero()
    {
        const string code = "function isOdd(n) {\n    return n % 2 === 1;\n}\n\nfunction isEven(n) {\n    return n % 2 === 0;\n}\n\nconsole.log(isOdd(3), isEven(4));\n";
        if (await TriedAsync("parity.js", code) is not { } outcome) return;

        Assert.Equal([
            "isOdd: Called with -1, `isOdd` gave false - but -1 is odd, and in JavaScript -1 % 2 is -1, not 1.",
            $"isEven: {RightlyEven}",
        ], outcome.Seen.Select(seen => $"{seen.Function}: {seen.Tried ?? "not tried"}"));
        Assert.Equal([
            "2 algorithm-parity-wrong: `isOdd` does not say rightly which numbers are odd | Called with -1, `isOdd` gave false - but -1 is odd, and in JavaScript -1 % 2 is -1, not 1.",
        ], FindingsOf(outcome));
        Assert.All(outcome.Findings, finding => Assert.Equal(Confidence.Certain, finding.Confidence));
    }

    [Fact]
    public async Task AJavaOddTestOfARemainderOfOneIsWrongForNumbersBelowZeroAndOneOfNotZeroIsRight()
    {
        const string code = "public class Parity {\n    static boolean isOdd(int n) {\n        return n % 2 == 1;\n    }\n\n" +
                            "    static boolean isOddRightly(int n) {\n        return n % 2 != 0;\n    }\n\n" +
                            "    public static void main(String[] args) {\n        System.out.println(isOdd(3) + \" \" + isOddRightly(3));\n    }\n}\n";
        if (await TriedAsync("Parity.java", code) is not { } outcome) return;

        Assert.Equal([
            "Parity.isOdd: Called with -1, `Parity.isOdd` gave false - but -1 is odd, and in Java -1 % 2 is -1, not 1.",
            $"Parity.isOddRightly: {RightlyOdd}",
        ], outcome.Seen.Select(seen => $"{seen.Function}: {seen.Tried ?? "not tried"}"));
        Assert.Equal([
            "3 algorithm-parity-wrong: `Parity.isOdd` does not say rightly which numbers are odd | Called with -1, `Parity.isOdd` gave false - but -1 is odd, and in Java -1 % 2 is -1, not 1.",
        ], FindingsOf(outcome));
    }

    /// <summary>A name of neither even nor odd, or of both; a function of two numbers; and one taking the remainder of something else are none of it.</summary>
    [Fact]
    public async Task ANameOfNeitherOrBothOrTwoNumbersIsNotAParityTest()
    {
        if (PythonFrontend.FindInterpreter() is not { } python) return;

        var path = Path.Combine(_temp.Path, "others.py");
        await File.WriteAllTextAsync(path,
            "def parity(n):\n    return n % 2 == 0\n\n\ndef even_or_odd(n):\n    return n % 2 == 0\n\n\n" +
            "def is_even_pair(n, m):\n    return n % 2 == 0 and m % 2 == 0\n\n\n" +
            "def odd_one_out(items):\n    return [item for item in items if item % 2 == 1]\n");
        var program = await PythonFrontend.ReadAsync([path], python);

        Assert.DoesNotContain(AlgorithmRecognition.Of(program), seen => seen.IsParityTest);
    }
}
