using System.Text;
using System.Text.RegularExpressions;
using FixFinder.Core.Execution;
using FixFinder.Core.Parsing;
using FixFinder.Core.Parsing.Parsers;

namespace FixFinder.Core.Checking;

/// <summary>Everything a compiler or parser said about a program, without running it.</summary>
public sealed record CompilerReport(
    bool Checked,
    IReadOnlyList<ParsedError> Errors,
    IReadOnlyList<ParsedError> Warnings,
    IReadOnlyList<CapturedLine> Output,
    TargetRunResult? Build = null,
    string? Problem = null)
{
    public bool Failed => Errors.Count > 0 || Build is { Outcome: not RunOutcome.ExitedClean };

    /// <summary>
    /// How the program is run now, when building it showed it has to be run otherwise than it was planned to be - a Scala
    /// program found to be Scala 2 code is run as Scala 2. Null when it is run as planned.
    /// </summary>
    public LaunchPlan? Relaunch { get; init; }

    public static CompilerReport NotChecked(string? problem = null) => new(false, [], [], [], Problem: problem);
}

/// <summary>Asks each language's own compiler or parser for every error and warning in a program.</summary>
public static partial class CompilerDiagnostics
{
    private static readonly TimeSpan Timeout = TimeSpan.FromMinutes(3);

    /// <summary>
    /// Compiles each file and says what it found. The script of a notebook's code - named .ipynb.py - is compiled as
    /// Jupyter compiles a cell, where await may be used outside a function. The files come in a file of their own, one path
    /// to a line, as a program's worth of paths can be longer than a command line may be.
    /// </summary>
    private const string PythonChecker = """
        import ast, sys, warnings, traceback
        awaits_allowed = getattr(ast, "PyCF_ALLOW_TOP_LEVEL_AWAIT", 0)
        with open(sys.argv[1], encoding="utf-8") as listing:
            paths = [line for line in listing.read().splitlines() if line]
        for path in paths:
            print("@@FILE@@ " + path, file=sys.stderr, flush=True)
            try:
                with open(path, "rb") as handle:
                    source = handle.read()
            except OSError as problem:
                continue
            with warnings.catch_warnings(record=True) as caught:
                warnings.simplefilter("always")
                try:
                    compile(source, path, "exec", flags=awaits_allowed if path.lower().endswith(".ipynb.py") else 0, dont_inherit=True)
                except (SyntaxError, ValueError) as error:
                    sys.stderr.write("".join(traceback.format_exception_only(type(error), error)))
            for warning in caught:
                print("@@WARNING@@ %s|%s|%s" % (warning.lineno, warning.category.__name__, warning.message), file=sys.stderr)
            sys.stderr.flush()
        """;

    [GeneratedRegex(@"^@@WARNING@@ (?<line>\d+)\|(?<type>\w+)\|(?<message>.*)$")]
    private static partial Regex PythonWarning();

    public static async Task<CompilerReport> CollectAsync(
        LaunchPlan launch,
        IReadOnlyList<string> files,
        CodeLanguage language,
        Action<CapturedLine>? lineCaptured = null,
        Action<string>? log = null,
        CancellationToken cancellationToken = default)
    {
        if (launch.ChosenFile is not { } chosen) return CompilerReport.NotChecked();

        var extension = Path.GetExtension(chosen).ToLowerInvariant();

        if (launch.Compile is { } compile) return await BuildAsync(compile, launch, language, lineCaptured, log, cancellationToken);

        return extension switch
        {
            ".py" or ".pyw" => await PythonAsync(launch, files, log, cancellationToken),
            ".js" or ".mjs" or ".cjs" => await JavaScriptAsync(chosen, files, log, cancellationToken),
            ".cs" => await CSharpAsync(chosen, log, cancellationToken),
            ".go" => await GoAsync(chosen, log, cancellationToken),
            _ when ScriptLanguages.Of(chosen) is { } script => await ScriptAsync(script, chosen, files, language, log, cancellationToken),
            _ => CompilerReport.NotChecked(),
        };
    }

    /// <summary>
    /// A program in a language run straight from the source - Ruby, PHP, Perl, Lua, Dart, PowerShell, Bash, Elixir, F# and TypeScript -
    /// checked a file at a time by the language's own check, which runs none of it: its errors, and the warnings it gives. An F#
    /// script is checked whole, as the one file it is: F# Interactive checks the files it loads with it.
    /// </summary>
    private static async Task<CompilerReport> ScriptAsync(
        ScriptLanguages.ScriptLanguage script, string chosen, IReadOnlyList<string> files, CodeLanguage language, Action<string>? log,
        CancellationToken cancellationToken)
    {
        var (checker, whyNotChecked) = CheckerFor(script, chosen);
        if (checker is null) return CompilerReport.NotChecked(whyNotChecked);
        if (ScriptLanguages.WhyCheckScriptNotWritten(script) is { } whyNotWritten)
        {
            return CompilerReport.NotChecked(
                $"Axiom's script that checks {script.Name} code could not be written to the temp folder, so the code could not be checked " +
                $"before it ran: {whyNotWritten}");
        }

        var registry = language.IsAny ? new ParserRegistry(new ParserRegistry().Parsers.Where(p => p.LanguageId == script.LanguageId)) : language.Parsers();
        var errors = new List<ParsedError>();
        var warnings = new List<ParsedError>();
        var output = new List<CapturedLine>();

        var checkedOnTheirOwn = script == ScriptLanguages.FSharp
            ? files.Where(file => string.Equals(Path.GetFullPath(file), Path.GetFullPath(chosen), StringComparison.OrdinalIgnoreCase))
            : files.Where(file => ScriptLanguages.Of(file) == script);

        foreach (var file in checkedOnTheirOwn)
        {
            var check = ScriptLanguages.CheckOf(script, file, Timeout, checker);

            var run = await RunAsync(check, log, cancellationToken);
            output.AddRange(run.Lines);

            var folder = check.WorkingDirectory!;
            // dart analyze and PowerShell's parser list every error they find, and Elixir every one in a module; the other
            // checks stop at their first.
            IReadOnlyList<ParsedError> found = script == ScriptLanguages.Dart ? DartParser.AnalyzerErrors(run.Lines)
                : script == ScriptLanguages.PowerShell ? PowerShellParser.CheckErrors(run.Lines)
                : script == ScriptLanguages.Elixir && run.Outcome != RunOutcome.ExitedClean ? new ElixirParser().ParseAll(run.Lines)
                : script == ScriptLanguages.FSharp ? new FSharpParser().ParseAll(run.Lines)
                : run.Outcome != RunOutcome.ExitedClean && registry.Parse(run.Lines) is { } error ? [error] : [];
            errors.AddRange(Resolved(found, folder));
            warnings.AddRange(Resolved(ScriptWarnings.In(script, run.Lines), folder));
        }

        // A TypeScript program Node.js can read is checked again by TypeScript's own compiler, when this computer has one: its
        // type errors are reported, and the program still runs, as Node.js runs it with its types taken out unchecked.
        string? typesNote = null;
        if (script == ScriptLanguages.TypeScript && errors.Count == 0)
        {
            var typed = await TypeScriptTypesAsync(chosen, checker, log, cancellationToken);
            warnings.AddRange(typed.Errors);
            output.AddRange(typed.Output);
            typesNote = typed.Note;
        }

        return new CompilerReport(true, errors, Distinct(warnings), output, Problem: typesNote);
    }

    /// <summary>
    /// The program that checks a script's files - its language's checker on PATH - or, when there is none, why the code could not
    /// be checked before it ran. TypeScript is checked by the Node.js the program runs with, as the check is of what it will run
    /// on, and only by one that strips TypeScript's types: given any other, Axiom's check says it cannot strip them and exits 0,
    /// and code nothing read would be called checked.
    /// </summary>
    private static (string? Checker, string? WhyNotChecked) CheckerFor(ScriptLanguages.ScriptLanguage script, string chosen)
    {
        if (script != ScriptLanguages.TypeScript)
        {
            return ScriptLanguages.CheckerOf(script) is { } onPath
                ? (onPath, null)
                : (null, $"{script.Checker} was not found on PATH, so the code could not be checked before it ran.");
        }

        if (NodeSetup.For(chosen) is not { } programsNode)
            return (null, "No Node.js was found to check it with, so the code could not be checked before it ran.");

        return TypeScriptCheck.NodeRunsTypeScript(programsNode.Node)
            ? (programsNode.Node, null)
            : (null, $"The Node.js the program runs with - Node.js {programsNode.Toolchain.VersionText} ({programsNode.Toolchain.FoundIn}) - does not " +
                     "strip TypeScript's types, as its process.features.typescript says, so the code could not be checked before it ran.");
    }

    /// <summary>
    /// A TypeScript program's types, checked by tsc - the project's own, or one npm installed - when there is one, run by the
    /// Node.js given, the one the program runs with: its type errors, what tsc wrote, and a note of which tsc checked them, and
    /// how - or of why they were not checked. What only says Node's own type definitions are not here is left out of the
    /// errors, and named in the note.
    /// </summary>
    private static async Task<(IReadOnlyList<ParsedError> Errors, IReadOnlyList<CapturedLine> Output, string Note)> TypeScriptTypesAsync(
        string chosen, string node, Action<string>? log, CancellationToken cancellationToken)
    {
        const string NotChecked = "The types were not checked";

        if (TypeScriptCompiler.For(chosen) is not { } compiler)
            return ([], [], $"{NotChecked}: no TypeScript compiler, tsc, was found - in a node_modules above the program, or installed with npm - " +
                            "and Node.js takes the types out without checking them. A check never downloads one.");

        if (!compiler.ChecksAsNodeRuns)
            return ([], [], $"{NotChecked}: the TypeScript compiler here, {compiler.Description}, is older than 5.0, the first to allow an import " +
                            "of a .ts file with its extension, as Node.js needs.");

        var check = TypeScriptCompiler.CheckOf(compiler, node, chosen, Timeout);
        var run = await RunAsync(check.Spec, log, cancellationToken);
        if (run.Outcome is RunOutcome.LaunchFailed or RunOutcome.TimedOut or RunOutcome.Cancelled)
            return ([], run.Lines, $"{NotChecked}: {compiler.Description} could not be run to the end.");

        var placed = Resolved(TypeScriptCompilerParser.Errors(run.Lines), check.Spec.WorkingDirectory!)
            .Where(error => !Path.GetFileName(error.Frames[0].File ?? "").Equals("tsconfig.json", StringComparison.OrdinalIgnoreCase))
            .ToList();
        var nodeOwn = placed.Where(error => TypeScriptCompiler.OnlyMissingNodeTypes(error.ErrorCode, error.Message)).ToList();
        var typeErrors = placed.Except(nodeOwn).ToList();

        var how = check.Project is { } project
            ? $"as the project's {Path.GetFileName(project)} sets it up"
            : "as a file on its own, the way Node.js runs it - strictly, as tsc --init sets a project up";
        var note = $"The types were checked by TypeScript's compiler, {compiler.Description}, {how}: " +
                   (typeErrors.Count == 0 ? "it found no type error." : typeErrors.Count == 1 ? "it found 1 type error." : $"it found {typeErrors.Count} type errors.");

        if (nodeOwn.Count > 0)
        {
            var names = nodeOwn.Select(error => TypeScriptCompiler.NameNotFound(error.Message)).OfType<string>().Distinct().Take(4).ToList();
            note += " Node's own type definitions, @types/node, are not here, so what the program takes from Node itself" +
                    (names.Count > 0 ? $" - {string.Join(", ", names)} -" : "") + " was not type-checked.";
        }

        if (TypeScriptCompilerParser.SetupProblems(run.Lines) is { Count: > 0 } setup) note += " tsc also said: " + string.Join(" ", setup);

        return (typeErrors, run.Lines, note);
    }

    private static async Task<CompilerReport> BuildAsync(
        TargetSpec compile, LaunchPlan launch, CodeLanguage language, Action<CapturedLine>? lineCaptured, Action<string>? log, CancellationToken cancellationToken)
    {
        var registry = language.Parsers();
        var runner = new TargetRunner(registry);

        void Relay(string message) => log?.Invoke(message);
        void Forward(CapturedLine line) => lineCaptured?.Invoke(line);

        runner.Log += Relay;
        runner.LineCaptured += Forward;

        TargetRunResult build;

        try
        {
            build = await runner.RunAsync(compile, cancellationToken);
        }
        finally
        {
            runner.Log -= Relay;
            runner.LineCaptured -= Forward;
        }

        if (build.Outcome == RunOutcome.LaunchFailed)
            return new CompilerReport(false, [], [], build.Lines, build, build.LaunchError ?? "The compiler could not be started.");

        var folder = compile.WorkingDirectory;
        var errors = SwiftSavedDiagnostics.Placed(Resolved(Errors(registry, build.Lines), folder), compile);
        var warnings = SwiftSavedDiagnostics.Placed(Resolved(WarningsIn(build.Lines), folder), compile);

        // A C or C++ program that does not build as the standard FixFinder gave it may be written to another: the compiler
        // is asked which, and when it takes the program as one, the program is built as that.
        if (errors.Count > 0 && launch.ChosenFile is { } chosen && Path.GetExtension(chosen).ToLowerInvariant() is ".c" or ".cpp" or ".cc" or ".cxx" or ".c++" &&
            await NativeStandards.FindAsync(chosen, compile, errors, lines => Errors(registry, lines), cancellationToken) is { } found)
        {
            var rebuild = new TargetSpec
            {
                ExecutablePath = compile.ExecutablePath,
                Arguments = NativeStandards.WithStandard(compile.Arguments, found.Standard),
                WorkingDirectory = compile.WorkingDirectory,
                Timeout = compile.Timeout,
                ExtraEnvironment = compile.ExtraEnvironment,
            };

            var rebuilt = await new TargetRunner(registry).RunAsync(rebuild, cancellationToken);
            if (rebuilt.Outcome != RunOutcome.LaunchFailed)
            {
                NativeStandards.Remember(NativeBuild.For(chosen).Build?.Sources ?? ProgramLayout.NativeSources(chosen), found.Standard);
                return new CompilerReport(true, Resolved(Errors(registry, rebuilt.Lines), folder), Resolved(WarningsIn(rebuilt.Lines), folder), rebuilt.Lines, rebuilt, found.Explained);
            }
        }

        // A Scala program that asks for no version and does not build as Scala 3 may be Scala 2 code: when the newest Scala 2
        // here compiles it with no error, it is built - and run - as that.
        if (errors.Count > 0 && launch.ChosenFile is { } scalaFile && ScalaProgram.IsScala(scalaFile) &&
            await ScalaSetup.FindAsync(scalaFile, compile, errors, lines => Errors(registry, lines), cancellationToken) is { } scalaFound &&
            TargetFactory.FromFile(scalaFile, launch.Spec?.Timeout) is { Compile: { } recompile } relaunch)
        {
            var rebuilt = await new TargetRunner(registry).RunAsync(recompile, cancellationToken);
            if (rebuilt.Outcome != RunOutcome.LaunchFailed)
            {
                return new CompilerReport(true, Resolved(Errors(registry, rebuilt.Lines), folder), Resolved(WarningsIn(rebuilt.Lines), folder), rebuilt.Lines, rebuilt, scalaFound.Explained)
                {
                    Relaunch = relaunch,
                };
            }
        }

        return new CompilerReport(true, errors, warnings, build.Lines, build);
    }

    private static async Task<CompilerReport> PythonAsync(LaunchPlan launch, IReadOnlyList<string> files, Action<string>? log, CancellationToken cancellationToken)
    {
        var interpreter = launch.Spec is { } spec && Path.GetFileNameWithoutExtension(spec.ExecutablePath).StartsWith("py", StringComparison.OrdinalIgnoreCase)
            ? spec.ExecutablePath
            : TargetFactory.FindOnPath("python") ?? TargetFactory.FindOnPath("py");

        if (interpreter is null) return CompilerReport.NotChecked("Python is not installed, so the code could not be checked.");

        var script = Path.Combine(Path.GetTempPath(), "FixFinder-check", $"syntax-{Guid.NewGuid():N}.py");
        var listing = Path.ChangeExtension(script, ".files");

        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(script)!);
            await File.WriteAllTextAsync(script, PythonChecker, new UTF8Encoding(false), cancellationToken);
            await File.WriteAllLinesAsync(listing, files, new UTF8Encoding(false), cancellationToken);

            var run = await RunAsync(new TargetSpec
            {
                ExecutablePath = interpreter,
                Arguments = $"-X utf8 \"{script}\" \"{listing}\"",
                WorkingDirectory = Path.GetDirectoryName(files[0])!,
                Timeout = Timeout,
            }, log, cancellationToken);

            if (run.Outcome is RunOutcome.LaunchFailed) return CompilerReport.NotChecked(run.LaunchError);

            var errors = new List<ParsedError>();
            var warnings = new List<ParsedError>();
            var parser = new PythonTracebackParser();

            foreach (var (file, chunk) in ByFile(run.Lines))
            {
                var problem = chunk.Where(l => !l.Text.StartsWith("@@WARNING@@", StringComparison.Ordinal)).ToList();

                if (problem.Count > 0 && parser.Parse(problem) is { } error) errors.Add(error);

                foreach (var line in chunk)
                {
                    if (PythonWarning().Match(line.Text) is not { Success: true } warning) continue;

                    var frame = new ErrorFrame { Order = 0, File = file, Line = int.Parse(warning.Groups["line"].Value), RawLine = line.Text, Origin = FrameOrigin.FirstParty };

                    warnings.Add(new ParsedError
                    {
                        LanguageId = "python",
                        Confidence = 90,
                        RawText = line.Text,
                        FirstLineSequence = line.Sequence,
                        ExceptionType = warning.Groups["type"].Value,
                        Message = warning.Groups["message"].Value,
                        Frames = [frame],
                        CulpritFrame = frame,
                    });
                }
            }

            return new CompilerReport(true, errors, warnings, run.Lines);
        }
        finally
        {
            foreach (var written in new[] { script, listing })
            {
                try { File.Delete(written); } catch (IOException) { }
            }
        }
    }

    private static IEnumerable<(string File, List<CapturedLine> Lines)> ByFile(IReadOnlyList<CapturedLine> lines)
    {
        string? file = null;
        var chunk = new List<CapturedLine>();

        foreach (var line in lines)
        {
            if (line.Text.StartsWith("@@FILE@@ ", StringComparison.Ordinal))
            {
                if (file is not null) yield return (file, chunk);

                file = line.Text["@@FILE@@ ".Length..].Trim();
                chunk = [];
                continue;
            }

            chunk.Add(line);
        }

        if (file is not null) yield return (file, chunk);
    }

    private static async Task<CompilerReport> JavaScriptAsync(string chosen, IReadOnlyList<string> files, Action<string>? log, CancellationToken cancellationToken)
    {
        if (NodeSetup.For(chosen) is not { Node: var node }) return CompilerReport.NotChecked("Node.js is not installed, so the code could not be checked.");

        var errors = new List<ParsedError>();
        var output = new List<CapturedLine>();
        var registry = new ParserRegistry(new ParserRegistry().Parsers.Where(p => p.LanguageId == "node"));

        // node checks one file at a time, so a program of many files is checked a few files at once - and reported in the
        // order of its files, whichever finished first.
        var runs = new TargetRunResult[files.Count];
        var atOnce = new ParallelOptions { MaxDegreeOfParallelism = Math.Clamp(Environment.ProcessorCount, 1, 8), CancellationToken = cancellationToken };

        await Parallel.ForEachAsync(Enumerable.Range(0, files.Count), atOnce, async (index, stopping) =>
        {
            // Told which kind of code it is: node --check passes a .js file it takes for a module by reading it, whatever is in it.
            var file = files[index];
            var spec = NodeSyntaxCheck.SpecFor(node, file, await File.ReadAllTextAsync(file, stopping), Path.GetDirectoryName(file)!, Timeout);
            var run = await RunAsync(spec, log, stopping);
            runs[index] = run with { Lines = NodeSyntaxCheck.AsSaidOf(run.Lines, file) };
        });

        foreach (var run in runs)
        {
            output.AddRange(run.Lines);

            if (run.Outcome != RunOutcome.ExitedClean && registry.Parse(run.Lines) is { } error) errors.Add(error);
        }

        return new CompilerReport(true, errors, [], output);
    }

    private static async Task<CompilerReport> CSharpAsync(string chosen, Action<string>? log, CancellationToken cancellationToken)
    {
        if (TargetFactory.FindOnPath("dotnet") is not { } dotnet) return CompilerReport.NotChecked("The .NET SDK is not installed, so the code could not be checked.");

        var project = ProgramLayout.CSharpProject(chosen);
        var target = project ?? chosen;

        var run = await RunAsync(new TargetSpec
        {
            ExecutablePath = dotnet,
            // A build the SDK thinks is up to date compiles nothing and so reports no warnings; --no-incremental always compiles.
            Arguments = $"build \"{target}\" --no-incremental -nologo -v q -clp:NoSummary",
            WorkingDirectory = Path.GetDirectoryName(target)!,
            Timeout = Timeout,
        }, log, cancellationToken);

        if (run.Outcome is RunOutcome.LaunchFailed) return CompilerReport.NotChecked(run.LaunchError);

        var errors = Distinct(new MsvcParser().ParseAll(run.Lines));
        var warnings = Distinct(MsvcParser.ParseWarnings(run.Lines));

        if (errors.Count == 0 && run.ExitCode != 0)
            return new CompilerReport(false, [], warnings, run.Lines, Problem: "dotnet build failed without reporting a compiler error, so the code is checked by running it instead.");

        return new CompilerReport(true, errors, warnings, run.Lines);
    }

    private static async Task<CompilerReport> GoAsync(string chosen, Action<string>? log, CancellationToken cancellationToken)
    {
        if (GoSetup.For(chosen) is not { Go: var go }) return CompilerReport.NotChecked("Go is not installed, so the code could not be checked.");

        var program = ProgramLayout.GoPackageOf(chosen);
        var folder = program.Module ?? Path.GetDirectoryName(chosen)!;
        var targets = program.Module is not null ? "." : string.Join(" ", program.Files.Select(f => $"\"{f}\""));
        var binary = Path.Combine(Path.GetTempPath(), "FixFinder-check", SystemPrograms.Named($"go-{Guid.NewGuid():N}"));

        try
        {
            var build = await RunAsync(new TargetSpec
            {
                ExecutablePath = go,
                Arguments = $"build -o \"{binary}\" {targets}",
                WorkingDirectory = folder,
                Timeout = Timeout,
                ExtraEnvironment = GoSetup.Environment,
            }, log, cancellationToken);

            if (build.Outcome is RunOutcome.LaunchFailed) return CompilerReport.NotChecked(build.LaunchError);

            var errors = Resolved(new GoCompileParser().ParseAll(build.Lines), folder);
            if (errors.Count > 0 || build.ExitCode != 0) return new CompilerReport(true, errors, [], build.Lines);

            var vet = await RunAsync(new TargetSpec
            {
                ExecutablePath = go,
                Arguments = $"vet {targets}",
                WorkingDirectory = folder,
                Timeout = Timeout,
                ExtraEnvironment = GoSetup.Environment,
            }, log, cancellationToken);

            var warnings = Resolved(new GoCompileParser().ParseAll(vet.Lines), folder)
                .Select(AsWarning)
                .ToList();

            return new CompilerReport(true, [], warnings, [.. build.Lines, .. vet.Lines]);
        }
        finally
        {
            try { File.Delete(binary); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }

    private static ParsedError AsWarning(ParsedError error) => new()
    {
        LanguageId = error.LanguageId,
        Confidence = error.Confidence,
        RawText = error.RawText,
        FirstLineSequence = error.FirstLineSequence,
        ExceptionType = "compile warning",
        ErrorCode = error.ErrorCode,
        Message = error.Message,
        Frames = error.Frames,
        CulpritFrame = error.CulpritFrame,
        Suggestions = error.Suggestions,
    };

    private static IReadOnlyList<ParsedError> Errors(ParserRegistry registry, IReadOnlyList<CapturedLine> lines)
    {
        if (registry.Parse(lines) is not { } first || first.LanguageId == "generic") return [];

        return [first, .. registry.Others(first, lines)];
    }

    private static IReadOnlyList<ParsedError> WarningsIn(IReadOnlyList<CapturedLine> lines) =>
        Distinct([.. GccClangParser.ParseWarnings(lines), .. MsvcParser.ParseWarnings(lines), .. JavaStackTraceParser.ParseWarnings(lines), .. ScalaCompileParser.ParseWarnings(lines),
            .. OCamlCompileParser.ParseWarnings(lines), .. RustCompileParser.ParseWarnings(lines), .. FortranParser.ParseWarnings(lines),
            .. ErlangParser.ParseWarnings(lines), .. KotlinCompileParser.ParseWarnings(lines), .. SwiftCompileParser.ParseWarnings(lines)]);

    private static List<ParsedError> Distinct(IEnumerable<ParsedError> errors) =>
        errors
            .GroupBy(e => $"{e.ErrorCode}|{e.Message}|{e.Frames.FirstOrDefault()?.File}|{e.Frames.FirstOrDefault()?.Line}", StringComparer.OrdinalIgnoreCase)
            .Select(g => g.First())
            .ToList();

    private static List<ParsedError> Resolved(IEnumerable<ParsedError> errors, string folder) =>
        errors.Select(error => WithFullPaths(error, folder)).ToList();

    private static ParsedError WithFullPaths(ParsedError error, string folder)
    {
        if (error.Frames.All(f => f.File is null || Path.IsPathRooted(f.File))) return error;

        ErrorFrame Full(ErrorFrame frame) => frame.File is { Length: > 0 } file && !Path.IsPathRooted(file)
            ? new ErrorFrame
            {
                Order = frame.Order, Symbol = frame.Symbol, File = Path.GetFullPath(Path.Combine(folder, file)), Line = frame.Line,
                Column = frame.Column, Module = frame.Module, Origin = frame.Origin, RawLine = frame.RawLine,
            }
            : frame;

        var frames = error.Frames.Select(Full).ToList();
        var culpritIndex = error.CulpritFrame is null ? -1 : error.Frames.ToList().IndexOf(error.CulpritFrame);
        var culprit = culpritIndex >= 0 ? frames[culpritIndex] : error.CulpritFrame;

        return new ParsedError
        {
            LanguageId = error.LanguageId,
            Confidence = error.Confidence,
            RawText = error.RawText,
            FirstLineSequence = error.FirstLineSequence,
            ExceptionType = error.ExceptionType,
            ErrorCode = error.ErrorCode,
            Message = error.Message,
            InGnuWords = error.InGnuWords,
            Frames = frames,
            CulpritFrame = culprit,
            Causes = error.Causes,
            Suggestions = error.Suggestions,
        };
    }

    private static async Task<TargetRunResult> RunAsync(TargetSpec spec, Action<string>? log, CancellationToken cancellationToken)
    {
        var runner = new TargetRunner();

        void Relay(string message) => log?.Invoke(message);

        runner.Log += Relay;

        try
        {
            return await runner.RunAsync(spec, cancellationToken);
        }
        finally
        {
            runner.Log -= Relay;
        }
    }
}
