using static FixFinder.Core.Checking.Guides.LogicGuides;

namespace FixFinder.Core.Checking.Guides;

/// <summary>
/// What following every value through a Swift program finds, and what programs Swift 6.4.4 built were seen to do about each. Every example
/// is a whole program, and SwiftLiveTests builds each one, fails on any warning, and runs it.
/// </summary>
internal static class SwiftAnalysisGuides
{
    /// <summary>What a check of Swift's own does to a program when it fails: no catch can stop it.</summary>
    private const string StopsThere = "The program ends at this line, and nothing after it runs. do and catch cannot stop that: it is not an error a program can catch.";

    public static IReadOnlyList<GuideEntry> All { get; } =
    [
        GuideFor(["analysis-null-used"], "! on something that is nil",
            "! says that a value is certainly there. On one way through the code it is nil - nothing at all - when it reaches this line: a dictionary gives nil for a key it does not have, and " +
            "first gives nil for an empty list.",
            "Swift stops with \"Unexpectedly found nil while unwrapping an Optional value\". " + StopsThere,
            "Do not promise it. Open it with if let, and inside that the value is there - or say with ?? what to use instead.",
            """
            let ages = ["Ada": 36]
            if let age = ages["Bob"] {
                print("next year: \(age + 1)")
            } else {
                print("no age for Bob")
            }
            """),

        GuideFor(["analysis-division-by-zero"], "Dividing by something that can be zero",
            "Nothing can be split into zero parts, so a whole number divided by 0 has no answer, and neither does what is left over, which % gives. The count of something empty is 0, which is " +
            "the usual way it happens. Axiom followed the values along one way through the code and found the number on the bottom can be 0 by this line.",
            "Swift stops with \"Division by zero\". " + StopsThere + " Doubles do not stop: 5.0 / 0.0 is inf, and 0.0 / 0.0 is nan.",
            "Check the number on the bottom first, and decide what the answer should be when it is 0 - nil says plainly that there is none.",
            """
            func average(_ marks: [Int]) -> Int? {
                if marks.isEmpty {
                    return nil
                }
                return marks.reduce(0, +) / marks.count
            }

            print(average([]) ?? "no marks")
            print(average([70, 80]) ?? "no marks")
            """),

        GuideFor(["analysis-empty-collection"], "Taking an item from something empty",
            "removeFirst() and removeLast() need at least one item to take. Axiom followed the values along one way through the code and found there can be none by this line.",
            "Swift stops with \"Can't remove first element from an empty collection\", or last. " + StopsThere,
            "Check isEmpty first, or use popLast(), which gives nil when there is nothing.",
            """
            var waiting = ["Ada", "Bob"]
            while !waiting.isEmpty {
                print(waiting.removeFirst())
            }
            print(waiting.popLast() ?? "nobody is waiting")
            """),

        GuideFor(["analysis-index-out-of-range"], "Asking for a position that does not exist",
            "Positions start at 0, so a list of 3 items has positions 0, 1 and 2 - the last is always one less than the count. Axiom followed the values to this line and found the position is not one of them.",
            "Swift stops with \"Index out of range\". " + StopsThere,
            "Keep the position below the count: a loop over the collection's own indices does, and so does a range written with ..<.",
            """
            let marks = [70, 80, 90]
            for i in marks.indices {
                print(marks[i])
            }
            let wanted = 3
            print(wanted < marks.count ? marks[wanted] : 0)
            """),

        GuideFor(["analysis-range-backwards"], "A range that ends before it starts",
            "1...count holds the numbers from 1 up to count. A range only goes up, so the number after the dots can be no smaller than the one before them - and when count is 0, it is.",
            "Swift stops with \"Range requires lowerBound <= upperBound\", and does not take it as a range with nothing in it. " + StopsThere,
            "Use 0..<count, which is empty when count is 0. Where the end can be smaller, stride goes round no times, and with by: -1 it counts down.",
            """
            let marks: [Int] = []
            for i in 0..<marks.count {
                print(marks[i])
            }
            for left in stride(from: 3, through: 1, by: -1) {
                print(left)
            }
            """),

        GuideFor(["analysis-below-zero"], "A number taken below what its type holds",
            "A UInt holds no number below 0. Here one is taken below it.",
            "Swift stops with \"arithmetic overflow\" and does not go round to the largest number. " + StopsThere,
            "Use Int, which holds numbers below 0 - Swift's own counts are Int for this reason - or check which of the two is larger first.",
            """
            let marks = [60, 72]
            let left = marks.count - 3
            print(left)
            """),

        GuideFor(["analysis-contract-broken"], "A call that breaks what the function checks for",
            "The function being called checks what it is given - with precondition, assert, or an if that throws - and refuses what it cannot work with. This call gives it a value that check turns away, " +
            "every time.",
            "The check does its job, and the program stops whenever this call is made - unless it throws an error and a do and catch is waiting for it.",
            "Pass a value the function takes - or, if this value should be allowed, change the check inside the function.",
            """
            func share(_ total: Int, among people: Int) -> Int {
                precondition(people > 0, "there has to be someone to share with")
                return total / people
            }

            print(share(12, among: 4))
            """),

        GuideFor(["analysis-loop-never-ends"], "A loop that never ends",
            "A while loop goes round until its test is false. Nothing inside this one changes anything the test asks about, so if it is true once it stays true for ever.",
            "The program stays in this loop and never gets any further: it looks frozen until it is closed, with Ctrl+C in a terminal.",
            "Change what the test asks about inside the loop, or leave the loop with break.",
            """
            var left = 3
            while left > 0 {
                print(left)
                left -= 1
            }
            """),

        GuideFor(["analysis-loop-can-get-stuck"], "A loop that can come back round with nothing changed",
            "A loop ends when its variables move far enough - low and high meeting, say. Here there is a situation where going round once leaves them exactly where they were, so every time round " +
            "after that is the same.",
            "The program hangs, often only for some inputs - such as two items left in a search that halves what it looks through.",
            "Make every way through the loop move its variables closer to the end: one past the middle, not onto it.",
            """
            func find(_ wanted: Int, in marks: [Int]) -> Int? {
                var low = 0
                var high = marks.count - 1
                while low <= high {
                    let middle = (low + high) / 2
                    if marks[middle] == wanted { return middle }
                    if marks[middle] < wanted { low = middle + 1 } else { high = middle - 1 }
                }
                return nil
            }

            print(find(40, in: [10, 20, 30, 40]) ?? "not there")
            """),

        GuideFor(["analysis-loop-never-runs"], "A loop that never runs",
            "A loop asks its question before its first time round, and here the answer is already no: a range such as 0..<0 holds nothing, and neither does a stride that steps away from its end.",
            "Whatever the loop was meant to do - count, total, search - never happens.",
            "Check where it starts, where it ends and which way it goes. stride needs by: -1 to count down.",
            """
            for n in stride(from: 3, through: 1, by: -1) {
                print(n)
            }
            """),

        GuideFor(["analysis-recursion-never-ends"], "A function that never stops calling itself",
            "A function that calls itself needs a case where it does not, and every call has to come nearer to it. Here there is a way in that never gets there.",
            "Each call takes some room until there is none left, and the program stops with a stack overflow.",
            "Put the smallest case first, and give each call something smaller than what this one was given.",
            """
            func total(_ n: Int) -> Int {
                if n <= 0 { return 0 }
                return n + total(n - 1)
            }

            print(total(4))
            """),

        GuideFor(["analysis-always-true"], "A condition that is always true",
            "A condition is meant to decide between two things. Axiom followed the values to this point and found it is true every time the program gets here, so it decides nothing.",
            "Whatever should happen when it is false never does. It usually means the test is not quite what was intended: two parts joined with || where && was meant, for one.",
            "Check the comparison and which value it tests - or take the test out, when what it says is already certain.",
            """
            func passes(_ mark: Int) -> Bool {
                return mark >= 0 && mark <= 100
            }

            print(passes(50))
            print(passes(150))
            """),

        GuideFor(["analysis-never-true"], "A condition that can never be true",
            "The code of an if runs only when its condition is true. Axiom followed the values to this point and found it is false however the program gets here. An else if after a wider test is " +
            "one way: mark >= 70 is never asked about once mark >= 40 has taken every such mark.",
            "What it was meant to deal with is not dealt with.",
            "Check the comparison and the order of the tests: the narrowest goes first.",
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

        GuideFor(["analysis-overwritten-before-read"], "A value worked out and then lost",
            "This line gives a variable a value, and before anything reads it another line gives it a new one. So what was worked out here is thrown away.",
            "The program runs, and the answer leaves this step out.",
            "Use the first value in working out the second, keep it in a variable of its own - or take the line out if it is not needed.",
            """
            var total = 5 + 3
            total = total * 2
            print(total)
            """),

        GuideFor(["analysis-value-never-read"], "A value nothing reads",
            "A variable is given a value here, and nothing after it looks at the variable again.",
            "The line changes nothing the program does. Often another variable was meant, or the line that should use this one is missing.",
            "Use the value where it was meant to be used, or take the line out.",
            """
            let price = 10
            let withTax = price * 12 / 10
            print(withTax)
            """),

        GuideFor(["analysis-parameter-ignored"], "A value passed in and never used",
            "The function takes a value and never looks at it: whatever a call passes, the answer is the same.",
            "Calls that pass different values get the same answer, which is hard to see from where they are.",
            "Use the parameter where the function works out its answer, or take it out of the function and its calls.",
            """
            func discounted(_ price: Int, by percent: Int) -> Int {
                return price - price * percent / 100
            }

            print(discounted(200, by: 10))
            """),

        GuideFor(["analysis-total-replaced-each-time"], "A total replaced each time round instead of added to",
            "The loop is meant to build something up, and this line gives the variable a new value each time round without using the one it had.",
            "Only the last item counts.",
            "Add to what is there: write += in place of =, or give it itself plus what is added.",
            """
            var total = 0
            for mark in [4, 5, 6] {
                total += mark
            }
            print(total)
            """),

        GuideFor(["analysis-flag-never-set"], "A flag a loop never sets",
            "A variable starts as false to say \"not found yet\", and the loop that should set it to true never does. So it says the same whatever the loop saw.",
            "What the program does after the loop does not depend on the loop at all.",
            "Set it inside the loop where the thing is found - or ask contains, which does the whole search.",
            """
            let names = ["Ada", "Bob"]
            var found = false
            for name in names {
                if name == "Bob" {
                    found = true
                }
            }
            print(found)
            print(names.contains("Bob"))
            """),

        GuideFor(["analysis-count-out-of-step"], "A count left out of step",
            "A variable counts what is in a collection, and here one changes without the other.",
            "From here on the count is wrong, and everything worked out from it.",
            "Change both together - or ask the collection for its count, which is never out of step.",
            """
            struct Shelf {
                private var books: [String] = []

                mutating func add(_ title: String) {
                    books.append(title)
                }

                func count() -> Int {
                    return books.count
                }
            }

            var shelf = Shelf()
            shelf.add("Emma")
            print(shelf.count())
            """),

        GuideFor(["analysis-inner-loop-shares-counter"], "An inner loop that counts with the outer loop's variable",
            "Two loops, one inside the other, count with the same variable, so the inner one moves the outer one's count on.",
            "The outer loop skips some of its turns, or never ends.",
            "Give the inner loop a variable of its own. A for loop makes one by itself.",
            """
            for row in 1...2 {
                for column in 1...3 {
                    print(row * column)
                }
            }
            """),

        GuideFor(["analysis-changed-before-refusing"], "Changing an object, then refusing the call",
            "The function changes what the object holds, and only then checks whether the call is allowed, and throws. The change stays.",
            "A call that was refused has still taken the money or added the item.",
            "Make every check first, and change the object only once they have all passed.",
            """
            enum BankError: Error { case tooLittle }

            struct Account {
                var balance: Int

                mutating func withdraw(_ amount: Int) throws {
                    guard amount <= balance else { throw BankError.tooLittle }
                    balance -= amount
                }
            }

            var account = Account(balance: 50)
            do {
                try account.withdraw(80)
            } catch {
                print("not enough")
            }
            print(account.balance)
            """),

        GuideFor(["analysis-caller-unchecked"], "A result most places check for nil, not checked here",
            "The function can give back nil, and most of the places that call it look at that first. This one does not.",
            "On the day it gives nil, this is the call that stops the program.",
            "Open the result with if let or guard let, as the other calls do, or say with ?? what to use instead.",
            """
            func find(_ name: String, in names: [String]) -> Int? {
                return names.firstIndex(of: name)
            }

            let names = ["Ada", "Bob"]
            if let place = find("Bob", in: names) {
                print(place)
            }
            print(find("Cy", in: names) ?? -1)
            """),
    ];
}
