using static FixFinder.Core.Checking.Guides.LogicGuides;

namespace FixFinder.Core.Checking.Guides;

/// <summary>
/// What following every value through a Rust program finds, and what programs rustc 1.98.1 built were seen to do about each.
/// Every example is a whole program, and RustLiveTests compiles each one with rustc, and fails on any warning.
/// </summary>
internal static class RustAnalysisGuides
{
    /// <summary>What a panic does to a program that does not catch it: it was seen to end there, with exit code 101.</summary>
    private const string StopsThere = "The program ends at this line, and nothing after it runs.";

    public static IReadOnlyList<GuideEntry> All { get; } =
    [
        GuideFor(["analysis-division-by-zero"], "Dividing by something that can be zero",
            "Nothing can be split into zero parts, so a whole number divided by 0 has no answer, and neither does what is left over, which % gives. The length of " +
            "something empty is 0, which is the usual way it happens. Axiom followed the values along one way through the code and found the number on the bottom " +
            "of the division can be 0 by this line.",
            "Rust stops with the panic \"attempt to divide by zero\", or for % \"attempt to calculate the remainder with a divisor of zero\". " + StopsThere +
            " For f64 numbers there is no panic: the answer is inf, or NaN for 0.0 / 0.0.",
            "Check the divisor first, and decide what the answer should be when it is 0 - None says plainly that there is none.",
            """
            fn average(marks: &[i32]) -> Option<i32> {
                if marks.is_empty() {
                    return None;
                }
                Some(marks.iter().sum::<i32>() / marks.len() as i32)
            }

            fn main() {
                println!("{:?}", average(&[]));
                println!("{:?}", average(&[70, 80]));
            }
            """),

        GuideFor(["analysis-below-zero"], "A usize taken below 0",
            "A usize, like every type whose name starts with u, holds no number below 0 - and what len() gives is a usize. So items.len() - 1 has no answer it " +
            "can hold when items is empty: 0 - 1 is -1. Axiom followed the values along one way through the code and found this subtraction can go below 0.",
            "In the build cargo run and rustc make, Rust stops with the panic \"attempt to subtract with overflow\". " + StopsThere + " Built with -O, as cargo build " +
            "--release does, it was seen to carry on instead with 18446744073709551615, the largest number a usize holds.",
            "Check for the empty or zero case before taking away - or use checked_sub, which gives None where the answer would be below 0, or saturating_sub, " +
            "which gives 0.",
            """
            fn last_position(marks: &[i32]) -> Option<usize> {
                marks.len().checked_sub(1)
            }

            fn main() {
                println!("{:?}", last_position(&[]));
                println!("{:?}", last_position(&[70, 80]));
            }
            """),

        GuideFor(["analysis-null-used"], "unwrap() on something that is None",
            "An Option is either Some, with a value in it, or None, with nothing. unwrap() and expect() take the value out, and are a promise that there is one. " +
            "On one way through the code it is still None when this line takes it out.",
            "Rust stops with the panic \"called `Option::unwrap()` on a `None` value\" - or, for expect, with the words it was given. " + StopsThere,
            "Say what should happen when there is nothing: a match goes one way for each, and unwrap_or gives a value to use instead.",
            """
            fn main() {
                let marks: Vec<i32> = Vec::new();
                if let Some(best) = marks.iter().max() {
                    println!("The best mark is {}", best);
                } else {
                    println!("There are no marks yet");
                }
            }
            """),

        GuideFor(["analysis-index-out-of-range"], "Asking for a position that does not exist",
            "Positions start at 0, so a Vec of 3 items has positions 0, 1 and 2 - the last one is always one less than the length. Axiom followed the values to this " +
            "line and found the position is past the end.",
            "Rust stops with a panic such as \"index out of bounds: the len is 3 but the index is 3\". " + StopsThere,
            "Keep the position below the length - a loop to it written with .. and not ..= does - or ask with get, which gives None for a position that is not there.",
            """
            fn main() {
                let marks = vec![70, 80, 90];
                for i in 0..marks.len() {
                    println!("{}", marks[i]);
                }
                println!("{:?}", marks.get(3));
            }
            """),

        GuideFor(["analysis-contract-broken"], "A call that breaks what the function checks for",
            "The function being called checks what it is given, with assert! or an if that panics, and refuses what it cannot work with. This call gives it a value " +
            "that check turns away, every time.",
            "The check does its job, and the program stops with its panic whenever this call is made.",
            "Pass a value the function accepts - or, if this value should be allowed, change the check inside the function.",
            """
            fn share(total: i32, people: i32) -> i32 {
                assert!(people > 0, "there has to be someone to share with");
                total / people
            }

            fn main() {
                println!("{}", share(12, 4));
            }
            """),

        GuideFor(["analysis-loop-never-ends"], "A loop that never ends",
            "A while loop goes round until its condition is false. Nothing inside this one changes anything the condition checks, so if it is true once it stays " +
            "true for ever.",
            "The program stays in this loop and never gets any further: it looks frozen until it is closed, with Ctrl+C in a terminal.",
            "Change what the condition tests inside the loop, or leave the loop with break.",
            """
            fn main() {
                let mut left = 3;
                while left > 0 {
                    println!("{}", left);
                    left -= 1;
                }
            }
            """),

        GuideFor(["analysis-loop-can-get-stuck"], "A loop that can come back round with nothing changed",
            "A loop ends when its variables move far enough - low and high meeting, say. Here there is a situation where going round once leaves them exactly where " +
            "they were, so every time round after it is the same. Axiom made sure that situation fits everything the loop's own code always keeps true.",
            "The program hangs - often only for particular inputs, such as two items left in a binary search.",
            "Make every way through the loop move its variables closer to the end - one past the middle, rather than onto it.",
            """
            fn position_of(wanted: i32, marks: &[i32]) -> Option<usize> {
                let mut low = 0;
                let mut high = marks.len();
                while low < high {
                    let middle = low + (high - low) / 2;
                    if marks[middle] == wanted {
                        return Some(middle);
                    }
                    if marks[middle] < wanted {
                        low = middle + 1;
                    } else {
                        high = middle;
                    }
                }
                None
            }

            fn main() {
                println!("{:?}", position_of(80, &[60, 70, 80]));
                println!("{:?}", position_of(75, &[60, 70, 80]));
            }
            """),

        GuideFor(["analysis-loop-never-runs"], "A loop that never runs",
            "A loop checks whether to go round before its first pass. Here the answer is already no the very first time, so its body is skipped completely.",
            "Whatever the loop was meant to do - count, total, search - never happens.",
            "Check where it starts and the comparison. A range that counts down is written the right way up and turned round: (1..=3).rev().",
            """
            fn main() {
                for number in (1..=3).rev() {
                    println!("{}", number);
                }
            }
            """),

        GuideFor(["analysis-recursion-never-ends"], "A function that never stops calling itself",
            "A function that calls itself - recursion - needs a stopping point: a way through it that returns without calling itself again. This one has none, so " +
            "each call makes another.",
            "Each call takes some of the room kept for calls, and when it is used up Rust ends the program, saying that the thread \"has overflowed its stack\". " +
            "That is not a panic, so nothing can catch it.",
            "Give it a stopping point before the call, where it gives back an answer without calling itself, and make each call get closer to it.",
            """
            fn factorial(number: u64) -> u64 {
                if number <= 1 {
                    return 1;
                }
                number * factorial(number - 1)
            }

            fn main() {
                println!("{}", factorial(5));
            }
            """),

        GuideFor(["analysis-always-true"], "A condition that is always true",
            "An if is meant to decide between two things. Axiom followed the values to this point and found the condition is true every time the program gets here, so " +
            "it decides nothing. A usize is never below 0, which makes count >= 0 one of these.",
            "The check does nothing, and whatever should happen when it is false never does.",
            "Check the comparison and which variable it tests - or take the check out, when what it says is already certain.",
            """
            fn main() {
                let marks = [70, 80];
                let count = marks.len();
                if count > 2 {
                    println!("There are more than two marks");
                } else {
                    println!("There are {} marks", count);
                }
            }
            """),

        GuideFor(["analysis-never-true"], "A condition that can never be true",
            "The code inside an if runs only when the condition is true. Axiom followed the values to this point and found that, however the program gets here, the " +
            "condition is false - so code that runs only when it is true never runs.",
            "Whatever such code was meant to handle is not handled.",
            "Check the comparison and which variable it tests; one of two tests is often the wrong way round, or in the wrong order.",
            """
            fn main() {
                let score = 95;
                if score >= 90 {
                    println!("A");
                } else if score >= 50 {
                    println!("pass");
                } else {
                    println!("fail");
                }
            }
            """),

        GuideFor(["analysis-overwritten-before-read"], "A value worked out and then lost",
            "The variable is given a value, and is given another before anything reads the first. So the first was worked out for nothing.",
            "Either the work is wasted, or - more often - the two values were meant to be joined and the first is missing from the answer.",
            "If the values belong together, join them, as += does. If the first is not needed, take it out.",
            """
            fn main() {
                let mut total = 40;
                total += 2;
                println!("{}", total);
            }
            """),

        GuideFor(["analysis-value-never-read"], "A value nothing reads",
            "The variable is given a value here that nothing in the program looks at afterwards.",
            "What the line works out changes nothing. Often it was meant for another variable, or to be given back.",
            "Use the value, give it back, or take the line out.",
            """
            fn with_bonus(mark: i32) -> i32 {
                mark + 5
            }

            fn main() {
                let raised = with_bonus(70);
                println!("{}", raised);
            }
            """),
    ];
}
