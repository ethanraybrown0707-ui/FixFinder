using FixFinder.Core.Analysis.Dynamic;

namespace FixFinder.Tests;

/// <summary>In which files a function can be called with the values worked out to break it, and so again with a fix.</summary>
public class CalledAgainTests
{
    [Theory]
    [InlineData("marks.py", true)]
    [InlineData("Marks.java", true)]
    [InlineData("marks.go", true)]
    [InlineData("marks.js", true)]
    [InlineData("marks.ps1", true)]
    [InlineData("marks.rs", true)]
    [InlineData("marks.php", true)]
    [InlineData("marks.c", false)]
    [InlineData("Marks.cs", false)]
    [InlineData("marks.rb", false)]
    public void AFunctionIsCalledAgainOnlyInALanguageAxiomCallsFunctionsIn(string file, bool called) => Assert.Equal(called, CalledAgain.CanBeIn(file));
}
