using FixFinder.Core.Execution;

namespace FixFinder.Tests;

/// <summary>
/// The scripts of Axiom's that the programs it starts read from a file - the checks PowerShell, Elixir and Node.js are given, the
/// one kept running to take TypeScript's types out, the test launchers, the notebook runner and Erlang's starting module - are
/// written to the temp folder the first time they are needed. Every one of the threads that need a script at once is told where
/// it is only once the whole of it is there, and none of them fails for another writing it too: on a fresh computer, such as
/// each run of CI, the tests that read TypeScript first all need the script at once. A script that cannot be written at all
/// costs the check that needed it, with the error's own words, and nothing else: naming a language writes nothing.
/// </summary>
public class TempScriptsTests
{
    /// <summary>
    /// Eight threads need a script no one has written yet, all at once - a long one, so that writing it takes long enough for
    /// the others to find it half written: each reads back the whole of it, and none of them fails.
    /// </summary>
    [Fact]
    public void AScriptManyNeedAtOnceIsWholeForEachOfThem()
    {
        const int needingItAtOnce = 8;
        var source = $"// {Guid.NewGuid():N}\n" + string.Concat(Enumerable.Repeat("const total = 0;\n", 300_000));
        var keptAt = TempScripts.PathOf("FixFinder-tests", "fixfinder_script_written_test", source, ".cjs");
        using var startTogether = new Barrier(needingItAtOnce);
        var toldWhere = new string?[needingItAtOnce];
        var readBack = new string?[needingItAtOnce];
        var failures = new Exception?[needingItAtOnce];
        var needers = Enumerable.Range(0, needingItAtOnce).Select(needer => new Thread(() =>
        {
            startTogether.SignalAndWait();
            try
            {
                toldWhere[needer] = TempScripts.Written(keptAt, source);
                readBack[needer] = File.ReadAllText(toldWhere[needer]!);
            }
            catch (Exception ex)
            {
                failures[needer] = ex;
            }
        })).ToList();

        try
        {
            needers.ForEach(needer => needer.Start());
            needers.ForEach(needer => needer.Join());

            Assert.All(failures, failure => Assert.True(failure is null, $"{failure?.GetType().Name}: {failure?.Message}"));
            Assert.All(readBack, read => Assert.True(read == source, $"read back {read?.Length} of the script's {source.Length} characters"));
        }
        finally
        {
            foreach (var written in toldWhere.OfType<string>().Distinct()) File.Delete(written);
        }
    }

    /// <summary>
    /// A file stands where a script's folder goes, so the script cannot be written: Axiom is told why, in the error's own words,
    /// and nothing is thrown.
    /// </summary>
    [Fact]
    public void AScriptThatCannotBeWrittenSaysWhyAndThrowsNothing()
    {
        var standingInTheWay = FileWhereAFolderGoes();
        try
        {
            var whyNotWritten = TempScripts.WhyNotWritten(Path.Combine(standingInTheWay, "check.ps1"), "param([string]$Path)");

            Assert.NotNull(whyNotWritten);
            Assert.Contains(standingInTheWay, whyNotWritten);
        }
        finally
        {
            File.Delete(standingInTheWay);
        }
    }

    /// <summary>
    /// PowerShell, given a check script that cannot be written, is not checked - CheckOf gives no check, where with its own
    /// script it gives one - and says why, rather than throwing out of the check of the whole program.
    /// </summary>
    [FactOnWindows("PowerShell programs are checked by the PowerShell that is a part of it")]
    public void ALanguageWhoseCheckScriptCannotBeWrittenGetsNoCheck()
    {
        Assert.NotNull(ScriptLanguages.CheckerOf(ScriptLanguages.PowerShell));
        var standingInTheWay = FileWhereAFolderGoes();
        try
        {
            var blockedPowerShell = ScriptLanguages.PowerShell with
            {
                CheckScript = (Path.Combine(standingInTheWay, "parse.ps1"), PowerShellCheck.Script.Source),
            };

            Assert.NotNull(ScriptLanguages.WhyCheckScriptNotWritten(blockedPowerShell));
            Assert.Null(ScriptLanguages.CheckOf(blockedPowerShell, "marks.ps1", TimeSpan.FromSeconds(10)));
            Assert.NotNull(ScriptLanguages.CheckOf(ScriptLanguages.PowerShell, "marks.ps1", TimeSpan.FromSeconds(10)));
        }
        finally
        {
            File.Delete(standingInTheWay);
        }
    }

    /// <summary>
    /// A check script no one has written yet is written by the check that needs it, whole, where its arguments say it is.
    /// </summary>
    [Fact]
    public void ACheckScriptNotYetWrittenIsWrittenByTheCheckThatNeedsIt()
    {
        var folder = Path.Combine(Path.GetTempPath(), "FixFinder-tests", $"not_yet_written_{Guid.NewGuid():N}");
        var freshElixir = ScriptLanguages.Elixir with { CheckScript = (Path.Combine(folder, "compile.exs"), ElixirCheck.Script.Source) };
        try
        {
            Assert.False(File.Exists(freshElixir.CheckScript!.Value.File));

            Assert.Null(ScriptLanguages.WhyCheckScriptNotWritten(freshElixir));
            Assert.Equal(ElixirCheck.Script.Source, File.ReadAllText(freshElixir.CheckScript!.Value.File));
        }
        finally
        {
            if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
        }
    }

    /// <summary>
    /// Each language checked through a script of Axiom's - PowerShell, Elixir and TypeScript - gives its checker the very file
    /// the check writes, in the temp folder; the languages checked by their own programs alone have none.
    /// </summary>
    [Fact]
    public void EachCheckScriptIsTheFileItsCheckerIsGiven()
    {
        var checkedThroughAScript = ScriptLanguages.All.Where(language => language.CheckScript is not null).Select(language => language.Name);
        Assert.Equal(["PowerShell", "Elixir", "TypeScript"], checkedThroughAScript);

        foreach (var language in ScriptLanguages.All.Where(language => language.CheckScript is not null))
        {
            var (file, _) = language.CheckScript!.Value;
            Assert.Contains($"\"{file}\"", language.CheckArguments);
            Assert.StartsWith(Path.Combine(Path.GetTempPath(), "FixFinder-tests"), file);
        }
    }

    /// <summary>A file, in the temp folder, standing where a script's folder would go.</summary>
    private static string FileWhereAFolderGoes()
    {
        var standingInTheWay = Path.Combine(Path.GetTempPath(), "FixFinder-tests", $"standing_in_the_way_{Guid.NewGuid():N}");
        Directory.CreateDirectory(Path.GetDirectoryName(standingInTheWay)!);
        File.WriteAllText(standingInTheWay, "a file where a folder would go");
        return standingInTheWay;
    }
}
