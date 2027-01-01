using FixFinder.Core.Analysis.Checks;
using FixFinder.Core.Analysis.Frontends;

namespace FixFinder.Tests;

/// <summary>
/// Where a Java program's values come from: typed in, read from a file, picked at random, or taken out of a collection. Each program
/// was run, and what is said of a value is what it can be.
/// </summary>
public class WhereAValueComesFromTests : IDisposable
{
    private readonly TempFolder _temp = new();

    public void Dispose()
    {
        _temp.Dispose();
        GC.SuppressFinalize(this);
    }

    /// <summary>Only what the keyboard gives is called typed: a random number is what the call returns, and one read from a file is neither.</summary>
    [Fact]
    public async Task OnlyANumberFromTheKeyboardIsSaidToBeTyped()
    {
        if (await FoundIn("Reads.java", """
            import java.io.*;
            import java.util.*;

            public class Reads {
                private final Random random = new Random();
                private final Scanner keyboard = new Scanner(System.in);

                int share(int sweets) { return sweets / random.nextInt(); }
                int typed(int sweets) { int people = keyboard.nextInt(); return sweets / people; }

                static int file(int sweets) throws IOException {
                    Scanner numbers = new Scanner(new File("marks.txt"));
                    int people = numbers.nextInt();
                    numbers.close();
                    return sweets / people;
                }

                static int in(int sweets) {
                    Scanner in = new Scanner(System.in);
                    int people = in.nextInt();
                    return sweets / people;
                }
            }
            """) is not { } found) return;

        Assert.Equal(
            [
                (9, "`people` is 0 when the number typed at line 9 is 0, so `sweets / people` fails with an ArithmeticException"),
                (21, "`people` is 0 when the number typed at line 20 is 0, so `sweets / people` fails with an ArithmeticException"),
            ],
            found.Where(finding => finding.CheckId == "analysis-division-by-zero").Select(finding => (finding.Span.Line, finding.Message.TrimEnd('.'))));
    }

    /// <summary>random.nextInt(5) is 0 to 4 and random.nextInt(1, 7) 1 to 6, so only the first can divide by 0; of three marks random.nextInt(marks.length) always has one, and random.nextInt(4) need not.</summary>
    [Fact]
    public async Task ARandomNumberIsOneTheCallCanReturn()
    {
        if (await FoundIn("Dice.java", """
            import java.util.Random;
            import java.util.Iterator;
            import java.util.List;

            public class Dice {
                static int share(int sweets) {
                    Random random = new Random();
                    int people = random.nextInt(5);
                    return sweets / people;
                }

                static int first(Iterator<Integer> marks) {
                    int mark = marks.next();
                    return 100 / mark;
                }

                public static void main(String[] args) {
                    System.out.println(share(12));
                    System.out.println(first(List.of(1, 2).iterator()));
                }
            }
            class Pick {
                static int die(Random random) { return 12 / random.nextInt(1, 7); }
                static int coin(Random random) { return 12 / random.nextInt(2); }
                static int item(Random random) { int[] marks = {1, 2, 3}; return marks[random.nextInt(marks.length)]; }
                static int past(Random random) { int[] marks = {1, 2, 3}; return marks[random.nextInt(4)]; }
            }
            """) is not { } found) return;

        Assert.Equal(
            [
                (9, "`people` is 0 when what `random.nextInt(5)` returns is 0, so `sweets / people` fails with an ArithmeticException"),
                (24, "`random.nextInt(2)` can be 0 here, and then `12 / random.nextInt(2)` fails with an ArithmeticException"),
                (26, "`random.nextInt(4)` is outside the array when it is 3, so `marks[random.nextInt(4)]` fails with an ArrayIndexOutOfBoundsException"),
            ],
            found.Where(finding => finding.CheckId is "analysis-division-by-zero" or "analysis-index-out-of-range").Select(finding => (finding.Span.Line, finding.Message.TrimEnd('.'))));
        Assert.DoesNotContain(found, finding => finding.Message.Contains("typed"));
    }

    /// <summary>
    /// A map's remove gives what was there or null, a list's what was at the place, and a set's whether it was there. The program printed
    /// lines 8, 12, 14, 15 and 18; the numbers it picks at random are never the 7 and the 2 that lines 19 and 21 ask about.
    /// </summary>
    [Fact]
    public async Task WhatIsTakenOutOfACollectionIsWhatWasInIt()
    {
        if (await FoundIn("More.java", """
            import java.util.*;

            public class More {
                public static void main(String[] args) {
                    Map<String, Integer> stock = new HashMap<>();
                    stock.put("tea", 2);
                    Integer was = stock.remove("jam");
                    if (was == null) System.out.println("line 8");
                    Set<String> names = new HashSet<>();
                    names.add("Ada");
                    if (names.remove("Bob")) System.out.println("line 11");
                    if (!names.add("Ada")) System.out.println("line 12");
                    List<Integer> marks = new ArrayList<>(List.of(7, 9));
                    if (marks.remove(Integer.valueOf(7))) System.out.println("line 14");
                    if (marks.remove(0) == 9) System.out.println("line 15");
                    Random random = new Random();
                    int die = random.nextInt(6) + 1;
                    if (die >= 1) System.out.println("line 18");
                    if (die > 6) System.out.println("line 19");
                    int coin = random.nextInt(0, 2);
                    if (coin == 2) System.out.println("line 21");
                    Map<String, List<String>> friends = new HashMap<>();
                    List<String> gone = friends.remove("Ada");
                    if (gone != null) System.out.println("line 24");
                }
            }
            """) is not { } found) return;

        Assert.Equal([("analysis-always-true", 18), ("analysis-never-true", 19), ("analysis-never-true", 21)], found.Select(finding => (finding.CheckId, finding.Span.Line)).Order());
    }

    /// <summary>It printed "Bob had no room, Ada left room 4, nobody, 4": every test in it holds for one of its calls or another.</summary>
    [Fact]
    public async Task NothingIsSaidOfTestsThatHoldForWhatWasTakenOut()
    {
        if (await FoundIn("Removed.java", """
            import java.util.*;

            public class Removed {
                static String leave(String name) {
                    Map<String, Integer> rooms = new HashMap<>();
                    rooms.put("Ada", 4);
                    Integer room = rooms.remove(name);
                    if (room == null) return name + " had no room";
                    return name + " left room " + room;
                }

                static String next() {
                    List<String> queue = new ArrayList<>();
                    queue.add(null);
                    queue.add("Ada");
                    String first = queue.remove(0);
                    if (first == null) return "nobody";
                    return first;
                }

                static int half() {
                    List<Integer> marks = new ArrayList<>();
                    marks.add(8);
                    int mark = marks.remove(0);
                    if (mark > 1) return mark / 2;
                    return 0;
                }

                public static void main(String[] args) {
                    System.out.println(leave("Bob") + ", " + leave("Ada") + ", " + next() + ", " + half());
                }
            }
            """) is not { } found) return;

        Assert.Empty(found);
    }

    private async Task<IReadOnlyList<AnalysisFinding>?> FoundIn(string file, string code)
    {
        // Without a JDK on the computer Java's programs cannot be read.
        if (JavaFrontend.FindTools() is not { } tools) return null;

        var path = Path.Combine(_temp.Path, file);
        await File.WriteAllTextAsync(path, code.ReplaceLineEndings("\n"));
        var program = await JavaFrontend.ReadAsync([path], tools.Javac, tools.Java);
        Assert.Empty(program.Problems);
        return [.. AbstractChecks.Run(program, new SourceText()).OrderBy(finding => finding.Span.Line)];
    }
}
