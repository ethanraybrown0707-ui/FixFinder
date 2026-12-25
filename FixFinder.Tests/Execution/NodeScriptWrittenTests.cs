using FixFinder.Core.Execution;

namespace FixFinder.Tests;

/// <summary>
/// The scripts of FixFinder's that Node.js runs - the one that checks a TypeScript file, and the one kept running to take the
/// types out of file after file - are written to the temp folder the first time they are needed. Every one of the threads that
/// need a script at once is told where it is only once the whole of it is there, and none of them fails for another writing it
/// too: on a fresh computer, such as each run of CI, the tests that read TypeScript first all need the script at once.
/// </summary>
public class NodeScriptWrittenTests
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
        using var startTogether = new Barrier(needingItAtOnce);
        var toldWhere = new string?[needingItAtOnce];
        var readBack = new string?[needingItAtOnce];
        var failures = new Exception?[needingItAtOnce];
        var needers = Enumerable.Range(0, needingItAtOnce).Select(needer => new Thread(() =>
        {
            startTogether.SignalAndWait();
            try
            {
                toldWhere[needer] = TypeScriptCheck.Written("fixfinder_script_written_test", source);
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
}
