using FixFinder.Core.Analysis.Dynamic;
using FixFinder.Core.LocalFixes;

namespace FixFinder.Tests;

/// <summary>
/// How a PowerShell line that printed "You cannot call a method on a null-valued expression." or "Cannot index into a null
/// array." is read for what held $null - and how PowerShell's comments and text are blanked so they are not read as code.
/// </summary>
public class PowerShellNullOriginTests
{
    private const string MethodOnNull = "You cannot call a method on a null-valued expression.";

    private const string IndexIntoNull = "Cannot index into a null array.";

    /// <summary>
    /// The line's only method call, or only item taken, on a variable says what held $null: the variable itself, said to be
    /// $null by the error - or, through one property, $null only when the copy prints so.
    /// </summary>
    [Theory]
    [InlineData("InvokeMethodOnNull", MethodOnNull, "Write-Output $found.ToUpper()", "calls ToUpper on {0}", "$found", "$null")]
    [InlineData("InvokeMethodOnNull", MethodOnNull, "Write-Output $found.Name.ToUpper()", "calls ToUpper on the Name of {0}", "$found", null)]
    [InlineData("InvokeMethodOnNull", MethodOnNull, "$rounded = [Math]::Round($total.Average(), 2)", "calls Average on {0}", "$total", "$null")]
    [InlineData("NullArray", IndexIntoNull, "Write-Output $marks[0]", "takes an item out of {0}", "$marks", "$null")]
    [InlineData("NullArray", IndexIntoNull, "[int]$first = $marks[0]", "takes an item out of {0}", "$marks", "$null")]
    [InlineData("NullArray", IndexIntoNull, "Write-Output $report.Marks[0]", "takes an item out of the Marks of {0}", "$report", null)]
    public void TheVariableTheLinesOnlyCallOrItemIsOnHeldTheNull(string errorCode, string message, string line, string doing, string name, string? value)
    {
        var read = PowerShellNullOrigin.Read(errorCode, message, line, CodeText.Mask(line, Syntax.PowerShell));

        Assert.Equal((doing, name, value), read);
    }

    /// <summary>
    /// Nothing is said when the line does not show which value was $null: two method calls, PowerShell's own $_, a call
    /// inside $( ) in text, a property of a property, or a message that is not one of the two.
    /// </summary>
    [Theory]
    [InlineData("InvokeMethodOnNull", MethodOnNull, "Write-Output $name.Trim().ToUpper()")]
    [InlineData("InvokeMethodOnNull", MethodOnNull, "$team | ForEach-Object { $_.ToUpper() }")]
    [InlineData("InvokeMethodOnNull", MethodOnNull, "Write-Output \"$($found.Name)\" $found.ToUpper()")]
    [InlineData("InvokeMethodOnNull", MethodOnNull, "Write-Output $found.Address.City.ToUpper()")]
    [InlineData("NullArray", IndexIntoNull, "Write-Output $marks[0] $names[1]")]
    [InlineData("InvokeMethodOnNull", "Method invocation failed because [System.Int32] does not contain a method named 'ToUpper'.", "Write-Output $count.ToUpper()")]
    public void ALineThatDoesNotShowWhatHeldTheNullSaysNothing(string errorCode, string message, string line)
    {
        Assert.Null(PowerShellNullOrigin.Read(errorCode, message, line, CodeText.Mask(line, Syntax.PowerShell)));
    }

    /// <summary>
    /// PowerShell's text and comments blanked: '' is a quote in single quotes, a backslash is only a backslash, quotes inside
    /// $( ) stay in the text around them, a # inside a word is no comment, and a backtick's quote is code.
    /// </summary>
    [Theory]
    [InlineData("$name = 'it''s' # note", "$name = '     '       ")]
    [InlineData("Write-Output \"C:\\marks\\\" + $total", "Write-Output \"         \" + $total")]
    [InlineData("\"$($found.Name + \"!\")\" | Write-Output", "\"                    \" | Write-Output")]
    [InlineData("Write-Output a#b", "Write-Output a#b")]
    [InlineData("Write-Output `\"quoted`\"", "Write-Output `\"quoted`\"")]
    public void PowerShellsTextAndCommentsAreBlanked(string line, string blanked)
    {
        Assert.Equal(blanked, CodeText.Mask(line, Syntax.PowerShell));
    }

    /// <summary>
    /// Where a line ends its statement, so an if on the next line starts one: not after a pipe, a comma, a backtick or an
    /// operator, after which the statement goes on - nor after a command's switch, which reads as an operator.
    /// </summary>
    [Theory]
    [InlineData("$limit = 50", true)]
    [InlineData("$name = \"     \"", true)]
    [InlineData("foreach ($score in $scores) {", true)]
    [InlineData("}", true)]
    [InlineData("$index++", true)]
    [InlineData("\"@", true)]
    [InlineData("$ready = $found -and", false)]
    [InlineData("$team |", false)]
    [InlineData("$marks = 70,", false)]
    [InlineData("Write-Output `", false)]
    [InlineData("Get-ChildItem -Recurse", false)]
    public void ALineEndsItsStatementWhereNothingCarriesItOn(string masked, bool ends)
    {
        Assert.Equal(ends, PowerShellNullOrigin.Dialect.EndsAStatement(masked));
    }

    /// <summary>
    /// The decisions are read only when if, elseif, else and while are all written in small letters - not where one is
    /// If or ELSE, which PowerShell takes as the same word; a name that only holds one of them, $x.Else or Get-Else, is not one.
    /// </summary>
    [Theory]
    [InlineData("if ($x) {|} elseif ($y) {|} else {|}|while ($z) {", true)]
    [InlineData("$total = $x.Else|Get-Else", true)]
    [InlineData("If ($x) {|}", false)]
    [InlineData("if ($x) {|} Else {|}", false)]
    [InlineData("WHILE ($z) {", false)]
    public void DecisionsAreReadOnlyWhenTheirWordsAreInSmallLetters(string masked, bool read)
    {
        Assert.Equal(read, PowerShellNullOrigin.Dialect.DecisionsReadAsWritten(masked.Split('|')));
    }

    /// <summary>A here-string, and a &lt;# #&gt; comment, run on over the lines until they close.</summary>
    [Fact]
    public void HereStringsAndBlockCommentsRunOnOverLines()
    {
        Assert.Equal(["$text = @\"", "         ", "  ", "$x = 1"], CodeText.MaskAll(["$text = @\"", "a # b \"c\"", "\"@", "$x = 1"], Syntax.PowerShell));
        Assert.Equal(["    ", "     $x = 1"], CodeText.MaskAll(["<# a", "b #> $x = 1"], Syntax.PowerShell));
    }
}
