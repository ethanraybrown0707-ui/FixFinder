using static FixFinder.Core.Checking.Guides.LogicGuides;

namespace FixFinder.Core.Checking.Guides;

/// <summary>
/// What following every value through a Kotlin program finds, and what programs Kotlin 2.5.0 built were seen to do about each when Java
/// 21 ran them. Every example is a whole program, and KotlinLiveTests builds each one, fails on any warning, and runs it.
/// </summary>
internal static class KotlinAnalysisGuides
{
    /// <summary>What an exception nothing catches does to a program: it was seen to end there, with exit code 1.</summary>
    private const string StopsThere = "The program ends at this line, and nothing after it runs.";

    public static IReadOnlyList<GuideEntry> All { get; } =
    [
        GuideFor(["analysis-null-used"], "!! on something that is null",
            "!! says that a value is certainly there. On one way through the code it is null - nothing at all - when it reaches this line: a map gives null for a key it does not have, and " +
            "find gives null when nothing matches.",
            "Kotlin stops with a NullPointerException, which has no message. " + StopsThere,
            "Do not promise it. Test for null first, and inside that if Kotlin knows the value is there - or say with ?: what to use instead.",
            """
            fun main() {
                val ages = mapOf("Ada" to 36)
                val age = ages["Bob"]
                if (age != null) {
                    println("next year: ${age + 1}")
                } else {
                    println("no age for Bob")
                }
            }
            """),

        GuideFor(["analysis-division-by-zero"], "Dividing by something that can be zero",
            "Nothing can be split into zero parts, so a whole number divided by 0 has no answer, and neither does what is left over, which % gives. The size of something empty is 0, which is " +
            "the usual way it happens. Axiom followed the values along one way through the code and found the number on the bottom can be 0 by this line.",
            "Kotlin stops with \"ArithmeticException: / by zero\". " + StopsThere + " Doubles do not stop: 5.0 / 0.0 is Infinity, and 0.0 / 0.0 is NaN.",
            "Check the number on the bottom first, and decide what the answer should be when it is 0 - null says plainly that there is none.",
            """
            fun average(marks: List<Int>): Int? {
                if (marks.isEmpty()) {
                    return null
                }
                return marks.sum() / marks.size
            }

            fun main() {
                println(average(emptyList()))
                println(average(listOf(70, 80)))
            }
            """),

        GuideFor(["analysis-empty-collection"], "Taking an item from something empty",
            "first(), last(), max(), removeFirst() and their like need at least one item to give back. Axiom followed the values along one way through the code and found there can be none by this line.",
            "Kotlin stops with a NoSuchElementException. For first() on an empty list it says \"List is empty.\"; for max() it says nothing more. " + StopsThere,
            "Check isEmpty() first, or use the one that gives null when there is nothing: firstOrNull(), lastOrNull(), maxOrNull(), removeFirstOrNull().",
            """
            fun main() {
                val waiting = mutableListOf("Ada")
                while (waiting.isNotEmpty()) {
                    println(waiting.removeFirst())
                }
                println(waiting.firstOrNull() ?: "nobody is waiting")
            }
            """),

        GuideFor(["analysis-index-out-of-range"], "Asking for a position that does not exist",
            "Positions start at 0, so a list of 3 items has positions 0, 1 and 2 - the last is always one less than the size. Axiom followed the values to this line and found the position is past the end.",
            "Kotlin stops with an exception that says which position was asked for: \"Index 3 out of bounds for length 3\". " + StopsThere,
            "Keep the position below the size: a loop over the collection's own indices does, and so does a range that stops before its size. getOrNull gives null for a position that is not there.",
            """
            fun main() {
                val marks = listOf(70, 80, 90)
                for (i in marks.indices) {
                    println(marks[i])
                }
                println(marks.getOrNull(3))
            }
            """),

        GuideFor(["analysis-contract-broken"], "A call that breaks what the function checks for",
            "The function being called checks what it is given - with require, check, or an if that throws - and refuses what it cannot work with. This call gives it a value that check turns away, " +
            "every time.",
            "The check does its job, and the program stops with its exception whenever this call is made.",
            "Pass a value the function takes - or, if this value should be allowed, change the check inside the function.",
            """
            fun share(total: Int, people: Int): Int {
                require(people > 0) { "there has to be someone to share with" }
                return total / people
            }

            fun main() {
                println(share(12, 4))
            }
            """),

        GuideFor(["analysis-loop-never-ends"], "A loop that never ends",
            "A while loop goes round until its test is false. Nothing inside this one changes anything the test asks about, so if it is true once it stays true for ever.",
            "The program stays in this loop and never gets any further: it looks frozen until it is closed, with Ctrl+C in a terminal.",
            "Change what the test asks about inside the loop, or leave the loop with break.",
            """
            fun main() {
                var left = 3
                while (left > 0) {
                    println(left)
                    left--
                }
            }
            """),

        GuideFor(["analysis-loop-can-get-stuck"], "A loop that can come back round with nothing changed",
            "A loop ends when its variables move far enough - low and high meeting, say. Here there is a situation where going round once leaves them exactly where they were, so every time round " +
            "after that is the same.",
            "The program hangs, often only for some inputs - such as two items left in a search that halves what it looks through.",
            "Make every way through the loop move its variables closer to the end: one past the middle, not onto it.",
            """
            fun find(marks: List<Int>, wanted: Int): Int {
                var low = 0
                var high = marks.size - 1
                while (low <= high) {
                    val middle = (low + high) / 2
                    if (marks[middle] == wanted) return middle
                    if (marks[middle] < wanted) low = middle + 1 else high = middle - 1
                }
                return -1
            }

            fun main() {
                println(find(listOf(10, 20, 30, 40), 40))
            }
            """),

        GuideFor(["analysis-loop-never-runs"], "A loop that never runs",
            "A loop asks its question before its first time round, and here the answer is already no. A range that counts up, such as 3..1, holds nothing at all when it starts above where it ends.",
            "Whatever the loop was meant to do - count, total, search - never happens.",
            "Check where it starts and which way it goes. To count down, use downTo.",
            """
            fun main() {
                for (n in 3 downTo 1) {
                    println(n)
                }
            }
            """),

        GuideFor(["analysis-recursion-never-ends"], "A function that never stops calling itself",
            "A function that calls itself needs a case where it does not, and every call has to come nearer to it. Here there is a way in that never gets there.",
            "Each call takes some room until there is none left, and the program stops with a StackOverflowError.",
            "Put the smallest case first, and give each call something smaller than what this one was given.",
            """
            fun total(n: Int): Int {
                if (n <= 0) return 0
                return n + total(n - 1)
            }

            fun main() {
                println(total(4))
            }
            """),

        GuideFor(["analysis-always-true"], "A condition that is always true",
            "A condition is meant to decide between two things. Axiom followed the values to this point and found it is true every time the program gets here, so it decides nothing.",
            "Whatever should happen when it is false never does. It usually means the test is not quite what was intended: two parts joined with || where && was meant, for one.",
            "Check the comparison and which value it tests - or take the test out, when what it says is already certain.",
            """
            fun passes(mark: Int): Boolean {
                return mark >= 0 && mark <= 100
            }

            fun main() {
                println(passes(50))
                println(passes(150))
            }
            """),

        GuideFor(["analysis-never-true"], "A condition that can never be true",
            "The code of an if runs only when its condition is true. Axiom followed the values to this point and found it is false however the program gets here. An else if after a wider test is " +
            "one way: mark >= 70 is never asked about once mark >= 40 has taken every such mark.",
            "What it was meant to deal with is not dealt with.",
            "Check the comparison and the order of the tests: the narrowest goes first.",
            """
            fun grade(mark: Int): String {
                return when {
                    mark >= 70 -> "first"
                    mark >= 40 -> "pass"
                    else -> "fail"
                }
            }

            fun main() {
                println(grade(75))
            }
            """),

        GuideFor(["analysis-overwritten-before-read"], "A value worked out and then lost",
            "This line gives a variable a value, and before anything reads it another line gives it a new one. So what was worked out here is thrown away.",
            "The program runs, and the answer leaves this step out.",
            "Use the first value in working out the second, keep it in a variable of its own - or take the line out if it is not needed.",
            """
            fun main() {
                var total = 5 + 3
                total = total * 2
                println(total)
            }
            """),

        GuideFor(["analysis-value-never-read"], "A value nothing reads",
            "A variable is given a value here, and nothing after it looks at the variable again.",
            "The line changes nothing the program does. Often another variable was meant, or the line that should use this one is missing.",
            "Use the value where it was meant to be used, or take the line out.",
            """
            fun main() {
                val price = 10
                val withTax = price * 12 / 10
                println(withTax)
            }
            """),

        GuideFor(["analysis-parameter-ignored"], "A value passed in and never used",
            "The function takes a value and never looks at it: whatever a call passes, the answer is the same.",
            "Calls that pass different values get the same answer, which is hard to see from where they are.",
            "Use the parameter where the function works out its answer, or take it out of the function and its calls.",
            """
            fun discounted(price: Int, percent: Int): Int {
                return price - price * percent / 100
            }

            fun main() {
                println(discounted(200, 10))
            }
            """),

        GuideFor(["analysis-changed-while-looping"], "Changing a list while a loop goes through it",
            "A for loop is going through this collection, and a line inside the loop adds to it or takes from it. The loop cannot go on through a collection that is not the one it started with.",
            "Kotlin stops with a ConcurrentModificationException the next time round. When the change comes on the last item but one, it was seen to stop early and say nothing, leaving an item " +
            "never looked at.",
            "Use removeAll { }, which takes out everything that matches in one go, or go through a copy with toList().",
            """
            fun main() {
                val marks = mutableListOf(35, 60, 20, 80)
                marks.removeAll { it < 40 }
                println(marks)
            }
            """),

        GuideFor(["analysis-total-replaced-each-time"], "A total replaced each time round instead of added to",
            "The loop is meant to build something up, and this line gives the variable a new value each time round without using the one it had.",
            "Only the last item counts.",
            "Add to what is there: write += in place of =, or give it itself plus what is added.",
            """
            fun main() {
                var total = 0
                for (mark in listOf(4, 5, 6)) {
                    total += mark
                }
                println(total)
            }
            """),

        GuideFor(["analysis-flag-never-set"], "A flag a loop never sets",
            "A variable starts as false to say \"not found yet\", and the loop that should set it to true never does. So it says the same whatever the loop saw.",
            "What the program does after the loop does not depend on the loop at all.",
            "Set it inside the loop where the thing is found - or ask any { }, which does the whole search.",
            """
            fun main() {
                val names = listOf("Ada", "Bob")
                var found = false
                for (name in names) {
                    if (name == "Bob") {
                        found = true
                    }
                }
                println(found)
                println(names.any { it == "Bob" })
            }
            """),

        GuideFor(["analysis-count-out-of-step"], "A count left out of step",
            "A variable counts what is in a collection, and here one changes without the other.",
            "From here on the count is wrong, and everything worked out from it.",
            "Change both together - or ask the collection for its size, which is never out of step.",
            """
            class Shelf {
                private val books = mutableListOf<String>()

                fun add(title: String) {
                    books.add(title)
                }

                fun count(): Int = books.size
            }

            fun main() {
                val shelf = Shelf()
                shelf.add("Emma")
                println(shelf.count())
            }
            """),

        GuideFor(["analysis-inner-loop-shares-counter"], "An inner loop that counts with the outer loop's variable",
            "Two loops, one inside the other, count with the same variable, so the inner one moves the outer one's count on.",
            "The outer loop skips some of its turns, or never ends.",
            "Give the inner loop a variable of its own. A for loop makes one by itself.",
            """
            fun main() {
                for (row in 1..2) {
                    for (column in 1..3) {
                        print("${row * column} ")
                    }
                    println()
                }
            }
            """),

        GuideFor(["analysis-changed-before-refusing"], "Changing an object, then refusing the call",
            "The function changes what the object holds, and only then checks whether the call is allowed, and throws. The change stays.",
            "A call that was refused has still taken the money or added the item.",
            "Make every check first, and change the object only once they have all passed.",
            """
            class Account(private var balance: Int) {
                fun withdraw(amount: Int) {
                    require(amount <= balance) { "not enough money" }
                    balance -= amount
                }

                fun shown(): Int = balance
            }

            fun main() {
                val account = Account(50)
                account.withdraw(20)
                println(account.shown())
            }
            """),

        GuideFor(["analysis-resource-not-closed"], "Something opened and never closed",
            "A file or a reader opened here is not closed on at least one way out of the function. What is written to a file is often only put there when it is closed.",
            "The end of the file can be missing, and Windows will not let the file be deleted or renamed while it is open.",
            "Use it inside use { }, which closes it however the block ends - or readText, readLines and writeText, which open and close by themselves.",
            """
            import java.io.File

            fun main() {
                val file = File.createTempFile("marks", ".txt")
                file.bufferedWriter().use { writer ->
                    writer.write("70")
                }
                println(file.readText())
                file.delete()
            }
            """),

        GuideFor(["analysis-used-after-close"], "Using a file after it is closed",
            "The file or reader was closed before this line, and this line asks it for something.",
            "A reader or a writer stops the program with \"IOException: Stream closed\", and a Scanner with \"IllegalStateException: Scanner closed\". " + StopsThere,
            "Do everything that needs it before it is closed: inside use { }, all of it is.",
            """
            import java.io.File

            fun main() {
                val file = File.createTempFile("marks", ".txt")
                file.writeText("70\n80\n")
                val marks = file.bufferedReader().use { reader ->
                    reader.readLines()
                }
                println(marks)
                file.delete()
            }
            """),

        GuideFor(["analysis-caller-unchecked"], "A result most places check for null, not checked here",
            "This function can give back null, and nearly everywhere else its answer is tested for that. Here it is not.",
            "When it does give back null, this line is where things go wrong.",
            "Deal with null here as the other calls do: with an if, or with ?: and what to use instead.",
            """
            fun ageOf(name: String): Int? {
                return mapOf("Ada" to 36)[name]
            }

            fun main() {
                println(ageOf("Ada") ?: "unknown")
                println(ageOf("Bob") ?: "unknown")
            }
            """),

        GuideFor(["analysis-sql-injection"], "SQL built from outside text",
            "Text from outside the program - typed, sent, read from a file - is joined into a piece of SQL. Whoever wrote that text can end the piece it is in and add SQL of their own.",
            "The database runs it: a table can be read, changed or emptied by what somebody typed in a box.",
            "Put a ? where the value goes, in prepareStatement, and give the value with setString. The database then never reads it as SQL.",
            """
            import java.sql.Connection

            fun ageOf(database: Connection, name: String): Int? {
                database.prepareStatement("SELECT age FROM people WHERE name = ?").use { statement ->
                    statement.setString(1, name)
                    statement.executeQuery().use { found ->
                        return if (found.next()) found.getInt("age") else null
                    }
                }
            }

            fun main() {
                println("ageOf asks the database for one person's age")
            }
            """),
    ];
}
