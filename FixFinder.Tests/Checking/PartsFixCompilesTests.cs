using FixFinder.Core.Checking;

namespace FixFinder.Tests.Checking;

/// <summary>
/// The note a file read in parts is reported with says how its fixes were shown to compile - by compiling only the type each
/// is in, or in a copy of the whole file - as they were counted, and nothing when none was compiled.
/// </summary>
public class PartsFixCompilesTests
{
    private static ProgramChecker.PartsFixCompiles Counted(int byItsTypeAlone, int inAWholeCopy)
    {
        var counted = new ProgramChecker.PartsFixCompiles();
        for (var each = 0; each < byItsTypeAlone; each++) counted.CountedByItsTypeAlone();
        for (var each = 0; each < inAWholeCopy; each++) counted.CountedInAWholeCopy();
        return counted;
    }

    [Fact]
    public void NothingIsSaidWhenNoFixWasCompiled() => Assert.Equal("", Counted(0, 0).Said(4));

    [Fact]
    public void EachWayIsSaidWithItsCount()
    {
        Assert.Equal("; 5 fixes were compiled, up to 4 at once, each in a copy of the whole file", Counted(0, 5).Said(4));
        Assert.Equal("; 1 fix was compiled, up to 1 at once, each in a copy of the whole file", Counted(0, 1).Said(1));
        Assert.Equal("; 70 fixes were compiled, up to 4 at once, each by compiling only the type it is in, against the rest of the file compiled once",
            Counted(70, 0).Said(4));
        Assert.Equal("; 75 fixes were compiled, up to 4 at once: 70 by compiling only the type each is in, against the rest of the file " +
                     "compiled once, and 5 in a copy of the whole file", Counted(70, 5).Said(4));
        Assert.Equal("; 2 fixes were compiled, up to 2 at once: 1 by compiling only the type it is in, against the rest of the file " +
                     "compiled once, and 1 in a copy of the whole file", Counted(1, 1).Said(2));
    }

    [Fact]
    public void CountsMadeSideBySideAreAllKept()
    {
        var counted = new ProgramChecker.PartsFixCompiles();
        Parallel.For(0, 400, each =>
        {
            if (each % 4 == 0) counted.CountedInAWholeCopy();
            else counted.CountedByItsTypeAlone();
        });

        Assert.Equal("; 400 fixes were compiled, up to 4 at once: 300 by compiling only the type each is in, against the rest of the " +
                     "file compiled once, and 100 in a copy of the whole file", counted.Said(4));
    }
}
