using FixFinder.Core;
using FixFinder.Core.Checking;
using FixFinder.Core.Execution;
using FixFinder.Core.Http;
using FixFinder.Core.Reporting;
using FixFinder.Core.Sources;
using Xunit.Abstractions;

namespace FixFinder.Tests;

/// <summary>
/// OCaml programs that stop on None given to Option.get, each checked the way the window checks a file: the finding for where
/// it stopped says which name held None, the let that gave it and why - a library call that found nothing, None written on
/// the line, the line of one of the program's own functions that gave it back, or the call that gave it to a parameter - all
/// of it printed by a copy of the program, and what to do. Each row is what Axiom gave for the program on GitHub's Windows
/// runner when these were written, with OCaml 5.5.2: Smart App Control refuses OCaml on the computer this was written on. A
/// computer without OCaml passes them over.
/// </summary>
public class OCamlRootCauseLiveTests(ITestOutputHelper output) : IDisposable
{
    private readonly TempFolder _temp = new();

    public void Dispose()
    {
        _temp.Dispose();
        GC.SuppressFinalize(this);
    }

    /// <summary>
    /// The file, the program, the line it stopped on, the line the None came from, the finding's title, what it found, why (a
    /// line each), what to do, and the way the None went (a step each: depth, function, line, what happened).
    /// </summary>
    public static IEnumerable<object[]> Programs =>
    [
        new object[] { "assoc.ml", "let () =\n  let ages = [(\"Ada\", 36); (\"Grace\", 45)] in\n  let age = List.assoc_opt \"Alan\" ages in\n  print_int (Option.get age)\n", 4, 3, "age is None on line 4 - it was made None on line 3",
            "The program stopped on line 4: it calls Option.get on `age`, but `age` is None there. `age` was given None on line 3: `let age = List.assoc_opt \"Alan\" ages in`. List.assoc_opt gives back None for a key the list does not have.",
            "A copy of the program, printing a line wherever the None could come from, stopped on line 4 with the same Invalid_argument.\n`age` was None when line 4 ran.\nLine 3 gave `age` its value - an OCaml name keeps the value its let gives it - and it gave it None.",
            "Decide what the program should do for a key the list does not have, and handle None in `age` - a match with a case for Some and one for None, or Option.value with a default - before line 4 uses it.",
            "0 <module> 3 gives `age` None\n0 <module> 4 stops: it calls Option.get on `age`" },
        new object[] { "in_function.ml", "let next_age name people =\n  let found = List.assoc_opt name people in\n  Option.get found + 1\n\nlet () =\n  print_int (next_age \"Alan\" [(\"Ada\", 36)])\n", 3, 2, "found is None on line 3 - it was made None on line 2",
            "The program stopped on line 3: it calls Option.get on `found`, but `found` is None there. `found` was given None on line 2: `let found = List.assoc_opt name people in`. List.assoc_opt gives back None for a key the list does not have.",
            "A copy of the program, printing a line wherever the None could come from, stopped on line 3 with the same Invalid_argument.\n`found` was None when line 3 ran.\nLine 2 gave `found` its value - an OCaml name keeps the value its let gives it - and it gave it None.",
            "Decide what the program should do for a key the list does not have, and handle None in `found` - a match with a case for Some and one for None, or Option.value with a default - before line 3 uses it.",
            "0 next_age 2 gives `found` None\n0 next_age 3 stops: it calls Option.get on `found`" },
        new object[] { "toplevel.ml", "let marks = [70; 80; 90]\nlet failed = List.find_opt (fun mark -> mark < 40) marks\n\nlet () =\n  print_int (Option.get failed)\n", 5, 2, "failed is None on line 5 - it was made None on line 2",
            "The program stopped on line 5: it calls Option.get on `failed`, but `failed` is None there. `failed` was given None on line 2: `let failed = List.find_opt (fun mark -> mark < 40) marks`. List.find_opt gives back None when no item passes its test.",
            "A copy of the program, printing a line wherever the None could come from, stopped on line 5 with the same Invalid_argument.\n`failed` was None when line 5 ran.\nLine 2 gave `failed` its value - an OCaml name keeps the value its let gives it - and it gave it None.",
            "Decide what the program should do when no item passes the test, and handle None in `failed` - a match with a case for Some and one for None, or Option.value with a default - before line 5 uses it.",
            "0 <module> 2 gives `failed` None\n0 <module> 5 stops: it calls Option.get on `failed`" },
        new object[] { "piped.ml", "let () =\n  let scores = Hashtbl.create 8 in\n  Hashtbl.replace scores \"ada\" 90;\n  let grace = Hashtbl.find_opt scores \"grace\" in\n  grace |> Option.get |> print_int\n", 5, 4, "grace is None on line 5 - it was made None on line 4",
            "The program stopped on line 5: it calls Option.get on `grace`, but `grace` is None there. `grace` was given None on line 4: `let grace = Hashtbl.find_opt scores \"grace\" in`. Hashtbl.find_opt gives back None for a key the table does not have.",
            "A copy of the program, printing a line wherever the None could come from, stopped on line 5 with the same Invalid_argument.\n`grace` was None when line 5 ran.\nLine 4 gave `grace` its value - an OCaml name keeps the value its let gives it - and it gave it None.",
            "Decide what the program should do for a key the table does not have, and handle None in `grace` - a match with a case for Some and one for None, or Option.value with a default - before line 5 uses it.",
            "0 <module> 4 gives `grace` None\n0 <module> 5 stops: it calls Option.get on `grace`" },
        new object[] { "number.ml", "let () =\n  let typed = \"ten\" in\n  let count = int_of_string_opt typed in\n  print_int (Option.get count * 2)\n", 4, 3, "count is None on line 4 - it was made None on line 3",
            "The program stopped on line 4: it calls Option.get on `count`, but `count` is None there. `count` was given None on line 3: `let count = int_of_string_opt typed in`. int_of_string_opt gives back None for text that is not a whole number.",
            "A copy of the program, printing a line wherever the None could come from, stopped on line 4 with the same Invalid_argument.\n`count` was None when line 4 ran.\nLine 3 gave `count` its value - an OCaml name keeps the value its let gives it - and it gave it None.",
            "Decide what the program should do for text that is not a whole number, and handle None in `count` - a match with a case for Some and one for None, or Option.value with a default - before line 4 uses it.",
            "0 <module> 3 gives `count` None\n0 <module> 4 stops: it calls Option.get on `count`" },
        new object[] { "nth.ml", "let () =\n  let marks = [70; 80; 90] in\n  let fourth = List.nth_opt marks 3 in\n  print_int (Option.get fourth)\n", 4, 3, "fourth is None on line 4 - it was made None on line 3",
            "The program stopped on line 4: it calls Option.get on `fourth`, but `fourth` is None there. `fourth` was given None on line 3: `let fourth = List.nth_opt marks 3 in`. List.nth_opt gives back None for a position there is no item at.",
            "A copy of the program, printing a line wherever the None could come from, stopped on line 4 with the same Invalid_argument.\n`fourth` was None when line 4 ran.\nLine 3 gave `fourth` its value - an OCaml name keeps the value its let gives it - and it gave it None.",
            "Decide what the program should do for a position with no item, and handle None in `fourth` - a match with a case for Some and one for None, or Option.value with a default - before line 4 uses it.",
            "0 <module> 3 gives `fourth` None\n0 <module> 4 stops: it calls Option.get on `fourth`" },
        new object[] { "literal.ml", "let () =\n  let bonus = None in\n  print_int (100 + Option.get bonus)\n", 3, 2, "bonus is None on line 3 - it was made None on line 2",
            "The program stopped on line 3: it calls Option.get on `bonus`, but `bonus` is None there. `bonus` was given None on line 2, `let bonus = None in`, and nothing changed it after that.",
            "A copy of the program, printing a line wherever the None could come from, stopped on line 3 with the same Invalid_argument.\n`bonus` was None when line 3 ran.\nLine 2 gave `bonus` its value - an OCaml name keeps the value its let gives it - and it gave it None.",
            "Give `bonus` Some value on line 2, or handle None in `bonus` - a match with a case for Some and one for None, or Option.value with a default - before line 3 uses it.",
            "0 <module> 2 gives `bonus` None\n0 <module> 3 stops: it calls Option.get on `bonus`" },
        new object[] { "param.ml", "let shout name =\n  String.uppercase_ascii (Option.get name) ^ \"!\"\n\nlet () =\n  let names = [(\"ada\", \"Ada\")] in\n  let chosen = List.assoc_opt \"grace\" names in\n  print_endline (shout chosen)\n", 2, 7, "name is None on line 2 - it was made None on line 7",
            "The program stopped on line 2: it calls Option.get on `name`, but `name` is None there. `name` is a parameter of `shout`, and the call on line 7, `print_endline (shout chosen)`, gave it None.",
            "A copy of the program, printing a line wherever the None could come from, stopped on line 2 with the same Invalid_argument.\n`name` was None when `shout` began, called from line 7, and nothing above line 2 gives it another value.",
            "Make the call on line 7 give `shout` Some value for `name`, or handle None in `name` - a match with a case for Some and one for None, or Option.value with a default - before line 2 uses it.",
            "0 <module> 7 calls `shout`, giving `name` None\n1 shout 2 stops: it calls Option.get on `name`" },
        new object[] { "recursive.ml", "let rec find_age name people =\n  match people with\n  | [] -> None\n  | (who, age) :: rest -> if who = name then Some age else find_age name rest\n\nlet () =\n  let people = [(\"Ada\", 36); (\"Grace\", 45)] in\n  let age = find_age \"Alan\" people in\n  print_int (Option.get age + 1)\n", 9, 8, "age is None on line 9 - it was made None on line 8",
            "The program stopped on line 9: it calls Option.get on `age`, but `age` is None there. `age` was given None on line 8: `let age = find_age \"Alan\" people in`. `find_age` gave back None on line 3: `| [] -> None`. Its calls of itself gave that None back as it was, on line 4.",
            "A copy of the program, printing a line wherever the None could come from, stopped on line 9 with the same Invalid_argument.\n`age` was None when line 9 ran.\nLine 8 gave `age` its value - an OCaml name keeps the value its let gives it - and it gave it None.\n`find_age`, called on line 8, gave back None from line 3.",
            "Decide what `find_age` should give back on line 3, and whether its callers expect None. Or handle None in `age` - a match with a case for Some and one for None, or Option.value with a default - before line 9 uses it.",
            "0 <module> 8 calls `find_age`\n1 find_age 3 gives back None\n0 <module> 8 gives `age` None\n0 <module> 9 stops: it calls Option.get on `age`" },
        new object[] { "fromcall.ml", "let find_member id members =\n  match List.find_opt (fun (key, _) -> key = id) members with\n  | Some (_, name) -> Some name\n  | None -> None\n\nlet () =\n  let members = [(1, \"Ada\")] in\n  print_endline (Option.get (find_member 3 members))\n", 8, 4, "find_member is None on line 8 - it was made None on line 4",
            "The program stopped on line 8: it calls Option.get on what `find_member` gave back, but `find_member` gave back None. `find_member` gave back None on line 4: `| None -> None`.",
            "A copy of the program, printing a line wherever the None could come from, stopped on line 8 with the same Invalid_argument.\n`find_member`, called on line 8, gave back None from line 4.",
            "Decide what `find_member` should give back on line 4, and whether its callers expect None. Or keep what it gives back under a name, and handle None in it - a match with a case for Some and one for None, or Option.value with a default - before line 8 uses it.",
            "0 <module> 8 calls `find_member`\n1 find_member 4 gives back None\n0 <module> 8 stops: it calls Option.get on what `find_member` gave back" },
        new object[] { "function_kw.ml", "let grade = function\n  | 90 -> Some \"A\"\n  | _ -> None\n\nlet () =\n  print_endline (Option.get (grade 75))\n", 6, 3, "grade is None on line 6 - it was made None on line 3",
            "The program stopped on line 6: it calls Option.get on what `grade` gave back, but `grade` gave back None. `grade` gave back None on line 3: `| _ -> None`.",
            "A copy of the program, printing a line wherever the None could come from, stopped on line 6 with the same Invalid_argument.\n`grade`, called on line 6, gave back None from line 3.",
            "Decide what `grade` should give back on line 3, and whether its callers expect None. Or keep what it gives back under a name, and handle None in it - a match with a case for Some and one for None, or Option.value with a default - before line 6 uses it.",
            "0 <module> 6 calls `grade`\n1 grade 3 gives back None\n0 <module> 6 stops: it calls Option.get on what `grade` gave back" },
    ];

    [Theory]
    [MemberData(nameof(Programs))]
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
        Assert.Equal(path.Split('\n'), cause.Path.Select(step => $"{step.Depth} {step.Function} {step.Line} {step.Happened}"));
        Assert.Null(stopped.Fix);
        Assert.Equal(code, File.ReadAllText(ProgramPath(fileName)));
    }

    /// <summary>
    /// What is not followed: a line that calls Option.get twice, so which one OCaml stopped in cannot be told; a name given a
    /// value by two lets, so which one the line sees cannot be told from the lines alone; a function whose last step is
    /// Option.get, which OCaml keeps no frame of, so the trace names the line that called it; and a parameter of a function
    /// that calls itself, which a call of itself could have given. The guide's fix stands, after the line it is for - each as
    /// Axiom gave it with OCaml 5.5.2.
    /// </summary>
    [Theory]
    [InlineData("two.ml", "let () =\n  let first = List.assoc_opt \"a\" [] in\n  let second = List.assoc_opt \"b\" [] in\n  print_int (Option.get first + Option.get second)\n", 4,
        "Line 4 is `print_int (Option.get first + Option.get second)`. Handle the None: match on the option with a case for Some and one for None, or give a value to use instead with Option.value and its ~default.")]
    [InlineData("shadow.ml", "let () =\n  let age = Some 3 in\n  print_int (Option.get age);\n  let age = List.assoc_opt \"Alan\" [(\"Ada\", 36)] in\n  print_int (Option.get age)\n", 5,
        "Line 5 is `print_int (Option.get age)`. Handle the None: match on the option with a case for Some and one for None, or give a value to use instead with Option.value and its ~default.")]
    [InlineData("tail.ml", "let age_of name people =\n  let found = List.assoc_opt name people in\n  Option.get found\n\nlet () =\n  print_int (age_of \"Alan\" [(\"Ada\", 36)] + 1)\n", 6,
        "Line 6 is `print_int (age_of \"Alan\" [(\"Ada\", 36)] + 1)`. Handle the None: match on the option with a case for Some and one for None, or give a value to use instead with Option.value and its ~default.")]
    [InlineData("recursive_param.ml", "let rec total marks extra =\n  match marks with\n  | [] -> Option.get extra + 0\n  | mark :: rest -> mark + total rest extra\n\nlet () =\n  print_int (total [70; 80] None)\n", 3,
        "Line 3 is `| [] -> Option.get extra + 0`. Handle the None: match on the option with a case for Some and one for None, or give a value to use instead with Option.value and its ~default.")]
    public async Task WhatCannotBeToldIsNotFollowed(string fileName, string code, int line, string fix)
    {
        if (await CheckAsync(fileName, code) is not { } report) return;

        var stopped = Assert.Single(report.Findings);
        Assert.Equal(line, stopped.Line);
        Assert.Null(stopped.RootCause);
        Assert.Equal(fix, FindingLayout.MostLikelyFix(stopped));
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
        var report = await new ProgramChecker(http, new FixSourceRegistry()) { Language = CodeLanguage.OCaml }.CheckAsync(launch);
        foreach (var each in report.Findings)
            output.WriteLine($"[{each.RuleId}] {each.Line}: {each.Title} :: {each.Found}");

        return report;
    }
}
