using System.Collections.Concurrent;
using System.Diagnostics;

namespace FixFinder.Core.Execution;

/// <summary>
/// The languages run straight from their source by an interpreter of their own - Ruby, PHP, Perl and Lua - and how each
/// is checked before it runs: by the language's own syntax check, which reads the file and runs none of it.
/// </summary>
/// <remarks>
/// <para>ruby -wc reads a file and says Syntax OK, or its syntax error - and, with -w, its warnings.</para>
/// <para>php -l, PHP's lint, says No syntax errors detected, or its parse error.</para>
/// <para>
/// perl -wc compiles a file without running it - though a BEGIN block, or a use, runs while it compiles, as it would when
/// the program runs - and says syntax OK, or its errors and warnings.
/// </para>
/// <para>luac -p, Lua's compiler told only to parse, says nothing for a file that reads, and its error for one that does not.</para>
/// <para>
/// dart analyze lists every error and warning in a file, and runs none of it; with --no-fatal-warnings it fails only for an
/// error. Unlike dart run, it never fetches a package's dependencies.
/// </para>
/// <para>
/// Elixir has no check of its own that runs none of a script, so FixFinder's check script has Elixir compile the file
/// without running it: Elixir writes every error and warning it would give as the program ran, and fails for an error.
/// </para>
/// <para>
/// F# Interactive, dotnet fsi, checks an F# script with --typecheck-only - the script and the files it loads - and runs none
/// of it: it writes its first error, and the warnings before it, and fails for an error.
/// </para>
/// <para>
/// TypeScript is checked by Node.js itself, through FixFinder's small check: Node strips the types, saying where it cannot,
/// and compiles what is left as a module, running none of it.
/// </para>
/// <para>
/// bash -n reads a script and runs none of it: it says nothing for one that reads, and its first syntax error for one that does
/// not. What a line does with its values - a division by zero, a command that is not there - it leaves to the run.
/// </para>
/// The check runs in the file's own folder and is given the file's name, so what it says names the file as it is there.
/// </remarks>
public static class ScriptLanguages
{
    /// <summary>A language run by an interpreter: its name, its files, the program that checks it and how, and its version's flag.</summary>
    /// <param name="Checker">The program that checks a file: the interpreter, or Lua's compiler beside it.</param>
    /// <param name="CheckArguments">The checker's arguments before the file's name.</param>
    /// <param name="Interpreter">The program that runs it, as the run table names it.</param>
    /// <param name="VersionArguments">What makes the interpreter say its version.</param>
    public sealed record ScriptLanguage(string Name, string LanguageId, string[] Extensions, string Checker, string CheckArguments, string Interpreter, string VersionArguments)
    {
        /// <summary>
        /// The script of Axiom's the checker is given, for a language checked through one - PowerShell, Elixir and TypeScript:
        /// where it is kept, and its text. It is written by the check that needs it, not when the language is named, so a temp
        /// folder that cannot be written to costs that language's check and no other.
        /// </summary>
        public (string File, string Source)? CheckScript { get; init; }
    }

    public static ScriptLanguage Ruby { get; } = new("Ruby", "ruby", [".rb"], "ruby", "-wc", "ruby", "-v");

    public static ScriptLanguage Php { get; } = new("PHP", "php", [".php"], "php", "-l", "php", "-v");

    public static ScriptLanguage Perl { get; } = new("Perl", "perl", [".pl", ".pm"], "perl", "-wc", "perl", "-v");

    public static ScriptLanguage Lua { get; } = new("Lua", "lua", [".lua"], "luac", "-p", "lua", "-v");

    public static ScriptLanguage Dart { get; } = new("Dart", "dart", [".dart"], "dart", "analyze --no-fatal-warnings", "dart", "--version");

    /// <summary>Windows PowerShell, checked by its own parser through FixFinder's small check script, which runs none of the script.</summary>
    public static ScriptLanguage PowerShell { get; } =
        new("PowerShell", "powershell", [".ps1"], "powershell", PowerShellCheck.Arguments, "powershell", "-NoProfile -Command $PSVersionTable.PSVersion.ToString()")
        {
            CheckScript = PowerShellCheck.Script,
        };

    /// <summary>Elixir, compiled through FixFinder's small check script, which runs none of the program.</summary>
    public static ScriptLanguage Elixir { get; } = new("Elixir", "elixir", [".exs", ".ex"], "elixir", ElixirCheck.Arguments, "elixir", "--short-version")
    {
        CheckScript = ElixirCheck.Script,
    };

    /// <summary>F#'s scripts, checked by F# Interactive with --typecheck-only, which runs none of the script.</summary>
    public static ScriptLanguage FSharp { get; } = new("F#", "fsharp", [".fsx"], "dotnet", FSharpScript.CheckArguments, "dotnet", "fsi --version");

    /// <summary>TypeScript, checked by Node.js itself through FixFinder's small check, which strips its types and runs none of it.</summary>
    public static ScriptLanguage TypeScript { get; } = new("TypeScript", "node", [".ts", ".mts", ".cts"], "node", TypeScriptCheck.Arguments, "node", "--version")
    {
        CheckScript = TypeScriptCheck.Script,
    };

    /// <summary>Bash, checked by bash -n, which reads the script and runs none of it.</summary>
    public static ScriptLanguage Bash { get; } = new("Bash", "bash", [".sh", ".bash"], "bash", "-n", "bash", "--version");

    public static IReadOnlyList<ScriptLanguage> All { get; } = [Ruby, Php, Perl, Lua, Dart, PowerShell, Bash, Elixir, FSharp, TypeScript];

    public static ScriptLanguage? Of(string file)
    {
        var extension = Path.GetExtension(file);
        return All.FirstOrDefault(language => language.Extensions.Contains(extension, StringComparer.OrdinalIgnoreCase));
    }

    /// <summary>The program that checks a language's files, or null when it is not on PATH.</summary>
    public static string? CheckerOf(ScriptLanguage language) => TargetFactory.FindOnPath(language.Checker);

    /// <summary>
    /// How a file is checked: the checker, its arguments with the file's name, in the file's folder - or null when the checker
    /// is not on PATH, or the script of Axiom's it is given could not be written.
    /// </summary>
    public static TargetSpec? CheckOf(ScriptLanguage language, string file, TimeSpan timeout) =>
        CheckerOf(language) is { } checker && WhyCheckScriptNotWritten(language) is null ? CheckOf(language, file, timeout, checker) : null;

    /// <summary>
    /// How a file is checked by the checker given - one chosen for the program, such as the Node.js it runs with, in place of
    /// the one on PATH: its arguments with the file's name, in the file's folder. The script of Axiom's a language is checked
    /// through is written first, by <see cref="WhyCheckScriptNotWritten"/>.
    /// </summary>
    public static TargetSpec CheckOf(ScriptLanguage language, string file, TimeSpan timeout, string checker) => new()
    {
        ExecutablePath = checker,
        Arguments = $"{(language == Bash ? BashPrograms.CheckArguments(file) : language.CheckArguments)} \"{Path.GetFileName(file)}\"",
        WorkingDirectory = Path.GetDirectoryName(Path.GetFullPath(file))!,
        Timeout = timeout,
    };

    /// <summary>
    /// Writes the script of Axiom's a language is checked through, where its checker reads it, and says null - or, when it could
    /// not be written, why, in the error's own words. Ruby, PHP, Perl, Lua, Dart, Bash and F# are checked by their own programs alone,
    /// with nothing to write.
    /// </summary>
    public static string? WhyCheckScriptNotWritten(ScriptLanguage language) =>
        language.CheckScript is { } checkScript ? TempScripts.WhyNotWritten(checkScript.File, checkScript.Source) : null;

    private static readonly ConcurrentDictionary<string, (DateTime Written, string? Version)> Asked = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// What the interpreter on PATH says its version is - its first line that says anything: "ruby 3.3.12 (2026-07-16
    /// revision 0581089df9) [x64-mingw-ucrt]" - asked once while the program is unchanged; null when it is not there.
    /// </summary>
    public static string? VersionOf(ScriptLanguage language)
    {
        if (TargetFactory.FindOnPath(language.Interpreter) is not { } interpreter) return null;

        DateTime written;
        try
        {
            written = File.GetLastWriteTimeUtc(interpreter);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }

        if (Asked.TryGetValue(interpreter, out var known) && known.Written == written) return known.Version;

        var version = Ask(interpreter, language.VersionArguments);
        Asked[interpreter] = (written, version);
        return version;
    }

    private static string? Ask(string interpreter, string arguments)
    {
        try
        {
            using var process = Process.Start(new ProcessStartInfo(interpreter, arguments)
            {
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
            });

            if (process is null) return null;

            var said = process.StandardOutput.ReadToEnd() + process.StandardError.ReadToEnd();
            if (!process.WaitForExit(30_000)) return null;

            return said.Split('\n').Select(line => line.Trim()).FirstOrDefault(line => line.Length > 0);
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or IOException or InvalidOperationException)
        {
            return null;
        }
    }

    /// <summary>"Ruby       : ruby 3.3.12 (...): C:\Ruby33-x64\bin\ruby.exe", for Settings' list of what was found.</summary>
    public static string Describe(ScriptLanguage language) =>
        TargetFactory.FindOnPath(language.Interpreter) is { } interpreter && VersionOf(language) is { } version
            ? $"{language.Name,-11}: {version}: {interpreter}"
            : $"{language.Name,-11}: not found";
}
