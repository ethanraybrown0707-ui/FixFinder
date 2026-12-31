using FixFinder.Core.Analysis.Checks;
using FixFinder.Core.Analysis.Frontends;
using FixFinder.Core.Analysis.Ir;

namespace FixFinder.Tests;

/// <summary>
/// A function the reader passes over is one nothing is checked in, so none is passed over without its being said. The names gcc 13.2 finds in
/// TheAlgorithms' C and C++ were compared with those Axiom reads; each shape here was one that hid a function, or the one after it.
/// </summary>
public class CReaderReadsEveryFunctionTests : IDisposable
{
    private readonly TempFolder _temp = new();

    public void Dispose()
    {
        _temp.Dispose();
        GC.SuppressFinalize(this);
    }

    private async Task<IrProgram> Read(string code, string file)
    {
        var path = Path.Combine(_temp.Path, file);
        await File.WriteAllTextAsync(path, code.ReplaceLineEndings("\n"));
        return await CFrontend.ReadAsync([path]);
    }

    private static string FunctionsOf(IrProgram program) =>
        string.Join("|", program.AllFunctions.Where(function => function.Name != IrFunction.ModuleBody).OrderBy(function => function.Span.Line).ThenBy(function => function.Span.Column).Select(function => function.Name));

    [Theory]
    [InlineData("a.c", "main()\n{\n    return 0;\n}", "main")]
    [InlineData("a.c", "API int shown(int n) { return n; }\nint after(void) { return 1; }", "shown|after")]
    [InlineData("a.c", "API const char *shown(void) { return \"x\"; }", "shown")]
    [InlineData("a.c", "QUIET\nSHARED int shown(int n) { return n; }", "shown")]
    [InlineData("a.c", "static PER_THREAD count_t made = 0;\nint after(void) { return 1; }", "after")]
    [InlineData("a.c", "double complex root(double complex of) { return of; }", "root")]
    [InlineData("a.c", "int (*chosen(int n))(int, int) { return n ? add : 0; }", "chosen")]
    [InlineData("a.c", "int held(int n) {\n    int (*op)(int, int) = add;\n    return op(n, 1);\n}", "held")]
    [InlineData("a.c", "int held(int n) {\n    void (*writes)(value one, wide_t *size)\n        = writes_of(n);\n    return writes == 0;\n}", "held")]
    [InlineData("a.cpp", "TEST(Stack, Pops) {\n    int seen = 1;\n}\nint after() { return 1; }", "TEST(Stack, Pops)|after")]
    [InlineData("a.cpp", "[[nodiscard]] int shown() { return 1; }", "shown")]
    [InlineData("a.cpp", "auto twice(int n) -> int { return n * 2; }", "twice")]
    [InlineData("a.cpp", "template <typename T> T Stack<T>::pop() { return items[--used]; }", "pop")]
    [InlineData("a.cpp", "template <typename T> Stack<T>::Stack(int room) : used(room) {}\nint after() { return 1; }", "Stack|after")]
    [InlineData("a.cpp", "template <int N, bool Large = (N > 9)> int large() { return Large ? 1 : 0; }", "large")]
    [InlineData("a.cpp", "class One final {\n    class Two { int inner() { return 2; } };\n    int outer() const & { return 1; }\n};\nint after() { return 1; }", "inner|outer|after")]
    [InlineData("a.cpp", "struct One {\n    operator bool() const { return true; }\n    int first : 3;\n    union { int a; float b; };\n    int (*work)(int);\n    int after() { return 1; }\n};", "operator bool|after")]
    [InlineData("a.cpp", "struct One {\n    template <typename Work> void each(Work work) { work(1); }\n};", "each")]
    [InlineData("a.cpp", "inline namespace later { int inside() { return 1; } }\nnamespace other = later;\nint after() { return 1; }", "inside|after")]
    [InlineData("a.cpp", "int drained(Node *head) {\n    while (Node *at = head) { head = at->next; delete at; }\n    return 0;\n}", "drained")]
    [InlineData("a.cpp", "int kind(int n) {\n    switch (int doubled = n * 2; doubled) { case 2: return 1; }\n    return 0;\n}", "kind")]
    public async Task EveryFunctionIsRead(string file, string code, string functions)
    {
        var program = await Read(code + "\n", file);

        Assert.Empty(program.Problems);
        Assert.Equal(functions, FunctionsOf(program));
    }

    /// <summary>The rest of the file is read and checked as it would be without the function that could not be.</summary>
    [Fact]
    public async Task OnlyTheFunctionThatCannotBeReadIsPassedOverAndItIsSaid()
    {
        var program = await Read("""
            #include <stdlib.h>
            static int left = 0;

            int strange(int n) {
                left = n;
                FOREACH(item, list, { left += item; } n n);
                return left;
            }

            int asked(void) {
                left = 0;
                strange(4);
                if (left == 0) return 1;
                return 2;
            }

            int broken(void) {
                int *none = NULL;
                return *none;
            }

            """, "a.c");

        var problem = Assert.Single(program.Problems);
        Assert.Contains("line 6: ", problem);
        Assert.EndsWith(", so what strange does was not followed", problem);
        Assert.Equal("strange|asked|broken", FunctionsOf(program));
        Assert.Equal(["analysis-null-used@19"], AbstractChecks.Run(program, new SourceText()).Select(finding => $"{finding.CheckId}@{finding.Span.Line}"));
    }

    /// <summary>What cannot be read outside every function is said too, and the functions around it are read.</summary>
    [Fact]
    public async Task ADeclarationThatCannotBeReadIsSaidAndHidesNoFunction()
    {
        var program = await Read("int first(void) { return 1; }\nint strange = = 4;\nint second(void) { return 2; }\n", "a.c");

        Assert.EndsWith(", so what is declared from line 2 was not followed", Assert.Single(program.Problems));
        Assert.Equal("first|second", FunctionsOf(program));
    }

    /// <summary>
    /// Of the ways through an #if, one is read: the one the file itself says is taken, and otherwise the first that does not always leave what
    /// is written after it.
    /// </summary>
    [Theory]
    [InlineData("#define FAST 1\n#ifdef FAST\nint a;\n#else\nint b;\n#endif", "int a ;", "")]
    [InlineData("#if 0\nint a;\n#else\nint b;\n#endif", "int b ;", "")]
    [InlineData("#if 1\nint a;\n#else\nint b;\n#endif", "int a ;", "")]
    [InlineData("#ifdef __cplusplus\nint a;\n#endif\nint b;", "int b ;", "")]
    [InlineData("#ifndef __cplusplus\nint a;\n#endif\nint b;", "int a ; int b ;", "")]
    [InlineData("#ifdef X\nint a;\n#elif defined(Y)\nint b;\n#else\nint c;\n#endif", "int a ;", "int b ; | int c ;")]
    [InlineData("#define Y\n#ifdef X\nint a;\n#elif defined(Y)\nint b;\n#else\nint c;\n#endif", "int b ;", "int a ;")]
    [InlineData("int f(int n) {\n#ifdef X\nreturn 1;\n#endif\nreturn n; }", "int f ( int n ) { return n ; }", "return 1 ;")]
    [InlineData("int f(int n) {\n#ifdef X\nreturn 1;\n#else\nreturn n;\n#endif\n}", "int f ( int n ) { return 1 ; }", "return n ;")]
    [InlineData("int f(int n) {\n#ifdef X\nif (n) return 1;\n#endif\nreturn n; }", "int f ( int n ) { if ( n ) return 1 ; return n ; }", "")]
    [InlineData("#ifdef X\n#define SIZE 4\n#else\n#define SIZE 8\n#endif\nint a = SIZE;", "int a = SIZE ;", "")]
    [InlineData("#define SIZE 8\nint a = SIZE;", "int a = 8 ;", "")]
    public void OneWayThroughAnIfIsReadAndTheOthersPutBy(string code, string read, string putBy)
    {
        static string Said(IEnumerable<CToken> tokens) => string.Join(" ", tokens.Where(token => token.Kind != CTokenKind.End).Select(token => token.Text));
        var lexer = new CLexer(code + "\n", cpp: false, onlyC: true);

        Assert.Equal(read, Said(lexer.Tokens()));
        Assert.Equal(putBy, string.Join(" | ", lexer.LeftOut.Select(Said)));
    }

    /// <summary>What a macro reads without being given it, and where it jumps, are read from its text as what it changes is.</summary>
    [Fact]
    public void AMacrosTextSaysWhatItReadsUnseenAndWhereItJumps()
    {
        var lexer = new CLexer("#define FILL(type) for (type *at = data; left > 0; left--) *at++ = (type)value\n#define CHECK(test) if (test) { status = -1; goto cleanup; }\n", cpp: false, onlyC: true);
        lexer.Tokens();

        var filling = lexer.Macros.Of("FILL")!;
        Assert.Superset(new HashSet<string> { "data", "left", "value" }, filling.ReadsUnseen.ToHashSet());
        Assert.Contains("left", filling.SetsUnseen);

        var checking = lexer.Macros.Of("CHECK")!;
        Assert.Equal(["cleanup"], checking.GoesTo);
        Assert.Contains("status", checking.SetsUnseen);
    }
}
