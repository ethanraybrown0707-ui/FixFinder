using FixFinder.Core;
using FixFinder.Core.Checking;
using FixFinder.Core.Execution;
using FixFinder.Core.Http;
using FixFinder.Core.Reporting;
using FixFinder.Core.Sources;
using Xunit.Abstractions;

namespace FixFinder.Tests;

/// <summary>
/// F# scripts that stop on None - Option.get given it, or .Value read from it - each checked the way the window checks a
/// file: the finding for where it stopped says which name held None, the let that gave it None and why - a library call that
/// found nothing, or the line of one of the script's own functions that gave None back - all of it printed by a copy of the
/// script, and what to do. Each row is what Axiom gave for the script on this computer when these were written, with the
/// .NET 10.0.400 SDK's dotnet fsi. A computer without dotnet passes them over.
/// </summary>
public class FSharpRootCauseLiveTests(ITestOutputHelper output) : IDisposable
{
    private readonly TempFolder _temp = new();

    public void Dispose()
    {
        _temp.Dispose();
        GC.SuppressFinalize(this);
    }

    /// <summary>
    /// The file, the script, the line it stopped on, the line the None came from, the finding's title, what it found, why (a
    /// line each), what to do, and the way the None went (a step each: depth, function, line, what happened).
    /// </summary>
    public static IEnumerable<object[]> Scripts =>
    [
        new object[] { "option_get.fsx", "let findMember (members: (int * string) list) id =\n    match List.tryFind (fun (key, _) -> key = id) members with\n    | Some (_, name) -> Some name\n    | None -> None\n\nlet members = [ (1, \"Ada\"); (2, \"Grace\") ]\nlet found = findMember members 3\nlet name = Option.get found\nprintfn \"%s\" name\n", 8, 7, "found is None on line 8 - it was made None on line 7",
            "The program stopped on line 8: it calls Option.get on `found`, but `found` is None there. `found` was given None on line 7: `let found = findMember members 3`. `findMember` gave back None on line 4: `| None -> None`. It was called with members = [(1, \"Ada\"); (2, \"Grace\")] and id = 3.",
            "A copy of the program, printing a line wherever the None could come from, stopped on line 8 with the same ArgumentException.\n`found` was None when line 8 ran.\nLine 7 gave `found` its value - an F# name keeps the value its let gives it - and it gave it None.\n`findMember`, called on line 7, gave back None from line 4.",
            "Decide what `findMember` should give back on line 4, and whether its callers expect None. Or handle None in `found` - a match with a case for Some and one for None, or Option.defaultValue - before line 8 uses it.",
            "0 <module> 7 calls `findMember`\n1 findMember 4 gives back None\n0 <module> 7 gives `found` None\n0 <module> 8 stops: it calls Option.get on `found`" },
        new object[] { "in_function.fsx", "let firstLong (words: string list) =\n    List.tryFind (fun (word: string) -> word.Length > 10) words\n\nlet describe words =\n    let longest = firstLong words\n    let shown = longest.Value.ToUpper()\n    printfn \"%s\" shown\n\ndescribe [ \"cat\"; \"horse\" ]\n", 6, 5, "longest is None on line 6 - it was made None on line 5",
            "The program stopped on line 6: it reads .Value from `longest`, but `longest` is None there. `longest` was given None on line 5: `let longest = firstLong words`. `firstLong` gave back None on line 2: `List.tryFind (fun (word: string) -> word.Length > 10) words`. List.tryFind gives back None when no item passes its test. It was called with words = [\"cat\"; \"horse\"].",
            "A copy of the program, printing a line wherever the None could come from, stopped on line 6 with the same NullReferenceException.\n`longest` was None when line 6 ran.\nLine 5 gave `longest` its value - an F# name keeps the value its let gives it - and it gave it None.\n`firstLong`, called on line 5, gave back None from line 2.",
            "Decide what `firstLong` should give back on line 2, and whether its callers expect None. Or handle None in `longest` - a match with a case for Some and one for None, or Option.defaultValue - before line 6 uses it.",
            "0 describe 5 calls `firstLong`\n1 firstLong 2 gives back None\n0 describe 5 gives `longest` None\n0 describe 6 stops: it reads .Value from `longest`" },
        new object[] { "parameter.fsx", "let shout (name: string option) =\n    printfn \"%s!\" (name.Value.ToUpper())\n\nlet names = Map.ofList [ (\"ada\", \"Ada\") ]\nlet chosen = Map.tryFind \"grace\" names\nshout chosen\n", 2, 6, "name is None on line 2 - it was made None on line 6",
            "The program stopped on line 2: it reads .Value from `name`, but `name` is None there. `name` is a parameter of `shout`, and the call on line 6, `shout chosen`, gave it None.",
            "A copy of the program, printing a line wherever the None could come from, stopped on line 2 with the same NullReferenceException.\n`name` was None when `shout` began, called from line 6, and no line of `shout` gives it a value.",
            "Make the call on line 6 give `shout` Some value for `name`, or handle None in `name` - a match with a case for Some and one for None, or Option.defaultValue - before line 2 uses it.",
            "0 <module> 6 calls `shout`, giving `name` None\n1 shout 2 stops: it reads .Value from `name`" },
        new object[] { "called.fsx", "let largest (marks: int list) =\n    if List.isEmpty marks then None\n    else Some (List.max marks)\n\nprintfn \"%d\" (Option.get (largest []))\n", 5, 2, "largest is None on line 5 - it was made None on line 2",
            "The program stopped on line 5: it calls Option.get on what `largest` gave back, but `largest` gave back None. `largest` gave back None on line 2: `if List.isEmpty marks then None`. It was called with marks = [].",
            "A copy of the program, printing a line wherever the None could come from, stopped on line 5 with the same ArgumentException.\n`largest`, called on line 5, gave back None from line 2.",
            "Decide what `largest` should give back on line 2, and whether its callers expect None. Or keep what it gives back under a name, and handle None in it - a match with a case for Some and one for None, or Option.defaultValue - before line 5 uses it.",
            "0 <module> 5 calls `largest`\n1 largest 2 gives back None\n0 <module> 5 stops: it calls Option.get on what `largest` gave back" },
        new object[] { "recursive.fsx", "let rec findIn (key: string) (pairs: (string * int) list) =\n    match pairs with\n    | [] -> None\n    | (name, age) :: rest when name = key -> Some age\n    | _ :: rest -> findIn key rest\n\nlet ages = [ (\"Ada\", 36); (\"Grace\", 45) ]\nlet age = findIn \"Alan\" ages\nprintfn \"%d\" (age |> Option.get)\n", 9, 8, "age is None on line 9 - it was made None on line 8",
            "The program stopped on line 9: it calls Option.get on `age`, but `age` is None there. `age` was given None on line 8: `let age = findIn \"Alan\" ages`. `findIn` gave back None on line 3: `| [] -> None`. Its calls of itself gave that None back as it was, on line 5. It was called with key = \"Alan\" and pairs = [].",
            "A copy of the program, printing a line wherever the None could come from, stopped on line 9 with the same ArgumentException.\n`age` was None when line 9 ran.\nLine 8 gave `age` its value - an F# name keeps the value its let gives it - and it gave it None.\n`findIn`, called on line 8, gave back None from line 3.",
            "Decide what `findIn` should give back on line 3, and whether its callers expect None. Or handle None in `age` - a match with a case for Some and one for None, or Option.defaultValue - before line 9 uses it.",
            "0 <module> 8 calls `findIn`\n1 findIn 3 gives back None\n0 <module> 8 gives `age` None\n0 <module> 9 stops: it calls Option.get on `age`" },
        new object[] { "mutable.fsx", "let marks = [ 40; 55 ]\nlet mutable best = Some 0\nfor mark in marks do\n    if mark > 90 then best <- Some mark\nbest <- List.tryFind (fun mark -> mark > 90) marks\nprintfn \"%d\" best.Value\n", 6, 5, "best is None on line 6 - it was made None on line 5",
            "The program stopped on line 6: it reads .Value from `best`, but `best` is None there. `best` was given None on line 5: `best <- List.tryFind (fun mark -> mark > 90) marks`. List.tryFind gives back None when no item passes its test.",
            "A copy of the program, printing a line wherever the None could come from, stopped on line 6 with the same NullReferenceException.\n`best` was None when line 6 ran.\nLine 5 was the last line to give `best` a value before line 6, and it gave it None.",
            "Decide what the program should do when no item passes the test, and handle None in `best` - a match with a case for Some and one for None, or Option.defaultValue - before line 6 uses it.",
            "0 <module> 5 gives `best` None\n0 <module> 6 stops: it reads .Value from `best`" },
        new object[] { "inline_never.fsx", "let marks = [ 40; 95 ]\nlet mutable best = None\nbest <- List.tryFind (fun mark -> mark > 99) marks\nfor mark in marks do\n    if mark > 200 then best <- Some mark\nprintfn \"%d\" best.Value\n", 6, 3, "best is None on line 6 - it was made None on line 3",
            "The program stopped on line 6: it reads .Value from `best`, but `best` is None there. `best` was given None on line 3: `best <- List.tryFind (fun mark -> mark > 99) marks`. List.tryFind gives back None when no item passes its test.",
            "A copy of the program, printing a line wherever the None could come from, stopped on line 6 with the same NullReferenceException.\n`best` was None when line 6 ran.\nLine 3 was the last line to give `best` a value before line 6, and it gave it None.",
            "Decide what the program should do when no item passes the test, and handle None in `best` - a match with a case for Some and one for None, or Option.defaultValue - before line 6 uses it.",
            "0 <module> 3 gives `best` None\n0 <module> 6 stops: it reads .Value from `best`" },
        new object[] { "inline_ran.fsx", "let marks = [ 40; 95 ]\nlet mutable best = Some 0\nfor mark in marks do\n    if mark > 90 then best <- None\nprintfn \"%d\" best.Value\n", 5, 4, "best is None on line 5 - it was made None on line 4",
            "The program stopped on line 5: it reads .Value from `best`, but `best` is None there. `best` was given None on line 4, `if mark > 90 then best <- None`, and nothing changed it after that.",
            "A copy of the program, printing a line wherever the None could come from, stopped on line 5 with the same NullReferenceException.\n`best` was None when line 5 ran.\nLine 4 was the last line to give `best` a value before line 5, and it gave it None.",
            "Give `best` Some value on line 4, or handle None in `best` - a match with a case for Some and one for None, or Option.defaultValue - before line 5 uses it.",
            "0 <module> 4 gives `best` None\n0 <module> 5 stops: it reads .Value from `best`" },
        new object[] { "literal.fsx", "let describe (age: int) =\n    let group = None\n    if age > 60 then printfn \"senior\"\n    printfn \"%s\" (Option.get group)\n\ndescribe 30\n", 4, 2, "group is None on line 4 - it was made None on line 2",
            "The program stopped on line 4: it calls Option.get on `group`, but `group` is None there. `group` was given None on line 2, `let group = None`, and nothing changed it after that.",
            "A copy of the program, printing a line wherever the None could come from, stopped on line 4 with the same ArgumentException.\n`group` was None when line 4 ran.\nLine 2 gave `group` its value - an F# name keeps the value its let gives it - and it gave it None.",
            "Give `group` Some value on line 2, or handle None in `group` - a match with a case for Some and one for None, or Option.defaultValue - before line 4 uses it.",
            "0 describe 2 gives `group` None\n0 describe 4 stops: it calls Option.get on `group`" },
        new object[] { "multiline_arm.fsx", "let lookup (key: string) =\n    match key with\n    | \"ada\" ->\n        Some 36\n    | _ -> None\n\nlet age = lookup \"grace\"\nprintfn \"%d\" (Option.get age)\n", 8, 7, "age is None on line 8 - it was made None on line 7",
            "The program stopped on line 8: it calls Option.get on `age`, but `age` is None there. `age` was given None on line 7: `let age = lookup \"grace\"`.",
            "A copy of the program, printing a line wherever the None could come from, stopped on line 8 with the same ArgumentException.\n`age` was None when line 8 ran.\nLine 7 gave `age` its value - an F# name keeps the value its let gives it - and it gave it None.",
            "Decide what the program should do when `age` is None, and handle None in `age` - a match with a case for Some and one for None, or Option.defaultValue - before line 8 uses it.",
            "0 <module> 7 gives `age` None\n0 <module> 8 stops: it calls Option.get on `age`" },
        new object[] { "dot_value.fsx", "let ages = Map.ofList [ (\"Ada\", 36); (\"Grace\", 45) ]\nlet age = Map.tryFind \"Alan\" ages\nprintfn \"%d\" (age.Value + 1)\n", 3, 2, "age is None on line 3 - it was made None on line 2",
            "The program stopped on line 3: it reads .Value from `age`, but `age` is None there. `age` was given None on line 2: `let age = Map.tryFind \"Alan\" ages`. Map.tryFind gives back None for a key the map does not have.",
            "A copy of the program, printing a line wherever the None could come from, stopped on line 3 with the same NullReferenceException.\n`age` was None when line 3 ran.\nLine 2 gave `age` its value - an F# name keeps the value its let gives it - and it gave it None.",
            "Decide what the program should do for a key the map does not have, and handle None in `age` - a match with a case for Some and one for None, or Option.defaultValue - before line 3 uses it.",
            "0 <module> 2 gives `age` None\n0 <module> 3 stops: it reads .Value from `age`" },
    ];

    [Theory]
    [MemberData(nameof(Scripts))]
    public async Task TheNoneIsFollowedBackToWhereItCameFrom(
        string fileName, string code, int crashLine, int introducedLine, string title, string found, string evidence, string whatToDo, string path)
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
        Assert.Equal(evidence.Split('\n'), cause.Evidence);
        Assert.Equal(whatToDo, cause.WhatToDo);
        Assert.Equal(whatToDo, FindingLayout.MostLikelyFix(stopped));
        Assert.Equal(path.Length == 0 ? [] : path.Split('\n'), cause.Path.Select(step => $"{step.Depth} {step.Function} {step.Line} {step.Happened}"));
        Assert.Null(stopped.Fix);
        Assert.Equal(code, File.ReadAllText(ProgramPath(fileName)));
    }

    /// <summary>
    /// A None the line cannot say the origin of - one of two options read on one line - is not followed: the guide's fix
    /// stands, after the line it is for.
    /// </summary>
    [Fact]
    public async Task ALineReadingTwoOptionsIsNotFollowed()
    {
        const string code = "let first = Some 1\nlet second : int option = None\nprintfn \"%d\" (first.Value + second.Value)\n";
        if (await CheckAsync("two_options.fsx", code) is not { } report) return;

        var stopped = Assert.Single(report.Findings, finding => finding.Line == 3);
        Assert.Null(stopped.RootCause);
        Assert.StartsWith("Line 3 is `printfn \"%d\" (first.Value + second.Value)`. ", FindingLayout.MostLikelyFix(stopped));
    }

    private string ProgramPath(string fileName) => Path.Combine(_temp.Path, fileName);

    private async Task<CheckReport?> CheckAsync(string fileName, string code)
    {
        File.WriteAllText(ProgramPath(fileName), code);

        var launch = TargetFactory.FromFile(ProgramPath(fileName), LiveAllowance.For(ProgramPath(fileName), TimeSpan.FromMinutes(2)));
        if (!launch.Ok)
        {
            output.WriteLine($"Not run on this computer: {launch.Problem}");
            return null;
        }

        using var http = new FixFinderHttpClient();
        var report = await new ProgramChecker(http, new FixSourceRegistry()).CheckAsync(launch);
        foreach (var each in report.Findings)
            output.WriteLine($"[{each.RuleId}] {each.Line}: {each.Title} :: {each.Found}");

        return report;
    }
}
