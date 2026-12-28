using FixFinder.Core;
using FixFinder.Core.Checking;
using FixFinder.Core.Execution;
using FixFinder.Core.Http;
using FixFinder.Core.Sources;
using Xunit.Abstractions;

namespace FixFinder.Tests;

/// <summary>
/// PowerShell scripts that call a method on $null, or take an item out of it, each checked the way the window checks a file:
/// PowerShell prints the error and carries on, and the finding for that line says which variable held $null, the line that
/// gave it $null and why - all of it printed by a copy of the script that a trap stops at its first error - and what to do.
/// Each row is what Axiom gave for the script on this computer when these were written. A computer without Windows
/// PowerShell passes them over.
/// </summary>
public class PowerShellRootCauseLiveTests(ITestOutputHelper output) : IDisposable
{
    private readonly TempFolder _temp = new();

    public void Dispose()
    {
        _temp.Dispose();
        GC.SuppressFinalize(this);
    }

    /// <summary>
    /// The file, the script, the line it printed the error on, the line the $null came from, the finding's title, what it
    /// found, why (split by |), what to do, and where the change starts and the lines it writes.
    /// </summary>
    public static IEnumerable<object[]> Programs =>
    [
        new object[] { "find_member.ps1", "function Find-Member($members, $wanted) {\n    foreach ($member in $members) {\n        if ($member.Name -eq $wanted) {\n            return $member\n        }\n    }\n}\n\n$team = @(\n    [pscustomobject]@{ Name = \"Ada\"; Age = 36 },\n    [pscustomobject]@{ Name = \"Alan\"; Age = 41 }\n)\n$found = Find-Member $team \"Grace\"\nWrite-Output $found.Name.ToUpper()\nWrite-Output \"done\"\n", 14, 13, "$found is $null on line 14 - it was made $null on line 13",
            "The program printed an error on line 14 and carried on: it calls ToUpper on the Name of `$found`, but `$found` is $null there. `$found` became $null on line 13: `$found = Find-Member $team \"Grace\"`. `Find-Member` gave back $null.",
            "A copy of the program, printing a line wherever the $null could come from and made to stop at its first error, stopped on line 14 with the same error.|`$found` was $null when line 14 ran.|Line 13 was the last line to set `$found` before line 14, and it set it to $null.",
            "Decide what `Find-Member` should give back. Or check `$found` is not $null before line 14 uses it.", 14, "if ($null -ne $found) {|    Write-Output $found.Name.ToUpper()|}" },
        new object[] { "never_set.ps1", "$best = $null\n$scores = @(40, 55)\nforeach ($score in $scores) {\n    if ($score -gt 90) {\n        $best = \"top\"\n    }\n}\nWrite-Output $best.ToUpper()\n", 8, 1, "$best is $null on line 8 - it was made $null on line 1",
            "The program printed an error on line 8 and carried on: it calls ToUpper on `$best`, but `$best` is $null there. `$best` was set to $null on line 1, `$best = $null`, and nothing changed it after that. Line 5, `$best = \"top\"`, never ran: the if on line 4, `if ($score -gt 90) {`, was checked twice and was never true.",
            "A copy of the program, printing a line wherever the $null could come from and made to stop at its first error, stopped on line 8 with the same error.|`$best` was $null when line 8 ran.|Line 1 was the last line to set `$best` before line 8, and it set it to $null.|Line 5 did not run at all.",
            "Give `$best` a value for when line 5 does not run, or check `$best` is not $null before line 8 uses it.", 8, "if ($null -ne $best) {|    Write-Output $best.ToUpper()|}" },
        new object[] { "hashtable.ps1", "$ages = @{ Ada = 36; Alan = 41 }\n$age = $ages[\"Grace\"]\nWrite-Output $age.ToString()\n", 3, 2, "$age is $null on line 3 - it was made $null on line 2",
            "The program printed an error on line 3 and carried on: it calls ToString on `$age`, but `$age` is $null there. `$age` became $null on line 2: `$age = $ages[\"Grace\"]`. `$ages` is a hashtable, and a hashtable gives back $null for a key it does not have.",
            "A copy of the program, printing a line wherever the $null could come from and made to stop at its first error, stopped on line 3 with the same error.|`$age` was $null when line 3 ran.|Line 2 was the last line to set `$age` before line 3, and it set it to $null.",
            "Decide what the program should do when the key is not there, and check `$age` is not $null before line 3 uses it.", 3, "if ($null -ne $age) {|    Write-Output $age.ToString()|}" },
        new object[] { "where_object.ps1", "$team = @(\n    [pscustomobject]@{ Name = \"Ada\" },\n    [pscustomobject]@{ Name = \"Alan\" }\n)\n$found = $team | Where-Object { $_.Name -eq \"Grace\" }\nWrite-Output $found.Name.ToUpper()\n", 6, 5, "$found is $null on line 6 - it was made $null on line 5",
            "The program printed an error on line 6 and carried on: it calls ToUpper on the Name of `$found`, but `$found` is $null there. `$found` became $null on line 5: `$found = $team | Where-Object { $_.Name -eq \"Grace\" }`. Where-Object gives back $null when no item passes its test.",
            "A copy of the program, printing a line wherever the $null could come from and made to stop at its first error, stopped on line 6 with the same error.|`$found` was $null when line 6 ran.|Line 5 was the last line to set `$found` before line 6, and it set it to $null.",
            "Decide what the program should do when no item passes the test, and check `$found` is not $null before line 6 uses it.", 6, "if ($null -ne $found) {|    Write-Output $found.Name.ToUpper()|}" },
        new object[] { "param_block.ps1", "function Find-Member {\n    param($members, $wanted)\n    if ($members.Count -eq 0) {\n        return $null\n    }\n    foreach ($member in $members) {\n        if ($member -eq $wanted) {\n            return $member\n        }\n    }\n    return \"nobody\"\n}\n\n$found = Find-Member @() \"Grace\"\nWrite-Output $found.ToUpper()\n", 15, 14, "$found is $null on line 15 - it was made $null on line 14",
            "The program printed an error on line 15 and carried on: it calls ToUpper on `$found`, but `$found` is $null there. `$found` became $null on line 14: `$found = Find-Member @() \"Grace\"`. `Find-Member` gave back $null on line 4: `return $null`. It was called with $members = [] and $wanted = \"Grace\". Line 8, `return $member`, never ran in that call. Line 11, `return \"nobody\"`, never ran in that call.",
            "A copy of the program, printing a line wherever the $null could come from and made to stop at its first error, stopped on line 15 with the same error.|`$found` was $null when line 15 ran.|Line 14 was the last line to set `$found` before line 15, and it set it to $null.|`Find-Member`, called from line 14, ended on line 4, and what it gave back was $null.|Line 8 did not run in that call.|Line 11 did not run in that call.",
            "Decide what `Find-Member` should give back on line 4, and whether its callers expect $null. Or check `$found` is not $null before line 15 uses it.", 15, "if ($null -ne $found) {|    Write-Output $found.ToUpper()|}" },
        new object[] { "null_array.ps1", "function Get-Marks($name) {\n    if ($name -eq \"Ada\") {\n        return @(70, 80)\n    }\n}\n$marks = Get-Marks \"Grace\"\nWrite-Output $marks[0]\n", 7, 6, "$marks is $null on line 7 - it was made $null on line 6",
            "The program printed an error on line 7 and carried on: it takes an item out of `$marks`, but `$marks` is $null there. `$marks` became $null on line 6: `$marks = Get-Marks \"Grace\"`. `Get-Marks` gave back $null.",
            "A copy of the program, printing a line wherever the $null could come from and made to stop at its first error, stopped on line 7 with the same error.|`$marks` was $null when line 7 ran.|Line 6 was the last line to set `$marks` before line 7, and it set it to $null.",
            "Decide what `Get-Marks` should give back. Or check `$marks` is not $null before line 7 uses it.", 7, "if ($null -ne $marks) {|    Write-Output $marks[0]|}" },
        new object[] { "header_parameters.ps1", "function Find-Member($members, $wanted) {\n    foreach ($member in $members) {\n        if ($member -eq $wanted) {\n            return $member\n        }\n    }\n    return $null\n}\n\n$found = Find-Member @(\"Ada\", \"Alan\") \"Grace\"\nWrite-Output $found.ToUpper()\n", 11, 10, "$found is $null on line 11 - it was made $null on line 10",
            "The program printed an error on line 11 and carried on: it calls ToUpper on `$found`, but `$found` is $null there. `$found` became $null on line 10: `$found = Find-Member @(\"Ada\", \"Alan\") \"Grace\"`. `Find-Member` gave back $null on line 7: `return $null`. It was called with $members = [\"Ada\",\"Alan\"] and $wanted = \"Grace\". Line 4, `return $member`, never ran in that call: the if on line 3, `if ($member -eq $wanted) {`, was checked twice and was never true.",
            "A copy of the program, printing a line wherever the $null could come from and made to stop at its first error, stopped on line 11 with the same error.|`$found` was $null when line 11 ran.|Line 10 was the last line to set `$found` before line 11, and it set it to $null.|`Find-Member`, called from line 10, ended on line 7, and what it gave back was $null.|Line 4 did not run in that call.",
            "Decide what `Find-Member` should give back on line 7, and whether its callers expect $null. Or check `$found` is not $null before line 11 uses it.", 11, "if ($null -ne $found) {|    Write-Output $found.ToUpper()|}" },
        new object[] { "written_last.ps1", "function Find-Member($team, $name) {\n    $found = $null\n    foreach ($candidate in $team) {\n        if ($candidate.Name -eq $name) {\n            $found = $candidate\n        }\n    }\n    $found\n}\n\n$team = @(@{ Name = \"Ada\" }, @{ Name = \"Alan\" })\n$member = Find-Member $team \"Grace\"\nWrite-Output $member.Name.ToUpper()\n", 13, 12, "$member is $null on line 13 - it was made $null on line 12",
            "The program printed an error on line 13 and carried on: it calls ToUpper on the Name of `$member`, but `$member` is $null there. `$member` became $null on line 12: `$member = Find-Member $team \"Grace\"`. `Find-Member` gave back $null on line 8: `$found`. It was called with $team = [{\"Name\":\"Ada\"},{\"Name\":\"Alan\"}] and $name = \"Grace\". `$found` was set to $null on line 2, `$found = $null`, and nothing changed it after that in that call. Line 5, `$found = $candidate`, never ran in that call: the if on line 4, `if ($candidate.Name -eq $name) {`, was checked twice and was never true.",
            "A copy of the program, printing a line wherever the $null could come from and made to stop at its first error, stopped on line 13 with the same error.|`$member` was $null when line 13 ran.|Line 12 was the last line to set `$member` before line 13, and it set it to $null.|`Find-Member`, called from line 12, ended on line 8, and what it gave back was $null.|Line 2 was the last line of `Find-Member` to set `$found` in that call, and it set it to $null.|Line 5 did not run in that call.",
            "Decide what `Find-Member` should give back on line 8, and whether its callers expect $null. Or check `$member` is not $null before line 13 uses it.", 13, "if ($null -ne $member) {|    Write-Output $member.Name.ToUpper()|}" },
        new object[] { "param_lines.ps1", "function Find-Member {\n    param(\n        $Team,\n        [string]$Name\n    )\n    $found = $null\n    foreach ($candidate in $Team) {\n        if ($candidate.Name -eq $Name) {\n            $found = $candidate\n        }\n    }\n    return $found\n}\n\n$team = @(@{ Name = \"Ada\" }, @{ Name = \"Alan\" })\n$member = Find-Member $team \"Grace\"\nWrite-Output $member.Name.ToUpper()\n", 17, 16, "$member is $null on line 17 - it was made $null on line 16",
            "The program printed an error on line 17 and carried on: it calls ToUpper on the Name of `$member`, but `$member` is $null there. `$member` became $null on line 16: `$member = Find-Member $team \"Grace\"`. `Find-Member` gave back $null on line 12: `return $found`. It was called with $Team = [{\"Name\":\"Ada\"},{\"Name\":\"Alan\"}] and $Name = \"Grace\". `$found` was set to $null on line 6, `$found = $null`, and nothing changed it after that in that call. Line 9, `$found = $candidate`, never ran in that call: the if on line 8, `if ($candidate.Name -eq $Name) {`, was checked twice and was never true.",
            "A copy of the program, printing a line wherever the $null could come from and made to stop at its first error, stopped on line 17 with the same error.|`$member` was $null when line 17 ran.|Line 16 was the last line to set `$member` before line 17, and it set it to $null.|`Find-Member`, called from line 16, ended on line 12, and what it gave back was $null.|Line 6 was the last line of `Find-Member` to set `$found` in that call, and it set it to $null.|Line 9 did not run in that call.",
            "Decide what `Find-Member` should give back on line 12, and whether its callers expect $null. Or check `$member` is not $null before line 17 uses it.", 17, "if ($null -ne $member) {|    Write-Output $member.Name.ToUpper()|}" },
        new object[] { "cmdlet_binding.ps1", "function Find-Member {\n    [CmdletBinding()]\n    param(\n        $Team,\n        [string]$Name\n    )\n    foreach ($candidate in $Team) {\n        if ($candidate.Name -eq $Name) {\n            return $candidate\n        }\n    }\n    return $null\n}\n\n$team = @(@{ Name = \"Ada\" }, @{ Name = \"Alan\" })\n$member = Find-Member -Team $team -Name \"Grace\"\nWrite-Output $member.Name.ToUpper()\n", 17, 16, "$member is $null on line 17 - it was made $null on line 16",
            "The program printed an error on line 17 and carried on: it calls ToUpper on the Name of `$member`, but `$member` is $null there. `$member` became $null on line 16: `$member = Find-Member -Team $team -Name \"Grace\"`. `Find-Member` gave back $null on line 12: `return $null`. It was called with $Team = [{\"Name\":\"Ada\"},{\"Name\":\"Alan\"}] and $Name = \"Grace\". Line 9, `return $candidate`, never ran in that call: the if on line 8, `if ($candidate.Name -eq $Name) {`, was checked twice and was never true.",
            "A copy of the program, printing a line wherever the $null could come from and made to stop at its first error, stopped on line 17 with the same error.|`$member` was $null when line 17 ran.|Line 16 was the last line to set `$member` before line 17, and it set it to $null.|`Find-Member`, called from line 16, ended on line 12, and what it gave back was $null.|Line 9 did not run in that call.",
            "Decide what `Find-Member` should give back on line 12, and whether its callers expect $null. Or check `$member` is not $null before line 17 uses it.", 17, "if ($null -ne $member) {|    Write-Output $member.Name.ToUpper()|}" },
        new object[] { "host_last.ps1", "function Find-Member($team, $name) {\n    foreach ($candidate in $team) {\n        if ($candidate.Name -eq $name) {\n            return $candidate\n        }\n    }\n    Write-Host \"nobody called $name\"\n}\n\n$team = @(@{ Name = \"Ada\" }, @{ Name = \"Alan\" })\n$member = Find-Member $team \"Grace\"\nWrite-Output $member.Name.ToUpper()\n", 12, 11, "$member is $null on line 12 - it was made $null on line 11",
            "The program printed an error on line 12 and carried on: it calls ToUpper on the Name of `$member`, but `$member` is $null there. `$member` became $null on line 11: `$member = Find-Member $team \"Grace\"`. `Find-Member` gave back $null.",
            "A copy of the program, printing a line wherever the $null could come from and made to stop at its first error, stopped on line 12 with the same error.|`$member` was $null when line 12 ran.|Line 11 was the last line to set `$member` before line 12, and it set it to $null.",
            "Decide what `Find-Member` should give back. Or check `$member` is not $null before line 12 uses it.", 12, "if ($null -ne $member) {|    Write-Output $member.Name.ToUpper()|}" },
    ];

    [Theory]
    [MemberData(nameof(Programs))]
    public async Task TheNullIsFollowedBackToWhereItCameFrom(
        string fileName, string code, int crashLine, int introducedLine, string title, string found, string evidence, string whatToDo,
        int fixStart, string fixLines)
    {
        if (await CheckAsync(fileName, code) is not { } report) return;

        var stopped = report.Findings.SingleOrDefault(finding => finding.RootCause is not null);
        Assert.True(stopped is not null, $"no root cause among {string.Join(", ", report.Findings.Select(finding => finding.RuleId))}");

        var cause = stopped!.RootCause!;
        Assert.Equal(crashLine, stopped.Line);
        Assert.Equal(crashLine, cause.CrashLine);
        Assert.Equal(introducedLine, cause.IntroducedLine);
        Assert.Equal(title, stopped.Title);
        Assert.Equal(found, stopped.Found);
        Assert.Equal(evidence.Split('|'), cause.Evidence);
        Assert.Equal(whatToDo, cause.WhatToDo);
        Assert.True(stopped.CarriedOn);

        Assert.NotNull(stopped.Fix);
        Assert.Equal("powershell-null-guard", stopped.Fix!.RuleId);
        Assert.Equal(fixStart, stopped.Fix.StartLine);
        Assert.Equal(fixLines.Split('|'), stopped.Fix.NewLines);
        Assert.True(stopped.Verified.IsVerified, stopped.Verified.Summary);

        Assert.Equal(code, File.ReadAllText(Path.Combine(_temp.Path, fileName)));
    }

    /// <summary>
    /// PowerShell takes $Found for $found, which the copy's prints, written for one, would not follow - so a script that writes
    /// the variable both ways is not followed back, and its finding says what reading the script shows, which takes them for one.
    /// </summary>
    [Fact]
    public async Task AVariableWrittenTwoWaysIsNotFollowed()
    {
        if (await CheckAsync("two_ways.ps1", "$Found = $null\nWrite-Output $found.ToUpper()\n") is not { } report) return;

        var printed = Assert.Single(report.Findings, finding => finding.Error?.ErrorCode == "InvokeMethodOnNull");
        Assert.Null(printed.RootCause);
        Assert.Equal("Calling a method on something that is $null", printed.Title);
        Assert.StartsWith("`$found` is $null here", printed.Found, StringComparison.Ordinal);
    }

    /// <summary>
    /// A function gives back all it writes out, so one that wrote the index ArrayList.Add gives back before its last line,
    /// $found, gave back a list, not $null - and nothing is said of where a $null came from.
    /// </summary>
    [Fact]
    public async Task AFunctionThatWroteOutMoreThanItsLastLineIsNotSaidToHaveGivenBackNull()
    {
        if (await CheckAsync("wrote_earlier.ps1", "function Find-Member($team, $name) {\n    $found = $null\n    $seen = New-Object System.Collections.ArrayList\n    foreach ($candidate in $team) {\n        $seen.Add($candidate.Name)\n        if ($candidate.Name -eq $name) {\n            $found = $candidate\n        }\n    }\n    $found\n}\n\n$team = @(@{ Name = \"Ada\" }, @{ Name = \"Alan\" })\n$member = Find-Member $team \"Grace\"\nWrite-Output $member.Name.ToUpper()\n") is not { } report) return;

        var printed = Assert.Single(report.Findings, finding => finding.RuleId == "InvokeMethodOnNull");
        Assert.Null(printed.RootCause);
        Assert.StartsWith("It printed an error and carried on: ", printed.Title, StringComparison.Ordinal);
    }

    private async Task<CheckReport?> CheckAsync(string fileName, string code)
    {
        var program = Path.Combine(_temp.Path, fileName);
        File.WriteAllText(program, code);

        var launch = TargetFactory.FromFile(program, LiveAllowance.For(program, TimeSpan.FromMinutes(2)));
        if (!launch.Ok)
        {
            output.WriteLine($"Not run on this computer: {launch.Problem}");
            return null;
        }

        using var http = new FixFinderHttpClient();
        var report = await new ProgramChecker(http, new FixSourceRegistry()).CheckAsync(launch);
        foreach (var each in report.Findings)
            output.WriteLine($"[{each.RuleId}] {each.Line}: {each.Title} :: {each.Found} :: {each.Fix?.StartLine} {string.Join("|", each.Fix?.NewLines ?? [])}");

        return report;
    }
}
