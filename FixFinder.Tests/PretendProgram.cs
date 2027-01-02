using System.Text;
using System.Text.RegularExpressions;

namespace FixFinder.Tests;

/// <summary>
/// A program of a test's own - a Node.js that answers only what the test needs, say - written as a batch file, which is what it is on
/// Windows. On Linux and macOS the same lines are written as the shell script that does what they do: answer a question by its first
/// argument, print, add a line to a file beside itself, answer each line it reads, or hand everything to the real program.
/// </summary>
internal static partial class PretendProgram
{
    /// <summary>What a program of this name is called here: node.cmd on Windows, and node elsewhere.</summary>
    public static string Named(string name) => OperatingSystem.IsWindows() ? name + ".cmd" : name;

    /// <summary>Writes the program, in a folder made for it when there is none, and gives back where it is.</summary>
    public static string Write(string folder, string name, string batch)
    {
        Directory.CreateDirectory(folder);
        var program = Path.Combine(folder, Named(name));

        if (OperatingSystem.IsWindows())
        {
            File.WriteAllText(program, batch.ReplaceLineEndings("\r\n"));
            return program;
        }

        File.WriteAllText(program, AsAShellScript(batch));
        File.SetUnixFileMode(program, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        return program;
    }

    /// <summary>What a program is given, as one says it with %*: Windows hands over the quotes around each argument as well.</summary>
    public static string Given(string arguments) => OperatingSystem.IsWindows() ? arguments : arguments.Replace("\"", "", StringComparison.Ordinal);

    [GeneratedRegex(@"^if ""%~1""==""(?<asked>[^""]*)"" (?<then>.+)$")]
    private static partial Regex WhenAsked();

    [GeneratedRegex(@"^echo (?<said>.*?)(?<where>>> ""%~dp0(?<file>[^""]+)""| 1>&2)?$")]
    private static partial Regex Said();

    internal static string AsAShellScript(string batch)
    {
        var script = new StringBuilder("#!/bin/sh\n");
        foreach (var line in batch.ReplaceLineEndings("\n").Split('\n').Select(line => line.Trim()).Where(line => line.Length > 0)) script.Append(InShell(line)).Append('\n');
        return script.ToString();
    }

    private static string InShell(string line)
    {
        if (WhenAsked().Match(line) is { Success: true } asked)
        {
            var when = $"if [ \"$1\" = '{asked.Groups["asked"].Value}' ]; then";
            return asked.Groups["then"].Value == "(" ? when : $"{when} {InShell(asked.Groups["then"].Value)}; fi";
        }

        if (Said().Match(line) is { Success: true } said)
        {
            var words = "'" + said.Groups["said"].Value.Replace("'", "'\\''", StringComparison.Ordinal).Replace("%*", "'\"$*\"'", StringComparison.Ordinal) + "'";
            var where = said.Groups["file"] is { Success: true } file ? $" >> \"$(dirname \"$0\")/{file.Value}\"" : said.Groups["where"].Success ? " >&2" : "";
            return $"printf '%s\\n' {words}{where}";
        }

        return line switch
        {
            "@echo off" or "set \"asked=\"" => ":",
            ")" => "fi",
            ":next" => "while true; do",
            "goto next" => "done",
            "set /p asked=" => "IFS= read -r asked || asked=",
            "if not defined asked exit /b 0" => "if [ -z \"$asked\" ]; then exit 0; fi",
            _ when line.StartsWith("exit /b ", StringComparison.Ordinal) => "exit " + line["exit /b ".Length..],
            _ when line.StartsWith('"') && line.EndsWith(" %*", StringComparison.Ordinal) => line[..^" %*".Length] + " \"$@\"",
            _ => throw new ArgumentException($"A pretend program has a line there is no shell for: {line}", nameof(line)),
        };
    }
}
