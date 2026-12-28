using FixFinder.Core.Analysis.Checks;
using FixFinder.Core.Analysis.Frontends;
using FixFinder.Core.Analysis.Ir;
using Xunit.Abstractions;

namespace FixFinder.Tests;

/// <summary>
/// PowerShell scripts read by PowerShell's own parser and followed value by value: pairs that differ in one thing, the wrong one
/// drawing exactly what it should and the right one nothing. What each does was seen in Windows PowerShell 5.1, which reads,
/// carries on and rounds where other languages stop; a computer without it passes these over.
/// </summary>
public class PowerShellAnalysisTests(ITestOutputHelper output) : IDisposable
{
    private readonly TempFolder _temp = new();

    public void Dispose()
    {
        _temp.Dispose();
        GC.SuppressFinalize(this);
    }

    /// <summary>What the script is about, its code, and what is found in it: each check, without "analysis-", and its line.</summary>
    public static TheoryData<string, string, string> Scripts => new()
    {
        // $null: its properties are $null and its Count is 0, but it has no methods to call and none of its properties can be set.
        { "a method called on $null", "$name = $null\n$name.ToUpper()", "null-used@2" },
        { "a property of $null set", "$user = $null\n$user.Name = 'Ann'", "null-used@2" },
        { "an item of $null", "$marks = $null\n$marks[0]", "null-used@2" },
        { "a property of $null read", "$user = $null\n$user.Name\n$user.Count", "" },
        { "a method called after an if that may give nothing", """
            function Show-Name($wanted) {
                $found = $null
                if ($wanted) { $found = Get-Item $wanted }
                $found.Name.ToUpper()
            }
            """, "null-used@4" },
        { "a method called where the test has looked", """
            function Show-Name($wanted) {
                $found = $null
                if ($wanted) { $found = Get-Item $wanted }
                if ($null -ne $found) { $found.Name.ToUpper() }
            }
            """, "" },
        { "a stop before the method when nothing was found", """
            function Show-Name($wanted) {
                $found = $null
                if ($wanted) { $found = Get-Item $wanted }
                if (-not $found) { Write-Error 'nothing found' -ErrorAction Stop }
                $found.Name.ToUpper()
            }
            """, "" },

        // An error stops its own line and not the script, so what comes after it can still find $null.
        { "a test after the line that would have failed", """
            function Show-Thing($thing) {
                $thing.ToUpper()
                if ($null -eq $thing) { 'nothing was given' }
            }
            """, "" },
        { "a division whose error leaves the variable as it was", """
            function Get-Share([int]$people) {
                $share = 0
                $share = 10 / $people
                if ($share -eq 0) { 'nobody to share with' }
            }
            """, "" },

        // An array keeps its size; a place past its end reads as $null and cannot be written.
        { "an item added to an array", "$marks = 70, 80\n$marks.Add(90)", "fixed-size-array@2" },
        { "an item added to a list", "$marks = [System.Collections.ArrayList]@(70, 80)\n[void]$marks.Add(90)", "" },
        { "an array added to with +=", "$marks = 70, 80\n$marks += 90\n$marks[2]", "" },
        { "a place past an array's end written", "$marks = 70, 80\n$marks[2] = 90", "index-out-of-range@2" },
        { "a place past an array's end read", "$marks = 70, 80\n$marks[2]\n$marks[-1]", "" },
        { "the last item written from the end", "$marks = 70, 80\n$marks[-2] = 75", "" },
        { "an empty list written to by place", "$names = New-Object 'System.Collections.Generic.List[string]'\n$names[0] = 'Ann'", "index-out-of-range@2" },
        { "an empty queue taken from", "$waiting = New-Object System.Collections.Queue\n$waiting.Dequeue()", "empty-collection@2" },
        { "a queue taken from after something joined it", "$waiting = New-Object System.Collections.Queue\n$waiting.Enqueue('Ann')\n$waiting.Dequeue()", "" },
        { "a stack taken from once too often", "$pile = New-Object System.Collections.Stack\n$pile.Push(1)\n[void]$pile.Pop()\n[void]$pile.Pop()", "empty-collection@4" },

        // A whole number over 0 fails and a real one gives Infinity.
        { "a whole number over a count of 0", "$count = 0\n10 / $count", "division-by-zero@2" },
        { "a real number over a count of 0", "$count = 0\n10.5 / $count", "" },
        { "the mean of no marks", """
            function Get-Mean($marks) {
                $sum = 0
                foreach ($mark in $marks) { $sum += $mark }
                $sum / $marks.Count
            }
            """, "division-by-zero@4" },
        { "the mean of marks tested first", """
            function Get-Mean($marks) {
                if ($marks.Count -eq 0) { return 0 }
                $sum = 0
                foreach ($mark in $marks) { $sum += $mark }
                $sum / $marks.Count
            }
            """, "" },
        { "the mean of marks tested by whether there are any", """
            function Get-Mean($marks) {
                if (-not $marks) { return 0 }
                $sum = 0
                foreach ($mark in $marks) { $sum += $mark }
                $sum / $marks.Count
            }
            """, "" },
        { "a count kept by a loop of the pipeline", "$total = 0\n1, 2, 3 | ForEach-Object { $total += $_ }\n6 / $total", "" },
        { "a count that a loop over the same modules divides by", """
            function Show-Share {
                $modules = Get-Module -ListAvailable
                $howMany = @($modules).Count
                foreach ($module in $modules) { 100 / $howMany }
            }
            """, "" },

        // Changing a hashtable while foreach goes through it, even giving a key it has a new value, stops the loop.
        { "a key given a new value while foreach goes through the keys", """
            $prices = @{ tea = 1; cake = 2 }
            foreach ($item in $prices.Keys) { $prices[$item] = $prices[$item] * 2 }
            """, "changed-while-looping@2" },
        { "the keys copied first", """
            $prices = @{ tea = 1; cake = 2 }
            foreach ($item in @($prices.Keys)) { $prices[$item] = $prices[$item] * 2 }
            """, "" },
        { "a list shortened while foreach goes through it", """
            $jobs = [System.Collections.ArrayList]@('a', 'b')
            foreach ($job in $jobs) { $jobs.Remove($job) }
            """, "changed-while-looping@2" },
        { "a list shortened, and the loop left at once", """
            $jobs = [System.Collections.ArrayList]@('a', 'b')
            foreach ($job in $jobs) { if ($job -eq 'b') { $jobs.Remove($job); break } }
            """, "" },

        // What a function's own words refuse.
        { "a number outside the range a parameter allows", "function Set-Level([ValidateRange(1, 5)][int]$Level = 1) { $Level }\nSet-Level 9", "contract-broken@2" },
        { "a number inside it", "function Set-Level([ValidateRange(1, 5)][int]$Level = 1) { $Level }\nSet-Level 5", "" },
        { "a parameter left out, which is not checked", "function Set-Level([ValidateRange(1, 5)][int]$Level) { if ($Level -eq 0) { 'as it was' } }\nSet-Level", "" },
        { "nothing for a parameter that has to be given something", "function Set-Names([Parameter(Mandatory)][string[]]$Names) { $Names }\nSet-Names @()", "contract-broken@2" },
        { "a parameter of the other way to call it", """
            function Find-Thing {
                [CmdletBinding(DefaultParameterSetName = 'ByName')]
                param([Parameter(Mandatory, ParameterSetName = 'ByName')][string]$Name, [Parameter(Mandatory, ParameterSetName = 'ById')][int]$Id)
                if ($PSCmdlet.ParameterSetName -eq 'ById') { $Id } else { $Name }
            }
            Find-Thing -Id 3
            """, "" },
        { "what a function throws at", "function Set-Names([string[]]$Names) { if ($Names.Count -eq 0) { throw 'no names' }; $Names }\nSet-Names @()", "contract-broken@2" },

        // Text and numbers: '' is 0 and '1,000' is 1000, and a word is no number.
        { "a word made a number", "$number = [int]'twelve'\n$number", "not-a-number@1" },
        { "texts PowerShell reads as numbers", "[int]'1,000'\n[int]''\n[int]' 12 '\n[int]'0x1F'\n[double]'NaN'", "" },

        // Loops.
        { "a loop that never ends", "$tries = 5\nwhile ($tries -gt 0) { Write-Host $tries }", "loop-never-ends@2" },
        { "a loop that counts down", "$tries = 5\nwhile ($tries -gt 0) { Write-Host $tries; $tries-- }", "" },
        { "a middle that rounds up onto the end of the search", """
            function Find-Middle($low, $high) {
                while ($low -lt $high) {
                    $middle = [int](($low + $high) / 2)
                    if ($middle -gt 5) { $high = $middle } else { $low = $middle }
                }
                $low
            }
            """, "loop-can-get-stuck@2" },
        { "an inner loop that counts with the outer one's variable", """
            function Get-Pairs($count) {
                $pairs = 0
                for ($i = 0; $i -lt $count; $i++) {
                    for ($i = 0; $i -lt $count; $i++) { $pairs++ }
                }
                $pairs
            }
            """, "inner-loop-shares-counter@4" },

        // Values worked out and lost.
        { "a value replaced before anything reads it", """
            function Get-Area($width, $height) {
                $area = $width * $height
                $area = $width * $width
                $area
            }
            """, "overwritten-before-read@2" },
        { "a value read under the same name in other letters", """
            function Get-Area($width, $height) {
                $Area = $width * $height
                $AREA = $area + 1
                $area
            }
            """, "" },
        { "a value nothing reads", """
            function Get-Reduced($price) {
                $reduced = $price * 0.9
                $price
            }
            """, "value-never-read@2" },
        { "a call kept in a variable so that nothing is printed", """
            function Remove-Name($names, $name) {
                $removed = $names.Remove($name)
                $names
            }
            """, "" },
        { "a name for a property read through $row.$column", """
            function Get-Cell($row, $wide) {
                $column = 'Name'
                if ($wide) { $column = 'Full' + $wide }
                $row.$column
            }
            """, "" },
        { "a starting value with its type written before it", """
            function Get-Label($known) {
                [string]$label = $null
                $label = if ($known) { 'known' } else { 'new' }
                $label
            }
            """, "" },
        { "what a block handed to another command sets", "properties { $folder = Join-Path 'a' 'b' }", "" },
        { "a parameter given another value first", """
            function Get-TotalPrice($price, $quantity) {
                $quantity = 1
                $price * $quantity
            }
            """, "parameter-ignored@2" },
        { "a parameter given a value the caller never sees", "function Reset-Count($clicks) { $clicks = 0 }\n$clicks = 4\nReset-Count $clicks\n$clicks", "parameter-change-lost@1" },
        { "a variable of the script's changed by a function", "$script:clicks = 4\nfunction Reset-Count { $script:clicks = 0 }\nReset-Count\nif ($script:clicks -eq 4) { 'as it was' }", "" },

        // Text someone typed, run as PowerShell.
        { "typed text run as code", "$typed = Read-Host 'name'\nInvoke-Expression \"Get-Item $typed\"", "code-injection@2" },
        { "typed text piped to the command that runs it", "$typed = Read-Host 'name'\n$typed | iex", "code-injection@2" },
        { "typed text run by a function", "function Start-Line([string]$line) { iex $line }\nStart-Line (Read-Host 'command')", "code-injection@2" },
        { "a typed number and a text of the script's own", "$number = [int](Read-Host 'number')\nInvoke-Expression \"Get-Item $number\"\n$own = 'Get-Date'\niex $own", "" },

        // Files, functions and classes.
        { "a reader used after it is closed", """
            function Read-First($path) {
                $reader = New-Object System.IO.StreamReader $path
                $reader.Close()
                $reader.ReadLine()
            }
            """, "used-after-close@4" },
        { "a function that never stops calling itself", "function Start-Countdown($n) {\n    Write-Host $n\n    Start-Countdown ($n - 1)\n}", "recursion-never-ends@3" },
        { "one that stops at 0", "function Start-Countdown($n) {\n    if ($n -le 0) { return }\n    Write-Host $n\n    Start-Countdown ($n - 1)\n}", "" },
        { "a yes-or-no function that only says yes", """
            function Test-Prime($n) {
                for ($k = 2; $k -lt $n; $k++) { if ($n % $k -eq 0) { return $true } }
                return $true
            }
            """, "same-answer-always@1" },
        { "an account changed and then refused", """
            class Account {
                [int]$Balance
                [void] Withdraw([int]$amount) {
                    $this.Balance -= $amount
                    if ($this.Balance -lt 0) { throw 'not enough money' }
                }
            }
            """, "changed-before-refusing@5" },
        { "a grade no mark reaches", """
            function Get-Grade([int]$mark) {
                if ($mark -ge 40) { return 'pass' }
                if ($mark -ge 70) { return 'first' }
                'fail'
            }
            """, "never-true@3" },
    };

    [Theory]
    [MemberData(nameof(Scripts))]
    public async Task ARightScriptDrawsNothingAndAWrongOneWhatItShould(string about, string code, string expected)
    {
        output.WriteLine(about);
        if (await ReadAsync("script.ps1", code) is not { } program) return;

        var findings = AbstractChecks.Run(program, new SourceText());
        foreach (var finding in findings) output.WriteLine($"{finding.Span.Line} {finding.CheckId} {finding.Confidence}: {finding.Message}");

        Assert.Empty(program.Problems);
        Assert.Equal(expected, string.Join(" ", findings.OrderBy(finding => finding.Span.Line).Select(finding => $"{finding.CheckId["analysis-".Length..]}@{finding.Span.Line}")));
    }

    /// <summary>The code, and what is said of it: in the script's own words, with PowerShell's operators and the error PowerShell prints.</summary>
    public static TheoryData<string, string> Messages => new()
    {
        { "$name = $null\n$name.ToUpper()", "`$name` is $null here, so calling `.ToUpper()` fails with the error \"You cannot call a method on a null-valued expression.\"" },
        { "$marks = 70, 80\n$marks.Add(90)", "`$marks` is an array here, and an array's size never changes, so `$marks.Add(90)` fails with the error \"Collection was of a fixed size.\"" },
        { "$marks = 70, 80\n$marks[2] = 90", "`$marks` has 2 items here, so setting `$marks[2]` fails with the error \"Index was outside the bounds of the array.\"" },
        { "$number = [int]'twelve'\n$number", "\"twelve\" is not a number, so `[int]'twelve'` fails with the error \"Cannot convert value \"twelve\" to type \"System.Int32\".\"" },
        { "function Set-Names([string[]]$Names) { if ($Names.Count -eq 0) { throw 'no names' }; $Names }\nSet-Names @()",
            "`Set-Names @()` gives `Set-Names` what it refuses: when `$Names.Count -eq 0` it throws an error (line 1)" },
        { "function Find-Mark($marks, $wanted) {\n    $found = $false\n    foreach ($mark in $marks) { if ($mark -eq $wanted) { Write-Host 'seen' } }\n    if ($found) { 'present' }\n}",
            "`$found` is set to $false on line 2 and nothing changes it - the loop on line 3 never sets it - so the test of `$found` on line 4 is never true" },
    };

    [Theory]
    [MemberData(nameof(Messages))]
    public async Task WhatIsSaidIsInPowerShellsOwnWords(string code, string said)
    {
        if (await ReadAsync("script.ps1", code) is not { } program) return;

        Assert.Equal(said, Assert.Single(AbstractChecks.Run(program, new SourceText())).Message);
    }

    /// <summary>A module's functions and the script that calls them are one program: what one refuses is known where the other calls it.</summary>
    [Fact]
    public async Task ACallIsReadWithTheFunctionInAnotherFile()
    {
        if (PowerShellFrontend.FindPowerShell() is not { } powerShell) return;

        var module = await WrittenAsync("Levels.psm1", "function Set-Level([Parameter(Mandatory)][ValidateRange(1, 5)][int]$Level) { $Level }");
        var script = await WrittenAsync("main.ps1", "Import-Module .\\Levels.psm1\nSet-Level 9");

        var broken = Assert.Single(AbstractChecks.Run(await PowerShellFrontend.ReadAsync([script, module], powerShell), new SourceText()));

        Assert.Equal(("analysis-contract-broken", "main.ps1", 2), (broken.CheckId, Path.GetFileName(broken.Span.File), broken.Span.Line));
    }

    private async Task<string> WrittenAsync(string name, string code)
    {
        var path = Path.Combine(_temp.Path, name);
        await File.WriteAllTextAsync(path, code.ReplaceLineEndings("\n") + "\n");
        return path;
    }

    private async Task<IrProgram?> ReadAsync(string name, string code) =>
        PowerShellFrontend.FindPowerShell() is { } powerShell ? await PowerShellFrontend.ReadAsync([await WrittenAsync(name, code)], powerShell) : null;
}
