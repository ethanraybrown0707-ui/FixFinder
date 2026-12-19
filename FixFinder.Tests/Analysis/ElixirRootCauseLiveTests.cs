using FixFinder.Core;
using FixFinder.Core.Checking;
using FixFinder.Core.Execution;
using FixFinder.Core.Http;
using FixFinder.Core.Reporting;
using FixFinder.Core.Sources;
using Xunit.Abstractions;

namespace FixFinder.Tests;

/// <summary>
/// Elixir programs that stop on nil - a map read, a sum, an argument, Enum or &lt;&gt; given it - each checked the way the
/// window checks a file: the finding for where it stopped says which variable held nil, the line that gave it nil and why -
/// all of it printed by a copy of the program - and what to do. Each row is what Axiom gave for the program on this computer
/// when these were written, with Elixir 1.20.4. A computer without Elixir passes them over.
/// </summary>
public class ElixirRootCauseLiveTests(ITestOutputHelper output) : IDisposable
{
    private readonly TempFolder _temp = new();

    public void Dispose()
    {
        _temp.Dispose();
        GC.SuppressFinalize(this);
    }

    /// <summary>
    /// The file, the program, the line it stopped on, the line the nil came from, the finding's title, what it found, why
    /// (a line each), what to do, where the change starts and the lines it writes (a line each; 0 and empty for none), and the rule of the
    /// finding it follows from (empty for none).
    /// </summary>
    public static IEnumerable<object[]> Programs =>
    [
        new object[] { "find_member.exs", "defmodule Team do\n  def find_member(members, name) do\n    Enum.find(members, fn member -> member.name == name end)\n  end\nend\n\nmembers = [%{name: \"Ada\", age: 36}, %{name: \"Alan\", age: 41}]\nmember = Team.find_member(members, \"Grace\")\nIO.puts(String.upcase(member.name))\n", 9, 8, "member is nil on line 9 - it was made nil on line 8",
            "The program stopped on line 9: it reads `name` from `member`, but `member` is nil there. `member` became nil on line 8: `member = Team.find_member(members, \"Grace\")`. `find_member` gave back nil on line 3: `Enum.find(members, fn member -> member.name == name end)`. Enum.find gives back nil when no item passes its test, unless it is given a default. It was called with members = [%{name: \"Ada\", age: 36}, %{name: \"Alan\", age: 41}] and name = \"Grace\".",
            "A copy of the program, printing a line wherever the nil could come from, stopped on line 9 with the same error.\n`member` was nil when line 9 ran.\nLine 8 was the last line to set `member` before line 9, and it set it to nil.\n`find_member`, called from line 8, ended on line 3, and what it gave back was nil.",
            "Decide what `find_member` should give back on line 3, and whether its callers expect nil. Or check `member` is not nil before line 9 uses it.", 9, "if !is_nil(member) do\n  IO.puts(String.upcase(member.name))\nend", "" },
        new object[] { "written_last.exs", "defmodule Team do\n  def find_member(members, name) do\n    found = Enum.find(members, fn member -> member.name == name end)\n    found\n  end\nend\n\nmembers = [%{name: \"Ada\", age: 36}, %{name: \"Alan\", age: 41}]\nmember = Team.find_member(members, \"Grace\")\nIO.puts(member.age + 1)\n", 10, 9, "member is nil on line 10 - it was made nil on line 9",
            "The program stopped on line 10: it reads `age` from `member`, but `member` is nil there. `member` became nil on line 9: `member = Team.find_member(members, \"Grace\")`. `find_member` gave back nil on line 4: `found`. It was called with members = [%{name: \"Ada\", age: 36}, %{name: \"Alan\", age: 41}] and name = \"Grace\". `found` was set to nil on line 3, `found = Enum.find(members, fn member -> member.name == name end)`, and nothing changed it after that in that call.",
            "A copy of the program, printing a line wherever the nil could come from, stopped on line 10 with the same error.\n`member` was nil when line 10 ran.\nLine 9 was the last line to set `member` before line 10, and it set it to nil.\n`find_member`, called from line 9, ended on line 4, and what it gave back was nil.\nLine 3 was the last line of `find_member` to set `found` in that call, and it set it to nil.",
            "Decide what `find_member` should give back on line 4, and whether its callers expect nil. Or check `member` is not nil before line 10 uses it.", 10, "if !is_nil(member) do\n  IO.puts(member.age + 1)\nend", "" },
        new object[] { "result_field.exs", "defmodule Team do\n  def find_member(members, name) do\n    Enum.find(members, fn member -> member.name == name end)\n  end\nend\n\nmembers = [%{name: \"Ada\", age: 36}]\nIO.puts(Team.find_member(members, \"Grace\").age)\n", 8, 8, "find_member(...) is nil on line 8",
            "The program stopped on line 8: it reads `age` from what `find_member` gave back, but `find_member` gave back nil. `find_member` gave back nil on line 3: `Enum.find(members, fn member -> member.name == name end)`. Enum.find gives back nil when no item passes its test, unless it is given a default. It was called with members = [%{name: \"Ada\", age: 36}] and name = \"Grace\".",
            "A copy of the program, printing a line wherever the nil could come from, stopped on line 8 with the same error.\n`find_member`, called from line 8, ended on line 3, and what it gave back was nil.",
            "Decide what `find_member` should give back on line 3, and whether its callers expect nil. Or keep what it gives back under a name, and check that is not nil before line 8 uses it.", 0, "", "" },
        new object[] { "parameter.exs", "defmodule Report do\n  def describe(member) do\n    String.upcase(member.name) <> \" is \" <> Integer.to_string(member.age)\n  end\nend\n\nmembers = %{\"ada\" => %{name: \"Ada\", age: 36}}\nchosen = Map.get(members, \"grace\")\nIO.puts(Report.describe(chosen))\n", 3, 8, "member is nil on line 3 - it was made nil on line 8",
            "The program stopped on line 3: it reads `name` from `member`, but `member` is nil there. `member` is a parameter of `describe`, and the call on line 9, `IO.puts(Report.describe(chosen))`, gave it nil. At the file's top level, `chosen` was set to nil on line 8: `chosen = Map.get(members, \"grace\")`.",
            "A copy of the program, printing a line wherever the nil could come from, stopped on line 3 with the same error.\n`member` was nil when line 3 ran.\nNo line of `describe` set `member` before line 3: it held what the call on line 9 gave it.\nLine 8 was the last line of the file's top level to set `chosen` before the call on line 9, and it set it to nil.",
            "Give `chosen` a value on line 8, or check `member` is not nil before line 3 uses it.", 0, "", "" },
        new object[] { "rebound.exs", "defmodule Search do\n  def first_long(words) do\n    found = nil\n    if length(words) > 0 do\n      found = Enum.find(words, fn word -> String.length(word) > 3 end)\n    end\n    found\n  end\nend\n\nword = Search.first_long([\"tree\", \"a\"])\nIO.puts(String.upcase(word))\n", 12, 11, "word is nil on line 12 - it was made nil on line 11",
            "The program stopped on line 12: it passes `word` to `String.upcase`, but `word` is nil there. `word` became nil on line 11: `word = Search.first_long([\"tree\", \"a\"])`. `first_long` gave back nil on line 7: `found`. It was called with words = [\"tree\", \"a\"]. `found` was set to nil on line 3, `found = nil`, and nothing changed it after that in that call.",
            "A copy of the program, printing a line wherever the nil could come from, stopped on line 12 with the same error.\n`word` was nil when line 12 ran.\nLine 11 was the last line to set `word` before line 12, and it set it to nil.\n`first_long`, called from line 11, ended on line 7, and what it gave back was nil.\nLine 3 was the last line of `first_long` to set `found` in that call, and it set it to nil.",
            "Decide what `first_long` should give back on line 7, and whether its callers expect nil. Or check `word` is not nil before line 12 uses it.", 12, "if !is_nil(word) do\n  IO.puts(String.upcase(word))\nend", "" },
        new object[] { "inside_if.exs", "defmodule Marks do\n  def best(marks) do\n    Enum.max(marks, fn -> nil end)\n  end\nend\n\nmarks = []\nif length(marks) == 0 do\n  top = Marks.best(marks)\n  IO.puts(top + 5)\nend\n", 10, 9, "top is nil on line 10 - it was made nil on line 9",
            "The program stopped on line 10: it uses `top` in a `+`, but `top` is nil there. `top` became nil on line 9: `top = Marks.best(marks)`. `best` gave back nil on line 3: `Enum.max(marks, fn -> nil end)`. It was called with marks = [].",
            "A copy of the program, printing a line wherever the nil could come from, stopped on line 10 with the same error.\n`top` was nil when line 10 ran.\nLine 9 was the last line to set `top` before line 10, and it set it to nil.\n`best`, called from line 9, ended on line 3, and what it gave back was nil.",
            "Decide what `best` should give back on line 3, and whether its callers expect nil. Or check `top` is not nil before line 10 uses it.", 10, "  if !is_nil(top) do\n    IO.puts(top + 5)\n  end", "" },
        new object[] { "if_no_else.exs", "defmodule Marks do\n  def grade(mark) do\n    if mark >= 50 do\n      \"pass\"\n    end\n  end\nend\n\ngrade = Marks.grade(42)\nIO.puts(String.upcase(grade))\n", 10, 9, "grade is nil on line 10 - it was made nil on line 9",
            "The program stopped on line 10: it passes `grade` to `String.upcase`, but `grade` is nil there. `grade` became nil on line 9: `grade = Marks.grade(42)`. `grade` gave back nil.",
            "A copy of the program, printing a line wherever the nil could come from, stopped on line 10 with the same error.\n`grade` was nil when line 10 ran.\nLine 9 was the last line to set `grade` before line 10, and it set it to nil.",
            "Decide what `grade` should give back. Or check `grade` is not nil before line 10 uses it.", 10, "if !is_nil(grade) do\n  IO.puts(String.upcase(grade))\nend", "" },
        new object[] { "minus.exs", "defmodule Stock do\n  def count(stock, item) do\n    Map.get(stock, item)\n  end\nend\n\nstock = %{\"pens\" => 12}\nleft = Stock.count(stock, \"rulers\")\nIO.puts(20 - left)\n", 9, 8, "left is nil on line 9 - it was made nil on line 8",
            "The program stopped on line 9: it uses `left` in a `-`, but `left` is nil there. `left` became nil on line 8: `left = Stock.count(stock, \"rulers\")`. `count` gave back nil on line 3: `Map.get(stock, item)`. Map.get gives back nil for a key that is not there, unless it is given a default. It was called with stock = %{\"pens\" => 12} and item = \"rulers\".",
            "A copy of the program, printing a line wherever the nil could come from, stopped on line 9 with the same error.\n`left` was nil when line 9 ran.\nLine 8 was the last line to set `left` before line 9, and it set it to nil.\n`count`, called from line 8, ended on line 3, and what it gave back was nil.",
            "Decide what `count` should give back on line 3, and whether its callers expect nil. Or check `left` is not nil before line 9 uses it.", 9, "if !is_nil(left) do\n  IO.puts(20 - left)\nend", "" },
        new object[] { "enum_given.exs", "defmodule Classes do\n  def names(classes, wanted) do\n    classes[wanted]\n  end\nend\n\nclasses = %{\"maths\" => [\"Ada\", \"Alan\"]}\nstudents = Classes.names(classes, \"art\")\nEnum.each(students, fn student -> IO.puts(student) end)\n", 9, 8, "students is nil on line 9 - it was made nil on line 8",
            "The program stopped on line 9: it passes `students` to `Enum.each`, but `students` is nil there. `students` became nil on line 8: `students = Classes.names(classes, \"art\")`. `names` gave back nil on line 3: `classes[wanted]`. `classes` is a map, and a map read with [key] gives back nil for a key it does not have. It was called with classes = %{\"maths\" => [\"Ada\", \"Alan\"]} and wanted = \"art\".",
            "A copy of the program, printing a line wherever the nil could come from, stopped on line 9 with the same error.\n`students` was nil when line 9 ran.\nLine 8 was the last line to set `students` before line 9, and it set it to nil.\n`names`, called from line 8, ended on line 3, and what it gave back was nil.",
            "Decide what `names` should give back on line 3, and whether its callers expect nil. Or check `students` is not nil before line 9 uses it.", 9, "if !is_nil(students) do\n  Enum.each(students, fn student -> IO.puts(student) end)\nend", "" },
        new object[] { "joined.exs", "defmodule Greeting do\n  def nickname(names, person) do\n    List.first(Map.get(names, person, []))\n  end\nend\n\nnickname = Greeting.nickname(%{\"Ada\" => [\"Addie\"]}, \"Alan\")\nIO.puts(\"Hello \" <> nickname)\n", 8, 7, "nickname is nil on line 8 - it was made nil on line 7",
            "The program stopped on line 8: it joins `nickname` to text with `<>`, but `nickname` is nil there. `nickname` became nil on line 7: `nickname = Greeting.nickname(%{\"Ada\" => [\"Addie\"]}, \"Alan\")`. `nickname` gave back nil on line 3: `List.first(Map.get(names, person, []))`. List.first gives back nil for an empty list. It was called with names = %{\"Ada\" => [\"Addie\"]} and person = \"Alan\".",
            "A copy of the program, printing a line wherever the nil could come from, stopped on line 8 with the same error.\n`nickname` was nil when line 8 ran.\nLine 7 was the last line to set `nickname` before line 8, and it set it to nil.\n`nickname`, called from line 7, ended on line 3, and what it gave back was nil.",
            "Decide what `nickname` should give back on line 3, and whether its callers expect nil. Or check `nickname` is not nil before line 8 uses it.", 8, "if !is_nil(nickname) do\n  IO.puts(\"Hello \" <> nickname)\nend", "" },
        new object[] { "piped.exs", "defmodule Words do\n  def longest(words) do\n    Enum.find(words, fn word -> String.length(word) > 10 end)\n  end\nend\n\nword = Words.longest([\"tree\", \"river\"])\nword |> String.upcase() |> IO.puts()\n", 8, 7, "word is nil on line 8 - it was made nil on line 7",
            "The program stopped on line 8: it passes `word` to `String.upcase`, but `word` is nil there. `word` became nil on line 7: `word = Words.longest([\"tree\", \"river\"])`. `longest` gave back nil on line 3: `Enum.find(words, fn word -> String.length(word) > 10 end)`. Enum.find gives back nil when no item passes its test, unless it is given a default. It was called with words = [\"tree\", \"river\"].",
            "A copy of the program, printing a line wherever the nil could come from, stopped on line 8 with the same error.\n`word` was nil when line 8 ran.\nLine 7 was the last line to set `word` before line 8, and it set it to nil.\n`longest`, called from line 7, ended on line 3, and what it gave back was nil.",
            "Decide what `longest` should give back on line 3, and whether its callers expect nil. Or check `word` is not nil before line 8 uses it.", 8, "if !is_nil(word) do\n  word |> String.upcase() |> IO.puts()\nend", "" },
    ];

    [Theory]
    [MemberData(nameof(Programs))]
    public async Task TheNilIsFollowedBackToWhereItCameFrom(
        string fileName, string code, int crashLine, int introducedLine, string title, string found, string evidence, string whatToDo,
        int fixStart, string fixLines, string causedByRule)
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
        Assert.StartsWith(found, stopped.Explanation);
        Assert.Equal(evidence.Split('\n'), cause.Evidence);
        Assert.Equal(whatToDo, cause.WhatToDo);

        if (fixStart == 0)
        {
            Assert.True(stopped.Fix is null || stopped.Fix.RuleId != "elixir-nil-guard");
        }
        else
        {
            Assert.NotNull(stopped.Fix);
            Assert.Equal(fixStart, stopped.Fix!.StartLine);
            Assert.Equal(fixLines.Split('\n'), stopped.Fix.NewLines);
            Assert.True(stopped.Verified.IsVerified, stopped.Verified.Summary);
        }

        if (causedByRule.Length == 0)
        {
            Assert.Null(stopped.CausedBy);
        }
        else
        {
            var root = report.Findings.Single(finding => finding.Id == stopped.CausedBy?.RootId);
            Assert.Equal(causedByRule, root.RuleId);
        }

        Assert.Equal(code, File.ReadAllText(ProgramPath(fileName)));
    }

    /// <summary>What each name held where it stopped, printed by the copy after each line binding it - top inside the if too, whose block the line it stopped on is in.</summary>
    [Fact]
    public async Task EachNamesValuesAreShownWithTheLineThatGaveThem()
    {
        if (await CheckAsync("timeline.exs", "defmodule Marks do\n  def best(marks) do\n    Enum.max(marks, fn -> nil end)\n  end\nend\n\nmarks = []\nif length(marks) == 0 do\n  top = Marks.best(marks)\n  IO.puts(top + 5)\nend\n") is not { } report) return;

        var stopped = Assert.Single(report.Findings, finding => finding.RootCause is not null);
        Assert.Equal([("marks", (int?)7, "[]"), ("top", (int?)9, "nil")],
            stopped.Timeline.SelectMany(variable => variable.Changes.Select(change => (variable.Name, change.Line, change.Value))));
    }

    /// <summary>
    /// A line reading two maps, either of which could be the nil, a chain of reads, and a library call's result read from:
    /// nothing is said of where the nil came from, and the fix says what to do in the line's own names. Each fix is what
    /// Axiom gave for the program with Elixir 1.20.4.
    /// </summary>
    [Theory]
    [InlineData("two_names.exs", "first = nil\nsecond = %{name: \"Ada\"}\nIO.puts(first.name <> second.name)\n",
        "Line 3 reads from `first` and `second` - Elixir says a map was needed and it was given nil, not which of these held it. Check each is " +
        "not nil before it is read from, or find where it was given nil and give it a map there. Map.get, for one, gives nil for a key the " +
        "map does not have, unless it is given a third argument to give back instead.")]
    [InlineData("chain.exs", "member = %{name: \"Ada\", address: nil}\nIO.puts(member.address.city)\n",
        "Line 2 reads from `member` and `member.address` - Elixir says a map was needed and it was given nil, not which of these held it. " +
        "Check each is not nil before it is read from, or find where it was given nil and give it a map there. Map.get, for one, gives nil " +
        "for a key the map does not have, unless it is given a third argument to give back instead.")]
    [InlineData("map_get_result.exs", "people = %{\"Ada\" => %{age: 36}}\nIO.puts(Map.get(people, \"Bob\").age)\n",
        "Line 2 reads from `people` and what `Map.get` gave back - Elixir says a map was needed and it was given nil, not which of these held " +
        "it. Check each is not nil before it is read from, or find where it was given nil and give it a map there. Map.get, for one, gives " +
        "nil for a key the map does not have, unless it is given a third argument to give back instead.")]
    [InlineData("list_first.exs", "rows = []\nIO.puts(List.first(rows).name)\n",
        "Check what `List.first` gave back is not nil before line 2 reads `name` from it, or find why `List.first` gave back nil.")]
    public async Task ALineThatDoesNotSayWhereTheNilCameFromIsNotFollowedAndItsFixUsesTheLinesNames(string fileName, string code, string fix)
    {
        if (await CheckAsync(fileName, code) is not { } report) return;

        var stopped = Assert.Single(report.Findings, finding => finding.RuleId == "BadMapError");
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
            output.WriteLine($"[{each.RuleId}] {each.Line}: {each.Title} :: {each.Found} :: {each.Fix?.StartLine} {string.Join("|", each.Fix?.NewLines ?? [])}");

        return report;
    }
}
