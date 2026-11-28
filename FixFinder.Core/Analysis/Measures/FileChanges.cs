using FixFinder.Core.Execution;

namespace FixFinder.Core.Analysis.Measures;

/// <summary>
/// How often each of a program's own files has changed, read from the git history of the repository it is in: of the last
/// commits that changed any of them, how many changed each, and when the last of those was. A file changed often is one
/// whose code has been worked on most, and so where a mistake is likeliest to have come in. Only read - git log, run with no
/// pager and no prompt - so the repository is never changed; nothing at all for a program not in a git repository, or a
/// computer without git.
/// </summary>
public static class FileChanges
{
    /// <summary>The most files said, those changed most often first.</summary>
    public const int MostSaid = 5;

    /// <summary>How many of the last commits that changed any of the program's files are read.</summary>
    public const int CommitsRead = 200;

    /// <summary>What git log begins each commit's lines with, so its date is told apart from the files it changed.</summary>
    private const string CommitMark = "@@commit ";

    private static readonly TimeSpan GitTimeLimit = TimeSpan.FromSeconds(20);

    /// <summary>
    /// How often each file changed, most first - "grades.py: changed in 14 of the 50 commits read, last on 2026-11-20" -
    /// for the files of the program that git has a history of; nothing when none has one.
    /// </summary>
    public static async Task<IReadOnlyList<string>> OftenChangedAsync(IReadOnlyList<string> files, CancellationToken cancellationToken)
    {
        if (files.Count == 0 || TargetFactory.FindOnPath("git") is not { } git) return [];

        var folder = Path.GetDirectoryName(Path.GetFullPath(files[0]))!;
        var top = (await GitAsync(git, folder, "rev-parse --show-toplevel", cancellationToken)).FirstOrDefault();
        if (top is null || !Directory.Exists(top)) return [];

        var inRepository = files.Select(Path.GetFullPath)
            .Where(file => !Path.GetRelativePath(top, file).StartsWith("..", StringComparison.Ordinal))
            .ToDictionary(file => Path.GetRelativePath(top, file).Replace('\\', '/'), file => file, StringComparer.OrdinalIgnoreCase);
        if (inRepository.Count == 0) return [];

        var paths = string.Join(" ", inRepository.Keys.Select(path => $"\"{path}\""));
        var lines = await GitAsync(git, top, $"log -n {CommitsRead} --format=\"{CommitMark}%ad\" --date=short --name-only -- {paths}", cancellationToken);

        return Said(lines, inRepository);
    }

    /// <summary>The counts read from git log's lines, in words, most first; a file named as the repository names it, by its own name.</summary>
    internal static IReadOnlyList<string> Said(IReadOnlyList<string> logLines, IReadOnlyDictionary<string, string> filesByRepositoryPath)
    {
        var commits = 0;
        string? date = null;
        var changed = new Dictionary<string, (int Times, string Last)>(StringComparer.OrdinalIgnoreCase);
        foreach (var line in logLines)
        {
            if (line.StartsWith(CommitMark, StringComparison.Ordinal))
            {
                commits++;
                date = line[CommitMark.Length..].Trim();
                continue;
            }

            var path = line.Trim();
            if (path.Length == 0 || date is null || !filesByRepositoryPath.ContainsKey(path)) continue;
            changed[path] = changed.TryGetValue(path, out var known) ? (known.Times + 1, known.Last) : (1, date);
        }

        return [.. changed.OrderByDescending(file => file.Value.Times).ThenBy(file => file.Key, StringComparer.OrdinalIgnoreCase).Take(MostSaid)
            .Select(file => $"`{Path.GetFileName(filesByRepositoryPath[file.Key])}`: changed in {file.Value.Times} of the {commits} {(commits == 1 ? "commit" : "commits")} read, " +
                            $"last on {file.Value.Last}")];
    }

    /// <summary>What a git command printed, a line each; nothing when it failed, as it does outside a repository.</summary>
    private static async Task<IReadOnlyList<string>> GitAsync(string git, string folder, string arguments, CancellationToken cancellationToken)
    {
        try
        {
            var ran = await new TargetRunner().RunAsync(new TargetSpec
            {
                ExecutablePath = git,
                Arguments = $"--no-pager {arguments}",
                WorkingDirectory = folder,
                Timeout = GitTimeLimit,
                StandardInput = "",
                ExtraEnvironment = new Dictionary<string, string> { ["GIT_TERMINAL_PROMPT"] = "0", ["GIT_OPTIONAL_LOCKS"] = "0" },
            }, cancellationToken);

            return ran.Outcome == RunOutcome.ExitedClean
                ? [.. ran.Lines.Where(line => line.Stream == StreamKind.StdOut).Select(line => line.Text)]
                : [];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            return [];
        }
    }
}
