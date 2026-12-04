using System.Diagnostics;
using FixFinder.Core.Execution;

namespace FixFinder.Tests;

/// <summary>
/// Cloning a repository to check it: only an https or ssh address, or a folder on this computer, is cloned - plain http,
/// git's "ext::" commands and anything starting with a dash are refused - into a folder named as git names it. Cloned here
/// from a repository made on this computer, so nothing is downloaded.
/// </summary>
public class RepositoryCloneTests : IDisposable
{
    private readonly TempFolder _temp = new();

    public void Dispose()
    {
        _temp.Dispose();
        GC.SuppressFinalize(this);
    }

    [Theory]
    [InlineData("https://github.com/owner/marks.git")]
    [InlineData("ssh://git@github.com/owner/marks.git")]
    [InlineData("git@github.com:owner/marks.git")]
    public void HttpsAndSshAddressesAreCloned(string address) => Assert.Null(RepositoryClone.ProblemWith(address));

    [Theory]
    [InlineData("", "Type the address")]
    [InlineData("http://github.com/owner/marks.git", "https or ssh only")]
    [InlineData("ext::sh -c touch% /tmp/pwned", "not the address of a repository")]
    [InlineData("--upload-pack=touch /tmp/pwned", "cannot start with -")]
    [InlineData("C:/no/such/folder/anywhere", "not the address of a repository")]
    public void OtherAddressesAreRefused(string address, string why) =>
        Assert.Contains(why, RepositoryClone.ProblemWith(address), StringComparison.Ordinal);

    [Theory]
    [InlineData("https://github.com/owner/marks.git", "marks")]
    [InlineData("https://github.com/owner/marks/", "marks")]
    [InlineData("git@github.com:owner/coursework-2026", "coursework-2026")]
    [InlineData("https://github.com/owner/.git", "repository")]
    public void TheCloneIsNamedAsGitNamesIt(string address, string name) => Assert.Equal(name, RepositoryClone.NameOf(address));

    [Fact]
    public async Task ARepositoryOnThisComputerIsClonedIntoAFolderOfItsName()
    {
        if (TargetFactory.FindOnPath("git") is not { } git) return;

        var origin = Path.Combine(_temp.Path, "marks");
        Directory.CreateDirectory(origin);
        await File.WriteAllTextAsync(Path.Combine(origin, "marks.py"), "print(sum([1, 2]) / 2)\n");
        foreach (var arguments in new[] { "init -q", "add marks.py", "-c user.name=Axiom -c user.email=axiom@example.invalid commit -q -m first" })
        {
            using var step = Process.Start(new ProcessStartInfo(git, arguments) { WorkingDirectory = origin, UseShellExecute = false, CreateNoWindow = true })!;
            await step.WaitForExitAsync();
            Assert.Equal(0, step.ExitCode);
        }

        var into = Path.Combine(_temp.Path, "clones");
        Directory.CreateDirectory(into);
        var heard = new List<string>();

        var cloned = await RepositoryClone.CloneAsync(origin, into, CancellationToken.None, heard.Add);

        Assert.True(cloned.Ok, cloned.Said);
        Assert.Equal(Path.Combine(into, "marks"), cloned.Folder);
        Assert.True(File.Exists(Path.Combine(into, "marks", "marks.py")));
        Assert.NotEmpty(heard);

        // Into a folder that is already there and not empty, nothing is cloned.
        var again = await RepositoryClone.CloneAsync(origin, into, CancellationToken.None);
        Assert.False(again.Ok);
        Assert.Contains("already there and not empty", again.Said, StringComparison.Ordinal);
    }
}
