using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using FixFinder.Core.Analysis.Checks;
using FixFinder.Core.Analysis.Ir;
using FixFinder.Core.Analysis.Symbolic;
using FixFinder.Core.Checking;
using FixFinder.Core.Execution;
using FixFinder.Core.LocalFixes;

namespace FixFinder.Core.Analysis.Dynamic;

/// <summary>
/// What the analyses predicted of a JavaScript function, tried for real: the function is called with exactly the values
/// that should break it - <c>greet(null)</c> for a parameter the code lets be null - from the end of a copy of its own
/// file that keeps only the file's definitions, and only if it stops with a TypeError on the predicted line does the
/// finding become certain.
/// </summary>
/// <remarks>
/// JavaScript divides by zero into Infinity and reads past the end of a list as undefined, so the one mistake that stops
/// a JavaScript program is reading from null or undefined - and that is the one tried. The copy keeps each top-level
/// statement that only defines something - a function, a class, a constant, a require - and leaves every other one as an
/// empty line, so the program's own top-level code never runs and every line keeps its number. It is compiled by Node
/// under the program's own file name, so its own requires find what they find when the program runs; an ES module is loaded
/// under its own address, the copy given in its place, by a Node.js that can do so - 22.15 or later. A TypeScript file's copy
/// has its types taken out, as Node.js takes them out to run it. Only a function declared at the top of a file - not async,
/// not a generator, not a method - whose every parameter the witness gives a value JavaScript can write down, or leaves free:
/// a free parameter is given undefined, as a call that leaves it out gives it. A file whose top-level statements share a line
/// with one that runs, and a value that was typed in, leave the finding as it was.
/// </remarks>
public static partial class JavaScriptConfirmation
{
    /// <summary>The most failing inputs worked out a standard check runs: <see cref="Checking.CheckLimits.Standard"/>.</summary>
    public const int MostRuns = 6;
    private const int LongestList = 100;
    private const string LoaderFile = "fixfinder_tries_it.js";
    private const string CopyFile = "program_copy.js";
    private const string Said = "FIXFINDER|";

    /// <summary>What the call at the end prints once the function has returned without throwing: line 0, and nothing more.</summary>
    private const string NothingThrown = Said + "|0|";
    private const string ExpectedError = "TypeError";

    private static readonly TimeSpan RunTimeout = TimeSpan.FromSeconds(10);

    /// <summary>Whether a finding's failing input can be run: a value that is not there, worked out for a function of a JavaScript file.</summary>
    public static bool Runnable(AnalysisFinding finding) =>
        finding.WitnessValues is { Count: > 0 } && finding.CheckId == "analysis-null-used" && finding.Function is not null && RunsIn(finding.Span.File);

    /// <summary>Whether a failing input worked out for a function of this file can be run here: a file Node.js runs, JavaScript or TypeScript.</summary>
    public static bool RunsIn(string file) => Path.GetExtension(file).ToLowerInvariant() is ".js" or ".cjs" or ".mjs" || TypeScriptCheck.IsTypeScript(file);

    /// <summary>
    /// Runs the failing inputs worked out that can be run, at most <paramref name="mostRuns"/>: a run that fails as worked out
    /// makes its finding certain, and one that goes to its end is held against it.
    /// </summary>
    /// <param name="priorityOf">
    /// How high each finding's function comes in which to look at first before any run: with more failing inputs than
    /// <paramref name="mostRuns"/>, the highest are run. Null runs them in the order they were found.
    /// </param>
    /// <param name="mostRuns">The most to run: <see cref="MostRuns"/>, unless a deep check asks for more.</param>
    public static async Task<IReadOnlyList<AnalysisFinding>> ConfirmAsync(IReadOnlyList<AnalysisFinding> findings, IrProgram program, string node,
        CancellationToken cancellationToken, Func<AnalysisFinding, int>? priorityOf = null, int mostRuns = MostRuns)
    {
        var runs = await RunsAtOnce.EachAsync(RunsChosen.Of(findings, Runnable, priorityOf, mostRuns),
            async item => (item.Index, Shown: await TryAsync(item.Finding, program, node, cancellationToken)), cancellationToken);

        var confirmed = findings.ToList();
        foreach (var (index, shown) in runs)
        {
            if (shown is { Confirmed: { } evidence }) confirmed[index] = confirmed[index] with { Confidence = Confidence.Certain, Confirmation = evidence };
            else if (shown is { WentToItsEnd: { } wentToItsEnd }) confirmed[index] = Contest.Against(confirmed[index], wentToItsEnd);
        }
        return confirmed;
    }

    /// <summary>
    /// What the call showed: the TypeError predicted, on the predicted line; or, for a call given a value of the witness for
    /// every parameter, the call going to its end without throwing - see <see cref="Contest"/>.
    /// </summary>
    private static async Task<(string? Confirmed, string? WentToItsEnd)?> TryAsync(AnalysisFinding finding, IrProgram program, string node,
        CancellationToken cancellationToken)
    {
        if (await RunHarnessAsync(finding, program, [], node, cancellationToken) is not var (called, outcome, parameterNames)) return null;

        // The harness's own line once the call returned, nothing thrown, from a call given the whole witness.
        if (outcome == NothingThrown && Contest.CanBeContested(finding, LongestList) && Contest.GivesEveryParameter(finding, parameterNames))
            return (null, Contest.WentToItsEnd(called, finding.Span.Line, lineRan: null));

        if (outcome?[Said.Length..].Split('|', 3) is not [var error, var lineText, var message] ||
            !int.TryParse(lineText, NumberStyles.Integer, CultureInfo.InvariantCulture, out var line) ||
            line != finding.Span.Line || error != ExpectedError) return null;

        return ($"Running {called} stopped with {error}: {message} on line {line}.", null);
    }

    /// <summary>
    /// Calls the function again with the values that broke it - the call that confirmed <paramref name="finding"/> - from the end
    /// of the same copy of its file with only its definitions kept, with <paramref name="changes"/> written in: what a fix does
    /// to the failure. Only changes inside what is kept: one to a statement left out would run where it never ran. Null when
    /// the call cannot be made, as for a finding no run confirmed.
    /// </summary>
    public static async Task<CalledAgain?> CallAgainAsync(AnalysisFinding finding, IrProgram program, IReadOnlyList<LocalFix> changes, string node,
        CancellationToken cancellationToken)
    {
        if (!Runnable(finding)) return null;
        if (await RunHarnessAsync(finding, program, changes, node, cancellationToken) is not var (called, outcome, _))
            return new CalledAgain(RunAgainOutcome.NotRun, $"the call that broke line {finding.Span.Line} could not be made again in a copy with the change");
        return CalledAgain.Read(called, outcome, NothingThrown, Said, error => error == ExpectedError, (error, message) => $"{error}: {message}", RunTimeout);
    }

    /// <summary>
    /// Runs the function from the end of a copy of its file that keeps only the file's definitions - with <paramref name="changes"/>
    /// written in, when there are any - and gives back the call as the report writes it, the harness's own line, null when it
    /// printed none, and the parameters' names. Null when the call cannot be written down, or a change is not inside what is kept.
    /// </summary>
    private static async Task<(string Called, string? Outcome, IReadOnlyList<string> ParameterNames)?> RunHarnessAsync(AnalysisFinding finding, IrProgram program,
        IReadOnlyList<LocalFix> changes, string node, CancellationToken cancellationToken)
    {
        var file = Path.GetFullPath(finding.Span.File);
        bool InThisFile(IrFunction function) => string.Equals(Path.GetFullPath(function.Span.File), file, StringComparison.OrdinalIgnoreCase);

        var moduleBody = program.AllFunctions.FirstOrDefault(each => each.Name == IrFunction.ModuleBody && InThisFile(each));
        var function = program.AllFunctions.FirstOrDefault(each => each.FullName == finding.Function && each.Owner is null &&
                                                                   each.EnclosedBy == IrFunction.ModuleBody && InThisFile(each));
        if (moduleBody is null || function is null || function.IsAsync || function.IsGenerator || finding.WitnessValues!.Any(value => value.TypedAt is not null)) return null;

        // Called by its name, so only a function the file declares at its top - function name(...) - not an arrow kept in a constant.
        if (!moduleBody.Body.Any(statement => statement is Declare { Initial: Opaque { What: "function" } } declared && declared.Variable == function.Name &&
                                              declared.Span.Line == function.Span.Line)) return null;

        var arguments = new List<string>();
        foreach (var parameter in function.Parameters)
        {
            if (parameter.Kind != ParameterKind.Normal || !Identifier().IsMatch(IrText.AsWritten(parameter.Name))) return null;
            var value = finding.WitnessValues!.FirstOrDefault(witnessed => witnessed.Parameter == parameter.Name) is { } given ? JavaScriptValue(given, parameter.Type) : "undefined";
            if (value is null) return null;
            arguments.Add(value);
        }

        if (await DefinitionsOfAsync(file, program, cancellationToken) is not { } kept) return null;
        var written = kept.Lines;
        if (changes.Count > 0)
        {
            if (SourceFile.Read(file) is not { } original || !InsideWhatIsKept(changes, kept.Written, original.Lines) ||
                CalledAgain.WithChanges(kept.Written, changes) is not { } changedKept) return null;

            // The change is written as the file is, types and all, so they are taken out of the changed copy.
            if (WithoutTypes(file, changedKept) is not { } changedWithoutTypes) return null;
            written = changedWithoutTypes;
        }

        var called = $"{function.Name}({string.Join(", ", arguments)})";
        var folder = Path.Combine(Path.GetTempPath(), "FixFinder-confirm", Guid.NewGuid().ToString("N")[..12]);
        try
        {
            Directory.CreateDirectory(folder);
            var copy = Path.Combine(folder, CopyFile);
            await File.WriteAllTextAsync(copy, string.Join("\n", written) + "\n" + CallAtTheEnd(called, kept.IsModule ? "import.meta.url" : JsonSerializer.Serialize(file)), new UTF8Encoding(false), cancellationToken);
            await File.WriteAllTextAsync(Path.Combine(folder, LoaderFile), Loader, new UTF8Encoding(false), cancellationToken);

            var ran = await new TargetRunner().RunAsync(new TargetSpec
            {
                ExecutablePath = node,
                Arguments = LoaderArguments(folder, LoaderFile, file, copy, kept.IsModule),
                WorkingDirectory = Path.GetDirectoryName(file)!,
                Timeout = RunTimeout,
                StandardInput = "",
            }, cancellationToken);

            var outcome = ran.Lines.Select(line => line.Text).LastOrDefault(text => text.StartsWith(Said, StringComparison.Ordinal));
            return ($"`{called}`", outcome, [.. function.Parameters.Select(parameter => parameter.Name)]);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
        finally
        {
            try { Directory.Delete(folder, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }

    /// <summary>
    /// Whether every change is to lines the copy keeps as they are - code, not a statement left as empty lines - so the change
    /// lands inside a definition: each line it takes out, and the line it puts new lines above.
    /// </summary>
    private static bool InsideWhatIsKept(IReadOnlyList<LocalFix> changes, IReadOnlyList<string> kept, IReadOnlyList<string> original)
    {
        foreach (var change in changes)
        {
            var touched = Enumerable.Range(change.StartLine, Math.Max(change.RemoveCount, 1)).ToList();
            if (touched.Any(line => line < 1 || line > kept.Count || line > original.Count || kept[line - 1] != original[line - 1])) return false;
            if (touched.All(line => original[line - 1].Trim().Length == 0)) return false;
        }

        return true;
    }

    /// <summary>
    /// A file with only its definitions kept: as Node.js runs it, and as it is written - the same but for TypeScript's types -
    /// and whether it is an ES module.
    /// </summary>
    internal sealed record Definitions(IReadOnlyList<string> Lines, IReadOnlyList<string> Written, bool IsModule);

    /// <summary>
    /// A JavaScript or TypeScript file with only its definitions kept - each top-level statement that runs anything left as
    /// empty lines - for code put at its end to call its functions; null for a file that cannot be read, one whose types
    /// Node.js cannot take out, or one whose kept and left statements share a line.
    /// </summary>
    internal static async Task<Definitions?> DefinitionsOfAsync(string file, IrProgram program, CancellationToken cancellationToken)
    {
        var moduleBody = program.AllFunctions.FirstOrDefault(each => each.Name == IrFunction.ModuleBody &&
                                                                     string.Equals(Path.GetFullPath(each.Span.File), Path.GetFullPath(file), StringComparison.OrdinalIgnoreCase));
        if (moduleBody is null) return null;

        string source;
        try
        {
            source = await File.ReadAllTextAsync(file, cancellationToken);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }

        var written = source.Replace("\r\n", "\n").Split('\n');
        if (WithoutTypes(file, written) is not { } lines) return null;

        var isModule = Path.GetExtension(file).ToLowerInvariant() is ".mjs" or ".mts" ||
                       Path.GetExtension(file).ToLowerInvariant() is not (".cjs" or ".cts") && lines.Any(line => ModuleSyntax().IsMatch(line));
        if (LinesLeftOut([.. lines], moduleBody.Body, isModule) is not { } leftOut) return null;

        IReadOnlyList<string> Kept(IReadOnlyList<string> all) => [.. all.Select((text, index) => leftOut.Contains(index + 1) ? "" : text)];
        return new Definitions(Kept(lines), Kept(written), isModule);
    }

    /// <summary>A file's lines as Node.js runs them: TypeScript's with its types taken out; null when they cannot be.</summary>
    private static IReadOnlyList<string>? WithoutTypes(string file, IReadOnlyList<string> lines) =>
        TypeScriptCheck.IsTypeScript(file) ? TypeScriptCheck.StrippedLines(lines) : lines;

    /// <summary>
    /// The lines of each top-level statement that runs anything: a statement reaches from its first line to the line before
    /// the next one starts, and the lines before the first are kept - comments, a #! line. A module's lists of what it exports
    /// are left out too, as they may name what is; its functions are called from inside it. Null when a statement that is kept
    /// shares a line with one that is not, which no line-by-line copy can split.
    /// </summary>
    private static HashSet<int>? LinesLeftOut(string[] lines, IReadOnlyList<Stmt> topLevel, bool isModule)
    {
        var starts = topLevel.Where(statement => statement.Span.Line >= 1).Select(statement => (statement.Span.Line, Kept: Defines(statement, isModule))).ToList();
        if (starts.GroupBy(start => start.Line).Any(sameLine => sameLine.Select(start => start.Kept).Distinct().Count() > 1)) return null;

        var leftOut = new HashSet<int>();
        var ordered = starts.DistinctBy(start => start.Line).OrderBy(start => start.Line).ToList();
        for (var index = 0; index < ordered.Count; index++)
        {
            if (ordered[index].Kept) continue;
            var lastLine = index + 1 < ordered.Count ? ordered[index + 1].Line - 1 : lines.Length;
            for (var line = ordered[index].Line; line <= lastLine && line <= lines.Length; line++) leftOut.Add(line);
        }

        for (var line = 1; isModule && line <= lines.Length; line++)
        {
            if (!ExportList().IsMatch(lines[line - 1])) continue;
            while (line < lines.Length && !lines[line - 1].Contains('}')) leftOut.Add(line++);
            leftOut.Add(line);
        }

        return leftOut;
    }

    /// <summary>
    /// Whether a top-level statement only defines something: a function, a class, a name with nothing given, or a value made
    /// of literals, names, functions, requires and a module's imports - nothing that calls the program's code, makes an object
    /// or waits.
    /// "use strict" and other strings standing alone are kept, as they change how the rest is read.
    /// </summary>
    private static bool Defines(Stmt statement, bool isModule) => statement switch
    {
        Declare { Initial: null } => true,
        Declare { Initial: Opaque { What: "imported" } } => isModule,
        Declare { Initial: { } value } => IrWalk.Within(value).All(part => part switch
        {
            Call { Callee: Name { Identifier: "require" } } => true,
            Call or NewObject or AssignValue or NextItem or MoreItems => false,
            Opaque { What: "await" or "yield" or "imported" } => false,
            _ => true,
        }),
        Evaluate { Value: Literal { Kind: LiteralKind.Text } } => true,
        _ => false,
    };

    /// <summary>
    /// The call put at the end of the copy, inside the file's own scope: what it threw - its name, the line of the
    /// program's own file it came from on the stack, and its message - written out in one line, then Node is ended.
    /// </summary>
    private static string CallAtTheEnd(string called, string ownAddress) => $$"""
        ;(function () {
            let fixfinderSaid = "{{NothingThrown}}";
            try {
                {{called}};
            } catch (fixfinderFailure) {
                const fixfinderFrames = String(fixfinderFailure && fixfinderFailure.stack).split("\n");
                const fixfinderOwnFrame = fixfinderFrames.find(frame => frame.includes({{ownAddress}} + ":")) || "";
                const fixfinderLine = /:(\d+):\d+\)?\s*$/.exec(fixfinderOwnFrame);
                const fixfinderName = (fixfinderFailure && fixfinderFailure.name) || typeof fixfinderFailure;
                const fixfinderMessage = String(fixfinderFailure && fixfinderFailure.message).replace(/[|\r\n]+/g, " ");
                fixfinderSaid = "{{Said}}" + fixfinderName + "|" + (fixfinderLine ? fixfinderLine[1] : 0) + "|" + fixfinderMessage;
            }
            process.stdout.write(fixfinderSaid + "\n", () => process.exit(0));
        })();
        """;

    /// <summary>
    /// Compiles the copy as the program's own file - its name, its folder's modules - so its requires and its imports resolve as
    /// the program's do. A module is loaded under its own address, and the copy given for it; a Node.js before 22.15 cannot give
    /// one, and nothing is run.
    /// </summary>
    internal const string Loader = """
        const Module = require("module");
        const path = require("path");
        const fs = require("fs");
        const { pathToFileURL } = require("url");
        const [, , programPath, copyPath, kind] = process.argv;
        const copy = fs.readFileSync(copyPath, "utf8");
        if (kind === "module") {
            if (typeof Module.registerHooks !== "function") process.exit(0);
            const programAddress = pathToFileURL(programPath).href;
            Module.registerHooks({
                load: (address, context, nextLoad) =>
                    address === programAddress ? { format: "module", source: copy, shortCircuit: true } : nextLoad(address, context),
            });
            import(programAddress);
        } else {
            const programModule = new Module(programPath, null);
            programModule.filename = programPath;
            programModule.paths = Module._nodeModulePaths(path.dirname(programPath));
            programModule._compile(copy, programPath);
        }
        """;

    /// <summary>The arguments that run the loader on a copy of a program's file.</summary>
    internal static string LoaderArguments(string folder, string loader, string file, string copy, bool isModule) =>
        $"--no-warnings \"{Path.Combine(folder, loader)}\" \"{file}\" \"{copy}\" {(isModule ? "module" : "commonjs")}";

    /// <summary>A witness's value as JavaScript writes it; null when it cannot be written.</summary>
    private static string? JavaScriptValue(WitnessValue value, IrType type)
    {
        var count = value.Value.IsInteger && value.Value >= 0 && value.Value <= LongestList ? (int)value.Value.Numerator : -1;
        return value.Kind switch
        {
            WitnessKind.Nothing => type is { Nullable: true, NothingIs: NothingKind.Undefined } ? "undefined" : "null",
            WitnessKind.Truth => value.Value.IsZero ? "false" : "true",
            WitnessKind.WholeNumber or WitnessKind.Number when value.Value.IsInteger => value.Value.Numerator.ToString(CultureInfo.InvariantCulture),
            WitnessKind.WholeNumber or WitnessKind.Number => value.Value.ToDouble().ToString("R", CultureInfo.InvariantCulture),
            WitnessKind.Characters or WitnessKind.Text when count >= 0 => $"\"{value.TextOf('a', count)}\"",
            WitnessKind.Items when count >= 0 => "[" + string.Join(", ", Enumerable.Repeat("0", count)) + "]",
            _ => null,
        };
    }

    [GeneratedRegex(@"^[A-Za-z_$][\w$]*$")]
    private static partial Regex Identifier();

    /// <summary>An ES module's import or export, which a CommonJS copy cannot hold.</summary>
    [GeneratedRegex(@"^\s*(?:import\s*[\w{*""']|export(?:\s|[{*]))")]
    private static partial Regex ModuleSyntax();

    /// <summary>A module's list of what it exports: export { total }.</summary>
    [GeneratedRegex(@"^\s*export\s*\{")]
    private static partial Regex ExportList();
}
