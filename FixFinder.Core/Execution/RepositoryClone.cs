using System.Diagnostics;
using System.Text.RegularExpressions;

namespace FixFinder.Core.Execution;

/// <summary>What cloning a repository came to: the folder it was cloned into, or why it was not.</summary>
public sealed record CloneResult(bool Ok, string? Folder, string Said);

/// <summary>
/// Clones a git repository into a folder on this computer, for its programs to be checked as a folder's are: with git,
/// which downloads it - only when somebody presses Clone, for the address they typed.
/// </summary>
/// <remarks>
/// Only an https or ssh address, or a folder on this computer, is cloned. Plain http is refused, as what it downloads can be
/// changed on its way; and so is every other form git takes - "ext::" runs a command - which is why the address is checked
/// against the forms allowed rather than against the ones refused. The address is given to git as one argument after
/// "--", so it is never read as an option. Git asks for no password at the terminal; a private repository is cloned with
/// the person's own git credentials, as git itself would clone it.
/// </remarks>
public static partial class RepositoryClone
{
    /// <summary>How long a clone is given before it is stopped.</summary>
    public static readonly TimeSpan TimeLimit = TimeSpan.FromMinutes(10);

    /// <summary>An ssh address as GitHub shows it: git@github.com:owner/repository.git.</summary>
    [GeneratedRegex(@"^[A-Za-z0-9._-]+@[A-Za-z0-9.-]+:[A-Za-z0-9._~/-]+$")]
    private static partial Regex ShortSshAddress();

    /// <summary>Why this address cannot be cloned, or null when it can.</summary>
    public static string? ProblemWith(string address)
    {
        var trimmed = address.Trim();
        if (trimmed.Length == 0) return "Type the address of the repository to clone.";
        if (trimmed.StartsWith('-')) return "An address cannot start with -.";

        if (Uri.TryCreate(trimmed, UriKind.Absolute, out var uri))
        {
            if (uri.Scheme == Uri.UriSchemeHttp)
                return "Axiom clones over https or ssh only, so what is downloaded cannot be changed on its way. Use the https address.";
            if (uri.Scheme is "https" or "ssh" && uri.Host.Length > 0) return null;
            if (uri.IsFile && Directory.Exists(uri.LocalPath)) return null;
        }

        if (ShortSshAddress().IsMatch(trimmed) || (Path.IsPathFullyQualified(trimmed) && Directory.Exists(trimmed))) return null;

        return "That is not the address of a repository Axiom can clone: give one starting https:// - as the Code button on GitHub shows it - " +
               "or a git@ address, or a folder on this computer.";
    }

    /// <summary>The folder git names a clone of this address: its last part, without .git.</summary>
    public static string NameOf(string address)
    {
        var trimmed = address.Trim().TrimEnd('/', '\\');
        var last = trimmed[(trimmed.LastIndexOfAny(['/', '\\', ':']) + 1)..];
        if (last.EndsWith(".git", StringComparison.OrdinalIgnoreCase)) last = last[..^4];

        var safe = new string([.. last.Where(character => !Path.GetInvalidFileNameChars().Contains(character))]);
        return safe.Length > 0 && safe.Trim('.').Length > 0 ? safe : "repository";
    }

    /// <summary>
    /// Clones the repository into a new folder in <paramref name="intoFolder"/>, named as git names it, and says what came of
    /// it: each line git prints as it works is passed to <paramref name="progress"/>.
    /// </summary>
    public static async Task<CloneResult> CloneAsync(string address, string intoFolder, CancellationToken cancellationToken, Action<string>? progress = null)
    {
        if (ProblemWith(address) is { } problem) return new CloneResult(false, null, problem);

        if (TargetFactory.FindOnPath("git") is not { } git)
            return new CloneResult(false, null, "git is not on this computer, or not on PATH, and Axiom clones a repository with git. Install git, then try again.");

        var target = Path.Combine(intoFolder, NameOf(address));
        if (Directory.Exists(target) && Directory.EnumerateFileSystemEntries(target).Any())
            return new CloneResult(false, null, $"{target} is already there and not empty, so nothing was cloned into it. Choose another folder.");

        var start = new ProcessStartInfo(git)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        foreach (var argument in new[] { "clone", "--progress", "--", address.Trim(), target }) start.ArgumentList.Add(argument);
        start.Environment["GIT_TERMINAL_PROMPT"] = "0";

        using var clone = new Process { StartInfo = start };
        var said = new List<string>();
        void Heard(string? line)
        {
            if (string.IsNullOrWhiteSpace(line)) return;

            // Both streams are read at once; one at a time reaches the list and whoever is told.
            lock (said)
            {
                said.Add(line.Trim());
                progress?.Invoke(line.Trim());
            }
        }

        clone.OutputDataReceived += (_, received) => Heard(received.Data);
        clone.ErrorDataReceived += (_, received) => Heard(received.Data);

        try
        {
            clone.Start();
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            return new CloneResult(false, null, $"git could not be started: {ex.Message}");
        }

        clone.BeginOutputReadLine();
        clone.BeginErrorReadLine();

        using var timeLimit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeLimit.CancelAfter(TimeLimit);

        try
        {
            await clone.WaitForExitAsync(timeLimit.Token);
        }
        catch (OperationCanceledException)
        {
            try { clone.Kill(entireProcessTree: true); }
            catch (InvalidOperationException) { }

            cancellationToken.ThrowIfCancellationRequested();
            return new CloneResult(false, null, $"The clone took longer than {TimeLimit.TotalMinutes:0} minutes and was stopped.");
        }

        if (clone.ExitCode == 0 && Directory.Exists(target)) return new CloneResult(true, target, $"Cloned {address.Trim()} into {target}.");

        string lastSaid;
        lock (said) lastSaid = said.LastOrDefault(line => line.StartsWith("fatal:", StringComparison.Ordinal)) ?? said.LastOrDefault() ?? "";
        return new CloneResult(false, null, $"git could not clone it{(lastSaid.Length > 0 ? $": {lastSaid}" : ".")}");
    }
}
