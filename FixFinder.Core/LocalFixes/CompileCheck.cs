using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using FixFinder.Core.Execution;
using FixFinder.Core.Execution.Libraries;
using FixFinder.Core.Parsing;

namespace FixFinder.Core.LocalFixes;

/// <summary>What compiling the changed copy produced.</summary>
public sealed record CheckResult(
    bool Ran, int? ExitCode, IReadOnlyList<CapturedLine> Lines, IReadOnlyList<ParsedError> Errors)
{
    public bool Clean => Ran && ExitCode == 0 && Errors.Count == 0;

    public static CheckResult NotRun { get; } = new(false, null, [], []);
}

/// <summary>Compiles a copy of a file with a fix made in it, somewhere that is not the user's source tree.</summary>
public static class CompileCheck
{
    public static string Root { get; } = Path.Combine(Path.GetTempPath(), "FixFinder-check");

    private static readonly TimeSpan Timeout = TimeSpan.FromMinutes(2);

    /// <summary>
    /// Whether a file of this kind can be checked by compiling a copy - not JavaScript with JSX in it, which is no JavaScript
    /// until a build tool has turned it into some, and Axiom builds none.
    /// </summary>
    public static bool CanCheck(string path) => !Analysis.Frontends.JsxReader.HoldsJsx(path) && Path.GetExtension(path).ToLowerInvariant() switch
    {
        ".py" or ".java" or ".cs" => true,
        ".js" or ".mjs" or ".cjs" or ".go" => true,
        ".scala" or ".sc" => true,
        ".kt" => true,
        ".swift" => true,
        ".ml" => true,
        ".rs" => true,
        ".rb" => true,
        ".php" => true,
        ".lua" => true,
        ".pl" or ".pm" => true,
        ".dart" => true,
        ".ps1" => true,
        ".sh" or ".bash" => true,
        ".sql" => true,
        ".exs" or ".ex" => true,
        ".f90" or ".f95" or ".f03" or ".f08" => true,
        ".erl" => true,
        ".fsx" => true,
        ".ts" or ".mts" or ".cts" => true,
        ".c" or ".cpp" or ".cc" or ".cxx" or ".c++" => true,
        ".h" or ".hpp" or ".hh" or ".hxx" => true,
        _ => false,
    };

    public static async Task<CheckResult> RunAsync(
        SourceFile source,
        IReadOnlyList<string> lines,
        string? pythonInterpreter,
        CancellationToken cancellationToken)
    {
        // SQLite runs a changed script in a database of its own, in memory, after the scripts beside the original that make its tables.
        if (Sql.SqlProgram.IsSql(source.Path)) return await Sql.SqlRun.CheckAsync(source.Path, string.Join("\n", lines), Timeout, cancellationToken);

        var folder = Path.Combine(Root, Guid.NewGuid().ToString("N")[..12]);

        try
        {
            Directory.CreateDirectory(folder);

            var bytes = source.Render(lines);
            var copy = Path.Combine(folder, Path.GetFileName(source.Path));
            await File.WriteAllBytesAsync(copy, bytes, cancellationToken);

            if (SpecFor(copy, source.Path, folder, pythonInterpreter) is not { } spec) return CheckResult.NotRun;

            var key = KeyFor(spec, folder, source.Path, bytes);

            if (key is not null && Remembered.TryGetValue(key, out var known)) return known;

            // Kept from an earlier check - of this program, unchanged, with the same compiler and libraries - when one was.
            var keptKey = key is null ? null : KeptCompileChecks.KeyFor(key, spec, source.Path);
            if (keptKey is not null && KeptCompileChecks.Read(keptKey) is { } kept)
            {
                Remember(key!, kept);
                return kept;
            }

            var result = Path.GetExtension(copy).ToLowerInvariant() switch
            {
                ".cs" when !CSharpDirectCompile.HasDirectives(Encoding.UTF8.GetString(bytes)) && ProgramLayout.CSharpProject(source.Path) is null =>
                    await CompileCSharpAsync(spec, copy, folder, cancellationToken),
                ".java" => await CompileJavaAsync(spec, copy, source.Path, folder, cancellationToken),
                ".go" when ProgramLayout.GoPackageOf(source.Path).IsSingleFile && GoDirectBuild.KeyFor(Path.GetFileName(copy), Encoding.UTF8.GetString(bytes)) is { } plan =>
                    await CompileGoAsync(spec, copy, folder, plan, bytes, cancellationToken),
                ".fsx" => FSharpChecked(await CompileAsync(spec, direct: false, cancellationToken)),
                ".js" or ".mjs" or ".cjs" => await CompileAsync(spec, direct: false, cancellationToken, readFrom: copy),
                _ => await CompileAsync(spec, direct: false, cancellationToken),
            };

            if (!result.Ran) return result;

            // A compiler with no room on the disk says nothing of the change it was compiling.
            if (DiskFull.Stopped(result.ExitCode, result.Lines)) return CheckResult.NotRun;

            if (key is not null && WorthRemembering(result, copy))
            {
                Remember(key, result);
                if (keptKey is not null) KeptCompileChecks.Write(keptKey, result);
            }

            return result;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return CheckResult.NotRun;
        }
        finally
        {
            try
            {
                if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
            }
        }
    }

    /// <summary>
    /// An F# check read as F# writes its errors - and one that failed only for "Undefined value 'it'", which --typecheck-only
    /// says of a script that is one expression and nothing else, and which runs as it should, counts as one that passed.
    /// </summary>
    private static CheckResult FSharpChecked(CheckResult check)
    {
        if (!check.Ran) return check;

        var errors = new Parsing.Parsers.FSharpParser().ParseAll(check.Lines);
        var onlyCheckOnly = errors.Count == 0 && check.ExitCode != 0 &&
                            check.Lines.Any(line => line.Text.EndsWith($"error FS0971: {Parsing.Parsers.FSharpParser.CheckOnlyMessage}", StringComparison.Ordinal));

        return check with { ExitCode = onlyCheckOnly ? 0 : check.ExitCode, Errors = errors };
    }

    /// <summary>Whether two paths name the same file, as Windows compares them.</summary>
    private static bool SamePath(string first, string second) =>
        string.Equals(Path.GetFullPath(first), Path.GetFullPath(second), StringComparison.OrdinalIgnoreCase);

    /// <param name="readFrom">For code given to the compiler on its standard input, the file it is, which its errors are said of.</param>
    private static async Task<CheckResult> CompileAsync(TargetSpec spec, bool direct, CancellationToken cancellationToken, string? readFrom = null)
    {
        var registry = new ParserRegistry();
        var run = await new TargetRunner(registry).RunAsync(spec, cancellationToken);

        if (run.Outcome is RunOutcome.LaunchFailed or RunOutcome.TimedOut or RunOutcome.Cancelled)
            return CheckResult.NotRun;

        var lines = direct ? CSharpDirectCompile.AsBuildPrintsIt(run.Lines)
            : readFrom is not null ? NodeSyntaxCheck.AsSaidOf(run.Lines, readFrom)
            : run.Lines;

        return new CheckResult(true, run.ExitCode, lines, ErrorsIn(registry, lines));
    }

    private static async Task<CheckResult> CompileCSharpAsync(
        TargetSpec build, string copy, string folder, CancellationToken cancellationToken)
    {
        var name = Path.GetFileName(copy);
        var captured = CSharpDirectCompile.TemplateFor(name, build.ExecutablePath);

        if (captured.IsCompletedSuccessfully && captured.Result is null) return await CompileAsync(build, direct: false, cancellationToken);

        return await FasterCheck.RunAsync(
            "csc",
            CSharpDirectCompile.TrustFor(name),
            token => CompileAsync(build, direct: false, token),
            async (target, targetFolder, token) =>
                await captured.WaitAsync(token) is { } template
                    ? await CompileAsync(CSharpDirectCompile.SpecFor(template, target, targetFolder, Timeout), direct: true, token)
                    : null,
            copy, folder, everyLine: false, cancellationToken);
    }

    private static async Task<CheckResult> CompileJavaAsync(
        TargetSpec javac, string copy, string original, string folder, CancellationToken cancellationToken)
    {
        if (JavaCompileServer.For(javac.ExecutablePath) is not { } server) return await CompileAsync(javac, direct: false, cancellationToken);

        return await FasterCheck.RunAsync(
            "javac",
            server.Trust,
            token => CompileAsync(javac, direct: false, token),
            async (target, targetFolder, token) =>
            {
                if (await server.CompileAsync(JavacArguments(target, original, targetFolder), Timeout, token) is not { } reply)
                    return null;

                var lines = JavaCompileServer.Lines(reply.Output, javac.OutputEncoding);

                return new CheckResult(true, reply.ExitCode, lines, ErrorsIn(new ParserRegistry(), lines));
            },
            copy, folder, everyLine: true, cancellationToken);
    }

    public static void Prepare(SourceFile source)
    {
        if (!Path.GetExtension(source.Path).Equals(".go", StringComparison.OrdinalIgnoreCase)) return;

        try
        {
            var content = source.Render(source.Lines);
            var name = Path.GetFileName(source.Path);

            if (ProgramLayout.GoPackageOf(source.Path).IsSingleFile &&
                GoSetup.For(source.Path) is { Go: var go } && GoDirectBuild.KeyFor(name, Encoding.UTF8.GetString(content)) is { } key)
                _ = GoDirectBuild.PlanFor(go, key, name, content);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }

    private static async Task<CheckResult> CompileGoAsync(
        TargetSpec build, string copy, string folder, string key, byte[] content, CancellationToken cancellationToken)
    {
        var go = build.ExecutablePath;
        var trust = GoDirectBuild.TrustFor(go);
        var planned = GoDirectBuild.PlanFor(go, key, Path.GetFileName(copy), content);

        if (planned.IsCompletedSuccessfully && planned.Result is null) return await CompileAsync(build, direct: false, cancellationToken);

        return await FasterCheck.RunAsync(
            "go",
            trust,
            token => CompileAsync(build, direct: false, token),
            async (target, targetFolder, token) =>
                await planned.WaitAsync(token) is { } plan
                    ? await GoDirectBuild.RunAsync(plan, target, targetFolder, Timeout, token)
                    : null,
            copy, folder, everyLine: true, cancellationToken);
    }

    /// <summary>
    /// What javac is given to check a copy of one file: the original's source roots, so the rest of the program is there,
    /// and the libraries its project names, so a program built with them is checked with them.
    /// </summary>
    internal static IReadOnlyList<string> JavacArguments(string copy, string originalFile, string folder)
    {
        var libraries = JavaLibraries.For(originalFile);

        // A processor the program's build names, or its libraries hold, writes code the program calls, so a copy is checked
        // with it run; with none, processing stays off, as the program's own build has it.
        IEnumerable<string> processing = libraries.ProcessorPath.Count > 0 ? ["-processorpath", string.Join(Path.PathSeparator, libraries.ProcessorPath)] : ["-proc:none"];

        // The copy stands outside the program's source, so in a program written as a module it is patched into the module, as
        // a module's tests are compiled.
        var sourceAndLibraries = JavaModules.SourceAndLibraries(
            ProgramLayout.JavaSourceRoot(originalFile), libraries.OtherSourceRoots(originalFile), libraries.ClassPath, [Path.GetDirectoryName(Path.GetFullPath(copy))!]);

        // A processor runs only on the files javac is given by name, so with one, the rest of the program is named too - all
        // but the file the copy stands in for.
        // A fix is checked for the Java the program itself is compiled for, with its preview features, by the same JDK.
        return
        [
            .. JavaSetup.For(originalFile).Setup?.CompilerOptions ?? [],
            .. processing, CompiledLanguages.JavaLint, "-Xmaxerrs", "500", "-d", Path.Combine(folder, "out"), .. sourceAndLibraries, copy,
            .. libraries.SourcesToName(originalFile),
        ];
    }

    private static readonly ConcurrentDictionary<string, CheckResult> Remembered = new(StringComparer.Ordinal);

    private static void Remember(string key, CheckResult result)
    {
        if (Remembered.Count >= MostRemembered) Remembered.Clear();
        Remembered[key] = result;
    }

    /// <summary>Forgets every check remembered while Axiom has been open, as a new Axiom would start: for tests.</summary>
    internal static void ForgetRemembered() => Remembered.Clear();

    private const int MostRemembered = 256;

    private const int MostNeighbours = 2000;

    internal static string? KeyFor(TargetSpec spec, string folder, string original, byte[] content)
    {
        var extension = Path.GetExtension(original).ToLowerInvariant();

        // The lines that start with # - C#'s #: directives, C's #include - read only for a language that has them: a Java
        // file of a million lines would otherwise be turned into a text and a million lines again for each change compiled.
        List<string>? directivesRead = null;
        List<string> Directives() => directivesRead ??= Encoding.UTF8.GetString(content).Split('\n')
            .Select(line => line.TrimStart())
            .Where(line => line.StartsWith('#'))
            .ToList();

        if (extension == ".cs" && Directives().Any(line => line.StartsWith("#:", StringComparison.Ordinal)))
            return null;

        if (extension == ".cs" && ProgramLayout.CSharpProject(original) is not null) return null;

        // The language version a program is built for is part of what was checked, and a result remembered under one must
        // never answer for another - a "compiles" from Java 17 would pass a fix written with var that Java 8 rejects. The
        // version reaches the key through the compiler and its arguments: the JDK, the -std or --release it is given.
        var key = new StringBuilder()
            .Append(spec.ExecutablePath).Append('\n')
            .Append(spec.Arguments.Replace(folder, "<copy>", StringComparison.OrdinalIgnoreCase)).Append('\n')
            .Append(spec.LaunchViaDotnet).Append('\n')
            .Append(original).Append('\n')
            .Append(Convert.ToHexString(SHA256.HashData(content))).Append('\n');

        foreach (var (name, value) in spec.ExtraEnvironment.OrderBy(pair => pair.Key, StringComparer.Ordinal))
            key.Append(name).Append('=').Append(value).Append('\n');

        if (extension is ".java" or ".c" or ".cpp" or ".cc" or ".cxx" or ".c++" or ".go" or ".h" or ".hpp" or ".hh" or ".hxx" or ".scala" or ".sc" or ".kt" or ".swift" or ".ml" or ".rs" or
            ".f90" or ".f95" or ".f03" or ".f08" or ".erl")
        {
            if (extension != ".java" && Directives().Any(line => line.Contains("..", StringComparison.Ordinal)))
                return null;

            foreach (var around in FoldersReadFrom(original, extension))
            {
                if (Neighbours(around) is not { } listing) return null;
                key.Append(listing);
            }
        }

        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key.ToString())));
    }

    /// <summary>
    /// The folders whose files a compile can read, so a change to any of them is a different check: Java's source root; a
    /// Go file's folder; a C or C++ file's folder - and, built by a build file, that file's folder and the include folders
    /// it names.
    /// </summary>
    private static IEnumerable<string> FoldersReadFrom(string original, string extension)
    {
        if (extension == ".java") return [ProgramLayout.JavaSourceRoot(original)];
        if (extension == ".go") return [Path.GetDirectoryName(original)!];
        if (extension is ".scala" or ".sc") return [ScalaProgram.SbtSourceRoot(Path.GetFullPath(original)) ?? Path.GetDirectoryName(original)!];
        if (extension == ".kt") return [KotlinProgram.FolderReadFrom(original)];
        if (extension == ".swift") return SwiftProgram.FoldersReadFrom(original);
        if (extension == ".ml") return [Path.GetDirectoryName(original)!];
        if (extension == ".rs") return RustProgram.Of(original).Files.Select(file => Path.GetDirectoryName(file)!).Distinct(StringComparer.OrdinalIgnoreCase);
        if (FortranBuild.Extensions.Contains(extension)) return [Path.GetDirectoryName(original)!];
        if (extension == ".erl") return [Path.GetDirectoryName(original)!];

        var build = extension is ".h" or ".hpp" or ".hh" or ".hxx" ? NativeBuild.ForHeader(original) : NativeBuild.For(original).Build;
        IEnumerable<string> folders = build is null ? [Path.GetDirectoryName(original)!] : [Path.GetDirectoryName(original)!, build.Folder, .. build.IncludeFolders];

        return folders.Distinct(StringComparer.OrdinalIgnoreCase);
    }

    private static string? Neighbours(string folder)
    {
        var options = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = 0 };
        var listing = new StringBuilder();
        var count = 0;

        try
        {
            foreach (var file in new DirectoryInfo(folder).EnumerateFiles("*", options))
            {
                if (++count > MostNeighbours) return null;

                listing.Append(file.FullName).Append('|').Append(file.Length).Append('|').Append(file.LastWriteTimeUtc.Ticks).Append('\n');
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            return null;
        }

        return listing.ToString();
    }

    internal static bool WorthRemembering(CheckResult result, string copy)
    {
        if (!result.Ran) return false;
        if (result.Clean) return true;
        if (result.Errors.Count == 0) return false;

        var name = Path.GetFileName(copy);

        return result.Errors.All(error =>
            (error.CulpritFrame ?? error.Frames.FirstOrDefault())?.File is { } file &&
            Path.GetFileName(file).Equals(name, StringComparison.OrdinalIgnoreCase));
    }

    public static IReadOnlyList<ParsedError> ErrorsIn(ParserRegistry registry, IReadOnlyList<CapturedLine> lines)
    {
        if (registry.Parse(lines) is not { } first) return [];

        if (first.LanguageId == "generic") return [];

        return [first, .. registry.Others(first, lines)];
    }

    internal static TargetSpec? SpecFor(string copy, string original, string folder, string? python)
    {
        var originalFolder = Path.GetDirectoryName(original)!;

        switch (Path.GetExtension(copy).ToLowerInvariant())
        {
            case ".py":
                var interpreter = python ?? TargetFactory.FindOnPath("python") ?? TargetFactory.FindOnPath("py");
                if (interpreter is null) return null;

                // A notebook's code is compiled as Jupyter compiles a cell, where await may be used outside a function.
                return copy.EndsWith(NotebookScript.ScriptEnding, StringComparison.OrdinalIgnoreCase)
                    ? Spec(interpreter,
                        "-X utf8 -c \"import ast, sys; compile(open(sys.argv[1], 'rb').read(), sys.argv[1], 'exec', " +
                        $"flags=getattr(ast, 'PyCF_ALLOW_TOP_LEVEL_AWAIT', 0), dont_inherit=True)\" \"{copy}\"",
                        folder)
                    : Spec(interpreter, $"-X utf8 -m py_compile \"{copy}\"", folder);

            case ".java":
                if (JavaSetup.For(original).Setup is not { } setup) return null;

                return Spec(
                    setup.Jdk.Javac,
                    CompiledLanguages.ShortEnough(string.Join(" ", JavacArguments(copy, original, folder).Select(a => a.StartsWith('-') ? a : $"\"{a}\"")), folder, "javac"),
                    folder);

            case ".c" or ".cpp" or ".cc" or ".cxx" or ".c++":
                return Native(copy, originalFolder, folder, others: ProgramLayout.NativeSources(original).Skip(1).ToList(), build: NativeBuild.For(original).Build);

            case ".h" or ".hpp" or ".hh" or ".hxx" when NativeBuild.ForHeader(original) is { } headerBuild:
            {
                // The program is copied whole, laid out as it is, with the header changed: its sources may be in another
                // folder from the header, and only in a copy of the whole is each of them sure to read the changed one.
                var copiedProgram = Path.Combine(folder, "program");
                if (!IsInside(original, headerBuild.Folder) || !CopyTree(headerBuild.Folder, copiedProgram, original, copy)) return null;

                var moved = headerBuild.MovedTo(headerBuild.Folder, copiedProgram);
                return Native(moved.Sources[0], Path.GetDirectoryName(moved.Sources[0])!, folder, others: moved.Sources.Skip(1).ToList(), build: moved);
            }

            case ".h" or ".hpp" or ".hh" or ".hxx":
            {
                if (ProgramLayout.HeaderProgram(original) is not { Count: > 0 } including) return null;

                foreach (var file in ProgramLayout.HeaderNeighbours(original))
                {
                    var target = Path.Combine(folder, Path.GetFileName(file));
                    if (!target.Equals(copy, StringComparison.OrdinalIgnoreCase)) File.Copy(file, target, overwrite: true);
                }

                var copies = including.Select(file => Path.Combine(folder, Path.GetFileName(file))).ToList();
                return Native(copies[0], originalFolder, folder, others: copies.Skip(1).ToList());
            }

            case ".js" or ".mjs" or ".cjs":
                if (NodeSetup.For(original) is not { Node: var node }) return null;

                // Checked as the kind of code Node.js takes the original for: a copy here has no package.json above it to say.
                return NodeSyntaxCheck.SpecFor(node, original, File.ReadAllText(copy), folder, Timeout);

            case ".go":
                if (GoSetup.For(original) is not { Go: var go }) return null;

                var program = ProgramLayout.GoPackageOf(original);
                if (program.IsSingleFile) return Spec(go, $"build -o \"{Path.Combine(folder, SystemPrograms.Named("check"))}\" \"{copy}\"", folder).WithEnvironment(GoSetup.Environment);

                if (program.Module is not null)
                {
                    var module = Path.Combine(folder, "module");
                    if (!CopyTree(program.Module, module, original, copy)) return null;

                    return Spec(go, $"build -o \"{Path.Combine(folder, SystemPrograms.Named("check"))}\" .", module).WithEnvironment(GoSetup.Environment);
                }

                var files = new List<string> { copy };

                foreach (var other in program.Files.Skip(1))
                {
                    var target = Path.Combine(folder, Path.GetFileName(other));
                    File.Copy(other, target, overwrite: true);
                    files.Add(target);
                }

                return Spec(go, $"build -o \"{Path.Combine(folder, SystemPrograms.Named("check"))}\" {string.Join(" ", files.Select(f => $"\"{f}\""))}", folder)
                    .WithEnvironment(GoSetup.Environment);

            case ".scala" or ".sc":
            {
                if (ScalaSetup.For(original).Setup is not { } scala) return null;

                // The copy is compiled with the rest of its program, read from where it is, as the version of Scala the
                // program is built with - and with Scala CLI's build in the copy's own folder, removed with it.
                var whole = Path.GetFullPath(original);
                var programWithCopy = ScalaProgram.Of(original).Files
                    .Select(file => file.Equals(whole, StringComparison.OrdinalIgnoreCase) ? copy : file)
                    .ToList();

                return Spec(scala.Cli.Program, ScalaSetup.Arguments("compile", scala, Path.Combine(folder, "workspace"), programWithCopy, mainClass: null), folder);
            }

            // The copy is compiled with the rest of its program, read from where it is.
            case ".kt":
                return KotlinBuild.Check(original, copy, folder, Timeout);

            case ".swift":
                return SwiftBuild.Check(original, copy, folder, Timeout);

            case ".ml":
            {
                if (OCamlToolchains.Usual is not { } ocaml) return null;

                // The copy stands in the folder in place of the original; the rest of the program is copied in beside it, and
                // all of it is compiled there, in the order the program is - so nothing is written beside the original.
                var whole = Path.GetFullPath(original);
                var ocamlProgram = OCamlProgram.Of(original);
                var names = ocamlProgram.Files.Select(Path.GetFileName).OfType<string>().ToList();
                var (steps, stepsArguments) = OCamlBuild.WriteSteps(folder, ocamlProgram.Files.Where(file => !file.Equals(whole, StringComparison.OrdinalIgnoreCase)),
                    OCamlBuild.CompileArguments(ocaml, names, ocamlProgram.Libraries, "check.byte"), ocaml);

                return Spec(steps, stepsArguments, folder);
            }

            case ".rb":
                // ruby -c reads the copy and runs none of it, as the program is checked before it runs.
                return ScriptLanguages.CheckOf(ScriptLanguages.Ruby, copy, Timeout);

            case ".php":
                // php -l reads the copy and runs none of it.
                return ScriptLanguages.CheckOf(ScriptLanguages.Php, copy, Timeout);

            case ".lua":
                // luac -p reads the copy and runs none of it.
                return ScriptLanguages.CheckOf(ScriptLanguages.Lua, copy, Timeout);

            case ".pl" or ".pm":
                // perl -c compiles the copy and runs none of it but its use lines and BEGIN blocks, as running it would.
                return ScriptLanguages.CheckOf(ScriptLanguages.Perl, copy, Timeout);

            case ".dart":
                // dart analyze reads the copy and runs none of it, failing only for an error.
                return ScriptLanguages.CheckOf(ScriptLanguages.Dart, copy, Timeout);

            case ".ps1":
                // PowerShell's parser reads the copy and runs none of it.
                return ScriptLanguages.CheckOf(ScriptLanguages.PowerShell, copy, Timeout);

            case ".sh" or ".bash":
                // bash -n reads the copy and runs none of it.
                return ScriptLanguages.CheckOf(ScriptLanguages.Bash, copy, Timeout);

            case ".exs" or ".ex":
                // Elixir compiles the copy and runs none of it but what sits directly inside a defmodule, as running it would.
                return ScriptLanguages.CheckOf(ScriptLanguages.Elixir, copy, Timeout);

            case ".ts" or ".mts" or ".cts":
                // Node.js strips the copy's types and compiles what is left, and runs none of it: the Node.js the program runs with,
                // as a fix is checked for what it will run on - and only one that strips types, as given one that does not, the
                // check says it cannot strip them and exits 0, and a copy nothing read would be called one that compiles.
                if (NodeSetup.For(original) is not { Node: var programsNode } || !TypeScriptCheck.NodeRunsTypeScript(programsNode) ||
                    ScriptLanguages.WhyCheckScriptNotWritten(ScriptLanguages.TypeScript) is not null)
                {
                    return null;
                }

                return ScriptLanguages.CheckOf(ScriptLanguages.TypeScript, copy, Timeout, checker: programsNode);

            case ".fsx":
            {
                // A file another script in its folder loads is checked through that script, with the copy in its place: a file
                // made to be loaded need not check on its own - one that starts with module Helpers does not.
                var loader = Directory.EnumerateFiles(originalFolder, "*.fsx")
                    .Where(script => !SamePath(script, original))
                    .FirstOrDefault(script => FSharpScript.Loaded(script).Any(loaded => SamePath(loaded, original)));
                var checkedScript = loader ?? original;

                // F# Interactive checks the files a script loads along with it, so each is copied beside the copy, as far from it
                // as from the script, where #load finds it; one outside the script's folder is not, and the check says so.
                foreach (var file in Checking.ProgramFiles.Of(checkedScript).Where(file => !SamePath(file, original)))
                {
                    var placed = Path.GetRelativePath(originalFolder, file);
                    if (placed.StartsWith("..", StringComparison.Ordinal) || Path.IsPathRooted(placed)) continue;

                    var into = Path.Combine(folder, placed);
                    Directory.CreateDirectory(Path.GetDirectoryName(into)!);
                    File.Copy(file, into, overwrite: false);
                }

                return ScriptLanguages.CheckOf(ScriptLanguages.FSharp, Path.Combine(folder, Path.GetFileName(checkedScript)), Timeout);
            }

            case ".rs":
            {
                if (RustToolchains.Usual is not { } rustc) return null;

                // The crate is copied laid out as it is - its mod files where rustc looks for them - with the copy in place of
                // the original, and built there as the program is: the same edition, rustc's messages as JSON.
                var whole = Path.GetFullPath(original);
                var layout = RustProgram.Of(original);
                var crate = Path.Combine(folder, "crate");

                foreach (var file in layout.Files.Append(whole).Distinct(StringComparer.OrdinalIgnoreCase))
                {
                    var relative = Path.GetRelativePath(layout.Folder, file);
                    if (relative.StartsWith("..", StringComparison.Ordinal) || Path.IsPathRooted(relative)) return null;

                    var target = Path.Combine(crate, relative);
                    Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                    File.Copy(file.Equals(whole, StringComparison.OrdinalIgnoreCase) ? copy : file, target, overwrite: true);
                }

                return Spec(rustc.Program,
                    RustBuild.CompileArguments(RustBuild.EditionFor(layout, rustc), Path.GetRelativePath(layout.Folder, layout.Root), Path.Combine(folder, SystemPrograms.Named("check"))),
                    crate);
            }

            case ".erl":
            {
                if (ErlangBuild.Erlc() is not { } erlc) return null;

                // The modules of the program the changed module calls come with the copy, and the compiled modules are
                // written into the check's own folder.
                var whole = Path.GetFullPath(original);
                var checkFolder = Path.GetDirectoryName(copy)!;
                var checkedFiles = new List<string>();

                foreach (var file in ErlangBuild.Files(original))
                {
                    if (!file.Equals(whole, StringComparison.OrdinalIgnoreCase))
                        File.Copy(file, Path.Combine(checkFolder, Path.GetFileName(file)), overwrite: true);

                    checkedFiles.Add(file.Equals(whole, StringComparison.OrdinalIgnoreCase) ? Path.GetFileName(copy) : Path.GetFileName(file));
                }

                return Spec(erlc, ErlangBuild.CompileArguments(checkFolder, checkedFiles), checkFolder);
            }

            case ".f90" or ".f95" or ".f03" or ".f08":
            {
                if (FortranBuild.Gfortran() is not { } gfortran) return null;

                // The files of the program whose modules the changed file uses come with the copy, each before the files that
                // use it, and gfortran's .mod files are kept in the check's own folder.
                var whole = Path.GetFullPath(original);
                var checkFolder = Path.GetDirectoryName(copy)!;
                var checkedFiles = new List<string>();

                foreach (var file in FortranBuild.Files(original))
                {
                    if (!file.Equals(whole, StringComparison.OrdinalIgnoreCase))
                        File.Copy(file, Path.Combine(checkFolder, Path.GetFileName(file)), overwrite: true);

                    checkedFiles.Add(file.Equals(whole, StringComparison.OrdinalIgnoreCase) ? Path.GetFileName(copy) : Path.GetFileName(file));
                }

                return Spec(gfortran, FortranBuild.CheckArguments(checkFolder, checkedFiles), checkFolder);
            }

            case ".cs":
                if (TargetFactory.FindOnPath("dotnet") is not { } dotnet) return null;

                // A copy is built with the .NET SDK the program is: the global.json that chooses it comes with the copy.
                if (ProgramLayout.CSharpProject(original) is { } project)
                {
                    var copied = Path.Combine(folder, "project");
                    if (!CopyTree(Path.GetDirectoryName(project)!, copied, original, copy)) return null;
                    ProgramCopy.KeepDotnetSdkChoice(Path.GetDirectoryName(project)!, copied);

                    return Spec(dotnet, $"build \"{Path.Combine(copied, Path.GetFileName(project))}\" -nologo -v q", copied);
                }

                ProgramCopy.KeepDotnetSdkChoice(originalFolder, folder);
                return Spec(dotnet, $"build \"{copy}\" -nologo -v q", folder);

            default:
                return null;
        }
    }

    /// <summary>
    /// Compiling a changed copy of a C or C++ file with the rest of its program: the copy's own folder holds nothing else,
    /// so its headers are found in the original's folder - and in the include folders its build file names, given with the
    /// definitions, standard and libraries the program is built with.
    /// </summary>
    internal static TargetSpec? Native(string copy, string originalFolder, string folder, bool reuseMsvcEnvironment = true, IReadOnlyList<string>? others = null, NativeBuild? build = null)
    {
        var cpp = !Path.GetExtension(copy).Equals(".c", StringComparison.OrdinalIgnoreCase);
        var exe = Path.Combine(folder, SystemPrograms.Named("check"));
        var rest = string.Concat((others ?? []).Select(o => $" \"{o}\""));

        if (Toolchains.FindGnu(cpp) is { } gnu)
        {
            var standard = CompiledLanguages.GnuWarnings(cpp, build?.Standard ?? NativeStandards.RememberedFor(Path.Combine(originalFolder, Path.GetFileName(copy))));
            return Spec(gnu.Program, $"{standard}-Wformat -I \"{originalFolder}\" {build?.GnuCompileFlags}-o \"{exe}\" \"{copy}\"{rest}{build?.GnuLinkFlags}", folder);
        }

        if (Toolchains.FindMsvc() is not { SetupScript: { } vcvarsall }) return null;

        var flags = CompiledLanguages.MsvcFlags(cpp, debugInfo: false, build?.Standard) + build?.MsvcCompileFlags;
        var named = string.Equals(Path.GetDirectoryName(copy), folder, StringComparison.OrdinalIgnoreCase) ? Path.GetFileName(copy) : copy;
        var compile = $"{flags} /I \"{originalFolder}\" /Fe:check.exe \"{named}\"{rest}{build?.MsvcLinkFlags}";

        if (reuseMsvcEnvironment && Toolchains.MsvcEnvironment() is { } environment && Toolchains.ClIn(environment) is { } cl)
        {
            return new TargetSpec
            {
                ExecutablePath = cl,
                Arguments = compile,
                WorkingDirectory = folder,
                Timeout = Timeout,
                ExtraEnvironment = environment,
            };
        }

        var batch = Path.Combine(folder, "check.cmd");

        File.WriteAllText(batch, string.Join("\r\n",
        [
            "@echo off",
            $"call \"{vcvarsall}\" x64 >nul",
            "if errorlevel 1 (echo Axiom: could not set up the MSVC environment & exit /b 1)",
            $"cd /d \"{folder}\"",
            $"cl {compile}",
            "exit /b %errorlevel%",
            "",
        ]), new UTF8Encoding(false));

        return Spec("cmd.exe", $"/c \"{batch}\"", folder);
    }

    private static readonly HashSet<string> NotCopied = new(StringComparer.OrdinalIgnoreCase) { "bin", "obj", ".git", ".vs", ".idea", "node_modules" };

    private static bool IsInside(string path, string folder)
    {
        var relative = Path.GetRelativePath(folder, path);
        return !relative.StartsWith("..", StringComparison.Ordinal) && !Path.IsPathRooted(relative);
    }

    private const int MostProjectFiles = 500;

    private static bool CopyTree(string from, string to, string original, string changed)
    {
        var files = new List<string>();
        var pending = new Stack<string>([from]);

        while (pending.Count > 0)
        {
            var directory = pending.Pop();

            foreach (var sub in Directory.EnumerateDirectories(directory))
                if (!NotCopied.Contains(Path.GetFileName(sub)) && ProgramCopy.IsCopied(Path.GetFileName(sub))) pending.Push(sub);

            files.AddRange(Directory.EnumerateFiles(directory));
            if (files.Count > MostProjectFiles) return false;
        }

        foreach (var file in files)
        {
            var target = Path.Combine(to, Path.GetRelativePath(from, file));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);

            var isOriginal = Path.GetFullPath(file).Equals(Path.GetFullPath(original), StringComparison.OrdinalIgnoreCase);
            File.Copy(isOriginal ? changed : file, target, overwrite: true);
        }

        return true;
    }

    private static TargetSpec Spec(string program, string arguments, string folder) => new()
    {
        ExecutablePath = program,
        Arguments = arguments,
        WorkingDirectory = folder,
        Timeout = Timeout,
    };
}
