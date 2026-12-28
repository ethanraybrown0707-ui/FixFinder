using FixFinder.Core.Analysis.Profiling;
using FixFinder.Core.Execution;

namespace FixFinder.Tests;

/// <summary>
/// What Axiom leaves in the computer's temp folder: what a run that was ended left there is cleared once it is a day old, and
/// nothing else is; a folder kept for as long as Axiom is open is deleted when it is let go of; and what the folders hold, and
/// what the programs Axiom starts read and write, is measured.
/// </summary>
public class AxiomsTempFoldersTests : IDisposable
{
    private static readonly DateTime Now = new(2026, 12, 28, 12, 0, 0, DateTimeKind.Utc);

    private readonly TempFolder _temp = new();

    public void Dispose()
    {
        _temp.Dispose();
        GC.SuppressFinalize(this);
    }

    private string Folder(string name, TimeSpan old)
    {
        var folder = Path.Combine(_temp.Path, name);
        Directory.CreateDirectory(Path.Combine(folder, "out"));
        File.WriteAllText(Path.Combine(folder, "out", "Shop.class"), "made");
        Directory.SetCreationTimeUtc(folder, Now - old);
        Directory.SetLastWriteTimeUtc(folder, Now - old);
        return folder;
    }

    private string Written(string name, TimeSpan old)
    {
        var file = Path.Combine(_temp.Path, name);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, "made");
        File.SetCreationTimeUtc(file, Now - old);
        File.SetLastWriteTimeUtc(file, Now - old);
        return file;
    }

    [Theory]
    [InlineData(@"FixFinder-check\one-type-ed528c28706a")]
    [InlineData(@"FixFinder-check\8f4654b3912b")]
    [InlineData(@"FixFinder-check\csharp-8f4654b3912b")]
    [InlineData(@"FixFinder-run\8f4654b3912b")]
    [InlineData(@"FixFinder-analysis\parts-0b275877cec549999f35a141876717fb")]
    [InlineData("axiom-browser-0b275877cec549999f35a141876717fb")]
    public void AFolderUsedOnceAndLeftForADayIsCleared(string name)
    {
        var left = Folder(name, TimeSpan.FromDays(2));

        Assert.Equal([left], AxiomsTempFolders.ClearLeftBehind(_temp.Path, Now));
        Assert.False(Directory.Exists(left));
    }

    [Theory]
    [InlineData(@"FixFinder-check\javac-25.0.1")]
    [InlineData(@"FixFinder-analysis\java-ast-8f4654b3912b")]
    [InlineData(@"FixFinder-analysis\go-ast-8f4654b3912b-go1.25.1")]
    [InlineData(@"FixFinder-notebooks\8f4654b3912b")]
    [InlineData(@"FixFinder-pasted\8f4654b3912b")]
    [InlineData(@"Somebody-elses\8f4654b3912b")]
    [InlineData("8f4654b3912b")]
    public void WhatIsKeptForEveryCheckOrIsNotAxiomsIsLeftAlone(string name)
    {
        var kept = Folder(name, TimeSpan.FromDays(400));

        Assert.Empty(AxiomsTempFolders.ClearLeftBehind(_temp.Path, Now));
        Assert.True(Directory.Exists(kept));
    }

    [Fact]
    public void AFolderACheckMayStillBeUsingIsLeftAlone()
    {
        var recent = Folder(@"FixFinder-check\8f4654b3912b", TimeSpan.FromHours(5));

        Assert.Empty(AxiomsTempFolders.ClearLeftBehind(_temp.Path, Now));
        Assert.True(Directory.Exists(recent));
    }

    [Fact]
    public void AFileUsedOnceIsClearedAndOneKeptIsNot()
    {
        var parsed = Written(@"FixFinder-analysis\java-ast-0b275877cec549999f35a141876717fb.json", TimeSpan.FromDays(2));
        var script = Written(@"FixFinder-analysis\python_ast_8f4654b3912b.py", TimeSpan.FromDays(2));

        Assert.Equal([parsed], AxiomsTempFolders.ClearLeftBehind(_temp.Path, Now));
        Assert.False(File.Exists(parsed));
        Assert.True(File.Exists(script));
    }

    /// <summary>A folder an Axiom left open for days still compiles against is held by it, whatever its age, until it lets go.</summary>
    [Fact]
    public void AFolderHeldByAnAxiomStillOpenIsLeftUntilItLetsGo()
    {
        var held = Folder(@"FixFinder-check\one-type-ed528c28706a", TimeSpan.Zero);
        AxiomsTempFolders.Hold(held);
        Directory.SetCreationTimeUtc(held, Now - TimeSpan.FromDays(9));
        Directory.SetLastWriteTimeUtc(held, Now - TimeSpan.FromDays(9));

        Assert.Empty(AxiomsTempFolders.ClearLeftBehind(_temp.Path, Now));
        Assert.True(File.Exists(Path.Combine(held, "out", "Shop.class")));

        AxiomsTempFolders.LetGo(held);
        Assert.False(Directory.Exists(held));
    }

    [Fact]
    public void WhatAxiomsFoldersHoldIsCountedAndNothingElseIs()
    {
        Written(@"FixFinder-check\8f4654b3912b\Shop.java", TimeSpan.Zero);
        Written(@"axiom-browser-0b275877cec549999f35a141876717fb\Default\Cache", TimeSpan.Zero);
        Written(@"Somebody-elses\Shop.java", TimeSpan.Zero);

        Assert.Equal(8, AxiomsTempFolders.BytesIn(_temp.Path));
    }

    /// <summary>What a program Axiom runs writes is counted for the programs Axiom started, and said in the profile beside Axiom's own.</summary>
    [Fact]
    public async Task WhatAProgramAxiomRunsWritesIsMeasured()
    {
        if (!OperatingSystem.IsWindows() || TargetFactory.FindOnPath("python") is not { } python) return;

        const int written = 3 * 1024 * 1024;
        var program = Path.Combine(_temp.Path, "writes.py");
        await File.WriteAllTextAsync(program, $"with open(__file__ + '.out', 'wb') as made:\n    made.write(b'x' * {written})\n");

        var clock = StageClock.Start();
        var run = await new TargetRunner().RunAsync(new TargetSpec { ExecutablePath = python, Arguments = $"\"{program}\"", WorkingDirectory = _temp.Path }, CancellationToken.None);
        var profile = clock.Finish();

        Assert.Equal(0, run.ExitCode);
        Assert.InRange(profile.BytesWrittenByPrograms ?? 0, written, long.MaxValue);
        Assert.Contains(profile.Said(), line => line.StartsWith("Read and written, files and what passed between programs together: ", StringComparison.Ordinal) && line.Contains("the programs it started"));

        // The folders are counted beside the check, which can end first, and are not counted when they hold very many files.
        var temporary = Assert.Single(profile.Said(), line => line.StartsWith("Temporary files: ", StringComparison.Ordinal));
        Assert.StartsWith(profile.MostTemporaryBytes is null
            ? "Temporary files: not measured, as Axiom's folders in the temp folder were not counted before the check ended, or hold more than 50,000 files."
            : "Temporary files: Axiom's folders in the temp folder held at most ", temporary, StringComparison.Ordinal);
    }
}
