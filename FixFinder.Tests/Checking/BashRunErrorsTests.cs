using FixFinder.Core.Checking;
using FixFinder.Core.Execution;
using FixFinder.Core.Parsing;
using FixFinder.Core.Parsing.Parsers;

namespace FixFinder.Tests;

/// <summary>
/// What the errors a Bash script's run printed say of the run: which of them ended it, and which line of the script a program it
/// started was run from. Each message is one Bash 5.3.15, or a program Git brings with it, was seen to print.
/// </summary>
public class BashRunErrorsTests : IDisposable
{
    private readonly TempFolder _temp = new();

    public void Dispose()
    {
        _temp.Dispose();
        GC.SuppressFinalize(this);
    }

    private string Script(string code)
    {
        var path = Path.Combine(_temp.Path, "marks.sh");
        File.WriteAllText(path, code + "\n");
        return path;
    }

    private static CapturedLine[] Said(params string[] lines) => [.. lines.Select((line, index) => new CapturedLine(index + 1, StreamKind.StdErr, line, TimeSpan.Zero))];

    private static ParsedError Error(string line) => Assert.Single(BashParser.RunErrors(Said(line)));

    [Theory]
    [InlineData("total=150\ncount=0\necho $(( total / count ))\necho \"done\"", "marks.sh: line 3: total / count : division by 0 (error token is \"count \")", true)]
    [InlineData("ehco \"hello\"\necho \"done\"", "marks.sh: line 1: ehco: command not found", true)]
    [InlineData("set -u\necho \"$totl\"\necho \"done\"", "marks.sh: line 2: totl: unbound variable", false)]
    [InlineData("echo \"${folder:?no folder}\"\necho \"done\"", "marks.sh: line 1: folder: no folder", false)]
    [InlineData("set -e\ncd reports\necho \"done\"", "marks.sh: line 2: cd: reports: No such file or directory", false)]
    [InlineData("set -euo pipefail\ncd reports\necho \"done\"", "marks.sh: line 2: cd: reports: No such file or directory", false)]
    // set -e lets a command fail where the script asks whether it did.
    [InlineData("set -e\ncd reports || echo \"none\"\necho \"done\"", "marks.sh: line 2: cd: reports: No such file or directory", true)]
    [InlineData("set -e\nif cd reports; then echo \"there\"; fi\necho \"done\"", "marks.sh: line 2: cd: reports: No such file or directory", true)]
    [InlineData("set -e\nopen() { cd reports; }\nif open; then echo \"there\"; fi", "marks.sh: line 2: cd: reports: No such file or directory", true)]
    public void BashGoesOnPastMostErrors(string code, string said, bool goesOn) =>
        Assert.Equal(goesOn, BashRunErrors.GoesOnAfter(Error(said), Script(code)));

    [Theory]
    [InlineData("folder=$1\necho \"copying to ${folder:?give the folder to copy to}\"", "marks.sh: line 2: folder: give the folder to copy to", true)]
    [InlineData("folder=${1:?no folder was given}", "marks.sh: line 1: 1: no folder was given", true)]
    [InlineData("folder=$1\ncd \"$folder/old\"", "marks.sh: line 2: cd: /old: No such file or directory", false)]
    public void AScriptThatStopsAtItsOwnCheckIsKnownByIt(string code, string said, bool itsOwn) =>
        Assert.Equal(itsOwn, BashRunErrors.IsItsOwnCheck(Error(said), Script(code)));

    /// <summary>cat names no line of the script, and there is one cat in it: the message is put at that line.</summary>
    [Fact]
    public void WhatAProgramSaidIsPutAtTheOnlyLineThatRunsIt()
    {
        var script = Script("echo \"marks\"\ncat marks.txt\necho \"done\"");

        var error = Assert.Single(BashRunErrors.In(Said("cat: marks.txt: No such file or directory"), script));

        Assert.Equal(2, error.CulpritFrame?.Line);
        Assert.Equal("cat: marks.txt: No such file or directory", error.Message);
    }

    [Fact]
    public void OfTwoLinesThatRunItTheOneGivenTheFileIsNamed()
    {
        var script = Script("cat names.txt\ncat marks.txt");

        Assert.Equal(2, Assert.Single(BashRunErrors.In(Said("cat: marks.txt: No such file or directory"), script)).CulpritFrame?.Line);
    }

    /// <summary>Which of the two it was cannot be told, and a script brought in may have run it too: nothing is said of it.</summary>
    [Theory]
    [InlineData("cat \"$first\"\ncat \"$second\"")]
    [InlineData("source ./more.sh\ncat marks.txt")]
    [InlineData("cat() { echo \"mine\"; }\ncat marks.txt")]
    public void WhereItCannotBeToldNoLineIsNamed(string code) =>
        Assert.Empty(BashRunErrors.In(Said("cat: marks.txt: No such file or directory"), Script(code)));
}
