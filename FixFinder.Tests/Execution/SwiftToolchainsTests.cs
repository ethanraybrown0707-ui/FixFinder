using FixFinder.Core.Execution;

namespace FixFinder.Tests;

/// <summary>Where a Swift compiler is found, and what it is told of - in folders laid out as swift.org's installer lays them out.</summary>
public class SwiftToolchainsTests : IDisposable
{
    private readonly TempFolder _temp = new();

    public void Dispose()
    {
        _temp.Dispose();
        GC.SuppressFinalize(this);
    }

    private string Swift => Path.Combine(_temp.Path, "Programs", "Swift");

    private static readonly string Compiler = OperatingSystem.IsWindows() ? "swiftc.exe" : "swiftc";

    private string Install(string folder)
    {
        var compiler = Path.Combine(Swift, "Toolchains", folder, "usr", "bin", Compiler);
        Write(compiler, "");
        return compiler;
    }

    private static void Write(string path, string text)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
    }

    private SwiftToolchains.Swiftc? Found(string? onPath = null, string? sdkRoot = null, string path = "", string? says = "Swift version 6.4.4 (swift-6.4.4-RELEASE)")
    {
        using var looking = SwiftToolchains.LookingIn(new SwiftToolchains.Places([Path.Combine(_temp.Path, "Programs")],
            name => name switch { "SDKROOT" => sdkRoot, "PATH" => path, _ => null }, name => name == "swiftc" ? onPath : null, _ => says));
        return SwiftToolchains.Usual;
    }

    [Fact]
    public void WithoutACompilerThereIsNone() => Assert.Null(Found());

    [Fact]
    public void TheOneOnPathComesBeforeAnInstalledOne()
    {
        Install("6.4.4+Asserts");
        var onPath = Path.Combine(_temp.Path, "elsewhere", Compiler);
        Write(onPath, "");

        Assert.Equal((onPath, "Swift 6.4.4 (on PATH)"), Found(onPath) is { } found ? (found.Program, found.Description) : default);
    }

    /// <summary>6.10 is newer than 6.9, though it comes before it as text.</summary>
    [Fact]
    public void OfSeveralInstalledTheNewestIsUsed()
    {
        Install("6.9.1+Asserts");
        var newest = Install("6.10.0+Asserts");
        Install("5.10.1+Asserts");

        Assert.Equal(newest, Found()?.Program);
    }

    /// <summary>One that does not say which Swift it is - a file that only has the name - is not one.</summary>
    [Theory]
    [InlineData(null)]
    [InlineData("Microsoft Windows")]
    public void OneThatDoesNotSayItsVersionIsPassedOver(string? says)
    {
        Install("6.4.4+Asserts");
        Assert.Null(Found(says: says));
    }

    /// <summary>A program that was open when Swift was installed has not been told where its SDK and runtime are: they are found beside the compiler.</summary>
    [Fact]
    public void WhatThisProgramWasNotToldOfIsFoundBesideTheCompiler()
    {
        Install("6.4.4+Asserts");
        var sdk = Path.Combine(Swift, "Platforms", "6.4.4", "Windows.platform", "Developer", "SDKs", "Windows.sdk");
        var runtime = Path.Combine(Swift, "Runtimes", "6.4.4", "usr", "bin");
        Directory.CreateDirectory(sdk);
        Directory.CreateDirectory(runtime);

        var untold = Found(path: @"C:\Windows")!.Environment;
        Assert.Equal(sdk, untold["SDKROOT"]);
        Assert.StartsWith(runtime + Path.PathSeparator, untold["PATH"], StringComparison.Ordinal);
        Assert.EndsWith(Path.PathSeparator + @"C:\Windows", untold["PATH"], StringComparison.Ordinal);

        Assert.Empty(Found(sdkRoot: sdk, path: runtime)!.Environment);
    }
}
