using System.Text.RegularExpressions;
using FixFinder.Core.Execution;

namespace FixFinder.Core.Analysis.Measures;

/// <summary>One of the program's files, how many of the commits read changed it, and the date of the last of them.</summary>
public sealed record FileChanged(string File, int Times, string Last)
{
    /// <summary>How many of the commits that changed it say in their first line that they fix something: fix, fixed, bug, hotfix.</summary>
    public int Fixes { get; init; }

    /// <summary>How many people made the commits that changed it, by the author's name git keeps.</summary>
    public int Authors { get; init; }
}

/// <summary>What the git history of the program's repository says of its files: how many commits were read, and each file they changed.</summary>
public sealed record ChangeHistory(int CommitsRead, IReadOnlyList<FileChanged> Files)
{
    /// <summary>How many people made the commits read, by the author's name git keeps.</summary>
    public int AuthorsRead { get; init; }

    /// <summary>How many of the commits read changed each file, by its full path; a file none changed is not in it.</summary>
    public IReadOnlyDictionary<string, int> TimesByFile => Files.ToDictionary(file => file.File, file => file.Times, StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// How often each file changed, most first, at most <see cref="FileChanges.MostSaid"/> - "`grades.py`: changed in 14 of
    /// the 50 commits read, last on 2026-11-20".
    /// </summary>
    public IReadOnlyList<string> Said =>
        [.. Files.OrderByDescending(file => file.Times).ThenBy(file => file.File, StringComparer.OrdinalIgnoreCase).Take(FileChanges.MostSaid)
            .Select(file => $"`{Path.GetFileName(file.File)}`: changed in {file.Times} of the {CommitsRead} {(CommitsRead == 1 ? "commit" : "commits")} read, last on {file.Last}")];
}

/// <summary>
/// How often each of a program's own files has changed, read from the git history of the repository it is in: of the last
/// commits that changed any of them, how many changed each, and when the last of those was. A file changed often is one
/// whose code has been worked on most, and so where a mistake is likeliest to have come in. Only read - git log, run with no
/// pager and no prompt - so the repository is never changed; nothing at all for a program not in a git repository, or a
/// computer without git.
/// </summary>
public static partial class FileChanges
{
    /// <summary>The most files said, those changed most often first.</summary>
    public const int MostSaid = 5;

    /// <summary>How many of the last commits that changed any of the program's files are read.</summary>
    public const int CommitsRead = 200;

    /// <summary>What git log begins each commit's lines with, so its date is told apart from the files it changed.</summary>
    private const string CommitMark = "@@commit ";

    /// <summary>A commit's first line that says it fixes something: fix, fixes, fixed, fixing, bug, bugs, bugfix, hotfix - each a whole word.</summary>
    [GeneratedRegex(@"\b(?:fix|fixes|fixed|fixing|bug|bugs|bugfix|hotfix)\b", RegexOptions.IgnoreCase)]
    private static partial Regex SaysItFixes();

    private static readonly TimeSpan GitTimeLimit = TimeSpan.FromSeconds(20);

    /// <summary>
    /// How often each file changed, most first - "grades.py: changed in 14 of the 50 commits read, last on 2026-11-20" -
    /// for the files of the program that git has a history of; nothing when none has one.
    /// </summary>
    public static async Task<IReadOnlyList<string>> OftenChangedAsync(IReadOnlyList<string> files, CancellationToken cancellationToken) =>
        (await ReadAsync(files, cancellationToken))?.Said ?? [];

    /// <summary>
    /// What the git history says of the program's files; null for a program in no git repository, none of whose files is
    /// in its repository, or a computer without git.
    /// </summary>
    public static async Task<ChangeHistory?> ReadAsync(IReadOnlyList<string> files, CancellationToken cancellationToken)
    {
        if (files.Count == 0 || TargetFactory.FindOnPath("git") is not { } git) return null;

        var folder = Path.GetDirectoryName(Path.GetFullPath(files[0]))!;
        var top = (await GitAsync(git, folder, "rev-parse --show-toplevel", cancellationToken)).FirstOrDefault();
        if (top is null || !Directory.Exists(top)) return null;

        var inRepository = files.Select(Path.GetFullPath)
            .Where(file => !Path.GetRelativePath(top, file).StartsWith("..", StringComparison.Ordinal))
            .ToDictionary(file => Path.GetRelativePath(top, file).Replace('\\', '/'), file => file, StringComparer.OrdinalIgnoreCase);
        if (inRepository.Count == 0) return null;

        var paths = string.Join(" ", inRepository.Keys.Select(path => $"\"{path}\""));
        var lines = await GitAsync(git, top, $"log -n {CommitsRead} --format=\"{CommitMark}%ad%x09%an%x09%s\" --date=short --name-only -- {paths}", cancellationToken);

        return Read(lines, inRepository);
    }

    /// <summary>
    /// The history read from git log's lines: the commits it lists, each of the program's files they changed, and who made
    /// them. A commit's line is its date, its author and its first line, a tab between each; one of its date alone is read too.
    /// </summary>
    internal static ChangeHistory Read(IReadOnlyList<string> logLines, IReadOnlyDictionary<string, string> filesByRepositoryPath)
    {
        var commits = 0;
        string? date = null;
        string? author = null;
        var fixes = false;
        var authorsRead = new HashSet<string>(StringComparer.Ordinal);
        var changed = new Dictionary<string, (int Times, string Last, int Fixes, HashSet<string> Authors)>(StringComparer.OrdinalIgnoreCase);
        foreach (var line in logLines)
        {
            if (line.StartsWith(CommitMark, StringComparison.Ordinal))
            {
                commits++;
                var parts = line[CommitMark.Length..].Split('\t', 3);
                date = parts[0].Trim();
                author = parts.Length > 1 ? parts[1].Trim() : null;
                fixes = parts.Length > 2 && SaysItFixes().IsMatch(parts[2]);
                if (author is { Length: > 0 }) authorsRead.Add(author);
                continue;
            }

            var path = line.Trim();
            if (path.Length == 0 || date is null || !filesByRepositoryPath.ContainsKey(path)) continue;
            var known = changed.TryGetValue(path, out var seen) ? seen : (Times: 0, Last: date, Fixes: 0, Authors: new HashSet<string>(StringComparer.Ordinal));
            if (author is { Length: > 0 }) known.Authors.Add(author);
            changed[path] = (known.Times + 1, known.Last, known.Fixes + (fixes ? 1 : 0), known.Authors);
        }

        return new ChangeHistory(commits,
            [.. changed.Select(file => new FileChanged(filesByRepositoryPath[file.Key], file.Value.Times, file.Value.Last) { Fixes = file.Value.Fixes, Authors = file.Value.Authors.Count })])
        {
            AuthorsRead = authorsRead.Count,
        };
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
