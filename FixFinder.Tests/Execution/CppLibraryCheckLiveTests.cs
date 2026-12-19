using System.Diagnostics;
using FixFinder.Core;
using FixFinder.Core.Checking;
using FixFinder.Core.Execution;
using FixFinder.Core.Http;
using FixFinder.Core.Parsing.Parsers;
using FixFinder.Core.Reporting;
using FixFinder.Core.Sources;
using Xunit.Abstractions;

namespace FixFinder.Tests;

/// <summary>
/// C and C++ programs that abort, checked whole as on a computer with gcc and no MSVC. A check of gcc's C++ library that
/// fails prints a line of the library's own header, not the program's; a program's own abort() prints nothing. Each is
/// built again with Axiom's crash report, which hears the abort, and found at the line of the program that called the
/// library or abort(), with the calls that led there. The C++ programs define _GLIBCXX_ASSERTIONS themselves, so gcc 13
/// checks them as gcc 15 does without being asked. Each row is what Axiom showed for the program here, with gcc 13.2 and
/// with gcc 15.2 (MinGW-Builds, the build GitHub's Windows runner has); a computer without gcc, or that is not Windows,
/// passes them over.
/// </summary>
[Collection(BuildsRunAlone.Name)]
public class CppLibraryCheckLiveTests(ITestOutputHelper output) : IDisposable
{
    private readonly TempFolder _temp = new();

    public void Dispose()
    {
        _temp.Dispose();
        GC.SuppressFinalize(this);
    }

    /// <summary>gcc, when it is what builds C here and this is Windows - the only place the report was seen to work.</summary>
    private string? Gcc()
    {
        if (OperatingSystem.IsWindows() && Toolchains.FindGnu(cpp: false) is { Name: "gcc" } gcc && Toolchains.FindGnu(cpp: true) is { Name: "g++" })
            return gcc.Program;

        output.WriteLine("Not run on this computer: gcc and g++ are not what build C and C++ here, or this is not Windows.");
        return null;
    }

    /// <summary>The file, the program, where it stopped, what stopped it, the fix offered there and how sure it is, and How it got there.</summary>
    public static IEnumerable<object[]> Aborts =>
    [
        new object[] { "emptyvector.cpp", "#define _GLIBCXX_ASSERTIONS 1\n#include <iostream>\n#include <vector>\n\nint main() {\n    std::vector<int> values;\n    values[0] = 5;\n    std::cout << values.size() << '\\n';\n    return 0;\n}\n",
            7, CppLibraryCheckParser.LibraryCheck, "'__n < this->size()' failed in std::vector::operator[]", "cpp-index-empty-vector", "Fix verified", "" },
        new object[] { "lastmark.cpp", "#define _GLIBCXX_ASSERTIONS 1\n#include <iostream>\n#include <vector>\n\nint last_mark(const std::vector<int>& marks) {\n    return marks[marks.size()];\n}\n\nint main() {\n    std::vector<int> marks = {70, 85, 90};\n    std::cout << \"Last: \" << last_mark(marks) << '\\n';\n    return 0;\n}\n",
            6, CppLibraryCheckParser.LibraryCheck, "'__n < this->size()' failed in std::vector::operator[]", "", "",
            "0 `main()`, line 11 - calls `last_mark(marks)`\n1 `last_mark()`, line 6 - stops on `return marks[marks.size()];`" },
        new object[] { "firstname.cpp", "#define _GLIBCXX_ASSERTIONS 1\n#include <iostream>\n#include <string>\n#include <vector>\n\nstd::string first_name(const std::vector<std::string>& names) {\n    return names.front();\n}\n\nint main() {\n    std::vector<std::string> names;\n    std::cout << \"First: \" << first_name(names) << '\\n';\n    return 0;\n}\n",
            7, CppLibraryCheckParser.LibraryCheck, "'!this->empty()' failed in std::vector::front()", "", "",
            "0 `main()`, line 12 - calls `first_name(names)`\n1 `first_name()`, line 7 - stops on `return names.front();`" },
        new object[] { "aborts.c", "#include <stdio.h>\n#include <stdlib.h>\n\nstatic int checked(int mark)\n{\n    if (mark < 0) abort();\n    return mark;\n}\n\nint main(void)\n{\n    printf(\"%d\\n\", checked(-4));\n    return 0;\n}\n",
            6, NativeCrashReport.Abort, "abort() ended the program", "", "",
            "0 `main()`, line 12 - calls `checked(-4)`\n1 `checked()`, line 6 - stops on `if (mark < 0) abort();`" },
    ];

    [Theory]
    [MemberData(nameof(Aborts))]
    public async Task AnAbortIsFoundAtTheLineOfTheProgramThatLedToIt(
        string fileName, string code, int line, string type, string message, string fixRule, string verified, string steps)
    {
        if (Gcc() is null) return;

        var report = await CheckAsync(fileName, code);
        if (report is null) return;

        var stopped = report.Findings.SingleOrDefault(finding => finding.Error?.ExceptionType == type);
        Assert.True(stopped is not null, $"no {type} among {string.Join(", ", report.Findings.Select(finding => finding.RuleId))}");
        Assert.Equal(line, stopped!.Line);
        Assert.Equal(message, stopped.Error!.Message);
        Assert.Contains(report.Notes, note => note.Contains("a crash report of its own", StringComparison.Ordinal));

        if (fixRule.Length > 0)
        {
            Assert.Equal(fixRule, stopped.Fix?.RuleId ?? stopped.RuleId);
            Assert.Equal(verified, stopped.Verified.Summary);
        }

        var shown = FindingLayout.Path(stopped).Select(step => $"{step.Depth} {FindingLayout.PathLine(step)}").ToList();
        foreach (var step in shown) output.WriteLine(step);
        Assert.Equal(steps.Length == 0 ? [] : steps.Split('\n'), shown);
    }

    /// <summary>
    /// The same program with no _GLIBCXX_ASSERTIONS of its own: gcc 15 turns the library's checks on for a build without
    /// optimising, as Axiom's is, so the check stops it; gcc 13 does not, and it crashes writing to a null address. Either
    /// way it is found at the line that wrote to [0] of the empty vector, with the change that adds to it instead.
    /// </summary>
    [Fact]
    public async Task AnEmptyVectorWrittenToIsFoundWhetherTheLibraryChecksItOrNot()
    {
        if (Gcc() is null) return;

        const string program = "#include <iostream>\n#include <vector>\n\nint main() {\n    std::vector<int> values;\n    values[0] = 5;\n    std::cout << values.size() << '\\n';\n    return 0;\n}\n";
        var checksOn = await LibraryChecksAreOnAsync();
        output.WriteLine($"This g++ checks the library without being asked: {checksOn}");

        var report = await CheckAsync("emptyvector.cpp", program);
        if (report is null) return;

        var (type, message) = checksOn
            ? (CppLibraryCheckParser.LibraryCheck, "'__n < this->size()' failed in std::vector::operator[]")
            : ("access-violation", "access violation (0xC0000005) writing address 0x0 (a null pointer)");

        var stopped = report.Findings.SingleOrDefault(finding => finding.Error?.ExceptionType == type);
        Assert.True(stopped is not null, $"no {type} among {string.Join(", ", report.Findings.Select(finding => finding.RuleId))}");
        Assert.Equal(6, stopped!.Line);
        Assert.Equal(message, stopped.Error!.Message);
        Assert.Equal("cpp-index-empty-vector", stopped.Fix?.RuleId ?? stopped.RuleId);
        Assert.Equal("Fix verified", stopped.Verified.Summary);
    }

    /// <summary>The program checked whole, its notes and findings written out - or null when Windows would not start a build of it.</summary>
    private async Task<CheckReport?> CheckAsync(string fileName, string code)
    {
        var program = Path.Combine(_temp.Path, Path.GetFileNameWithoutExtension(fileName), fileName);
        Directory.CreateDirectory(Path.GetDirectoryName(program)!);
        File.WriteAllText(program, code);

        using var gccOnly = Toolchains.WithoutMsvc();
        var launch = TargetFactory.FromFile(program, LiveAllowance.For(program, TimeSpan.FromMinutes(3)));
        Assert.True(launch.Ok, launch.Problem);

        using var http = new FixFinderHttpClient();
        var report = await new ProgramChecker(http, new FixSourceRegistry()).CheckAsync(launch);

        foreach (var note in report.Notes) output.WriteLine($"note: {note}");
        foreach (var finding in report.Findings)
            output.WriteLine($"{Path.GetFileName(finding.File)}:{finding.Line}: {finding.RuleId}: {finding.Title} | {finding.Verified.Summary} | {finding.Error?.Message}");

        Assert.Equal(code, File.ReadAllText(program));
        return report.Notes.Any(ApplicationControl.Refused) ? null : report;
    }

    /// <summary>Whether the g++ here defines _GLIBCXX_ASSERTIONS for a build without optimising when the program does not.</summary>
    private async Task<bool> LibraryChecksAreOnAsync()
    {
        var probe = Path.Combine(_temp.Path, "checks_probe.cpp");
        File.WriteAllText(probe, "#include <vector>\n");

        using var preprocessing = Process.Start(new ProcessStartInfo(Toolchains.FindGnu(cpp: true)!.Program, $"-O0 -E -dM \"{probe}\"")
            { WorkingDirectory = _temp.Path, UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true })!;
        var defined = await preprocessing.StandardOutput.ReadToEndAsync();
        await preprocessing.StandardError.ReadToEndAsync();
        await preprocessing.WaitForExitAsync();

        return defined.Split('\n').Any(macro => macro.Trim() == "#define _GLIBCXX_ASSERTIONS 1");
    }
}
