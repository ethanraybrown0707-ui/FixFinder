using System.Text.RegularExpressions;

namespace FixFinder.Core.Sql;

/// <summary>A line of a script that is for SQLite's shell and not for the database: <c>.read tables.sql</c>.</summary>
/// <param name="Command">Its whole name, as the shell takes .head for .headers.</param>
internal sealed partial record SqlShellLine(string Command, IReadOnlyList<string> Given)
{
    /// <summary>In the order the shell tries them: what is written short means the first of these that starts so.</summary>
    private static readonly string[] Commands =
    [
        "backup", "bail", "cd", "changes", "databases", "dump", "echo", "eqp", "exit", "explain", "fullschema", "headers", "help", "import", "indexes", "load", "log", "mode", "nullvalue", "once", "open", "output",
        "parameter", "print", "prompt", "quit", "read", "recover", "restore", "save", "schema", "separator", "shell", "show", "stats", "system", "tables", "timeout", "timer", "trace", "version", "width",
    ];

    [GeneratedRegex(@"^\.(?<command>[A-Za-z]+)(?:\s+(?<given>.*?))?\s*$")]
    private static partial Regex Form();

    [GeneratedRegex(@"""(?<escaped>(?:[^""\\]|\\.)*)""|'(?<asIs>[^']*)'|(?<asIs>\S+)")]
    private static partial Regex Argument();

    /// <summary>What it gives the command, as one text.</summary>
    public string Whole => string.Join(' ', Given);

    public bool IsOn => Given is ["on" or "yes" or "1" or "true", ..];

    /// <summary>The line taken apart, or null for one that is another shell's: GO, or a / on its own.</summary>
    public static SqlShellLine? Of(SqlClientLine line)
    {
        if (Form().Match(line.Written.Trim()) is not { Success: true } form) return null;
        var written = form.Groups["command"].Value.ToLowerInvariant();
        return new SqlShellLine(Commands.FirstOrDefault(command => command.StartsWith(written, StringComparison.Ordinal)) ?? written,
            [.. Argument().Matches(form.Groups["given"].Value).Select(each => each.Groups["escaped"] is { Success: true } escaped ? Unescaped(escaped.Value) : each.Groups["asIs"].Value)]);
    }

    private static string Unescaped(string text) => Regex.Replace(text, @"\\(.)", escape => escape.Groups[1].Value switch { "t" => "\t", "n" => "\n", "r" => "\r", var other => other });
}
