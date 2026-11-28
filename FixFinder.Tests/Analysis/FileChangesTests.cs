using System.Diagnostics;
using FixFinder.Core.Analysis.Measures;
using FixFinder.Core.Execution;

namespace FixFinder.Tests;

/// <summary>
/// How often a program's own files have changed, read from the git history of a repository made for the test with
/// commits on dates of its own: each file's count and last date, the most changed first, a file of the repository that
/// is not the program's left out, and nothing for a folder that is in no repository.
/// </summary>
public class FileChangesTests : IDisposable
{
    private readonly TempFolder _temp = new();

    public void Dispose()
    {
        _temp.Dispose();
        GC.SuppressFinalize(this);
    }

    /// <summary>Runs git in the test's repository, its commits dated as given and never signed; false when git is not here.</summary>
    private bool Git(string arguments, string? date = null)
    {
        if (TargetFactory.FindOnPath("git") is not { } git) return false;

        var start = new ProcessStartInfo(git, $"-c user.name=Tester -c user.email=tester@example.com -c commit.gpgsign=false {arguments}")
        {
            WorkingDirectory = _temp.Path,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        if (date is not null)
        {
            start.Environment["GIT_AUTHOR_DATE"] = $"{date}T12:00:00";
            start.Environment["GIT_COMMITTER_DATE"] = $"{date}T12:00:00";
        }

        using var process = Process.Start(start)!;
        process.WaitForExit();
        return process.ExitCode == 0;
    }

    private void Commit(string file, string text, string date)
    {
        File.WriteAllText(Path.Combine(_temp.Path, file), text);
        Assert.True(Git($"add {file}"));
        Assert.True(Git($"commit -q -m \"change {file}\"", date));
    }

    [Fact]
    public async Task EachFileIsCountedWithItsLastChangeTheMostChangedFirst()
    {
        if (!Git("init -q")) return;
        Commit("grades.py", "print(1)\n", "2026-10-01");
        Commit("stats.py", "print(2)\n", "2026-10-05");
        Commit("grades.py", "print(3)\n", "2026-10-09");
        Commit("notes.txt", "not the program's\n", "2026-10-12");
        Commit("grades.py", "print(4)\n", "2026-10-20");

        var changed = await FileChanges.OftenChangedAsync([Path.Combine(_temp.Path, "grades.py"), Path.Combine(_temp.Path, "stats.py")], CancellationToken.None);

        Assert.Equal([
            "`grades.py`: changed in 3 of the 4 commits read, last on 2026-10-20",
            "`stats.py`: changed in 1 of the 4 commits read, last on 2026-10-05",
        ], changed);
    }

    [Fact]
    public async Task AFolderInNoRepositoryHasNone()
    {
        var file = Path.Combine(_temp.Path, "alone.py");
        await File.WriteAllTextAsync(file, "print(1)\n");

        Assert.Empty(await FileChanges.OftenChangedAsync([file], CancellationToken.None));
    }
}
