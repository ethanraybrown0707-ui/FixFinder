using System.Text;
using System.Text.Json;

namespace FixFinder.Core.Execution;

/// <summary>
/// Builds a Swift program with swiftc and runs what it built. Everything swiftc writes goes into Axiom's own build folder, so nothing is
/// written into the program's. It is built as swift build builds a debug build: no optimising, with the checks that stop a program when a
/// whole number overflows or an index is out of range.
/// </summary>
/// <remarks>
/// swiftc is asked to save what it says as well as print it, as the changes it suggests are only whole there: <see cref="SavedBy"/>.
/// </remarks>
public static class SwiftBuild
{
    /// <summary>The program swiftc builds, in the build folder.</summary>
    public const string Program = "program.exe";

    private const string SavedSuffix = ".dia", MapSuffix = ".map.json", SavingOption = "-output-file-map \"";

    /// <summary>What swiftc does: build a program that runs, or only check that the program would be built.</summary>
    private enum Purpose
    {
        Run,
        Check,
    }

    public static (BuildAndRun? Plan, string? Problem) Prepare(string source, string output, TimeSpan timeout)
    {
        if (SwiftToolchains.Usual is not { } swiftc)
        {
            return (null,
                $"{Path.GetFileName(source)} is Swift, which has to be compiled before it can run, and no Swift compiler was found - not on PATH, " +
                "nor where swift.org's installer puts it.\n\nInstall Swift from swift.org/install - on Windows:\n  winget install Swift.Toolchain");
        }

        var layout = SwiftProgram.Of(source);
        Directory.CreateDirectory(output);
        File.WriteAllLines(Path.Combine(output, SwiftCrashPlace.FilesBuilt), layout.Files.Concat(layout.Modules.SelectMany(module => module.Files)));

        var run = new TargetSpec
        {
            ExecutablePath = Path.Combine(output, Program),
            WorkingDirectory = layout.Folder,
            Timeout = timeout,
            ExtraEnvironment = swiftc.Environment,
        };

        return (new BuildAndRun(Compile(swiftc, layout, layout.Files, output, Purpose.Run, timeout), run, Explained(swiftc, layout)), null);
    }

    /// <summary>What checks a program with one of its files changed, in a folder of its own. It keeps the file's name, as a program of several files starts in main.swift.</summary>
    public static TargetSpec? Check(string original, string copy, string folder, TimeSpan timeout)
    {
        if (SwiftToolchains.Usual is not { } swiftc) return null;

        var whole = Path.GetFullPath(original);
        var layout = SwiftProgram.Of(whole);
        var files = layout.Files.Select(file => SwiftProgram.IsSame(file, whole) ? copy : file).ToList();
        var modules = layout.Modules.Select(module => module with { Files = [.. module.Files.Select(file => SwiftProgram.IsSame(file, whole) ? copy : file)] });

        return Compile(swiftc, layout with { Modules = [.. modules] }, files, folder, Purpose.Check, timeout);
    }

    /// <summary>The files in which the build a spec describes saves what swiftc said: one for each module, and one for the program.</summary>
    public static IReadOnlyList<string> SavedBy(TargetSpec build)
    {
        var at = build.Arguments.IndexOf(SavingOption, StringComparison.Ordinal);
        var folder = at >= 0 ? Path.GetDirectoryName(build.Arguments[(at + SavingOption.Length)..].Split('"')[0])
            : build.Arguments.Contains(BatchFile, StringComparison.Ordinal) ? Path.GetDirectoryName(build.Arguments[(build.Arguments.IndexOf('"') + 1)..].TrimEnd('"'))
            : null;

        try
        {
            return folder is not null && Directory.Exists(folder) ? [.. Directory.EnumerateFiles(folder, "*" + SavedSuffix)] : [];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    private const string BatchFile = "fixfinder_build.cmd";

    private static TargetSpec Compile(SwiftToolchains.Swiftc swiftc, SwiftProgram.Layout layout, IReadOnlyList<string> files, string output, Purpose purpose, TimeSpan timeout)
    {
        var mode = layout.LanguageMode is { } version ? $"-swift-version {version} " : "";
        string Common(string module) => $"-g -Onone -wmo {mode}-module-name {module} -diagnostic-style llvm -serialize-diagnostics {SavingOption}{Saving(output, module)}\" -I \"{output}\"";
        string Named(IEnumerable<string> sources) => string.Join(" ", sources.Select(file => $"\"{Path.GetRelativePath(layout.Folder, file)}\""));
        string Built(string module) => Path.Combine(output, module + ".code.o");

        var steps = layout.Modules.Where(module => module.Files.Count > 0).Select(module =>
            $"{Common(module.Name)} -parse-as-library -static -emit-module -emit-module-path \"{Path.Combine(output, module.Name + ".swiftmodule")}\" " +
            $"-emit-object -o \"{Built(module.Name)}\" {Named(module.Files)}").ToList();

        var alone = layout.StartsAtATypeAlone ? " -parse-as-library" : "";
        var objects = string.Concat(layout.Modules.Where(module => module.Files.Count > 0).Select(module => $" \"{Built(module.Name)}\""));
        steps.Add(purpose == Purpose.Check
            ? $"{Common(layout.Name)}{alone} -emit-sil -o \"{Path.Combine(output, "checked.sil")}\" {Named(files)}"
            : $"{Common(layout.Name)}{alone} -o \"{Path.Combine(output, Program)}\" {Named(files)}{objects}");

        var (program, arguments) = steps.Count == 1
            ? (swiftc.Program, CompiledLanguages.ShortEnough(steps[0], output, "swiftc"))
            : ("cmd.exe", $"/c \"{Batch(swiftc, steps, output)}\"");

        return new TargetSpec { ExecutablePath = program, Arguments = arguments, WorkingDirectory = layout.Folder, Timeout = timeout, ExtraEnvironment = swiftc.Environment };
    }

    /// <summary>A build of several modules, one after the other, which stops at the first that does not build.</summary>
    private static string Batch(SwiftToolchains.Swiftc swiftc, IReadOnlyList<string> steps, string output)
    {
        var batch = Path.Combine(output, BatchFile);
        var lines = steps.SelectMany((step, index) => new[]
        {
            $"\"{swiftc.Program}\" {CompiledLanguages.ShortEnough(step, output, $"swiftc-{index}")}".Replace("%", "%%", StringComparison.Ordinal),
            "if errorlevel 1 exit /b %errorlevel%",
        });

        File.WriteAllText(batch, string.Join("\r\n", ["@echo off", "rem Written by Axiom: the package's own modules, and then the program.", "chcp 65001 >nul", .. lines, "exit /b 0", ""]),
            new UTF8Encoding(false));
        return batch;
    }

    /// <summary>The file that tells swiftc where to save what it says of a module. What an earlier build saved there is removed.</summary>
    private static string Saving(string output, string module)
    {
        Directory.CreateDirectory(output);
        var saved = Path.Combine(output, module + SavedSuffix);
        try
        {
            File.Delete(saved);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }

        var map = Path.Combine(output, module + MapSuffix);
        File.WriteAllText(map, JsonSerializer.Serialize(new Dictionary<string, object> { [""] = new Dictionary<string, string> { ["diagnostics"] = saved } }), new UTF8Encoding(false));
        return map;
    }

    private static string Explained(SwiftToolchains.Swiftc swiftc, SwiftProgram.Layout layout)
    {
        var mode = layout.LanguageMode is { } version ? $", in Swift {version}'s mode as its Package.swift asks" : "";
        var modules = layout.Modules.Count == 0 ? "" : $", and the package's own {string.Join(", ", layout.Modules.Select(module => module.Name))}";
        var outside = layout.Outside.Count == 0 ? ""
            : $" Axiom builds it with swiftc and never runs swift build, which would download the packages its Package.swift names, so what it takes from them - " +
              $"{string.Join(", ", layout.Outside)} - is not built with it, and code that imports that does not build here.";

        return $"Building it{CompiledLanguages.Along(layout.Files)} with {swiftc.Description}{mode}{modules}, then running it.{outside}";
    }
}
