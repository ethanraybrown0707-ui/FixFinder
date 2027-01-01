using System.Text;
using FixFinder.Core.Execution.Libraries;

namespace FixFinder.Core.Execution;

/// <summary>
/// Builds a Kotlin program with the Kotlin compiler and runs what it built with java. The classes go into Axiom's own build folder, so
/// nothing is written into the program's.
/// </summary>
public static class KotlinBuild
{
    /// <summary>
    /// What java is given to start the compiler: its first, quicker way of making code - a build of a small program is over before the
    /// slower one pays - and its messages in UTF-8, as they repeat lines of the program.
    /// </summary>
    private const string CompilersJava = "-XX:TieredStopAtLevel=1 -Dfile.encoding=UTF-8 -Dstdout.encoding=UTF-8 -Dstderr.encoding=UTF-8";

    /// <summary>What java is given to run a program: from Java 19, to print in UTF-8 what an older Windows code page would lose.</summary>
    private const string PrintsInUtf8 = "-Dstdout.encoding=UTF-8 -Dstderr.encoding=UTF-8";

    /// <summary>What a Kotlin program is built with: the compiler, and the JDK whose java runs both it and the program.</summary>
    public sealed record Setup(KotlinToolchains.Kotlinc Kotlin, Jdk Jdk)
    {
        public string Described => $"{Kotlin.Description}, using Java {Jdk.VersionText}";
    }

    /// <summary>The compiler and the Java to build a program with, or which of them is not on this computer.</summary>
    public static (Setup? Setup, string? Problem) For(string source)
    {
        var name = Path.GetFileName(source);
        if (KotlinToolchains.Usual is not { } kotlin)
        {
            return (null,
                $"{name} is Kotlin, which has to be compiled before it can run, and no Kotlin compiler was found.\n\n" +
                "Install IntelliJ IDEA, which brings one, or the compiler by itself: unpack kotlin-compiler from github.com/JetBrains/kotlin/releases " +
                "and put its bin folder on PATH.\n\n" +
                "Axiom looks in KOTLIN_HOME, on PATH, and in IntelliJ IDEA and Android Studio.");
        }

        return (Jdks.Default ?? Jdks.Installed.FirstOrDefault()) is { } jdk
            ? (new Setup(kotlin, jdk), null)
            : (null, $"{name} is Kotlin, whose compiler is a Java program and which runs on Java, and no JDK was found.\n\nInstall one - for example:\n  winget install Microsoft.OpenJDK.25");
    }

    /// <summary>The libraries the program's own Gradle or Maven project names, where they are on this computer.</summary>
    private static JavaLibraries LibrariesOf(KotlinProgram.Layout layout) => layout.Project is { } project ? JavaLibraries.ForFolder(project) : JavaLibraries.None;

    /// <summary>What starts the compiler on a program's files.</summary>
    /// <param name="javaFolder">The project's own Java files, which Kotlin reads to know what they hold, and does not build.</param>
    public static TargetSpec Compile(Setup setup, IReadOnlyList<string> files, string? javaFolder, IReadOnlyList<string> libraries, string output, string folder, TimeSpan timeout)
    {
        var classPath = libraries.Count == 0 ? "" : $"-cp \"{string.Join(Path.PathSeparator, libraries)}\" ";
        var extra = setup.Kotlin.SaysMore ? "-Wextra " : "";
        var beside = javaFolder is null ? "" : $"-Xjava-source-roots=\"{javaFolder}\" ";
        var asked = $"{extra}{beside}-no-reflect -jdk-home \"{setup.Jdk.Home}\" {classPath}-d \"{output}\" {string.Join(" ", files.Select(file => $"\"{file}\""))}";
        return new TargetSpec
        {
            ExecutablePath = setup.Jdk.Java,
            Arguments = $"{CompilersJava} -cp \"{setup.Kotlin.Compiler}\" org.jetbrains.kotlin.cli.jvm.K2JVMCompiler {CompiledLanguages.ShortEnough(asked, output, "kotlinc")}",
            WorkingDirectory = folder,
            Timeout = timeout,
        };
    }

    /// <summary>What checks a program with one of its files changed, building it into a folder of its own.</summary>
    public static TargetSpec? Check(string original, string copy, string folder, TimeSpan timeout)
    {
        if (For(original).Setup is not { } setup) return null;

        var whole = Path.GetFullPath(original);
        var layout = KotlinProgram.Of(whole);
        var files = layout.Files.Select(file => file.Equals(whole, StringComparison.OrdinalIgnoreCase) ? copy : file).ToList();
        return Compile(setup, files, layout.JavaFolder, LibrariesOf(layout).ClassPath, Path.Combine(folder, "classes"), folder, timeout);
    }

    /// <summary>
    /// A build in two steps, for a project with Java files as well: Kotlin's compiler, and then javac, whose files can use what
    /// Kotlin's built. Kotlin's own build tools take them in that order too.
    /// </summary>
    private static TargetSpec ThenJava(TargetSpec kotlin, Setup setup, string javaFolder, IReadOnlyList<string> libraries, string classes, string output)
    {
        static string AsABatchFileHasIt(string command) => command.Replace("%", "%%", StringComparison.Ordinal);

        Directory.CreateDirectory(classes);
        var files = string.Join(" ", KotlinProgram.JavaFilesUnder(javaFolder).Select(file => $"\"{file}\""));
        var classPath = string.Join(Path.PathSeparator, [classes, .. libraries, .. setup.Kotlin.Library]);
        var java = CompiledLanguages.ShortEnough($"-g -encoding UTF-8 -J-Dstderr.encoding=UTF-8 -d \"{classes}\" -cp \"{classPath}\" {files}", output, "javac");
        var batch = Path.Combine(output, "fixfinder_build.cmd");
        File.WriteAllText(batch, string.Join("\r\n",
        [
            "@echo off",
            "rem Written by Axiom: a project's Kotlin files, and then its Java ones.",
            "chcp 65001 >nul",
            AsABatchFileHasIt($"\"{kotlin.ExecutablePath}\" {kotlin.Arguments}"),
            "if errorlevel 1 exit /b %errorlevel%",
            AsABatchFileHasIt($"\"{setup.Jdk.Javac}\" {java}"),
            "exit /b %errorlevel%",
            "",
        ]), new UTF8Encoding(false));

        return new TargetSpec { ExecutablePath = "cmd.exe", Arguments = $"/c \"{batch}\"", WorkingDirectory = kotlin.WorkingDirectory, Timeout = kotlin.Timeout };
    }

    public static (BuildAndRun? Plan, string? Problem) Prepare(string source, string output, TimeSpan timeout)
    {
        var (setup, problem) = For(source);
        if (setup is null) return (null, problem);

        var layout = KotlinProgram.Of(source);
        var libraries = LibrariesOf(layout);
        var start = WorkingFolder.For(source);
        var classes = Path.Combine(output, "classes");
        IReadOnlyList<string> runsWith =
            [classes, .. libraries.Resources.Select(folder => ProgramCopy.InCopyOf(source, folder)), .. libraries.ClassPath, .. setup.Kotlin.Library];

        var run = new TargetSpec
        {
            ExecutablePath = setup.Jdk.Java,
            Arguments = CompiledLanguages.ShortEnough($"{PrintsInUtf8} -cp \"{string.Join(Path.PathSeparator, runsWith)}\" {layout.MainClass}", output, "java"),
            WorkingDirectory = start.Folder,
            Timeout = timeout,
        };

        var with = (libraries.Described is { } described ? $" and {described}" : "") + (layout.JavaFolder is null ? "" : ", and the project's Java files with javac");
        var compile = Compile(setup, layout.Files, layout.JavaFolder, libraries.ClassPath, classes, Path.GetDirectoryName(Path.GetFullPath(source))!, timeout);
        if (layout.JavaFolder is { } java) compile = ThenJava(compile, setup, java, libraries.ClassPath, classes, output);

        return (new BuildAndRun(compile, run,
            $"Building it{CompiledLanguages.Along(layout.Files)} with {setup.Described}{with}, then running its main with java{CompiledLanguages.StartsFrom(start, source)}."), null);
    }
}
