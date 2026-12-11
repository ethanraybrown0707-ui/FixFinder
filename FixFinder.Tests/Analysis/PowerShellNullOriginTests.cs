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

    /// <summary>
    /// A param(...) over several lines, after the attributes above it, gives each parameter with its type, and the line it
    /// ends on - where what the copy puts at the body's start goes; on the line of the function's { too.
    /// </summary>
    [Theory]
    [InlineData("function Find-Member {|    [CmdletBinding()]|    param(|        [Parameter(Mandatory)]|        $Team,|        [string]$Name = 'Ada'|    )|    return $null|}", 7)]
    [InlineData("function Find-Member { param(|        $Team,|        [string]$Name)|    return $null|}", 3)]
    [InlineData("function Find-Member|{|    param($Team, [string]$Name)|    return $null|}", 3)]
    public void AParamBlockOverSeveralLinesGivesItsParametersAndTheLineItEndsOn(string lines, int endsOn)
    {
        var masked = CodeText.MaskAll(lines.Split('|'), Syntax.PowerShell);

        var function = Assert.Single(PowerShellNullOrigin.Dialect.Functions(masked));

        Assert.Equal("Find-Member", function.Name);
        Assert.Equal([("", "$Team"), ("string", "$Name")], function.Parameters);
        Assert.Equal(endsOn, function.ParametersEndOn);
    }

    /// <summary>Attributes with no param(...) after them, or a param(...) with code after its ) on that line, are not followed.</summary>
    [Theory]
    [InlineData("function Find-Member {|    [CmdletBinding()]|    return $null|}")]
    [InlineData("function Find-Member {|    param(|        $Team|    ) ; return $null|}")]
    public void AFunctionWhoseParametersCannotBeToldIsNotFollowed(string lines)
    {
        Assert.Empty(PowerShellNullOrigin.Dialect.Functions(CodeText.MaskAll(lines.Split('|'), Syntax.PowerShell)));
    }

    /// <summary>
    /// Where the copy puts what goes at a function's start: after the ) a param(...) over several lines ends on, after a {,
    /// and nowhere on a line whose brackets all close on it.
    /// </summary>
    [Theory]
    [InlineData("    )", 5)]
    [InlineData("        [string]$Name)", 22)]
    [InlineData("function Find-Member {", 22)]
    [InlineData("    param($Team)", 16)]
    [InlineData("    $count = (Get-Count)", null)]
    public void TheFirstStatementGoesAfterTheParametersOrTheBrace(string masked, int? after)
    {
        Assert.Equal(after, PowerShellNullOrigin.Dialect.FirstStatementGoesAfter(masked));
    }

    /// <summary>A function's last line is taken for what it gives back only when it is a variable alone, which writes its value out.</summary>
    [Theory]
    [InlineData("    $found", true)]
    [InlineData("    $null", true)]
    [InlineData("    Write-Host \"nobody\"", false)]
    [InlineData("    $found.Name", false)]
    [InlineData("    Get-Member", false)]
    public void OnlyAVariableAloneOnTheLastLineIsWhatAFunctionGivesBack(string masked, bool givesBack)
    {
        Assert.True(PowerShellNullOrigin.Dialect.GivesBackItsLastLine("function Find-Member {"));
        Assert.Equal(givesBack, PowerShellNullOrigin.Dialect.LastLineGivesBack(masked));
    }

    /// <summary>A here-string, and a &lt;# #&gt; comment, run on over the lines until they close.</summary>
    [Fact]
    public void HereStringsAndBlockCommentsRunOnOverLines()
    {
        Assert.Equal(["$text = @\"", "         ", "  ", "$x = 1"], CodeText.MaskAll(["$text = @\"", "a # b \"c\"", "\"@", "$x = 1"], Syntax.PowerShell));
        Assert.Equal(["    ", "     $x = 1"], CodeText.MaskAll(["<# a", "b #> $x = 1"], Syntax.PowerShell));
    }
}
