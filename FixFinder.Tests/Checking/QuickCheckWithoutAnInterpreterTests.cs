using System.Text.Json;
using FixFinder.Core;
using FixFinder.Core.Checking;
using FixFinder.Core.Engine;
using FixFinder.Core.Execution;
using FixFinder.Core.Http;
using FixFinder.Core.Sources;
using Xunit.Abstractions;

namespace FixFinder.Tests;

/// <summary>
/// A quick check of a program whose interpreter is not on the computer - a Ruby script with no ruby, a Python program or a
/// notebook with no Python: it runs nothing, so it reads the code all the same - the logic checks find what they find, and
/// the report says the program was not run because its interpreter was not found - while a check that runs it is refused,
/// as it always was. The computer is made one with none by the PATH programs are looked for on, and the places Pythons and
/// a project's environments are looked for in, as a test cannot uninstall them.
/// </summary>
public class QuickCheckWithoutAnInterpreterTests(ITestOutputHelper output) : IDisposable
{
    private readonly TempFolder _temp = new();

    public void Dispose()
    {
        _temp.Dispose();
        GC.SuppressFinalize(this);
    }

    /// <summary>A square written with ^, which Ruby takes for exclusive or: (a + b) ^ 2 is 5, not 49.</summary>
    private const string RubySquareWithACaret = "a = 3\nb = 4\narea = (a + b) ^ 2\nputs area\n";

    /// <summary>The same in Python, where ^ is exclusive or as well: side ^ 2 is 6, not 16.</summary>
    private const string PythonSquareWithACaret = "side = 4\narea = side ^ 2\nprint(area)\n";

    /// <summary>What stops main.rb being run: the first paragraph of the problem a check that runs it is refused with.</summary>
    private const string NoRubyFound = "main.rb needs ruby to run it, and that is not installed - or at least not on this account's PATH.";

    private static readonly string InstallAdvice = $"\n\nInstall it, or pick a program that runs on its own{(OperatingSystem.IsWindows() ? " such as an .exe" : "")}.";

    private const string NotRunSummary = "Not compiled or run - it could not be run here, so it was read as it was saved";

    private static string NotRunSaid(string whatStopsIt) =>
        $"Building and running it: {whatStopsIt} So it was not built or run: it was read as it was saved, and a mistake only building or running it shows was not looked for.";

    private string Written(string name, string code)
    {
        var path = Path.Combine(_temp.Path, name);
        File.WriteAllText(path, code);
        return path;
    }

    /// <summary>A notebook as Jupyter saves one, in format 4, with Python's kernel and one code cell holding the code given.</summary>
    private string NotebookOfOneCell(string name, string code)
    {
        var lines = code.Split('\n');
        var cell = new { cell_type = "code", execution_count = (int?)null, metadata = new { }, outputs = Array.Empty<object>(),
                         source = lines.Select((line, index) => index < lines.Length - 1 ? line + "\n" : line).ToArray() };

        return Written(name, JsonSerializer.Serialize(new
        {
            cells = new[] { cell },
            metadata = new { kernelspec = new { display_name = "Python 3", language = "python", name = "python3" }, language_info = new { name = "python" } },
            nbformat = 4,
            nbformat_minor = 5,
        }));
    }

    /// <summary>Programs looked for on a PATH of one empty folder, where none is found.</summary>
    private IDisposable WithNothingOnPath() => TargetFactory.LookingOnPath(Directory.CreateDirectory(Path.Combine(_temp.Path, "empty-path")).FullName);

    /// <summary>
    /// No Python anywhere: nothing on PATH, none registered with Windows nor in the folders installers and tools put one in,
    /// and no environment of the project's own - the search for one stops at the test's folder, given as the home folder.
    /// </summary>
    private IDisposable WithNoPython()
    {
        var emptyHome = Directory.CreateDirectory(Path.Combine(_temp.Path, "home")).FullName;

        return new AllUndone(
            WithNothingOnPath(),
            Pythons.LookingIn(new Pythons.Places(emptyHome, emptyHome, emptyHome, [emptyHome], _ => null, ReadRegistry: false, Ask: _ => null)),
            PythonEnvironment.LookingIn(new PythonEnvironment.Places(_temp.Path, emptyHome, emptyHome, _ => null)));
    }

    /// <summary>Several places looked in for a test, each put back as it was, the last first.</summary>
    private sealed class AllUndone(params IDisposable[] lookingIn) : IDisposable
    {
        public void Dispose()
        {
            foreach (var looking in lookingIn.Reverse()) looking.Dispose();
        }
    }

    private async Task<CheckReport> ReadAsync(LaunchPlan plan, CodeLanguage language)
    {
        using var http = new FixFinderHttpClient();
        var report = await new ProgramChecker(http, new FixSourceRegistry()) { Language = language }.CheckCodeAsync(plan);

        foreach (var note in report.Notes) output.WriteLine($"note: {note}");
        foreach (var looked in report.Coverage.LookedFor) output.WriteLine($"looked for: {looked}");
        foreach (var notLooked in report.Coverage.NotLookedFor) output.WriteLine($"not looked for: {notLooked}");
        return report;
    }

    [Fact]
    public void AScriptWhoseInterpreterIsMissingCannotBeRunButItsCodeCanBeRead()
    {
        var file = Written("main.rb", RubySquareWithACaret);
        using var nothingOnPath = WithNothingOnPath();

        var plan = TargetFactory.FromFile(file);

        Assert.False(plan.Ok);
        Assert.Equal(NoRubyFound + InstallAdvice, plan.Problem);
        Assert.False(plan.ReadsWithoutRunning);

        var reading = plan.ReadWithoutRunning;
        Assert.NotNull(reading);
        Assert.Same(reading, plan.ForReadingTheCode);
        Assert.True(reading.Ok);
        Assert.True(reading.ReadsWithoutRunning);
        Assert.False(reading.OnlyRead);
        Assert.Equal(file, reading.ChosenFile);
        Assert.Equal(file, reading.Spec!.ExecutablePath);
        Assert.Equal(plan.Problem, reading.NotRunBecause);
        Assert.Equal("Reading main.rb as it was saved, without building or running it.", reading.Explanation);
    }

    /// <summary>
    /// The quick check reads the code: Ruby's logic checks find the square written with ^, its change is not said to compile,
    /// as nothing here could check it, and the report says the script was not run for want of ruby.
    /// </summary>
    [Fact]
    public async Task AQuickCheckReadsTheCodeAndSaysItWasNotRunForWantOfRuby()
    {
        var file = Written("main.rb", RubySquareWithACaret);
        using var nothingOnPath = WithNothingOnPath();
        var plan = TargetFactory.FromFile(file);

        var report = await ReadAsync(plan, CodeLanguage.Ruby);

        var square = Assert.Single(report.Findings, finding => finding.RuleId == "logic-ruby-caret-as-power");
        Assert.Equal(3, square.Line);
        Assert.Equal(StageResult.Skipped, square.Verified.ResultOf(VerificationStage.Compiled));

        Assert.Equal(plan.Problem, report.Notes[0]);
        Assert.Equal(NotRunSaid(NoRubyFound), report.Coverage.NotLookedFor[0]);
        Assert.DoesNotContain(report.Coverage.NotLookedFor, said => said.StartsWith("Building and running it: it was read as it was saved", StringComparison.Ordinal));
        Assert.Contains(report.Coverage.LookedFor, said => said.Contains(" logic checks for Ruby read main.rb: ", StringComparison.Ordinal));
        Assert.Equal(NotRunSummary, report.SyntaxSummary);
        Assert.Null(report.Run);
    }

    /// <summary>
    /// A Python program whose name begins with py, as Python's own does - pyramid.py - is read with no Python on the computer:
    /// the plan that reads it names the file, which is never taken for the Python, so its values are said not to be followed
    /// for want of a Python, rather than the file being started as one and failing.
    /// </summary>
    [Fact]
    public async Task AQuickCheckNeverTakesTheFileItReadsForPython()
    {
        var file = Written("pyramid.py", PythonSquareWithACaret);
        using var noPython = WithNoPython();
        var plan = TargetFactory.FromFile(file);

        var noPythonFound = $"pyramid.py needs {(OperatingSystem.IsWindows() ? "python or py or python3" : "python3 or python")} to run it, and that is not installed - or at least not on this account's PATH.";
        Assert.False(plan.Ok);
        Assert.Equal(noPythonFound + InstallAdvice, plan.Problem);

        var report = await ReadAsync(plan, CodeLanguage.Python);

        var square = Assert.Single(report.Findings, finding => finding.RuleId == "logic-python-caret-as-power");
        Assert.Equal(2, square.Line);
        Assert.Equal(StageResult.Skipped, square.Verified.ResultOf(VerificationStage.Compiled));

        Assert.Equal(plan.Problem, report.Notes[0]);
        Assert.Equal(NotRunSaid(noPythonFound), report.Coverage.NotLookedFor[0]);
        Assert.Contains("Following every value through the code: no Python was found on this computer to read it with.", report.Coverage.NotLookedFor);
        Assert.DoesNotContain(report.Notes, note => note.StartsWith("Axiom could not follow the values", StringComparison.Ordinal));
        Assert.Equal(NotRunSummary, report.SyntaxSummary);
    }

    /// <summary>A notebook with no Python is read as its cells were written out, and what is found is said of its cell.</summary>
    [Fact]
    public async Task AQuickCheckOfANotebookWithNoPythonReadsItsCells()
    {
        var notebook = NotebookOfOneCell("marks.ipynb", PythonSquareWithACaret.TrimEnd('\n'));
        using var noPython = WithNoPython();
        var plan = TargetFactory.FromFile(notebook);

        var noPythonFound = "marks.ipynb is a notebook of Python, which needs python to run it, and that is not installed - or at least not on this account's PATH.";
        Assert.False(plan.Ok);
        Assert.Equal(noPythonFound, plan.Problem);
        Assert.Equal(notebook, plan.ForReadingTheCode.PickedFile);

        var report = await ReadAsync(plan, CodeLanguage.Python);

        var square = Assert.Single(report.Findings, finding => finding.RuleId == "logic-python-caret-as-power");
        Assert.Equal(new NotebookPlace(Path.GetFullPath(notebook), 1, 2), square.InNotebook);
        Assert.Equal(noPythonFound, report.Notes[0]);
        Assert.Equal(NotRunSaid(noPythonFound), report.Coverage.NotLookedFor[0]);
        Assert.Equal(NotRunSummary, report.SyntaxSummary);
    }

    /// <summary>From the command line: quick reads the script and prints what it found; standard is refused with why, as before.</summary>
    [Fact]
    public async Task TheCommandLineReadsTheScriptAtQuickAndRefusesItAtStandard()
    {
        var file = Written("main.rb", RubySquareWithACaret);
        using var nothingOnPath = WithNothingOnPath();

        var quickFindings = new StringWriter();
        var quickErrors = new StringWriter();
        var quickExit = await CommandLine.RunAsync([file, "--depth", "quick"], quickFindings, quickErrors);
        output.WriteLine(quickErrors.ToString());

        Assert.Equal(CommandLine.FoundErrors, quickExit);
        var quickLines = quickErrors.ToString().Split('\n').Select(line => line.TrimEnd('\r')).ToList();
        Assert.Contains($"not looked for: {NotRunSaid(NoRubyFound)}", quickLines);
        Assert.Contains($"syntax: {NotRunSummary}", quickLines);
        Assert.Contains(quickFindings.ToString().Split('\n'), line => line.StartsWith($"{file}(3): error ", StringComparison.Ordinal) &&
                                                                       line.TrimEnd('\r').EndsWith("[logic-ruby-caret-as-power]", StringComparison.Ordinal));

        var standardFindings = new StringWriter();
        var standardErrors = new StringWriter();
        var standardExit = await CommandLine.RunAsync([file, "--depth", "standard", "--restore", "never"], standardFindings, standardErrors);

        Assert.Equal(CommandLine.CouldNotCheck, standardExit);
        Assert.StartsWith($"axiom: {NoRubyFound}", standardErrors.ToString(), StringComparison.Ordinal);
        Assert.Empty(standardFindings.ToString());
    }
}
