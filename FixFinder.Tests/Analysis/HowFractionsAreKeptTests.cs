using FixFinder.Core.Analysis.Checks;
using FixFinder.Core.Analysis.Frontends;
using FixFinder.Core.Analysis.Ir;
using FixFinder.Core.Analysis.Solver;

namespace FixFinder.Tests;

/// <summary>
/// What a fraction is once a float, a double or a decimal keeps it. Each program was built and run, and prints the line of each test in it
/// that came out true: what the analyses say is always true is one of those lines, and what they say never is, is not.
/// </summary>
public class HowFractionsAreKeptTests : IDisposable
{
    private readonly TempFolder _temp = new();

    public void Dispose()
    {
        _temp.Dispose();
        GC.SuppressFinalize(this);
    }

    [Theory]
    [InlineData("k.c", """
        #include <stdio.h>

        float half(float whole) { return whole / 3; }

        int main(void) {
            float x = 0.1;
            if (x == 0.1) puts("line 7");
            if (x == 0.1f) puts("line 8");
            if ((double)x > 0.1) puts("line 9");
            float third = 1.0f / 3;
            if (third == 1.0 / 3) puts("line 11");
            double d = 0.1;
            if (d == 0.1) puts("line 13");
            if (d + 0.2 == 0.3) puts("line 14");
            if (d + 0.2 > 0.3) puts("line 15");
            float big = 16777217;
            if (big == 16777216) puts("line 17");
            if ((float)d == d) puts("line 18");
            if (0.5f == 0.5) puts("line 19");
            float sum = 0;
            sum += 0.1f; sum += 0.1f; sum += 0.1f;
            if (sum == 0.3f) puts("line 22");
            if (half(1) == 1.0f / 3) puts("line 23");
            if (big == 16777217) puts("line 24");
            return 0;
        }
        """, "8 9 13 15 17 22 24", "7 11 14 18", "8 9 13 15 17 19 22 23 24")]
    [InlineData("K.java", """
        public class K {
            public static void main(String[] args) {
                float x = 0.1f;
                if (x == 0.1) System.out.println("line 4");
                if (x == 0.1f) System.out.println("line 5");
                float big = 16777217;
                if (big == 16777216) System.out.println("line 7");
                double tenths = 0;
                tenths += 0.1; tenths += 0.1; tenths += 0.1;
                if (tenths == 0.3) System.out.println("line 10");
                if (tenths > 0.3) System.out.println("line 11");
                long whole = 9007199254740993L;
                double kept = whole;
                if (kept == 9007199254740992.0) System.out.println("line 14");
                double third = 1 / 3.0;
                if (third * 3 == 1) System.out.println("line 16");
                if ((float) third == third) System.out.println("line 17");
                if (0.1f + 0.2f == 0.3f) System.out.println("line 18");
                if (0.1 + 0.2 == 0.3) System.out.println("line 19");
                if (big == 16777217) System.out.println("line 20");
                if (kept == 9007199254740993L) System.out.println("line 21");
            }
        }
        """, "5 7 11 14 20 21", "4 10 17 19", "5 7 11 14 16 18 20 21")]
    [InlineData("K.cs", """
        using System;

        class K {
            static void Main() {
                decimal tenth = 0.1m;
                if (tenth + 0.2m == 0.3m) Console.WriteLine("line 6");
                if (tenth == 0.1m) Console.WriteLine("line 7");
                float x = 0.1f;
                if (x == 0.1) Console.WriteLine("line 9");
                if (x + 0.2f == 0.3f) Console.WriteLine("line 10");
                double d = 0.1;
                if (d + 0.2 == 0.3) Console.WriteLine("line 12");
                decimal third = 1m / 3;
                if (third * 3 == 1) Console.WriteLine("line 14");
                decimal large = 1000000.1m;
                if (large - 1000000m == 0.1m) Console.WriteLine("line 16");
                if (tenth > 0) Console.WriteLine("line 17");
                double fromDecimal = (double)tenth;
                if (fromDecimal == 0.1) Console.WriteLine("line 19");
                float big = 16777217;
                if (big == 16777216) Console.WriteLine("line 21");
            }
        }
        """, "7 17 19 21", "9 12", "6 7 10 16 17 19 21")]
    [InlineData("k.go", """
        package main

        import "fmt"

        func main() {
        	sum := 0.1 + 0.2
        	if sum == 0.3 {
        		fmt.Println("line 7")
        	}
        	tenth := 0.1
        	if tenth+0.2 == 0.3 {
        		fmt.Println("line 11")
        	}
        	var small float32 = 0.1
        	if float64(small) == 0.1 {
        		fmt.Println("line 15")
        	}
        	if small == 0.1 {
        		fmt.Println("line 18")
        	}
        	if small+0.2 == 0.3 {
        		fmt.Println("line 21")
        	}
        	var big float32 = 16777217
        	if big == 16777216 {
        		fmt.Println("line 25")
        	}
        }

        func wide() {
        	var tenth float64 = 0.1
        	if tenth == 0.1 {
        		fmt.Println("line 32")
        	}
        	var big float32 = 16777217
        	if big == 16777217 {
        		fmt.Println("line 36")
        	}
        }

        func init() { wide() }
        """, "18 25 32 36", "15", "7 18 21 25 32 36")]
    [InlineData("k.py", """
        tenth = 0.1
        if tenth + 0.2 == 0.3: print("line 2")
        if tenth + 0.2 > 0.3: print("line 3")
        if tenth + 0.4 == 0.5: print("line 4")
        if tenth * 3 == 0.3: print("line 5")
        if 0.5 + 0.25 == 0.75: print("line 6")
        """, "3", "2 5", "3 4 6")]
    [InlineData("k.js", """
        const tenth = 0.1;
        if (tenth + 0.2 === 0.3) console.log("line 2");
        if (tenth + 0.4 === 0.5) console.log("line 3");
        if (tenth * 3 > 0.3) console.log("line 4");
        if (9007199254740993 === 9007199254740992) console.log("line 5");
        """, "4", "2", "3 4 5")]
    public async Task WhatIsSaidOfAComparisonIsWhatTheProgramDid(string file, string code, string alwaysTrue, string neverTrue, string printed)
    {
        if (await ProgramOf(file, code) is not { } program) return;
        var found = AbstractChecks.Run(program, new SourceText());

        var always = Lines("analysis-always-true");
        var never = Lines("analysis-never-true");
        Assert.Equal((alwaysTrue, neverTrue), (string.Join(' ', always), string.Join(' ', never)));

        var cameOutTrue = printed.Split(' ').Select(int.Parse).ToHashSet();
        Assert.All(always, line => Assert.Contains(line, cameOutTrue));
        Assert.All(never, line => Assert.DoesNotContain(line, cameOutTrue));

        List<int> Lines(string checkId) => [.. found.Where(finding => finding.CheckId == checkId).Select(finding => finding.Span.Line).Distinct().Order()];
    }

    /// <summary>Each fraction is given back as the double nearest to it, as .NET itself reads the number written out.</summary>
    [Theory]
    [InlineData("0.1")]
    [InlineData("0.3")]
    [InlineData("-2.675")]
    [InlineData("123456789.123456789")]
    [InlineData("0.000001")]
    [InlineData("79228162514264337593543950335")]
    [InlineData("0")]
    public void AnExactFractionIsGivenBackAsTheDoubleNearestToIt(string written)
    {
        var culture = System.Globalization.CultureInfo.InvariantCulture;

        Assert.Equal(double.Parse(written, culture), Rational.FromDecimal(decimal.Parse(written, culture)).ToDouble());
        Assert.Equal(double.Parse(written, culture), Rational.FromDouble(double.Parse(written, culture)).ToDouble());
    }

    [Theory]
    [InlineData(double.MaxValue)]
    [InlineData(double.Epsilon)]
    [InlineData(-1e300)]
    [InlineData(1e-300)]
    public void AVeryLargeOrSmallDoubleIsGivenBackAsItself(double number) => Assert.Equal(number, Rational.FromDouble(number).ToDouble());

    private async Task<IrProgram?> ProgramOf(string file, string code)
    {
        var path = Path.Combine(_temp.Path, file);
        await File.WriteAllTextAsync(path, code.ReplaceLineEndings("\n"));
        var program = Path.GetExtension(file) switch
        {
            ".java" => JavaFrontend.FindTools() is { } tools ? await JavaFrontend.ReadAsync([path], tools.Javac, tools.Java) : null,
            ".cs" => await CSharpFrontend.ReadAsync([path]),
            ".go" => GoFrontend.FindGo(path) is { } go ? await GoFrontend.ReadAsync([path], go) : null,
            ".py" => PythonFrontend.FindInterpreter() is { } python ? await PythonFrontend.ReadAsync([path], python) : null,
            ".js" => await JavaScriptFrontend.ReadAsync([path]),
            _ => await CFrontend.ReadAsync([path]),
        };

        // Without the language's own tools on the computer its programs cannot be read.
        if (program is not null) Assert.Empty(program.Problems);
        return program;
    }
}
