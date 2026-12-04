using FixFinder.Core.Checking;

namespace FixFinder.Tests;

/// <summary>
/// What the project page shows of a project's folder: its code in a tree, with build output, dependencies and other files
/// left out; and the package managers the files beside it name, the nearest first, up to the top of its repository.
/// </summary>
public class ProjectFolderTests : IDisposable
{
    private readonly TempFolder _temp = new();

    public void Dispose()
    {
        _temp.Dispose();
        GC.SuppressFinalize(this);
    }

    private string Made(string relative, string text = "")
    {
        var path = Path.Combine(_temp.Path, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
        return path;
    }

    [Fact]
    public void TheExplorerListsTheCodeFoldersFirstAndLeavesOutWhatIsNotOurs()
    {
        Made("project/main.py");
        Made("project/notes.txt");
        Made("project/grades/marks.py");
        Made("project/grades/data.csv");
        Made("project/node_modules/left/index.js");
        Made("project/.venv/lib/site.py");
        Made("project/images/logo.png");

        var root = ProjectFolder.Explore(Path.Combine(_temp.Path, "project"));

        Assert.Equal("project", root.Name);
        Assert.Equal(["grades", "main.py"], root.Children.Select(entry => entry.Name));
        Assert.True(root.Children[0].IsFolder);
        Assert.Equal(["marks.py"], root.Children[0].Children.Select(entry => entry.Name));
        Assert.Equal(Path.Combine(_temp.Path, "project", "grades", "marks.py"), root.Children[0].Children[0].Path);
    }

    [Fact]
    public void ThePackageManagersAreThoseTheFilesBesideItName()
    {
        Made("repository/.git/HEAD");
        Made("repository/package.json", "{}");
        Made("repository/yarn.lock");
        Made("repository/service/requirements.txt");
        var program = Made("repository/service/app/main.py");

        var managers = ProjectFolder.PackageManagersOf(program);

        // requirements.txt is one folder up, the Yarn project two; Yarn's lock file says Yarn looks after package.json, not npm.
        Assert.Equal(["pip", "Yarn"], managers.Select(seen => seen.Manager));
        Assert.Equal(Path.Combine("..", "requirements.txt"), managers[0].Manifest);
        Assert.Equal($"pip ({Path.Combine("..", "requirements.txt")})", managers[0].Said);
    }

    [Fact]
    public void AManifestAboveTheTopOfTheRepositoryIsNotTheProjects()
    {
        Made("outside/pom.xml");
        Made("outside/repository/.git/HEAD");
        Made("outside/repository/Grades.csproj");
        var program = Made("outside/repository/Program.cs");

        var managers = ProjectFolder.PackageManagersOf(program);

        Assert.Equal([new PackageManagerSeen("NuGet", "Grades.csproj")], managers);
    }
}
