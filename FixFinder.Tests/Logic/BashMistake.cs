namespace FixFinder.Tests;

/// <summary>A Bash script with one mistake Bash says nothing of, or nothing to the point.</summary>
/// <param name="Line">The line the mistake is on.</param>
/// <param name="Printed">What Bash 5.3.15 printed for it, its lines joined by " / ".</param>
/// <param name="ChangedTo">What the change makes of the lines it is of, or null where none is offered.</param>
/// <param name="ThenPrinted">What Bash 5.3.15 printed for it once changed.</param>
public sealed record BashMistake(string About, string Check, int Line, string Code, string Printed, string? ChangedTo = null, string? ThenPrinted = null)
{
    /// <summary>Every mistake, each script run as it is and once changed.</summary>
    public static IReadOnlyList<BashMistake> All { get; } =
    [
        new("greater makes file", "logic-bash-greater-makes-file", 2, """
            mark=9
            if [ "$mark" > 50 ]; then
              echo "passed"
            else
              echo "failed"
            fi
            """, "passed", "if [ \"$mark\" -gt 50 ]; then", "failed"),
        new("numbers compared as text", "logic-bash-numbers-compared-as-text", 2, """
            mark=100
            if [[ $mark > 50 ]]; then
              echo "passed"
            else
              echo "failed"
            fi
            """, "failed", "if [[ $mark -gt 50 ]]; then", "passed"),
        new("lost in pipe", "logic-bash-lost-in-pipe", 4, """
            printf '70\n80\n' > marks.tmp
            total=0
            cat marks.tmp | while read -r mark; do
              total=$(( total + mark ))
            done
            echo "$total"
            """, "0", """
            while read -r mark; do
              total=$(( total + mark ))
            done < marks.tmp
            """, "150"),
        new("lost in pipe2", "logic-bash-lost-in-pipe", 3, """
            total=0
            printf '70\n80\n' | while read -r mark; do
              total=$(( total + mark ))
            done
            echo "$total"
            """, "0", """
            while read -r mark; do
              total=$(( total + mark ))
            done < <(printf '70\n80\n')
            """, "150"),
        new("lost in pipe3", "logic-bash-lost-in-pipe", 1, """
            echo "Ada" | read -r name
            echo "Hello $name"
            """, "Hello"),
        new("lost in brackets", "logic-bash-lost-in-brackets", 2, """
            (
              kept=5
              echo "set"
            )
            echo "kept is $kept"
            """, "set / kept is", """
            {
              kept=5
              echo "set"
            }
            """, "set / kept is 5"),
        new("lost in brackets2", "logic-bash-lost-in-brackets", 1, """
            (kept=5)
            echo "kept is $kept"
            """, "kept is", "{ kept=5; }", "kept is 5"),
        new("sum kept as text", "logic-bash-sum-kept-as-text", 3, """
            total=0
            for mark in 70 80; do
              total=$total+$mark
            done
            echo "$total"
            """, "0+70+80", "  total=$(( total + mark ))", "150"),
        new("sum kept as text2", "logic-bash-sum-kept-as-text", 4, """
            i=1
            while [ "$i" -lt 3 ]; do
              echo "$i"
              i=$i+1
            done
            """, "1 / sum-kept-as-text2.sh: line 2: [: 1+1: integer expected", "  i=$(( i + 1 ))", "1 / 2"),
        new("plus equals joins", "logic-bash-plus-equals-joins", 2, """
            count=5
            count+=1
            echo "$count"
            """, "51", "count=$(( count + 1 ))", "6"),
        new("range with variable", "logic-bash-range-with-variable", 2, """
            last=3
            for number in {1..$last}; do
              echo "$number"
            done
            """, "{1..3}", "for (( number = 1; number <= last; number++ )); do", "1 / 2 / 3"),
        new("list first item", "logic-bash-list-first-item", 2, """
            marks=(70 80 90)
            for mark in $marks; do
              echo "$mark"
            done
            """, "70", "for mark in \"${marks[@]}\"; do", "70 / 80 / 90"),
        new("list first item2", "logic-bash-list-first-item", 2, """
            marks=(70 80 90)
            echo "$marks"
            """, "70", "echo \"${marks[@]}\"", "70 80 90"),
        new("length of first item", "logic-bash-length-of-first-item", 2, """
            marks=(70 80 90)
            echo "${#marks}"
            """, "2", "echo \"${#marks[@]}\"", "3"),
        new("added to first item", "logic-bash-added-to-first-item", 2, """
            marks=(70 80)
            marks+=95
            echo "${marks[@]}"
            """, "7095 80", "marks+=(95)", "70 80 95"),
        new("list with commas", "logic-bash-list-with-commas", 1, """
            marks=(70, 80, 90)
            echo "${marks[0]}"
            """, "70,", "marks=(70 80 90)", "70"),
        new("test of one word", "logic-bash-test-of-one-word", 2, """
            mark=40
            if [ $mark=70 ]; then
              echo "seventy"
            else
              echo "something else"
            fi
            """, "seventy", "if [ $mark = 70 ]; then", "something else"),
        new("test of one word2", "logic-bash-test-of-one-word", 1, """
            if [ false ]; then
              echo "yes"
            else
              echo "no"
            fi
            """, "yes", "if false; then", "no"),
        new("test of one word3", "logic-bash-test-of-one-word", 2, """
            mark=40
            if [[ $mark==70 ]]; then
              echo "seventy"
            else
              echo "something else"
            fi
            """, "seventy", "if [[ $mark == 70 ]]; then", "something else"),
        new("or one word", "logic-bash-or-one-word", 2, """
            answer=no
            if [ "$answer" = "yes" -o "y" ]; then
              echo "going on"
            else
              echo "stopping"
            fi
            """, "going on", "if [ \"$answer\" = \"yes\" -o \"$answer\" = \"y\" ]; then", "stopping"),
        new("or one word2", "logic-bash-or-one-word", 2, """
            answer=no
            if [[ $answer == "yes" || "y" ]]; then
              echo "going on"
            else
              echo "stopping"
            fi
            """, "going on", "if [[ $answer == \"yes\" || $answer == \"y\" ]]; then", "stopping"),
        new("not empty unquoted", "logic-bash-not-empty-unquoted", 2, """
            name=""
            if [ -n $name ]; then
              echo "hello $name"
            else
              echo "no name"
            fi
            """, "hello", "if [ -n \"$name\" ]; then", "no name"),
        new("pattern in quotes", "logic-bash-pattern-in-quotes", 2, """
            typed=42
            if [[ $typed =~ "^[0-9]+$" ]]; then
              echo "a whole number"
            else
              echo "something else"
            fi
            """, "something else", "if [[ $typed =~ ^[0-9]+$ ]]; then", "a whole number"),
        new("pattern in quotes2", "logic-bash-pattern-in-quotes", 2, """
            file=notes.txt
            if [[ $file == "*.txt" ]]; then
              echo "text"
            else
              echo "something else"
            fi
            """, "something else", "if [[ $file == *.txt ]]; then", "text"),
        new("pattern in quotes3", "logic-bash-pattern-in-quotes", 3, """
            file=notes.txt
            case $file in
              "*.txt") echo "text" ;;
              *) echo "something else" ;;
            esac
            """, "something else", "  *.txt) echo \"text\" ;;", "text"),
        new("assigns in condition", "logic-bash-assigns-in-condition", 2, """
            mark=5
            if (( mark = 6 )); then
              echo "six"
            else
              echo "still $mark"
            fi
            """, "six", "if (( mark == 6 )); then", "still 5"),
        new("file written over", "logic-bash-file-written-over", 2, """
            for mark in 70 80 90; do
              echo "$mark" > marks.tmp
            done
            cat marks.tmp
            """, "90", """
              echo "$mark"
            done > marks.tmp
            """, "70 / 80 / 90"),
        new("file written over2", "logic-bash-file-written-over", 3, """
            for mark in 70 80 90; do
              double=$(( mark * 2 ))
              echo "$double" > doubles.tmp
              echo "did $mark"
            done
            cat doubles.tmp
            """, "did 70 / did 80 / did 90 / 180", """
            : > doubles.tmp
            for mark in 70 80 90; do
              double=$(( mark * 2 ))
              echo "$double" >> doubles.tmp
            """, "did 70 / did 80 / did 90 / 140 / 160 / 180"),
        new("file emptied before read", "logic-bash-file-emptied-before-read", 2, """
            printf 'b\na\n' > names.tmp
            sort names.tmp > names.tmp
            cat names.tmp
            """, "", "sort names.tmp > names.tmp.new && mv names.tmp.new names.tmp", "a / b"),
        new("status of another", "logic-bash-status-of-another", 3, """
            grep -q "Ada" /dev/null
            echo "looked"
            if [ $? -eq 0 ]; then
              echo "found"
            else
              echo "not there"
            fi
            """, "looked / found", """
            status=$?
            echo "looked"
            if [ $status -eq 0 ]; then
            """, "looked / not there"),
        new("status of another2", "logic-bash-status-of-another", 5, """
            check() { return 3; }
            check
            if [ $? -eq 1 ]; then
              echo "one"
            elif [ $? -eq 3 ]; then
              echo "three"
            else
              echo "neither"
            fi
            """, "neither", """
            status=$?
            if [ $status -eq 1 ]; then
              echo "one"
            elif [ $status -eq 3 ]; then
            """, "three"),
        new("local hides status", "logic-bash-local-hides-status", 3, """
            check() { return 3; }
            look() {
              local answer=$(check)
              if [ $? -ne 0 ]; then
                echo "it failed"
              else
                echo "it worked"
              fi
            }
            look
            """, "it worked", """
              local answer
              answer=$(check)
            """, "it failed"),
        new("local hides status2", "logic-bash-local-hides-status", 3, """
            check() { return 3; }
            look() {
              local answer=$(check) || echo "it failed"
              echo "looked"
            }
            look
            """, "looked", """
              local answer
              answer=$(check) || echo "it failed"
            """, "it failed / looked"),
        new("name in single quotes", "logic-bash-name-in-single-quotes", 2, """
            name="Ada"
            echo 'Hello $name'
            """, "Hello $name", "echo \"Hello $name\"", "Hello Ada"),
        new("escape printed", "logic-bash-escape-printed", 1, """
            echo "one\ntwo"
            """, "one\\ntwo", "echo -e \"one\\ntwo\"", "one / two"),
        new("answer returned not printed", "logic-bash-answer-returned-not-printed", 2, """
            add() {
              return $(( $1 + $2 ))
            }
            total=$(add 2 3)
            echo "total is $total"
            """, "total is", "  echo $(( $1 + $2 ))", "total is 5"),
        new("misspelt name", "logic-bash-misspelt-name", 2, """
            total=150
            echo "total is $totl"
            """, "total is", "echo \"total is $total\"", "total is 150"),
        new("name runs on", "logic-bash-name-runs-on", 2, """
            name="Ada"
            echo "file is $name_mark"
            """, "file is", "echo \"file is ${name}_mark\"", "file is Ada_mark"),
        new("percent divided first", "logic-bash-percent-divided-first", 3, """
            right=45
            all=60
            echo "$(( right / all * 100 ))%"
            """, "0%", "echo \"$(( right * 100 / all ))%\"", "75%"),
        new("status too large", "logic-bash-status-too-large", 1, """
            check() { return 256; }
            check
            echo "$?"
            """, "0"),
        new("names split at spaces", "logic-bash-names-split-at-spaces", 2, """
            echo x > "first mark.tmp2"
            for file in $(ls *.tmp2); do
              echo "[$file]"
            done
            """, "[first] / [mark.tmp2]", "for file in *.tmp2; do", "[first mark.tmp2]"),
        new("lines read as words", "logic-bash-lines-read-as-words", 2, """
            printf 'Ada Lovelace\nAlan Turing\n' > people.tmp
            for line in $(cat people.tmp); do
              echo "[$line]"
            done
            """, "[Ada] / [Lovelace] / [Alan] / [Turing]", """
            while IFS= read -r line; do
              echo "[$line]"
            done < people.tmp
            """, "[Ada Lovelace] / [Alan Turing]"),
        new("case never reached", "logic-bash-case-never-reached", 4, """
            file=notes.txt
            case $file in
              *) echo "something else" ;;
              *.txt) echo "text" ;;
            esac
            """, "something else"),
        new("defined twice", "logic-bash-defined-twice", 2, """
            greet() { echo "hello"; }
            greet() { echo "goodbye"; }
            greet
            """, "goodbye"),
        new("needs bash", "logic-bash-needs-bash", 2, """
            #!/bin/sh
            marks=(70 80)
            echo "${marks[1]}"
            """, "80", "#!/bin/bash", "80"),
    ];

    /// <summary>The mistake of a name: a test names each by it, so what fails can be told from the test's own name.</summary>
    public static BashMistake Named(string about) => All.Single(mistake => mistake.About == about);

    public static TheoryData<string> Names => [.. All.Select(mistake => mistake.About)];

    public static TheoryData<string> NamesOfChanged => [.. All.Where(mistake => mistake.ChangedTo is not null).Select(mistake => mistake.About)];
}
