using static FixFinder.Core.Checking.Guides.LogicGuides;

namespace FixFinder.Core.Checking.Guides;

/// <summary>
/// Guides for the logic checks of Bash scripts, each explained for someone new to programming. Every example is a whole script, and
/// BashLiveTests checks each one with bash -n and runs it, and fails on anything Bash says.
/// </summary>
internal static class BashPatternGuides
{
    public static IReadOnlyList<GuideEntry> All { get; } =
    [
        GuideFor(["logic-bash-greater-makes-file"], "> inside [ ]",
            "[ is a command, and > after any command sends what it prints to a file. So > in [ ] compares nothing: Bash makes a file with the name that comes after it, and what is left between the " +
            "brackets asks only whether the first value is any text at all.",
            "The answer is yes whatever the number is, and each run leaves an empty file behind, named after the number.",
            "Ask with -gt for more than and -lt for less than, or put the whole question in (( )), where > does compare numbers.",
            """
            mark=9
            if [ "$mark" -gt 50 ]; then
              echo "passed"
            else
              echo "failed"
            fi
            """),

        GuideFor(["logic-bash-numbers-compared-as-text"], "Numbers compared as text",
            "Inside [[ ]], > and < compare two texts as a dictionary would, a character at a time from the left. 1 comes before 5, so 100 comes before 50, and 9 comes after 10.",
            "Numbers with the same count of digits come out right, so the script looks as if it works until one is longer than the other.",
            "Use -gt and -lt, or put the question in (( )), which works with numbers.",
            """
            mark=100
            if [[ $mark -gt 50 ]]; then
              echo "passed"
            fi
            """),

        GuideFor(["logic-bash-lost-in-pipe"], "A value lost at the end of a |",
            "Bash runs each side of a | in a shell of its own, with a copy of the script's variables. A loop there changes its copy, and the copy goes when the loop ends.",
            "The loop does its work, and the variable is as it was before it. Bash says nothing.",
            "Give the loop its input after done, with < and a file's name, or with < <( ) and a command. A loop that is no part of a | runs in the script's own shell.",
            """
            total=0
            while read -r mark; do
              total=$(( total + mark ))
            done < <(printf '70\n80\n')
            echo "$total"
            """),

        GuideFor(["logic-bash-lost-in-brackets"], "A value lost in ( )",
            "( ) runs its commands in a shell of its own, with a copy of the script's variables. What they give a variable there goes when the ) is reached.",
            "The variable has no value after the ), and Bash puts an empty text in its place without a word.",
            "Group commands with { }, which runs them in the script's own shell.",
            """
            {
              kept=5
              echo "kept"
            }
            echo "$kept"
            """),

        GuideFor(["logic-bash-sum-kept-as-text"], "A sum that is never worked out",
            "To Bash a value is text, and outside (( )) a + is only a character in it. So a name given another name, a + and a number holds all of that as text, such as 0+5.",
            "The variable grows into a longer and longer text, which is what gets printed.",
            "Put the sum in $(( )), which works it out and puts the answer in its place.",
            """
            total=0
            for mark in 70 80; do
              total=$(( total + mark ))
            done
            echo "$total"
            """),

        GuideFor(["logic-bash-plus-equals-joins"], "+= that joins in place of adding",
            "Outside (( )), += puts one text on the end of another. A 5 with a 1 put on its end is 51, not 6.",
            "The number is wrong and still looks like a number, so nothing after it complains.",
            "Do the adding in (( )), where += works with numbers.",
            """
            count=5
            (( count += 1 ))
            echo "$count"
            """),

        GuideFor(["logic-bash-range-with-variable"], "{ } with a variable for an end",
            "Bash spreads { } out into its numbers before it puts in what variables hold. At that time an end that is a variable is no number yet, so there is nothing to spread, and the braces stay " +
            "as they are.",
            "The loop goes round once, with a text such as {1..3} in place of a number.",
            "Count with for (( )), whose ends can be variables.",
            """
            last=3
            for (( number = 1; number <= last; number++ )); do
              echo "$number"
            done
            """),

        GuideFor(["logic-bash-list-first-item"], "Only the first item of a list",
            "The name of a list with a $ and nothing more is the list's first item. All of its items are the name with [@] after it, inside ${ }.",
            "A loop goes round once, and a line prints one item, however many the list has.",
            "Write ${ }, the name and [@], in double quotes, so that an item with a space in it stays one.",
            """
            marks=(70 80 90)
            for mark in "${marks[@]}"; do
              echo "$mark"
            done
            """),

        GuideFor(["logic-bash-length-of-first-item"], "The length of a list's first item",
            "A # before a name asks how long a text is, and a list's name alone means its first item. So this counts the characters of the first item.",
            "The answer is a number, and a wrong one: 2 for a list whose first item is 70, whatever else is in it.",
            "Put [@] after the name, which makes # count the items.",
            """
            marks=(70 80 90)
            echo "${#marks[@]}"
            """),

        GuideFor(["logic-bash-added-to-first-item"], "An item joined to the first in place of added",
            "A list is given another item in brackets. With no brackets, += puts the text on the end of the first item.",
            "The list has as many items as before, and its first is wrong: 70 with 95 added is 7095.",
            "Put what is to be added in ( ).",
            """
            marks=(70 80)
            marks+=(95)
            echo "${marks[@]}"
            """),

        GuideFor(["logic-bash-list-with-commas"], "Commas between a list's items",
            "Bash tells a list's items apart by the spaces between them, and a comma is a character like any other. So each comma is part of the item before it.",
            "The items print with commas on them, and a sum with one of them is refused.",
            "Leave only spaces, or new lines, between the items.",
            """
            marks=(70 80 90)
            echo "${marks[0]}"
            """),

        GuideFor(["logic-bash-test-of-one-word"], "A question that is one word",
            "[ ] with one word in it asks whether the word is empty. With no spaces round the = the two values and the = are one word, which is not empty. The word false is not empty either.",
            "The answer is yes every time, so an if always goes the same way, and a while never ends by its own question.",
            "Put a space on each side of the =. For a question whose answer is always no, use false with no brackets.",
            """
            mark=40
            if [ "$mark" = 70 ]; then
              echo "seventy"
            else
              echo "something else"
            fi
            """),

        GuideFor(["logic-bash-or-one-word"], "An or whose second side always says yes",
            "Each side of an or is a question of its own. A text by itself asks whether it is empty, and one that is written out never is. The first side's comparison is not carried over.",
            "The answer is yes whatever was typed.",
            "Write the whole comparison again on the second side.",
            """
            answer=no
            if [[ $answer == "yes" || $answer == "y" ]]; then
              echo "going on"
            else
              echo "stopping"
            fi
            """),

        GuideFor(["logic-bash-not-empty-unquoted"], "-n with no quotes round the value",
            "Outside quotes, an empty value is no word at all. So [ is left with -n alone, and one word alone asks whether that word is empty. -n is not.",
            "The answer is that the value is not empty, exactly when it is.",
            "Put the value in double quotes, where it is always one word, even when there is nothing in it.",
            """
            name=""
            if [ -n "$name" ]; then
              echo "hello $name"
            else
              echo "no name"
            fi
            """),

        GuideFor(["logic-bash-pattern-in-quotes"], "A pattern in quotes",
            "In a pattern, marks such as * [ ] and + stand for other characters. In quotes, every character stands for itself, so the pattern matches only a text that is written the same as it is.",
            "It matches nothing the script is likely to meet, so the answer is always no.",
            "Take the quotes off the pattern. A part of it that should mean itself can stay in quotes.",
            """
            typed=42
            if [[ $typed =~ ^[0-9]+$ ]]; then
              echo "a whole number"
            fi
            """),

        GuideFor(["logic-bash-assigns-in-condition"], "= where == was meant",
            "In (( )), one = gives a variable a value, and two ask whether two numbers are the same. The answer of the first is the value it gave: yes for any number but 0.",
            "The if goes the same way every time, and the variable no longer holds what it did.",
            "Use == to compare.",
            """
            mark=5
            if (( mark == 6 )); then
              echo "six"
            else
              echo "still $mark"
            fi
            """),

        GuideFor(["logic-bash-file-written-over"], "A file emptied each time round a loop",
            "> opens a file and empties it before anything is written. Inside a loop that happens every time round, so each time takes away what the last one wrote.",
            "Only the last line is left in the file.",
            "Put the > after done, where the file is opened once for the whole loop, or empty the file once before the loop and use >> inside it, which writes after what is there.",
            """
            for mark in 70 80; do
              echo "$mark"
            done > /dev/null
            echo "written"
            """),

        GuideFor(["logic-bash-file-emptied-before-read"], "Reading a file and writing to it in one command",
            "Bash opens the file after a > and empties it before it starts the command. By the time the command reads the file, nothing is in it.",
            "The file is left empty, and what it held is gone.",
            "Write to a second file, and move that into the first one's place with mv once the command has succeeded.",
            """
            folder=$(mktemp -d)
            printf 'b\na\n' > "$folder/names"
            sort "$folder/names" > "$folder/sorted" && mv "$folder/sorted" "$folder/names"
            cat "$folder/names"
            """),

        GuideFor(["logic-bash-status-of-another"], "$? of the wrong command",
            "$? is the answer of the last command that ran, and nearly every line is a command: echo is one, and so is [. So once either has run, $? is its answer.",
            "The script asks whether an echo or a test succeeded, and goes the wrong way without a word.",
            "Keep $? in a variable on the very next line after the command, and ask about the variable.",
            """
            grep -q "Ada" /dev/null
            status=$?
            echo "looked"
            if [ "$status" -ne 0 ]; then
              echo "not there"
            fi
            """),

        GuideFor(["logic-bash-local-hides-status"], "A failure hidden by local",
            "local is a command, and so are export, readonly and declare. When one is given a value with $( ), it runs last, and its own answer is the one left in $? - and it succeeded, whatever the command in " +
            "the $( ) did.",
            "The script never sees the failure.",
            "Make the variable on one line, and give it its value on the next.",
            """
            find_it() {
              local found
              found=$(grep "Ada" /dev/null) || echo "not there"
              echo "looked $found"
            }
            find_it
            """),

        GuideFor(["logic-bash-name-in-single-quotes"], "A variable in single quotes",
            "In single quotes every character is itself, and a $ is only a $. In double quotes a $ and a name are what the variable holds.",
            "The name is printed, with its $, in place of its value.",
            "Use double quotes round text that has a variable in it.",
            """
            name="Ada"
            echo "Hello $name"
            """),

        GuideFor(["logic-bash-escape-printed"], "\\n printed as it is written",
            "Bash's echo prints its text as it is written, and a backslash is only a character in it. With -e, it takes \\n for a new line and \\t for a tab.",
            "The backslash and the letter after it are printed, all on one line.",
            "Use echo -e, or printf, which always reads \\n as a new line.",
            """
            echo -e "one\ntwo"
            printf 'three\nfour\n'
            """),

        GuideFor(["logic-bash-answer-returned-not-printed"], "An answer handed back with return",
            "$( ) is what a command prints. return is something else: a number from 0 to 255 for $?, which says whether the function succeeded. In most other languages return hands back a value; in Bash a function " +
            "hands one back by printing it.",
            "What $( ) puts in is empty, as the function printed nothing.",
            "Print the answer with echo in the function.",
            """
            add() {
              echo $(( $1 + $2 ))
            }
            total=$(add 2 3)
            echo "$total"
            """),

        GuideFor(["logic-bash-name-not-its-output"], "A function's name in place of what it prints",
            "What comes after an = is text. A function's name there is only its name, and the function is not called.",
            "The variable holds a word, and what the function would have printed is nowhere.",
            "Put the function's name in $( ), which runs it and puts what it prints in its place.",
            """
            greet() {
              echo "hello"
            }
            said=$(greet)
            echo "$said"
            """),

        GuideFor(["logic-bash-misspelt-name"], "A name the script never gives a value",
            "Bash does not mind a variable that was never given a value: it puts an empty text in its place, or 0 in a sum. So a misspelt name is no error to it.",
            "The value is missing from what is printed or worked out, with nothing to say why.",
            "Spell the name as it is where it is given its value. set -u at the top of a script makes Bash stop at a name with no value.",
            """
            set -u
            total=150
            echo "$total"
            """),

        GuideFor(["logic-bash-name-runs-on"], "A name that runs into the text after it",
            "After a $, Bash takes every letter, digit and _ that follows as part of the name. A _ after a variable's name makes it the name of another variable.",
            "That other variable has no value, so the name and what came after it both go missing.",
            "Put { } round the name, straight after the $, to show where it ends.",
            """
            name="Ada"
            echo "${name}_mark"
            """),

        GuideFor(["logic-bash-percent-divided-first"], "A percentage that comes out as 0",
            "Bash works with whole numbers only, and drops what is after the point as soon as it divides. A part divided by a larger whole is 0 and something, so it is 0.",
            "0 times 100 is 0, so the answer is 0 for everything short of the whole.",
            "Multiply by 100 first, and divide after.",
            """
            right=45
            all=60
            echo "$(( right * 100 / all ))%"
            """),

        GuideFor(["logic-bash-status-too-large"], "An answer past 255",
            "What return and exit give back is kept as a number from 0 to 255. A larger one goes round again from 0, so 256 is 0 and 300 is 44.",
            "Whoever asks gets another number than the one that was given, and 0 means that all went well.",
            "Keep these numbers from 0 to 255, with 0 for success. A larger answer is printed, and taken with $( ).",
            """
            largest() {
              echo 300
            }
            found=$(largest)
            echo "$found"
            """),

        GuideFor(["logic-bash-removes-from-the-root"], "rm of a path that can start at the top of the disk",
            "A variable with no value is an empty text to Bash. In a path that starts with one, that leaves the / after it, which is the top of the disk.",
            "rm then removes files that have nothing to do with the script, and what it removes does not go to a bin.",
            "Write :? after the name, inside ${ }. Bash then stops the script, with a message, when the variable has no value.",
            """
            folder=$(mktemp -d)
            echo "it would remove ${folder:?}/old"
            """),

        GuideFor(["logic-bash-names-split-at-spaces"], "A loop over what ls prints",
            "$( ) gives a loop one long text, and Bash cuts it into words at every space and new line. It cannot tell a space inside a file's name from one between two names.",
            "A file named first mark.txt comes to the loop as first and as mark.txt, and neither is there.",
            "Give the loop a pattern, such as a star, in place of $(ls). Bash puts in the names it matches, each one whole.",
            """
            for file in *; do
              echo "$file"
            done
            """),

        GuideFor(["logic-bash-lines-read-as-words"], "A loop over a file's words in place of its lines",
            "What $( ) gives a for loop is cut at every space as well as at the end of every line, so the loop goes round once for each word.",
            "A line with three words in it comes as three lines.",
            "Read the file with while and read, which takes a line at a time, and name the file after done.",
            """
            while IFS= read -r line; do
              echo "$line"
            done <<END
            Ada Lovelace
            Alan Turing
            END
            """),

        GuideFor(["logic-bash-case-never-reached"], "A choice below *)",
            "A case looks at its choices from the top, and takes the first that matches. * matches everything, so nothing below it is ever looked at.",
            "The commands of the choices below it never run.",
            "Put *) last, where it stands for everything the others did not match.",
            """
            file="notes.txt"
            case $file in
              *.txt) echo "text" ;;
              *) echo "something else" ;;
            esac
            """),

        GuideFor(["logic-bash-defined-twice"], "A function made twice",
            "A function is made when Bash reads the lines that make it. Making another of the same name puts it in the first one's place.",
            "The first is gone before anything calls it, so its commands never run.",
            "Give one of them another name, or take out the one that is not wanted.",
            """
            greet() {
              echo "hello"
            }
            part() {
              echo "goodbye"
            }
            greet
            part
            """),

        GuideFor(["logic-bash-needs-bash"], "A script for sh that needs Bash",
            "The first line of a script, after #!, names the program that runs it. sh is a simpler shell than Bash on many systems: on Debian and Ubuntu it is dash, which has no [[ ]], no lists, and no (( )) on its own.",
            "The script works where sh is Bash, and fails where it is not.",
            "Name bash on the first line in place of sh, or keep to what every sh has.",
            """
            #!/bin/bash
            name="Ada"
            if [[ $name == A* ]]; then
              echo "starts with A"
            fi
            """),
    ];
}
