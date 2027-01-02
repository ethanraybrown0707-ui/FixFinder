using System.Text.RegularExpressions;
using FixFinder.Core.Parsing.Parsers;

namespace FixFinder.Core.Checking.Guides;

/// <summary>
/// Bash's syntax errors, and the errors its scripts print as they run - each explained for someone new to programming.
/// </summary>
/// <remarks>
/// Every message matched here is one Bash 5.3 was seen to give. Every example is a whole script, and BashLiveTests checks each one
/// with bash -n and runs it, and fails on anything Bash says.
/// </remarks>
internal static class BashGuides
{
    private const string StopsHere =
        "Bash reads a script a command at a time, and runs each before it reads the next. So the commands above this one run, and then the script stops: nothing from here on does.";

    private const string GoesOn = "Bash prints this and goes on to the next line, with the work of this one not done - so what comes after it can be wrong too.";

    private const string GivesUpTheCommand =
        "Bash gives up the whole command this is in, and any function it was called from, and goes on with the script's next line - so what comes after it can be wrong too.";

    /// <summary>What a finding goes by whose message the script itself printed, with ${name:?message}.</summary>
    public const string ItsOwnCheck = "bash-its-own-check";

    private static GuideEntry Entry(string type, string pattern, string explanation, string consequence, string fix, string example) => new()
    {
        ExceptionTypes = [type],
        Message = new Regex(pattern),
        Guide = new MistakeGuide(explanation, consequence, fix, example),
    };

    private static GuideEntry Syntax(string pattern, string explanation, string fix, string example) =>
        Entry(BashParser.SyntaxError, pattern, explanation, StopsHere, fix, example);

    private static GuideEntry Runtime(string pattern, string explanation, string fix, string example, string consequence = GoesOn) =>
        Entry(BashParser.RuntimeError, pattern, explanation, consequence, fix, example);

    public static IReadOnlyList<GuideEntry> All { get; } =
    [
        Syntax(@"unexpected token `(?:fi|else|elif|done|esac)'",
            "Bash met a word that ends or carries on a block where it was not in one it could end. Most often the block's own then or do was left out further up, " +
            "so Bash was still reading the question the block asks. A block with nothing in it but a comment is refused here too.",
            "Look up from this line to where the block begins. An if and an elif need a then after what they ask, and a for or a while needs a do. A block that is to do nothing for now holds a colon, which is a command that does nothing.",
            """
            mark=70
            if [ "$mark" -gt 50 ]; then
              echo "passed"
            else
              :
            fi
            """),

        Syntax(@"unexpected token `\{'",
            "Bash met a { where none can be. In C, Java and JavaScript a block is written in { }, and what an if asks in ( ). In Bash an if's block is then ... fi, a loop's is do ... done, " +
            "and (( )) asks about numbers.",
            "Write the question in (( )), or in [ ] with -gt and the like, and the block with then and fi, or do and done.",
            """
            mark=70
            if (( mark > 50 )); then
              echo "passed"
            fi
            """),

        Syntax(@"unexpected token `\}'",
            "Bash met a } that closes nothing it had opened. Either the { of its block was no { to Bash - a function's name needs ( ) before it - or the block between them is empty, " +
            "which Bash does not allow.",
            "Write a function as its name, ( ) and then {, with a space before the {. A block that is to do nothing for now holds a colon, which is a command that does nothing.",
            """
            greet() {
              echo "hello"
            }
            greet
            """),

        Syntax(@"unexpected token `(?:then|do)'",
            "Bash met a then or a do that belongs to nothing. The if or the loop before it was not seen as one - often because no space was left between if and [, which makes the two the " +
            "name of one command.",
            "Put a space after if, while or until, and one on each side of the brackets.",
            """
            mark=70
            if [ "$mark" -gt 50 ]; then
              echo "passed"
            fi
            """),

        Syntax(@"unexpected token `\('",
            "Bash met a ( where none can be. A list is given to a name with no space on either side of the =; a loop that counts is for (( )), with two brackets; and a function is made with " +
            "empty brackets and called with none.",
            "Take out the spaces round the = of a list. Write a loop that counts with two brackets at each end. Call a function by its name, then what it is given, with spaces between.",
            """
            marks=(70 80 90)
            for (( place = 0; place < 3; place++ )); do
              echo "${marks[place]}"
            done
            """),

        Syntax(@"unexpected token `\)'",
            "Bash met a ) that closes nothing. In a case, each choice ends with ;; - and without it, the next choice's pattern and its ) are read as more of the commands before them.",
            "End each choice of a case with ;; before the next begins, and check that each ( has one ).",
            """
            answer=yes
            case $answer in
              yes) echo "going on" ;;
              *) echo "stopping" ;;
            esac
            """),

        Syntax(@"unexpected token `(?:[;&|]{1,2}|newline)'",
            "Bash met a mark that ends or joins commands where there was no command for it to end. After then, do and { comes a command, with no ; between.",
            "Take out the mark that is left over, or write the command that belongs before it.",
            """
            for number in 1 2 3; do
              echo "$number"
            done
            """),

        Syntax(@"^syntax error near unexpected token",
            "Bash met a word or a mark it could not place where it stands. What was left out is often just before it: a quote, a space, or the word that ends the line above.",
            "Look at what stands just before the word Bash names. A function is called with no brackets or commas, only spaces.",
            """
            add() {
              echo $(( $1 + $2 ))
            }
            add 2 3
            """),

        Syntax(@"^syntax error: unexpected end of file",
            "Bash reached the end of the file inside a block that was never closed. An if ends with fi, a case with esac, a loop with done, and a function with }. An else if is an else with a new " +
            "if inside it, which needs a fi of its own; elif is the one word for both.",
            "Close the block on the line Bash names with the word that ends it. Where the script has else if, write elif.",
            """
            mark=70
            if [ "$mark" -ge 80 ]; then
              echo "A"
            elif [ "$mark" -ge 60 ]; then
              echo "B"
            fi
            """),

        Syntax(@"^unexpected EOF while looking for matching `[""']'",
            "A quote opens text, which goes on until the next quote like it, over as many lines as it takes. One was left out, so every quote after it did the opposite of what it looks like, and " +
            "the last one had no other. The line Bash names is where that last one is; the one that was left out is often above it.",
            "Find the line with an odd number of quotes, and add the one it is missing.",
            """
            name="Ada"
            echo "Hello $name"
            echo "done"
            """),

        Syntax(@"^unexpected EOF while looking for matching",
            "Something was opened and never closed: $( and $(( need as many ) as they have (, ${ needs a }, and a ` needs another.",
            "Count what the line opens and what it closes, and add what is missing.",
            """
            total=$(( 5 + 3 ))
            echo "$total"
            """),

        Syntax(@"^syntax error in conditional expression",
            "Bash could not read what is asked between [[ and ]]. What [[ opens is closed by two brackets, not one, and there is a space inside each pair.",
            "Close [[ with ]], and leave a space after the first pair and before the last.",
            """
            mark=70
            if [[ $mark -gt 50 ]]; then
              echo "passed"
            fi
            """),

        Entry(BashParser.Warning, @"^warning: here-document at line \d+ delimited by end-of-file",
            "<< and a word give a command the lines that follow, up to a line that is that word and nothing else. No such line came, so everything to the end of the file was taken as text. A space before " +
            "the word, or after it, is enough for the line not to be the one.",
            "The commands below are printed or used as text, and never run.",
            "Write the closing word at the very start of its line, with nothing after it.",
            """
            cat <<END
            first line
            second line
            END
            echo "after"
            """),

        Runtime(@"^\[\[?[^ ]+: command not found$",
            "[ is a command, whose last word is ]. With no space after the [, it and the value beside it are one word to Bash, the name of a command there is none of.",
            "Put a space after [ and one before ].",
            """
            mark=70
            if [ "$mark" -gt 50 ]; then
              echo "passed"
            fi
            """),

        Runtime(@"^[^ ]*=[^ ]*: command not found$",
            "Bash puts in what a variable holds before it reads what the line says. So with a $ in front of the name, the line no longer gives a variable a value: it is a word with an = in it, which " +
            "Bash takes for a command.",
            "Leave the $ off a name that is being given a value. The $ is for reading one.",
            """
            mark=70
            mark=80
            echo "$mark"
            """),

        Runtime(@"^-?\d+: command not found$",
            "Bash was left with a number where a command should be. $(( )) on a line of its own puts its answer there; a space after the = of a value leaves the value on its own; and a command's " +
            "output is put in a variable only with $( ).",
            "Write (( )) without a $ to change a number, leave no space after the =, and put $( ) round a command whose output is wanted.",
            """
            count=0
            (( count += 1 ))
            total=5
            echo "$count $total"
            """),

        Runtime(@": command not found$",
            "Bash looked for a command of this name and found none. The name may be misspelt; it may be a function made further down, as a function is there only below the lines that make it; or it " +
            "may be a variable, given its value with a space before the =, which makes the name a command.",
            "Check the spelling, put the function above the first line that calls it, or take out the spaces round the =.",
            """
            greet() {
              echo "hello $1"
            }
            name="Ada"
            greet "$name"
            """),

        Runtime(@": integer(?: expression)? expected$",
            "-eq, -ne, -lt, -le, -gt and -ge compare whole numbers, and one side was not one. It may be text, it may be empty, or it may be the name of a variable without its $.",
            "Put a $ before a variable's name to have its value. To ask whether two texts are the same, use = in place of -eq. A value that could be empty can be given another for then, with :-.",
            """
            typed=""
            if [ "${typed:-0}" -gt 5 ]; then
              echo "more than five"
            else
              echo "five or less"
            fi
            """),

        Runtime(@"^\[: (?:.*(?:unary|binary) operator expected|too many arguments)$",
            "Outside quotes, what a variable holds is cut into words at its spaces, and is no word at all when it is empty. So [ was given fewer or more words than its question has.",
            "Put double quotes round each value inside [ ], so that it is always one word.",
            """
            name="Ada Lovelace"
            if [ "$name" = "Ada Lovelace" ]; then
              echo "found"
            fi
            """),

        Runtime(@"^\[: missing `\]'$",
            "[ is a command, and its last word has to be a ]. Either there is no space before the ], so it is part of the word it touches, or the line has && or || between the brackets, which end the " +
            "command there.",
            "Put a space before ]. Where two questions are joined by && or ||, give each its own [ ].",
            """
            mark=70
            if [ "$mark" -gt 50 ] && [ "$mark" -lt 80 ]; then
              echo "between"
            fi
            """),

        Runtime(@"^\[: syntax error: ",
            "[ ] asks a question about texts, numbers or files, and could make none of the words it was given. It runs no command: a command's name in it is only text.",
            "To ask whether a command succeeded, write it straight after if, with no brackets.",
            """
            if echo "Ada" | grep -q "Ada"; then
              echo "found"
            fi
            """),

        Runtime(@": division by 0 ",
            "A number was divided by 0, which has no answer. A variable that was never given a value, or was given an empty one, counts as 0 here, so a misspelt name is a common cause.",
            "Ask whether the divisor is 0 before dividing, and check that its name is the one that was given a value.",
            """
            total=150
            count=0
            if (( count > 0 )); then
              echo $(( total / count ))
            else
              echo "nothing to share"
            fi
            """, GivesUpTheCommand),

        Runtime(@": value too great for base ",
            "A number written with a 0 in front is read in base 8, whose digits go only to 7. So 08 and 09 are no numbers, though 07 is. The months and days of a date are written like this, so a script " +
            "can work until the 8th.",
            "Put 10# before the value, with its $, to have it read in base 10 whatever it starts with.",
            """
            month="08"
            echo $(( 10#$month + 1 ))
            """, GivesUpTheCommand),

        Runtime(@"arithmetic syntax error|syntax error: (?:operand expected|invalid arithmetic operator)|syntax error in expression",
            "What stands in (( )) could not be worked out. Bash works out whole numbers only, so a decimal point stops it; so does a variable that holds text, or a comma left beside a list's item.",
            "Check what each variable in it holds. For decimals, use awk, which every system with Bash has.",
            """
            price=20
            awk "BEGIN { print $price * 1.5 }"
            """, GivesUpTheCommand),

        Runtime(@": exponent less than 0 ",
            "** raises a number to a power, and Bash does it only for powers of 0 and up, as the answer for any lower is a fraction.",
            "Check the power before using it. For fractions, use awk.",
            """
            awk "BEGIN { print 2 ^ -1 }"
            """, GivesUpTheCommand),

        Runtime(@": unbound variable$",
            "The script turned on set -u, which stops it at a variable that was never given a value. The name may be misspelt, or the line that gives it a value may not have run.",
            "Check the name against the line that gives it its value. Where it may really have none, say what to use then, with :-.",
            """
            set -u
            total=5
            echo "$total ${bonus:-0}"
            """, "The script ends at this line, and nothing after it runs."),

        new()
        {
            RuleIds = [ItsOwnCheck],
            Guide = new MistakeGuide(
                "The script stopped itself here, on purpose. A :? after a variable's name is a check: where the variable has no value, Bash prints what stands after the :? and ends the script.",
                "The script ends at this line, and nothing after it runs.",
                "Look at where the variable gets its value. Where that is given as the script is run, as $1 is, run the script with it. Where the script can do without one, say what to use then, with :- in place of :?.",
                """
                folder=${1:-backup}
                echo "copying to ${folder:?give the folder to copy to}"
                """),
        },

        Runtime(@": readonly variable$",
            "The variable was made readonly, so its value cannot be changed for as long as the script runs - by any line, or inside any function.",
            "Give the new value to a variable of another name, or take readonly off the first.",
            """
            readonly RATE=5
            new_rate=6
            echo "$RATE $new_rate"
            """, GivesUpTheCommand),

        Runtime(@": bad substitution$",
            "Bash could not read what stands between ${ and }. A value has no methods to call, as it has in Python or JavaScript; what can be done to one is written with marks after its name.",
            "Use ^^ after the name for capitals, ,, for small letters, and # before it for the length. macOS's own Bash, 3.2, has no ^^ or ,, and there tr changes the case of what is piped to it: tr '[:lower:]' '[:upper:]'.",
            """
            name="Ada"
            echo "${name^^} ${name,,} ${#name}"
            """, GivesUpTheCommand),

        Runtime(@": No such file or directory$",
            "There is no file or folder of this name where the script is looking: a name with no folder before it is looked for in the folder the script is run from, which may not be the folder the script " +
            "is in.",
            "Check the name and the folder. Ask whether the file is there with -f, or the folder with -d, before using it.",
            """
            if [ -f "marks.txt" ]; then
              cat "marks.txt"
            else
              echo "there is no marks.txt here"
            fi
            """),

        Runtime(@": Is a directory$",
            "The name is a folder's, and what the line does with it needs a file: to run it, to read it or to write to it.",
            "Name the file inside the folder, or go to the folder with cd.",
            """
            folder="."
            if [ -d "$folder" ]; then
              cd "$folder" && echo "in the folder"
            fi
            """),

        Runtime(@"^cd: too many arguments$",
            "cd goes to one folder, and was given several words. Outside quotes, a folder's name with a space in it is cut in two.",
            "Put the folder's name in double quotes.",
            """
            folder="."
            cd "$folder" && echo "in the folder"
            """, "The script stays in the folder it was in, so every file it names after this is looked for in the wrong place."),

        Runtime(@"^local: can only be used in a function$",
            "local makes a variable that lasts only while the function it is in runs, and this line is in no function.",
            "Take local off, or move the line into the function it belongs to.",
            """
            count_up() {
              local count=1
              echo "$count"
            }
            count_up
            """),

        Runtime(@"^return: can only `return' from a function or sourced script$",
            "return leaves a function and goes back to the line that called it. This line is in no function, so Bash refused it and went on to the next.",
            "Use exit to end the script here.",
            """
            if [ "$#" -gt 5 ]; then
              echo "too many names"
              exit 1
            fi
            echo "going on"
            """),

        Runtime(@": numeric argument required$",
            "return and exit give back a whole number from 0 to 255, which says whether the function or the script succeeded: 0 when it did. Text cannot be given back this way.",
            "Print the text with echo, and take it where the function is called with $( ).",
            """
            greeting() {
              echo "hello"
            }
            said=$(greeting)
            echo "$said"
            """),

        Runtime(@": maximum function nesting level exceeded",
            "A function called itself over and over, each call waiting for the next, until there were as many as FUNCNEST allows. Nothing in it stopped before the next call.",
            "Give the function a case where it returns without calling itself, above the call, and have each call bring that case nearer.",
            """
            countdown() {
              if (( $1 == 0 )); then
                return
              fi
              echo "$1"
              countdown $(( $1 - 1 ))
            }
            countdown 3
            """, GivesUpTheCommand),

        Runtime(@": bad array subscript$",
            "The place asked for is before the start of the list. A list's items are at 0 and up; a place below 0 counts back from the end, and cannot go past the first item.",
            "Ask how many items there are, with # before the list's name and [@] after it, before counting back from the end. macOS's own Bash, 3.2, counts back from the end in no list: its last item is at the number of items less 1.",
            """
            marks=(70 80 90)
            if (( ${#marks[@]} > 0 )); then
              echo "${marks[-1]}"
            fi
            """),

        Runtime(@": not a valid identifier$",
            "This cannot be a variable's name. A name is letters, digits and _, and does not start with a digit.",
            "Start the name with a letter or _, and leave the $ off it when it is being given a value.",
            """
            export first_mark=70
            echo "$first_mark"
            """),

        Runtime(@"^printf: .*: invalid number$",
            "printf's %d writes a whole number, and was given something that is not one. It writes 0 in its place, or as much of it as was a number.",
            "Use %s for text, and check that what is given for each %d is a whole number.",
            """
            printf '%s has %d marks\n' "Ada" 3
            """),

        Runtime(@": parameter (?:null or )?not set$",
            "The script asks, with :? after a variable's name, to be stopped when the variable has no value - and it had none.",
            "Give the variable its value before this line, or check what the script was run with.",
            """
            folder="."
            echo "${folder:?no folder was given}"
            """, "The script ends at this line, and nothing after it runs."),

        Runtime(@": substring expression < 0$",
            "The part of the text asked for would end before it starts: a length below 0 counts back from the text's end, and this one goes past where the part begins.",
            "Ask how long the text is, with # before its name, before taking a part of it. macOS's own Bash, 3.2, takes no length below 0: the length to take is worked out from # instead.",
            """
            word="hello"
            if (( ${#word} > 2 )); then
              echo "${word:1:-1}"
            fi
            """, GivesUpTheCommand),
    ];
}
