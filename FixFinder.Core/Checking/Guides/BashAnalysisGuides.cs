using static FixFinder.Core.Checking.Guides.LogicGuides;

namespace FixFinder.Core.Checking.Guides;

/// <summary>
/// What following every value through a Bash script finds, and what Bash 5.3.15 was seen to do about each. Every example is a whole
/// script, and BashLiveTests checks each one with bash -n and runs it, and fails on anything Bash says.
/// </summary>
internal static class BashAnalysisGuides
{
    public static IReadOnlyList<GuideEntry> All { get; } =
    [
        GuideFor(["analysis-division-by-zero"], "Dividing by something that can be zero",
            "Nothing can be split into zero parts, so dividing by 0 has no answer, and neither does what is left over, which % gives. A variable that is empty, or was never given a value, " +
            "counts as 0 inside (( )). Axiom followed the values along one way through the script and found the number on the bottom of the division can be 0 by this line.",
            "Bash says \"division by 0\" and gives up the whole command it is in, with the function that command is part of. Then it goes on with the next line, without the answer.",
            "Ask whether the number is 0 before dividing, and decide what the script should do when it is.",
            """
            average() {
              local total=$1 count=$2
              if (( count == 0 )); then
                echo "no marks yet"
                return
              fi
              echo $(( total / count ))
            }

            average 0 0
            average 150 2
            """),

        GuideFor(["analysis-loop-never-ends"], "A loop that never ends",
            "A while loop goes round for as long as its test succeeds. Nothing inside this one changes anything the test asks about, so if it succeeds once it always will.",
            "The script stays in this loop and never gets any further: it looks frozen until it is stopped with Ctrl+C.",
            "Change what the test asks about inside the loop, or leave the loop with break.",
            """
            left=3
            while (( left > 0 )); do
              echo "$left"
              left=$(( left - 1 ))
            done
            """),

        GuideFor(["analysis-loop-can-get-stuck"], "A loop that can come back round with nothing changed",
            "A loop ends when its variables move far enough - low and high meeting, say. Here there is a situation where going round once leaves them exactly where they were, " +
            "so every time round after it is the same. Axiom made sure that situation fits everything the loop's own code always keeps true.",
            "The script hangs - often only for particular values, such as two items left in a search that halves.",
            "Make every way through the loop move its variables closer to the end - one past the middle, rather than onto it.",
            """
            marks=(60 70 80)
            wanted=80
            low=0
            high=$(( ${#marks[@]} - 1 ))
            while (( low <= high )); do
              middle=$(( (low + high) / 2 ))
              if (( marks[middle] == wanted )); then
                echo "found at $middle"
                break
              elif (( marks[middle] < wanted )); then
                low=$(( middle + 1 ))
              else
                high=$(( middle - 1 ))
              fi
            done
            """),

        GuideFor(["analysis-loop-never-runs"], "A loop that never runs",
            "A loop asks its question before it goes round the first time. Here the answer is no the very first time, so everything in the loop is left out.",
            "Whatever the loop was meant to do - count, add up, search - does not happen, and Bash says nothing about it.",
            "Check the value the loop starts from and the comparison: often < was meant for >, or the variable should start somewhere else.",
            """
            for (( left = 3; left > 0; left-- )); do
              echo "$left"
            done
            """),

        GuideFor(["analysis-recursion-never-ends"], "A function that never stops calling itself",
            "A function that calls itself - recursion - needs a stopping point: a way through it that ends without calling itself again. This one has none, so each call makes another.",
            "Each call takes some of the computer's memory and never gives it back. A function called by name ends Bash itself once there is no room for more, and one called in $( ) starts another shell each time.",
            "Give it a stopping point before the call, where it answers without calling itself, and make each call get closer to it.",
            """
            factorial() {
              local number=$1
              if (( number <= 1 )); then
                echo 1
                return
              fi
              echo $(( number * $(factorial $(( number - 1 ))) ))
            }

            factorial 5
            """),

        GuideFor(["analysis-always-true"], "A condition that is always true",
            "An if is meant to decide between two things. Axiom followed the values to this point and found the condition is true every time the script gets here, so it decides nothing.",
            "The check does nothing. It usually means the comparison is not quite the one that was meant.",
            "Check the comparison and which variable it asks about - or take the check out, when what it says is already certain.",
            """
            result() {
              if (( $1 >= 50 )); then
                echo "pass"
              else
                echo "fail"
              fi
            }

            result 40
            """),

        GuideFor(["analysis-never-true"], "A condition that can never be true",
            "The commands inside an if run only when its condition is true, and a case's only when its pattern is matched. Axiom followed the values to this point and found that, however the script gets here, this one is not.",
            "Anything that runs only when it is true does not run, and Bash says nothing about it.",
            "Check the comparison and which variable it asks about. A number cannot be above one value and below a smaller one at once: that is ||, not &&. Where several elifs ask about one number, the hardest to pass goes first.",
            """
            grade() {
              if (( $1 >= 70 )); then
                echo "first"
              elif (( $1 >= 40 )); then
                echo "pass"
              else
                echo "fail"
              fi
            }

            grade 75
            grade 45
            """),

        GuideFor(["analysis-flag-never-set"], "A flag a loop never sets",
            "A flag such as found=false starts one way, and a loop is meant to change it when it finds what it looks for. Here nothing in the loop, or after it, changes it, so the if after the loop always gets the value it started with.",
            "The test after the loop decides nothing: the script says it did not find what is there.",
            "Set the flag where the loop finds what it looks for.",
            """
            found=false
            for name in Ada Sam; do
              if [ "$name" = "Sam" ]; then
                found=true
              fi
            done
            if [ "$found" = true ]; then
              echo "present"
            fi
            """),

        GuideFor(["analysis-total-replaced-each-time"], "A total replaced each time round instead of added to",
            "A total starts at 0 and is meant to collect something from every time round a loop. Here the loop gives it a new value each time, without using the value it had, so each time round throws the last one away.",
            "After the loop it holds only what the last time round gave - for 3, 4 and 5 it is 5, not 12.",
            "Put the total itself in the sum, so every time round counts.",
            """
            total=0
            for price in 3 4 5; do
              total=$(( total + price ))
            done
            echo "$total"
            """),

        GuideFor(["analysis-inner-loop-shares-counter"], "An inner loop that counts with the outer loop's variable",
            "Two loops, one inside the other, are meant to count apart, but both use the same variable. The inner loop starts it again and leaves it wherever it stops, so what comes after the inner loop goes on from the inner loop's value, not its own.",
            "The outer loop goes round the wrong number of times, or the lines after the inner loop read its last value in place of their own.",
            "Give the inner loop a variable of its own, and use it inside the inner loop.",
            """
            pairs=0
            for (( row = 0; row < 3; row++ )); do
              for (( seat = 0; seat < 2; seat++ )); do
                pairs=$(( pairs + 1 ))
              done
            done
            echo "$pairs"
            """),

        GuideFor(["analysis-overwritten-before-read"], "A value worked out and then lost",
            "A variable holds one value at a time, so giving it a new value throws the old one away. Here the variable is given a value and then, before any line reads it, given another - so the first is never used. Most often the second line was meant for another variable.",
            "Bash says nothing: the script runs, but what was worked out first is thrown away, and whatever was meant to happen with it does not.",
            "Use the first value before giving the variable another, give the second line a variable of its own, or take out the line whose value is never used.",
            """
            area() {
              local width=$1 height=$2
              local size=$(( width * height ))
              echo "$size"
            }

            area 3 4
            """),

        GuideFor(["analysis-value-never-read"], "A value nothing reads",
            "A variable is only useful when something reads it. Here one of the function's own variables is given a value, but no line after it reads it before the function ends, so the work done for it changes nothing. Most often the line that should use it names another variable.",
            "Bash says nothing: the script runs, but whatever the value was worked out for does not happen.",
            "Use the value where it was meant to be used - show it with echo, or pass it on - or take out the line when it is not needed.",
            """
            reduced() {
              local price=$1
              local lower=$(( price * 90 / 100 ))
              echo "$lower"
            }

            reduced 50
            """),

        GuideFor(["analysis-code-injection"], "Running typed text as a command",
            "eval, and bash -c, read the text they are given as a script and run it. Here part of that text comes from outside: it was typed, or given to the script when it was started. A ; in it ends one command and starts another.",
            "Whoever types the text chooses what runs, with everything the script is allowed to do, such as reading and deleting files.",
            "Write the command itself in the script, and give it the text in double quotes as one of its arguments: Bash passes that on as it is, and runs none of it. To choose between commands, use case, with a pattern for each one that is allowed.",
            """
            wanted="Ada; date"
            echo "Hello, $wanted"

            case $wanted in
              list) ls ;;
              *) echo "not a command of this script" ;;
            esac
            """),

        GuideFor(["analysis-sql-injection"], "SQL built from typed text",
            "A database reads the SQL it is given as instructions. Here text from outside - typed, or given to the script when it was started - is put straight into those instructions, so a ' in it ends the text it was meant to stay inside, and the rest is read as SQL.",
            "Typing ' OR '1'='1 can show every row, and other text can change or delete them.",
            "Ask what the text holds before using it, with [[ =~ ]], and stop when it is anything but the letters and digits it should be.",
            """
            name="Ada"
            if [[ ! $name =~ ^[A-Za-z0-9]+$ ]]; then
              echo "a name has only letters and digits"
              exit 1
            fi
            echo "SELECT * FROM users WHERE name = '$name'"
            """),
    ];
}
