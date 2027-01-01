using static FixFinder.Core.Checking.Guides.LogicGuides;

namespace FixFinder.Core.Checking.Guides;

/// <summary>
/// Guides for the logic checks of Kotlin programs, each explained for someone new to programming. Every example was built with Kotlin
/// 2.5.0, with no error and no warning, and run with Java 21.
/// </summary>
internal static class KotlinPatternGuides
{
    public static IReadOnlyList<GuideEntry> All { get; } =
    [
        GuideFor(["logic-kotlin-range-to-size"], "A loop that runs one past the end",
            "0..marks.size counts from 0 up to and including marks.size. But the positions in a list, an array or a text run from 0 to one " +
            "less than its size - a list of 3 items has positions 0, 1 and 2 - so the loop's last time round asks for a position that is " +
            "not there. marks.indices gives exactly the positions there are, and 0 until marks.size stops one before the size.",
            "The last time round stops the program with an index out of bounds, after the earlier ones have already run.",
            "Loop over the collection's indices, or count with until in place of the two dots.",
            """
            fun main() {
                val marks = listOf(70, 80, 90)
                for (i in marks.indices) {
                    println(marks[i])
                }
            }
            """),

        GuideFor(["logic-kotlin-part-outside-braces"], "A part of a value asked for in text without { }",
            "In a text, $ puts in the one name that comes straight after it, and nothing more. So \"$word.length\" is the value of word " +
            "followed by the letters .length: for \"abc\" it prints abc.length. ${ } takes anything that has a value, such as a part of " +
            "something or a sum.",
            "The text shows the whole value and then a dot and a name, where a number or a part of it was meant, and Kotlin says nothing.",
            "Put the whole of it in curly brackets, straight after the $.",
            """
            fun main() {
                val word = "abc"
                println("It has ${word.length} letters")
            }
            """),

        GuideFor(["logic-kotlin-array-printed"], "An array printed as it is",
            "A list prints its items - [70, 80, 90] - but an array has no text of its own for them. Printed as it is, on its own or put " +
            "into a text with $, it shows its kind and a code, such as [I@4563e9ab. Kotlin 2.5.0 says nothing of it.",
            "The output shows [I@ or [Ljava.lang and a code instead of the items.",
            "Print the items with joinToString(), which writes them with a comma between each.",
            """
            fun main() {
                val marks = intArrayOf(70, 80, 90)
                println(marks.joinToString())
            }
            """),

        GuideFor(["logic-kotlin-integer-average"], "A decimal that lost its fraction",
            "Dividing one whole number by another in Kotlin gives a whole number: the part after the point is dropped, so 7 / 2 is 3. " +
            "toDouble() around the answer cannot bring the fraction back, as it is already gone: (7 / 2).toDouble() is 3.0. Making one of " +
            "the numbers a Double first makes the division a decimal one.",
            "Averages and percentages come out rounded down to a whole number, with no error to say so.",
            "Turn the first number into a Double before dividing.",
            """
            fun main() {
                val total = 7
                val count = 2
                println(total.toDouble() / count)
            }
            """),

        GuideFor(["logic-kotlin-text-identity"], "Texts compared with ===",
            "=== asks whether two names stand for the very same object in memory. == asks whether the two are equal, which for text means " +
            "that they hold the same letters. Text that was typed in, or put together while the program runs, is an object of its own, so " +
            "=== says false for it even when every letter is the same.",
            "The comparison is false for text that looks the same, so the code it guards does not run when it should.",
            "Use == to compare what the texts say, and != for the opposite.",
            """
            fun main() {
                val typed = "YES".lowercase()
                if (typed == "yes") {
                    println("carrying on")
                }
            }
            """),

        GuideFor(["logic-kotlin-regex-as-text"], "A regular expression given as plain text",
            "Kotlin's split and replace look for the text they are given letter for letter. \"\\\\s+\" is a regular expression for one or more " +
            "spaces, but given as a text it is looked for as a backslash, an s and a plus. Regex(\"\\\\s+\") says that it is a pattern. " +
            "Java's split reads its text as a pattern, so code brought over from Java can change its meaning.",
            "Nothing is found, so the text comes back whole and unchanged, with no error.",
            "Put the pattern in Regex(...).",
            """
            fun main() {
                val words = "one  two three".split(Regex("\\s+"))
                println(words.size)
            }
            """),

        GuideFor(["logic-kotlin-rows-shared"], "A grid whose rows are all the same list",
            "MutableList(2) { row } works out what is in the curly brackets once for each place - and row is one list, made before, so both " +
            "places hold that same list. Every row of the grid is the same row.",
            "Changing one cell changes it in every row, and Kotlin says nothing.",
            "Make each row inside the curly brackets, or a copy of it with toMutableList() or copyOf(), so there is a new one for each place.",
            """
            fun main() {
                val grid = MutableList(2) { mutableListOf(0, 0) }
                grid[0][0] = 1
                println(grid)
            }
            """),

        GuideFor(["logic-kotlin-char-as-number"], "The code of a character used as its digit",
            "Every character is stored as a number, its code, and code gives that number: '5'.code is 53. The digit it shows is another " +
            "number, which digitToInt() gives: '5'.digitToInt() is 5.",
            "Numbers worked out from digits are far too big, and Kotlin says nothing.",
            "Take the digit's value with digitToInt().",
            """
            fun main() {
                var total = 0
                for (digit in "123") {
                    total += digit.digitToInt()
                }
                println(total)
            }
            """),

        GuideFor(["logic-kotlin-float-equality"], "Decimal numbers compared exactly",
            "Computers store fractions like 0.1 in binary, where most of them can only be stored approximately - the way 1/3 can only be " +
            "written as 0.333... in decimal. Adding them leaves a tiny error, so 0.1 + 0.2 is 0.30000000000000004, and total == 0.3 is false.",
            "An exact comparison fails even when the numbers are equal for every practical purpose, so the code it guards never runs.",
            "Check that the difference is smaller than a tiny tolerance, with abs.",
            """
            fun main() {
                val total = 0.1 + 0.2
                if (kotlin.math.abs(total - 0.3) < 1e-9) {
                    println("equal")
                }
            }
            """),

        GuideFor(["logic-kotlin-nan-comparison"], "Comparing with NaN",
            "NaN means 'not a number' - a value a calculation gives when it has no answer as a number, such as the average of an empty list. " +
            "By the rules, NaN is not equal to anything, not even itself, so value == Double.NaN is false even when value is NaN. Kotlin " +
            "2.5.0 says nothing of it.",
            "A comparison with == is false, and with != true, so a value that is NaN is never noticed.",
            "Test with isNaN().",
            """
            fun main() {
                val average = listOf<Int>().average()
                if (average.isNaN()) {
                    println("no marks yet")
                }
            }
            """),

        GuideFor(["logic-kotlin-constant-overflow"], "Whole numbers too big for an Int",
            "365 * 24 * 60 * 60 * 1000 is worked out in Ints, because every number in it is one - and an Int holds nothing above " +
            "2,147,483,647. The product, 31,536,000,000, wraps round to 1,471,228,928 before it is stored anywhere, even in a Long. " +
            "Kotlin says nothing.",
            "The number is wrong, and nothing says so: the milliseconds in a year come out as 1471228928.",
            "Make the first number a Long with an L - 365L * 24 * 60 * 60 * 1000 - so the arithmetic is done in Longs.",
            """
            fun main() {
                val millisPerYear = 365L * 24 * 60 * 60 * 1000
                println(millisPerYear)
            }
            """),

        GuideFor(["logic-kotlin-numbers-joined-as-text"], "Numbers joined to text instead of added",
            "+ works from left to right. \"Total: \" + first comes first, and gives text - so the + after it joins second to that text, " +
            "rather than adding it to first. With 7 and 2 the line prints Total: 72.",
            "The numbers are written side by side, not added, and Kotlin says nothing of it.",
            "Put brackets round the numbers, so they are added first - or put the sum into the text with ${ }.",
            """
            fun main() {
                val first = 7
                val second = 2
                println("Total: " + (first + second))
            }
            """),

        GuideFor(["logic-kotlin-percent-divided-first"], "A percentage that divides first",
            "In Kotlin, / of two whole numbers gives a whole number - the part below 1 is thrown away. In score / total * 100 the division " +
            "comes first, so for 45 out of 60 it is 0, and 0 * 100 is 0.",
            "Every score below the total comes out as 0%, and Kotlin says nothing of it.",
            "Multiply by 100 first, then divide, so only the last division drops a fraction: 45 * 100 / 60 is 75.",
            """
            fun main() {
                val score = 45
                val total = 60
                println(score * 100 / total)
            }
            """),

        GuideFor(["logic-kotlin-compare-to-one"], "compareTo compared with 1 or -1",
            "compareTo gives back a negative number when the first comes before the second, zero when they are equal, and a positive number " +
            "when it comes after - but not only -1 and 1. \"apple\".compareTo(\"cherry\") is -2, so == -1 is false although apple does come " +
            "first.",
            "The comparison is false for most pairs that do come first or after, and Kotlin says nothing of it.",
            "Compare the two with < or >, or ask for the sign alone: < 0 for before, > 0 for after.",
            """
            fun main() {
                println("apple".compareTo("cherry") < 0)
            }
            """),

        GuideFor(["logic-kotlin-odd-test-negative"], "An odd number looked for with % 2 == 1",
            "% gives what is left over with the sign of the number divided, so -3 % 2 is -1, not 1. Asking whether what is left is 1 " +
            "finds the odd numbers above 0 and misses those below.",
            "Odd numbers below zero are taken for even ones, and Kotlin says nothing.",
            "Ask whether it is not 0: number % 2 != 0 is true for every odd number.",
            """
            fun main() {
                val number = -3
                println(number % 2 != 0)
            }
            """),

        GuideFor(["logic-kotlin-branch-never-reached"], "An else if that can never run",
            "An if - else if chain, like a when with a test on each line, takes the first branch whose test passes. If an earlier test lets " +
            "through every value a later one does - score >= 50 before score >= 70 - the later branch never gets a value.",
            "That branch never runs, so no input can test it, and Kotlin says nothing.",
            "Put the strictest test first - for a ladder of >=, the highest first.",
            """
            fun main() {
                val score = "75".toInt()
                val grade = when {
                    score >= 70 -> "B"
                    score >= 50 -> "C"
                    else -> "F"
                }
                println(grade)
            }
            """),

        GuideFor(["logic-kotlin-loop-never-runs"], "A count down written as 10..1",
            "10..1 counts up from 10, and 10 is already past 1 - so it holds nothing, and a loop over it runs no times at all. The same is " +
            "true of 10 until 0. downTo counts down.",
            "Nothing in the loop ever runs, and Kotlin says nothing.",
            "Count down with downTo: 10 downTo 1.",
            """
            fun main() {
                for (count in 3 downTo 1) {
                    println(count)
                }
            }
            """),
    ];
}
