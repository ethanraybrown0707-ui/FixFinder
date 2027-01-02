using System.Text;

namespace FixFinder.Core.Execution;

/// <summary>
/// A build of more than one step, as one program to start: a batch file run by Windows' command prompt, or a script run by sh
/// elsewhere. It stops at the first step that fails, with that step's exit code.
/// </summary>
internal sealed class BuildSteps(string remark)
{
    private abstract record Step;

    private sealed record GoTo(string Folder) : Step;

    private sealed record Copy(string File, string Name) : Step;

    private sealed record Run(string Program, string Arguments) : Step;

    private readonly List<Step> _steps = [];

    /// <summary>Every step after this one starts from this folder.</summary>
    public BuildSteps StartingFrom(string folder) => With(new GoTo(folder.TrimEnd(Path.DirectorySeparatorChar)));

    /// <summary>Copies a file into the folder the steps start from, under this name.</summary>
    public BuildSteps Copying(string file, string name) => With(new Copy(file, name));

    public BuildSteps Running(string program, string arguments) => With(new Run(program, arguments));

    private BuildSteps With(Step step)
    {
        _steps.Add(step);
        return this;
    }

    /// <summary>Writes the steps into a folder, under a name without its ending, and gives the program and the arguments that run them.</summary>
    public (string Program, string Arguments) WrittenTo(string folder, string name)
    {
        Directory.CreateDirectory(folder);
        var file = Path.Combine(folder, name + (OperatingSystem.IsWindows() ? ".cmd" : ".sh"));
        File.WriteAllText(file, OperatingSystem.IsWindows() ? AsABatchFile() : AsAShellScript(), new UTF8Encoding(false));
        return OperatingSystem.IsWindows() ? ("cmd.exe", $"/c \"{file}\"") : ("/bin/sh", $"\"{file}\"");
    }

    internal string AsABatchFile()
    {
        static string Escaped(string command) => command.Replace("%", "%%", StringComparison.Ordinal);

        return string.Join("\r\n", ["@echo off", $"rem {remark}", "chcp 65001 >nul", .. _steps.SelectMany(step => step switch
        {
            GoTo to => new[] { Escaped($"cd /d \"{to.Folder}\"") },
            Copy copy => [Escaped($"copy /y \"{copy.File}\" \"{copy.Name}\" >nul"), "if errorlevel 1 (echo Axiom: could not copy a file of the program to build it & exit /b 1)"],
            Run run => [Escaped($"\"{run.Program}\" {run.Arguments}"), "if not \"%errorlevel%\"==\"0\" exit /b %errorlevel%"],
            _ => throw new InvalidOperationException($"No way to write {step}."),
        }), "exit /b 0", ""]);
    }

    internal string AsAShellScript() => string.Join("\n", ["#!/bin/sh", $"# {remark}", .. _steps.Select(step => step switch
    {
        GoTo to => $"cd {Quoted(to.Folder)} || exit 1",
        Copy copy => $"cp {Quoted(copy.File)} {Quoted(copy.Name)} || {{ echo 'Axiom: could not copy a file of the program to build it'; exit 1; }}",
        Run run => string.Join(" ", [Quoted(run.Program), .. ArgumentsIn(run.Arguments).Select(Quoted)]) + " || exit $?",
        _ => throw new InvalidOperationException($"No way to write {step}."),
    }), "exit 0", ""]);

    /// <summary>A word as sh takes it exactly as it is written, whatever is in it.</summary>
    private static string Quoted(string word) => "'" + word.Replace("'", "'\\''", StringComparison.Ordinal) + "'";

    /// <summary>
    /// The arguments in a command line, as .NET takes them apart to start a program outside Windows: white space parts them but inside
    /// double quotes, and a backslash is itself but before a double quote.
    /// </summary>
    internal static IReadOnlyList<string> ArgumentsIn(string commandLine)
    {
        var arguments = new List<string>();
        var argument = new StringBuilder();
        var isStarted = false;
        var isQuoted = false;

        for (var at = 0; at < commandLine.Length; at++)
        {
            var backslashes = 0;
            while (at < commandLine.Length && commandLine[at] == '\\')
            {
                backslashes++;
                at++;
            }

            var isBeforeAQuote = at < commandLine.Length && commandLine[at] == '"';
            argument.Append('\\', isBeforeAQuote ? backslashes / 2 : backslashes);
            isStarted |= backslashes > 0;
            if (at == commandLine.Length) break;

            if (isBeforeAQuote && backslashes % 2 == 1)
            {
                argument.Append('"');
            }
            else if (isBeforeAQuote)
            {
                isStarted = true;
                if (isQuoted && at + 1 < commandLine.Length && commandLine[at + 1] == '"')
                {
                    argument.Append('"');
                    at++;
                }
                else
                {
                    isQuoted = !isQuoted;
                }
            }
            else if (char.IsWhiteSpace(commandLine[at]) && !isQuoted)
            {
                if (isStarted) arguments.Add(argument.ToString());
                argument.Clear();
                isStarted = false;
            }
            else
            {
                isStarted = true;
                argument.Append(commandLine[at]);
            }
        }

        if (isStarted) arguments.Add(argument.ToString());
        return arguments;
    }
}
