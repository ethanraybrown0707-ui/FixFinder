using FixFinder.Core.Analysis.Checks;
using FixFinder.Core.Analysis.Frontends;

namespace FixFinder.Tests;

/// <summary>Swift read by Axiom's own reader: what it reads, and what it says it does not.</summary>
public class SwiftFrontendTests
{
    /// <summary>A file with every shape the language has, which Swift 6.4.4 builds without an error.</summary>
    [Fact]
    public async Task EveryShapeIsReadAndGoneThroughByEveryCheck()
    {
        var program = await SwiftFrontend.ReadAsync([Path.Combine(SwiftSamples.Root, "Shapes", "shapes.swift")]);

        Assert.Empty(program.Problems);
        Assert.NotEmpty(program.AllFunctions);
        AbstractChecks.Run(program, new SourceText());
    }

    /// <summary>A file Swift does not read is said to be unread, and the file beside it is read all the same.</summary>
    [Theory]
    [InlineData("func broken( {\n}\n")]
    [InlineData("let total = 3 +\n")]
    [InlineData("struct Box {\n    let width: Int\n")]
    public async Task WhatSwiftDoesNotReadIsNamed(string code)
    {
        using var folder = new TempFolder();
        var (broken, whole) = (Path.Combine(folder.Path, "broken.swift"), Path.Combine(folder.Path, "whole.swift"));
        await File.WriteAllTextAsync(broken, code);
        await File.WriteAllTextAsync(whole, "func whole() -> Int { 1 }\n");

        var program = await SwiftFrontend.ReadAsync([broken, whole]);

        Assert.Contains("broken.swift", Assert.Single(program.Problems), StringComparison.Ordinal);
        Assert.Contains(program.AllFunctions, function => function.Name == "whole");
    }

    /// <summary>What an extension adds to a type is part of that type, whichever file it is in.</summary>
    [Fact]
    public async Task WhatAnExtensionAddsIsPartOfItsType()
    {
        using var folder = new TempFolder();
        var (type, added) = (Path.Combine(folder.Path, "Account.swift"), Path.Combine(folder.Path, "More.swift"));
        await File.WriteAllTextAsync(type, "struct Account {\n    var total = 0\n}\n");
        await File.WriteAllTextAsync(added, "extension Account {\n    mutating func add(_ amount: Int) { total += amount }\n}\n");

        var program = await SwiftFrontend.ReadAsync([type, added]);

        Assert.Empty(program.Problems);
        Assert.Contains(Assert.Single(program.Classes, each => each.Name == "Account").Methods, method => method.Name == "add");
    }
}
