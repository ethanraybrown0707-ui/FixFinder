using FixFinder.Core.LocalFixes;
using FixFinder.Core.Logic;

namespace FixFinder.Tests;

/// <summary>
/// Which lines AssertRepair takes for the program's own checks, which it never changes: a change there would alter the
/// check rather than what it checks.
/// </summary>
/// <remarks>
/// Counted from the top of the file, the brackets of the function an assert sits in were still open, so an assert inside a
/// function was never taken for one. Changes to total, which the assert calls, are tried before the rest; in one full test
/// run, where Windows' Smart App Control refused to start one of the changed programs, the search accepted == changed to
/// != in assert(total(marks, 3) == 210) instead: the program then ran to the end, its assert no longer checking anything.
/// </remarks>
public class AssertRepairChecksTests : IDisposable
{
    private readonly TempFolder _temp = new();

    public void Dispose()
    {
        _temp.Dispose();
        GC.SuppressFinalize(this);
    }

    private HashSet<int> Checks(string name, string content)
    {
        var path = Path.Combine(_temp.Path, name);
        File.WriteAllText(path, content.ReplaceLineEndings("\n"));
        var source = SourceFile.Read(path)!;
        var masked = CodeText.MaskAll(source.Lines, name.EndsWith(".py", StringComparison.Ordinal) ? Syntax.Python : Syntax.CLike);
        return AssertRepair.LinesThatAreChecks(source, masked);
    }

    [Fact]
    public void AnAssertInsideACFunctionIsACheck()
    {
        var checks = Checks("marks.c", """
            #include <assert.h>
            #include <stdio.h>

            int total(const int marks[], int count) {
                int sum = 0;
                for (int i = 1; i < count; i++) {
                    sum += marks[i];
                }
                return sum;
            }

            int main(void) {
                int marks[] = {60, 70, 80};
                assert(total(marks, 3) == 210);
                printf("Total: %d\n", total(marks, 3));
                return 0;
            }
            """);

        Assert.Contains(14, checks);
        Assert.DoesNotContain(6, checks);
        Assert.DoesNotContain(15, checks);
    }

    [Fact]
    public void AnAssertOverTwoLinesIsACheckOnBoth()
    {
        var checks = Checks("split.c", """
            #include <assert.h>

            int main(void) {
                int count = 3;
                assert(count ==
                       3);
                count++;
                return count;
            }
            """);

        Assert.Contains(5, checks);
        Assert.Contains(6, checks);
        Assert.DoesNotContain(7, checks);
    }

    [Fact]
    public void AJavaAssertInsideMainIsACheck()
    {
        var checks = Checks("Marks.java", """
            public class Marks {
                static int total(int[] marks) {
                    int sum = 0;
                    for (int i = 1; i < marks.length; i++) {
                        sum += marks[i];
                    }
                    return sum;
                }

                public static void main(String[] args) {
                    int[] marks = {60, 70, 80};
                    assert total(marks) == 210 : "the total of 60, 70 and 80";
                    System.out.println("Total: " + total(marks));
                }
            }
            """);

        Assert.Contains(12, checks);
        Assert.DoesNotContain(4, checks);
        Assert.DoesNotContain(13, checks);
    }

    [Fact]
    public void APythonAssertInsideAFunctionIsACheckToItsClosingBracket()
    {
        var checks = Checks("double.py", """
            def double(x):
                return x * 3


            def check(number):
                assert (double(number) ==
                        number * 2), "doubling"
                print(double(number))
            """);

        Assert.Contains(6, checks);
        Assert.Contains(7, checks);
        Assert.DoesNotContain(2, checks);
        Assert.DoesNotContain(8, checks);
    }
}
