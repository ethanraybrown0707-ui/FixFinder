using System.Text.RegularExpressions;
using FixFinder.Core;
using FixFinder.Core.Checking;
using FixFinder.Core.Checking.Guides;
using FixFinder.Core.Engine;
using FixFinder.Core.Logic;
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
        // TypeScript is run by Node.js, and read as the JavaScript it runs: everything done for JavaScript is done for it.
        Assert.Equal(CellsOf("JavaScript"), CellsOf("TypeScript"));
        Assert.Equal("yes", CellOf("TypeScript", "Axiom's own form"));
        Assert.Equal("yes", CellOf("TypeScript", "Shown by running"));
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

        Assert.Equal(19, followed.Count);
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
    /// The README's table of how much is checked, and the totals it gives after it, are what the code holds: each language's fix rules by
    /// the start of their ids, the logic checks that read a file of it, and the guides written for its own errors.
    /// </summary>
    [Fact]
    public void TheReadmesCountsAreTheCodes()
    {
        var readme = File.ReadAllText(Path.Combine(Repository(), "README.md")).Replace("\r\n", "\n");
        var rules = FixRuleRegistry.Catalogue.Where(entry => entry.Kind == FixRuleRegistry.ErrorRule).Select(entry => entry.Metadata.RuleId).Distinct(StringComparer.Ordinal).ToList();
        var checks = LogicPatterns.All.ToList();
        int ChecksOf(params string[] files) => checks.Count(check => files.Any(check.Extensions.Contains));

        (string Language, string[] Rules, string[] Files, int Guides)[] table =
        [
            ("Python", ["python"], [".py"], PythonGuides.All.Count), ("Java", ["java"], [".java"], JavaGuides.All.Count),
            ("C#", ["csharp"], [".cs"], CSharpGuides.All.Count), ("C", ["c"], [".c"], NativeGuides.All.Count), ("C++", ["cpp"], [".cpp"], NativeGuides.All.Count),
            ("JavaScript", ["js"], [".js"], JavaScriptGuides.All.Count), ("Go", ["go"], [".go"], GoGuides.All.Count), ("Scala", ["scala"], [".scala"], ScalaGuides.All.Count),
            ("Kotlin", ["kotlin"], [".kt"], KotlinFormGuides.All.Count + KotlinGuides.All.Count), ("OCaml", ["ocaml"], [".ml"], OCamlGuides.All.Count),
            ("Swift", ["swift"], [".swift"], SwiftGuides.All.Count),
            ("SQL", ["sql"], [".sql"], SqlGuides.All.Count),
            ("Rust", ["rust"], [".rs"], RustGuides.All.Count), ("Ruby", ["ruby"], [".rb"], RubyGuides.All.Count), ("PHP", ["php"], [".php"], PhpGuides.All.Count),
            ("Lua", ["lua"], [".lua"], LuaGuides.All.Count), ("Perl", ["perl"], [".pl"], PerlGuides.All.Count), ("Dart", ["dart"], [".dart"], DartGuides.All.Count),
            ("Fortran", ["fortran"], [".f90"], FortranGuides.All.Count), ("PowerShell", ["powershell"], [".ps1"], PowerShellGuides.All.Count),
            ("Bash", ["bash"], [".sh"], BashGuides.All.Count), ("Elixir", ["elixir"], [".exs"], ElixirGuides.All.Count), ("Erlang", ["erlang"], [".erl"], ErlangGuides.All.Count),
            ("F#", ["fsharp"], [".fsx"], FSharpGuides.All.Count), ("TypeScript", ["js", "ts"], [".js", ".ts"], TypeScriptGuides.All.Count),
        ];

        Assert.Equal(CodeLanguage.All.Where(language => language is { IsAny: false, IsOnlyRead: false }).Select(language => language.Name).Order(StringComparer.Ordinal), table.Select(row => row.Language).Order(StringComparer.Ordinal));
        Assert.All(table, row => Assert.Contains($"\n| {row.Language} | {rules.Count(rule => row.Rules.Contains(rule.Split('-')[0]))} | {ChecksOf(row.Files)} | {row.Guides} |\n", readme, StringComparison.Ordinal));

        var onlyPages = FixRuleRegistry.Catalogue.Where(entry => entry.Kind == FixRuleRegistry.LogicCheck).Count(entry => entry.Metadata.Languages.All(language => language is "HTML" or "CSS" or "SCSS" or "JSX" or "Vue"));
        Assert.Contains($"from {rules.Count} fix rules across the languages", readme, StringComparison.Ordinal);
        Assert.Contains($"with {checks.Count:N0} logic checks, each written for one language or several", readme, StringComparison.Ordinal);
        Assert.Contains($"and {onlyPages} read only a web page's HTML", readme, StringComparison.Ordinal);
        Assert.Contains($"JavaScript's {ChecksOf(".js")} logic checks read it too", readme, StringComparison.Ordinal);
    }

    /// <summary>The hundred languages are the ones they were fixed as, in their five groups, none twice.</summary>
    [Fact]
    public void TheHundredLanguagesAreFixed()
    {
        var targets = LanguageInventory.Targets;

        Assert.Equal(Enumerable.Range(1, 100), targets.Select(target => target.Number));
        Assert.Equal(100, targets.Select(target => target.Name).Distinct(StringComparer.OrdinalIgnoreCase).Count());
        Assert.Equal([15, 20, 25, 20, 20], targets.GroupBy(target => target.Tier).OrderBy(tier => tier.Key).Select(tier => tier.Count()));
        Assert.Equal((36, "ABAP"), (targets[35].Number, targets[35].Name));
        Assert.Equal((61, "Ladder Logic"), (targets[60].Number, targets[60].Name));
        Assert.Equal((81, "ML"), (targets[80].Number, targets[80].Name));
        Assert.Equal((100, "Scratch"), (targets[99].Number, targets[99].Name));
    }

    /// <summary>
    /// Every language Axiom runs is one of the hundred, and is said to be read; a dialect of one it reads is not - Caml is not
    /// OCaml, nor JScript JavaScript.
    /// </summary>
    [Fact]
    public void OnlyWhatAxiomReadsIsSaidToBeReadOfTheHundred()
    {
        Assert.Equal(
            CodeLanguage.All.Where(language => language is { IsAny: false, IsOnlyRead: false }).Select(language => language.Name).Order(StringComparer.Ordinal),
            LanguageInventory.Read.Select(target => target.Name).Order(StringComparer.Ordinal));
        foreach (var dialect in new[] { "Caml", "JScript", "C++/CLI", "Bourne shell", "Transact-SQL" })
            Assert.Null(LanguageInventory.Targets.Single(target => target.Name == dialect).ReadAs);
    }

    /// <summary>The README's count of the hundred, and the languages of each group it says are read, are the code's.</summary>
    [Fact]
    public void TheReadmeSaysWhichOfTheHundredAreRead()
    {
        var readme = File.ReadAllText(Path.Combine(Repository(), "README.md")).Replace("\r\n", "\n");
        var followed = LanguageInventory.Read.Count(target => CellOf(target.Name, LanguageCapabilities.OwnForm) != LanguageCapabilities.NotCovered);

        Assert.Contains($"**It reads {LanguageInventory.Read.Count} of them today, and\nfollows every value through {followed}**", readme);
        foreach (var tier in LanguageInventory.Targets.GroupBy(target => target.Tier))
        {
            var read = string.Join(", ", tier.Where(target => target.ReadAs is not null).Select(target => target.Name));
            Assert.Contains($"\n| {tier.Key} | {(read.Length > 0 ? read : "none")} | ", readme);
        }
    }

    /// <summary>`axiom --languages --json` gives the hundred for a program to read, saying of each what the table says.</summary>
    [Fact]
    public async Task TheHundredLanguagesAreGivenAsJson()
    {
        var output = new StringWriter();
        var errors = new StringWriter();

        Assert.Equal(0, await CommandLine.RunAsync(["--languages", "--json"], output, errors));
        Assert.Equal("", errors.ToString());

        using var json = System.Text.Json.JsonDocument.Parse(output.ToString());
        var languages = json.RootElement.GetProperty("languages").EnumerateArray().ToList();
        Assert.Equal(100, languages.Count);
        foreach (var language in languages)
        {
            var name = language.GetProperty("name").GetString()!;
            var read = LanguageInventory.Read.Any(target => target.Name == name);
            Assert.Equal(read, language.GetProperty("read").GetBoolean());
            Assert.Equal(read, language.GetProperty("logicChecks").GetInt32() > 0);
            Assert.Equal(read ? CellsOf(name) : LanguageCapabilities.Columns.Select(_ => LanguageCapabilities.NotCovered),
                language.GetProperty("steps").EnumerateObject().Select(step => step.Value.GetString()!));
        }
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
