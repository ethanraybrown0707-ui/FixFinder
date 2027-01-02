using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using FixFinder.Core.Execution.Libraries;

namespace FixFinder.Core.Execution;

/// <summary>How to build one source file, and how to run what comes out.</summary>
public sealed record BuildAndRun(TargetSpec Compile, TargetSpec Run, string Explanation)
{
    /// <summary>A folder that is of no use once the program in it has run, or null where it is used again.</summary>
    public string? UsedOnce { get; init; }

    public TargetSpec Runnable => new()
    {
        ExecutablePath = Run.ExecutablePath,
        Arguments = Run.Arguments,
        WorkingDirectory = Run.WorkingDirectory,
        LaunchViaDotnet = Run.LaunchViaDotnet,
        ExtraEnvironment = Run.ExtraEnvironment,
        Timeout = Run.Timeout,
        OutputEncoding = Run.OutputEncoding,
    };
}

/// <summary>Builds C, C++, Java, Kotlin, Swift, Scala, OCaml, Rust, Fortran and Erlang source before running it.</summary>
public static partial class CompiledLanguages
{
    public static string BuildRoot { get; } = Path.Combine(Engine.DataFolder.Root, "build");

    [GeneratedRegex(@"^[ \t]*package\s+([A-Za-z_][\w.]*)\s*;", RegexOptions.Multiline)]
    private static partial Regex JavaPackagePattern();

    public static bool Handles(string extension) => extension.ToLowerInvariant() switch
    {
        ".c" or ".cpp" or ".cc" or ".cxx" or ".c++" or ".java" or ".kt" or ".swift" or ".scala" or ".sc" or ".ml" or ".rs" => true,
        ".f90" or ".f95" or ".f03" or ".f08" => true,
        ".erl" => true,
        _ => false,
    };

    public static (BuildAndRun? Plan, string? Problem) Prepare(string source, TimeSpan timeout)
    {
        var extension = Path.GetExtension(source).ToLowerInvariant();
        var output = OutputDirectory(source);

        return extension switch
        {
            ".c" => Native(source, output, timeout, cpp: false),
            ".cpp" or ".cc" or ".cxx" or ".c++" => Native(source, output, timeout, cpp: true),
            ".java" => Java(source, output, timeout),
            ".kt" => KotlinBuild.Prepare(source, output, timeout),
            ".swift" => SwiftBuild.Prepare(source, output, timeout),
            ".scala" or ".sc" => Scala(source, output, timeout),
            ".ml" => OCamlBuild.Prepare(source, output, timeout),
            ".rs" => RustBuild.Prepare(source, output, timeout),
            ".f90" or ".f95" or ".f03" or ".f08" => FortranBuild.Prepare(source, output, timeout),
            ".erl" => ErlangBuild.Prepare(source, output, timeout),
            _ => (null, null),
        };
    }

    /// <summary>
    /// A Scala program, built and run by Scala CLI with the version of Scala it needs, offline - and with Scala CLI's
    /// build kept in FixFinder's own build folder, so nothing is written into the program's.
    /// </summary>
    /// <remarks>
    /// Scala CLI is run without its compile server, which would stay running after FixFinder had finished, so it compiles
    /// the program again before running it: the build first, to read its errors, then the run.
    /// </remarks>
    private static (BuildAndRun?, string?) Scala(string source, string output, TimeSpan timeout)
    {
        var (setup, problem) = ScalaSetup.For(source);
        if (setup is null) return (null, problem);

        var layout = ScalaProgram.Of(source);

        var compile = Spec(setup.Cli.Program, ScalaSetup.Arguments("compile", setup, output, layout.Files, mainClass: null), layout.Folder, timeout);
        var run = Spec(setup.Cli.Program, ScalaSetup.Arguments("run", setup, output, layout.Files, layout.MainClass), layout.Folder, timeout);

        var main = layout.MainClass is { } mainClass ? $" its main {mainClass}" : " it";
        var startsIn = layout.BuildFile is not null ? $" from {Path.GetFileName(layout.Folder)}, where its build.sbt is, as sbt runs it" : "";

        return (new BuildAndRun(compile, run,
            $"Building it{Along(layout.Files)} with {setup.Explained}, using Scala CLI ({setup.Cli.FoundIn}), then running{main}{startsIn}."), null);
    }

    private static (BuildAndRun?, string?) Native(string source, string output, TimeSpan timeout, bool cpp)
    {
        var language = cpp ? "C++" : "C";
        var exe = Path.Combine(output, SystemPrograms.Named(Path.GetFileNameWithoutExtension(source)));
        var start = WorkingFolder.For(source);

        var lookup = NativeBuild.For(source);
        var build = lookup.Build;
        var sources = build?.Sources ?? ProgramLayout.NativeSources(source);

        if (Toolchains.FindGnu(cpp) is { } gnu)
        {
            var compile = Spec(gnu.Program, GnuArguments(source, exe, sources, build, cpp), Path.GetDirectoryName(source)!, timeout);

            return (new BuildAndRun(compile, Run(exe, start.Folder, timeout), NativeExplanation(gnu.Name, source, sources, lookup, cpp, start)), null);
        }

        if (Toolchains.FindMsvc() is { SetupScript: { } script } msvc)
        {
            var batch = WriteMsvcBatch(sources, exe, output, script, cpp, build);

            var compile = Spec("cmd.exe", $"/c \"{batch}\"", output, timeout);

            return (new BuildAndRun(compile, Run(exe, start.Folder, timeout), NativeExplanation(msvc.Name, source, sources, lookup, cpp, start)), null);
        }

        return (null,
            $"{Path.GetFileName(source)} is {language}, which has to be compiled before it can run, " +
            "and no compiler was found.\n\n" +
            (OperatingSystem.IsWindows()
                ? "Install one of:\n" +
                  "  •  Visual Studio Build Tools (gives you cl.exe)\n" +
                  "  •  MSYS2, MinGW-w64 or LLVM (gives you gcc or clang on PATH)\n\n" +
                  "Axiom finds Visual Studio automatically, so it does not need to be on PATH."
                : OperatingSystem.IsMacOS() ? "Install Apple's command line tools, which hold clang, by running xcode-select --install in Terminal."
                : "Install gcc or clang with your system's package manager."));
    }

    /// <summary>
    /// gcc's or clang's arguments for a C or C++ program: debugging information and no optimising, the standard and warnings
    /// it is held to - the standard its build file gives, else the one its code was found to build as when it last did not
    /// build as C++17 or the compiler's own C - and what its build file adds.
    /// </summary>
    private static string GnuArguments(string source, string exe, IReadOnlyList<string> sources, NativeBuild? build, bool cpp) =>
        $"-g -O0 -Wformat -fdiagnostics-parseable-fixits {GnuWarnings(cpp, build?.Standard ?? NativeStandards.RememberedFor(source))}" +
        $"{build?.GnuCompileFlags}-o \"{exe}\" {Quoted(sources)}{build?.GnuLinkFlags}";

    /// <summary>
    /// A second copy of a C or C++ program gcc builds, built as the first with Axiom's crash report added
    /// (<see cref="NativeCrashReport"/>), into a folder of its own - for a program that crashed without a word, to find where
    /// it crashed. Null when gcc is not what builds it here, as only gcc's build was seen to give addr2line the lines it
    /// reads, or when this is not Windows, whose way of stopping a program the report hooks into.
    /// </summary>
    public static BuildAndRun? PrepareCrashReported(string source, TargetSpec normalRun)
    {
        if (CrashReportBuilder(source) is not { } gnu) return null;

        var cpp = gnu.Name == "g++";

        var output = Path.Combine(OutputDirectory(source), "crash-report");
        Directory.CreateDirectory(output);

        var reporter = Path.Combine(output, NativeCrashReport.ReporterFileName);
        File.WriteAllText(reporter, NativeCrashReport.ReporterSource, new UTF8Encoding(false));

        var exe = Path.Combine(output, Path.GetFileNameWithoutExtension(source) + ".exe");
        var build = NativeBuild.For(source).Build;
        var folder = Path.GetDirectoryName(Path.GetFullPath(source))!;

        // Each file named in full, so addr2line names each line's file in full.
        IReadOnlyList<string> sources = [.. (build?.Sources ?? ProgramLayout.NativeSources(source)).Select(file => Path.GetFullPath(file, folder)), reporter];

        var compile = Spec(gnu.Program, GnuArguments(source, exe, sources, build, cpp), folder, normalRun.Timeout);

        var run = new TargetSpec
        {
            ExecutablePath = exe,
            Arguments = normalRun.Arguments,
            WorkingDirectory = normalRun.WorkingDirectory,
            Timeout = normalRun.Timeout,
            ExtraEnvironment = normalRun.ExtraEnvironment,
            StandardInput = normalRun.StandardInput,
        };

        return new BuildAndRun(compile, run,
            $"Building it again with {gnu.Name} and a crash report of Axiom's, which says what stopped it - an exception, or abort() - and where, then running it again.");
    }

    /// <summary>
    /// The build of a program that says what stops it and where: with Axiom's crash report on Windows, and elsewhere with the
    /// compiler's AddressSanitizer, which has its own.
    /// </summary>
    public static BuildAndRun? PrepareSayingWhatStoppedIt(string source, TargetSpec normalRun) =>
        OperatingSystem.IsWindows() ? PrepareCrashReported(source, normalRun) : PrepareSanitized(source, normalRun);

    /// <summary>The gcc or g++ that would build a C or C++ program's crash report on Windows - null for any other program.</summary>
    public static Toolchain? CrashReportBuilder(string source)
    {
        var extension = Path.GetExtension(source).ToLowerInvariant();
        if (!OperatingSystem.IsWindows() || extension is not (".c" or ".cpp" or ".cc" or ".cxx" or ".c++")) return null;

        return Toolchains.FindGnu(cpp: extension != ".c") is { Name: "gcc" or "g++" } gnu ? gnu : null;
    }

    /// <summary>
    /// What "how it ran" says of building a C or C++ program: with what and how - as its build file builds it, with the
    /// flags that gives it and what it does that FixFinder did not, or, without one to follow, why not when that is known.
    /// </summary>
    private static string NativeExplanation(string compiler, string source, IReadOnlyList<string> sources, NativeBuild.Lookup lookup, bool cpp, WorkingFolder.Choice start)
    {
        if (lookup.Build is not { } build)
        {
            var writtenTo = NativeStandards.RememberedFor(source) is { Length: > 0 } found
                ? $" as {NativeStandards.Shown(found, compiler)}, the standard its code was found to be written to,"
                : "";

            return $"Building it{Along(sources)}{writtenTo} with {compiler}, then running the result{StartsFrom(start, source)}.{(lookup.Note is { } note ? " " + note : "")}";
        }

        var given = new List<string>();
        if (build.Standard is { } own) given.Add($"-std={own}");
        if (build.FlagsShown.Length > 0) given.Add(build.FlagsShown);

        var notFollowed = build.NotFollowed.Count > 0
            ? $" What its {build.BuildFileName} does that Axiom did not: {string.Join("; ", build.NotFollowed)}."
            : "";

        return $"Building it as its {build.BuildFileName} builds {build.Program}{(sources.Count > 1 ? "," : "")}{Along(sources)}" +
               $"{(given.Count > 0 ? ", given " + string.Join(" ", given) : "")}, using {compiler}, then running the result{StartsFrom(start, source)}.{notFollowed}";
    }

    private static string WriteMsvcBatch(IReadOnlyList<string> sources, string exe, string output, string vcvarsall, bool cpp, NativeBuild? build)
    {
        var flags = MsvcFlags(cpp, debugInfo: true, build?.Standard) + build?.MsvcCompileFlags;

        var batch = Path.Combine(output, "build.cmd");

        var text = string.Join("\r\n",
        [
            "@echo off",
            "rem Written by Axiom. cl.exe cannot run until vcvarsall has set up the environment.",
            $"call \"{vcvarsall}\" x64 >nul",
            "if errorlevel 1 (echo Axiom: could not set up the MSVC environment & exit /b 1)",
            $"cd /d \"{output.TrimEnd(Path.DirectorySeparatorChar)}\"",
            $"cl {flags} /Fe:\"{Path.GetFileName(exe)}\" {Quoted(sources)}{build?.MsvcLinkFlags}",
            "exit /b %errorlevel%",
            "",
        ]);

        File.WriteAllText(batch, text, new UTF8Encoding(false));

        return batch;
    }

    /// <summary>
    /// The standard the program is held to, then the warnings. Used both to build the program and to check every fix,
    /// so a fix that needs a later standard than the one its build file gives fails its check and is never offered.
    /// </summary>
    internal static string GnuWarnings(bool cpp, string? projectStandard = null) => LanguageStandards.Gnu(cpp, projectStandard) + (cpp
        ? "-Wall -Wextra -Wno-unused-parameter -Wmismatched-new-delete -Wdelete-non-virtual-dtor -Wcatch-value -Waddress "
        : "-Wall -Wextra -Wno-unused-parameter -Wno-missing-field-initializers -Waddress ");

    /// <summary>MSVC's flags, with the standard the program is held to where MSVC has a flag for it.</summary>
    internal static string MsvcFlags(bool cpp, bool debugInfo, string? projectStandard = null) =>
        (debugInfo ? "/nologo /Zi /W3" : "/nologo /W3") + (cpp ? " /EHsc" : "") + LanguageStandards.Msvc(cpp, projectStandard);

    internal const string JavaLint = "-Xlint:cast,divzero,empty,fallthrough,finally,overrides,rawtypes,static,unchecked,deprecation";

    public static BuildAndRun? PrepareSanitized(string source, TargetSpec normalRun)
    {
        var extension = Path.GetExtension(source).ToLowerInvariant();
        if (extension is not (".c" or ".cpp" or ".cc" or ".cxx" or ".c++")) return null;

        var cpp = extension != ".c";

        if (!OperatingSystem.IsWindows()) return SanitizedByGnu(source, cpp, normalRun);
        if (Toolchains.FindMsvc() is not { SetupScript: { } vcvarsall } msvc) return null;

        var output = Path.Combine(OutputDirectory(source), "asan");
        Directory.CreateDirectory(output);

        var exe = Path.Combine(output, Path.GetFileNameWithoutExtension(source) + ".exe");
        var build = NativeBuild.For(source).Build;
        var flags = MsvcFlags(cpp, debugInfo: true, build?.Standard) + build?.MsvcCompileFlags;
        var batch = Path.Combine(output, "build.cmd");

        var sources = Quoted(build?.Sources ?? ProgramLayout.NativeSources(source));

        if (cpp)
        {
            var reporter = Path.Combine(output, "fixfinder_terminate.cpp");
            File.WriteAllText(reporter, TerminateReporter, new UTF8Encoding(false));
            sources += $" \"{reporter}\"";
        }

        File.WriteAllText(batch, string.Join("\r\n",
        [
            "@echo off",
            "rem Written by Axiom: the same build with AddressSanitizer, to find where a silent crash happened.",
            $"call \"{vcvarsall}\" x64 >nul",
            "if errorlevel 1 (echo Axiom: could not set up the MSVC environment & exit /b 1)",
            $"cd /d \"{output}\"",
            "where clang_rt.asan_dynamic-x86_64.dll >nul 2>nul",
            "if errorlevel 1 goto without_sanitizer",
            "for /f \"delims=\" %%d in ('where clang_rt.asan_dynamic-x86_64.dll') do copy /y \"%%d\" . >nul",
            $"cl {flags} /fsanitize=address /Fe:\"{Path.GetFileName(exe)}\" {sources}{build?.MsvcLinkFlags}",
            "exit /b %errorlevel%",
            ":without_sanitizer",
            cpp
                ? $"rem No AddressSanitizer here: the terminate handler alone can still say what ended a C++ program.\r\ncl {flags} /Fe:\"{Path.GetFileName(exe)}\" {sources}{build?.MsvcLinkFlags}\r\nexit /b %errorlevel%"
                : "echo Axiom: the AddressSanitizer runtime was not found & exit /b 1",
            "",
        ]), new UTF8Encoding(false));

        var compile = new TargetSpec
        {
            ExecutablePath = "cmd.exe",
            Arguments = $"/c \"{batch}\"",
            WorkingDirectory = output,
            Timeout = normalRun.Timeout,
        };

        var run = new TargetSpec
        {
            ExecutablePath = exe,
            Arguments = normalRun.Arguments,
            WorkingDirectory = normalRun.WorkingDirectory,
            Timeout = normalRun.Timeout,
            ExtraEnvironment = normalRun.ExtraEnvironment,
            StandardInput = normalRun.StandardInput,
        };

        return new BuildAndRun(compile, run, cpp
            ? $"Rebuilding it with {msvc.Name}, AddressSanitizer and a handler that names an exception nothing caught, then running it again."
            : $"Rebuilding it with {msvc.Name} and AddressSanitizer, then running it again.") { UsedOnce = output };
    }

    /// <summary>
    /// The same build with gcc's or clang's own AddressSanitizer, outside Windows, where a program stopped by a signal says nothing of
    /// where it was. An abort is reported as well; memory never freed is not, as it is no crash.
    /// </summary>
    private static BuildAndRun? SanitizedByGnu(string source, bool cpp, TargetSpec normalRun)
    {
        if (Toolchains.FindGnu(cpp) is not { } gnu) return null;

        var output = Path.Combine(OutputDirectory(source), "asan");
        Directory.CreateDirectory(output);

        var build = NativeBuild.For(source).Build;
        var exe = Path.Combine(output, Path.GetFileNameWithoutExtension(source));
        var compile = Spec(gnu.Program, "-fsanitize=address -fno-omit-frame-pointer " + GnuArguments(source, exe, build?.Sources ?? ProgramLayout.NativeSources(source), build, cpp),
            Path.GetDirectoryName(source)!, normalRun.Timeout);

        var run = normalRun.WithEnvironment(new Dictionary<string, string>(normalRun.ExtraEnvironment) { ["ASAN_OPTIONS"] = "detect_leaks=0:handle_abort=1" });
        return new BuildAndRun(compile, new TargetSpec
        {
            ExecutablePath = exe,
            Arguments = run.Arguments,
            WorkingDirectory = run.WorkingDirectory,
            Timeout = run.Timeout,
            ExtraEnvironment = run.ExtraEnvironment,
            StandardInput = run.StandardInput,
        }, $"Rebuilding it with {gnu.Name} and AddressSanitizer, then running it again.");
    }

    internal const string TerminateReporter = """
        // Written by FixFinder: says what ended the program, in the words g++'s runtime uses, because MSVC's says nothing.
        #include <cstdio>
        #include <cstdlib>
        #include <cstring>
        #include <exception>
        #include <typeinfo>

        namespace
        {
            const char* FixFinderNamed(const char* name)
            {
                if (std::strncmp(name, "class ", 6) == 0) return name + 6;
                if (std::strncmp(name, "struct ", 7) == 0) return name + 7;
                return name;
            }

            [[noreturn]] void FixFinderReport()
            {
                if (std::exception_ptr current = std::current_exception())
                {
                    try
                    {
                        std::rethrow_exception(current);
                    }
                    catch (const std::exception& e)
                    {
                        std::fprintf(stderr, "terminate called after throwing an instance of '%s'\n  what():  %s\n", FixFinderNamed(typeid(e).name()), e.what());
                    }
                    catch (...)
                    {
                        std::fprintf(stderr, "terminate called after throwing an instance of 'unknown'\n");
                    }
                }
                else
                {
                    std::fprintf(stderr, "terminate called without an active exception\n");
                }

                std::fflush(stderr);
                std::_Exit(3);
            }

            struct FixFinderInstall
            {
                FixFinderInstall() { std::set_terminate(FixFinderReport); }
            } fixFinderInstall;
        }
        """;

    private static (BuildAndRun?, string?) Java(string source, string output, TimeSpan timeout)
    {
        // The JDK and the Java it compiles for are the ones the program's project, its own code or Settings ask for.
        var (setup, problem) = JavaSetup.For(source);
        if (setup is null) return (null, problem);

        var libraries = JavaLibraries.For(source);

        // A class of JUnit tests is run with JUnit, through a launcher of FixFinder's compiled beside it - but only when
        // everything JUnit needs is here; otherwise it is left to say it has no main, and why its tests could not be run.
        var framework = JavaTests.FrameworkOf(source);
        var runner = framework == JavaTests.Framework.None ? null : JavaTests.RunnerFor(framework, libraries.ClassPath, JavaLibraries.CurrentStores);
        var launcher = runner is { CannotRun: null } ? WriteTestLauncher(output, framework) : null;

        IReadOnlyList<string> classPath = [.. libraries.ClassPath, .. launcher is null ? [] : runner!.ExtraJars];
        var ownRoot = ProgramLayout.JavaSourceRoot(source);
        var otherRoots = libraries.OtherSourceRoots(source);

        // A program written as a module is compiled as its build compiles it: the modules it requires on the module path, and
        // its tests and FixFinder's launcher patched into it. Any other has its libraries on the class path, as ever.
        var module = JavaModules.For(ownRoot, otherRoots);
        var launcherRoot = launcher is null ? null : Path.GetDirectoryName(Path.GetDirectoryName(launcher));
        var sourceAndLibraries = string.Concat(JavaModules.SourceAndLibraries(ownRoot, otherRoots, classPath, launcherRoot is null ? [] : [launcherRoot])
            .Select(argument => argument.StartsWith('-') ? $" {argument}" : $" \"{argument}\""));

        var launcherSource = launcher is null ? "" : $" \"{launcher}\"";
        var processorPath = libraries.ProcessorPath.Count > 0 ? $" -processorpath \"{string.Join(Path.PathSeparator, libraries.ProcessorPath)}\"" : " -proc:none";
        var namedSources = string.Concat(libraries.SourcesToName(source).Select(file => $" \"{file}\""));

        var compile = Spec(
            setup.Jdk.Javac,
            ShortEnough($"-g {setup.CompilerArguments}{JavaLint} -d \"{output}\"{processorPath}{sourceAndLibraries} \"{source}\"{namedSources}{launcherSource}", output, "javac"),
            Path.GetDirectoryName(source)!,
            timeout);

        // JavaFX's modules go on the module path, as JavaFX's documentation runs a program: java before Java 27 will not start a
        // class that extends javafx.application.Application from JavaFX on the class path, and Java 27's starts one the JavaFX
        // way only when javafx.graphics is among the modules it started with.
        var javaFx = libraries.JavaFxModules;
        var modulePath = javaFx.Count > 0 ? $"--module-path \"{string.Join(Path.PathSeparator, javaFx)}\" --add-modules ALL-MODULE-PATH " : "";

        var start = WorkingFolder.For(source);
        var runPath = string.Join(Path.PathSeparator,
            [output, .. libraries.Resources.Select(folder => ProgramCopy.InCopyOf(source, folder)), .. classPath.Except(javaFx, StringComparer.OrdinalIgnoreCase)]);
        var entry = launcher is null ? MainClass(source) : $"{JavaTests.LauncherFullName} {MainClass(source)}";

        // A program's own assert statements are checked, as its writer means them to be - java checks none without -ea - and
        // so are those of the code tests call, as Maven and the IDEs run tests.
        var checksAsserts = launcher is not null || HasAssertStatements([source, .. libraries.SourcesToName(source)]);

        var run = Spec(
            setup.Jdk.Java,
            ShortEnough($"{setup.RunArguments}{(checksAsserts ? "-ea " : "")}{modulePath}-cp \"{runPath}\" {entry}", output, "java"),
            start.Folder,
            timeout);

        var with = libraries.Described is { } described ? $" and {described}" : "";
        var projects = libraries.ProjectsDescribed is { } used ? $", with {used}" : "";
        var asModule = module is null ? ""
            : libraries.ProjectModules.TryGetValue(module.Name, out var declaredBy) ? $", as part of the module {module.Name} the project {declaredBy} declares"
            : $", as the module {module.Name} its module-info.java declares";
        var then = launcher is not null ? $"running its tests with {(framework == JavaTests.Framework.JUnit4 ? "JUnit 4" : "JUnit 5")}"
            : javaFx.Count > 0 ? "running it with java, with JavaFX's modules on the module path"
            : checksAsserts ? "running it with java -ea, so its assert statements are checked"
            : "running it with java";

        return (new BuildAndRun(compile, run,
            $"Building it with the javac of {setup.JdkExplained}{with}{projects}{asModule}{(setup.HowCompiled is { } how ? $", {how}" : "")}, " +
            $"then {then}{StartsFrom(start, source)}.{(setup.CodeNeeds is { } needs ? " " + needs : "")}"), null);
    }

    /// <summary>
    /// Writes FixFinder's JUnit launcher into the build folder, in a folder of its own - its package's folder, inside the
    /// folder that is the launcher's source root - and says where.
    /// </summary>
    private static string WriteTestLauncher(string output, JavaTests.Framework framework)
    {
        var folder = Path.Combine(output, "fixfinder-tests", JavaTests.LauncherPackage);
        Directory.CreateDirectory(folder);

        var launcher = Path.Combine(folder, JavaTests.LauncherClass + ".java");
        File.WriteAllText(launcher, JavaTests.LauncherSource(framework), new UTF8Encoding(false));
        return launcher;
    }

    /// <summary>
    /// The arguments as they are, or - when a project's libraries make them longer than Windows lets a command line be -
    /// an @file holding them, which javac and java both read.
    /// </summary>
    internal static string ShortEnough(string arguments, string output, string tool)
    {
        if (arguments.Length < 24_000) return arguments;

        var file = Path.Combine(output, $"{tool}-arguments.txt");
        File.WriteAllText(file, arguments.Replace("\\", "\\\\", StringComparison.Ordinal), new UTF8Encoding(false));
        return $"\"@{file}\"";
    }

    /// <summary>Which folder the program starts from, said only when it is not simply the one the file is in.</summary>
    internal static string StartsFrom(WorkingFolder.Choice start, string source)
    {
        if (string.Equals(start.Folder, Path.GetDirectoryName(Path.GetFullPath(source)), StringComparison.OrdinalIgnoreCase)) return "";

        var folder = Path.GetFileName(start.Folder);
        if (start.FileFound is { } file) return $" from {folder}, where {file} is";
        if (start.BuildFileName is { } buildFile) return $" from {folder}, where its {buildFile} is";

        return start.IsProjectFolder ? $" from {folder}, the folder that holds src, as an IDE runs it" : $" from {folder}";
    }

    /// <summary>Whether any of a program's Java files has an assert statement - assert total >= 0; - outside its comments and text.</summary>
    private static bool HasAssertStatements(IEnumerable<string> sources) => sources.Any(file =>
    {
        try
        {
            return LocalFixes.CodeText.MaskAll(File.ReadAllLines(file), LocalFixes.Syntax.CLike).Any(line => AssertStatement().IsMatch(line));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    });

    [GeneratedRegex(@"(?:^|[;{}])\s*assert\b")]
    private static partial Regex AssertStatement();

    private static string MainClass(string source)
    {
        var name = Path.GetFileNameWithoutExtension(source);

        try
        {
            var match = JavaPackagePattern().Match(File.ReadAllText(source));
            if (match.Success) return $"{match.Groups[1].Value}.{name}";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }

        return name;
    }

    private static string Quoted(IEnumerable<string> paths) => string.Join(" ", paths.Select(p => $"\"{p}\""));

    internal static string Along(IReadOnlyList<string> sources) => sources.Count switch
    {
        1 => "",
        2 => $" together with {Path.GetFileName(sources[1])}",
        _ => $" together with {string.Join(", ", sources.Skip(1).SkipLast(1).Select(Path.GetFileName))} and {Path.GetFileName(sources[^1])}",
    };

    private static TargetSpec Spec(string program, string arguments, string workingDirectory, TimeSpan timeout) =>
        new()
        {
            ExecutablePath = program,
            Arguments = arguments,
            WorkingDirectory = workingDirectory,
            Timeout = timeout,
        };

    private static TargetSpec Run(string exe, string workingDirectory, TimeSpan timeout) =>
        new()
        {
            ExecutablePath = exe,
            WorkingDirectory = workingDirectory,
            Timeout = timeout,
        };

    public static string OutputDirectory(string source)
    {
        var hash = Convert.ToHexString(
            SHA256.HashData(Encoding.UTF8.GetBytes(Path.GetFullPath(source).ToLowerInvariant())))[..8];

        var directory = Path.Combine(BuildRoot, $"{Path.GetFileNameWithoutExtension(source)}-{hash}");
        Directory.CreateDirectory(directory);
        Engine.KeptOnDisk.UsedNow(directory);

        return directory;
    }
}
