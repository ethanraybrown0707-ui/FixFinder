using FixFinder.Core;
using FixFinder.Core.Checking;
using FixFinder.Core.Engine;
using FixFinder.Core.Execution;
using FixFinder.Core.Http;
using FixFinder.Core.Logic;
using FixFinder.Core.Sources;
using Xunit.Abstractions;

namespace FixFinder.Tests;

/// <summary>
/// A quick check of a program of a compiled language whose compiler is not on the computer: it builds and runs nothing, so it
/// reads the code all the same - the logic checks find what they find, and the report says the program was not built
/// because its compiler was not found - while a check that builds and runs it is refused, as it always was. The computer is
/// made one with no OCaml, or no Rust, by the places they are looked for in, as a test cannot uninstall them.
/// </summary>
public class QuickCheckWithoutACompilerTests(ITestOutputHelper output) : IDisposable
{
    private readonly TempFolder _temp = new();

    public void Dispose()
    {
        _temp.Dispose();
        GC.SuppressFinalize(this);
    }

    /// <summary>A loop to Array.length that reads marks.(i): its last pass asks for a position one past the end.</summary>
    private const string LoopOnePastTheEnd = "let marks = [| 70; 80; 90 |]\nlet () =\n  for i = 0 to Array.length marks do\n    print_int marks.(i)\n  done\n";

    /// <summary>What stops main.ml being built: the first paragraph of the problem a check that builds it is refused with.</summary>
    private const string NoOCamlFound =
        "main.ml is OCaml, which has to be compiled before it can run, and no OCaml was found - not on PATH, nor in opam's current switch.";

    private const string NotRunSummary = "Not compiled or run - it could not be run here, so it was read as it was saved";

    private static string NotRunSaid(string whatStopsIt) =>
        $"Building and running it: {whatStopsIt} So it was not built or run: it was read as it was saved, and a mistake only building or running it shows was not looked for.";

    private string Written(string name, string code)
    {
        var path = Path.Combine(_temp.Path, name);
        File.WriteAllText(path, code);
        return path;
    }

    /// <summary>OCaml looked for where there is none: nothing on PATH, and an opam root with no switch in it.</summary>
    private IDisposable WithNoOCaml() =>
        OCamlToolchains.LookingIn(new OCamlToolchains.Places(Path.Combine(_temp.Path, "no-opam"), _ => null, _ => null));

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
    public void AProgramWhoseCompilerIsMissingCannotBeRunButItsCodeCanBeRead()
    {
        var file = Written("main.ml", LoopOnePastTheEnd);
        using var noOCaml = WithNoOCaml();

        var plan = TargetFactory.FromFile(file);

        Assert.False(plan.Ok);
        Assert.StartsWith(NoOCamlFound + "\n\nInstall OCaml with opam", plan.Problem, StringComparison.Ordinal);

        var reading = plan.ReadWithoutRunning;
        Assert.NotNull(reading);
        Assert.Same(reading, plan.ForReadingTheCode);
        Assert.Same(reading, reading.ForReadingTheCode);
        Assert.True(reading.Ok);
        Assert.False(reading.OnlyRead);
        Assert.True(reading.ReadsWithoutRunning);
        Assert.False(reading.NeedsCompiling);
        Assert.Equal(file, reading.ChosenFile);
        Assert.Equal(plan.Problem, reading.NotRunBecause);
        Assert.Equal("Reading main.ml as it was saved, without building or running it.", reading.Explanation);
    }

    /// <summary>
    /// A web page's plan, which reads it and runs nothing, and a refusal for a file that is not there, are what they were:
    /// nothing else is read in their place.
    /// </summary>
    [Fact]
    public void OnlyAProgramThatCannotBeRunHereHasItsCodeReadInstead()
    {
        var page = TargetFactory.FromFile(Written("page.html", "<p>Marks</p>\n"));
        Assert.True(page.Ok);
        Assert.True(page.ReadsWithoutRunning);
        Assert.Null(page.ReadWithoutRunning);
        Assert.Null(page.NotRunBecause);
        Assert.Same(page, page.ForReadingTheCode);

        var missing = TargetFactory.FromFile(Path.Combine(_temp.Path, "missing.ml"));
        Assert.False(missing.Ok);
        Assert.False(missing.ReadsWithoutRunning);
        Assert.Null(missing.ReadWithoutRunning);
        Assert.Same(missing, missing.ForReadingTheCode);
    }

    /// <summary>A check that builds and runs the program is refused with why, given either plan - the one that only reads the code too.</summary>
    [Fact]
    public async Task AFullCheckIsRefusedWithWhyItCannotBeBuilt()
    {
        var file = Written("main.ml", LoopOnePastTheEnd);
        using var noOCaml = WithNoOCaml();
        var plan = TargetFactory.FromFile(file);

        using var http = new FixFinderHttpClient();
        foreach (var given in new[] { plan, plan.ReadWithoutRunning! })
        {
            var report = await new ProgramChecker(http, new FixSourceRegistry()) { Language = CodeLanguage.OCaml }.CheckAsync(given);

            Assert.Empty(report.Findings);
            Assert.Equal(new[] { plan.Problem! }, report.Notes);
            Assert.Equal(("Not checked", "Not checked"), (report.SyntaxSummary, report.LogicSummary));
            Assert.Null(report.Run);
        }
    }

    /// <summary>
    /// The quick check reads the code: OCaml's logic checks find the loop that goes one past the end, its change is not said to
    /// compile, as nothing here could compile it, and the report says the program was not built for want of OCaml.
    /// </summary>
    [Fact]
    public async Task AQuickCheckReadsTheCodeAndSaysItWasNotBuiltForWantOfOCaml()
    {
        var file = Written("main.ml", LoopOnePastTheEnd);
        using var noOCaml = WithNoOCaml();
        var plan = TargetFactory.FromFile(file);

        var report = await ReadAsync(plan, CodeLanguage.OCaml);

        var loop = Assert.Single(report.Findings, finding => finding.RuleId == "logic-ocaml-for-to-length");
        Assert.Equal(3, loop.Line);
        Assert.Equal(StageResult.Skipped, loop.Verified.ResultOf(VerificationStage.Compiled));

        Assert.Equal(plan.Problem, report.Notes[0]);
        Assert.Equal(NotRunSaid(NoOCamlFound), report.Coverage.NotLookedFor[0]);
        Assert.DoesNotContain(report.Coverage.NotLookedFor, said => said.StartsWith("Building and running it: it was read as it was saved", StringComparison.Ordinal));
        var ocamlChecks = LogicPatterns.All.Count(check => check.Extensions.Contains(".ml"));
        Assert.Contains(report.Coverage.LookedFor, said => said.StartsWith($"The {ocamlChecks} logic checks for OCaml read main.ml: ", StringComparison.Ordinal));
        Assert.Equal(NotRunSummary, report.SyntaxSummary);
        Assert.Null(report.Run);
    }

    /// <summary>Rust, with no rustc on PATH nor where rustup installs it, is read in the same way: it is no rule of OCaml's.</summary>
    [Fact]
    public async Task AQuickCheckOfRustWithNoRustcIsReadTheSameWay()
    {
        var file = Written("main.rs", "fn main() {\n    let marks = [70, 80, 90];\n    println!(\"{}\", marks[0]);\n}\n");
        using var noRust = RustToolchains.LookingIn(new RustToolchains.Places(Path.Combine(_temp.Path, "home"), _ => null, _ => null));
        var plan = TargetFactory.FromFile(file);
        Assert.False(plan.Ok);

        var report = await ReadAsync(plan, CodeLanguage.Rust);

        var noRustcFound = @"main.rs is Rust, which has to be compiled before it can run, and no rustc was found - not on PATH, nor in the .cargo\bin folder rustup installs into.";
        Assert.Equal(plan.Problem, report.Notes[0]);
        Assert.Equal(NotRunSaid(noRustcFound), report.Coverage.NotLookedFor[0]);
        Assert.Contains(report.Coverage.LookedFor, said => said.Contains(" logic checks for Rust read main.rs: ", StringComparison.Ordinal));
        Assert.Equal(NotRunSummary, report.SyntaxSummary);
    }

    /// <summary>From the command line: quick reads it and prints what it found; standard is refused with why, as before.</summary>
    [Fact]
    public async Task TheCommandLineReadsItAtQuickAndRefusesItAtStandard()
    {
        var file = Written("main.ml", LoopOnePastTheEnd);
        using var noOCaml = WithNoOCaml();

        var quickFindings = new StringWriter();
        var quickErrors = new StringWriter();
        var quickExit = await CommandLine.RunAsync([file, "--depth", "quick"], quickFindings, quickErrors);
        output.WriteLine(quickErrors.ToString());

        Assert.Equal(CommandLine.FoundErrors, quickExit);
        var quickLines = quickErrors.ToString().Split('\n').Select(line => line.TrimEnd('\r')).ToList();
        Assert.Contains($"not looked for: {NotRunSaid(NoOCamlFound)}", quickLines);
        Assert.Contains($"syntax: {NotRunSummary}", quickLines);
        Assert.Contains(quickFindings.ToString().Split('\n'), line => line.StartsWith($"{file}(3): error ", StringComparison.Ordinal) &&
                                                                       line.TrimEnd('\r').EndsWith("[logic-ocaml-for-to-length]", StringComparison.Ordinal));

        var standardFindings = new StringWriter();
        var standardErrors = new StringWriter();
        var standardExit = await CommandLine.RunAsync([file, "--depth", "standard", "--restore", "never"], standardFindings, standardErrors);

        Assert.Equal(CommandLine.CouldNotCheck, standardExit);
        Assert.StartsWith($"axiom: {NoOCamlFound}", standardErrors.ToString(), StringComparison.Ordinal);
        Assert.Empty(standardFindings.ToString());
    }
}
