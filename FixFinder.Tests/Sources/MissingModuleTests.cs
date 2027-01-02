using FixFinder.Core.Execution;
using FixFinder.Core.Parsing;
using FixFinder.Core.Sources;

namespace FixFinder.Tests;

/// <summary>Reading a missing package out of a crash, and refusing to build a command out of anything else.</summary>
public class MissingModuleTests
{
    private static readonly string? Python =
        TargetFactory.FindOnPath("python") ??
        TargetFactory.FindOnPath("py") ??
        TargetFactory.FindOnPath("python3");

    private static ParsedError Error(string message, string type = "ModuleNotFoundError", ErrorFrame[]? frames = null) => new()
    {
        LanguageId = "python",
        Confidence = 90,
        RawText = $"{type}: {message}",
        FirstLineSequence = 0,
        ExceptionType = type,
        Message = message,
        Frames = frames ?? [],
    };

    private static TargetSpec Spec(string? executable = null) => new()
    {
        ExecutablePath = executable ?? Python ?? Path.Here(@"C:\Python313\python.exe"),
        Arguments = "app.py",
        WorkingDirectory = Path.Here(@"C:\work"),
    };

    [Theory]
    [InlineData("No module named 'requests'", "requests", "requests")]
    [InlineData("No module named 'yaml'", "yaml", "pyyaml")]
    [InlineData("No module named 'cv2'", "cv2", "opencv-python")]
    [InlineData("No module named 'PIL'", "PIL", "pillow")]
    [InlineData("No module named 'sklearn'", "sklearn", "scikit-learn")]
    [InlineData("No module named 'google.protobuf'", "google.protobuf", "protobuf")]
    [InlineData("No module named 'google.cloud.storage'", "google.cloud.storage", "google-cloud-storage")]
    [InlineData("No module named 'googleapiclient'", "googleapiclient", "google-api-python-client")]
    public void TheImportNameIsMappedToThePackageThatProvidesIt(
        string message, string module, string package)
    {
        var missing = MissingModule.Read(Error(message));

        Assert.NotNull(missing);
        Assert.Equal(module, missing!.Module);
        Assert.Equal(package, missing.Package);
    }

    /// <summary>
    /// Google's packages share the one `google` name, so a module under it that is not known is given no package at all:
    /// protobuf, which the bare name used to be taken for, provides neither google.colab nor anything but google.protobuf.
    /// </summary>
    [Theory]
    [InlineData("No module named 'google.colab'")]
    [InlineData("No module named 'google'")]
    [InlineData("No module named 'google.some_new_service'")]
    public void AModuleUnderGoogleThatIsNotKnownIsGivenNoPackageToInstall(string message)
    {
        Assert.Null(MissingModule.Read(Error(message)));
        Assert.Null(MissingModule.For(Error(message), Spec()));
    }

    [Theory]
    [InlineData("No module named 'google.colab'", true)]
    [InlineData("No module named 'google.colab.drive'", true)]
    [InlineData("No module named 'google.protobuf'", false)]
    [InlineData("No module named 'colab'", false)]
    public void GoogleColabsOwnModuleIsToldApart(string message, bool colabOnly) =>
        Assert.Equal(colabOnly, MissingModule.IsColabOnly(Error(message)));

    [Theory]
    [InlineData("from google.colab import drive", true)]
    [InlineData("import google.colab", true)]
    [InlineData("from google.cloud import storage", false)]
    public void WhereNothingProvidesGoogleTheLineThatStoppedSaysWhetherItWasColabs(string importing, bool colabOnly)
    {
        // With no package of Google's installed, Python names only google as missing, whichever module under it was imported.
        using var temp = new TempFolder();
        var program = Path.Combine(temp.Path, "analysis.py");
        File.WriteAllText(program, $"import os\n{importing}\n");
        var stopped = new ErrorFrame { Order = 0, Symbol = "<module>", File = program, Line = 2, RawLine = "" };

        Assert.Equal(colabOnly, MissingModule.IsColabOnly(Error("No module named 'google'", frames: [stopped])));
    }

    [Fact]
    public void ASubmoduleResolvesToItsTopLevelPackage()
    {
        var missing = MissingModule.Read(Error("No module named 'yaml.loader'"));

        Assert.Equal("yaml.loader", missing!.Module);
        Assert.Equal("pyyaml", missing.Package);
    }

    [Fact]
    public void AnErrorThatIsNotAboutAMissingModuleIsIgnored()
    {
        Assert.Null(MissingModule.Read(Error("'b'", "KeyError")));
        Assert.Null(MissingModule.Read(Error("division by zero", "ZeroDivisionError")));
    }

    [Theory]
    [InlineData("--index-url=http://evil.invalid/simple")]
    [InlineData("-e")]
    [InlineData("requests; rm -rf /")]
    [InlineData("requests && curl evil.invalid")]
    [InlineData("../../../etc/passwd")]
    [InlineData("http://evil.invalid/pkg.tar.gz")]
    [InlineData("C:\\Windows\\System32")]
    [InlineData("requests --target C:\\Windows")]
    [InlineData("")]
    public void AModuleNameThatIsNotAnIdentifierIsRefused(string name)
    {
        Assert.Null(MissingModule.Read(Error($"No module named '{name}'")));
    }

    [Theory]
    [InlineData("--index-url=http://evil.invalid/simple")]
    [InlineData("requests; rm -rf /")]
    public void NoCommandIsBuiltFromARefusedName(string name)
    {
        Assert.Null(MissingModule.For(Error($"No module named '{name}'"), Spec()));
    }

    [Fact]
    public void TheCommandUsesTheInterpreterThatActuallyRan()
    {
        var candidate = MissingModule.For(
            Error("No module named 'yaml'"), Spec(Path.Here(@"C:\Python313\python.exe")));

        Assert.NotNull(candidate);
        Assert.Equal(FixTier.Dependency, candidate!.Tier);
        Assert.Equal($"\"{Path.Here(@"C:\Python313\python.exe")}\" -m pip install pyyaml", candidate.Command);
    }

    [Theory]
    [InlineData(@"C:\Program Files\Microsoft\jdk-21\bin\java.exe")]
    [InlineData(@"C:\Program Files\nodejs\node.exe")]
    [InlineData(@"C:\out\a.exe")]
    public void NothingIsOfferedWhenPythonDidNotRunIt(string executable)
    {
        Assert.Null(MissingModule.For(Error("No module named 'yaml'"), Spec(Path.Here(executable))));
    }

    [Fact]
    public void NothingIsOfferedWithNoTargetAtAll()
    {
        Assert.Null(MissingModule.For(Error("No module named 'yaml'"), null));
    }

    [Fact]
    public void AMismatchedPackageNameIsExplainedInTheBody()
    {
        var candidate = MissingModule.For(Error("No module named 'yaml'"), Spec());

        Assert.Contains("imported as `yaml`", candidate!.BodyText, StringComparison.Ordinal);
        Assert.Contains("published as `pyyaml`", candidate.BodyText, StringComparison.Ordinal);
    }

    [Fact]
    public void AMatchingNameIsNotExplainedAtLength()
    {
        var candidate = MissingModule.For(Error("No module named 'requests'"), Spec());

        Assert.DoesNotContain("published as", candidate!.BodyText, StringComparison.Ordinal);
    }

    /// <summary>
    /// The program's own module, in a folder Python does not look in, is not a package: one published under its name would
    /// be somebody else's code, so no install is offered. Named with a dot, it was found and what is in it was not.
    /// </summary>
    [Fact]
    public void TheProgramsOwnModuleInAFolderPythonDoesNotLookInIsNotOfferedAsAPackage()
    {
        using var temp = new TempFolder();

        var module = Path.Combine(temp.Path, "app", "grades.py");
        var tests = Path.Combine(temp.Path, "tests", "test_grades.py");
        Directory.CreateDirectory(Path.GetDirectoryName(module)!);
        Directory.CreateDirectory(Path.GetDirectoryName(tests)!);
        File.WriteAllText(module, "def grade(mark):\n    return mark\n");
        File.WriteAllText(tests, "from grades import grade\n");

        ErrorFrame[] importedFrom = [new ErrorFrame { Order = 0, Symbol = "<module>", File = tests, Line = 1, RawLine = "" }];

        var ownModule = Error("No module named 'grades'", frames: importedFrom);
        Assert.Equal(module, MissingModule.OwnModuleOutOfReach(ownModule), ignoreCase: true);
        Assert.Null(MissingModule.For(ownModule, Spec()));

        Assert.Null(MissingModule.OwnModuleOutOfReach(Error("No module named 'grades.marks'", frames: importedFrom)));
        Assert.Null(MissingModule.OwnModuleOutOfReach(Error("No module named 'requests'", frames: importedFrom)));
    }

    [Fact]
    public async Task ARealMissingImportProducesTheRightCommand()
    {
        if (Python is null) return;

        using var temp = new TempFolder();

        var script = Path.Combine(temp.Path, "needs.py");
        File.WriteAllText(script, "import yaml\nprint(yaml)\n");

        var spec = new TargetSpec
        {
            ExecutablePath = Python,
            Arguments = $"\"{script}\"",
            WorkingDirectory = temp.Path,
            Timeout = TimeSpan.FromSeconds(30),
        };

        var run = await new TargetRunner(new ParserRegistry()).RunAsync(spec, CancellationToken.None);

        // Ubuntu's own Python comes with yaml installed.
        if (run.ExitCode == 0) return;
        Assert.NotNull(run.Error);

        var candidate = MissingModule.For(run.Error!, spec);

        Assert.NotNull(candidate);
        Assert.EndsWith("-m pip install pyyaml", candidate!.Command!, StringComparison.Ordinal);
        Assert.Contains(Python, candidate.Command!, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Modules of Python's own library: only other systems have them, a later Python took them out, or nothing of that name is in them. None is a
    /// package, and pip install curses, or cgi, would bring nothing or somebody else's code.
    /// </summary>
    [Theory]
    [InlineData("No module named '_curses'")]
    [InlineData("No module named 'fcntl'")]
    [InlineData("Standard library module 'fcntl' was not found")]
    [InlineData("Unsupported platform for standard library module '_tkinter'")]
    [InlineData("Unsupported platform for Windows-only standard library module 'msvcrt'")]
    [InlineData("Standard library module disabled during build 'sqlite3' was not found")]
    [InlineData("No module named 'tkinter.nothere'")]
    public void AModuleOfPythonsOwnIsNeverGivenAPackageToInstall(string message)
    {
        if (Python is null) return;

        Assert.Null(MissingModule.For(Error(message), Spec()));
        var answer = MissingLibraryModule.For(Error(message), Python);
        Assert.NotNull(answer);
        Assert.DoesNotContain("pip install", answer.SuggestedFix, StringComparison.Ordinal);
    }

    /// <summary>What a later Python took out is said to be gone from that Python on, with what its documentation names in its place.</summary>
    [Theory]
    [InlineData("imp", "3.12", "the importlib module")]
    [InlineData("cgi", "3.13", "the legacy-cgi package")]
    [InlineData("distutils", "3.12", null)]
    public void AModuleALaterPythonTookOutIsSaidToBe(string module, string removedIn, string? instead)
    {
        if (Python is null || !LocalFixLiveTests.Available("python") || FixFinder.Core.LocalFixes.Rules.PythonStandardLibrary.Names(Python).Contains(module)) return;

        var answer = MissingLibraryModule.For(Error($"No module named '{module}'"), Python)!;

        Assert.StartsWith($"{module} was part of Python's own library until Python {removedIn} took it out", answer.Explanation, StringComparison.Ordinal);
        if (instead is null) Assert.DoesNotContain("in its place", answer.SuggestedFix, StringComparison.Ordinal);
        else Assert.Contains(instead, answer.SuggestedFix, StringComparison.Ordinal);
    }

    /// <summary>A package that is not Python's own is still installed by its name, and a program's own file named like a module of Python's is left to what is said of that.</summary>
    [Fact]
    public void APackageIsStillAPackageAndAFileOfTheProgramsIsNotPythonsOwn()
    {
        if (Python is null) return;

        Assert.Null(MissingLibraryModule.For(Error("No module named 'requests'"), Python));

        using var temp = new TempFolder();
        File.WriteAllText(Path.Combine(temp.Path, "random.py"), "");
        var frame = new ErrorFrame { Order = 0, File = Path.Combine(temp.Path, "app.py"), Line = 1, RawLine = "" };
        Assert.Null(MissingLibraryModule.For(Error("No module named 'random.choices'", frames: [frame]), Python));
    }
}
