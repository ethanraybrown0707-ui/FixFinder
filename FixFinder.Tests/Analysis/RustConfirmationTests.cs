using FixFinder.Core.Analysis.Checks;
using FixFinder.Core.Analysis.Dynamic;
using FixFinder.Core.Analysis.Frontends;
using FixFinder.Core.Analysis.Solver;
using FixFinder.Core.Checking;
using FixFinder.Core.Execution;

namespace FixFinder.Tests;

/// <summary>
/// What the analyses predicted of a Rust function, tried for real: the function is called with the witness's values from a main
/// written at the end of a copy of its file, and only a run that panics as predicted on the predicted line makes the finding
/// certain. The words each certain finding carries are those programs rustc 1.98.1 built were seen to stop with.
/// </summary>
public class RustConfirmationTests : IDisposable
{
    private readonly TempFolder _temp = new();

    public void Dispose()
    {
        _temp.Dispose();
        GC.SuppressFinalize(this);
    }

    /// <summary>A file the program under test would make, were the code that makes it run.</summary>
    private string Trace => Path.Combine(_temp.Path, "trace.txt");

    private async Task<AnalysisFinding?> TriedAsync(string code, string checkId, Func<AnalysisFinding, AnalysisFinding>? changed = null)
    {
        if (RustToolchains.Usual is not { } rustc) return null;

        var path = Path.Combine(_temp.Path, "marks.rs");
        await File.WriteAllTextAsync(path, code.ReplaceLineEndings("\n") + "\n");
        var program = await RustFrontend.ReadAsync([path]);
        Assert.Empty(program.Problems);

        var found = Assert.Single(AbstractChecks.Run(program, new SourceText()), finding => finding.CheckId == checkId);
        return Assert.Single(await RustConfirmation.ConfirmAsync([changed is null ? found : changed(found)], program, rustc, CancellationToken.None));
    }

    public static TheoryData<string, string, string> Certain => new()
    {
        { """
          fn average(marks: &[i32]) -> i32 {
              let total: i32 = marks.iter().sum();
              total / marks.len() as i32
          }

          fn main() {
              println!("{}", average(&[40, 60]));
          }
          """, "analysis-division-by-zero", "Running `average(&[])` stopped with a panic - attempt to divide by zero - on line 3." },
        { """
          pub fn left(sweets: u32, children: u32, label: &str) -> u32 {
              println!("{}", label);
              sweets % children
          }
          """, "analysis-division-by-zero",
          "Running `left(0, 0, \"\")` stopped with a panic - attempt to calculate the remainder with a divisor of zero - on line 3." },
        { """
          pub fn last<T: Copy>(items: &[T]) -> T {
              let at = items.len() - 1;
              items[at]
          }
          """, "analysis-below-zero", "Running `last::<i32>(&[])` stopped with a panic - attempt to subtract with overflow - on line 2." },
        { """
          pub fn best(marks: Vec<i32>, least: i32) -> i32 {
              let mut found: Option<i32> = None;
              if marks.len() > 2 {
                  found = Some(least);
              }
              found.expect("not enough marks")
          }
          """, "analysis-null-used", "Running `best(vec![], 0)` stopped with a panic - not enough marks - on line 6." },
    };

    [Theory]
    [MemberData(nameof(Certain))]
    public async Task APredictedPanicIsRunAndBecomesCertain(string code, string checkId, string said)
    {
        if (await TriedAsync(code, checkId) is not { } finding) return;

        Assert.Equal(said, finding.Confirmation);
        Assert.Equal(Confidence.Certain, finding.Confidence);
    }

    [Fact]
    public async Task TheProgramsOwnMainNeverRuns()
    {
        var code = $$"""
            pub fn share(total: u32, people: u32) -> u32 {
                total / people
            }

            fn main() {
                std::fs::write(r"{{Trace}}", "the program ran").unwrap();
                println!("{}", share(12, 4));
            }
            """;
        if (await TriedAsync(code, "analysis-division-by-zero") is not { } division) return;

        Assert.Equal(Confidence.Certain, Assert.IsType<AnalysisFinding>(division).Confidence);
        Assert.False(File.Exists(Trace));
    }

    [Fact]
    public async Task ACallThatDoesNotPanicIsHeldAgainstTheFinding()
    {
        const string code = "pub fn share(total: u32, people: u32) -> u32 {\n    total / people\n}";
        static AnalysisFinding WithTwoPeople(AnalysisFinding finding) => finding with
        {
            WitnessValues = [.. finding.WitnessValues!.Select(value => value with { Value = Rational.FromDouble(2) }),
                finding.WitnessValues![0] with { Parameter = "total", Value = Rational.FromDouble(6) }],
        };
        if (await TriedAsync(code, "analysis-division-by-zero", WithTwoPeople) is not { } division) return;

        Assert.Equal(Confidence.Possible, division.Confidence);
        Assert.Equal("Running `share(6, 2)`, with every value it was worked out to fail with, went to its end without stopping.", division.Contested);
    }

    /// <summary>What a function's file holds, and whether all that the function can come to run stays in the program.</summary>
    public static TheoryData<string, bool> Reaches => new()
    {
        { "fn tried() { println!(\"{}\", 1); }", true },
        { "fn tried() { std::fs::remove_file(\"a\").unwrap(); }", false },
        { "use std::fs;\nfn tried() { fs::remove_file(\"a\").unwrap(); }", false },
        { "use std::fs::File;\nfn tried() { File::create(\"a\").unwrap(); }", false },
        { "use std::fs::remove_file as gone;\nfn tried() { gone(\"a\").unwrap(); }", false },
        { "use std::fs as disk;\nfn tried() { disk::remove_file(\"a\").unwrap(); }", false },
        { "use std::fs::*;\nfn tried() { remove_file(\"a\").unwrap(); }", false },
        { "use std::{fmt, process::Command};\nfn tried() { Command::new(\"a\").spawn().unwrap(); }", false },
        { "fn tried() { use std::process; process::exit(1); }", false },
        { "use std as library;\nfn tried() { library::fs::remove_file(\"a\").unwrap(); }", false },
        { "fn tried() { std::net::TcpStream::connect(\"a\").unwrap(); }", false },
        { "fn tried() { unsafe { std::hint::unreachable_unchecked() } }", false },
        { "fn tried() { helped(); }\nfn helped() { std::fs::remove_file(\"a\").unwrap(); }", false },
        { "fn tried() { [1].iter().for_each(helped); }\nfn helped(_: &i32) { deeper(); }\nfn deeper() { std::fs::remove_file(\"a\").unwrap(); }", false },
        { "fn other() { std::fs::remove_file(\"a\").unwrap(); }\nfn tried() { println!(\"{}\", 1); }", true },
        { "struct Kept;\nimpl Kept { fn clear(&self) { std::fs::remove_file(\"a\").unwrap(); } }\nfn tried() { Kept.clear(); }", false },
        { "struct Kept;\nimpl Drop for Kept { fn drop(&mut self) { std::fs::remove_file(\"a\").unwrap(); } }\nfn tried() { let _kept = Kept; }", false },
        { "macro_rules! gone { () => { std::fs::remove_file(\"a\").unwrap() } }\nfn tried() { gone!(); }", false },
        { "fn process(number: i32) -> i32 { number }\nfn tried() { process(1); }", true },
        { "mod other;\nfn tried() { other::helped(); }", false },
        { "include!(\"other.rs\");\nfn tried() { println!(\"{}\", 1); }", false },
        { "#[link_section = \".CRT$XCU\"]\nstatic FIRST: fn() = started;\nfn started() {}\nfn tried() { println!(\"{}\", 1); }", false },
    };

    [Theory]
    [MemberData(nameof(Reaches))]
    public void OnlyAFunctionThatStaysInTheProgramIsCalled(string code, bool stays)
    {
        var reach = RustReach.Of("a.rs", code + "\n");
        Assert.NotNull(reach);
        Assert.Equal(stays, reach.StaysInTheProgram("tried"));
    }

    [Fact]
    public void TheProgramsMainIsGivenAnotherNameOnItsOwnLine() =>
        Assert.Equal("fn domain() {}\n\nfn fixfinder_program_main() { domain(); }\n", RustReach.Of("a.rs", "fn domain() {}\n\nfn main() { domain(); }\n")!.WithoutItsMain());
}
