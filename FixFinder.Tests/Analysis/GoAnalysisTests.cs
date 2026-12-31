using FixFinder.Core.Analysis.Checks;
using FixFinder.Core.Checking;
using FixFinder.Core.Analysis.Frontends;
using FixFinder.Core.Analysis.Ir;
using Xunit.Abstractions;

namespace FixFinder.Tests;

/// <summary>Reading Go with its own parser, and the checks that follow Go's rules: a panic, a nil pointer, a nil slice that is not null.</summary>
public class GoAnalysisTests(ITestOutputHelper output) : IDisposable
{
    private readonly TempFolder _temp = new();

    public void Dispose()
    {
        _temp.Dispose();
        GC.SuppressFinalize(this);
    }

    private async Task<(IrProgram Program, IReadOnlyList<AnalysisFinding> Findings)?> CheckAsync(string code, string name = "main.go")
    {
        var path = Path.Combine(_temp.Path, name);
        await File.WriteAllTextAsync(path, code.ReplaceLineEndings("\n"));

        if (GoFrontend.FindGo(path) is not { } go) return null;

        var program = await GoFrontend.ReadAsync([path], go);
        foreach (var problem in program.Problems) output.WriteLine($"problem: {problem}");

        foreach (var function in program.AllFunctions)
            output.WriteLine($"== {function.FullName}" + Environment.NewLine + IrText.Of(FixFinder.Core.Analysis.Flow.CfgBuilder.Build(function)));

        var findings = AbstractChecks.Run(program, new SourceText());
        foreach (var finding in findings) output.WriteLine($"{finding.Span.Line} {finding.CheckId} {finding.Confidence}: {finding.Message}");

        return (program, findings);
    }

    [Fact]
    public async Task AProgramIsReadIntoTheIr()
    {
        const string code = """
            package main

            import "fmt"

            func average(values []float64) float64 {
            	total := 0.0
            	for _, v := range values {
            		total += v
            	}
            	return total / float64(len(values))
            }

            func main() {
            	fmt.Println(average([]float64{1, 2, 3}))
            }
            """;

        if (await CheckAsync(code) is not { } read) return;

        Assert.Empty(read.Program.Problems);
        var average = Assert.Single(read.Program.Functions, f => f.Name == "average");
        Assert.Equal("double", average.ReturnType.Name);
        Assert.Equal("values", Assert.Single(average.Parameters).Name);
        output.WriteLine(IrText.Of(FixFinder.Core.Analysis.Flow.CfgBuilder.Build(average)));
    }

    /// <summary>
    /// A shortest-path search that takes the nearest place not yet done each round; it prints 0 3 1 4. done[node] after
    /// the search fails only if every done[i] is true, which four rounds over four places never make so; FixFinder does not
    /// follow what done holds by then, so that is said as possible, never as a failure on one way through the code.
    /// </summary>
    [Fact]
    public async Task ASearchThatCanFindNothingOnlyIfItsOwnSliceSaysSoIsSaidAsPossible()
    {
        const string code = """
            package main

            import "fmt"

            type edge struct {
            	to     int
            	length int
            }

            func main() {
            	const inf = 1000000000
            	graph := [][]edge{{{1, 4}, {2, 1}}, {{3, 1}}, {{1, 2}, {3, 5}}, {}}
            	dist := []int{0, inf, inf, inf}
            	done := make([]bool, 4)
            	for round := 0; round < 4; round++ {
            		node := -1
            		for i := 0; i < 4; i++ {
            			if !done[i] && (node < 0 || dist[i] < dist[node]) {
            				node = i
            			}
            		}
            		done[node] = true
            		for _, e := range graph[node] {
            			if dist[node]+e.length < dist[e.to] {
            				dist[e.to] = dist[node] + e.length
            			}
            		}
            	}
            	fmt.Println(dist)
            }
            """;

        if (await CheckAsync(code) is not { } read) return;

        Assert.DoesNotContain(read.Findings, f => f.CheckId == "analysis-always-true");
        var finding = Assert.Single(read.Findings, f => f.CheckId == "analysis-index-out-of-range");
        Assert.Equal(22, finding.Span.Line);
        Assert.Equal(Confidence.Possible, finding.Confidence);
        Assert.Equal("`node` is outside the list when `done[i]` is true every time it is tested, so `done[node]` fails with a panic - " +
            "index out of range - Axiom cannot tell what `done` holds by then, so this may never happen", finding.Message);
    }

    [Fact]
    public async Task DividingByACountThatCanBeZeroIsFound()
    {
        const string code = """
            package main

            import "fmt"

            func average(values []int) int {
            	total := 0
            	count := 0
            	for _, v := range values {
            		total += v
            		count++
            	}
            	return total / count
            }

            func main() {
            	fmt.Println(average([]int{}))
            }
            """;

        if (await CheckAsync(code) is not { } read) return;

        Assert.Contains(read.Findings, f => f.CheckId == "analysis-division-by-zero");
    }

    [Fact]
    public async Task ANilSliceIsNotNull()
    {
        const string code = """
            package main

            import "fmt"

            func main() {
            	var names []string
            	fmt.Println(len(names))
            	for _, name := range names {
            		fmt.Println(name)
            	}
            }
            """;

        if (await CheckAsync(code) is not { } read) return;

        Assert.DoesNotContain(read.Findings, f => f.CheckId == "analysis-null-used");
    }

    [Fact]
    public async Task APointerThatIsNilIsFoundWhereItIsRead()
    {
        const string code = """
            package main

            import "fmt"

            type Person struct {
            	Name string
            }

            func main() {
            	var p *Person
            	fmt.Println(p.Name)
            }
            """;

        if (await CheckAsync(code) is not { } read) return;

        Assert.Contains(read.Findings, f => f.CheckId == "analysis-null-used" && f.Confidence == Confidence.Certain);
    }
    /// <summary>An interface holds the type it was given beside the pointer, so it is not nil even when the pointer is.</summary>
    [Fact]
    public async Task ANilPointerKeptInAnInterfaceIsNotANilInterface()
    {
        const string code = """
            package main

            import "fmt"

            type Trouble struct {
            	Why string
            }

            func (trouble *Trouble) Error() string {
            	return trouble.Why
            }

            type Person struct {
            	Name string
            }

            func check() error {
            	var trouble *Trouble
            	return trouble
            }

            func greet(person *Person) string {
            	if person == nil {
            		fmt.Println("nobody there")
            	}
            	var asked any = person
            	if asked != nil {
            		return "someone"
            	}
            	return "hello " + person.Name
            }

            func main() {
            	var trouble *Trouble
            	var wrong error = trouble
            	if wrong == nil {
            		fmt.Println("no trouble")
            	}
            	fmt.Println(greet(&Person{Name: "sam"}), check() != nil)
            }
            """;

        if (await CheckAsync(code) is not { } read) return;

        Assert.DoesNotContain(read.Findings, f => f.CheckId == "analysis-null-used");
        Assert.Contains(read.Findings, f => f.CheckId == "analysis-always-true" && f.Message.StartsWith("`asked != nil`", StringComparison.Ordinal));
        Assert.Contains(read.Findings, f => f.CheckId == "analysis-never-true" && f.Message.StartsWith("`wrong == nil`", StringComparison.Ordinal));
    }

    [Fact]
    public async Task WhatSomeoneTypesIsFollowedIntoTheDivision()
    {
        const string code = """
            package main

            import "fmt"

            func main() {
            	var count int
            	fmt.Scan(&count)
            	fmt.Println(100 / count)
            }
            """;

        if (await CheckAsync(code) is not { } read) return;

        var division = Assert.Single(read.Findings, f => f.CheckId == "analysis-division-by-zero");
        Assert.Contains("the number typed at line 7 is 0", division.Message);
    }

    [Fact]
    public async Task APanicIsAGuardOnWhatTheFunctionTakes()
    {
        const string code = """
            package main

            import "fmt"

            func root(x float64) float64 {
            	if x < 0 {
            		panic("no root of a negative number")
            	}
            	return x / 2
            }

            func main() {
            	fmt.Println(root(-4))
            }
            """;

        if (await CheckAsync(code) is not { } read) return;

        Assert.Contains(read.Findings, f => f.CheckId == "analysis-contract-broken");
    }

    [Fact]
    public async Task TwoGoroutinesUpdatingACountIsALostUpdate()
    {
        const string code = """
            package main

            import (
            	"fmt"
            	"sync"
            )

            func main() {
            	var wg sync.WaitGroup
            	count := 0
            	for i := 0; i < 100; i++ {
            		wg.Add(1)
            		go func() {
            			defer wg.Done()
            			count++
            		}()
            	}
            	wg.Wait()
            	fmt.Println(count)
            }
            """;

        if (await CheckAsync(code) is not { } read) return;

        Assert.Contains(read.Findings, f => f.CheckId == "analysis-lost-update");
    }

    [Fact]
    public async Task ALockReleasedByDeferIsNotReportedAsLeftLocked()
    {
        const string code = """
            package main

            import "sync"

            type Counter struct {
            	mu    sync.Mutex
            	count int
            }

            func (c *Counter) Add(n int) int {
            	c.mu.Lock()
            	defer c.mu.Unlock()
            	if n < 0 {
            		return c.count
            	}
            	c.count += n
            	return c.count
            }
            """;

        if (await CheckAsync(code) is not { } read) return;

        Assert.DoesNotContain(read.Findings, f => f.CheckId == "analysis-lock-not-released");
    }

    [Fact]
    public async Task ALockLeftLockedOnOneWayOutIsFound()
    {
        const string code = """
            package main

            import "sync"

            type Counter struct {
            	mu    sync.Mutex
            	count int
            }

            func (c *Counter) Add(n int) int {
            	c.mu.Lock()
            	if n < 0 {
            		return c.count
            	}
            	c.count += n
            	c.mu.Unlock()
            	return c.count
            }
            """;

        if (await CheckAsync(code) is not { } read) return;

        Assert.Contains(read.Findings, f => f.CheckId == "analysis-lock-not-released");
    }

    [Fact]
    public async Task AMapReadWhenTheMapIsNilIsNotReported()
    {
        const string code = """
            package main

            import "fmt"

            func main() {
            	var counts map[string]int
            	fmt.Println(counts["a"])
            }
            """;

        if (await CheckAsync(code) is not { } read) return;

        Assert.Empty(read.Findings);
    }

    /// <summary>
    /// A Stack the program writes itself is its own type, whatever it is called: its Pop says when it is empty by the
    /// error it returns, and does not fail the way a library collection's pop would.
    /// </summary>
    [Fact]
    public async Task AStackTypeOfTheProgramsOwnIsNotALibraryCollection()
    {
        const string code = """
            package main

            import (
            	"errors"
            	"fmt"
            )

            type Stack struct {
            	items []int
            }

            func (s *Stack) Push(value int) {
            	s.items = append(s.items, value)
            }

            func (s *Stack) Pop() (int, error) {
            	if len(s.items) == 0 {
            		return 0, errors.New("empty stack")
            	}
            	last := s.items[len(s.items)-1]
            	s.items = s.items[:len(s.items)-1]
            	return last, nil
            }

            func main() {
            	var stack Stack
            	stack.Push(1)
            	_, _ = stack.Pop()
            	if _, err := stack.Pop(); err != nil {
            		fmt.Println(err)
            	}
            }
            """;

        if (await CheckAsync(code) is not { } read) return;

        Assert.Empty(read.Findings);
    }

    /// <summary>
    /// Each function's variables are its own: three functions with a parameter named value each keep the name value, where
    /// the reader gave the second value' and the third value'' - and the 1,000th function value and 999 primes, which made
    /// a file of 50,000 lines take minutes to read. A function literal declaring a name of the function around it again
    /// still gets a name of its own, so the two are never taken for one.
    /// </summary>
    [Fact]
    public async Task EachFunctionsOwnVariablesKeepTheirNames()
    {
        const string code = """
            package main

            import "fmt"

            func double(value int) int {
            	total := value * 2
            	return total
            }

            func triple(value int) int {
            	total := value * 3
            	return total
            }

            func counted(value int) int {
            	total := value
            	show := func() {
            		total := 1
            		fmt.Println(total)
            	}
            	show()
            	return total
            }

            func main() {
            	fmt.Println(double(1), triple(1), counted(1))
            }
            """;

        if (await CheckAsync(code) is not { } read) return;

        foreach (var name in new[] { "double", "triple", "counted" })
        {
            var function = read.Program.AllFunctions.Single(each => each.Name == name);
            Assert.Equal("value", function.Parameters.Single().Name);
            Assert.Contains("total", IrWalk.LocalNames(function));
        }

        var literal = read.Program.AllFunctions.Single(each => each.EnclosedBy == "counted");
        Assert.Contains("total'", IrWalk.LocalNames(literal));
    }
}
