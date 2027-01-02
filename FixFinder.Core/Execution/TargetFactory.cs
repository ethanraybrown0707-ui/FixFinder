namespace FixFinder.Core.Execution;

/// <summary>A target worked out from a file, or the reason one could not be.</summary>
public sealed record LaunchPlan(TargetSpec? Spec, string? Problem, string Explanation)
{
    public string? ChosenFile { get; init; }

    public TargetSpec? Compile { get; init; }

    public string? SourceFolder { get; init; }

    /// <summary>
    /// The file as the person picked it, where that is not <see cref="ChosenFile"/>: a Jupyter notebook, whose code is
    /// checked as the script FixFinder writes it out to.
    /// </summary>
    public string? PickedFile { get; init; }

    /// <summary>The file to name to the person: the one they picked, rather than a script made from it.</summary>
    public string? ShownFile => PickedFile ?? ChosenFile;

    public bool NeedsCompiling => Compile is not null;

    /// <summary>Whether the file is only read - a web page or a stylesheet - and never built, run or opened in a browser.</summary>
    public bool OnlyRead { get; init; }

    /// <summary>
    /// For a plan that only reads a program which cannot be run here, why not: the problem a check that runs it is refused
    /// with - its compiler or its interpreter was not found, as a rule, or the Node.js that would run its TypeScript does not
    /// strip types. Null for any other plan.
    /// </summary>
    public string? NotRunBecause { get; init; }

    /// <summary>
    /// For a program that cannot be run here - its compiler or its interpreter was not found, none here builds it, or the
    /// Node.js that would run its TypeScript does not strip types - the plan that reads its code as it was saved, for a check
    /// of the code alone, which builds and runs nothing; null otherwise. This plan itself stays failed, so a check that builds
    /// and runs the program is refused as before.
    /// </summary>
    public LaunchPlan? ReadWithoutRunning { get; init; }

    /// <summary>The plan a check of the code alone reads the program by: this one, or the one that reads a program that cannot be run here.</summary>
    public LaunchPlan ForReadingTheCode => !Ok && ReadWithoutRunning is { } readWithoutRunning ? readWithoutRunning : this;

    /// <summary>
    /// Whether the plan reads the file as it was saved and runs nothing - a web page, or a program that cannot be run here -
    /// so that its <see cref="Spec"/> names the file itself, not a program that runs it.
    /// </summary>
    public bool ReadsWithoutRunning => OnlyRead || NotRunBecause is not null;

    public bool Ok => Spec is not null;

    public static LaunchPlan Failed(string problem) => new(null, problem, "");
}

/// <summary>Turns a file somebody picked into something that can actually be launched.</summary>
public static class TargetFactory
{
    public static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(60);

    /// <summary>What the build done before a Go or C# program runs is given.</summary>
    /// <remarks>
    /// <c>go run</c> compiles the standard library before it compiles the program, which takes minutes on a machine that
    /// has never built Go and seconds on one that has, and <c>dotnet run</c> builds the program first too. Inside the run's
    /// time, a cold build does not merely make the run slow: the program is killed before it reaches the line that crashes,
    /// so FixFinder would say it never finished of a program that fails at once - the wrong answer rather than a slow one.
    /// So the build is done first, on its own, and given this; waiting longer is only ever paid by a build that has not
    /// finished yet, so it costs nothing where the cache is warm. The run is then given the usual time.
    /// </remarks>
    public static readonly TimeSpan FirstRunTimeout = TimeSpan.FromMinutes(6);

    /// <summary>The times a person can give a run, in Settings: from a quick exercise's to a slow simulation's.</summary>
    public static readonly TimeSpan[] RunTimeLimitChoices =
        [TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(30), DefaultTimeout, TimeSpan.FromMinutes(2), TimeSpan.FromMinutes(5), TimeSpan.FromMinutes(10)];

    /// <summary>The shortest and longest time a run can be given: long enough to start anything, short of leaving it all day.</summary>
    public static readonly TimeSpan ShortestRunTimeLimit = TimeSpan.FromSeconds(1);

    public static readonly TimeSpan LongestRunTimeLimit = TimeSpan.FromHours(1);

    /// <summary>Whether a time can be given to a run: from a second to an hour.</summary>
    public static bool IsRunTimeLimit(TimeSpan limit) => limit >= ShortestRunTimeLimit && limit <= LongestRunTimeLimit;

    private static TimeSpan _runTimeLimit = DefaultTimeout;

    /// <summary>
    /// How long a run is given when the caller has not said - the program's own run, and every run of a copy a change is
    /// tried in - as chosen in Settings or on the command line. A time outside a second to an hour counts as the default:
    /// the value can come from a preferences file anybody can edit.
    /// </summary>
    public static TimeSpan RunTimeLimit
    {
        get => _runTimeLimit;
        set => _runTimeLimit = IsRunTimeLimit(value) ? value : DefaultTimeout;
    }

    private sealed record Runner(
        string? Interpreter, string ArgumentPrefix = "", params string[] Alternatives);

    private static readonly Dictionary<string, Runner> ByExtension = new(StringComparer.OrdinalIgnoreCase)
    {
        [".exe"] = new(null),
        [".com"] = new(null),
        [".bat"] = new(null),
        [".cmd"] = new(null),

        [".dll"] = new("dotnet"),

        [".py"] = OperatingSystem.IsWindows() ? new("python", "", "py", "python3") : new("python3", "", "python"),
        [".pyw"] = OperatingSystem.IsWindows() ? new("pythonw", "", "python", "py") : new("python3", "", "python"),

        [".cs"] = new("dotnet", "run"),
        [".csproj"] = new("dotnet", "run --project"),
        [".fsproj"] = new("dotnet", "run --project"),
        [".sln"] = new("dotnet", "run --project"),

        [".js"] = new("node"),
        [".mjs"] = new("node"),
        [".cjs"] = new("node"),
        // TypeScript is run by Node.js itself, which strips its types - not by npx tsx, which installs tsx when it is not there,
        // without asking when no one is at a terminal, and a check never downloads.
        [".ts"] = new("node"),
        [".mts"] = new("node"),
        [".cts"] = new("node"),

        [".jar"] = new("java", "-jar"),
        [".rb"] = new("ruby"),
        [".pl"] = new("perl"),
        [".php"] = new("php"),
        [".lua"] = new("lua"),
        [".sh"] = new("bash"),
        [".bash"] = new("bash"),
        [".ps1"] = new("powershell", "-NoProfile -ExecutionPolicy Bypass -File"),
        [".go"] = new("go", "run"),

        // dart <file>, not dart run <file>: dart run resolves a package's dependencies first, fetching them when it has to, and
        // a check never downloads - restoring the project's libraries, when the person lets it, is what runs dart pub get. Run as
        // dart <file>, a program whose packages were never fetched says so, and fails.
        [".dart"] = new("dart"),
        [".exs"] = new("elixir"),
        [".ex"] = new("elixir"),
        [".fsx"] = new("dotnet", FSharpScript.RunArguments),
    };

    public static string FileDialogFilter
    {
        get
        {
            var all = ByExtension.Keys
                .Concat([".c", ".cpp", ".cc", ".cxx", ".java", ".ipynb", ".kt", ".swift", ".scala", ".sc", ".ml", ".rs", ".f90", ".f95", ".f03", ".f08", ".erl", ".html", ".htm", ".css", ".scss", ".jsx", ".tsx", ".vue", ".sql"])
                .OrderBy(e => e, StringComparer.Ordinal);

            var extensions = string.Join(";", all.Select(e => "*" + e));
            return $"Programs and scripts ({extensions})|{extensions}|All files (*.*)|*.*";
        }
    }

    public static LaunchPlan FromFile(string path, TimeSpan? timeout = null)
    {
        if (string.IsNullOrWhiteSpace(path)) return LaunchPlan.Failed("No file was chosen.");

        string full;
        try { full = Path.GetFullPath(path.Trim().Trim('"')); }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return LaunchPlan.Failed($"That is not a usable file path:\n\n{path}");
        }

        if (!File.Exists(full)) return LaunchPlan.Failed($"There is no file at:\n\n{full}");

        var workingDirectory = Path.GetDirectoryName(full)!;
        var extension = Path.GetExtension(full);

        // A web page or a stylesheet is read as it was saved: nothing runs it, and it is never opened in a browser. A Sass
        // stylesheet is read as it was saved too, and never compiled; and so is a JSX file, never built or run.
        if (Web.WebSources.IsWeb(full) || Web.SassModules.IsScss(full) || Analysis.Frontends.JsxReader.HoldsJsx(full) || Web.VueFile.IsVue(full))
        {
            var readAs = Web.WebSources.IsHtml(full) ? "a web page is read, never run or opened in a browser"
                : Web.VueFile.IsVue(full) ? "a Vue component is read, never compiled or run - Vue's compiler turns it into JavaScript before anything can draw it"
                : Web.SassModules.IsScss(full) ? "a Sass stylesheet is read, never compiled or opened in a browser"
                : Analysis.Frontends.JsxReader.IsJsx(full) ? "a JSX file is read, never built or run - a build tool turns its JSX into JavaScript before anything can run it"
                : Analysis.Frontends.JsxReader.HoldsJsx(full) ? "JavaScript with JSX written in it, as Create React App writes a component, is read, never built or run - a build tool turns its JSX into JavaScript before anything can run it"
                : "a stylesheet is read, never run or opened in a browser";
            return new LaunchPlan(
                Build(full, "", workingDirectory, launchViaDotnet: false, timeout),
                null,
                $"Reading {Path.GetFileName(full)} as it was saved - {readAs}.")
            { ChosenFile = full, SourceFolder = workingDirectory, OnlyRead = true };
        }

        if (Sql.SqlProgram.IsSql(full)) return SqlScript(full, workingDirectory, timeout);

        if (extension.Equals(".ipynb", StringComparison.OrdinalIgnoreCase)) return Notebook(full, timeout);

        // A notebook's code - the script FixFinder wrote it to, or a copy of that with a change in it - runs as the notebook does.
        if (NotebookScript.IsCodeOfANotebook(full)) return NotebookCode(full, timeout);

        if (CompiledLanguages.Handles(extension))
        {
            var (built, problem) = CompiledLanguages.Prepare(full, timeout ?? RunTimeLimit);

            if (built is null) return CannotRunHere(full, problem!, workingDirectory, timeout);

            return new LaunchPlan(built.Runnable, null, built.Explanation)
            {
                ChosenFile = full,
                Compile = built.Compile,
                SourceFolder = workingDirectory,
            };
        }

        // An Elixir script that installs its packages with Mix.install fetches them as it runs - and Mix can ask to install Hex
        // first, reading the answer from what is typed in - and a check never downloads.
        if (extension.ToLowerInvariant() is ".exs" or ".ex" && InstallsElixirPackages(full))
        {
            return LaunchPlan.Failed(
                $"{Path.GetFileName(full)} installs packages with Mix.install as it runs, which downloads them, and a check never " +
                "downloads anything - so it is not run here.");
        }

        // An F# script that brings in a NuGet package with #r "nuget: ..." has F# Interactive download it as the script starts,
        // and a check never downloads.
        if (extension.Equals(".fsx", StringComparison.OrdinalIgnoreCase) && FSharpScript.FetchesPackages(full))
        {
            return LaunchPlan.Failed(
                $"{Path.GetFileName(full)} brings in a NuGet package with #r \"nuget: ...\", which F# Interactive downloads as the script " +
                "starts, and a check never downloads anything - so it is not run here.");
        }

        // A script for zsh or fish is not a Bash script, though it ends in .sh: read as one, what is right in it would be called wrong.
        if (BashPrograms.IsBash(full) && BashPrograms.WrittenForAnotherShell(full) is { } shell)
        {
            return LaunchPlan.Failed(
                $"The first line of {Path.GetFileName(full)} asks for {shell}, a shell with rules of its own, and Axiom checks scripts for Bash and sh - " +
                "so it is not checked.");
        }

        if (!ByExtension.TryGetValue(extension, out var runner))
        {
            return new LaunchPlan(
                Build(full, "", workingDirectory, launchViaDotnet: false, timeout),
                null,
                $"Running {Path.GetFileName(full)} directly - its extension is not one Axiom recognises.")
            { ChosenFile = full };
        }

        if (runner.Interpreter is null)
        {
            return new LaunchPlan(
                Build(full, "", workingDirectory, launchViaDotnet: false, timeout),
                null,
                $"Running {Path.GetFileName(full)} directly.")
            { ChosenFile = full };
        }

        // A Python project with an environment of its own runs in it, with what is installed there, as its IDE runs it - and
        // so does a copy of the project made to try a change in, which leaves the environment behind.
        var isPython = extension.ToLowerInvariant() is ".py" or ".pyw";
        var windowed = extension.Equals(".pyw", StringComparison.OrdinalIgnoreCase);
        var environment = isPython ? PythonEnvironment.For(ProgramCopy.OriginalOf(full), windowed) : null;

        // The Python is the one the project's environment, the project's declared Python and the code's own needs ask for;
        // the Go, the one the module's go.mod and the code's own needs ask for; the Node.js, the one the project's files and
        // the code's own needs ask for.
        var python = isPython ? PythonSetup.For(full, environment, windowed) : null;
        var go = extension.Equals(".go", StringComparison.OrdinalIgnoreCase) ? GoSetup.For(full) : null;
        var node = extension.ToLowerInvariant() is ".js" or ".mjs" or ".cjs" || TypeScriptCheck.IsTypeScript(full) ? NodeSetup.For(full) : null;

        var found = python?.Interpreter ?? go?.Go ?? node?.Node ?? environment?.Interpreter ?? Resolve(runner);

        // dotnet chooses the .NET SDK itself; which one, and the C# it builds the program as, are said.
        var csharp = extension.ToLowerInvariant() is ".cs" or ".csproj" ? CSharpSetup.For(full) : null;

        if (found is null)
        {
            var names = string.Join(" or ", new[] { runner.Interpreter }.Concat(runner.Alternatives).Distinct());

            if (runner.Interpreter == "powershell" && !OperatingSystem.IsWindows())
            {
                return CannotRunHere(full,
                    $"{Path.GetFileName(full)} is a PowerShell script, which Axiom runs with Windows PowerShell 5.1, and only Windows has that. " +
                    "What PowerShell 7 says of a mistake is worded differently, and Axiom does not read it yet.",
                    workingDirectory, timeout);
            }

            return CannotRunHere(full,
                $"{Path.GetFileName(full)} needs {names} to run it, and that is not installed - " +
                $"or at least not on this account's PATH.\n\n" +
                $"Install it, or pick a program that runs on its own{(OperatingSystem.IsWindows() ? " such as an .exe" : "")}.",
                workingDirectory, timeout);
        }

        // A Node.js that does not strip types does not run TypeScript, and a check never downloads tsx to run it; a check of the
        // code alone runs nothing, so it reads the program all the same.
        if (TypeScriptCheck.IsTypeScript(full) && !TypeScriptCheck.NodeRunsTypeScript(found))
        {
            return CannotRunHere(full,
                $"{Path.GetFileName(full)} is TypeScript, which Axiom runs with Node.js itself, and the Node.js that would run it - " +
                $"{found} - does not run TypeScript: its process.features.typescript says it cannot strip types. Axiom never " +
                "downloads a package such as tsx to run it.\n\nA newer Node.js runs TypeScript itself.",
                workingDirectory, timeout);
        }

        var viaDotnet =
            string.Equals(Path.GetFileNameWithoutExtension(found), "dotnet", StringComparison.OrdinalIgnoreCase) &&
            runner.ArgumentPrefix.Length == 0;

        var arguments = runner.ArgumentPrefix.Length > 0
            ? $"{runner.ArgumentPrefix} \"{full}\""
            : $"\"{full}\"";

        var together = "";
        var testsRunBy = (string?)null;

        switch (extension.ToLowerInvariant())
        {
            case ".py" when PythonTests.FrameworkOf(full) == PythonTests.Framework.Unittest:
            {
                // Its tests are run with unittest, one by one, from where running the file - or its package - would start.
                var package = ProgramLayout.PythonModule(full);
                var testModule = package?.Module ?? Path.GetFileNameWithoutExtension(full);
                workingDirectory = package?.Folder ?? workingDirectory;
                arguments = $"-X utf8 \"{PythonTests.WriteLauncher()}\" {testModule} \"{workingDirectory}\" \"{full}\"";
                testsRunBy = "unittest";
                break;
            }

            case ".py" when PythonTests.FrameworkOf(full) == PythonTests.Framework.Pytest:
                // Its tests are run with pytest itself, one by one, from where running the file - or its package - would start;
                // pytest finds the project's own settings and conftest.py from the file, as it does when it is run there - and
                // below a conftest.py, with no settings file to say where the project is, it is told that folder is the project's.
                workingDirectory = ProgramLayout.PythonModule(full)?.Folder ?? workingDirectory;
                arguments = $"-X utf8 \"{PythonTests.WritePytestLauncher()}\" \"{full}\"" +
                            (ProgramLayout.PytestRootFolder(full) is { } projectFolder ? $" \"{projectFolder}\"" : "");
                testsRunBy = "pytest";
                break;

            case ".py" when PythonTests.FrameworkOf(full) == PythonTests.Framework.Doctest:
                // The examples in its docstrings are run with doctest, docstring by docstring, as python -m doctest runs them:
                // the file imported by its own name from its own folder, so its __main__ block does not run.
                arguments = $"-X utf8 \"{PythonTests.WriteDoctestLauncher()}\" \"{full}\"";
                testsRunBy = "doctest";
                break;

            case ".py" when PythonTests.FrameworkOf(full) == PythonTests.Framework.Asserts:
                // A program that checks itself with assert runs as running it would, with each assert at its top a check of its own.
                arguments = $"-X utf8 \"{PythonTests.WriteAssertLauncher()}\" \"{full}\"";
                testsRunBy = "assert";
                break;

            case ".js" or ".mjs" or ".cjs" or ".ts" or ".mts" or ".cts" when NodeTests.AreItsTests(full):
                // Its tests are run with Node.js's own test runner, node --test, test by test, through a reporter of FixFinder's.
                arguments = $"--test --test-reporter={NodeTests.ReporterUrl()} \"{full}\"";
                testsRunBy = NodeTests.RunnerName;
                break;

            case ".js" or ".mjs" or ".cjs" or ".ts" or ".mts" or ".cts" when NodeTests.ChecksWithConsoleAssert(full):
                // It runs as it is, with each console.assert it reaches said as a check of its own - console.assert only prints.
                arguments = $"--require \"{NodeTests.WriteConsoleAssertWatcher()}\" \"{full}\"";
                together = " - each console.assert it reaches said as a check of its own, as console.assert itself only prints " +
                           "\"Assertion failed\" and carries on -";
                break;

            case ".go" when ProgramLayout.GoPackageOf(full) is { IsSingleFile: false } program:
                arguments = program.Module is not null
                    ? "run ."
                    : "run " + string.Join(" ", program.Files.Select(f => $"\"{f}\""));
                together = program.Module is not null
                    ? " as the module in its folder"
                    : $" together with the rest of its package: {string.Join(", ", program.Files.Skip(1).Select(Path.GetFileName))}";
                break;

            case ".cs" when ProgramLayout.CSharpProject(full) is { } project:
                arguments = $"run --project \"{project}\"";
                workingDirectory = Path.GetDirectoryName(project)!;
                together = $" as part of its project, {Path.GetFileName(project)}";
                break;

            case ".lua":
                // Lua cuts a file's name of more than 60 characters down to its end - "...Temp\marks\main.lua" - in what it
                // prints. Run from the file's own folder, the file is given by its name alone, which Lua prints whole.
                arguments = $"\"{Path.GetFileName(full)}\"";
                break;

            case ".sh" or ".bash":
                // Run from its own folder by its name, Bash names the script in its messages by that name, and not by a path
                // written as Linux writes one.
                arguments = $"\"{Path.GetFileName(full)}\"";
                break;

            case ".exs" or ".ex":
                // Run from its own folder by its name, Elixir names the file in what it prints as its check names it.
                arguments = $"\"{Path.GetFileName(full)}\"";
                break;

            case ".fsx":
                // Run from its own folder by its name, F# Interactive names the file in its messages as its check names it.
                arguments = $"{runner.ArgumentPrefix} \"{Path.GetFileName(full)}\"";
                break;

            case ".py" when ProgramLayout.PythonModule(full) is { } module:
                arguments = $"-m {module.Module}";
                workingDirectory = module.Folder;
                together = $" as the module {module.Module}, because it imports from its own package";
                break;
        }

        var environmentGiven = go is null ? new Dictionary<string, string>() : GoSetup.Environment;

        // Tests in a folder of their own import the program's modules from the project's folder, which Python looks in
        // when the tests are run from there, as python -m pytest and an IDE run them - so it is told to look there too.
        var importFolders = isPython ? ProgramLayout.PythonImportFolders(full, found) : [];
        if (importFolders.Count > 0) environmentGiven = new Dictionary<string, string> { ["PYTHONPATH"] = ProgramLayout.PythonPathWith(importFolders) };

        var spec = new TargetSpec
        {
            ExecutablePath = viaDotnet ? full : found,
            Arguments = viaDotnet ? "" : arguments,
            WorkingDirectory = workingDirectory,
            LaunchViaDotnet = viaDotnet,
            Timeout = timeout ?? RunTimeLimit,
            ExtraEnvironment = environmentGiven,
            BuildFirst = viaDotnet ? null : BuildFirst(found, arguments, workingDirectory, environmentGiven),
        };

        // dotnet runs an F# script through F# Interactive, which is what is named.
        var fsharp = extension.Equals(".fsx", StringComparison.OrdinalIgnoreCase) ? "F# Interactive, dotnet fsi" : null;
        var interpreterNamed = python?.Explained ?? go?.Explained ?? node?.Explained ?? csharp?.Explained ?? fsharp ?? environment?.Described ?? Path.GetFileNameWithoutExtension(found);
        var how = (testsRunBy is "doctest"
            ? $"Running the examples in its docstrings with doctest, docstring by docstring, using {interpreterNamed}."
            : testsRunBy is "assert"
            ? $"Running it with each assert at its top checked on its own, so one that fails does not hide the ones after it, using {interpreterNamed}."
            : testsRunBy is not null
            ? $"Running its tests with {testsRunBy}, test by test, using {interpreterNamed}."
            : $"Running it{together} with {interpreterNamed}.") + ((python?.CodeNeeds ?? go?.CodeNeeds ?? node?.CodeNeeds ?? csharp?.Said) is { } needs ? " " + needs : "") +
            (importFolders.Count > 0
                ? $" Python also looks for the program's own modules in {string.Join(" and ", importFolders)}, " +
                  "where they are - as it does when it is run from the project's folder."
                : "");

        return new LaunchPlan(spec, null, how) { ChosenFile = full, SourceFolder = workingDirectory };
    }

    /// <summary>
    /// A program that cannot be run here - its compiler or its interpreter was not found, none here builds it, or the Node.js
    /// that would run its TypeScript does not strip types - refused with the problem that stops it, with its code left to be
    /// read as it was saved by a check of the code alone, which builds and runs nothing.
    /// </summary>
    private static LaunchPlan CannotRunHere(string full, string problem, string workingDirectory, TimeSpan? timeout) =>
        LaunchPlan.Failed(problem) with
        {
            ReadWithoutRunning = new LaunchPlan(
                Build(full, "", workingDirectory, launchViaDotnet: false, timeout),
                null,
                $"Reading {Path.GetFileName(full)} as it was saved, without building or running it.")
            {
                ChosenFile = full, SourceFolder = workingDirectory, NotRunBecause = problem,
            },
        };

    /// <summary>
    /// A SQL script: run in the SQLite that is a part of Windows, after the scripts beside it that make the tables it uses - and, where it
    /// is written for another database or its tables are nowhere to be found, only read.
    /// </summary>
    private static LaunchPlan SqlScript(string full, string workingDirectory, TimeSpan? timeout)
    {
        if (Sql.SqlProgram.Of(full) is not { } program) return LaunchPlan.Failed($"{Path.GetFileName(full)} could not be read from the disk.");

        var spec = Build(full, "", workingDirectory, launchViaDotnet: false, timeout);
        if (program.NotRunBecause is { } notRun)
        {
            return new LaunchPlan(spec, null, $"Reading {Path.GetFileName(full)} as it was saved, without running it.")
            { ChosenFile = full, SourceFolder = workingDirectory, OnlyRead = true, NotRunBecause = notRun };
        }

        var after = program.Before.Count == 0 ? "" : $", after {string.Join(" and ", program.Before.Select(script => script.Name))}, which make{(program.Before.Count == 1 ? "s" : "")} and fill the tables it uses";
        return new LaunchPlan(spec, null,
            $"Running {Path.GetFileName(full)} in SQLite {Sql.SqliteDatabase.Version}, the one that is a part of Windows{after}. Its database is made in memory for this check alone, so no database of yours is touched.")
        { ChosenFile = full, SourceFolder = workingDirectory };
    }

    /// <summary>Whether an Elixir file calls Mix.install - outside its comments and text - to install the packages it uses.</summary>
    private static bool InstallsElixirPackages(string file)
    {
        try
        {
            return LocalFixes.CodeText.MaskAll(File.ReadAllLines(file), LocalFixes.Syntax.Python).Any(line => line.Contains("Mix.install(", StringComparison.Ordinal));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>The warning filter, in Python's own form, for the warning matplotlib gives when a plot is made with no window.</summary>
    private const string PlotNotShown = "ignore:FigureCanvasAgg is non-interactive:UserWarning";

    /// <summary>A Jupyter notebook, checked as the script its code cells are written out to.</summary>
    private static LaunchPlan Notebook(string notebook, TimeSpan? timeout)
    {
        var (written, problem) = NotebookScript.Write(notebook);
        if (written is null) return LaunchPlan.Failed(problem!);

        var plan = NotebookCode(written.Script, timeout);
        if (plan.Ok) return plan with { PickedFile = notebook };

        // A notebook that cannot be run here is read as the script its cells were written out to, named as the notebook.
        return plan.ReadWithoutRunning is { } readWithoutRunning ? plan with { ReadWithoutRunning = readWithoutRunning with { PickedFile = notebook } } : plan;
    }

    /// <summary>
    /// A notebook's code cells, run in order as a script, as Run All runs them: from the notebook's own folder - where
    /// Jupyter starts its kernel - with that folder among the places Python looks for modules, so the notebook's own
    /// modules and data files are found, and with the project's own Python when it has one. A copy of the script, put
    /// beside a copy of the notebook's files to try a change in, runs from that copy in the same way.
    /// </summary>
    private static LaunchPlan NotebookCode(string script, TimeSpan? timeout)
    {
        var notebookName = Path.GetFileNameWithoutExtension(script);
        var folder = NotebookScript.FolderOfCode(script);

        // The notebook itself: the one the script was written from, or - for a copy made to try a change in - the one it
        // was copied from. Its own Jupyter kernel decides its Python, when it was saved with one; its project's otherwise.
        var original = ProgramCopy.OriginalOf(script);
        var notebook = NotebookScript.Of(script)?.Notebook ?? (original.EndsWith(".py", StringComparison.OrdinalIgnoreCase) ? original[..^3] : original);
        var environment = JupyterKernels.Named(NotebookScript.KernelNameIn(notebook), PythonEnvironment.Current) ?? PythonEnvironment.For(notebook);

        var python = environment?.Interpreter ?? Resolve(ByExtension[".py"]);

        if (python is null)
        {
            return CannotRunHere(script,
                $"{notebookName} is a notebook of Python, which needs python to run it, and that is not installed - " +
                "or at least not on this account's PATH.",
                folder, timeout);
        }

        var modulePath = Environment.GetEnvironmentVariable("PYTHONPATH") is { Length: > 0 } modulesAlready
            ? folder + Path.PathSeparator + modulesAlready
            : folder;

        // Plots are made as Jupyter makes them, with no window, so show() carries on to the next cell rather than waiting
        // for a window to be closed. matplotlib warns that such a plot cannot be shown; that is FixFinder's doing, not the
        // notebook's, so that one warning is left out.
        var warnings = Environment.GetEnvironmentVariable("PYTHONWARNINGS") is { Length: > 0 } warningsAlready
            ? warningsAlready + "," + PlotNotShown
            : PlotNotShown;

        // Code that awaits outside a function, as a cell can, is run as Jupyter runs it; any other runs as it is.
        var awaitsOutsideAFunction = NotebookScript.AwaitsOutsideAFunction(File.ReadAllLines(script));

        var spec = new TargetSpec
        {
            ExecutablePath = python,
            Arguments = awaitsOutsideAFunction ? $"\"{NotebookScript.WriteRunner()}\" \"{script}\"" : $"\"{script}\"",
            WorkingDirectory = folder,
            ExtraEnvironment = new Dictionary<string, string>
            {
                ["PYTHONPATH"] = modulePath,
                ["MPLBACKEND"] = "Agg",
                ["PYTHONWARNINGS"] = warnings,
            },
            Timeout = timeout ?? RunTimeLimit,
        };

        var how = $"Running the code cells of {notebookName} in order, as Jupyter's Run All does, with " +
                  $"{environment?.Described ?? Path.GetFileNameWithoutExtension(python)}. Plots are made without opening a window.";

        return new LaunchPlan(spec, null, how) { ChosenFile = script, SourceFolder = folder };
    }

    private static TargetSpec Build(
        string path, string arguments, string workingDirectory, bool launchViaDotnet, TimeSpan? timeout) =>
        new()
        {
            ExecutablePath = path,
            Arguments = arguments,
            WorkingDirectory = workingDirectory,
            LaunchViaDotnet = launchViaDotnet,
            Timeout = timeout ?? RunTimeLimit,
        };

    private static string? Resolve(Runner runner)
    {
        foreach (var name in new[] { runner.Interpreter! }.Concat(runner.Alternatives))
        {
            if (FindOnPath(name) is { } found) return found;
        }

        return null;
    }

    /// <summary>
    /// The build go run or dotnet run would do before running the program, as a step of its own: go build -o NUL, which
    /// builds into Go's cache and writes nothing beside the program, and dotnet build of the file or the project. Null for
    /// anything else. Run here with Go's build cache empty, go build took 6.9 seconds and go run 0.9 after it; with the .NET
    /// build servers stopped, dotnet build took 5.4 seconds and dotnet run 1.7 after it.
    /// </summary>
    private static TargetSpec? BuildFirst(string program, string arguments, string workingDirectory, IReadOnlyDictionary<string, string> environment)
    {
        var built = Path.GetFileNameWithoutExtension(program).ToLowerInvariant() switch
        {
            "go" when arguments.StartsWith("run ", StringComparison.Ordinal) => "build -o NUL " + arguments["run ".Length..],
            "dotnet" when arguments.StartsWith("run --project ", StringComparison.Ordinal) => "build " + arguments["run --project ".Length..],
            "dotnet" when arguments.StartsWith("run \"", StringComparison.Ordinal) => "build " + arguments["run ".Length..],
            _ => null,
        };

        return built is null ? null : new TargetSpec
        {
            ExecutablePath = program, Arguments = built, WorkingDirectory = workingDirectory, ExtraEnvironment = environment, Timeout = FirstRunTimeout,
        };
    }

    private static readonly AsyncLocal<string?> PathGivenByATest = new();

    /// <summary>
    /// Looks for programs on the PATH given - its folders separated as PATH separates them - in place of this account's, until
    /// disposed: for a test, which cannot uninstall a program to see what a computer without it does.
    /// </summary>
    public static IDisposable LookingOnPath(string path)
    {
        var before = PathGivenByATest.Value;
        PathGivenByATest.Value = path;
        return new Restored(() => PathGivenByATest.Value = before);
    }

    private sealed class Restored(Action restore) : IDisposable
    {
        public void Dispose() => restore();
    }

    public static string? FindOnPath(string name)
    {
        if (Path.IsPathRooted(name)) return File.Exists(name) ? name : null;
        // Windows PowerShell is Windows' own. Where another system has a program of its name, it is PowerShell 7, whose errors read differently.
        if (name == "powershell" && !OperatingSystem.IsWindows() && PathGivenByATest.Value is null) return null;
        if (name == "bash" && OperatingSystem.IsWindows())
            return BashPrograms.Find(EveryOnPath(name), EveryOnPath("git").FirstOrDefault(), PathGivenByATest.Value is null ? BashPrograms.WhereGitIsInstalled() : []);

        return EveryOnPath(name).FirstOrDefault();
    }

    /// <summary>Every program of a name on PATH, in PATH's order.</summary>
    private static IEnumerable<string> EveryOnPath(string name)
    {
        // Windows starts a program by the ending of its name; elsewhere it is found by its whole name.
        string[] extensions = OperatingSystem.IsWindows()
            ? (Environment.GetEnvironmentVariable("PATHEXT") ?? ".EXE;.CMD;.BAT").Split(';', StringSplitOptions.RemoveEmptyEntries)
            : [""];

        var directories = (PathGivenByATest.Value ?? Environment.GetEnvironmentVariable("PATH") ?? "")
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries);

        foreach (var directory in directories)
        {
            string folder;
            try { folder = directory.Trim().Trim('"'); }
            catch (ArgumentException) { continue; }

            if (folder.Length == 0) continue;

            foreach (var candidate in Candidates(folder, name, extensions))
            {
                var there = false;
                try { there = SystemPrograms.CanBeStarted(candidate); }
                catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException) { }

                if (there) yield return candidate;
            }
        }
    }

    private static IEnumerable<string> Candidates(string folder, string name, string[] extensions)
    {
        if (Path.HasExtension(name))
        {
            yield return Path.Combine(folder, name);
            yield break;
        }

        foreach (var extension in extensions) yield return Path.Combine(folder, name + extension);
    }
}
