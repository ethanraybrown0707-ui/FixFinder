using System.Diagnostics;
using FixFinder.Core;
using FixFinder.Core.Checking;
using FixFinder.Core.Execution;
using FixFinder.Core.Http;
using FixFinder.Core.Sources;
using Xunit.Abstractions;

namespace FixFinder.Tests;

/// <summary>
/// What Kotlin itself does with the programs the other tests hold Axiom to: each is built by the Kotlin compiler of this computer and run.
/// A computer without one, or without a JDK to run it with, passes over them and says so.
/// </summary>
public class KotlinLiveTests(ITestOutputHelper output) : IDisposable
{
    private readonly TempFolder _temp = new();

    public void Dispose()
    {
        _temp.Dispose();
        GC.SuppressFinalize(this);
    }

    private KotlinBuild.Setup? Setup()
    {
        var (setup, problem) = KotlinBuild.For(KotlinSamples.FileOf("Logic", "array-printed", "right"));
        if (setup is null) output.WriteLine($"Not run on this computer: {problem}");
        return setup;
    }

    /// <summary>Each line marked as stopping its program stops it, each loop marked as endless goes on, and no right program does either.</summary>
    [Fact]
    public void TheFollowedProgramsDoWhatTheyAreMarkedAsDoing()
    {
        if (Setup() is not { } setup) return;

        var wrongs = new List<string>();
        foreach (var (name, (wrong, right)) in RunAll(setup, "Followed"))
        {
            var mark = KotlinSamples.MarkedIn(KotlinSamples.FileOf("Followed", name, "wrong")).First();
            var does = mark.Does switch
            {
                // A call that breaks what a function asks for stops inside that function.
                "stops" when mark.Check == "contract-broken" => wrong.How.Split(", called at line ").Skip(1).Contains($"{mark.Line}"),
                "stops" => wrong.How.Split(", called")[0].EndsWith($" at line {mark.Line}", StringComparison.Ordinal),
                "endless" => wrong.How == "still going",
                _ => wrong.How != "still going",
            };
            if (!does) wrongs.Add($"{name}: marked {mark.Does} at {mark.Line}, and it {wrong.How}");
            if (right.How != "ended" && !right.How.StartsWith("SQLException", StringComparison.Ordinal)) wrongs.Add($"{name}, put right: {right.How}");
        }

        Assert.Empty(wrongs);
    }

    /// <summary>A mistake a logic check looks for changes what its program does: the two of a pair print something different, or one of them does not end well.</summary>
    [Fact]
    public void EachLogicMistakeChangesWhatItsProgramDoes()
    {
        if (Setup() is not { } setup) return;

        // A memo nothing is ever kept in gives the right answer, only slowly.
        var alike = RunAll(setup, "Logic").Where(each => each.Runs.Wrong == each.Runs.Right).Select(each => each.Name).Where(name => name != "memo-never-kept");
        Assert.Empty(alike);
    }

    /// <summary>A program with a mistake is checked whole, as the window checks it: found at its line, and its change built and run in a copy.</summary>
    [Theory]
    [InlineData("UnknownName", "kotlin-nearest-name", 3, FindingKind.Syntax)]
    [InlineData("RunDivide", "kotlin-division-guard", 2, FindingKind.Runtime)]
    [InlineData("RunFirstNoMatch", "kotlin-or-null", 3, FindingKind.Runtime)]
    public async Task AMistakeIsFoundAndItsChangeIsTriedInACopy(string name, string rule, int line, FindingKind kind)
    {
        if (Setup() is null) return;

        var program = Path.Combine(_temp.Path, name + ".kt");
        File.Copy(KotlinSamples.FileOf("Mistakes", name, name), program);

        var launch = TargetFactory.FromFile(program, LiveAllowance.For(program, TimeSpan.FromMinutes(2)));
        Assert.True(launch.Ok, launch.Problem);

        using var http = new FixFinderHttpClient();
        var report = await new ProgramChecker(http, new FixSourceRegistry()) { Language = CodeLanguage.Kotlin }.CheckAsync(launch);
        foreach (var finding in report.Findings) output.WriteLine($"{finding.Line}: {finding.RuleId}: {finding.Title} | {finding.Verified.Summary}");

        var found = Assert.Single(report.Findings, finding => finding.RuleId == rule);
        Assert.Equal((line, kind), (found.Line, found.Kind));
        Assert.True(found.Verified.IsVerified, found.Verified.Summary);
    }

    /// <summary>
    /// A project whose Kotlin calls its Java and whose Java calls its Kotlin is built whole, from a folder with a quote, a letter outside
    /// ASCII, a space and a percent sign in its name, and its crash is found in the Kotlin.
    /// </summary>
    [Fact]
    public async Task AProjectOfKotlinAndJavaIsBuiltAndRun()
    {
        if (Setup() is null) return;

        var main = Project("fun main() {\n    println(Report.of(Helper.twice(42)))\n    val marks = listOf(1, 2)\n    println(marks[Helper.twice(1)])\n}\n");
        var launch = TargetFactory.FromFile(main, LiveAllowance.For(main, TimeSpan.FromMinutes(2)));
        Assert.True(launch.Ok, launch.Problem);

        using var http = new FixFinderHttpClient();
        var report = await new ProgramChecker(http, new FixSourceRegistry()) { Language = CodeLanguage.Kotlin }.CheckAsync(launch);
        foreach (var finding in report.Findings) output.WriteLine($"{finding.File}:{finding.Line}: {finding.RuleId}: {finding.Title}");

        Assert.Contains(report.Findings, finding => finding.Error?.ShortExceptionType is "ArrayIndexOutOfBoundsException" or "IndexOutOfBoundsException" && finding.Line == 8 && finding.File == main);
        Assert.DoesNotContain(report.Findings, finding => finding.Kind == FindingKind.Syntax);
    }

    private string Project(string itsMain)
    {
        string Write(string relative, string text)
        {
            var path = Path.Combine(_temp.Path, "Ada's caf\u00e9 100%", "src", "main", relative);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, text);
            return path;
        }

        Write(Path.Combine("java", "app", "Helper.java"), "package app;\n\npublic class Helper {\n    public static int twice(int mark) { return mark * 2; }\n}\n");
        Write(Path.Combine("java", "app", "Report.java"), "package app;\n\npublic class Report {\n    public static String of(int mark) { return MainKt.label(mark) + \"!\"; }\n}\n");
        return Write(Path.Combine("kotlin", "app", "Main.kt"), "package app\n\nfun label(mark: Int): String = if (mark > 50) \"passed\" else \"failed\"\n\n" + itsMain);
    }

    private sealed record Run(string How, string Printed);

    /// <summary>Every pair of a set built in one go, each program in a package of its own, and run one after another.</summary>
    private List<(string Name, (Run Wrong, Run Right) Runs)> RunAll(KotlinBuild.Setup setup, string set)
    {
        var names = KotlinSamples.NamesIn(set);
        string Package(string name, string kind) => $"{kind}_{name.Replace('-', '_')}";

        var files = new List<string>();
        foreach (var (name, kind) in names.SelectMany(name => new[] { (Name: name, Kind: "wrong"), (Name: name, Kind: "right") }))
        {
            files.Add(Path.Combine(_temp.Path, set, Package(name, kind), kind + ".kt"));
            Directory.CreateDirectory(Path.GetDirectoryName(files[^1])!);
            File.WriteAllText(files[^1], $"package {Package(name, kind)}; {File.ReadAllText(KotlinSamples.FileOf(set, name, kind))}");
        }

        var classes = Path.Combine(_temp.Path, set + "-classes");
        var built = Start(KotlinBuild.Compile(setup, files, null, [], classes, _temp.Path, TimeSpan.FromMinutes(5)));
        Assert.True(built.Code == 0, built.Said);

        var mains = names.SelectMany(name => new[] { $"{Package(name, "wrong")}.WrongKt", $"{Package(name, "right")}.RightKt" });
        var path = string.Join(Path.PathSeparator, new[] { classes }.Concat(setup.Kotlin.Library));
        var ran = Start(new TargetSpec
        {
            ExecutablePath = setup.Jdk.Java,
            WorkingDirectory = _temp.Path,

            // A failure met many times over in one run is given no trace unless Java is told to keep it.
            Arguments = $"-XX:-OmitStackTraceInFastThrow -cp \"{path}\" \"{Path.Combine(KotlinSamples.Root, "RunEach.java")}\" {string.Join(' ', mains)}",
        });

        var runs = ran.Said.ReplaceLineEndings("\n").Split('\n').Select(line => line.Split(": ", 2)).Where(parts => parts.Length == 2)
            .ToDictionary(parts => parts[0], parts => new Run(parts[1].Split('\t')[0], parts[1].Split('\t').ElementAtOrDefault(1) ?? ""), StringComparer.Ordinal);
        return [.. names.Select(name => (name, (runs[$"{Package(name, "wrong")}.WrongKt"], runs[$"{Package(name, "right")}.RightKt"])))];
    }

    private static (int Code, string Said) Start(TargetSpec spec)
    {
        using var process = Process.Start(new ProcessStartInfo(spec.ExecutablePath, spec.Arguments)
        {
            WorkingDirectory = spec.WorkingDirectory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        })!;
        var errors = process.StandardError.ReadToEndAsync();
        var said = process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        return (process.ExitCode, said + errors.Result);
    }
}
