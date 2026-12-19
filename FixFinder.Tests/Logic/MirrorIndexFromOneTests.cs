using FixFinder.Core.LocalFixes;
using FixFinder.Core.Logic;

namespace FixFinder.Tests;

/// <summary>
/// The other end of a list or text counted one short in Lua and Fortran, whose positions start at 1: #word - i where #word - i + 1
/// is meant, with the change that adds the 1; and programs near the mistake but not it, which are left alone. Each row is
/// what the check gave for the program when these were written, and what each program printed here with Lua 5.4.6 and with
/// gfortran 13.2 building it as Axiom does is written beside it.
/// </summary>
public class MirrorIndexFromOneTests : IDisposable
{
    private readonly TempFolder _temp = new();

    public void Dispose()
    {
        _temp.Dispose();
        GC.SuppressFinalize(this);
    }

    private IReadOnlyList<LogicFinding> Found(string fileName, string code, string check)
    {
        var folder = Path.Combine(_temp.Path, Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, fileName);
        File.WriteAllText(path, code);
        return LogicPatterns.Scan(SourceFile.Read(path)!).Where(finding => finding.PatternId == check).ToList();
    }

    /// <summary>The file, the program, the check, the line it is said of, and the line the change writes.</summary>
    public static TheoryData<string, string, string, int, string> Mistakes => new()
    {
        // Prints false; with the change, true.
        { "palindrome.lua", "local word = \"level\"\nlocal same = true\nfor i = 1, #word do\n  if word:sub(i, i) ~= word:sub(#word - i, #word - i) then\n    same = false\n  end\nend\nprint(same)\n",
            "logic-lua-mirror-index", 4, "  if word:sub(i, i) ~= word:sub(#word - i + 1, #word - i + 1) then" },

        // Prints 2 1, table.concat stopping at the nil read at position 0; with the change, 3 2 1.
        { "reverse.lua", "local values = {1, 2, 3}\nlocal reversed = {}\nfor i, value in ipairs(values) do\n  reversed[i] = values[#values - i]\nend\nprint(table.concat(reversed, \" \"))\n",
            "logic-lua-mirror-index", 4, "  reversed[i] = values[#values - i + 1]" },

        // Stops halfway, so never reads position 0, but sets the letter at i beside the one at n - i. Prints false; with the change, true.
        { "halfway.lua", "local word = \"racecar\"\nlocal n = #word\nlocal same = true\nfor i = 1, n // 2 do\n  if string.sub(word, i, i) ~= string.sub(word, n - i, n - i) then\n    same = false\n  end\nend\nprint(same)\n",
            "logic-lua-mirror-index", 5, "  if string.sub(word, i, i) ~= string.sub(word, n - i + 1, n - i + 1) then" },

        // Prints F; with the change, T.
        { "palindrome.f90", "program palindrome\n  implicit none\n  character(len=5) :: word = 'level'\n  logical :: same\n  integer :: i\n  same = .true.\n  do i = 1, len(word)\n    if (word(i:i) /= word(len(word) - i:len(word) - i)) then\n      same = .false.\n    end if\n  end do\n  print *, same\nend program palindrome\n",
            "logic-fortran-mirror-index", 8, "    if (word(i:i) /= word(len(word) - i + 1:len(word) - i + 1)) then" },

        // Stops at line 6: "Index '0' of dimension 1 of array 'values' below lower bound of 1"; with the change, prints 3 2 1.
        { "reverse.f90", "program reverse\n  implicit none\n  integer :: values(3) = [1, 2, 3]\n  integer :: reversed(3), i\n  do i = 1, size(values)\n    reversed(i) = values(size(values) - i)\n  end do\n  print *, reversed\nend program reverse\n",
            "logic-fortran-mirror-index", 6, "    reversed(i) = values(size(values) - i + 1)" },

        // The same in capitals, through a name holding the length: stops at line 7 as above; with the change, prints 3 2 1.
        { "upper.f90", "PROGRAM REVERSE\n  IMPLICIT NONE\n  INTEGER :: VALUES(3) = [1, 2, 3]\n  INTEGER :: REVERSED(3), I, N\n  N = SIZE(VALUES)\n  DO I = 1, N\n    REVERSED(I) = VALUES(N - I)\n  END DO\n  PRINT *, REVERSED\nEND PROGRAM REVERSE\n",
            "logic-fortran-mirror-index", 7, "    REVERSED(I) = VALUES(N - I + 1)" },

        // Prints 98 97, table.concat stopping at the nil left by word:byte(0), which gives back nothing; with the change, 99 98 97.
        { "bytes.lua", "local word = \"abc\"\nlocal codes = {}\nfor i = 1, #word do\n  codes[i] = word:byte(#word - i)\nend\nprint(table.concat(codes, \" \"))\n",
            "logic-lua-mirror-index", 4, "  codes[i] = word:byte(#word - i + 1)" },

        // Stops at line 6 as reverse.f90 does; with the change, prints 3 2 1.
        { "concurrent.f90", "program reverse\n  implicit none\n  integer :: values(3) = [1, 2, 3]\n  integer :: reversed(3), i\n  do concurrent (i = 1:size(values))\n    reversed(i) = values(size(values) - i)\n  end do\n  print *, reversed\nend program reverse\n",
            "logic-fortran-mirror-index", 6, "    reversed(i) = values(size(values) - i + 1)" },

        // The loop and the item on one line: stops at line 5 as reverse.f90 does; with the change, prints 3 2 1.
        { "forall.f90", "program reverse\n  implicit none\n  integer :: values(3) = [1, 2, 3]\n  integer :: reversed(3), i\n  forall (i = 1:size(values)) reversed(i) = values(size(values) - i)\n  print *, reversed\nend program reverse\n",
            "logic-fortran-mirror-index", 5, "  forall (i = 1:size(values)) reversed(i) = values(size(values) - i + 1)" },
    };

    [Theory]
    [MemberData(nameof(Mistakes))]
    public void TheOtherEndCountedOneShortIsFoundWithTheOneAdded(string fileName, string code, string check, int line, string changed)
    {
        var found = Assert.Single(Found(fileName, code, check));

        Assert.Equal(line, found.Line);
        Assert.Equal(line, found.Fix!.StartLine);
        Assert.Equal(1, found.Fix.RemoveCount);
        Assert.Equal([changed], found.Fix.NewLines);
        Assert.Contains("positions run from 1 to the length", found.Message);
    }

    [Theory]
    [MemberData(nameof(Mistakes))]
    public void OnceTheOneIsAddedTheCheckFindsNothing(string fileName, string code, string check, int line, string changed)
    {
        var lines = code.TrimEnd('\n').Split('\n');
        lines[line - 1] = changed;

        Assert.Empty(Found(fileName, string.Join("\n", lines) + "\n", check));
    }

    /// <summary>
    /// A loop running to the length reads position 0 on its last pass, and is told so; one stopping halfway never gets there,
    /// and is told only that each pass is one short.
    /// </summary>
    [Fact]
    public void PositionZeroIsNamedOnlyWhenTheLoopReachesIt()
    {
        var (_, reverseCode, reverseCheck, _, _) = MistakeIn("reverse.lua");
        var (_, halfwayCode, halfwayCheck, _, _) = MistakeIn("halfway.lua");

        Assert.Contains("when `i` reaches the length it is 0, before the first", Assert.Single(Found("reverse.lua", reverseCode, reverseCheck)).Message);
        Assert.DoesNotContain("before the first", Assert.Single(Found("halfway.lua", halfwayCode, halfwayCheck)).Message);
    }

    private static (string FileName, string Code, string Check, int Line, string Changed) MistakeIn(string fileName)
    {
        var row = Mistakes.Single(row => (string)row[0] == fileName);
        return ((string)row[0], (string)row[1], (string)row[2], (int)row[3], (string)row[4]);
    }

    /// <summary>
    /// Programs near the mistake but not it, each printing what it means to: in Lua, a loop counting from 0 (3 2 1); a loop
    /// stopping short of the length, which never reads position 0 and sets nothing beside the item at i (2 1); a table with a
    /// position 0, where letters[#letters - i] does match letters[i] (true); and word:sub(#word - i), the end of the text from
    /// there, not one letter (el vel evel level level). In Fortran, an array declared from 0 (3 2 1) and a loop counting from 0 (3 2 1).
    /// </summary>
    [Theory]
    [InlineData("from0.lua", "local values = {1, 2, 3}\nfor i = 0, #values - 1 do\n  print(values[#values - i])\nend\n", "logic-lua-mirror-index")]
    [InlineData("short.lua", "local values = {1, 2, 3}\nfor i = 1, #values - 1 do\n  print(values[#values - i])\nend\n", "logic-lua-mirror-index")]
    [InlineData("zero.lua", "local letters = {[0] = \"l\", \"e\", \"v\", \"e\", \"l\"}\nlocal same = true\nfor i = 1, #letters do\n  if letters[i] ~= letters[#letters - i] then\n    same = false\n  end\nend\nprint(same)\n", "logic-lua-mirror-index")]
    [InlineData("suffix.lua", "local word = \"level\"\nfor i = 1, #word do\n  print(word:sub(#word - i))\nend\n", "logic-lua-mirror-index")]
    [InlineData("zero.f90", "program reverse\n  implicit none\n  integer :: values(0:2) = [1, 2, 3]\n  integer :: i\n  do i = 1, size(values)\n    print *, values(size(values) - i)\n  end do\nend program reverse\n", "logic-fortran-mirror-index")]
    [InlineData("from0.f90", "program reverse\n  implicit none\n  integer :: values(3) = [1, 2, 3]\n  integer :: i\n  do i = 0, size(values) - 1\n    print *, values(size(values) - i)\n  end do\nend program reverse\n", "logic-fortran-mirror-index")]
    public void WhatCountsTheOtherEndRightIsLeftAlone(string fileName, string code, string check)
    {
        Assert.Empty(Found(fileName, code, check));
    }
}
