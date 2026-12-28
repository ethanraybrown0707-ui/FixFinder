using System.Text.RegularExpressions;
using FixFinder.Core;
using FixFinder.Core.Checking;
using FixFinder.Core.Engine;
using FixFinder.Core.PreciseFixes.Rules;

namespace FixFinder.Tests;

/// <summary>
/// The table of what Axiom does for each language: worked out from the code that does each step, so the README, which shows
/// it, has to say what the code does - and the steps it asks have to give it the same answer they act on.
/// </summary>
public class LanguageCapabilitiesTests
{
    private static string Repository()
    {
        for (var folder = new DirectoryInfo(AppContext.BaseDirectory); folder is not null; folder = folder.Parent)
            if (File.Exists(Path.Combine(folder.FullName, "README.md")) && Directory.Exists(Path.Combine(folder.FullName, "FixFinder.Core")))
                return folder.FullName;
        throw new DirectoryNotFoundException("No README.md above " + AppContext.BaseDirectory);
    }

    private static IReadOnlyList<string> CellsOf(string language) =>
        LanguageCapabilities.Rows().Single(row => row.Language == language).Cells;

    private static string CellOf(string language, string heading) =>
        CellsOf(language)[LanguageCapabilities.Columns.ToList().FindIndex(column => column.Heading == heading)];

    /// <summary>The README shows the table as the code works it out, line for line, so neither can change without the other.</summary>
    [Fact]
    public void TheReadmeShowsTheTableTheCodeWorksOut()
    {
        var readme = File.ReadAllText(Path.Combine(Repository(), "README.md")).Replace("\r\n", "\n");
        var table = string.Join("\n", LanguageCapabilities.MarkdownTable());

        Assert.Contains("\n" + table + "\n", readme);
    }

    /// <summary>Every language Axiom reads has a row of its own, under its own name, with a cell for each column.</summary>
    [Fact]
    public void EveryLanguageAxiomReadsHasARow()
    {
        var rows = LanguageCapabilities.Rows();

        Assert.Equal(CodeLanguage.All.Where(language => !language.IsAny).Select(language => language.Name), rows.Select(row => row.Language));
        Assert.All(rows, row => Assert.Equal(LanguageCapabilities.Columns.Count, row.Cells.Count));
        Assert.All(rows.SelectMany(row => row.Cells), cell => Assert.False(string.IsNullOrWhiteSpace(cell)));
    }

    /// <summary>
    /// A language that is only read - a page, a stylesheet, a component a build tool turns into JavaScript - gets none of the
    /// steps that run a program, whatever its extension.
    /// </summary>
    [Theory]
    [InlineData("HTML")]
    [InlineData("CSS")]
    [InlineData("SCSS")]
    [InlineData("JSX")]
    [InlineData("Vue")]
    public void ALanguageThatIsOnlyReadIsRunByNoStep(string language)
    {
        foreach (var heading in new[] { "Built and run", "Shown by running", "Missing value followed back", "What if nothing" })
            Assert.Equal("no", CellOf(language, heading));
    }

    /// <summary>Each cell is the answer of the step itself, as these places in the code decide it.</summary>
    [Fact]
    public void EachCellIsTheAnswerOfTheStepItself()
    {
        // Only a Python file and a Java one are read in parts.
        Assert.Equal(["Python", "Java"], LanguageCapabilities.Rows().Where(row => CellOf(row.Language, "Read in parts") != "no").Select(row => row.Language));
        // The C follower reads C++'s files too, with C++'s own way of writing functions and types.
        Assert.Equal("yes", CellOf("C", "Missing value followed back"));
        Assert.Equal("yes", CellOf("C++", "Missing value followed back"));
        // TypeScript is run by Node.js, so its crash is followed back as JavaScript's is - but no parser reads it into Axiom's form.
        Assert.Equal("yes", CellOf("TypeScript", "Missing value followed back"));
        Assert.Equal("no", CellOf("TypeScript", "Axiom's own form"));
        // JavaScript's failing inputs are run in a .js or .cjs file, not an .mjs.
        Assert.Equal(".js, .cjs", CellOf("JavaScript", "Shown by running"));
        // Python's what-if is its own, and a Python program read into Axiom's form is asked.
        Assert.Equal("yes", CellOf("Python", "What if nothing"));
        // C++'s copy is written as C's is, in every kind of C++ file Axiom runs.
        Assert.Equal("yes", CellOf("C++", "What if nothing"));
        // The copies of the languages with no return rename the function; Fortran's is not written.
        Assert.Equal("yes", CellOf("Elixir", "What if nothing"));
        Assert.Equal("yes", CellOf("Erlang", "What if nothing"));
        Assert.Equal("yes", CellOf("OCaml", "What if nothing"));
        Assert.Equal("yes", CellOf("F#", "What if nothing"));
        Assert.Equal("no", CellOf("Fortran", "What if nothing"));
    }

    /// <summary>
    /// Every follower <c>TraceMissingValueAsync</c> chooses by the parser that read the crash is one
    /// <see cref="ProgramChecker.FollowsMissingValueIn"/> lets through - so a follower added to the one and not the other fails here.
    /// </summary>
    [Fact]
    public void EveryFollowerOfAMissingValueIsLetThrough()
    {
        var checker = File.ReadAllText(Path.Combine(Repository(), "FixFinder.Core", "Checking", "ProgramChecker.cs"));
        var choosing = checker[checker.IndexOf("followed = error.LanguageId switch", StringComparison.Ordinal)..];
        choosing = choosing[..choosing.IndexOf("_ => null", StringComparison.Ordinal)];
        var followed = Regex.Matches(choosing, "\"(?<parser>[a-z]+)\" => await Follow").Select(match => match.Groups["parser"].Value).ToList();

        Assert.Equal(18, followed.Count);
        Assert.All(followed, parser => Assert.True(ProgramChecker.FollowsMissingValueIn(parser, "program.c"), parser));
        Assert.False(ProgramChecker.FollowsMissingValueIn("generic", "program.c"));
        Assert.True(ProgramChecker.FollowsMissingValueIn("gcc", "program.cpp"));
        Assert.False(ProgramChecker.FollowsMissingValueIn("gcc", "program.h"));
    }

    /// <summary>`axiom --languages` prints a line for every language, and what each column says, and ends with nothing wrong.</summary>
    [Fact]
    public async Task TheCommandLineListsWhatEachLanguageGets()
    {
        var output = new StringWriter();
        var errors = new StringWriter();

        var exitCode = await CommandLine.RunAsync(["--languages"], output, errors);

        Assert.Equal(0, exitCode);
        Assert.Equal("", errors.ToString());
        var lines = output.ToString().Replace("\r\n", "\n").Split('\n');
        Assert.StartsWith($"What Axiom does for each of the {CodeLanguage.All.Count - 1} languages it reads", lines[0]);
        Assert.All(CodeLanguage.All.Where(language => !language.IsAny), language => Assert.Contains(lines, line => line.StartsWith(language.Name + " ", StringComparison.Ordinal)));
        Assert.All(LanguageCapabilities.Columns, column => Assert.Contains($"  {column.Heading}: {column.Meaning}.", lines));
    }

    /// <summary>
    /// Every language the rule catalogue names is one Axiom reads, under the name it gives it, or "other files" - so no rule is
    /// counted under a name nothing else uses.
    /// </summary>
    [Fact]
    public void TheRuleCatalogueNamesOnlyLanguagesAxiomReads()
    {
        var names = CodeLanguage.All.Select(language => language.Name).Append("other files").ToHashSet(StringComparer.Ordinal);

        Assert.Empty(FixRuleRegistry.Catalogue.SelectMany(entry => entry.Metadata.Languages).Where(language => !names.Contains(language)).Distinct());
    }
}
