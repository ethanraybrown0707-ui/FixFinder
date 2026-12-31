using FixFinder.Core.Analysis.Checks;
using FixFinder.Core.Analysis.Frontends;
using Xunit.Abstractions;

namespace FixFinder.Tests;

/// <summary>
/// Shapes of code from Go's own library, and the same ones in C, C# and Java, that the analyses were wrong about when their claims
/// were read against the code: a goto taken for the end of the function, a list that may be nil, a number that wraps round, a call
/// deferred inside an if. Each right shape draws nothing, beside a wrong one that still draws what it should.
/// </summary>
public class JumpsLocksAndWholeNumbersTests(ITestOutputHelper output) : IDisposable
{
    private readonly TempFolder _temp = new();

    public void Dispose()
    {
        _temp.Dispose();
        GC.SuppressFinalize(this);
    }

    /// <summary>What the code is about, its lines after the package and imports, and what is found: each check, without "analysis-", and its line.</summary>
    public static TheoryData<string, string, string> InGo => new()
    {
        { "a goto past the lines that count", """
            func groups(marks []int) int {
                group := 0
                last := -1
                for _, mark := range marks {
                    if mark != last {
                        goto New
                    }
                    goto Same
                New:
                    group++
                    last = mark
                Same:
                    fmt.Println(group)
                }
                if group > 3 {
                    return group
                }
                return 0
            }
            """, "" },
        { "a named answer given back by a return on its own", """
            func raised(marks []int, by int) (out []int) {
                if by != 0 {
                    out = append(out, marks...)
                }
                return
            }

            func show() {
                next := raised([]int{1, 2}, 0)
                if next != nil {
                    fmt.Println("changed")
                }
            }
            """, "" },
        { "a map's key that may be nil", """
            func hasNil(seen map[interface{}]int) bool {
                for key := range seen {
                    if key == nil {
                        return true
                    }
                }
                return false
            }
            """, "" },
        { "a number of 32 bits given to one of 64", """
            func threshold(size uint32) uint64 {
                if size&(size-1) == 0 {
                    return 1
                }
                wide := uint64(size)
                return -wide % wide
            }

            func signed(size uint32) int64 {
                if size == 0 {
                    return 1
                }
                wide := int64(size)
                if wide < 0 {
                    return 2
                }
                return 100 / wide
            }
            """, "never-true@14" },
        { "a constant with an e or a point used with a whole number", """
            func scaled(units uint64, whole uint64) uint64 {
                part := 1e9 / units
                if units == 1 {
                    return whole
                }
                return whole/units + part
            }

            func quarter(parts int) int {
                if parts == 4 && 1.0/parts > 0 {
                    return 1
                }
                return 2
            }
            """, "never-true@10" },
        { "a half that two constants make", """
            func halves() int {
                const two = 2
                half := 1.0 / two
                if half != 0 && 1.0/2 != 0 {
                    return 1
                }
                return 2
            }
            """, "" },
        { "a large number that is below 0 as an int64", """
            func side(number uint64) string {
                if int64(number) < 0 {
                    return "high"
                }
                return "low"
            }
            """, "" },
        { "the lowest number, whose opposite is itself", """
            func size(number int) int {
                if number < 0 {
                    number = -number
                    if number < 0 {
                        return 0
                    }
                }
                return number
            }
            """, "" },
        { "a lock given back by a call deferred inside an if", """
            type Box struct {
                lock sync.Mutex
                name string
            }

            func label(box *Box) string {
                if box != nil {
                    box.lock.Lock()
                    defer box.lock.Unlock()
                    return box.name
                }
                return "none"
            }
            """, "" },
        { "a nil box locked", """
            type Box struct {
                lock sync.Mutex
                name string
            }

            func label() string {
                var box *Box
                box.lock.Lock()
                defer box.lock.Unlock()
                return box.name
            }
            """, "null-used@8" },
        { "a lock let go of and taken back as the function ends", """
            type Store struct {
                mutex sync.RWMutex
                keys  []int
            }

            func (s *Store) read() []int {
                s.mutex.RLock()
                defer s.mutex.RUnlock()
                if len(s.keys) != 0 {
                    return s.keys
                }
                s.mutex.RUnlock()
                defer s.mutex.RLock()
                s.mutex.Lock()
                defer s.mutex.Unlock()
                s.keys = append(s.keys, 1)
                return s.keys
            }
            """, "" },
        { "a lock let go of twice", """
            type Store struct {
                mutex sync.Mutex
            }

            func (s *Store) twice() {
                s.mutex.Lock()
                s.mutex.Unlock()
                s.mutex.Unlock()
            }
            """, "lock-released-twice@8" },
        { "a lock taken and let go of under one test", """
            type Store struct {
                mutex sync.Mutex
                keys  []int
            }

            func (s *Store) add(shared bool, key int) int {
                if shared {
                    s.mutex.Lock()
                }
                s.keys = append(s.keys, key)
                if shared {
                    s.mutex.Unlock()
                }
                return key
            }
            """, "" },
        { "a lock kept on the way out for 0", """
            type Store struct {
                mutex sync.Mutex
            }

            func (s *Store) add(key int) int {
                s.mutex.Lock()
                if key == 0 {
                    return 0
                }
                s.mutex.Unlock()
                return key
            }
            """, "lock-not-released@6" },
        { "a place that copy writes from", """
            func join(parts [][]byte, size int) []byte {
                joined := make([]byte, size)
                at := copy(joined, parts[0])
                for _, part := range parts[1:] {
                    at += copy(joined[at:], part)
                }
                return joined
            }
            """, "" },
        { "the length of a list inside the loop over it", """
            func round(names []string, start int) string {
                all := ""
                for place := range names {
                    all += names[(start+place)%len(names)]
                }
                return all
            }
            """, "" },
        { "the length of a list with nothing in it", """
            func round(mark int) int {
                marks := []int{}
                return mark % len(marks)
            }
            """, "division-by-zero@3" },
        { "a number no power of two is 0 of", """
            func below(limit uint64) uint64 {
                if limit&(limit-1) == 0 {
                    return 0
                }
                return 100 % limit
            }
            """, "" },
        { "an error made by fmt.Errorf, and what is there when there is none", """
            type Page struct{ title string }

            func title(kind int) string {
                var page *Page
                var err error
                if kind == 0 {
                    err = fmt.Errorf("no page %d", kind)
                } else {
                    page = &Page{title: "marks"}
                }
                if err != nil {
                    return ""
                }
                return page.title
            }
            """, "" },
        { "a page made for one kind and used for another", """
            type Page struct{ title string }

            func title(kind int) string {
                var page *Page
                if kind == 1 {
                    page = &Page{title: "marks"}
                }
                if kind == 2 {
                    return page.title
                }
                return ""
            }
            """, "null-used@9" },
        { "a new err asked after by the if it is made in", """
            func save(name string) (err error) {
                if err := os.Remove(name); err != nil {
                    return nil
                }
                return
            }
            """, "" },
        { "a new variable for its own block, where the outer one was worked out already", """
            func describe(value interface{}) string {
                text := fmt.Sprint(value)
                if number, isNumber := value.(int); isNumber {
                    text := fmt.Sprint(number + 1)
                    fmt.Println(text)
                }
                return text
            }
            """, "" },
        { "a total made anew each time round", """
            func total(marks []int) int {
                sum := 0
                for _, mark := range marks {
                    sum := sum + mark
                    fmt.Println(sum)
                }
                return sum
            }
            """, "declaration-hides-outer@4" },
    };

    [Theory]
    [MemberData(nameof(InGo))]
    public async Task InGoOnlyTheWrongShapeIsFound(string about, string code, string expected)
    {
        var imports = new[] { "fmt", "os", "sync" }.Where(package => code.Contains(package + ".", StringComparison.Ordinal)).Select(package => $"import \"{package}\"\n");
        var head = "package main\n" + string.Concat(imports);
        var path = await WrittenAsync("main.go", head + code);
        if (GoFrontend.FindGo(path) is not { } go) return;

        AssertFound(about, expected, await GoFrontend.ReadAsync([path], go), linesBefore: head.Count(letter => letter == '\n'));
    }

    [Theory]
    [InlineData("a goto to where the function tidies up", """
        #include <stdio.h>
        #include <stdlib.h>
        int first(FILE *file) {
            int problem = 0;
            char *text = malloc(10);
            if (text == NULL) { problem = 1; goto out; }
            if (fgets(text, 10, file) == NULL) problem = 2;
        out:
            if (problem == 1) puts("no room");
            free(text);
            return problem;
        }
        """, "")]
    [InlineData("a goto that goes round again", """
        int count(const int *marks, int size) {
            int high = 0;
            int i = 0;
        again:
            if (i >= size) goto done;
            if (marks[i] > 70) high++;
            i++;
            goto again;
        done:
            if (high > 0) return high;
            return -1;
        }
        """, "")]
    [InlineData("a large number that is below 0 as a long of 32 bits", """
        #include <stdio.h>

        int side(unsigned int number) {
            long signedNumber = (long)number;
            if (signedNumber < 0) return 1;
            return 0;
        }
        """, "")]
    [InlineData("a goto that leaves a number at 0", """
        int share(int total, int asked) {
            int people = 0;
            if (asked > 5) goto out;
            people = 4;
        out:
            return total / people;
        }
        """, "division-by-zero@6")]
    public async Task InCOnlyTheWrongShapeIsFound(string about, string code, string expected) =>
        AssertFound(about, expected, await CFrontend.ReadAsync([await WrittenAsync("main.c", code)]));

    [Theory]
    [InlineData("a goto case that comes from another", """
        class Steps
        {
            static int Count(int kind)
            {
                int steps = 0;
                switch (kind)
                {
                    case 2:
                        steps = 5;
                        goto case 1;
                    case 1:
                        if (steps == 5) return 7;
                        break;
                }
                return steps;
            }
        }
        """, "")]
    [InlineData("a goto default that leaves a number at 0", """
        class Steps
        {
            static int Share(int kind)
            {
                int people = 4;
                switch (kind)
                {
                    case 1:
                        people = 0;
                        goto default;
                    default:
                        return 100 / people;
                }
            }
        }
        """, "division-by-zero@12")]
    public async Task InCSharpOnlyTheWrongShapeIsFound(string about, string code, string expected) =>
        AssertFound(about, expected, await CSharpFrontend.ReadAsync([await WrittenAsync("Steps.cs", code)]));

    [Theory]
    [InlineData("the lowest int, whose Math.abs is itself", """
        class Places {
            static int place(int code, int size) {
                int at = Math.abs(code);
                if (at < 0) return 0;
                return at;
            }
        }
        """, "")]
    [InlineData("a long too large for an int", """
        class Places {
            static String fits(long big) {
                if (big < 0) return "no";
                int small = (int) big;
                if (small < 0) return "wrapped";
                return "fits";
            }
        }
        """, "")]
    [InlineData("a length asked whether it is below 0", """
        class Places {
            static String asked(String name) {
                int size = name.length();
                if (size < 0) return "never";
                return "always";
            }
        }
        """, "never-true@4")]
    public async Task InJavaOnlyTheWrongShapeIsFound(string about, string code, string expected)
    {
        var path = await WrittenAsync("Places.java", code);
        if (JavaFrontend.FindTools() is not { } tools) return;

        AssertFound(about, expected, await JavaFrontend.ReadAsync([path], tools.Javac, tools.Java));
    }

    private async Task<string> WrittenAsync(string name, string code)
    {
        var path = Path.Combine(_temp.Path, name);
        await File.WriteAllTextAsync(path, code.ReplaceLineEndings("\n") + "\n");
        return path;
    }

    private void AssertFound(string about, string expected, FixFinder.Core.Analysis.Ir.IrProgram program, int linesBefore = 0)
    {
        Assert.Empty(program.Problems);
        var findings = AbstractChecks.Run(program, new SourceText()).Where(finding => finding.Severity != FixFinder.Core.Checking.Severity.Suggestion).ToList();
        foreach (var finding in findings) output.WriteLine($"{about}: line {finding.Span.Line - linesBefore}: {finding.CheckId}: {finding.Message}");

        Assert.Equal(expected, string.Join(" ", findings.OrderBy(finding => finding.Span.Line).Select(finding => $"{finding.CheckId["analysis-".Length..]}@{finding.Span.Line - linesBefore}")));
    }
}
