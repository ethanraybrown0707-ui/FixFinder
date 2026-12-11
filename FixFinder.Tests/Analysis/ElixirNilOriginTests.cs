using FixFinder.Core.Analysis.Dynamic;

namespace FixFinder.Tests;

/// <summary>
/// Reading what held an Elixir program's nil from its error and the line it stopped on, and how the copy that follows it
/// reads Elixir's lines: which open or end a block, which begin another branch, which are a value a function gives back.
/// The errors are as Elixir 1.20.4 printed them.
/// </summary>
public class ElixirNilOriginTests
{
    private const string MapNil = "** (BadMapError) expected a map, got:\n\n    nil\n";
    private const string Arguments = "** (FunctionClauseError) no function clause matching in String.upcase/2\n\n    The following arguments were given to String.upcase/2:\n\n        # 1\n        nil\n\n        # 2\n        :default\n";
    private const string EnumNil = "** (Protocol.UndefinedError) protocol Enumerable not implemented for Atom\n\nGot value:\n\n    nil\n";

    /// <summary>The error's type, its first line, all it printed, the line it stopped on, what the line did and what held nil.</summary>
    [Theory]
    [InlineData("BadMapError", "expected a map, got:", MapNil, "IO.puts(String.upcase(member.name))", "reads `name` from {0}", "member", null)]
    [InlineData("BadMapError", "expected a map, got:", MapNil, "age = Map.get(member, :age)", "passes {0} to `Map.get`", "member", null)]
    [InlineData("BadMapError", "expected a map, got:", MapNil, "IO.puts(Team.find_member(members, \"Grace\").age)", "reads `age` from {0}", null, "find_member")]
    [InlineData("ArithmeticError", "bad argument in arithmetic expression: nil + 1", "", "IO.puts(age + 1)", "uses {0} in a `+`", "age", null)]
    [InlineData("ArithmeticError", "bad argument in arithmetic expression: 10 - nil", "", "IO.puts(10 - left)", "uses {0} in a `-`", "left", null)]
    [InlineData("FunctionClauseError", "no function clause matching in String.upcase/2", Arguments, "IO.puts(String.upcase(grade))", "passes {0} to `String.upcase`", "grade", null)]
    [InlineData("FunctionClauseError", "no function clause matching in String.upcase/2", Arguments, "word |> String.upcase() |> IO.puts()", "passes {0} to `String.upcase`", "word", null)]
    [InlineData("Protocol.UndefinedError", "protocol Enumerable not implemented for Atom", EnumNil, "Enum.each(students, fn student -> IO.puts(student) end)", "passes {0} to `Enum.each`", "students", null)]
    [InlineData("Protocol.UndefinedError", "protocol Enumerable not implemented for Atom", EnumNil, "for name <- names do", "goes through {0} with `for`", "names", null)]
    [InlineData("ArgumentError", "construction of binary failed: segment 2 of type 'binary': expected a binary but got: nil", "", "IO.puts(\"Hello \" <> nickname)", "joins {0} to text with `<>`", "nickname", null)]
    public void TheOneNameTheErrorFitsHeldTheNil(string type, string message, string rawText, string line, string doing, string? name, string? calledFunction)
    {
        Assert.Equal((doing, name, calledFunction), ElixirNilOrigin.Read(type, message, rawText, line));
    }

    /// <summary>Two names that could each hold it, a chain of reads, nil on both sides, a value that is not nil, or an error that says nothing of nil.</summary>
    [Theory]
    [InlineData("BadMapError", "expected a map, got:", MapNil, "IO.puts(first.name <> second.name)")]
    [InlineData("BadMapError", "expected a map, got:", MapNil, "IO.puts(member.address.city)")]
    [InlineData("BadMapError", "expected a map, got:", "** (BadMapError) expected a map, got:\n\n    5\n", "IO.puts(member.name)")]
    [InlineData("ArithmeticError", "bad argument in arithmetic expression: nil + nil", "", "IO.puts(left + right)")]
    [InlineData("ArithmeticError", "bad argument in arithmetic expression: nil + 1", "", "IO.puts(total + count + 1)")]
    [InlineData("KeyError", "key :name not found in: %{age: 36}", "", "IO.puts(member.name)")]
    public void ALineThatDoesNotSayWhichNameHeldTheNilSaysNothing(string type, string message, string rawText, string line)
    {
        Assert.Null(ElixirNilOrigin.Read(type, message, rawText, line));
    }

    /// <summary>A do and a fn each open a block and an end closes one - not do:, a block written on one line.</summary>
    [Theory]
    [InlineData("  def find(members, name) do", 1)]
    [InlineData("    Enum.find(members, fn member -> member.name == name end)", 0)]
    [InlineData("    if ready, do: 1, else: 2", 0)]
    [InlineData("  end", -1)]
    [InlineData("    Enum.each(list, fn item ->", 1)]
    [InlineData("    end)", -1)]
    public void EachDoAndFnOpensABlockAndEachEndClosesOne(string masked, int opened)
    {
        Assert.Equal(opened, ElixirNilOrigin.Dialect.BlocksOpened(masked));
    }

    /// <summary>A function's last line is a value it gives back when it is a value alone - not end, a clause, a line going on from the one above, nor one opening a block.</summary>
    [Theory]
    [InlineData("    Enum.find(members, fn member -> member.name == name end)", true)]
    [InlineData("    found", true)]
    [InlineData("    Map.get(stock, item)", true)]
    [InlineData("    end", false)]
    [InlineData("      nil -> \"none\"", false)]
    [InlineData("    |> Enum.find(fn word -> word == wanted end)", false)]
    [InlineData("    if ready do", false)]
    [InlineData("    else", false)]
    public void ALastLineIsGivenBackWhenItIsAValueAlone(string masked, bool givesBack)
    {
        Assert.Equal(givesBack, ElixirNilOrigin.Dialect.LastLineGivesBack(masked));
    }

    /// <summary>else, rescue and a clause of its own begin another branch, whose names are its own - not a line whose fn has an arrow inside brackets.</summary>
    [Theory]
    [InlineData("    else", true)]
    [InlineData("    rescue", true)]
    [InlineData("      {:ok, value} ->", true)]
    [InlineData("    Enum.map(list, fn x -> x * 2 end)", false)]
    [InlineData("    found = nil", false)]
    public void ElseAndAClauseBeginAnotherBranch(string masked, bool another)
    {
        Assert.Equal(another, ElixirNilOrigin.Dialect.StartsAnotherBranch(masked));
    }

    /// <summary>def and defp ending on do, with their parameters that are names alone; not a def written on one line with do:.</summary>
    [Fact]
    public void FunctionsAreReadFromDefToTheirEnd()
    {
        string[] masked =
        [
            "defmodule Team do",
            "  def find_member(members, name \\\\ \"\") do",
            "    Enum.find(members, fn member -> member.name == name end)",
            "  end",
            "",
            "  defp count(%{items: items}, _unused) when is_list(items) do",
            "    length(items)",
            "  end",
            "",
            "  def short(x), do: x",
            "end",
        ];

        var functions = ElixirNilOrigin.Dialect.Functions(masked).ToList();

        Assert.Equal([("find_member", 2, 4), ("count", 6, 8)], functions.Select(function => (function.Name, function.Header, function.End)));
        Assert.Equal(["members", "name"], functions[0].Parameters.Select(parameter => parameter.Name));
        Assert.Empty(functions[1].Parameters);
    }
}
