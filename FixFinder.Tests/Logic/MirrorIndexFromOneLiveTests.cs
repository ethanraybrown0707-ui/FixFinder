using FixFinder.Core;
using FixFinder.Core.Checking;
using FixFinder.Core.Execution;
using FixFinder.Core.Http;
using FixFinder.Core.Logic;
using FixFinder.Core.Sources;
using Xunit.Abstractions;

namespace FixFinder.Tests;

/// <summary>
/// Lua and Fortran programs counting the other end one short, run with what they should print: the change the check offers
/// is proved by a copy with it, which prints it. What each printed here, before and after, with Lua 5.4.6 and with gfortran
/// 13.2 building it as Axiom does, is written beside it. A language this computer cannot run is passed over, and a copy
/// Windows would not let start is not asked to be proved.
/// </summary>
/// <remarks>Each check runs the program and copies of it, so the rows run alone, after the other tests.</remarks>
[Collection(BuildsRunAlone.Name)]
public class MirrorIndexFromOneLiveTests(ITestOutputHelper output) : IDisposable
{
    private readonly TempFolder _temp = new();

    public void Dispose()
    {
        _temp.Dispose();
        GC.SuppressFinalize(this);
    }

    /// <summary>The file, the program, what it should print, the check, the line the change is on, and what the change makes of it.</summary>
    public static TheoryData<string, string, string, string, int, string> Programs => new()
    {
        // Prints false.
        { "palindrome.lua", "local word = \"level\"\nlocal same = true\nfor i = 1, #word do\n  if word:sub(i, i) ~= word:sub(#word - i, #word - i) then\n    same = false\n  end\nend\nprint(same)\n",
            "true\n", "logic-lua-mirror-index", 4, "  if word:sub(i, i) ~= word:sub(#word - i + 1, #word - i + 1) then" },

        // Prints 2 1.
        { "reverse.lua", "local values = {1, 2, 3}\nlocal reversed = {}\nfor i, value in ipairs(values) do\n  reversed[i] = values[#values - i]\nend\nprint(table.concat(reversed, \" \"))\n",
            "3 2 1\n", "logic-lua-mirror-index", 4, "  reversed[i] = values[#values - i + 1]" },

        // Prints F.
        { "palindrome.f90", "program palindrome\n  implicit none\n  character(len=5) :: word = 'level'\n  logical :: same\n  integer :: i\n  same = .true.\n  do i = 1, len(word)\n    if (word(i:i) /= word(len(word) - i:len(word) - i)) then\n      same = .false.\n    end if\n  end do\n  print *, same\nend program palindrome\n",
            " T\n", "logic-fortran-mirror-index", 8, "    if (word(i:i) /= word(len(word) - i + 1:len(word) - i + 1)) then" },

        // Stops at line 6: "Index '0' of dimension 1 of array 'values' below lower bound of 1".
        { "reverse.f90", "program reverse\n  implicit none\n  integer :: values(3) = [1, 2, 3]\n  integer :: reversed(3), i\n  do i = 1, size(values)\n    reversed(i) = values(size(values) - i)\n  end do\n  print *, reversed\nend program reverse\n",
            "           3           2           1\n", "logic-fortran-mirror-index", 6, "    reversed(i) = values(size(values) - i + 1)" },
    };

    [Theory]
    [MemberData(nameof(Programs))]
    public async Task TheChangeMakesItPrintWhatItShould(string fileName, string code, string expected, string check, int line, string changedTo)
    {
        var program = Path.Combine(_temp.Path, fileName);
        File.WriteAllText(program, code);

        var launch = TargetFactory.FromFile(program, LiveAllowance.For(program, TimeSpan.FromMinutes(3)));
        if (!launch.Ok)
        {
            output.WriteLine($"Not run on this computer: {launch.Problem}");
            return;
        }

        using var http = new FixFinderHttpClient();
        var report = await new ProgramChecker(http, new FixSourceRegistry())
        {
            Language = CodeLanguage.Of(program) ?? CodeLanguage.Any,
            Expected = ExpectedBehaviour.From([new ExpectedRun(null, expected)], ""),
        }.CheckAsync(launch);
        foreach (var each in report.Findings)
            output.WriteLine($"[{each.RuleId}] {each.Line}: {each.Title} :: {string.Join("|", each.Fix?.NewLines ?? [])} :: {each.Verified.Summary}");

        if (report.Notes.Any(ApplicationControl.Refused) || report.Findings.Any(finding => ApplicationControl.Refused(finding.Verified.Summary)))
        {
            output.WriteLine("Windows did not let the program start here, so the change could not be proved.");
            return;
        }

        var kept = report.Findings.SingleOrDefault(finding => finding.Fix?.RuleId == check);
        Assert.True(kept is not null, $"no {check} among {string.Join(", ", report.Findings.Select(finding => finding.RuleId))}");
        Assert.Equal(line, kept!.Fix!.StartLine);
        Assert.Equal([changedTo], kept.Fix.NewLines);
        Assert.True(kept.Verified.IsVerified, kept.Verified.Summary);

        Assert.Equal(code, File.ReadAllText(program));
    }
}
