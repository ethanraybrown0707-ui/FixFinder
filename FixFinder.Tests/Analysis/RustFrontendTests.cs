using FixFinder.Core.Analysis.Checks;
using FixFinder.Core.Analysis.Frontends;
using FixFinder.Core.Analysis.Ir;

namespace FixFinder.Tests;

/// <summary>Rust read by Axiom's own reader into the shared IR: what each piece of a program becomes, as rustc 1.98.1 builds it.</summary>
public class RustFrontendTests : IDisposable
{
    private readonly TempFolder _temp = new();

    public void Dispose()
    {
        _temp.Dispose();
        GC.SuppressFinalize(this);
    }

    private async Task<IrProgram> ReadAsync(params (string File, string Code)[] files)
    {
        var paths = new List<string>();
        foreach (var (file, code) in files)
        {
            paths.Add(Path.Combine(_temp.Path, file));
            await File.WriteAllTextAsync(paths[^1], code.ReplaceLineEndings("\n"));
        }

        return await RustFrontend.ReadAsync(paths);
    }

    private async Task<IrFunction> FunctionAsync(string code, string name)
    {
        var program = await ReadAsync(("a.rs", code));
        Assert.Empty(program.Problems);
        return program.AllFunctions.Single(function => function.Name == name);
    }

    private static IEnumerable<T> Parts<T>(IrFunction function) where T : Expr =>
        IrWalk.Statements(function.Body).SelectMany(IrWalk.Expressions).SelectMany(IrWalk.Within).OfType<T>();

    [Fact]
    public async Task AFunctionsParametersAreReadWithTheirNames()
    {
        var share = await FunctionAsync("fn share(total: u32, mut people: u32, (left, right): (i32, i32)) -> u32 { total / people }\n", "share");

        Assert.Equal(["total", "people"], share.Parameters.Take(2).Select(parameter => parameter.Name));
        Assert.Equal(3, share.Parameters.Count);
    }

    /// <summary>A variable declared again is another variable, which leaves the first as it was.</summary>
    [Fact]
    public async Task AVariableDeclaredAgainHasANameOfItsOwn()
    {
        var read = await FunctionAsync("fn count(line: &str) -> usize {\n    let line = line.trim();\n    let line = line.len();\n    line\n}\n", "count");

        var declared = IrWalk.Statements(read.Body).OfType<Declare>().Select(statement => statement.Variable).ToList();
        Assert.Equal(2, declared.Count);
        Assert.Equal(3, declared.Append("line").Distinct().Count());
        Assert.All(declared, name => Assert.Equal("line", IrText.AsWritten(name)));
    }

    /// <summary>if, match and a block give a value, which goes where the value is wanted.</summary>
    [Theory]
    [InlineData("if first { 1 } else { 2 }")]
    [InlineData("match first { true => 1, false => 2 }")]
    [InlineData("{ let two = 2; if first { 1 } else { two } }")]
    [InlineData("loop { if first { break 1; } break 2; }")]
    public async Task WhatGivesAValueStoresItWhereItIsWanted(string value)
    {
        var read = await FunctionAsync($"fn pick(first: bool) -> i32 {{\n    let picked = {value};\n    picked\n}}\n", "pick");

        var stored = IrWalk.Statements(read.Body).OfType<Assign>().Where(assign => assign.Target is Name { Identifier: "picked" }).ToList();
        Assert.Equal(2, stored.Count);
    }

    [Fact]
    public async Task APanicIsReadAsOne()
    {
        var read = await FunctionAsync("fn refuse(count: i32) {\n    if count < 0 {\n        panic!(\"below 0: {count}\");\n    }\n}\n", "refuse");

        var thrown = Assert.Single(IrWalk.Statements(read.Body).OfType<Throw>());
        Assert.Equal(RustForms.Panic, Assert.IsType<NewObject>(thrown.Exception).Type.Name);
        Assert.Equal(3, thrown.Span.Line);
    }

    /// <summary>Names inside the text of println! are read, so what is only printed that way is not a value nothing reads.</summary>
    [Fact]
    public async Task ANameInsideAPrintedTextIsRead()
    {
        var read = await FunctionAsync("fn show(total: i32) {\n    let shared = total / 2;\n    println!(\"{shared:>4} of {total}\");\n}\n", "show");

        var printed = IrWalk.Statements(read.Body).Where(statement => statement.Span.Line == 3).SelectMany(IrWalk.Expressions).SelectMany(IrWalk.Names);
        Assert.Contains("shared", printed);
        Assert.Contains("total", printed);
    }

    /// <summary>Two things a ' starts, nested comments, raw text, and a tuple's places written one after the other.</summary>
    [Theory]
    [InlineData("fn a<'long>(text: &'long str) -> char { let _ = text; 'a' }")]
    [InlineData("/* one /* inside */ still one */ fn a() {}")]
    [InlineData("fn a() -> &'static str { r##\"a \"# quote\"## }")]
    [InlineData("fn a(pair: ((i32, i32), i32)) -> i32 { pair.0.1 }")]
    [InlineData("fn a() -> Vec<Vec<i32>> { let made: Vec<Vec<i32>> = Vec::<Vec<i32>>::new(); made }")]
    [InlineData("fn a(b: i32) -> bool { if b < 3 && (b as i64) < 4 { true } else { false } }")]
    [InlineData("fn a(b: Option<i32>) -> i32 { let Some(c) = b else { return 0; }; c }")]
    [InlineData("fn a(b: &[i32]) -> i32 { match b { [first, .., last] => first + last, [only] => *only, [] => 0 } }")]
    [InlineData("fn a() -> impl Fn(i32) -> i32 { move |b| b + 1 }")]
    [InlineData("struct A { b: i32 }\nfn a(c: A) -> i32 { let A { b, .. } = c; b }")]
    public async Task WhatRustcReadsIsRead(string code)
    {
        var read = await FunctionAsync(code + "\n", "a");
        Assert.Equal("a", read.Name);
    }

    [Fact]
    public async Task AFileThatIsNotRustIsSaidToBeUnreadAndTheOthersAreRead()
    {
        var program = await ReadAsync(("broken.rs", "fn broken( {\n"), ("whole.rs", "fn whole() {}\n"));

        Assert.StartsWith("broken.rs: ", Assert.Single(program.Problems), StringComparison.Ordinal);
        Assert.Equal(["whole"], program.AllFunctions.Select(function => function.Name));
    }

    /// <summary>
    /// Two files can each declare a Message, and one of them a struct by the name of a variant: Message::Work(...) is then no Work,
    /// which every value would fit, and the arms after it can run. ripgrep's walk.rs was once said to have an arm that never runs.
    /// </summary>
    [Fact]
    public async Task AVariantOfAnEnumTwoFilesDeclareIsNotAStructOfItsName()
    {
        var program = await ReadAsync(
            ("walk.rs", "struct Work { place: u32 }\n\nenum Message { Work(Work), Quit }\n\nfn next(quit: bool, message: Option<Message>) -> u32 {\n" +
                        "    let mut value = message;\n    if quit {\n        value = Some(Message::Quit);\n    }\n    match value {\n" +
                        "        Some(Message::Work(work)) => work.place,\n        Some(Message::Quit) => 1,\n        None => 0,\n    }\n}\n"),
            ("print.rs", "enum Message { Begin, End }\n"));

        Assert.Empty(program.Problems);
        Assert.Empty(AbstractChecks.Run(program, new SourceText()));
    }

    /// <summary>What a use line brings in from a library is the library's, though another of the program's files declares one of that name.</summary>
    [Theory]
    [InlineData("use std::f64::consts::PI;\nfn turn(at: f64) -> bool { let whole = PI; whole > 3.1 && at > whole }\n", "pub const PI: f64 = 3.0;\n")]
    [InlineData("use std::time::Duration;\nfn wait() -> u32 { let pause = Duration::new(1, 0); if pause.as_secs() == 0 { 1 } else { 2 } }\n",
        "pub struct Duration { left: u64 }\nimpl Duration { pub fn new(left: u64, _: u32) -> Duration { Duration { left } }\n pub fn as_secs(&self) -> u64 { 0 } }\n")]
    public async Task ANameBroughtInFromALibraryIsTheLibrarys(string code, string other)
    {
        var program = await ReadAsync(("main.rs", code), ("other.rs", other));

        Assert.Empty(program.Problems);
        Assert.Empty(AbstractChecks.Run(program, new SourceText()));
    }

    /// <summary>A method belongs to the type its impl block is for, whichever of the program's files that is in.</summary>
    [Fact]
    public async Task AMethodBelongsToItsTypeInAnotherFile()
    {
        var program = await ReadAsync(("till.rs", "pub struct Till { pub count: u32 }\n"), ("main.rs", "mod till;\nimpl till::Till { fn add(&mut self) { self.count += 1; } }\n"));

        Assert.Empty(program.Problems);
        Assert.Equal("Till.add", Assert.Single(program.AllFunctions, function => function.Name == "add").FullName);
    }
}
