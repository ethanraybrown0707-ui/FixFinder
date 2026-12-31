using FixFinder.Core.Analysis.Checks;
using FixFinder.Core.Analysis.Frontends;
using FixFinder.Core.Analysis.Ir;

namespace FixFinder.Tests;

/// <summary>Bash read by Axiom's own reader into the shared IR: what it reads and what it does not, and what a script's pieces become.</summary>
public class BashFrontendTests : IDisposable
{
    private readonly TempFolder _temp = new();

    public void Dispose()
    {
        _temp.Dispose();
        GC.SuppressFinalize(this);
    }

    private async Task<IrProgram> ReadAsync(params (string File, string Code)[] files)
    {
        var paths = new List<string>();
        foreach (var (file, code) in files)
        {
            paths.Add(Path.Combine(_temp.Path, file));
            await File.WriteAllTextAsync(paths[^1], code.ReplaceLineEndings("\n") + "\n");
        }

        return await BashFrontend.ReadAsync(paths);
    }

    private async Task<IrFunction> FunctionAsync(string code, string name)
    {
        var program = await ReadAsync(("script.sh", code));
        Assert.Empty(program.Problems);
        return program.AllFunctions.Single(function => function.Name == name);
    }

    private static IEnumerable<T> Parts<T>(IrFunction function) where T : Expr =>
        IrWalk.Statements(function.Body).SelectMany(IrWalk.Expressions).SelectMany(IrWalk.Within).OfType<T>();

    public static TheoryData<string> Read => BashShapes.Read;

    public static TheoryData<string> Refused => BashShapes.Refused;

    [Theory]
    [MemberData(nameof(Read))]
    public async Task WhatBashReadsIsReadAndGoneThroughByEveryCheck(string code)
    {
        var program = await ReadAsync(("script.sh", code));

        Assert.Empty(program.Problems);
        AbstractChecks.Run(program, new SourceText());
    }

    /// <summary>What Bash does not read is said to be unread, and the script beside it is read all the same.</summary>
    [Theory]
    [MemberData(nameof(Refused))]
    public async Task WhatBashDoesNotReadIsNamed(string code)
    {
        var program = await ReadAsync(("broken.sh", code), ("whole.sh", "whole() { echo 1; }"));

        Assert.Contains("broken.sh", Assert.Single(program.Problems).ToString(), StringComparison.Ordinal);
        Assert.Contains(program.AllFunctions, function => function.Name == "whole");
    }

    /// <summary>A function names what it is given in no brackets: it reads $1 and $2, which are its parameters.</summary>
    [Fact]
    public async Task WhatAFunctionReadsOfWhatItIsGivenAreItsParameters()
    {
        var average = await FunctionAsync("average() {\n  local total=$1 count=$2\n  echo $(( total / count ))\n}\naverage 10 2", "average");

        Assert.Equal(["$1", "$2"], average.Parameters.Select(parameter => parameter.Name).Where(name => name is "$1" or "$2"));
        Assert.Contains(Parts<Binary>(average), sum => sum.Operator is BinaryOperator.Divide or BinaryOperator.FloorDivide);
    }

    /// <summary>[ asks whether two are the same number with -eq, and whether they are the same text with =.</summary>
    [Theory]
    [InlineData("[ \"$1\" -eq 5 ]", BinaryOperator.Equal, false)]
    [InlineData("[ \"$1\" = 5 ]", BinaryOperator.Equal, true)]
    [InlineData("[ \"$1\" -lt 5 ]", BinaryOperator.Less, false)]
    [InlineData("(( $1 >= 5 ))", BinaryOperator.GreaterOrEqual, false)]
    [InlineData("[[ $1 != 5 ]]", BinaryOperator.NotEqual, true)]
    public async Task ATestAsksOfNumbersOrOfText(string test, BinaryOperator sign, bool asText)
    {
        var asked = await FunctionAsync($"asked() {{ if {test}; then echo yes; fi; }}\nasked 5", "asked");

        var comparison = Assert.Single(Parts<Binary>(asked), each => each.Operator == sign);
        Assert.Equal(asText, comparison.Strict);
    }

    /// <summary>A function of a script brought in is not followed into: it may do anything, so nothing is claimed of what it leaves.</summary>
    [Fact]
    public async Task AFunctionOfAScriptBroughtInMayDoAnything()
    {
        var program = await ReadAsync(("stats.sh", "average() { echo $(( $1 / $2 )); }"), ("main.sh", "source ./stats.sh\naverage 10 2"));

        Assert.Empty(program.Problems);
        Assert.Contains(program.AllFunctions, function => function.Name == "average");
        Assert.Contains(program.AllFunctions.SelectMany(Parts<Opaque>), part => part.What == BashForms.CommandFromElsewhere);
    }
}
