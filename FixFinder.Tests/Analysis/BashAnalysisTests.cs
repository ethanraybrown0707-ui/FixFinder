using FixFinder.Core.Analysis.Checks;
using FixFinder.Core.Analysis.Frontends;
using Xunit.Abstractions;

namespace FixFinder.Tests;

/// <summary>
/// Bash scripts read by Axiom's own reader and followed value by value: pairs that differ in one thing, the wrong one drawing
/// exactly what it should and the right one nothing. What each does was seen in Bash 5.3.15.
/// </summary>
public class BashAnalysisTests(ITestOutputHelper output) : IDisposable
{
    private readonly TempFolder _temp = new();

    public void Dispose()
    {
        _temp.Dispose();
        GC.SuppressFinalize(this);
    }

    /// <summary>What the script is about, its code after the first line, and what is found in it: each check, without "analysis-", and its line.</summary>
    public static TheoryData<string, string, string> Scripts => new()
    {
        { "an average that says the count is 0 and divides by it all the same", """
            average() {
                local total=$1 count=$2
                if [ "$count" -eq 0 ]; then
                    echo "no marks"
                fi
                echo $((total / count))
            }
            average 10 0
            """, "division-by-zero@7" },
        { "an average that says the count is 0 and returns", """
            average() {
                local total=$1 count=$2
                if [ "$count" -eq 0 ]; then
                    echo "no marks"
                    return 1
                fi
                echo $((total / count))
            }
            average 10 0
            """, "" },
        { "an average of a list nothing is in", """
            marks=()
            sum=0
            for mark in "${marks[@]}"; do
                sum=$((sum + mark))
            done
            echo "Average: $((sum / ${#marks[@]}))"
            """, "division-by-zero@7" },
        { "an average of a list of three", """
            marks=(70 80 90)
            sum=0
            for mark in "${marks[@]}"; do
                sum=$((sum + mark))
            done
            echo "Average: $((sum / ${#marks[@]}))"
            """, "" },
        { "a number typed, and 100 divided by it", """
            read -r people
            echo "Each pays $((100 / people))"
            """, "division-by-zero@3" },
        { "a number typed, asked after with -eq 0 first", """
            read -r people
            if [ "$people" -eq 0 ]; then
                echo "nobody"
                exit 1
            fi
            echo "Each pays $((100 / people))"
            """, "" },

        // [0-9]+ takes 0, so the division is still by whatever was typed.
        { "a number typed, held to be digits", """
            read -r people
            if [[ ! $people =~ ^[0-9]+$ ]]; then
                echo "not a number"
                exit 1
            fi
            echo $((100 / people))
            """, "division-by-zero@7" },
        { "a number typed, held to be digits that do not start with 0", """
            read -r people
            if [[ ! $people =~ ^[1-9][0-9]*$ ]]; then
                echo "not a number"
                exit 1
            fi
            echo $((100 / people))
            """, "" },
        { "a number typed, asked after by a function of the script's own", """
            is_valid() { [ "$1" -gt 0 ]; }
            read -r people
            is_valid "$people" || exit 1
            echo $((100 / people))
            """, "" },
        { "a division where one turn of the loop makes 0", """
            for i in $(seq 1 5); do
                echo $((10 / (i - 3)))
            done
            """, "division-by-zero@3" },
        { "a division where no turn of the loop makes 0", """
            for i in $(seq 1 5); do
                echo $((10 / (i + 3)))
            done
            """, "" },

        { "a loop that never changes what its test reads", """
            countdown() {
                local left=$1
                while [ "$left" -gt 0 ]; do
                    echo "$left"
                done
            }
            """, "loop-never-ends@4" },
        { "a loop that takes one away each time", """
            countdown() {
                local left=$1
                while [ "$left" -gt 0 ]; do
                    echo "$left"
                    left=$((left - 1))
                done
            }
            """, "" },
        { "a loop whose number is taken away from with (( ))", """
            left=3
            until [ "$left" -eq 0 ]; do
                echo "$left"
                ((left--))
            done
            """, "" },
        { "a loop that waits for something outside the script", """
            while [ ! -f ready.txt ]; do
                sleep 1
            done
            """, "" },

        { "a function that calls itself whatever it is given", """
            tell() {
                echo "$1"
                tell "$1"
            }
            """, "recursion-never-ends@4" },
        { "a factorial that never stops asking for the one below", """
            factorial() {
                local n=$1
                echo $((n * $(factorial $((n - 1)))))
            }
            """, "recursion-never-ends@4" },
        { "a factorial that stops at 1", """
            factorial() {
                local n=$1
                if [ "$n" -le 1 ]; then
                    echo 1
                else
                    echo $((n * $(factorial $((n - 1)))))
                fi
            }
            factorial 5
            """, "" },

        { "a pass mark asked after once a lower one was", """
            grade() {
                local mark=$1
                if [ "$mark" -ge 70 ]; then
                    echo "First"
                elif [ "$mark" -ge 40 ]; then
                    echo "Pass"
                elif [ "$mark" -ge 60 ]; then
                    echo "Upper second"
                else
                    echo "Fail"
                fi
            }
            grade 65
            """, "never-true@8" },
        { "pass marks asked after highest first", """
            grade() {
                local mark=$1
                if [ "$mark" -ge 70 ]; then
                    echo "First"
                elif [ "$mark" -ge 60 ]; then
                    echo "Upper second"
                elif [ "$mark" -ge 40 ]; then
                    echo "Pass"
                else
                    echo "Fail"
                fi
            }
            grade 65
            """, "" },
        { "an age both below 0 and above 120", """
            read -r age
            if [ "$age" -lt 0 ] && [ "$age" -gt 120 ]; then
                echo "not an age"
            fi
            """, "never-true@3" },
        { "an age below 0 or above 120", """
            read -r age
            if [ "$age" -lt 0 ] || [ "$age" -gt 120 ]; then
                echo "not an age"
            fi
            """, "" },
        { "a number that is below 0 or is not", """
            read -r age
            if (( age < 0 || age >= 0 )); then
                echo "always"
            fi
            """, "always-true@3" },

        { "a price worked out and the old one printed", """
            sale() {
                local price=$1
                local discounted=$((price * 90 / 100))
                echo "$price"
            }
            sale 50
            """, "value-never-read@4" },
        { "a price worked out and printed", """
            sale() {
                local price=$1
                local discounted=$((price * 90 / 100))
                echo "$discounted"
            }
            sale 50
            """, "" },

        { "a found nothing sets", """
            found=false
            for name in Ann Ben; do
                if [ "$name" = Ben ]; then
                    echo "Here is Ben"
                fi
            done
            if [ "$found" = true ]; then echo "found"; fi
            """, "flag-never-set@8" },
        { "a found nothing sets, run as true or false", """
            look_for() {
                local found=false
                for name in Ann Ben; do
                    if [ "$name" = "$1" ]; then
                        echo "Here is $name"
                    fi
                done
                if $found; then echo "found"; fi
            }
            look_for Ann
            """, "flag-never-set@9" },
        { "a found the loop sets", """
            found=false
            for name in Ann Ben; do
                if [ "$name" = Ben ]; then
                    found=true
                fi
            done
            if [ "$found" = true ]; then echo "found"; fi
            """, "" },

        { "text typed, given to eval", """
            read -r folder
            eval "ls $folder"
            """, "code-injection@3" },
        { "text typed, given to another shell to run", """
            read -r folder
            bash -c "ls $folder"
            """, "code-injection@3" },
        { "text typed, given to a function that runs it", """
            run() { eval "$1"; }
            read -r wanted
            run "$wanted"
            """, "code-injection@4" },
        { "text typed, given to a command as one of its arguments", """
            read -r folder
            ls "$folder"
            """, "" },
        { "text typed, held to be small letters first", """
            read -r wanted
            if [[ ! $wanted =~ ^[a-z]+$ ]]; then exit 1; fi
            eval "$wanted"
            """, "" },
        { "text typed, one of the ones a case names", """
            read -r wanted
            case "$wanted" in
                pwd|date) eval "$wanted" ;;
                *) echo "no" ;;
            esac
            """, "" },
        { "all the script is given, run", """
            eval "$@"
            """, "code-injection@2" },
        { "text typed, put into a query", """
            read -r name
            sqlite3 shop.db "SELECT * FROM users WHERE name = '$name'"
            """, "sql-injection@3" },
        { "a name of the script's own, put into a query", """
            name="Ann"
            sqlite3 shop.db "SELECT * FROM users WHERE name = '$name'"
            """, "" },
    };

    [Theory]
    [MemberData(nameof(Scripts))]
    public async Task AScriptDrawsWhatItShouldAndNothingElse(string about, string code, string expected)
    {
        var path = Path.Combine(_temp.Path, "script.sh");
        await File.WriteAllTextAsync(path, "#!/bin/bash\n" + code.ReplaceLineEndings("\n") + "\n");

        var program = await BashFrontend.ReadAsync([path]);
        Assert.Empty(program.Problems);
        var findings = AbstractChecks.Run(program, new SourceText());
        foreach (var finding in findings) output.WriteLine($"{about}: line {finding.Span.Line}: {finding.CheckId}: {finding.Message}");

        Assert.Equal(expected, string.Join(" ", findings.OrderBy(finding => finding.Span.Line).Select(finding => $"{finding.CheckId["analysis-".Length..]}@{finding.Span.Line}")));
    }

    /// <summary>What Bash says when a division is by 0 is quoted as Bash says it, and the number typed is named by its line.</summary>
    [Fact]
    public async Task ADivisionByWhatIsTypedSaysWhichLineReadIt()
    {
        var finding = Assert.Single(await FindAsync("read -r people\necho \"Each pays $((100 / people))\"\n"));

        Assert.Equal("`people` is 0 when the number typed at line 2 is 0, so `100 / people` fails with the error \"division by 0\"", finding.Message);
    }

    /// <summary>A function answering through $( ) waits for the call inside it, so endless calls are said to wait, not to run out of room.</summary>
    [Fact]
    public async Task EndlessCallsThroughWhatAFunctionPrintsAreSaidToWait()
    {
        var finding = Assert.Single(await FindAsync("double() {\n    echo $((2 * $(double $1)))\n}\n"));

        Assert.EndsWith("they never end: each waits for what the one after it prints", finding.Message, StringComparison.Ordinal);
    }

    private async Task<IReadOnlyList<AnalysisFinding>> FindAsync(string code)
    {
        var path = Path.Combine(_temp.Path, "script.sh");
        await File.WriteAllTextAsync(path, "#!/bin/bash\n" + code);
        return AbstractChecks.Run(await BashFrontend.ReadAsync([path]), new SourceText());
    }
}
