using FixFinder.Core.Execution;
using FixFinder.Core.LocalFixes;
using FixFinder.Core.Parsing;
using FixFinder.Core.Parsing.Parsers;
using Xunit.Abstractions;

namespace FixFinder.Tests;

/// <summary>What clang 22 printed of each program kept with it: read, and recognised as the mistake gcc finds in the same program.</summary>
public class ClangWordsTests(ITestOutputHelper output) : IDisposable
{
    private readonly TempFolder _temp = new();

    public void Dispose()
    {
        _temp.Dispose();
        GC.SuppressFinalize(this);
    }

    private (string File, List<CapturedLine> Said) Kept(string program)
    {
        var parts = File.ReadAllText(Path.Combine(Fixtures.Root, "StackTraces", "clang", program + ".txt")).ReplaceLineEndings("\n").Split("-- clang 22 --\n");
        var file = Path.Combine(_temp.Path, "app" + Path.GetExtension(program));
        File.WriteAllText(file, parts[0]);
        return (file, [.. parts[1].Replace("{FILE}", file, StringComparison.Ordinal).TrimEnd('\n').Split('\n')
            .Select((line, index) => new CapturedLine(index, StreamKind.StdErr, line, TimeSpan.Zero))]);
    }

    private IEnumerable<LocalFix> Proposed(string program)
    {
        var (file, said) = Kept(program);
        foreach (var error in new GccClangParser().ParseAll(said).Concat(GccClangParser.ParseWarnings(said)))
        {
            output.WriteLine($"{error.Message}{(error.InGnuWords is { } words ? $"  =  {words}" : "")}");
            var context = new LocalFixContext { Error = error, Output = said, SourceRoot = _temp.Path, FromBuild = true, Language = FixFinder.Core.CodeLanguage.Of(file) ?? FixFinder.Core.CodeLanguage.Any };
            foreach (var rule in LocalFixEngine.Rules)
            {
                if (rule.Propose(context) is not { } fix) continue;
                output.WriteLine($"    {rule.Id}: {fix.Title} -> {string.Join(" / ", fix.NewLines)}");
                yield return fix;
            }
        }
    }

    /// <summary>Each program, the rule that knows its mistake, and the line that rule writes.</summary>
    public static TheoryData<string, string, string> Recognised => new()
    {
        { "2d-array-parameter.c", "c-array-parameter-size", "void show(int grid[][3], int rows) {" },
        { "a-block-closed-too-soon.cpp", "c-extra-closing-brace", "" },
        { "abstract.cpp", "cpp-unwritten-override", "double area() const override { throw std::logic_error(\"area is not written yet\"); }" },
        { "add-on-a-vector.cpp", "cpp-container-member", "values.push_back(1);" },
        { "and-and-or.c", "c-word-operators", "if (x > 1 && x < 10) {" },
        { "arrow-on-a-struct.c", "c-member-operator", "return p.weight;" },
        { "assigning-a-string-to-an-array.c", "c-array-assign-string", "strcpy(name, \"Ethan\");" },
        { "badtype.cpp", "cpp-std-prefix", "std::string s = \"a\";" },
        { "char-printed-with-s.c", "c-format-argument", "printf(\"Grade: %c\\n\", grade);" },
        { "charstr.cpp", "cpp-char-for-string", "std::string c = \"x\";" },
        { "const-member-assigned-in-the-constructor.cpp", "cpp-const-member-initialiser", "Circle(double r) : radius(r) {" },
        { "const-object-method-not-const.cpp", "cpp-const-method", "int get() const { return count; }" },
        { "constmap.cpp", "cpp-const-map-index", "return m.at(\"a\");" },
        { "cout-in-c.c", "c-cout-in-c", "printf(\"hi\\n\");" },
        { "cout-with.cpp", "cpp-stream-arrows", "std::cout << total;" },
        { "cout-without-its-header.cpp", "c-missing-standard-header", "#include <iostream>" },
        { "vector-without-its-header.cpp", "c-missing-standard-header", "#include <vector>" },
        { "fixed-width-type-without-its-header.c", "c-missing-standard-header", "#include <stdint.h>" },
        { "library.c", "c-missing-standard-header", "#include <stdio.h>" },
        { "cout-without-std.cpp", "cpp-std-prefix", "std::cout << \"hello\" << endl;" },
        { "curly.c", "c-smart-quotes", "printf(\"hi\\n\");" },
        { "declared-twice.c", "c-redefinition", "x = 2;" },
        { "defaultarg.cpp", "cpp-default-argument-repeated", "int A::go(int x) { return x; }" },
        { "define-with-a-semicolon.c", "c-define-semicolon", "#define SIZE 5" },
        { "deletedcopy.cpp", "cpp-move-unique-ptr", "std::unique_ptr<int> b = std::move(a);" },
        { "elif.c", "c-elif", "} else if (x == 1) {" },
        { "endbrace.c", "c-missing-closing-brace", "}" },
        { "extra-closing-brace.c", "c-extra-closing-brace", "" },
        { "function-used-before-it-is-defined.c", "c-function-prototype", "double half(double x);" },
        { "gets.c", "c-gets", "if (fgets(n, sizeof n, stdin) != NULL) { char *end = n; while (*end && *end != '\\n') end++; *end = '\\0'; }" },
        { "if-semicolon-else.c", "c-if-semicolon", "if (x > 3) {" },
        { "if-without-brackets.c", "c-condition-parentheses", "if (x > 1) {" },
        { "inittoolong.c", "c-string-too-long", "char name[] = \"Ethan\";" },
        { "into-an-explicit-constructor.cpp", "cpp-explicit-constructor", "Meters m(5.0);" },
        { "iostream-in-c.c", "c-iostream-in-c", "#include <stdio.h>" },
        { "lambda-without-its-capture.cpp", "cpp-lambda-capture", "auto addOne = [&total]() { return total + 1; };" },
        { "lambdaro.cpp", "cpp-lambda-capture", "auto f = [&t]() { t++; t = 3; };" },
        { "missing-closing-bracket.c", "c-missing-closing-parenthesis", "printf(\"hi\\n\");" },
        { "misspelt-override.cpp", "cpp-override-typo", "void speak() const override { std::cout << \"Woof\" << std::endl; }" },
        { "most-vexing-parse.cpp", "cpp-vexing-parse", "std::vector<int> values;" },
        { "new-without-a-pointer.cpp", "cpp-new-without-pointer", "Dog d;" },
        { "nocall.cpp", "cpp-method-without-call", "std::cout << s.size() << std::endl;" },
        { "on-a-pointer.cpp", "cpp-member-operator", "std::cout << d->age << std::endl;" },
        { "opout.cpp", "cpp-stream-operator-friend", "friend std::ostream& operator<<(std::ostream& o, const P& p) { return o << p.x; }" },
        { "override-of-a-function-not-virtual.cpp", "cpp-virtual-base", "virtual void speak() const { std::cout << \"...\" << std::endl; }" },
        { "plusliterals.cpp", "cpp-literal-concatenation", "std::string s = std::string(\"a\") + \"b\";" },
        { "private-inheritance.cpp", "cpp-private-inheritance", "class Dog : public Animal {" },
        { "private-member.cpp", "cpp-private-member", "public:" },
        { "protected.cpp", "cpp-private-inheritance", "class B : public A {};" },
        { "refwarn.cpp", "cpp-return-local-reference", "std::string make() {" },
        { "retlocal.c", "c-return-local-address", "static int x = 3;" },
        { "scanf.c", "c-format-argument", "scanf(\"%d\", &age);" },
        { "std-sort-on-a-list.cpp", "cpp-sort-list", "values.sort();" },
        { "stdcot.cpp", "cpp-std-member", "std::cout << \"hi\" << std::endl;" },
        { "strcmp.c", "c-string-compare", "if (strcmp(a, \"x\") == 0) printf(\"y\\n\");" },
        { "string-plus-an-int.cpp", "cpp-string-plus-number", "text = text + std::to_string(age);" },
        { "string-type.c", "c-string-type", "char name[] = \"Ethan\";" },
        { "struct-without-its-keyword.c", "c-struct-keyword", "struct parcel p = { 4 };" },
        { "system-out-println.cpp", "cpp-foreign-print", "std::cout << \"hello\" << std::endl;" },
        { "threadref.cpp", "cpp-thread-reference", "std::thread t(work, std::ref(n));" },
        { "typedef-member-typo.c", "c-nearest-name", "printf(\"%d\\n\", p.weight);" },
        { "typename-missing.cpp", "cpp-typename", "for (typename std::vector<T>::const_iterator it = values.begin(); it != values.end(); ++it) {" },
        { "unclosed-string.c", "c-unterminated-string", "printf(\"hello\");" },
        { "undeclared-loop-counter.c", "c-for-counter", "for (int i = 0; i < 3; i++) {" },
        { "unique-ptr-copied.cpp", "cpp-move-unique-ptr", "auto second = std::move(first);" },
        { "void-main.cpp", "cpp-main-returns-int", "int main() {" },
        { "void-pointer-dereference.c", "c-void-pointer-dereference", "printf(\"%d\\n\", *(int *)p);" },
        { "voidassign.c", "c-void-pointer-dereference", "*(int *)p = 5;" },
    };

    [Theory]
    [MemberData(nameof(Recognised))]
    public void WhatClangSaysIsRecognisedAndGivenItsChange(string program, string rule, string line)
    {
        var fixes = Proposed(program).ToList();

        Assert.Equal(rule, fixes[0].RuleId);
        if (line.Length == 0) Assert.Empty(fixes[0].NewLines);
        else Assert.Contains(line, fixes[0].NewLines.Select(each => each.Trim()));
    }

    /// <summary>What is shown stays what the compiler said: only the rules and the guides read it as gcc's words.</summary>
    [Fact]
    public void TheMessageShownIsClangsOwn()
    {
        var (_, said) = Kept("undeclared-loop-counter.c");
        var error = new GccClangParser().ParseAll(said)[0];

        Assert.Equal("use of undeclared identifier 'i'", error.Message);
        Assert.Equal("'i' undeclared (first use in this function)", error.KnownBy);
    }

    /// <summary>Every kept program has something read from it, on a line the program has or one of the C++ library it uses.</summary>
    [Fact]
    public void EveryKeptProgramsMistakeIsPlacedOnALineOfIt()
    {
        foreach (var program in Directory.EnumerateFiles(Path.Combine(Fixtures.Root, "StackTraces", "clang")).Select(file => Path.GetFileName(file)[..^4]))
        {
            var (file, said) = Kept(program);
            var read = new GccClangParser().ParseAll(said).Concat(GccClangParser.ParseWarnings(said)).ToList();

            Assert.NotEmpty(read);
            Assert.All(read, error => Assert.True(error.Frames.Any(frame => frame.File == file && frame.Line <= File.ReadAllLines(file).Length + 1 || FrameClassifier.IsVendored(frame.File)), $"{program}: {error.Message}"));
        }
    }

    /// <summary>macOS's C library says an assert that fails in an order of its own.</summary>
    [Fact]
    public void AnAssertThatFailsOnMacOsIsPlaced()
    {
        var error = new CAssertParser().Parse([new CapturedLine(0, StreamKind.StdErr, "Assertion failed: (total(marks, 3) == 210), function main, file marks.c, line 14.", TimeSpan.Zero)]);

        Assert.NotNull(error);
        Assert.Equal(("total(marks, 3) == 210", "main", "marks.c", 14), (error.Message, error.Frames[0].Symbol, error.Frames[0].File, error.Frames[0].Line));
    }

    /// <summary>Apple's linker names a function it cannot find on a line of its own, and its C++ library says what stopped a program its own way.</summary>
    [Theory]
    [InlineData("Undefined symbols for architecture arm64:\n  \"_total\", referenced from:\n      _main in main-1a2b3c.o\nld: symbol(s) not found for architecture arm64", "total")]
    [InlineData("libc++abi: terminating due to uncaught exception of type std::out_of_range: vector", "std::out_of_range")]
    public void WhatAppleSaysElsewhereIsRead(string printed, string named)
    {
        var lines = printed.Split('\n').Select((line, index) => new CapturedLine(index, StreamKind.StdErr, line, TimeSpan.Zero)).ToList();
        var error = new GccClangParser().Parse(lines);

        Assert.NotNull(error);
        Assert.Contains(named, $"{error.ExceptionType} {error.Message}", StringComparison.Ordinal);
    }
}
