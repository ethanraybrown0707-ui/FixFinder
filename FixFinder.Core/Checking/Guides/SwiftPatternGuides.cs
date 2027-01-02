using static FixFinder.Core.Checking.Guides.LogicGuides;

namespace FixFinder.Core.Checking.Guides;

/// <summary>What Swift's own logic checks say. Each example is a whole program, built with Swift 6.4.4 with no error and no warning, and run.</summary>
internal static class SwiftPatternGuides
{
    public static IReadOnlyList<GuideEntry> All { get; } =
    [
        GuideFor(["logic-swift-range-to-count"], "A loop that runs one past the end",
            "0...marks.count holds both of its ends. The positions of an array run from 0 to one less than its count, so the last " +
            "number of the range is not one of them.",
            "The last time round, marks[i] stops the program with Index out of range - after everything before it has worked.",
            "Write ..< in place of ..., which leaves the end out - or go through the array's .indices, which are the positions there are.",
            """
            let marks = [70, 80, 90]
            var total = 0
            for i in 0..<marks.count {
                total += marks[i]
            }
            print(total)
            """),

        GuideFor(["logic-swift-copy-changed"], "A change made to a copy of a struct",
            "A struct is a value: giving one to a name - var student in a for, or var first = students[0] - copies it. A change to " +
            "the copy is not a change to the one in the array.",
            "The array stays as it was, and Swift says nothing: the line that makes the change looks as if it worked.",
            "Change the item where it is, by its position in the array, with the loop going through the array's .indices.",
            """
            struct Student {
                let name: String
                var mark: Int
            }

            var students = [Student(name: "Ada", mark: 50), Student(name: "Alan", mark: 60)]
            for index in students.indices {
                students[index].mark += 5
            }
            print(students[0].mark)
            """),

        GuideFor(["logic-swift-one-object-repeated"], "One object in every place of an array",
            "Array(repeating: Seat(), count: 3) works Seat() out once and puts what it gives in all three places. Seat is a class, " +
            "so each place holds the same object and not one of its own.",
            "Changing one of them changes them all, as there is only one.",
            "Make a new one for each place: .map { } on a range of numbers runs what is between its braces again for each number, so making the object there makes one each time.",
            """
            final class Seat {
                var taken = false
            }

            let seats = (0..<3).map { _ in Seat() }
            seats[0].taken = true
            print(seats[2].taken)
            """),

        GuideFor(["logic-swift-integer-average"], "A decimal that lost its fraction",
            "In Swift, / of two whole numbers gives a whole number - the part below 1 is thrown away. Double(total / marks.count) " +
            "divides first, so by the time Double( ) makes a decimal of it the fraction is gone.",
            "An average of 3.5 comes out as 3.0, and nothing says that anything was lost.",
            "Make both numbers decimals before they are divided, with Double( ) around each of them.",
            """
            func average(_ marks: [Int]) -> Double {
                let total = marks.reduce(0, +)
                return Double(total) / Double(marks.count)
            }

            print(average([3, 4]))
            """),

        GuideFor(["logic-swift-read-before-made"], "A value read above the line that gives it",
            "The lines of main.swift run from the top down. A name made with let or var has its value only once its own line has " +
            "run, but Swift lets lines above it read it.",
            "What is read is whatever empty memory holds: a whole number is 0, and text or an array stops the program with no " +
            "message that says why.",
            "Put the line that gives the value above the first line that reads it.",
            """
            let total = 60
            print("Out of \(total)")
            print("Half is \(total / 2)")
            """),

        GuideFor(["logic-swift-float-equality"], "Decimal numbers compared exactly",
            "A Double holds most decimals only nearly: 0.1 + 0.2 is 0.30000000000000004, so it is not equal to 0.3.",
            "The comparison is false although the numbers are the same on paper, and a loop that waits for it may never end.",
            "Ask whether the difference is tiny: abs(total - 0.3) < 1e-9.",
            """
            let first = 0.1
            let total = first + 0.2
            print(abs(total - 0.3) < 1e-9 ? "same" : "different")
            """),

        GuideFor(["logic-swift-nan-comparison"], "Comparing with NaN",
            "NaN means 'not a number' - what a calculation gives when it has no answer as a number, such as 0.0 / 0.0. By the " +
            "rules, NaN is not equal to anything, not even itself, so value == Double.nan is false even when value is NaN.",
            "A comparison with == is false, and with != true, so a value that is NaN is never noticed.",
            "Ask the number's own .isNaN, which is true only for NaN.",
            """
            let value = Double("nan") ?? 0
            print(value.isNaN ? "missing" : "there")
            """),

        GuideFor(["logic-swift-percent-divided-first"], "A percentage that divides first",
            "In Swift, / of two whole numbers gives a whole number - the part below 1 is thrown away. In score / total * 100 the " +
            "division comes first, so for 45 out of 60 it is 0, and 0 * 100 is 0.",
            "Every score below the total comes out as 0%, and Swift says nothing of it.",
            "Multiply by 100 first, then divide, so only the last division drops a fraction: 45 * 100 / 60 is 75.",
            """
            let score = 45
            let total = 60
            print(score * 100 / total)
            """),

        GuideFor(["logic-swift-odd-test-negative"], "An odd number looked for with % 2 == 1",
            "% gives what is left over with the sign of the number divided, so -3 % 2 is -1, not 1. Asking whether what is left is " +
            "1 finds the odd numbers above 0 and misses those below.",
            "Odd numbers below zero are taken for even ones, and Swift says nothing.",
            "Ask whether it is not 0: number % 2 != 0 is true for every odd number.",
            """
            func isOdd(_ n: Int) -> Bool {
                return n % 2 != 0
            }

            print(isOdd(-3))
            """),

        GuideFor(["logic-swift-branch-never-reached"], "An else if that can never run",
            "An if - else if chain takes the first branch whose test passes. If an earlier test lets through every value a later " +
            "one does - mark >= 40 before mark >= 70 - the later branch never gets a value.",
            "That branch never runs, so no input can test it, and Swift says nothing.",
            "Put the strictest test first - for a ladder of >=, the highest first.",
            """
            func grade(_ mark: Int) -> String {
                if mark >= 70 {
                    return "first"
                } else if mark >= 40 {
                    return "pass"
                }
                return "fail"
            }

            print(grade(75))
            """),
    ];
}
