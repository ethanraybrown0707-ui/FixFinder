using FixFinder.Core.Analysis.Frontends;
using FixFinder.Core.Analysis.Ir;

namespace FixFinder.Tests;

/// <summary>PowerShell read by its own parser into the shared IR: what each piece of a script becomes, as Windows PowerShell 5.1 runs it.</summary>
public class PowerShellFrontendTests : IDisposable
{
    private readonly TempFolder _temp = new();

    public void Dispose()
    {
        _temp.Dispose();
        GC.SuppressFinalize(this);
    }

    private async Task<IrProgram?> Read(string code)
    {
        if (PowerShellFrontend.FindPowerShell() is not { } powerShell) return null;

        var path = Path.Combine(_temp.Path, "app.ps1");
        await File.WriteAllTextAsync(path, code.ReplaceLineEndings("\n"));
        return await PowerShellFrontend.ReadAsync([path], powerShell);
    }

    [Fact]
    public async Task AFunctionsParametersAreReadWithTheirTypes()
    {
        if (await Read("function Get-Grade([int]$Mark, [string]$Name = 'nobody', $Notes) { $Mark }\n") is not { } program) return;

        var grade = program.AllFunctions.Single(function => function.Name == "Get-Grade");
        Assert.Equal(["$Mark: int", "$Name: string"], grade.Parameters.Take(2).Select(parameter => $"{parameter.Name}: {parameter.Type}"));
        Assert.Equal("$Notes", grade.Parameters[2].Name);
        Assert.NotNull(grade.Parameters[1].Default);
    }

    /// <summary>$Total, $TOTAL and $total are one variable, and Get-Area and get-area one function.</summary>
    [Fact]
    public async Task NamesInOtherLettersAreTheSameName()
    {
        if (await Read("function Get-Area($Width) { $WIDTH * $width }\n$Size = get-area 3\n$SIZE\n") is not { } program) return;

        var body = program.AllFunctions.Single(function => function.Name == "Get-Area").Body;
        var product = Assert.Single(IrWalk.Statements(body).SelectMany(IrWalk.Expressions).SelectMany(IrWalk.Within).OfType<Binary>());
        Assert.Equal(["$Width", "$Width"], IrWalk.Names(product));

        var script = program.AllFunctions.Single(function => function.Name == IrFunction.ModuleBody);
        var call = Assert.Single(IrWalk.Statements(script.Body).SelectMany(IrWalk.Expressions).SelectMany(IrWalk.Within).OfType<Call>());
        Assert.Equal("Get-Area", call.CalleeName);
    }

    /// <summary>A call's arguments are put with the parameters they are for: by name, by the start of a name, and by place among the rest.</summary>
    [Theory]
    [InlineData("Show-Size 3 4")]
    [InlineData("Show-Size -Height 4 -Width 3")]
    [InlineData("Show-Size -He 4 3")]
    [InlineData("Show-Size -Width:3 4")]
    public async Task ArgumentsAreGivenToTheParametersPowerShellGivesThemTo(string call)
    {
        if (await Read($"function Show-Size($Width, $Height) {{ $Width * $Height }}\n{call}\n") is not { } program) return;

        var script = program.AllFunctions.Single(function => function.Name == IrFunction.ModuleBody);
        var read = Assert.Single(IrWalk.Statements(script.Body).SelectMany(IrWalk.Expressions).SelectMany(IrWalk.Within).OfType<Call>());
        Assert.Equal(["$Height=4", "$Width=3"], read.Arguments.Select(argument => $"{argument.Name}={IrText.Of(argument.Value)}").Order(StringComparer.Ordinal));
    }

    /// <summary>A script PowerShell cannot read says so, and nothing is made up of what is in it.</summary>
    [Fact]
    public async Task AScriptPowerShellCannotReadIsAProblem()
    {
        if (await Read("function Broken( {\n") is not { } program) return;

        Assert.StartsWith("app.ps1: ", Assert.Single(program.Problems), StringComparison.Ordinal);
        Assert.Empty(program.AllFunctions);
    }

    /// <summary>Each expression is said as the script wrote it, not as Axiom's own form would write it.</summary>
    [Theory]
    [InlineData("$mark -gt 40 -and $mark -lt 70")]
    [InlineData("[int]$mark")]
    [InlineData("Get-Area 3 4")]
    [InlineData("$marks[0, 2]")]
    public async Task AnExpressionIsSaidAsItWasWritten(string written)
    {
        if (await Read($"function Get-Area($a, $b) {{ $a * $b }}\n$kept = {written}\n") is not { } program) return;

        var script = program.AllFunctions.Single(function => function.Name == IrFunction.ModuleBody);
        Assert.Contains(IrWalk.Statements(script.Body).SelectMany(IrWalk.Expressions).SelectMany(IrWalk.Within), expression => IrText.AsWritten(expression) == written);
    }
}
