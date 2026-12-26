using System.Collections.Concurrent;
using System.Text.RegularExpressions;
using FixFinder.Core.Execution;
using FixFinder.Core.Execution.Libraries;
using FixFinder.Core.Logic;

namespace FixFinder.Core.PreciseFixes.Verification;

/// <summary>
/// What a file of the program's own tests did in a copy of the program as it is and in a copy with a fix: how many passed and
/// failed each time, and which tests the fix made fail or pass. A test is the same test when its class, method and name are.
/// </summary>
public sealed record TestComparison(
    string TestFile, int PassedBefore, int FailedBefore, int PassedAfter, int FailedAfter, IReadOnlyList<string> BrokenByTheFix,
    IReadOnlyList<string> FixedByTheFix, VerificationStatus Status, string Said);

/// <summary>
/// The program's own tests - unittest and pytest files, JUnit classes and Node's test files - that use a file a fix changes,
/// run on a copy of the program as it is and on a copy with the fix, so a fix that makes a passing test fail is seen. The
/// tests are run as they are: never changed, never left out, and never made easier to pass.
/// </summary>
public static partial class ProgramTests
{
    /// <summary>The most files of tests run for one fix: each is run twice, once with it and once without.</summary>
    public const int MostTestFiles = 2;

    /// <summary>The most files looked at for tests in the program's folder and the folders in it.</summary>
    private const int MostFilesLookedAt = 2000;

    private static readonly HashSet<string> FoldersNotLookedIn = new(StringComparer.OrdinalIgnoreCase)
    {
        "node_modules", ".git", ".venv", "venv", "env", "__pycache__", "build", "target", "bin", "obj", "dist", ".idea", ".vs", ".gradle", "site-packages",
    };

    /// <summary>How many folders above the program's own are looked through for the project's own folder.</summary>
    private const int MostFoldersUp = 3;

    /// <summary>What marks a project's own folder: its tests may be in a folder beside the program's, such as tests/ beside src/.</summary>
    private static readonly string[] ProjectMarkers =
    [
        ".git", ".idea", ".vscode", "pyproject.toml", "setup.py", "setup.cfg", "requirements.txt", "Pipfile", "tox.ini", "pytest.ini", "conftest.py",
        "package.json", "pom.xml", "build.gradle", "build.gradle.kts", "settings.gradle", "settings.gradle.kts",
    ];

    [GeneratedRegex(@"^[ \t]*(?:from\s+(?:[\w.]*\.)?(?<module>\w+)\s+import\b|import\s+(?<modules>[\w.]+(?:\s*,\s*[\w.]+)*))", RegexOptions.Multiline)]
    private static partial Regex PythonImport();

    [GeneratedRegex(@"(?:require\s*\(|from\s+|import\s*\(?)\s*['""](?<path>[^'""]+)['""]")]
    private static partial Regex JavaScriptImport();

    /// <summary>
    /// The files of tests in the program's folder, and the folders in it, that use one of <paramref name="changedFiles"/> -
    /// import its module, require it, or name its class - at most <see cref="MostTestFiles"/>, nearest first.
    /// </summary>
    public static IReadOnlyList<string> Of(string root, IReadOnlyList<string> changedFiles)
    {
        if (!Directory.Exists(root) || changedFiles.Count == 0) return [];
        var extensions = changedFiles.Select(file => FamilyOf(Path.GetExtension(file))).Where(family => family is not null).SelectMany(family => family!).ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (extensions.Count == 0) return [];

        var found = new List<string>();
        var lookedAt = 0;
        foreach (var file in FilesUnder(root, extensions))
        {
            if (++lookedAt > MostFilesLookedAt) break;
            if (changedFiles.Any(changed => string.Equals(Path.GetFullPath(changed), Path.GetFullPath(file), StringComparison.OrdinalIgnoreCase))) continue;
            if (!IsTestFile(file) || !Uses(file, changedFiles)) continue;
            found.Add(file);
        }

        return [.. found.OrderBy(file => file.Count(character => character is '\\' or '/')).ThenBy(file => file, StringComparer.OrdinalIgnoreCase).Take(MostTestFiles)];
    }

    /// <summary>
    /// Where a program's tests are looked for: the nearest folder at or above the program's own, at most
    /// <see cref="MostFoldersUp"/> up, that marks a project - so tests/ beside src/ is found - or the program's own
    /// folder when none does, so a lone program's tests are never looked for across the folders around it.
    /// </summary>
    public static string SearchRootOf(string programRoot)
    {
        var folder = new DirectoryInfo(Path.GetFullPath(programRoot));
        for (var up = 0; up <= MostFoldersUp && folder is not null; up++, folder = folder.Parent)
        {
            if (ProjectMarkers.Any(marker => Path.Exists(Path.Combine(folder.FullName, marker)))) return folder.FullName;
        }

        return Path.GetFullPath(programRoot);
    }

    /// <summary>The folder a file of tests is run in a copy of: the innermost one holding the folder it runs from and the program's.</summary>
    public static string RunRootOf(string testFile, string programRoot) =>
        ProgramCopy.FolderHoldingAll([ProgramCopy.RootOf(testFile), programRoot]);

    /// <summary>Whether a file is one of the tests Axiom can run: a unittest or pytest file, a JUnit class, or Node's tests.</summary>
    public static bool IsTestFile(string file) => Path.GetExtension(file).ToLowerInvariant() switch
    {
        ".py" => PythonTests.FrameworkOf(file) is PythonTests.Framework.Unittest or PythonTests.Framework.Pytest,
        ".java" => JavaTests.FrameworkOf(file) != JavaTests.Framework.None,
        ".js" or ".mjs" or ".cjs" or ".ts" or ".mts" or ".cts" => NodeTests.AreItsTests(file),
        _ => false,
    };

    /// <summary>Whether a file of tests uses one of the changed files: imports its module, requires its path, or names its class.</summary>
    public static bool Uses(string testFile, IReadOnlyList<string> changedFiles)
    {
        string text;
        try
        {
            text = File.ReadAllText(testFile);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }

        foreach (var changed in changedFiles)
        {
            var stem = Path.GetFileNameWithoutExtension(changed);
            var uses = Path.GetExtension(testFile).ToLowerInvariant() switch
            {
                ".py" => PythonImport().Matches(text).Any(import =>
                    import.Groups["module"].Value == stem ||
                    import.Groups["modules"].Value.Split(',').Select(module => module.Trim().Split('.')[^1]).Contains(stem, StringComparer.Ordinal)),
                ".java" => Regex.IsMatch(text, $@"\b{Regex.Escape(stem)}\b"),
                _ => JavaScriptImport().Matches(text).Any(import =>
                    Path.GetFileNameWithoutExtension(import.Groups["path"].Value.Replace('/', Path.DirectorySeparatorChar)) == stem),
            };
            if (uses) return true;
        }

        return false;
    }

    /// <summary>
    /// Runs a file of tests in a copy of the program as it is - once for every fix, <paramref name="asItIs"/> keeping what it did -
    /// and in a copy with the fix's files written, and compares them: failed when a test that passed fails, or when they
    /// passed as they are and do not run with the fix; passed when none that passed fails; inconclusive when a run was
    /// stopped for time or the copy could not be built as it is.
    /// </summary>
    public static async Task<TestComparison> CompareAsync(
        string root, string testFile, IReadOnlyList<(string File, byte[] Bytes)> changed, TimeSpan perRun,
        ConcurrentDictionary<string, Task<TestRunSeen?>> asItIs, CancellationToken cancellationToken)
    {
        var name = Path.GetFileName(testFile);
        var before = await asItIs.GetOrAdd(testFile, _ => RunAsync(root, testFile, [], perRun, cancellationToken));
        if (before is null)
            return NotRun(testFile, ProgramCopy.TooLargeToCopy(root, ProgramCopy.MostFilesForTests) is { } tooLarge
                ? $"the tests in {name} were not run: {tooLarge}"
                : $"the tests in {name} could not be run in a copy of the program as it is");
        if (before.TimedOut)
        {
            // Every test passing with the change cannot have broken one that passed without it, so that much is settled.
            var withChange = await RunAsync(root, testFile, changed, perRun, cancellationToken);
            var stillRunning = $"the tests in {name} were still running after {perRun.TotalSeconds:0} seconds in a copy as it is";
            if (withChange is not { TimedOut: false, BuildFailed: false, Results.Count: > 0 } || withChange.Results.Any(test => test.Status != "SUCCESSFUL"))
                return NotSettled(testFile, stillRunning);
            var passedWithChange = Ids(withChange.Results, "SUCCESSFUL").Count;
            return new TestComparison(testFile, 0, 0, passedWithChange, 0, [], [], VerificationStatus.Passed,
                $"{stillRunning}; with the change all {Count(passedWithChange, "test")} passed");
        }

        if (before.Results.Count == 0) return NotRun(testFile, $"running {name} in a copy as it is reported no tests Axiom could read");

        var after = await RunAsync(root, testFile, changed, perRun, cancellationToken);
        var passedBefore = Ids(before.Results, "SUCCESSFUL");
        var failedBefore = Ids(before.Results, "FAILED");

        if (after is null || after.BuildFailed)
            return new TestComparison(testFile, passedBefore.Count, failedBefore.Count, 0, 0, [], [], VerificationStatus.Failed,
                $"the tests in {name} {(after?.BuildFailed == true ? "did not build" : "could not be run")} with the change, where they ran without it");
        if (after.TimedOut)
            return NotSettled(testFile, $"the tests in {name} were still running after {perRun.TotalSeconds:0} seconds with the change");

        var passedAfter = Ids(after.Results, "SUCCESSFUL");
        var failedAfter = Ids(after.Results, "FAILED");
        var broken = passedBefore.Where(test => !passedAfter.Contains(test)).Order(StringComparer.Ordinal).ToList();
        var mended = failedBefore.Where(passedAfter.Contains).Order(StringComparer.Ordinal).ToList();

        var counts = $"{name}: {passedBefore.Count} passed and {failedBefore.Count} failed without the change; {passedAfter.Count} passed and {failedAfter.Count} failed with it";
        if (broken.Count > 0)
            return new TestComparison(testFile, passedBefore.Count, failedBefore.Count, passedAfter.Count, failedAfter.Count, broken, mended, VerificationStatus.Failed,
                $"{counts} - {Count(broken.Count, "test")} that passed no longer {(broken.Count == 1 ? "does" : "do")}: {string.Join(", ", broken.Take(3).Select(Shown))}");

        // Tests still failing with the change break nothing that passed, but they are not met either: they do not settle it.
        if (failedAfter.Count > 0)
            return new TestComparison(testFile, passedBefore.Count, failedBefore.Count, passedAfter.Count, failedAfter.Count, broken, mended, VerificationStatus.Inconclusive,
                counts + (mended.Count > 0 ? $" - {Count(mended.Count, "test")} that failed now {(mended.Count == 1 ? "passes" : "pass")}," : " -") +
                $" but {Count(failedAfter.Count, "test")} still {(failedAfter.Count == 1 ? "fails" : "fail")}: {string.Join(", ", failedAfter.Order(StringComparer.Ordinal).Take(3).Select(Shown))}");

        return new TestComparison(testFile, passedBefore.Count, failedBefore.Count, passedAfter.Count, failedAfter.Count, broken, mended, VerificationStatus.Passed,
            counts + (mended.Count > 0 ? $" - {Count(mended.Count, "test")} that failed now {(mended.Count == 1 ? "passes" : "pass")}" : " - no test that passed fails"));
    }

    /// <summary>What one run of a file of tests showed: what each test did, and whether the run was stopped for time or did not build.</summary>
    public sealed record TestRunSeen(IReadOnlyList<TestReport.TestResult> Results, bool TimedOut, bool BuildFailed);

    /// <summary>Runs a file of tests in a copy of the whole program with the files given written into it; null when no copy could be made or run.</summary>
    private static async Task<TestRunSeen?> RunAsync(
        string root, string testFile, IReadOnlyList<(string File, byte[] Bytes)> changed, TimeSpan perRun, CancellationToken cancellationToken)
    {
        using var workspace = new LogicRepair.Workspace(root, testFile, ProgramCopy.MostFilesForTests);
        if (!workspace.Create()) return null;

        try
        {
            foreach (var (file, bytes) in changed)
            {
                // Only ever a file inside the copy: the program's own files are never written to while a fix is tried.
                var inCopy = Path.GetFullPath(ProgramCopy.InCopy(root, file, workspace.Folder));
                if (!inCopy.StartsWith(Path.GetFullPath(workspace.Folder) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)) return null;
                await File.WriteAllBytesAsync(inCopy, bytes, cancellationToken);
            }

            workspace.ForgetSavedBytecode();
            var plan = TargetFactory.FromFile(workspace.File, perRun);
            if (!plan.Ok || plan.Spec is null) return null;

            var runner = new TargetRunner();
            if (plan.Compile is { } compile)
            {
                var built = await runner.RunAsync(compile.WithTimeout(perRun * 2), cancellationToken);
                if (built.Outcome == RunOutcome.TimedOut) return new TestRunSeen([], TimedOut: true, BuildFailed: false);
                if (built.Outcome == RunOutcome.LaunchFailed) return null;
                if (built.ExitCode != 0) return new TestRunSeen([], TimedOut: false, BuildFailed: true);
            }

            var run = await runner.RunAsync(plan.Spec.WithTimeout(perRun), cancellationToken);
            if (run.Outcome is RunOutcome.LaunchFailed or RunOutcome.Cancelled) return null;
            return new TestRunSeen(TestReport.ResultsIn(run.Lines.Select(line => line.Text)), run.Outcome == RunOutcome.TimedOut, BuildFailed: false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static HashSet<string> Ids(IReadOnlyList<TestReport.TestResult> results, string status) =>
        results.Where(test => test.Status == status).Select(test => $"{test.ClassName}.{test.Method}.{test.Name}").ToHashSet(StringComparer.Ordinal);

    /// <summary>A test as the report names it: its method, or its name when it has no method.</summary>
    private static string Shown(string id)
    {
        var parts = id.Split('.');
        return parts.Length >= 2 && parts[^2].Length > 0 ? parts[^2] : parts[^1];
    }

    private static TestComparison NotRun(string testFile, string said) => new(testFile, 0, 0, 0, 0, [], [], VerificationStatus.NotRun, said);

    private static TestComparison NotSettled(string testFile, string said) => new(testFile, 0, 0, 0, 0, [], [], VerificationStatus.Inconclusive, said);

    private static string Count(int count, string noun) => $"{count} {noun}{(count == 1 ? "" : "s")}";

    /// <summary>The extensions of the files of tests that can test a file of this kind.</summary>
    private static string[]? FamilyOf(string extension) => extension.ToLowerInvariant() switch
    {
        ".py" => [".py"],
        ".java" => [".java"],
        ".js" or ".mjs" or ".cjs" or ".ts" or ".mts" or ".cts" => [".js", ".mjs", ".cjs", ".ts", ".mts", ".cts"],
        _ => null,
    };

    private static IEnumerable<string> FilesUnder(string root, IReadOnlySet<string> extensions)
    {
        var folders = new Queue<(string Folder, int Depth)>([(root, 0)]);
        while (folders.Count > 0)
        {
            var (folder, depth) = folders.Dequeue();
            string[] files, inside;
            try
            {
                files = Directory.GetFiles(folder);
                inside = depth < 3 ? Directory.GetDirectories(folder) : [];
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                continue;
            }

            foreach (var file in files.Order(StringComparer.OrdinalIgnoreCase))
            {
                if (extensions.Contains(Path.GetExtension(file))) yield return file;
            }

            foreach (var next in inside.Order(StringComparer.OrdinalIgnoreCase))
            {
                if (!FoldersNotLookedIn.Contains(Path.GetFileName(next))) folders.Enqueue((next, depth + 1));
            }
        }
    }
}
