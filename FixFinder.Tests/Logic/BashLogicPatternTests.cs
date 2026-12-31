using FixFinder.Core.LocalFixes;
using FixFinder.Core.Logic;

namespace FixFinder.Tests;

/// <summary>
/// Mistakes in Bash scripts that Bash says nothing of: each found at its line with its change, and nothing found in the script
/// once it is changed, nor in scripts near to one that are right.
/// </summary>
public class BashLogicPatternTests : IDisposable
{
    private readonly TempFolder _temp = new();

    public void Dispose()
    {
        _temp.Dispose();
        GC.SuppressFinalize(this);
    }

    private SourceFile Read(string code)
    {
        var path = Path.Combine(_temp.Path, "script.sh");
        File.WriteAllText(path, code.ReplaceLineEndings("\n") + "\n");
        return SourceFile.Read(path)!;
    }

    public static TheoryData<string> Names => BashMistake.Names;

    public static TheoryData<string> NamesOfChanged => BashMistake.NamesOfChanged;

    [Theory]
    [MemberData(nameof(Names))]
    public void AMistakeIsFoundAtItsLineWithItsChange(string about)
    {
        var mistake = BashMistake.Named(about);

        var found = Assert.Single(LogicPatterns.Scan(Read(mistake.Code)));

        Assert.Equal((mistake.Check, mistake.Line), (found.PatternId, found.Line));
        Assert.Equal(mistake.ChangedTo?.ReplaceLineEndings("\n"), found.Fix is { } fix ? string.Join("\n", fix.NewLines) : null);
    }

    [Theory]
    [MemberData(nameof(NamesOfChanged))]
    public void OnceChangedNothingIsFound(string about)
    {
        var source = Read(BashMistake.Named(about).Code);
        var changed = string.Join("\n", LogicPatterns.Scan(source).Single().Fix!.ApplyTo(source)!);

        Assert.Empty(LogicPatterns.Scan(Read(changed)));
    }

    /// <summary>The script is read and never run: in it is a command that would delete.</summary>
    [Fact]
    public void AFolderNameThatMayBeEmptyIsFoundWhereItIsDeletedFrom()
    {
        var found = Assert.Single(LogicPatterns.Scan(Read("folder=$1\nrm -r \"$folder/old\"")));

        Assert.Equal(("logic-bash-removes-from-the-root", 2), (found.PatternId, found.Line));
    }

    [Theory]
    [InlineData("a > inside (( ))", "mark=9\nif (( mark > 50 )); then echo \"passed\"; fi")]
    [InlineData("two dates compared as text", "if [[ $1 > \"2024-01-01\" ]]; then echo \"later\"; fi")]
    [InlineData("a loop that reads a pipe and prints as it goes", "cat marks.txt | while read -r mark; do\n  total=$(( total + mark ))\n  echo \"$total\"\ndone")]
    [InlineData("lastpipe, which keeps what the last part of a pipe sets", "shopt -s lastpipe\ntotal=0\ncat marks.txt | while read -r mark; do total=$(( total + mark )); done\necho \"$total\"")]
    [InlineData("a group in ( ) whose variables nothing after reads", "(\n  cd marks || exit 1\n  kept=5\n  echo \"$kept\"\n)\necho \"done\"")]
    [InlineData("text joined with +=", "names=\"Ada\"\nnames+=\" Alan\"\necho \"$names\"")]
    [InlineData("a number added to in a declared whole number", "declare -i count=5\ncount+=1\necho \"$count\"")]
    [InlineData("numbers from seq", "last=3\nfor number in $(seq 1 \"$last\"); do echo \"$number\"; done")]
    [InlineData("every item of a list", "marks=(70 80 90)\nfor mark in \"${marks[@]}\"; do echo \"$mark\"; done\necho \"${#marks[@]}\"")]
    [InlineData("spaces round =", "mark=40\nif [ \"$mark\" = 70 ]; then echo \"seventy\"; fi")]
    [InlineData("a flag that holds true or false, run", "found=true\nif $found; then echo \"found\"; fi")]
    [InlineData("a pattern kept in a variable", "digits='^[0-9]+$'\nif [[ $1 =~ $digits ]]; then echo \"a whole number\"; fi")]
    [InlineData("a file each time round has for itself", "for name in Ada Alan; do\n  echo \"$name\" > \"$name.txt\"\ndone")]
    [InlineData("sort -o, which reads before it writes", "sort -o names.txt names.txt")]
    [InlineData("$? asked once, straight away", "grep -q \"Ada\" names.txt\nif [ $? -eq 0 ]; then echo \"found\"; fi")]
    [InlineData("local on a line of its own", "look() {\n  local answer\n  answer=$(date) || return 1\n  echo \"$answer\"\n}\nlook")]
    [InlineData("a $ meant for awk", "awk '{ print $1 }' names.txt")]
    [InlineData("a $ meant for another shell", "bash -c 'echo $HOME'")]
    [InlineData("echo -e", "echo -e \"one\\ntwo\"")]
    [InlineData("printf", "printf \"one\\ntwo\\n\"")]
    [InlineData("a function that says yes or no by what it returns", "is_even() { return $(( $1 % 2 )); }\nif is_even 4; then echo \"even\"; fi")]
    [InlineData("a name the script is given from outside", "echo \"$HOME $USER $PATH\"")]
    [InlineData("a name in braces with text after it", "name=\"Ada\"\necho \"file is ${name}_mark\"")]
    [InlineData("a folder held to be given", "folder=${1:?give a folder}\nrm -r \"$folder/old\"")]
    [InlineData("a list with a comma inside a text", "names=(\"Lovelace, Ada\" \"Turing, Alan\")\necho \"${names[0]}\"")]
    [InlineData("*) last", "case $1 in\n  *.txt) echo \"text\" ;;\n  *) echo \"something else\" ;;\nesac")]
    [InlineData("a script for sh with nothing of Bash's in it", "#!/bin/sh\nname=\"Ada\"\n[ -n \"$name\" ] && echo \"$name\"")]
    [InlineData("a percentage multiplied first", "right=45\nall=60\necho \"$(( right * 100 / all ))%\"")]
    public void WhatIsRightIsLeftAlone(string about, string code)
    {
        var found = LogicPatterns.Scan(Read(code));

        Assert.True(found.Count == 0, $"{about}: {string.Join("; ", found.Select(each => $"{each.PatternId} line {each.Line}: {each.Message}"))}");
    }
}
