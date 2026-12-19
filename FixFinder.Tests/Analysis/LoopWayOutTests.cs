using FixFinder.Core.Analysis.Abstract;
using FixFinder.Core.Analysis.Checks;
using FixFinder.Core.Analysis.Flow;
using FixFinder.Core.Analysis.Frontends;
using FixFinder.Core.Analysis.Ir;
using FixFinder.Core.Checking;

namespace FixFinder.Tests;

/// <summary>
/// Which way a loop's test leaves the loop. The solver took the false way as the way out of every loop, and the
/// loop-never-runs check took the first test for the whole condition.
/// </summary>
/// <remarks>
/// while (!finished &amp;&amp; iterations &lt; 30000) is tested as finished, the two ways swapped, so its false way goes into the
/// body. Sent down the way out, the body was worked out from each way into the test on its own, without the widening that
/// lets a count settle, so iterations grew by one on every pass and the states never stopped changing; the passes ran out first,
/// and what was left behind said a test inside, i != n over two loops on the same count, could never be true, and iterations
/// &lt; 30000 always was. Built with gcc 13.2, the spread program below prints 18: six pairs on each of three turns. The same
/// came up in TheAlgorithms' C++ numerical_methods/durand_kerner_roots.cpp. The way out is now the one of the test's two
/// ways that does not come back round (Fixpoint.WayOutOf).
/// <para>
/// In while (backlog &gt; 5 || orders &gt; 0) the loop's first test is backlog &gt; 5 alone; failing it goes on to test orders
/// &gt; 0 inside the loop. That backlog stays 0 was said to mean the loop never runs, where gcc's build of drain(3) prints 3.
/// A loop is said never to run only where failing its first test leaves the loop.
/// </para>
/// <para>
/// States left unsettled also misjudged code before such a loop: in a topological order ending in while (!ready.empty())
/// with placed[count++] inside, the loop that gathers the nodes nothing points at was said never to run, where g++'s build
/// prints 0 1 2. TheAlgorithms' C++ graph/topological_sort_by_kahns_algo.cpp and graph/kosaraju.cpp were said so too.
/// </para>
/// </remarks>
public class LoopWayOutTests : IDisposable
{
    private readonly TempFolder _temp = new();

    public void Dispose()
    {
        _temp.Dispose();
        GC.SuppressFinalize(this);
    }

    private async Task<IrProgram> ReadAsync(string name, string source)
    {
        var path = Path.Combine(_temp.Path, name);
        await File.WriteAllTextAsync(path, source.ReplaceLineEndings("\n"));

        return Path.GetExtension(name) switch
        {
            ".cs" => await CSharpFrontend.ReadAsync([path]),
            ".js" => await JavaScriptFrontend.ReadAsync([path]),
            _ => await CFrontend.ReadAsync([path]),
        };
    }

    private async Task<IReadOnlyList<AnalysisFinding>> FindingsAsync(string name, string source) =>
        AbstractChecks.Run(await ReadAsync(name, source), new SourceText());

    private static string Summary(IEnumerable<AnalysisFinding> findings) =>
        string.Join("; ", findings.Select(finding => $"{finding.CheckId} {finding.Span.Line}: {finding.Message}"));

    private static readonly string[] ConditionChecks = ["analysis-never-true", "analysis-always-true", "analysis-loop-never-runs"];

    private const string Spread = """
        #include <stdio.h>

        int spread(int count) {
            int iterations = 0, finished = 0, n, pairs = 0;
            while (!finished && iterations < 30000) {
                iterations++;
                for (n = 0; n < count; n++)
                    for (int i = 0; i < count; i++)
                        if (i != n)
                            pairs++;
                if (iterations == 3) finished = 1;
            }
            return pairs;
        }

        int main(void) {
            printf("%d\n", spread(3));
            return 0;
        }
        """;

    [Fact]
    public async Task ALoopWrittenWithNotSettlesAndItsTestsAreNotMisjudged()
    {
        var program = await ReadAsync("spread.c", Spread);
        var spread = program.AllFunctions.Single(function => function.Name == "spread");
        var graph = CfgBuilder.Build(spread);

        Assert.True(Fixpoint.Run(graph, new Evaluator(program.Language), AbstractState.Start).Settled);

        var findings = AbstractChecks.Run(program, new SourceText());
        Assert.True(!findings.Any(finding => ConditionChecks.Contains(finding.CheckId)), Summary(findings));
    }

    [Fact]
    public async Task TheWayOutOfALoopWrittenWithNotIsItsTrueWay()
    {
        var program = await ReadAsync("spread.c", Spread);
        var graph = CfgBuilder.Build(program.AllFunctions.Single(function => function.Name == "spread"));
        var fixpoint = Fixpoint.Run(graph, new Evaluator(program.Language), AbstractState.Start);

        var head = graph.Blocks.First(block => block.IsLoopHead && block.Terminator is Branch { WrittenAsNot: not null });
        var test = (Branch)head.Terminator!;
        Assert.Equal(new WayOut(test.WhenTrue, WhenTrue: true), fixpoint.WayOutOf(head.Id));
    }

    [Theory]
    [InlineData("drain.c", """
        #include <stdio.h>

        int drain(int orders) {
            int backlog = 0;
            int shipped = 0;
            while (backlog > 5 || orders > 0) {
                shipped++;
                orders--;
            }
            return shipped;
        }

        int main(void) {
            printf("%d\n", drain(3));
            return 0;
        }
        """)]
    [InlineData("drain.cpp", """
        #include <cstdio>

        int drain(int orders) {
            int backlog = 0;
            int shipped = 0;
            while (!(backlog > 5) && orders > 0 || backlog > 5) {
                shipped++;
                orders--;
            }
            return shipped;
        }
        """)]
    [InlineData("drain.js", """
        function drain(orders) {
            let backlog = 0;
            let shipped = 0;
            while (backlog > 5 || orders > 0) {
                shipped++;
                orders--;
            }
            return shipped;
        }
        console.log(drain(3));
        """)]
    [InlineData("Drain.cs", """
        public static class Drain
        {
            public static int Run(int orders)
            {
                var backlog = 0;
                var shipped = 0;
                while (backlog > 5 || orders > 0)
                {
                    shipped++;
                    orders--;
                }
                return shipped;
            }
        }
        """)]
    public async Task ALoopWhoseFirstTestFailsButWhoseSecondCanHoldIsNotSaidNeverToRun(string name, string source)
    {
        var findings = await FindingsAsync(name, source);
        Assert.True(!findings.Any(finding => finding.CheckId == "analysis-loop-never-runs"), Summary(findings));
    }

    [Fact]
    public async Task ALoopBeforeAWhileNotThatAddsToACountIsNotSaidNeverToRun()
    {
        var findings = await FindingsAsync("order.cpp", """
            #include <cstdio>
            #include <queue>
            #include <vector>

            std::vector<int> order(int nodes, const std::vector<std::vector<int> > &edges) {
                std::vector<int> incoming(nodes + 1, 0);
                for (int node = 0; node < nodes; node++) {
                    for (int next : edges[node]) {
                        incoming[next]++;
                    }
                }
                std::queue<int> ready;
                for (int node = 0; node < nodes; node++) {
                    if (incoming[node] == 0) {
                        ready.push(node);
                    }
                }
                std::vector<int> placed(nodes + 1, 0);
                int count = 0;
                while (!ready.empty()) {
                    int current = ready.front();
                    ready.pop();
                    placed[count++] = current;
                    for (int next : edges[current]) {
                        incoming[next]--;
                        if (incoming[next] == 0) {
                            ready.push(next);
                        }
                    }
                }
                return placed;
            }

            int main() {
                std::vector<std::vector<int> > edges = {{1}, {2}, {}};
                std::vector<int> placed = order(3, edges);
                std::printf("%d %d %d\n", placed[0], placed[1], placed[2]);
                return 0;
            }
            """);
        Assert.True(!findings.Any(finding => ConditionChecks.Contains(finding.CheckId)), Summary(findings));
    }

    [Theory]
    [InlineData("ready.c", """
        int wait_for(int ticks) {
            int left = 0;
            while (!(left == 0)) {
                ticks++;
                left--;
            }
            return ticks;
        }
        """, 3)]
    [InlineData("both.c", """
        int count_both(int limit) {
            int started = 0;
            int counted = 0;
            while (started > 0 && counted < limit) {
                counted++;
            }
            return counted;
        }
        """, 4)]
    [InlineData("ready.js", """
        function waitFor(ticks) {
            let left = 0;
            while (!(left === 0)) {
                ticks++;
                left--;
            }
            return ticks;
        }
        """, 3)]
    public async Task ALoopThatReallyNeverRunsIsStillSaidNeverToRun(string name, string source, int line)
    {
        var findings = await FindingsAsync(name, source);
        var neverRuns = Assert.Single(findings, finding => finding.CheckId == "analysis-loop-never-runs");
        Assert.Equal(line, neverRuns.Span.Line);
    }
}
