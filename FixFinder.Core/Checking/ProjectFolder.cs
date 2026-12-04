namespace FixFinder.Core.Checking;

/// <summary>A file or folder of a project, as the code explorer shows it: folders first, each with what it holds.</summary>
public sealed record ExplorerEntry(string Name, string Path, bool IsFolder, IReadOnlyList<ExplorerEntry> Children);

/// <summary>A package manager a project names, and the file that names it.</summary>
/// <param name="Manager">The package manager: pip, npm, Maven.</param>
/// <param name="Manifest">The file it was told by, from the project's folder: requirements.txt, package.json, pom.xml.</param>
public sealed record PackageManagerSeen(string Manager, string Manifest)
{
    public string Said => $"{Manager} ({Manifest})";
}

/// <summary>
/// What a project's folder holds, as the project page shows it: its code, for the explorer, and the package managers its
/// own files name. Reads names and nothing else; nothing is opened, built or run.
/// </summary>
public static class ProjectFolder
{
    /// <summary>The most entries the explorer lists, so a folder of thousands of files does not stall the window.</summary>
    public const int MostEntries = 500;

    /// <summary>How deep into a project's folder the explorer looks.</summary>
    public const int Deepest = 6;

    /// <summary>How many folders up from a program's own a manifest is looked for, stopping at a repository's top.</summary>
    public const int FoldersUpForManifests = 3;

    /// <summary>The files that name a package manager, by name, and the manager each names.</summary>
    private static readonly (string Manifest, string Manager)[] ManifestNames =
    [
        ("requirements.txt", "pip"),
        ("Pipfile", "Pipenv"),
        ("poetry.lock", "Poetry"),
        ("environment.yml", "conda"),
        ("environment.yaml", "conda"),
        ("yarn.lock", "Yarn"),
        ("pnpm-lock.yaml", "pnpm"),
        ("package.json", "npm"),
        ("pom.xml", "Maven"),
        ("build.gradle", "Gradle"),
        ("build.gradle.kts", "Gradle"),
        ("go.mod", "Go modules"),
        ("Cargo.toml", "Cargo"),
        ("Gemfile", "Bundler"),
        ("composer.json", "Composer"),
        ("pubspec.yaml", "pub"),
        ("mix.exs", "Mix"),
        ("rebar.config", "rebar3"),
        ("build.sbt", "sbt"),
        ("dune-project", "dune"),
    ];

    /// <summary>Project files of .NET, which name the NuGet packages dotnet restores.</summary>
    private static readonly string[] DotNetProjectExtensions = [".csproj", ".fsproj", ".vbproj"];

    /// <summary>
    /// The package managers the files beside a program name - in its folder, or up to three folders above it, stopping at the
    /// top of a git repository - the nearest first, each manager once. Yarn's or pnpm's lock file beside a package.json
    /// says that manager, not npm, looks after it.
    /// </summary>
    public static IReadOnlyList<PackageManagerSeen> PackageManagersOf(string programFile)
    {
        var seen = new List<PackageManagerSeen>();
        var folder = Path.GetDirectoryName(Path.GetFullPath(programFile));

        for (var foldersUp = 0; folder is not null && foldersUp <= FoldersUpForManifests; foldersUp++)
        {
            foreach (var (manifest, manager) in ManifestNames)
            {
                if (!File.Exists(Path.Combine(folder, manifest)) || seen.Any(already => already.Manager == manager)) continue;
                if (manager == "npm" && seen.Any(already => already.Manager is "Yarn" or "pnpm")) continue;
                seen.Add(new PackageManagerSeen(manager, RelativeTo(programFile, Path.Combine(folder, manifest))));
            }

            if (seen.All(already => already.Manager != "NuGet") && FirstDotNetProjectIn(folder) is { } project)
                seen.Add(new PackageManagerSeen("NuGet", RelativeTo(programFile, project)));

            if (Directory.Exists(Path.Combine(folder, ".git"))) break;
            folder = Path.GetDirectoryName(folder);
        }

        return seen;
    }

    /// <summary>
    /// The code in a project's folder, for the explorer: the files Axiom can check, in the folders that hold any, with
    /// build output, dependencies and caches left out; folders first, then files, each by name. At most
    /// <see cref="MostEntries"/> entries, and <see cref="Deepest"/> folders down.
    /// </summary>
    public static ExplorerEntry Explore(string folder)
    {
        var listed = 0;
        return new ExplorerEntry(Path.GetFileName(folder.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)) is { Length: > 0 } name ? name : folder,
            folder, IsFolder: true, EntriesIn(folder, 0, ref listed));
    }

    private static IReadOnlyList<ExplorerEntry> EntriesIn(string folder, int depth, ref int listed)
    {
        var entries = new List<ExplorerEntry>();
        if (listed >= MostEntries) return entries;

        if (depth < Deepest)
        {
            foreach (var below in NamesIn(() => Directory.GetDirectories(folder)))
            {
                var name = Path.GetFileName(below);
                if (ProjectScan.IsNotOurs(name) || name.StartsWith('.')) continue;

                var children = EntriesIn(below, depth + 1, ref listed);
                if (children.Count > 0) entries.Add(new ExplorerEntry(name, below, IsFolder: true, children));
                if (listed >= MostEntries) return entries;
            }
        }

        foreach (var file in NamesIn(() => Directory.GetFiles(folder)))
        {
            if (!ProjectScan.IsSource(file)) continue;

            entries.Add(new ExplorerEntry(Path.GetFileName(file), file, IsFolder: false, []));
            if (++listed >= MostEntries) break;
        }

        return entries;
    }

    private static IEnumerable<string> NamesIn(Func<string[]> read)
    {
        try
        {
            return read().OrderBy(path => path, StringComparer.OrdinalIgnoreCase);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    private static string? FirstDotNetProjectIn(string folder) =>
        NamesIn(() => Directory.GetFiles(folder))
            .FirstOrDefault(file => DotNetProjectExtensions.Contains(Path.GetExtension(file), StringComparer.OrdinalIgnoreCase));

    /// <summary>A manifest's path as seen from the program's folder: package.json, or ..\package.json above it.</summary>
    private static string RelativeTo(string programFile, string manifest) =>
        Path.GetRelativePath(Path.GetDirectoryName(Path.GetFullPath(programFile))!, manifest);
}
