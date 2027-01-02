using FixFinder.Core;
using FixFinder.Core.Analysis.Frontends;
using FixFinder.Core.Checking;
using FixFinder.Core.Execution;
using FixFinder.Core.Http;
using FixFinder.Core.LocalFixes;
using FixFinder.Core.Logic;
using FixFinder.Core.Reporting;
using FixFinder.Core.Sources;
using Xunit.Abstractions;

namespace FixFinder.Tests;

/// <summary>
/// What a check looked for and what it could not, said only from what ran: how many logic checks read which files and
/// what they found, how far the values were followed, and each thing not looked at with why - in the report, the saved
/// page and the command line's lines.
/// </summary>
public class CoverageTests(ITestOutputHelper output) : IDisposable
{
    private readonly TempFolder _temp = new();

    public void Dispose()
    {
        _temp.Dispose();
        GC.SuppressFinalize(this);
    }

    private const string Average = """
        def average(values):
            count = 0
            for value in values:
                count += 1
            return sum(values) / count


        print("starting")
        print(average([]))
        """;

    [Fact]
    public void TheLogicChecksAreCountedByWhatTheyFound()
    {
        Assert.Equal("The 104 logic checks for Python read grades.py: 2 found something and 102 found nothing.",
                     Coverage.LogicChecksSaid("Python", 104, [Path.Here(@"C:\uni\grades.py")], foundSomething: 2, gaveUp: 0));
        Assert.Equal("The 104 logic checks for Python read grades.py and stats.py: 104 found nothing.",
                     Coverage.LogicChecksSaid("Python", 104, [Path.Here(@"C:\uni\grades.py"), Path.Here(@"C:\uni\stats.py")], foundSomething: 0, gaveUp: 0));
        Assert.Equal("The 98 logic checks for Java read 5 files: 1 found something, 96 found nothing and 1 gave up reading the code.",
                     Coverage.LogicChecksSaid("Java", 98, ["A.java", "B.java", "C.java", "D.java", "E.java"], foundSomething: 1, gaveUp: 1));
    }

    [Fact]
    public void FollowingTheValuesSaysHowFarItWentAndWhatItFound()
    {
        Assert.Equal("Following every value through 3 functions and the code at the top of the file, in grades.py: 1 problem found.",
                     Coverage.ValuesFollowedSaid(3, topLevelCode: true, ["grades.py"], found: 1));
        Assert.Equal("Following every value through 1 function and the code at the top of each file, in main.py and grades.py: nothing found.",
                     Coverage.ValuesFollowedSaid(1, topLevelCode: true, ["main.py", "grades.py"], found: 0));
        Assert.Equal("Following every value through 4 functions, in Marks.java: 2 problems found.",
                     Coverage.ValuesFollowedSaid(4, topLevelCode: false, ["Marks.java"], found: 2));
    }

    [Fact]
    public void CallingTheRecognisedFunctionsSaysHowManyGaveAWrongAnswer()
    {
        Assert.Equal("Calling the 1 function it recognised - a sort, a search and the like - with inputs of Axiom's own: it gave the right answer each time.",
                     Coverage.TrialsSaid(1, 0));
        Assert.Equal("Calling the 3 functions it recognised - a sort, a search and the like - with inputs of Axiom's own: 1 of them gave a wrong answer, " +
                     "and the other 2 the right one each time.", Coverage.TrialsSaid(3, 1));
        Assert.Equal("Calling the 2 functions it recognised - a sort, a search and the like - with inputs of Axiom's own: 2 of them gave a wrong answer.",
                     Coverage.TrialsSaid(2, 2));
    }

    /// <summary>The checks of a file's language each read it once; a finding is counted by the check that found it.</summary>
    [Fact]
    public void EveryLogicCheckOfTheLanguageReadsTheFileAndIsCounted()
    {
        var path = Path.Combine(_temp.Path, "average.py");
        File.WriteAllText(path, "total = 0\nfor i in range(len(marks) - 1):\n    total += marks[i]\n");
        var source = SourceFile.Read(path)!;

        var scan = LogicPatterns.ScanCounted(source);

        Assert.Equal(LogicPatterns.All.Count(check => check.Extensions.Contains(".py")), scan.ChecksRun);
        Assert.Empty(scan.GaveUp);
        Assert.Equal(LogicPatterns.Scan(source).Select(finding => (finding.PatternId, finding.Line, finding.Message)),
                     scan.Findings.Select(finding => (finding.PatternId, finding.Line, finding.Message)));
        Assert.Contains(scan.Findings, finding => finding.PatternId == "logic-python-range-skips-last");
    }

    /// <summary>
    /// Reading the code alone says the logic checks of Python read the file, how far the values went and what they found,
    /// and that it was not built or run.
    /// </summary>
    [Fact]
    public async Task ACheckOfTheCodeAloneSaysWhatItReadAndThatNothingRan()
    {
        if (PythonFrontend.FindInterpreter() is null) return;

        var report = await CheckAsync("average.py", Average, codeOnly: true);
        var pythonChecks = LogicPatterns.All.Count(check => check.Extensions.Contains(".py"));

        Assert.Contains(report.Coverage.LookedFor, said => said.StartsWith($"The {pythonChecks} logic checks for Python read average.py: ", StringComparison.Ordinal));
        Assert.Contains("Following every value through 1 function and the code at the top of the file, in average.py: 1 problem found.", report.Coverage.LookedFor);
        Assert.Equal("Building and running it: it was read as it was saved, not built or run, so a mistake only building or running it shows was not looked for.",
                     report.Coverage.NotLookedFor[0]);
    }

    /// <summary>Code the values cannot be followed through says so, by the languages they can be followed in.</summary>
    [Fact]
    public async Task ALanguageTheValuesAreNotFollowedInIsSaid()
    {
        var report = await CheckAsync("grades.rb", "total = 0\nputs total\n", codeOnly: true);
        if (report.Coverage.IsEmpty) return;

        Assert.Contains("Following every value through the code: Axiom follows them in Python, Java, C, C++, C#, JavaScript, Go, Kotlin, Swift, Rust, PHP, PowerShell, Bash and TypeScript, not Ruby.",
                        report.Coverage.NotLookedFor);
        Assert.Contains(report.Coverage.LookedFor, said => said.StartsWith("The ", StringComparison.Ordinal) && said.Contains(" logic checks for Ruby read grades.rb: ", StringComparison.Ordinal));
    }

    /// <summary>
    /// JavaScript with JSX in it - a Create React App component - is read by JSX's checks, React's and JavaScript's, and its
    /// values are not followed: JSX is no JavaScript until a build tool has turned it into some.
    /// </summary>
    [Fact]
    public async Task AJavaScriptComponentIsSaidToBeReadAsJsx()
    {
        var report = await CheckAsync("App.js", "export default function App() {\n  return <div className=\"App\"><p>Hi</p></div>;\n}\n", codeOnly: true);
        if (report.Coverage.IsEmpty) return;

        var checks = LogicPatterns.All.Count(check => check.Extensions.Contains(".jsx") || check.Extensions.Contains(".js"));
        Assert.Contains(report.Coverage.LookedFor, said => said.StartsWith($"The {checks} logic checks for JSX read App.js: ", StringComparison.Ordinal));
        Assert.Contains("Following every value through the code: Axiom follows them in Python, Java, C, C++, C#, JavaScript, Go, Kotlin, Swift, Rust, PHP, PowerShell, Bash and TypeScript, not JSX, which App.js has written in it.",
                        report.Coverage.NotLookedFor);
    }

    /// <summary>A stylesheet's mistakes and a JSX file's are counted as the mistakes found in the code, as the logic checks' are.</summary>
    [Theory]
    [InlineData("style.css", "p { colr: red; }\n")]
    [InlineData("Title.jsx", "export function Title() {\n  return <h1>Hi</h2>;\n}\n")]
    public async Task AStylesheetsOrAJsxFilesMistakeIsCountedInTheCode(string name, string code)
    {
        var report = await CheckAsync(name, code, codeOnly: true);
        if (report.Coverage.IsEmpty) return;

        Assert.Single(report.Findings);
        Assert.Equal("1 possible mistake in the code", report.LogicSummary);
    }

    /// <summary>An Angular component whose decorator names a template that is not there, on line 5: Angular's compiler stops there.</summary>
    internal const string ComponentWithoutItsTemplate =
        "import { Component } from '@angular/core';\n\n@Component({\n  selector: 'app-list',\n  templateUrl: './list.component.html',\n})\n" +
        "export class ListComponent {\n  tasks: string[] = [];\n}\n";

    /// <summary>A Vue component drawing a list with v-for and no :key, on line 3.</summary>
    private const string ListWithoutKeys =
        "<template>\n  <ul>\n    <li v-for=\"item in items\">{{ item }}</li>\n  </ul>\n</template>\n\n<script setup>\ndefineProps({ items: Array });\n</script>\n";

    /// <summary>Part of a page that loads Tailwind, two of whose classes set the same padding on line 2.</summary>
    private const string ClassesThatClash = "<script src=\"https://cdn.tailwindcss.com\"></script>\n<div class=\"p-4 p-8\">Welcome</div>\n";

    /// <summary>
    /// A framework's own checks are counted as the mistakes found in the code, as every logic check's are - Angular's of a
    /// component's decorator, Vue's of its lists and Tailwind's of a page's classes - whatever their ids start with.
    /// </summary>
    [Theory]
    [InlineData("list.component.ts", ComponentWithoutItsTemplate, "angular-file-not-there", 5)]
    [InlineData("Card.vue", ListWithoutKeys, "vue-for-without-key", 3)]
    [InlineData("index.html", ClassesThatClash, "tailwind-classes-clash", 2)]
    public async Task AFrameworksOwnCheckIsCountedInTheCode(string name, string code, string checkId, int line)
    {
        var report = await CheckAsync(name, code, codeOnly: true);
        if (report.Coverage.IsEmpty) return;

        var found = Assert.Single(report.Findings);
        Assert.Equal((checkId, line), (found.RuleId, found.Line));
        Assert.Equal("1 possible mistake in the code", report.LogicSummary);
    }

    /// <summary>
    /// The checks that read an app's components together are counted as well: two components importing each other, which
    /// no check of one file finds.
    /// </summary>
    [Fact]
    public async Task ComponentsImportingEachOtherAreCountedInTheCode()
    {
        await File.WriteAllTextAsync(Path.Combine(_temp.Path, "Footer.jsx"),
            "import { title } from './Header.jsx';\n\nexport const year = 2026;\n\nexport function Footer() {\n  return <p>{title}, {year}</p>;\n}\n");
        var report = await CheckAsync("Header.jsx",
            "import { year } from './Footer.jsx';\n\nexport const title = 'Marks';\n\nexport function Header() {\n  return <h1>{title} {year}</h1>;\n}\n", codeOnly: true);
        if (report.Coverage.IsEmpty) return;

        Assert.Equal(Core.Web.ComponentChecks.ImportsInACircle, Assert.Single(report.Findings).RuleId);
        Assert.Equal("1 possible mistake in the code", report.LogicSummary);
    }

    /// <summary>The saved page and the command line give the same lines the report holds, under their own headings.</summary>
    [Fact]
    public void TheSavedPageSaysWhatWasLookedForAndWhatWasNot()
    {
        var coverage = new Coverage(["The 104 logic checks for Python read grades.py: 104 found nothing."],
                                    ["Whether it prints the right answers: no expected output was given."]);
        var page = new ReportPage
        {
            Program = "grades.py", Language = "Python", CheckedAt = DateTimeOffset.Now, SyntaxSummary = "No syntax errors", LogicSummary = "No logic mistakes found in the code",
            Findings = [], Coverage = coverage,
        }.ToHtml();

        Assert.Contains("<h2>What was looked for</h2>", page, StringComparison.Ordinal);
        Assert.Contains("<h3>Looked for</h3>\n<ul>\n<li>The 104 logic checks for Python read grades.py: 104 found nothing.</li>", page, StringComparison.Ordinal);
        Assert.Contains("<h3>Not looked for</h3>\n<ul>\n<li>Whether it prints the right answers: no expected output was given.</li>", page, StringComparison.Ordinal);
    }

    private async Task<CheckReport> CheckAsync(string name, string code, bool codeOnly)
    {
        var path = Path.Combine(_temp.Path, name);
        await File.WriteAllTextAsync(path, code.ReplaceLineEndings("\n"));

        using var http = new FixFinderHttpClient();
        var launch = TargetFactory.FromFile(path);
        if (!launch.Ok) return new CheckReport([], [], "", "", null);

        var checker = new ProgramChecker(http, new FixSourceRegistry()) { Language = CodeLanguage.Of(path) ?? CodeLanguage.Any };
        var report = codeOnly ? await checker.CheckCodeAsync(launch) : await checker.CheckAsync(launch);

        foreach (var looked in report.Coverage.LookedFor) output.WriteLine($"looked for: {looked}");
        foreach (var notLooked in report.Coverage.NotLookedFor) output.WriteLine($"not looked for: {notLooked}");
        return report;
    }
}

/// <summary>A full check says what building and running the program showed, and that with no expected output given, whether its answers are right was looked for only in the code.</summary>
public class CoverageLiveTests(ITestOutputHelper output) : IDisposable
{
    private readonly TempFolder _temp = new();

    public void Dispose()
    {
        _temp.Dispose();
        GC.SuppressFinalize(this);
    }

    [Fact]
    public async Task AFullCheckSaysWhatRunningItShowedAndThatNoAnswerWasGiven()
    {
        if (PythonFrontend.FindInterpreter() is null) return;

        var path = Path.Combine(_temp.Path, "grades.py");
        await File.WriteAllTextAsync(path, "def grade(mark):\n    return 'pass' if mark >= 40 else 'fail'\n\nprint(grade(55))\n");

        using var http = new FixFinderHttpClient();
        var launch = TargetFactory.FromFile(path);
        Assert.True(launch.Ok, launch.Problem);
        var report = await new ProgramChecker(http, new FixSourceRegistry()) { Language = CodeLanguage.Of(path)! }.CheckAsync(launch);

        foreach (var looked in report.Coverage.LookedFor) output.WriteLine($"looked for: {looked}");
        foreach (var notLooked in report.Coverage.NotLookedFor) output.WriteLine($"not looked for: {notLooked}");

        Assert.Equal($"Running it: {report.SyntaxSummary}.", report.Coverage.LookedFor[0]);
        Assert.Contains("Following every value through 1 function and the code at the top of the file, in grades.py: nothing found.", report.Coverage.LookedFor);
        Assert.Contains("Whether it prints the right answers: no expected output was given, so a wrong answer was looked for only in the code itself " +
                        "and in the functions Axiom could call with inputs of its own.", report.Coverage.NotLookedFor);
    }

    /// <summary>
    /// A check that runs the program counts a framework's check as one that only reads it does: an Angular component run on its
    /// own by Node.js has its decorator's mistake counted as found in the code, and not what running it showed.
    /// </summary>
    [Fact]
    public async Task AFrameworksOwnCheckIsCountedInTheCodeWhenTheProgramIsRun()
    {
        var path = Path.Combine(_temp.Path, "list.component.ts");
        await File.WriteAllTextAsync(path, CoverageTests.ComponentWithoutItsTemplate);

        using var http = new FixFinderHttpClient();
        var launch = TargetFactory.FromFile(path);
        if (!launch.Ok) return;
        var report = await new ProgramChecker(http, new FixSourceRegistry()) { Language = CodeLanguage.Of(path)! }.CheckAsync(launch);

        foreach (var finding in report.Findings) output.WriteLine($"finding: {finding.RuleId} at line {finding.Line}");
        Assert.Contains(report.Findings, finding => finding.RuleId == "angular-file-not-there");
        Assert.Equal("1 possible mistake in the code", report.LogicSummary);
    }
}
