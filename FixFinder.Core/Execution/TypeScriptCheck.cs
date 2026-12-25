using System.Collections.Concurrent;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace FixFinder.Core.Execution;

/// <summary>
/// How a TypeScript file is checked and run: by Node.js itself, which runs TypeScript by stripping its types without checking
/// them - nothing is downloaded. The types are checked by TypeScript's own compiler, as TypeScriptCompiler runs it, only when
/// this computer has one already.
/// </summary>
/// <remarks>
/// <para>
/// node --check reads a .ts file as JavaScript and calls its types syntax errors, so the check is a small script of
/// FixFinder's instead: Node's own stripTypeScriptTypes takes the types out - failing, in Node's words and at the line it
/// names, on TypeScript it cannot read, or cannot run with its types stripped, such as an enum - and what is left is
/// compiled as a module, which finds JavaScript's own errors, such as a name declared twice. None of the file runs.
/// </para>
/// <para>
/// npx tsx is not used: npm installs a package it does not have, and with no one at a terminal to ask, it says yes by
/// itself - "When standard input is not a TTY or a CI environment is detected, --yes is assumed" - and FixFinder never
/// downloads anything.
/// </para>
/// </remarks>
public static class TypeScriptCheck
{
    /// <summary>The files Node.js runs as TypeScript.</summary>
    public static readonly IReadOnlySet<string> Extensions = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { ".ts", ".mts", ".cts" };

    public static bool IsTypeScript(string file) => Extensions.Contains(Path.GetExtension(file));

    private const string CheckSource = """
        const { stripTypeScriptTypes } = require("node:module");
        const { readFileSync } = require("node:fs");
        const { resolve } = require("node:path");
        const vm = require("node:vm");

        const file = resolve(process.argv[2]);

        if (typeof stripTypeScriptTypes !== "function") {
          console.error("Axiom: this Node.js cannot strip TypeScript's types, so the file was not checked.");
          process.exit(0);
        }

        const code = stripTypeScriptTypes(readFileSync(file, "utf8"), { sourceUrl: file });
        new vm.SourceTextModule(code, { identifier: file });
        """;

    /// <summary>
    /// The arguments that run the check, before the file's name: Node's warnings that stripTypeScriptTypes and modules in vm
    /// are experimental left out, and the check's own file, written once where it is read from.
    /// </summary>
    public static string Arguments => $"--no-warnings --experimental-vm-modules \"{Written("fixfinder_typescript_check", CheckSource)}\"";

    /// <summary>
    /// Writes a script of FixFinder's where Node.js can read it - the temp folder - named for its own text, and says where. It is
    /// written whole under a name of its own and then moved to its name, so no one is told where it is while it is half written,
    /// and two writing it at once do not clash: when another moved it there first, theirs is the same text, and is kept.
    /// </summary>
    internal static string Written(string name, string source)
    {
        var file = Path.Combine(Path.GetTempPath(), "FixFinder-tests",
            $"{name}_{Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(source)))[..12].ToLowerInvariant()}.cjs");

        if (!File.Exists(file))
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            var beingWritten = $"{file}.{Guid.NewGuid():N}.part";
            File.WriteAllText(beingWritten, source, new UTF8Encoding(false));
            try
            {
                File.Move(beingWritten, file);
            }
            catch (IOException) when (File.Exists(file))
            {
                File.Delete(beingWritten);
            }
        }

        return file;
    }

    /// <summary>
    /// Takes the types out of one file after another, each asked for and answered on a line of its own, in JSON: the file with
    /// its types taken out - or, for one it refuses, what Node.js said of it, with the line its error names when it names one -
    /// until there is nothing more to read. Node.js refuses TypeScript it cannot read, or does not strip, with an error of its
    /// own for each; any other error is its stripper failing, answered as that: code nested 2,000 deep makes it fail - "memory
    /// access out of bounds", in Node.js 22.24 and 24.19 - and then fail on every file after it, for as long as that Node.js runs.
    /// </summary>
    private const string StripSource = """
        const { stripTypeScriptTypes } = require("node:module");
        const { createInterface } = require("node:readline");

        const refusals = new Set(["ERR_INVALID_TYPESCRIPT_SYNTAX", "ERR_UNSUPPORTED_TYPESCRIPT_SYNTAX"]);

        createInterface({ input: process.stdin }).on("line", (asked) => {
          let answer;
          try {
            answer = { stripped: stripTypeScriptTypes(JSON.parse(asked)) };
          } catch (error) {
            const said = String(error?.message ?? error);
            if (refusals.has(error?.code)) {
              const at = /^:(\d+)\r?\n/.exec(String(error?.stack ?? ""));
              answer = { refused: said, line: at ? Number(at[1]) : null };
            } else {
              answer = { failed: said };
            }
          }
          process.stdout.write(JSON.stringify(answer) + "\n");
        });
        """;

    /// <summary>
    /// What taking the types out of TypeScript came to: its lines as the JavaScript Node.js runs - every type replaced by spaces,
    /// so each line and column is where it was - or, when there are none, why, said of what was to read them: "they read
    /// TypeScript once Node.js has taken its types out, and no Node.js was found to take them out".
    /// </summary>
    public sealed record StrippedTypeScript(IReadOnlyList<string>? Lines, string? WhyNot);

    private const string ReadOnceTypesAreOut = "they read TypeScript once Node.js has taken its types out";

    private static readonly StrippedTypeScript NoNodeFound = new(null, $"{ReadOnceTypesAreOut}, and no Node.js was found to take them out");

    /// <summary>
    /// A Node.js to take the types out with, as a report names it to begin a clause - "the Node.js on PATH - Node.js 24.19.0 -" -
    /// and whether it strips types; its Node is null when none was found.
    /// </summary>
    private sealed record Stripper(string? Node, string Named, bool StripsTypes);

    /// <summary>
    /// One reading of a file by its logic checks: the Node.js that takes the types out, looked for once, when first needed - and
    /// whether it gave no answer, after which it is not asked again in this reading, as starting it again for each of the checks
    /// that follow would give each of them none too.
    /// </summary>
    private sealed class Reading
    {
        public Lazy<Stripper> Stripper { get; } = new(StripperNow);

        public bool GaveNoAnswer { get; set; }
    }

    private static readonly AsyncLocal<NodeSetup?> ProgramsNode = new();

    private static readonly AsyncLocal<Reading?> ReadingNow = new();

    /// <summary>
    /// The Node.js the program being checked runs with takes the types out of its TypeScript, for the work that follows until
    /// disposed - so the logic checks read the JavaScript that Node.js runs. Elsewhere, the Node.js on PATH takes them out.
    /// </summary>
    public static IDisposable TakingTypesOutWith(NodeSetup programsNode)
    {
        var before = ProgramsNode.Value;
        ProgramsNode.Value = programsNode;
        return new Restored(() => ProgramsNode.Value = before);
    }

    /// <summary>
    /// The Node.js that takes the types out is looked for once, when first needed, for all the reading that follows until
    /// disposed - each of a file's hundred or so logic checks reads its lines in turn - rather than once for each.
    /// </summary>
    public static IDisposable OneNodeForAllTheReading()
    {
        var before = ReadingNow.Value;
        ReadingNow.Value = new Reading();
        return new Restored(() => ReadingNow.Value = before);
    }

    private sealed class Restored(Action restore) : IDisposable
    {
        public void Dispose() => restore();
    }

    /// <summary>The Node.js that takes the types out now: the program's own, during a check of it, else the one on PATH - or none.</summary>
    private static Stripper StripperNow()
    {
        if (ProgramsNode.Value is { } programs)
        {
            return new Stripper(programs.Node, $"the Node.js the program runs with - Node.js {programs.Toolchain.VersionText} ({programs.Toolchain.FoundIn}) -",
                NodeRunsTypeScript(programs.Node));
        }

        if (TargetFactory.FindOnPath("node") is not { } onPath) return new Stripper(null, "", false);

        var named = Nodes.At(onPath, "on PATH") is { } versioned ? $"Node.js {versioned.VersionText}" : onPath;
        return new Stripper(onPath, $"the Node.js on PATH - {named} -", NodeRunsTypeScript(onPath));
    }

    /// <summary>One Node.js kept running for each Node.js that takes the types out: the program's own, and the one on PATH.</summary>
    private static readonly ConcurrentDictionary<string, AnsweringProgram> TypeStrippers = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// What a Node.js answered when asked to take the types out of a text: its lines, or what it said against them and the line it
    /// named - or, Failed, what it said when its stripper failed on the text, as it did again in a Node.js started afresh.
    /// </summary>
    private sealed record Answer(IReadOnlyList<string>? Lines, string? Refused, int? Line, bool Failed = false);

    /// <summary>What each Node.js answered for each text - never that it gave no answer, which it is asked again for the next time.</summary>
    private static readonly ConcurrentDictionary<(string Node, string Text), Answer> Answered = new();

    /// <summary>The lines a Node.js answered for last on this thread, with which Node.js and its answer: every check of a file reads the same ones in turn.</summary>
    [ThreadStatic]
    private static (IReadOnlyList<string> Lines, string Node, Answer Answer)? _answeredLast;

    /// <summary>
    /// A TypeScript file's lines with their types taken out by Node.js itself - the program's own during a check of it, else
    /// the one on PATH - as the JavaScript Node runs; or why there are none: no Node.js was found, the one found does not strip
    /// types, the script it takes them out with could not be written, it could not take them out of this file, or it gave no
    /// answer. What a Node.js answers is kept for each text, and
    /// the last answer on each thread is found again by its lines alone, so a file's hundred or so checks ask for it once.
    /// </summary>
    public static StrippedTypeScript TakeTypesOut(IReadOnlyList<string> lines)
    {
        var reading = ReadingNow.Value;
        var stripper = reading?.Stripper.Value ?? StripperNow();
        if (stripper.Node is not { } node) return NoNodeFound;
        if (!stripper.StripsTypes)
            return new StrippedTypeScript(null, $"{ReadOnceTypesAreOut}, and {stripper.Named} does not strip TypeScript's types, as its process.features.typescript says");

        var answer = _answeredLast is { } last && ReferenceEquals(last.Lines, lines) && last.Node == node ? last.Answer : null;
        if (answer is null)
        {
            if (reading is { GaveNoAnswer: true }) return NoAnswerFrom(stripper);

            var text = string.Join("\n", lines);
            var key = (node, Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text))));
            if (!Answered.TryGetValue(key, out answer))
            {
                var (arguments, whyNotWritten) = StripArguments();
                if (arguments is null)
                    return new StrippedTypeScript(null, $"{ReadOnceTypesAreOut}, and the script that has Node.js take them out could not be written to the temp folder: {whyNotWritten}");

                if (AnswerFrom(node, arguments, text, lines.Count) is not { } given)
                {
                    if (reading is not null) reading.GaveNoAnswer = true;
                    return NoAnswerFrom(stripper);
                }

                answer = Answered[key] = given;
            }

            _answeredLast = (lines, node, answer);
        }

        return answer.Lines is { } stripped
            ? new StrippedTypeScript(stripped, null)
            : new StrippedTypeScript(null, answer.Failed ? FailedOn(stripper, answer.Refused ?? "") : Refused(stripper, answer.Refused ?? "", answer.Line));
    }

    /// <summary>A TypeScript file's lines with their types taken out by Node.js itself, as <see cref="TakeTypesOut"/> gives them; null when there are none.</summary>
    public static IReadOnlyList<string>? StrippedLines(IReadOnlyList<string> lines) => TakeTypesOut(lines).Lines;

    /// <summary>
    /// The arguments that start the script Node.js takes the types out with - Node's warnings left out - once it is written where
    /// Node.js reads it; or, when it could not be written, why, in the words of the error: the file is then read by none of
    /// JavaScript's checks, and the check of the rest goes on.
    /// </summary>
    private static (string? Arguments, string? WhyNotWritten) StripArguments()
    {
        try
        {
            return ($"--no-warnings \"{Written("fixfinder_typescript_strip", StripSource)}\"", null);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return (null, ex.Message);
        }
    }

    /// <summary>
    /// Asks the Node.js kept running for it to take the types out of a text: its answer, or null when it gave none. A Node.js whose
    /// stripper failed is ended before anything more is asked of it, as it would fail on every file after, and the text is given
    /// once more, to a Node.js started afresh: a failure there too is the text's own.
    /// </summary>
    private static Answer? AnswerFrom(string node, string arguments, string text, int lineCount)
    {
        var typeStripper = TypeStrippers.GetOrAdd(node, _ => new AnsweringProgram());
        var question = JsonSerializer.Serialize(text);

        var answer = AnswerOnce(typeStripper, node, arguments, question, lineCount);
        return answer is { Failed: true } ? AnswerOnce(typeStripper, node, arguments, question, lineCount) : answer;
    }

    /// <summary>
    /// One answer from the Node.js kept running, started when it is not: its answer, or null when it gave none it could be read by.
    /// One whose stripper failed, or that gave no answer it could be read by, is ended there, before another question can be asked
    /// of it; the next is asked of one started afresh.
    /// </summary>
    private static Answer? AnswerOnce(AnsweringProgram typeStripper, string node, string arguments, string question, int lineCount)
    {
        Answer? answer = null;
        try
        {
            return typeStripper.Ask(node, arguments, question, endsIt: said => (answer = AnswerIn(said, lineCount)) is not { Failed: false }) is null ? null : answer;
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or IOException or InvalidOperationException)
        {
            // It could not be started, or ended before it answered.
            return null;
        }
    }

    /// <summary>What a line a Node.js answered says - its lines with the types out, its refusal, or its stripper's failure - or null when it says none of them.</summary>
    private static Answer? AnswerIn(string said, int lineCount)
    {
        try
        {
            using var read = JsonDocument.Parse(said);
            var answer = read.RootElement;
            if (answer.ValueKind != JsonValueKind.Object) return null;

            if (answer.TryGetProperty("stripped", out var stripped) && stripped.ValueKind == JsonValueKind.String)
                return stripped.GetString()!.Split('\n') is { } strippedLines && strippedLines.Length == lineCount ? new Answer(strippedLines, null, null) : null;

            if (answer.TryGetProperty("refused", out var refused) && refused.ValueKind == JsonValueKind.String)
                return new Answer(null, refused.GetString(), LineNamed(answer, lineCount));

            return answer.TryGetProperty("failed", out var failed) && failed.ValueKind == JsonValueKind.String
                ? new Answer(null, failed.GetString(), null, Failed: true)
                : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static StrippedTypeScript NoAnswerFrom(Stripper stripper) =>
        new(null, $"{stripper.Named} did not give back its lines with the types taken out");

    /// <summary>The line of the file Node's error names, when it names one of them.</summary>
    private static int? LineNamed(JsonElement answer, int lineCount) =>
        answer.TryGetProperty("line", out var line) && line.ValueKind == JsonValueKind.Number && line.TryGetInt32(out var at) && at >= 1 && at <= lineCount ? at : null;

    /// <summary>
    /// Why a Node.js gave no lines for a file its stripper failed on, and failed on again when started afresh: the first line of
    /// what it said.
    /// </summary>
    private static string FailedOn(Stripper stripper, string said)
    {
        var firstLine = said.Split('\n').Select(part => part.Trim()).FirstOrDefault(part => part.Length > 0);
        return firstLine is null
            ? $"{stripper.Named} failed while taking its types out, and again when started afresh"
            : $"{stripper.Named} failed while taking its types out, and again when started afresh, saying \"{firstLine}\"";
    }

    /// <summary>Why a Node.js could not take the types out of a file: the first line of what it said, and the line it said it of.</summary>
    private static string Refused(Stripper stripper, string said, int? line)
    {
        var firstLine = said.Split('\n').Select(part => part.Trim()).FirstOrDefault(part => part.Length > 0);
        if (firstLine is null) return $"{stripper.Named} could not take its types out";

        return $"{stripper.Named} could not take its types out, and says {(line is { } at ? $"of line {at} " : "")}\"{firstLine}\"";
    }

    private static readonly ConcurrentDictionary<string, (DateTime Written, bool RunsTypeScript)> Asked = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Whether this Node.js runs TypeScript itself - what its process.features.typescript says: "strip" or "transform" when it
    /// does, false or nothing when it does not - asked once while the program is unchanged.
    /// </summary>
    public static bool NodeRunsTypeScript(string node)
    {
        DateTime written;
        try
        {
            written = File.GetLastWriteTimeUtc(node);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }

        if (Asked.TryGetValue(node, out var known) && known.Written == written) return known.RunsTypeScript;

        var runs = Ask(node) is "strip" or "transform";
        Asked[node] = (written, runs);
        return runs;
    }

    private static string? Ask(string node)
    {
        try
        {
            using var process = Process.Start(new ProcessStartInfo(node, "-p process.features.typescript")
            {
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
            });

            if (process is null) return null;

            var said = process.StandardOutput.ReadToEnd();
            process.StandardError.ReadToEnd();
            return process.WaitForExit(30_000) ? said.Trim() : null;
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or IOException or InvalidOperationException)
        {
            return null;
        }
    }
}
