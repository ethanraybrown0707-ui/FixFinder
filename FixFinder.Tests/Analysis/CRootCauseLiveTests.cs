using System.Text.RegularExpressions;
using FixFinder.Core;
using FixFinder.Core.Checking;
using FixFinder.Core.Execution;
using FixFinder.Core.Http;
using FixFinder.Core.Reporting;
using FixFinder.Core.Sources;
using Xunit.Abstractions;

namespace FixFinder.Tests;

/// <summary>
/// C and C++ programs that stop reading through a NULL pointer, each checked the way the window checks a file: the finding for where
/// it stopped says which pointer was NULL - the one the line reads through - the line that made it NULL and why, all of it
/// printed by a copy of the program built with gcc, and what to do - and, for a crash inside an if, why that line ran, from a
/// copy that prints what each condition read. Each row is checked twice: as this computer builds C (with
/// MSVC and AddressSanitizer when they are here), and with gcc alone, where the crash is found by Axiom's own crash report.
/// Each row is what Axiom gave for the program on this computer, with gcc 13.2 and MSVC, when these were written. A computer
/// that is not Windows, has no gcc, or where Windows will not let the addr2line beside gcc run, passes them over.
/// </summary>
/// <remarks>Each row builds its program up to four times - as it is, again to find the crash, the copy that prints, and the
/// copy with the check - so the rows run alone, after the other tests.</remarks>
[Collection(BuildsRunAlone.Name)]
public partial class CRootCauseLiveTests(ITestOutputHelper output) : IDisposable
{
    private readonly TempFolder _temp = new();

    public void Dispose()
    {
        _temp.Dispose();
        GC.SuppressFinalize(this);
    }

    /// <summary>What an address the program printed is written as here, as no two runs put the program's values at the same one.</summary>
    private const string AnyAddress = "<address>";

    [GeneratedRegex("0x[0-9a-f]+")]
    private static partial Regex PrintedAddress();

    /// <summary>The text with each address the copy printed written as <see cref="AnyAddress"/>.</summary>
    private static string WithoutAddresses(string text) => PrintedAddress().Replace(text, AnyAddress);

    /// <summary>
    /// The file, the program, the line it stopped on, the line the NULL came from, the finding's title, what it found (each
    /// address written as <see cref="AnyAddress"/>), why (split by |), what to do, and where the change starts and the lines
    /// it writes (split by |).
    /// </summary>
    public static IEnumerable<object[]> Programs =>
    [
        new object[] { "members.c", "#include <stdio.h>\n\nstruct member {\n    int id;\n    int age;\n};\n\nstruct member *find_member(struct member *members, int count, int id) {\n    for (int i = 0; i < count; i++) {\n        if (members[i].id == id) {\n            return &members[i];\n        }\n    }\n    return NULL;\n}\n\nint main(void) {\n    struct member members[] = {{1, 30}, {2, 40}};\n    struct member *found = find_member(members, 2, 3);\n    printf(\"Age: %d\\n\", found->age);\n    return 0;\n}\n",
            20, 19, "found is NULL on line 20 - it was made NULL on line 19",
            "The program stopped on line 20: it reads age from `found`, but `found` is NULL there. `found` became NULL on line 19: `struct member *found = find_member(members, 2, 3);`. `find_member` gave back NULL on line 14: `return NULL;`. It was called with members = <address>, count = 2 and id = 3. Line 11, `return &members[i];`, never ran in that call: the if on line 10, `if (members[i].id == id) {`, was checked twice and was never true.",
            "A copy of the program, printing a line wherever the NULL could come from, stopped on line 20 with the same access violation.|`found` was NULL when line 20 ran.|Line 19 was the last line to set `found` before line 20, and it set it to NULL.|`find_member`, called from line 19, ended on line 14, and what it gave back was NULL.|Line 11 did not run in that call.",
            "Decide what `find_member` should give back on line 14, and whether its callers expect NULL. Or check `found` is not NULL before line 20 uses it.",
            20, "    if (found != NULL) {|        printf(\"Age: %d\\n\", found->age);|    }" },
        new object[] { "param.c", "#include <stdio.h>\n\nstruct member {\n    int id;\n    int age;\n};\n\nvoid show_age(struct member *member) {\n    printf(\"Age: %d\\n\", member->age);\n}\n\nint main(void) {\n    struct member *nobody = NULL;\n    show_age(nobody);\n    return 0;\n}\n",
            9, 13, "member is NULL on line 9 - it was made NULL on line 13",
            "The program stopped on line 9: it reads age from `member`, but `member` is NULL there. `member` is a parameter of `show_age`, and the call on line 14, `show_age(nobody);`, gave it NULL. In `main`, `nobody` was set to NULL on line 13: `struct member *nobody = NULL;`.",
            "A copy of the program, printing a line wherever the NULL could come from, stopped on line 9 with the same access violation.|`member` was NULL when line 9 ran.|No line of `show_age` set `member` before line 9: it held what the call on line 14 gave it.|Line 13 was the last line of `main` to set `nobody` before the call on line 14, and it set it to NULL.",
            "Give `nobody` an address on line 13, or check `member` is not NULL before line 9 uses it.",
            9, "    if (member != NULL) {|        printf(\"Age: %d\\n\", member->age);|    }" },
        new object[] { "books.c", "#include <stdio.h>\n#include <string.h>\n\nstruct book {\n    char title[40];\n    int pages;\n};\n\nstruct book *find_book(struct book *books, int count, const char *title) {\n    struct book *found;\n    int index;\n    found = NULL;\n    for (index = 0; index < count; index++) {\n        if (strcmp(books[index].title, title) == 0)\n            found = &books[index];\n    }\n    return found;\n}\n\nint main(void) {\n    struct book books[2] = {{\"Dune\", 412}, {\"Emma\", 474}};\n    struct book *wanted;\n    wanted = find_book(books, 2, \"Ulysses\");\n    printf(\"Pages: %d\\n\", wanted->pages);\n    return 0;\n}\n",
            24, 23, "wanted is NULL on line 24 - it was made NULL on line 23",
            "The program stopped on line 24: it reads pages from `wanted`, but `wanted` is NULL there. `wanted` became NULL on line 23: `wanted = find_book(books, 2, \"Ulysses\");`. `find_book` gave back NULL on line 17: `return found;`. It was called with books = <address>, count = 2 and title = \"Ulysses\". `found` was set to NULL on line 12, `found = NULL;`, and nothing changed it after that in that call. Line 15, `found = &books[index];`, never ran in that call.",
            "A copy of the program, printing a line wherever the NULL could come from, stopped on line 24 with the same access violation.|`wanted` was NULL when line 24 ran.|Line 23 was the last line to set `wanted` before line 24, and it set it to NULL.|`find_book`, called from line 23, ended on line 17, and what it gave back was NULL.|Line 12 was the last line of `find_book` to set `found` in that call, and it set it to NULL.|Line 15 did not run in that call.",
            "Decide what `find_book` should give back on line 17, and whether its callers expect NULL. Or check `wanted` is not NULL before line 24 uses it.",
            24, "    if (wanted != NULL) {|        printf(\"Pages: %d\\n\", wanted->pages);|    }" },
        new object[] { "names.c", "#include <stdio.h>\n#include <string.h>\n\nint main(void) {\n    char line[] = \"Ann 30\";\n    char *comma = strchr(line, ',');\n    *comma = '\\0';\n    printf(\"Name: %s\\n\", line);\n    return 0;\n}\n",
            7, 6, "comma is NULL on line 7 - it was made NULL on line 6",
            "The program stopped on line 7: it writes where `comma` points, but `comma` is NULL there. `comma` became NULL on line 6: `char *comma = strchr(line, ',');`. strchr gives back NULL when the character it looks for is not there.",
            "A copy of the program, printing a line wherever the NULL could come from, stopped on line 7 with the same access violation.|`comma` was NULL when line 7 ran.|Line 6 was the last line to set `comma` before line 7, and it set it to NULL.",
            "Decide what the program should do when the character is not found, and check `comma` is not NULL before line 7 uses it.",
            7, "    if (comma != NULL) {|        *comma = '\\0';|    }" },
    ];

    [Theory]
    [MemberData(nameof(Programs))]
    public async Task TheNullIsFollowedBackToWhereItCameFrom(
        string fileName, string code, int crashLine, int introducedLine, string title, string found, string evidence, string whatToDo,
        int fixStart, string fixLines)
    {
        await CheckAndCompare(fileName, code, crashLine, introducedLine, title, found, evidence, whatToDo, fixStart, fixLines);
    }

    [Theory]
    [MemberData(nameof(Programs))]
    public async Task TheNullIsFollowedBackWithGccAlone(
        string fileName, string code, int crashLine, int introducedLine, string title, string found, string evidence, string whatToDo,
        int fixStart, string fixLines)
    {
        using var gccOnly = Toolchains.WithoutMsvc();
        await CheckAndCompare(fileName, code, crashLine, introducedLine, title, found, evidence, whatToDo, fixStart, fixLines);
    }

    [Theory]
    [MemberData(nameof(Decisions))]
    public async Task WhyTheLineRanIsShownWithWhatEachConditionRead(string fileName, string code, int crashLine, string why)
    {
        await CheckDecisions(fileName, code, crashLine, why);
    }

    [Theory]
    [MemberData(nameof(Decisions))]
    public async Task WhyTheLineRanIsShownWithGccAlone(string fileName, string code, int crashLine, string why)
    {
        using var gccOnly = Toolchains.WithoutMsvc();
        await CheckDecisions(fileName, code, crashLine, why);
    }

    /// <summary>
    /// The file, the program, the line it stopped on, and Why this line ran, a decision to a line as the report shows it - for
    /// a crash through NULL inside an else if, and a whole number divided by zero inside an if, which is no NULL to follow.
    /// </summary>
    public static IEnumerable<object[]> Decisions =>
    [
        new object[] { "branch.c", "#include <stdio.h>\n\nstruct member {\n    int id;\n    int age;\n};\n\nvoid describe(struct member *member, int age) {\n    if (age > 65) {\n        printf(\"Retired\\n\");\n    } else if (age > 18) {\n        printf(\"Adult: %d\\n\", member->age);\n    }\n}\n\nint main(void) {\n    struct member *nobody = NULL;\n    describe(nobody, 30);\n    return 0;\n}\n",
            12, "`if (age > 65)` on line 9 was false - `age` was `30`\n`else if (age > 18)` on line 11 was true - `age` was `30`" },
        new object[] { "average.c", "#include <stdio.h>\n\nint average(const int *marks, int count) {\n    int total = 0;\n    for (int i = 0; i < count; i++) {\n        total += marks[i];\n    }\n    if (count >= 0) {\n        return total / count;\n    }\n    return 0;\n}\n\nint main(void) {\n    int marks[] = {50, 60};\n    printf(\"%d\\n\", average(marks, 0));\n    return 0;\n}\n",
            9, "`if (count >= 0)` on line 8 was true - `count` was `0`" },
    ];

    /// <summary>
    /// C++ programs, followed as C's are, each as <see cref="Programs"/> gives them: a method written after its class that
    /// gave back nullptr, std::strchr, and a virtual method called through a pointer an array gave back. A C++ program's
    /// nullptr is said as NULL, as the copy prints both.
    /// </summary>
    public static IEnumerable<object[]> CppPrograms =>
    [
        new object[] { "team.cpp", "#include <cstdio>\n\nstruct Member {\n    int id;\n    int age;\n};\n\nclass Team {\npublic:\n    Member members[2] = { { 1, 36 }, { 2, 41 } };\n    Member *find(int id);\n};\n\nMember *Team::find(int id) {\n    for (int i = 0; i < 2; i++) {\n        if (members[i].id == id) {\n            return &members[i];\n        }\n    }\n    return nullptr;\n}\n\nint main() {\n    Team team;\n    Member *found = team.find(3);\n    std::printf(\"Age: %d\\n\", found->age);\n    return 0;\n}\n",
            26, 25, "found is NULL on line 26 - it was made NULL on line 25",
            "The program stopped on line 26: it reads age from `found`, but `found` is NULL there. `found` became NULL on line 25: `Member *found = team.find(3);`. `find` gave back NULL on line 20: `return nullptr;`. It was called with id = 3. Line 17, `return &members[i];`, never ran in that call: the if on line 16, `if (members[i].id == id) {`, was checked twice and was never true.",
            "A copy of the program, printing a line wherever the NULL could come from, stopped on line 26 with the same access violation.|`found` was NULL when line 26 ran.|Line 25 was the last line to set `found` before line 26, and it set it to NULL.|`find`, called from line 25, ended on line 20, and what it gave back was NULL.|Line 17 did not run in that call.",
            "Decide what `find` should give back on line 20, and whether its callers expect NULL. Or check `found` is not NULL before line 26 uses it.",
            26, "    if (found != nullptr) {|        std::printf(\"Age: %d\\n\", found->age);|    }" },
        new object[] { "names.cpp", "#include <cstdio>\n#include <cstring>\n\nint main() {\n    char line[] = \"Ann 30\";\n    char *comma = std::strchr(line, ',');\n    *comma = '\\0';\n    std::printf(\"Name: %s\\n\", line);\n    return 0;\n}\n",
            7, 6, "comma is NULL on line 7 - it was made NULL on line 6",
            "The program stopped on line 7: it writes where `comma` points, but `comma` is NULL there. `comma` became NULL on line 6: `char *comma = std::strchr(line, ',');`. strchr gives back NULL when the character it looks for is not there.",
            "A copy of the program, printing a line wherever the NULL could come from, stopped on line 7 with the same access violation.|`comma` was NULL when line 7 ran.|Line 6 was the last line to set `comma` before line 7, and it set it to NULL.",
            "Decide what the program should do when the character is not found, and check `comma` is not NULL before line 7 uses it.",
            7, "    if (comma != nullptr) {|        *comma = '\\0';|    }" },
        new object[] { "shelf.cpp", "#include <iostream>\n\nclass Book {\npublic:\n    int pages = 412;\n    virtual int length() const { return pages; }\n};\n\nBook *pick(Book *shelf[], int count, int at) {\n    if (at < count) {\n        return shelf[at];\n    }\n    return nullptr;\n}\n\nint main() {\n    Book dune;\n    Book *shelf[] = { &dune, nullptr };\n    Book *chosen = pick(shelf, 2, 1);\n    std::cout << chosen->length() << \"\\n\";\n    return 0;\n}\n",
            20, 19, "chosen is NULL on line 20 - it was made NULL on line 19",
            "The program stopped on line 20: it calls length on `chosen`, but `chosen` is NULL there. `chosen` became NULL on line 19: `Book *chosen = pick(shelf, 2, 1);`. `pick` gave back NULL on line 11: `return shelf[at];`. It was called with shelf = <address>, count = 2 and at = 1. Line 13, `return nullptr;`, never ran in that call.",
            "A copy of the program, printing a line wherever the NULL could come from, stopped on line 20 with the same access violation.|`chosen` was NULL when line 20 ran.|Line 19 was the last line to set `chosen` before line 20, and it set it to NULL.|`pick`, called from line 19, ended on line 11, and what it gave back was NULL.|Line 13 did not run in that call.",
            "Decide what `pick` should give back on line 11, and whether its callers expect NULL. Or check `chosen` is not NULL before line 20 uses it.",
            20, "    if (chosen != nullptr) {|        std::cout << chosen->length() << \"\\n\";|    }" },
    ];

    [Theory]
    [MemberData(nameof(CppPrograms))]
    public async Task ACppNullIsFollowedBackToWhereItCameFrom(
        string fileName, string code, int crashLine, int introducedLine, string title, string found, string evidence, string whatToDo,
        int fixStart, string fixLines)
    {
        await CheckAndCompare(fileName, code, crashLine, introducedLine, title, found, evidence, whatToDo, fixStart, fixLines);
    }

    [Theory]
    [MemberData(nameof(CppPrograms))]
    public async Task ACppNullIsFollowedBackWithGccAlone(
        string fileName, string code, int crashLine, int introducedLine, string title, string found, string evidence, string whatToDo,
        int fixStart, string fixLines)
    {
        using var gccOnly = Toolchains.WithoutMsvc();
        await CheckAndCompare(fileName, code, crashLine, introducedLine, title, found, evidence, whatToDo, fixStart, fixLines);
    }

    /// <summary>A C++ crash through nullptr inside an else if, as <see cref="Decisions"/> gives C's.</summary>
    public static IEnumerable<object[]> CppDecisions =>
    [
        new object[] { "branch.cpp", "#include <cstdio>\n\nstruct Member {\n    int id;\n    int age;\n};\n\nvoid describe(const Member *member, int age) {\n    if (age > 65) {\n        std::printf(\"Retired\\n\");\n    } else if (age > 18) {\n        std::printf(\"Adult: %d\\n\", member->age);\n    }\n}\n\nint main() {\n    const Member *nobody = nullptr;\n    describe(nobody, 30);\n    return 0;\n}\n",
            12, "`if (age > 65)` on line 9 was false - `age` was `30`\n`else if (age > 18)` on line 11 was true - `age` was `30`" },
    ];

    [Theory]
    [MemberData(nameof(CppDecisions))]
    public async Task WhyACppLineRanIsShownWithWhatEachConditionRead(string fileName, string code, int crashLine, string why)
    {
        using var gccOnly = Toolchains.WithoutMsvc();
        await CheckDecisions(fileName, code, crashLine, why);
    }

    /// <summary>Checks the program whole and compares the finding for where it stopped with the row.</summary>
    private async Task CheckAndCompare(
        string fileName, string code, int crashLine, int introducedLine, string title, string found, string evidence, string whatToDo,
        int fixStart, string fixLines)
    {
        if (await Checked(fileName, code) is not { } report) return;

        var stopped = report.Findings.SingleOrDefault(finding => finding.RootCause is not null);
        Assert.True(stopped is not null, $"no root cause among {string.Join(", ", report.Findings.Select(finding => finding.RuleId))}");
        foreach (var step in FindingLayout.Path(stopped!)) output.WriteLine($"{step.Depth} {FindingLayout.PathLine(step)}");

        var cause = stopped!.RootCause!;
        output.WriteLine($"title: {stopped.Title}");
        output.WriteLine($"found: {WithoutAddresses(stopped.Found)}");
        output.WriteLine($"evidence: {string.Join("|", cause.Evidence)}");
        output.WriteLine($"what to do: {cause.WhatToDo}");
        output.WriteLine($"fix: {stopped.Fix?.RuleId} {stopped.Fix?.StartLine} {string.Join("|", stopped.Fix?.NewLines ?? [])}");
        Assert.Equal(crashLine, stopped.Line);
        Assert.Equal(crashLine, cause.CrashLine);
        Assert.Equal(introducedLine, cause.IntroducedLine);
        Assert.Equal(title, stopped.Title);
        Assert.Equal(found, WithoutAddresses(stopped.Found));
        Assert.StartsWith(found, WithoutAddresses(stopped.Explanation));
        Assert.Equal(evidence.Split('|'), cause.Evidence);
        Assert.Equal(whatToDo, cause.WhatToDo);

        Assert.NotNull(stopped.Fix);
        Assert.Equal("c-null-guard", stopped.Fix!.RuleId);
        Assert.Equal(fixStart, stopped.Fix.StartLine);
        Assert.Equal(fixLines.Split('|'), stopped.Fix.NewLines);
        Assert.True(stopped.Verified.IsVerified, stopped.Verified.Summary);
        Assert.Null(stopped.CausedBy);

        Assert.Equal(code, File.ReadAllText(ProgramPath(fileName)));
    }

    /// <summary>Checks the program whole and compares Why this line ran, on the finding for where it stopped, with the row.</summary>
    private async Task CheckDecisions(string fileName, string code, int crashLine, string why)
    {
        if (await Checked(fileName, code) is not { } report) return;

        var stopped = report.Findings.FirstOrDefault(finding => finding.Branches.Count > 0);
        Assert.True(stopped is not null, $"no decisions among {string.Join(", ", report.Findings.Select(finding => finding.RuleId))}");

        var shown = FindingLayout.WhyThisLineRan(stopped!);
        foreach (var decision in shown) output.WriteLine(decision);
        Assert.Equal(crashLine, stopped!.Line);
        Assert.Equal(why.Split('\n'), shown);
        Assert.Equal(code, File.ReadAllText(ProgramPath(fileName)));
    }

    /// <summary>Where the row's program is written: a folder of its own, named for it.</summary>
    private string ProgramPath(string fileName) => Path.Combine(_temp.Path, Path.GetFileNameWithoutExtension(fileName), fileName);

    /// <summary>
    /// The program checked whole, as the window checks a file - or null, said why, when this computer cannot check it so: not
    /// Windows, no gcc, no addr2line beside it or one Windows will not let run, or a build of it Windows would not start.
    /// </summary>
    private async Task<CheckReport?> Checked(string fileName, string code)
    {
        var cpp = Core.Analysis.Dynamic.CNullOrigin.IsCpp(fileName);
        if (!OperatingSystem.IsWindows() || Toolchains.FindGnu(cpp) is not { Name: var builder } || builder != (cpp ? "g++" : "gcc"))
        {
            output.WriteLine($"Not run on this computer: {(cpp ? "g++ is not what builds C++" : "gcc is not what builds C")} here, or this is not Windows.");
            return null;
        }

        // The copy's crash is placed at its line by addr2line, which Smart App Control has refused here at times.
        if (NativeCrashReport.Addr2Line() is not { } addr2line)
        {
            output.WriteLine("Not run on this computer: there is no addr2line beside gcc.");
            return null;
        }

        if (ProgramAddresses.WhyWindowsRefuses(addr2line) is { } refused)
        {
            output.WriteLine($"Not run on this computer: {refused}");
            return null;
        }

        var written = ProgramPath(fileName);
        Directory.CreateDirectory(Path.GetDirectoryName(written)!);
        File.WriteAllText(written, code);

        var launch = TargetFactory.FromFile(written, LiveAllowance.For(written, TimeSpan.FromMinutes(3)));
        Assert.True(launch.Ok, launch.Problem);

        using var http = new FixFinderHttpClient();
        var report = await new ProgramChecker(http, new FixSourceRegistry()).CheckAsync(launch);
        foreach (var note in report.Notes) output.WriteLine($"note: {note}");
        foreach (var each in report.Findings)
            output.WriteLine($"[{each.RuleId}] {each.Line}: {each.Title} :: {each.Found} :: {each.Verified.Summary} :: {each.Fix?.RuleId} {each.Fix?.StartLine} {string.Join("|", each.Fix?.NewLines ?? [])}");

        return report.Notes.Any(ApplicationControl.Refused) ? null : report;
    }
}
