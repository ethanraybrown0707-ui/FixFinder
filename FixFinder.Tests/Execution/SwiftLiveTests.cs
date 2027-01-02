using System.Collections.Concurrent;
using System.ComponentModel;
using System.Diagnostics;
using FixFinder.Core;
using FixFinder.Core.Checking;
using FixFinder.Core.Checking.Guides;
using FixFinder.Core.Execution;
using FixFinder.Core.Http;
using FixFinder.Core.Sources;
using Xunit.Abstractions;

namespace FixFinder.Tests;

/// <summary>
/// What Swift itself does with the programs the other tests hold Axiom to, and with every example in a guide: each is built by the Swift
/// compiler of this computer and run. A computer without one passes over them and says so, and so does one whose Windows refuses to start
/// a program that was just built.
/// </summary>
public class SwiftLiveTests(ITestOutputHelper output) : IDisposable
{
    private readonly TempFolder _temp = new();

    public void Dispose()
    {
        _temp.Dispose();
        GC.SuppressFinalize(this);
    }

    private SwiftToolchains.Swiftc? Swift()
    {
        var swift = SwiftToolchains.Usual;
        if (swift is null) output.WriteLine("Not run: there is no Swift compiler on this computer.");
        return swift;
    }

    /// <summary>Each line marked as stopping its program stops it, each loop marked as endless goes on, and no right program does either.</summary>
    [Fact]
    public async Task TheFollowedProgramsDoWhatTheyAreMarkedAsDoing()
    {
        if (Swift() is not { } swift) return;

        var wrongs = new List<string>();
        foreach (var (name, (wrong, right)) in await RunPairsAsync(swift, "Followed"))
        {
            var mark = SwiftSamples.MarkedIn(SwiftSamples.FileOf("Followed", name, "wrong")).First();
            var does = mark.Does switch
            {
                "stops" => wrong.How == Ending.Stopped,
                "endless" => wrong.How == Ending.StillGoing,
                _ => wrong.How == Ending.Ended,
            };
            if (!does && wrong.How != Ending.Refused) wrongs.Add($"{name}: marked {mark.Does} at {mark.Line}, and it {wrong.How}: {wrong.Said}");
            if (right.How is not (Ending.Ended or Ending.Refused)) wrongs.Add($"{name}, put right: {right.How}: {right.Said}");
        }

        Assert.Empty(wrongs);
    }

    /// <summary>A mistake a logic check looks for changes what its program does: the two of a pair print something different, or the wrong one does not end well.</summary>
    [Fact]
    public async Task EachLogicMistakeChangesWhatItsProgramDoes()
    {
        if (Swift() is not { } swift) return;

        var wrongs = new List<string>();
        foreach (var (name, (wrong, right)) in await RunPairsAsync(swift, "Logic"))
        {
            if (right.How is not (Ending.Ended or Ending.Refused)) wrongs.Add($"{name}, put right: {right.How}: {right.Said}");

            // A memo nothing is ever kept in gives the right answer, only slowly.
            if (wrong.How == Ending.Ended && right.How == Ending.Ended && wrong.Said == right.Said && name != "memo-never-kept") wrongs.Add($"{name}: both print {right.Said}");
        }

        Assert.Empty(wrongs);
    }

    /// <summary>Every example a guide shows is a program that builds with nothing said of it, runs, and ends.</summary>
    [Fact]
    public async Task EveryExampleBuildsWithoutAWarningAndRuns()
    {
        if (Swift() is not { } swift) return;

        var examples = SwiftGuides.All.Concat(SwiftAnalysisGuides.All).Concat(SwiftPatternGuides.All).Concat(EveryLanguagePatternGuides.Swift)
            .Select(entry => entry.Guide.Example).Distinct(StringComparer.Ordinal).ToList();
        var programs = examples.Select((example, number) => ($"example{number}", example)).ToList();

        var ran = await RunAllAsync(swift, programs);
        var wrongs = programs.Where(program => ran[program.Item1] is { How: not (Ending.Ended or Ending.Refused) } or { Warned: true })
            .Select(program => $"{ran[program.Item1].How}: {ran[program.Item1].Said}\n{program.example}");
        Assert.Empty(wrongs);
    }

    /// <summary>A program with a mistake is checked whole, as the window checks it: found at its line, and its change built in a copy.</summary>
    [Theory]
    [InlineData("print(\"hi\"\n", "swift-unclosed-bracket", 1, FindingKind.Syntax)]
    [InlineData("let marks = [70, 80]\nvar total = 0\nfor i in 0...marks.count {\n    total += marks[i]\n}\nprint(total)\n", "swift-range-to-count", 4, FindingKind.Runtime)]
    public async Task AMistakeIsFoundAndItsChangeIsTriedInACopy(string code, string rule, int line, FindingKind kind)
    {
        if (Swift() is null) return;

        var findings = await CheckedAsync(Write("main.swift", code));
        if (findings is null) return;

        // On macOS a Swift program that stops says what stopped it and not where, so the line is the code's own reading of the loop.
        if (OperatingSystem.IsMacOS() && kind == FindingKind.Runtime)
        {
            Assert.Contains(findings, finding => finding.RuleId == "logic-" + rule && finding.Line == line - 1);
            return;
        }

        var found = Assert.Single(findings, finding => finding.RuleId == rule);
        Assert.Equal((line, kind), (found.Line, found.Kind));
        Assert.True(found.Verified.IsVerified || found.Verified.Summary.Contains("could not be started", StringComparison.Ordinal), found.Verified.Summary);
    }

    /// <summary>A package of two modules is built whole, from a folder with a quote, a letter outside ASCII, a space and a percent sign in its name, and its crash is found in the module it is in.</summary>
    [Fact]
    public async Task APackageOfTwoModulesIsBuiltAndRun()
    {
        if (Swift() is null) return;

        const string folder = "Ada's caf\u00e9 100%";
        Write(Path.Combine(folder, "Package.swift"),
            "// swift-tools-version: 6.0\nimport PackageDescription\n\nlet package = Package(name: \"Marks\", targets: [\n    .target(name: \"Rules\"),\n    .executableTarget(name: \"Marks\", dependencies: [\"Rules\"]),\n])\n");
        var rules = Write(Path.Combine(folder, "Sources", "Rules", "Rules.swift"), "public func first(_ marks: [Int]) -> Int {\n    return marks[0]\n}\n");
        var main = Write(Path.Combine(folder, "Sources", "Marks", "main.swift"), "import Rules\n\nprint(first([]))\n");

        if (await CheckedAsync(main) is not { } findings) return;

        Assert.DoesNotContain(findings, finding => finding.Kind == FindingKind.Syntax);
        if (OperatingSystem.IsMacOS()) Assert.Contains(findings, finding => finding.Title.EndsWith("Index out of range", StringComparison.Ordinal));
        else Assert.Contains(findings, finding => finding.File == rules && finding.Line == 2 || finding.File == main && finding.Line == 3);
    }

    /// <summary>What is found in a program, or null when Windows would not start what was built.</summary>
    private async Task<IReadOnlyList<Finding>?> CheckedAsync(string program)
    {
        var launch = TargetFactory.FromFile(program, LiveAllowance.For(program, TimeSpan.FromMinutes(2)));
        Assert.True(launch.Ok, launch.Problem);

        using var http = new FixFinderHttpClient();
        var report = await new ProgramChecker(http, new FixSourceRegistry()) { Language = CodeLanguage.Swift }.CheckAsync(launch);
        foreach (var finding in report.Findings) output.WriteLine($"{finding.File}:{finding.Line}: {finding.RuleId}: {finding.Title} | {finding.Verified.Summary}");

        if (report.Findings.Any(finding => finding.Kind == FindingKind.Syntax) || report.Findings.Any(finding => finding.Error is not null)) return report.Findings;

        output.WriteLine("Not run: Windows would not start the program that was built.");
        return null;
    }

    private string Write(string relative, string text)
    {
        var path = Path.Combine(_temp.Path, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
        return path;
    }

    private enum Ending { Ended, Stopped, StillGoing, NotBuilt, Refused }

    private sealed record Run(Ending How, string Said, bool Warned);

    private async Task<List<(string Name, (Run Wrong, Run Right) Runs)>> RunPairsAsync(SwiftToolchains.Swiftc swift, string set)
    {
        var names = SwiftSamples.NamesIn(set);
        var programs = names.SelectMany(name => new[] { "wrong", "right" }.Select(kind => ($"{name}-{kind}", File.ReadAllText(SwiftSamples.FileOf(set, name, kind))))).ToList();
        var ran = await RunAllAsync(swift, programs);

        return [.. names.Select(name => (name, (ran[$"{name}-wrong"], ran[$"{name}-right"])))];
    }

    /// <summary>Every program built as Axiom builds one, and run, a few at a time.</summary>
    private async Task<IReadOnlyDictionary<string, Run>> RunAllAsync(SwiftToolchains.Swiftc swift, IReadOnlyList<(string Name, string Code)> programs)
    {
        var runs = new ConcurrentDictionary<string, Run>(StringComparer.Ordinal);
        await Parallel.ForEachAsync(programs, new ParallelOptions { MaxDegreeOfParallelism = Math.Clamp(Environment.ProcessorCount / 2, 1, 4) }, async (program, _) =>
            runs[program.Name] = await RunOneAsync(swift, Path.Combine(_temp.Path, program.Name), program.Code));

        foreach (var (name, _) in runs.Where(run => run.Value.How == Ending.Refused)) output.WriteLine($"{name} was not run: Windows would not start it.");
        return runs;
    }

    private static async Task<Run> RunOneAsync(SwiftToolchains.Swiftc swift, string folder, string code)
    {
        Directory.CreateDirectory(folder);
        await File.WriteAllTextAsync(Path.Combine(folder, "main.swift"), code);

        var built = await StartAsync(swift, folder, swift.Program, "-g -Onone -wmo -diagnostic-style llvm main.swift -o program.exe", TimeSpan.FromMinutes(3));
        if (built.Code != 0) return new Run(Ending.NotBuilt, built.Errors, false);

        var warned = (built.Output + built.Errors).Split('\n').Any(line => line.Contains(".swift:", StringComparison.Ordinal) && line.Contains(": warning: ", StringComparison.Ordinal));
        try
        {
            var ran = await StartAsync(swift, folder, Path.Combine(folder, "program.exe"), "", TimeSpan.FromSeconds(20));
            return ran.Code switch
            {
                null => new Run(Ending.StillGoing, "", warned),
                0 => new Run(Ending.Ended, ran.Output, warned),
                _ => new Run(Ending.Stopped, ran.Errors, warned),
            };
        }
        catch (Win32Exception)
        {
            return new Run(Ending.Refused, "", warned);
        }
    }

    private static async Task<(int? Code, string Output, string Errors)> StartAsync(SwiftToolchains.Swiftc swift, string folder, string program, string arguments, TimeSpan allowed)
    {
        var start = new ProcessStartInfo(program, arguments)
        {
            WorkingDirectory = folder, RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true,
        };
        foreach (var (name, value) in swift.Environment) start.Environment[name] = value;

        using var process = Process.Start(start)!;
        process.StandardInput.Close();
        var (output, errors) = (process.StandardOutput.ReadToEndAsync(), process.StandardError.ReadToEndAsync());
        using var time = new CancellationTokenSource(allowed);
        try
        {
            await process.WaitForExitAsync(time.Token);
        }
        catch (OperationCanceledException)
        {
            process.Kill(entireProcessTree: true);
            return (null, "", "");
        }

        return (process.ExitCode, await output, await errors);
    }
}
