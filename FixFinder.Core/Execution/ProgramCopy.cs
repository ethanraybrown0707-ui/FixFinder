using System.Collections.Concurrent;

namespace FixFinder.Core.Execution;

/// <summary>
/// Copies a program somewhere private, laid out as it is, so a changed version of it can be built and run without
/// FixFinder writing anything into the person's own folder.
/// </summary>
/// <remarks>
/// The copy holds the program's files as well as its source: a program that reads scores.txt when it runs needs
/// scores.txt beside it in the copy too, or the copy fails where the original would not and the change being tried is
/// blamed for it.
/// </remarks>
public static class ProgramCopy
{
    /// <summary>Folders that are build output, tools' own state or downloaded packages - never part of the program.</summary>
    public static readonly IReadOnlySet<string> NotCopied = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "bin", "obj", ".git", ".vs", ".idea", "node_modules", "__pycache__", ".venv", "venv", "target", "build", "out",
    };

    /// <summary>Whether a folder of the program is copied: not one of those, nor a cmake-build-debug or other folder CLion builds in.</summary>
    public static bool IsCopied(string folderName) =>
        !NotCopied.Contains(folderName) && !folderName.StartsWith("cmake-build-", StringComparison.OrdinalIgnoreCase);

    /// <summary>More files than this is more than a program's worth - a whole Documents folder, say - and is not copied.</summary>
    public const int MostFiles = 300;

    /// <summary>
    /// The most files copied to run a program's own tests in: a project with its tests beside it - a folder of programs and a
    /// folder of their tests, as QuixBugs has, 410 files - is more than a program's worth, and the tests cannot be run without it.
    /// </summary>
    public const int MostFilesForTests = 1000;

    public const long MostBytes = 50 * 1024 * 1024;

    /// <summary>
    /// The folder a copy of the program has to hold: for Java, Kotlin, C and C++ the one that holds both its source and the
    /// folder it starts from; for C# its project; for Go its module; for Swift its package; for a Python package the folder it is run from.
    /// </summary>
    public static string RootOf(string file)
    {
        var extension = Path.GetExtension(file).ToLowerInvariant();

        return extension switch
        {
            _ when WorkingFolder.Chooses(file) => WorkingFolder.CopyRoot(file),
            ".cs" when ProgramLayout.CSharpProject(file) is { } project => Path.GetDirectoryName(project)!,
            ".go" when ProgramLayout.GoPackageOf(file).Module is { } module => module,
            ".scala" or ".sc" => ScalaProgram.Of(file).Folder,
            ".swift" => SwiftProgram.Of(file).Folder,
            ".py" when NotebookScript.Of(file) is { } notebook => Path.GetDirectoryName(notebook.Notebook)!,
            ".py" => FolderHoldingAll([ProgramLayout.PythonModule(file)?.Folder ?? Path.GetDirectoryName(Path.GetFullPath(file))!, .. ProgramLayout.PythonImportFoldersOfTests(file), .. PytestUses(file)]),
            // Tests for Node.js's test runner bring in the program's files by paths of their own, ../src/grades.js among them.
            ".js" or ".mjs" or ".cjs" or ".ts" or ".mts" or ".cts" when NodeTests.AreItsTests(file) =>
                FolderHoldingAll([Path.GetDirectoryName(Path.GetFullPath(file))!, .. ProgramLayout.JavaScriptImports(file).Select(imported => Path.GetDirectoryName(imported)!)]),
            _ => Path.GetDirectoryName(file)!,
        };
    }

    /// <summary>
    /// The folders above a file of tests pytest runs that it uses when it runs them: where its settings and conftest.py
    /// files are, and the folders its settings tell it to look for modules in - so a copy of the tests runs as they do.
    /// </summary>
    private static IEnumerable<string> PytestUses(string file) =>
        PythonTests.FrameworkOf(file) == PythonTests.Framework.Pytest ? [.. ProgramLayout.PytestFoldersAbove(file), .. ProgramLayout.PytestPythonPath(file)] : [];

    /// <summary>The innermost folder that holds every one of these: a test file's own and the folder of the modules it imports.</summary>
    internal static string FolderHoldingAll(IReadOnlyList<string> folders)
    {
        var holding = Path.GetFullPath(folders[0]);

        foreach (var folder in folders.Skip(1).Select(Path.GetFullPath))
        {
            while (!(folder + Path.DirectorySeparatorChar).StartsWith(holding.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) &&
                   Path.GetDirectoryName(holding) is { } parent)
            {
                holding = parent;
            }
        }

        return holding;
    }

    /// <summary>
    /// Where the chosen file goes in a copy of the program made at <paramref name="copy"/>: where it is under the program's
    /// folder - or, for the script of a notebook's code, which FixFinder wrote to the temp folder, beside the copies of
    /// the notebook's own files, which is where it runs from.
    /// </summary>
    public static string InCopy(string root, string chosen, string copy)
    {
        var relative = Path.GetRelativePath(root, chosen);
        var outside = relative.StartsWith("..", StringComparison.Ordinal) || Path.IsPathRooted(relative);

        return Path.Combine(copy, outside ? Path.GetFileName(chosen) : relative);
    }

    /// <summary>
    /// Copies everything under <paramref name="root"/> into <paramref name="destination"/>, laid out the same way - or
    /// nothing at all, returning false, when it holds more than a program's worth of files.
    /// </summary>
    /// <summary>The copies being run just now, and the folder each was copied from.</summary>
    private static readonly ConcurrentDictionary<string, string> Originals = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Records that a folder is a copy of the program's folder, so what is read from the program rather than run - the
    /// libraries its pom.xml or its IDE settings name, which the copy leaves out - is read from the original.
    /// </summary>
    public static void Remember(string copy, string original) => Originals[Path.GetFullPath(copy)] = Path.GetFullPath(original);

    public static void Forget(string copy) => Originals.TryRemove(Path.GetFullPath(copy), out _);

    /// <summary>Where a file or folder in a copy of a program was copied from, or the path itself when it is in no copy.</summary>
    public static string OriginalOf(string path)
    {
        foreach (var (copy, original) in Originals)
        {
            if (string.Equals(path, copy, StringComparison.OrdinalIgnoreCase)) return original;

            if (path.StartsWith(copy + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                return Path.Combine(original, Path.GetRelativePath(copy, path));
        }

        return path;
    }

    /// <summary>Where a path of the original program is in the copy a file is in, or the path itself when the file is in no copy.</summary>
    public static string InCopyOf(string file, string originalPath)
    {
        foreach (var (copy, original) in Originals)
        {
            if (file.StartsWith(copy + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) &&
                (originalPath + Path.DirectorySeparatorChar).StartsWith(original + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            {
                return Path.Combine(copy, Path.GetRelativePath(original, originalPath));
            }
        }

        return originalPath;
    }

    public static bool TryCopyWhole(string root, string destination, int mostFiles = MostFiles)
    {
        var (files, tooLarge) = FilesToCopy(root, mostFiles);
        if (tooLarge is not null) return false;

        foreach (var file in files)
        {
            var target = Path.Combine(destination, Path.GetRelativePath(root, file));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(file, target, overwrite: true);
        }

        if (Directory.EnumerateFiles(root, "*.csproj").Any()) KeepDotnetSdkChoice(root, destination);

        Remember(destination, root);
        return true;
    }

    /// <summary>Why a folder is too large to be copied whole, in words, or null when it is not.</summary>
    public static string? TooLargeToCopy(string root, int mostFiles = MostFiles) => FilesToCopy(root, mostFiles).TooLarge;

    /// <summary>The files a whole copy of a folder takes, or why it takes none: more than <paramref name="mostFiles"/> files, or <see cref="MostBytes"/> bytes.</summary>
    private static (List<string> Files, string? TooLarge) FilesToCopy(string root, int mostFiles)
    {
        var files = new List<string>();
        var pending = new Stack<string>([root]);
        long bytes = 0;

        while (pending.Count > 0)
        {
            var directory = pending.Pop();

            foreach (var sub in Directory.EnumerateDirectories(directory))
                if (IsCopied(Path.GetFileName(sub))) pending.Push(sub);

            foreach (var file in Directory.EnumerateFiles(directory))
            {
                files.Add(file);
                bytes += new FileInfo(file).Length;
                if (files.Count > mostFiles) return ([], $"{Path.GetFileName(root)} holds more than {mostFiles} files, more than Axiom copies to run in");
                if (bytes > MostBytes) return ([], $"{Path.GetFileName(root)} holds more than {MostBytes / (1024 * 1024)} MB, more than Axiom copies to run in");
            }
        }

        return (files, null);
    }

    /// <summary>
    /// The global.json that chooses the .NET SDK a C# program is built with - in its folder or one above it - put at the
    /// top of a copy of it, so the copy is built with the SDK the program is, as dotnet looks for one above where it builds.
    /// </summary>
    public static void KeepDotnetSdkChoice(string programFolder, string copyFolder)
    {
        if (DotnetSdks.GlobalJsonAbove(programFolder) is not { } globalJson) return;

        try
        {
            File.Copy(globalJson, Path.Combine(copyFolder, "global.json"), overwrite: false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }
}
