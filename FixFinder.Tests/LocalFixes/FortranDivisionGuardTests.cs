using FixFinder.Core.LocalFixes;
using FixFinder.Core.Parsing;

namespace FixFinder.Tests;

/// <summary>
/// A Fortran program stopped with SIGFPE at a line that divides a whole number: the statement put inside an if that uses 0
/// in the division's place when the divisor is zero - and left alone when the line is not one statement that divides once.
/// </summary>
public class FortranDivisionGuardTests : IDisposable
{
    private readonly TempFolder _temp = new();

    public void Dispose()
    {
        _temp.Dispose();
        GC.SuppressFinalize(this);
    }

    /// <summary>The change offered for a program whose fourth line is <paramref name="line"/>, stopped there with <paramref name="stoppedWith"/>.</summary>
    private LocalFix? Fix(string line, string stoppedWith = "SIGFPE", string lineAbove = "  integer :: total, count")
    {
        var path = Path.Combine(_temp.Path, "main.f90");
        File.WriteAllText(path, string.Join("\n", "program marks", "  implicit none", lineAbove, line, "end program marks") + "\n");

        var error = new ParsedError
        {
            LanguageId = "fortran", Confidence = 90, RawText = "", FirstLineSequence = 0, ExceptionType = stoppedWith,
            Message = "Floating-point exception - erroneous arithmetic operation.",
            Frames = [new ErrorFrame { Order = 0, File = path, Line = 4, RawLine = "#7  0x4000171d", Origin = FrameOrigin.FirstParty }],
        };

        return LocalFixEngine.Rules.Single(rule => rule.Id == "fortran-division-guard").Propose(new LocalFixContext { Error = error, SourceRoot = _temp.Path });
    }

    [Theory]
    [InlineData("  average = total / count", "count", "average = 0")]
    [InlineData("  print *, 'Average:', total / count", "count", "print *, 'Average:', 0")]
    [InlineData("  percent = part * 100 / whole", "whole", "percent = 0")]
    [InlineData("  print *, 'Average:', sum(marks) / size(marks)", "size(marks)", "print *, 'Average:', 0")]
    [InlineData("  call show(-total / count)", "count", "call show(0)")]
    [InlineData("  share = (total - kept) / (count - 1)", "(count - 1)", "share = 0")]
    [InlineData("  ratio = shop%total / shop%items(2)%count", "shop%items(2)%count", "ratio = 0")]
    [InlineData("  values = (/ total / count, 2 /)", "count", "values = (/ 0, 2 /)")]
    [InlineData("  write (*, '(i0)') total / count", "count", "write (*, '(i0)') 0")]
    public void TheStatementRunsWithZeroInTheDivisionsPlaceWhenTheDivisorIsZero(string line, string divisor, string withZero)
    {
        var fix = Fix(line);

        Assert.NotNull(fix);
        Assert.Equal(4, fix.StartLine);
        Assert.Equal(1, fix.RemoveCount);
        Assert.Equal([$"  if ({divisor} == 0) then", "    " + withZero, "  else", "    " + line.TrimStart(), "  end if"], fix.NewLines);
    }

    [Fact]
    public void AStatementsCommentStaysOnlyWithTheStatementAsItWas()
    {
        var fix = Fix("  average = total / count  ! the mean");

        Assert.Equal(["  if (count == 0) then", "    average = 0", "  else", "    average = total / count  ! the mean", "  end if"], fix?.NewLines);
    }

    [Theory]
    // More than one division, and none.
    [InlineData("  print *, 'Average:', total / count, total / other")]
    [InlineData("  name = first // ' ' // last")]
    [InlineData("  print *, 'a/b'")]
    [InlineData("  same = total /= count")]
    // A remainder, which stops the program the same way.
    [InlineData("  left = mod(total, count) + total / count")]
    // A number written out, and a power, as the divisor.
    [InlineData("  average = total / 2")]
    [InlineData("  scaled = total / base ** bits")]
    // Not a whole statement: an if on one line, and a statement carried on to the next line.
    [InlineData("  if (count > 0) average = total / count")]
    [InlineData("  average = total / &")]
    public void ALineThatIsNotOneStatementDividingOnceIsLeftAlone(string line) => Assert.Null(Fix(line));

    [Fact]
    public void ALineCarryingOnTheStatementAboveIsLeftAlone() =>
        Assert.Null(Fix("  print *, total / count", lineAbove: "  print *, 'Average:', &"));

    [Fact]
    public void AnotherSignalIsLeftAlone() => Assert.Null(Fix("  average = total / count", stoppedWith: "SIGSEGV"));
}
