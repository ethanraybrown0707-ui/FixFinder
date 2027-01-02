namespace FixFinder.Tests;

/// <summary>A test of something only Windows has - a registry, a batch file, a program of Windows' own - which is skipped elsewhere, and says so.</summary>
public sealed class FactOnWindowsAttribute : FactAttribute
{
    public FactOnWindowsAttribute(string what)
    {
        if (!OperatingSystem.IsWindows()) Skip = $"Only on Windows: {what}.";
    }
}

/// <summary>The same, for a test with rows.</summary>
public sealed class TheoryOnWindowsAttribute : TheoryAttribute
{
    public TheoryOnWindowsAttribute(string what)
    {
        if (!OperatingSystem.IsWindows()) Skip = $"Only on Windows: {what}.";
    }
}
