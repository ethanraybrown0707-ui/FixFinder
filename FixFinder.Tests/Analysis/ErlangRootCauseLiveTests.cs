using FixFinder.Core;
using FixFinder.Core.Checking;
using FixFinder.Core.Execution;
using FixFinder.Core.Http;
using FixFinder.Core.Reporting;
using FixFinder.Core.Sources;
using Xunit.Abstractions;

namespace FixFinder.Tests;

/// <summary>
/// Erlang programs that stop on undefined, false, none or error - in arithmetic, matched, used as a map, given to a built-in,
/// to a function no clause of which takes it, or to a case - each checked the way the window checks a file: the finding for
/// where it stopped says which variable held the value, the line that gave it and why - a library call that found nothing,
/// the line of one of the program's own functions that gave it back, or the call that gave it to a parameter - all of it
/// printed by a copy of the program, and what to do. Each row is what Axiom gave for the program on this computer when these
/// were written, with Erlang/OTP 29. A computer without Erlang passes them over.
/// </summary>
public class ErlangRootCauseLiveTests(ITestOutputHelper output) : IDisposable
{
    private readonly TempFolder _temp = new();

    public void Dispose()
    {
        _temp.Dispose();
        GC.SuppressFinalize(this);
    }

    /// <summary>
    /// The file, the program, the line it stopped on, the line the value came from, the finding's title, what it found, why (a
    /// line each), what to do, and the way the value went (a step each: depth, function, line, what happened).
    /// </summary>
    public static IEnumerable<object[]> Programs =>
    [
        new object[] { "bonus.erl", "-module(bonus).\n-export([main/0]).\n\ntotal(Options) ->\n    Base = 100,\n    Extra = proplists:get_value(bonus, Options),\n    Base + Extra.\n\nmain() ->\n    io:format(\"~p~n\", [total([{rate, 2}])]).\n", 7, 6, "Extra is undefined on line 7 - it was made undefined on line 6",
            "The program stopped on line 7: it uses `Extra` in arithmetic, with +, and `Extra` is undefined there. `Extra` was given undefined on line 6: `Extra = proplists:get_value(bonus, Options),`. proplists:get_value gives back undefined for a key the list does not have.",
            "A copy of the program, printing where each value line 7 uses was given, stopped on line 7 with the same badarith.\n`Extra` was undefined when line 7 ran, and `Base` was not.\nLine 6 gave `Extra` its value - an Erlang variable keeps the first value it is given - and it gave it undefined.",
            "Decide what the program should do for a key the list does not have, and handle undefined in `Extra` - a case with a clause for undefined - before line 7 uses it.",
            "0 total 6 gives `Extra` undefined\n0 total 7 stops: it uses `Extra` in arithmetic, with +" },
        new object[] { "badmap.erl", "-module(badmap).\n-export([main/0]).\n\nfind_member(Id, Members) ->\n    case lists:search(fun(#{id := Key}) -> Key =:= Id end, Members) of\n        {value, Member} -> Member;\n        false -> undefined\n    end.\n\nmain() ->\n    Members = [#{id => 1, name => \"Ada\"}],\n    Member = find_member(3, Members),\n    io:format(\"~s~n\", [maps:get(name, Member)]).\n", 13, 12, "Member is undefined on line 13 - it was made undefined on line 12",
            "The program stopped on line 13: it uses `Member` as a map, and `Member` is undefined there. `Member` was given undefined on line 12: `Member = find_member(3, Members),`. `find_member` gave back undefined on line 7: `false -> undefined`. It was called with Id = 3 and Members = [#{id => 1,name => \"Ada\"}].",
            "A copy of the program, printing where each value line 13 uses was given, stopped on line 13 with the same badmap.\n`Member` was undefined when line 13 ran.\nLine 12 gave `Member` its value - an Erlang variable keeps the first value it is given - and it gave it undefined.\n`find_member`, called on line 12, gave back undefined from line 7.",
            "Decide what `find_member` should give back on line 7, and whether its callers expect undefined. Or handle undefined in `Member` - a case with a clause for undefined - before line 13 uses it.",
            "0 main 12 calls `find_member`\n1 find_member 7 gives back undefined\n0 main 12 gives `Member` undefined\n0 main 13 stops: it uses `Member` as a map" },
        new object[] { "upper.erl", "-module(upper).\n-export([main/0]).\n\nmain() ->\n    Names = #{ada => \"Ada\"},\n    Name = maps:get(grace, Names, undefined),\n    io:format(\"~s~n\", [string:uppercase(Name)]).\n", 7, 6, "Name is undefined on line 7 - it was made undefined on line 6",
            "The program stopped on line 7: it gives `Name` to string:uppercase, and `Name` is undefined there. `Name` was given undefined on line 6: `Name = maps:get(grace, Names, undefined),`. maps:get gives back its third argument, undefined, for a key the map does not have.",
            "A copy of the program, printing where each value line 7 uses was given, stopped on line 7 with the same badarg.\n`Name` was undefined when line 7 ran.\nLine 6 gave `Name` its value - an Erlang variable keeps the first value it is given - and it gave it undefined.",
            "Decide what the program should do for a key the map does not have, and handle undefined in `Name` - a case with a clause for undefined - before line 7 uses it.",
            "0 main 6 gives `Name` undefined\n0 main 7 stops: it gives `Name` to string:uppercase" },
        new object[] { "length.erl", "-module(length).\n-export([main/0]).\n\nmain() ->\n    Groups = [{red, [1, 2]}],\n    Members = proplists:get_value(blue, Groups),\n    io:format(\"~p~n\", [length(Members)]).\n", 7, 6, "Members is undefined on line 7 - it was made undefined on line 6",
            "The program stopped on line 7: it gives `Members` to length, and `Members` is undefined there. `Members` was given undefined on line 6: `Members = proplists:get_value(blue, Groups),`. proplists:get_value gives back undefined for a key the list does not have.",
            "A copy of the program, printing where each value line 7 uses was given, stopped on line 7 with the same badarg.\n`Members` was undefined when line 7 ran.\nLine 6 gave `Members` its value - an Erlang variable keeps the first value it is given - and it gave it undefined.",
            "Decide what the program should do for a key the list does not have, and handle undefined in `Members` - a case with a clause for undefined - before line 7 uses it.",
            "0 main 6 gives `Members` undefined\n0 main 7 stops: it gives `Members` to length" },
        new object[] { "concat.erl", "-module(concat).\n-export([main/0]).\n\nmain() ->\n    Titles = [{ada, \"Dr\"}],\n    Title = proplists:get_value(grace, Titles),\n    io:format(\"~s~n\", [Title ++ \" Hopper\"]).\n", 7, 6, "Title is undefined on line 7 - it was made undefined on line 6",
            "The program stopped on line 7: it uses `Title` with ++, and `Title` is undefined there. `Title` was given undefined on line 6: `Title = proplists:get_value(grace, Titles),`. proplists:get_value gives back undefined for a key the list does not have.",
            "A copy of the program, printing where each value line 7 uses was given, stopped on line 7 with the same badarg.\n`Title` was undefined when line 7 ran.\nLine 6 gave `Title` its value - an Erlang variable keeps the first value it is given - and it gave it undefined.",
            "Decide what the program should do for a key the list does not have, and handle undefined in `Title` - a case with a clause for undefined - before line 7 uses it.",
            "0 main 6 gives `Title` undefined\n0 main 7 stops: it uses `Title` with ++" },
        new object[] { "caseof.erl", "-module(caseof).\n-export([main/0]).\n\nmain() ->\n    Levels = [{ada, high}],\n    Level = proplists:get_value(grace, Levels),\n    Said = case Level of\n        high -> \"high\";\n        low -> \"low\"\n    end,\n    io:format(\"~s~n\", [Said]).\n", 7, 6, "Level is undefined on line 7 - it was made undefined on line 6",
            "The program stopped on line 7: it gives `Level` to a case with no clause for it, and `Level` is undefined there. `Level` was given undefined on line 6: `Level = proplists:get_value(grace, Levels),`. proplists:get_value gives back undefined for a key the list does not have.",
            "A copy of the program, printing where each value line 7 uses was given, stopped on line 7 with the same case_clause.\n`Level` was undefined when line 7 ran.\nLine 6 gave `Level` its value - an Erlang variable keeps the first value it is given - and it gave it undefined.",
            "Decide what the program should do for a key the list does not have, and handle undefined in `Level` - a case with a clause for undefined - before line 7 uses it.",
            "0 main 6 gives `Level` undefined\n0 main 7 stops: it gives `Level` to a case with no clause for it" },
        new object[] { "sum.erl", "-module(sum).\n-export([main/0]).\n\nmain() ->\n    Marks = proplists:get_value(grace, [{ada, [70, 80]}]),\n    io:format(\"~p~n\", [lists:sum(Marks)]).\n", 6, 5, "Marks is undefined on line 6 - it was made undefined on line 5",
            "The program stopped on line 6: it gives `Marks` to lists:sum, which has no clause that takes it, and `Marks` is undefined there. `Marks` was given undefined on line 5: `Marks = proplists:get_value(grace, [{ada, [70, 80]}]),`. proplists:get_value gives back undefined for a key the list does not have.",
            "A copy of the program, printing where each value line 6 uses was given, stopped on line 6 with the same function_clause.\n`Marks` was undefined when line 6 ran.\nLine 5 gave `Marks` its value - an Erlang variable keeps the first value it is given - and it gave it undefined.",
            "Decide what the program should do for a key the list does not have, and handle undefined in `Marks` - a case with a clause for undefined - before line 6 uses it.",
            "0 main 5 gives `Marks` undefined\n0 main 6 stops: it gives `Marks` to lists:sum, which has no clause that takes it" },
        new object[] { "ownclause.erl", "-module(ownclause).\n-export([main/0]).\n\nfirst([Head | _]) -> Head.\n\nmain() ->\n    Names = proplists:get_value(grace, [{ada, [\"Ada\"]}]),\n    io:format(\"~s~n\", [first(Names)]).\n", 4, 7, "Names is undefined on line 4 - it was made undefined on line 7",
            "The program stopped on line 4, in `first`: line 8 gives `Names` to `first`, which has no clause that takes it, and `Names` is undefined there. `Names` was given undefined on line 7: `Names = proplists:get_value(grace, [{ada, [\"Ada\"]}]),`. proplists:get_value gives back undefined for a key the list does not have.",
            "A copy of the program, printing where each value line 8 uses was given, stopped on line 4 with the same function_clause.\n`Names` was undefined when line 8 ran.\nLine 7 gave `Names` its value - an Erlang variable keeps the first value it is given - and it gave it undefined.",
            "Decide what the program should do for a key the list does not have, and handle undefined in `Names` - a case with a clause for undefined - before line 8 uses it.",
            "0 main 7 gives `Names` undefined\n0 main 8 gives `Names` to `first`, which has no clause that takes it\n1 first 4 stops: no clause of `first` takes undefined" },
        new object[] { "param.erl", "-module(param).\n-export([main/0]).\n\nshout(Name) ->\n    Upper = string:uppercase(Name),\n    Upper ++ \"!\".\n\nmain() ->\n    Names = #{ada => \"Ada\"},\n    Chosen = maps:get(grace, Names, undefined),\n    io:format(\"~s~n\", [shout(Chosen)]).\n", 5, 11, "Name is undefined on line 5 - it was made undefined on line 11",
            "The program stopped on line 5: it gives `Name` to string:uppercase, and `Name` is undefined there. `Name` is a parameter of `shout`, and the call on line 11, `io:format(\"~s~n\", [shout(Chosen)]).`, gave it undefined.",
            "A copy of the program, printing where each value line 5 uses was given, stopped on line 5 with the same badarg.\n`Name` was undefined when line 5 ran.\n`Name` was undefined when `shout` began, called from line 11.",
            "Make the call on line 11 give `shout` a value for `Name` other than undefined, or handle undefined in `Name` - a case with a clause for undefined - before line 5 uses it.",
            "0 main 11 calls `shout`, giving `Name` undefined\n1 shout 5 stops: it gives `Name` to string:uppercase" },
        new object[] { "recursive.erl", "-module(recursive).\n-export([main/0]).\n\nfind_age(_Name, []) -> undefined;\nfind_age(Name, [{Name, Age} | _]) -> Age;\nfind_age(Name, [_ | Rest]) -> find_age(Name, Rest).\n\nmain() ->\n    People = [{\"Ada\", 36}, {\"Grace\", 45}],\n    Age = find_age(\"Alan\", People),\n    io:format(\"~p~n\", [Age + 1]).\n", 11, 10, "Age is undefined on line 11 - it was made undefined on line 10",
            "The program stopped on line 11: it uses `Age` in arithmetic, with +, and `Age` is undefined there. `Age` was given undefined on line 10: `Age = find_age(\"Alan\", People),`. `find_age` gave back undefined on line 4: `find_age(_Name, []) -> undefined;`. Its calls of itself gave that undefined back as it was, on line 6.",
            "A copy of the program, printing where each value line 11 uses was given, stopped on line 11 with the same badarith.\n`Age` was undefined when line 11 ran.\nLine 10 gave `Age` its value - an Erlang variable keeps the first value it is given - and it gave it undefined.\n`find_age`, called on line 10, gave back undefined from line 4.",
            "Decide what `find_age` should give back on line 4, and whether its callers expect undefined. Or handle undefined in `Age` - a case with a clause for undefined - before line 11 uses it.",
            "0 main 10 calls `find_age`\n1 find_age 4 gives back undefined\n0 main 10 gives `Age` undefined\n0 main 11 stops: it uses `Age` in arithmetic, with +" },
        new object[] { "keyfind_var.erl", "-module(keyfind_var).\n-export([main/0]).\n\nmain() ->\n    People = [{\"Ada\", 36}],\n    Found = lists:keyfind(\"Alan\", 1, People),\n    {_, Age} = Found,\n    io:format(\"~p~n\", [Age]).\n", 7, 6, "Found is false on line 7 - it was made false on line 6",
            "The program stopped on line 7: it matches `Found` against `{_, Age}`, and `Found` is false there. `Found` was given false on line 6: `Found = lists:keyfind(\"Alan\", 1, People),`. lists:keyfind gives back false when no tuple in the list has the key at the position it is given.",
            "A copy of the program, printing where each value line 7 uses was given, stopped on line 7 with the same badmatch.\n`Found` was false when line 7 ran.\nLine 6 gave `Found` its value - an Erlang variable keeps the first value it is given - and it gave it false.",
            "Decide what the program should do when no tuple has that key, and handle false in `Found` - a case with a clause for false - before line 7 uses it.",
            "0 main 6 gives `Found` false\n0 main 7 stops: it matches `Found` against `{_, Age}`" },
        new object[] { "maps_find.erl", "-module(maps_find).\n-export([main/0]).\n\nmain() ->\n    Ages = #{\"Ada\" => 36},\n    Result = maps:find(\"Alan\", Ages),\n    {ok, Age} = Result,\n    io:format(\"~p~n\", [Age]).\n", 7, 6, "Result is error on line 7 - it was made error on line 6",
            "The program stopped on line 7: it matches `Result` against `{ok, Age}`, and `Result` is error there. `Result` was given error on line 6: `Result = maps:find(\"Alan\", Ages),`. maps:find gives back error for a key the map does not have.",
            "A copy of the program, printing where each value line 7 uses was given, stopped on line 7 with the same badmatch.\n`Result` was error when line 7 ran.\nLine 6 gave `Result` its value - an Erlang variable keeps the first value it is given - and it gave it error.",
            "Decide what the program should do for a key the map does not have, and handle error in `Result` - a case with a clause for error - before line 7 uses it.",
            "0 main 6 gives `Result` error\n0 main 7 stops: it matches `Result` against `{ok, Age}`" },
        new object[] { "branches.erl", "-module(branches).\n-export([main/0]).\n\nmain() ->\n    Mark = 30,\n    case Mark >= 40 of\n        true -> Grade = 1;\n        false -> Grade = undefined\n    end,\n    io:format(\"~p~n\", [Grade + 1]).\n", 10, 8, "Grade is undefined on line 10 - it was made undefined on line 8",
            "The program stopped on line 10: it uses `Grade` in arithmetic, with +, and `Grade` is undefined there. `Grade` was given undefined on line 8, `false -> Grade = undefined`, itself.",
            "A copy of the program, printing where each value line 10 uses was given, stopped on line 10 with the same badarith.\n`Grade` was undefined when line 10 ran.\nLine 8 gave `Grade` its value, of the 2 lines that can, and it gave it undefined.",
            "Give `Grade` a value line 10 can use on line 8, or handle undefined in `Grade` - a case with a clause for undefined - before line 10 uses it.",
            "0 main 8 gives `Grade` undefined\n0 main 10 stops: it uses `Grade` in arithmetic, with +" },
        new object[] { "fromcall.erl", "-module(fromcall).\n-export([main/0]).\n\nfind_member(Id, Members) ->\n    case lists:search(fun(#{id := Key}) -> Key =:= Id end, Members) of\n        {value, Member} -> Member;\n        false -> undefined\n    end.\n\nmain() ->\n    Members = [#{id => 1, name => \"Ada\"}],\n    io:format(\"~s~n\", [maps:get(name, find_member(3, Members))]).\n", 12, 7, "find_member is undefined on line 12 - it was made undefined on line 7",
            "The program stopped on line 12: it uses what `find_member` gave back as a map, and `find_member` gave back undefined. `find_member` gave back undefined on line 7: `false -> undefined`. It was called with Id = 3 and Members = [#{id => 1,name => \"Ada\"}].",
            "A copy of the program, printing where each value line 12 uses was given, stopped on line 12 with the same badmap.\n`Members` was not undefined when line 12 ran.\n`find_member`, called on line 12, gave back undefined from line 7.",
            "Decide what `find_member` should give back on line 7, and whether its callers expect undefined. Or keep what it gives back in a variable, and handle undefined in it - a case with a clause for undefined - before line 12 uses it.",
            "0 main 12 calls `find_member`\n1 find_member 7 gives back undefined\n0 main 12 stops: it uses what `find_member` gave back as a map" },
        new object[] { "oneline.erl", "-module(oneline).\n-export([main/0]).\n\nadd(Base, Extra) -> Base + Extra.\n\nmain() ->\n    Extra = proplists:get_value(bonus, [{rate, 2}]),\n    Total = add(100, Extra),\n    io:format(\"~p~n\", [Total]).\n", 4, 8, "Extra is undefined on line 4 - it was made undefined on line 8",
            "The program stopped on line 4: it uses `Extra` in arithmetic, with +, and `Extra` is undefined there. `Extra` is a parameter of `add`, and the call on line 8, `Total = add(100, Extra),`, gave it undefined.",
            "A copy of the program, printing where each value line 4 uses was given, stopped on line 4 with the same badarith.\n`Extra` was undefined when line 4 ran, and `Base` was not.\n`Extra` was undefined when `add` began, called from line 8.",
            "Make the call on line 8 give `add` a value for `Extra` other than undefined, or handle undefined in `Extra` - a case with a clause for undefined - before line 4 uses it.",
            "0 main 8 calls `add`, giving `Extra` undefined\n1 add 4 stops: it uses `Extra` in arithmetic, with +" },
    ];

    [Theory]
    [MemberData(nameof(Programs))]
    public async Task TheValueIsFollowedBackToWhereItCameFrom(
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
    /// What is not followed: two variables on the line that both held undefined, so which one Erlang used cannot be told; a
    /// value given to a function that gives it straight on to a built-in, whose call Erlang keeps no frame of; a parameter of a
    /// function that calls itself, for the same reason; and a library call on the line that stopped, which is where the value
    /// came from already. The guide's fix stands, after the line it is for - each as Axiom gave it with Erlang/OTP 29.
    /// </summary>
    [Theory]
    [InlineData("two_undefined.erl", "-module(two_undefined).\n-export([main/0]).\n\nmain() ->\n    First = proplists:get_value(a, []),\n    Second = proplists:get_value(b, []),\n    io:format(\"~p~n\", [First + Second]).\n", 7,
        "Line 7 is `io:format(\"~p~n\", [First + Second]).`. Check what you divide by first, and give an answer of your own when it is zero - and turn text into a number before arithmetic.")]
    [InlineData("tailcall.erl", "-module(tailcall).\n-export([main/0]).\n\nshout(Name) -> string:uppercase(Name).\n\nmain() ->\n    Chosen = maps:get(grace, #{ada => \"Ada\"}, undefined),\n    io:format(\"~s~n\", [shout(Chosen)]).\n", 8,
        "Line 8 is `io:format(\"~s~n\", [shout(Chosen)]).`. Trim a line before reading it as a number, and print any value with ~p.")]
    [InlineData("loop_param.erl", "-module(loop_param).\n-export([main/0]).\n\ntotal([], Acc) -> Acc;\ntotal([Mark | Rest], Acc) -> total(Rest, Acc + Mark).\n\nmain() ->\n    io:format(\"~p~n\", [total([1, undefined, 3], 0)]).\n", 5,
        "Line 5 is `total([Mark | Rest], Acc) -> total(Rest, Acc + Mark).`. Check what you divide by first, and give an answer of your own when it is zero - and turn text into a number before arithmetic.")]
    [InlineData("keyfind.erl", "-module(keyfind).\n-export([main/0]).\n\nage_of(Name, People) ->\n    {_, Age} = lists:keyfind(Name, 1, People),\n    Age.\n\nmain() ->\n    People = [{\"Ada\", 36}, {\"Grace\", 45}],\n    io:format(\"~p~n\", [age_of(\"Alan\", People)]).\n", 5,
        "Line 5 is `{_, Age} = lists:keyfind(Name, 1, People),`. Match what it gives in a case, with a clause for false, before taking it apart.")]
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
        var report = await new ProgramChecker(http, new FixSourceRegistry()).CheckAsync(launch);
        foreach (var each in report.Findings)
            output.WriteLine($"[{each.RuleId}] {each.Line}: {each.Title} :: {each.Found}");

        return report;
    }
}
