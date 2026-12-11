using System.Diagnostics;
using FixFinder.Core;
using FixFinder.Core.Checking;
using FixFinder.Core.Execution;
using FixFinder.Core.Http;
using FixFinder.Core.Reporting;
using FixFinder.Core.Sources;
using Xunit.Abstractions;

namespace FixFinder.Tests;

/// <summary>
/// C and C++ programs that crash without a word, checked whole as on a computer with gcc and no MSVC - so with no
/// AddressSanitizer build to run them again in. Each is built again with Axiom's crash report and run once more, and the
/// crash is found at its line, named as AddressSanitizer names it, with the calls that led there and the fix the same
/// crash gets from AddressSanitizer's report - or, for a NULL a C program read through, the way it was followed back and
/// the check that skips it. Each row is what Axiom showed for the program here, with gcc 13.2; a
/// computer without gcc, or that is not Windows, passes them over.
/// </summary>
[Collection(BuildsRunAlone.Name)]
public class NativeCrashReportLiveTests(ITestOutputHelper output) : IDisposable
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
    public static IEnumerable<object[]> Crashes =>
    [
        new object[] { "members.c", "#include <stdio.h>\n\nstruct member {\n    int id;\n    int age;\n};\n\nstruct member *find_member(struct member *members, int count, int id) {\n    for (int i = 0; i < count; i++) {\n        if (members[i].id == id) {\n            return &members[i];\n        }\n    }\n    return NULL;\n}\n\nint main(void) {\n    struct member members[] = {{1, 30}, {2, 40}};\n    struct member *found = find_member(members, 2, 3);\n    printf(\"Age: %d\\n\", found->age);\n    return 0;\n}\n",
            20, "access-violation", "access violation (0xC0000005) reading address 0x4 (a null pointer)", "c-null-guard", "Fix verified",
            "0 `main()`, line 19 - calls `find_member(members, 2, 3)`\n1 `find_member()`, line 14 - gives back NULL: `return NULL;`\n0 `main()`, line 19 - sets `found` to NULL\n0 `main()`, line 20 - stops: it reads age from `found`" },
        new object[] { "average.c", "#include <stdio.h>\n\nint average(const int *marks, int count) {\n    int total = 0;\n    for (int i = 0; i < count; i++) {\n        total += marks[i];\n    }\n    return total / count;\n}\n\nint main(void) {\n    int marks[] = {70, 80};\n    printf(\"Average: %d\\n\", average(marks, 2));\n    printf(\"Average: %d\\n\", average(marks, 0));\n    return 0;\n}\n",
            8, "int-divide-by-zero", "integer divide by zero (0xC0000094)", "c-division-guard", "Fix verified",
            "0 `main()`, line 14 - calls `average(marks, 0)`\n1 `average()`, line 8 - stops on `return total / count;`" },
        new object[] { "deeper.cpp", "#include <iostream>\n#include <vector>\n\nint average(const std::vector<int>& marks) {\n    int total = 0;\n    for (int mark : marks) total += mark;\n    return total / static_cast<int>(marks.size());\n}\n\nvoid report(const std::vector<int>& marks) {\n    std::cout << \"Average: \" << average(marks) << '\\n';\n}\n\nint main() {\n    std::vector<int> none;\n    report(none);\n    return 0;\n}\n",
            7, "int-divide-by-zero", "integer divide by zero (0xC0000094)", "", "",
            "0 `main()`, line 16 - calls `report(none)`\n1 `report()`, line 11 - calls `average(marks)`\n2 `average()`, line 7 - stops on `return total / static_cast<int>(marks.size());`" },
        new object[] { "emptyvector.cpp", "#include <iostream>\n#include <vector>\n\nint main() {\n    std::vector<int> values;\n    values[0] = 5;\n    std::cout << values.size() << '\\n';\n    return 0;\n}\n",
            6, "access-violation", "access violation (0xC0000005) writing address 0x0 (a null pointer)", "cpp-index-empty-vector", "Fix verified", "" },
        new object[] { "nofunction.c", "#include <stdio.h>\n\ntypedef int (*marker)(int);\n\nstatic int apply(marker chosen, int mark)\n{\n    return chosen(mark);\n}\n\nint main(void)\n{\n    marker none = NULL;\n    printf(\"%d\\n\", apply(none, 70));\n    return 0;\n}\n",
            7, "access-violation", "access violation (0xC0000005) running address 0x0 (a null pointer)", "", "",
            "0 `main()`, line 13 - calls `apply(none, 70)`\n1 `apply()`, line 7 - stops on `return chosen(mark);`" },
        new object[] { "overflow.c", "#include <stdio.h>\n\nint count_down(int from) {\n    if (from == 0) {\n        return 0;\n    }\n    return 1 + count_down(from - 2);\n}\n\nint main(void) {\n    printf(\"%d\\n\", count_down(4));\n    printf(\"%d\\n\", count_down(5));\n    return 0;\n}\n",
            7, "stack-overflow", "stack overflow (0xC00000FD)", "", "",
            "0 `count_down()`, line 7 - calls `count_down(from - 2)`\n1 `count_down()`, line 7 - stops on `return 1 + count_down(from - 2);`" },
    ];

    [Theory]
    [MemberData(nameof(Crashes))]
    public async Task ACrashThatSaidNothingIsFoundAtItsLineByTheCrashReport(
        string fileName, string code, int line, string type, string message, string fixRule, string verified, string steps)
    {
        if (Gcc() is null) return;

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
        if (report.Notes.Any(ApplicationControl.Refused)) return;

        var crash = report.Findings.SingleOrDefault(finding => finding.Error?.ExceptionType == type);
        Assert.True(crash is not null, $"no {type} among {string.Join(", ", report.Findings.Select(finding => finding.RuleId))}");
        Assert.Equal(line, crash!.Line);
        Assert.Equal(message, crash.Error!.Message);
        Assert.Contains(report.Notes, note => note.Contains("a crash report of its own", StringComparison.Ordinal));

        if (fixRule.Length > 0)
        {
            Assert.Equal(fixRule, crash.Fix?.RuleId ?? crash.RuleId);
            Assert.Equal(verified, crash.Verified.Summary);
        }

        var shown = FindingLayout.Path(crash).Select(step => $"{step.Depth} {FindingLayout.PathLine(step)}").ToList();
        foreach (var step in shown) output.WriteLine(step);
        Assert.Equal(steps.Length == 0 ? [] : steps.Split('\n'), shown);
        Assert.Equal(code, File.ReadAllText(program));
    }

    /// <summary>
    /// The report goes into the program's own build, with its warnings and the standard it is written to, so it must build
    /// without a word as every C and C++ standard, however strictly.
    /// </summary>
    [Theory]
    [InlineData("-x c -std=c89")]
    [InlineData("-x c -std=c17")]
    [InlineData("-x c++ -std=c++98")]
    [InlineData("-x c++ -std=c++17")]
    public async Task TheReportBuildsWithoutAWarningAsCAndAsCpp(string language)
    {
        if (Gcc() is not { } gcc) return;

        var reporter = Path.Combine(_temp.Path, NativeCrashReport.ReporterFileName);
        File.WriteAllText(reporter, NativeCrashReport.ReporterSource);

        using var building = Process.Start(new ProcessStartInfo(gcc, $"{language} -Wall -Wextra -pedantic -fsyntax-only \"{reporter}\"")
            { WorkingDirectory = _temp.Path, UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true })!;
        var said = await building.StandardOutput.ReadToEndAsync() + await building.StandardError.ReadToEndAsync();
        await building.WaitForExitAsync();

        Assert.Equal("", said);
        Assert.Equal(0, building.ExitCode);
    }
}
