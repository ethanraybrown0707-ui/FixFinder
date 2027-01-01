using FixFinder.Core.Analysis.Checks;
using FixFinder.Core.Analysis.Frontends;
using Xunit.Abstractions;

namespace FixFinder.Tests;

/// <summary>
/// Rust programs read by Axiom's own reader and followed value by value: pairs that differ in one thing, the wrong one drawing
/// exactly what it should and the right one nothing. What each does was seen in programs rustc 1.98.1 built. Many of the right
/// ones are shapes of code in three open-source projects - 749 files - that the analyses were wrong about when every claim they
/// made of them was read against the code.
/// </summary>
public class RustAnalysisTests(ITestOutputHelper output) : IDisposable
{
    private readonly TempFolder _temp = new();

    public void Dispose()
    {
        _temp.Dispose();
        GC.SuppressFinalize(this);
    }

    /// <summary>What the program is about, its code, and what is found in it: each check, without "analysis-", and its line.</summary>
    public static TheoryData<string, string, string> Programs => new()
    {
        { "an average of nothing", """
            fn average(marks: &[i32]) -> i32 {
                let total: i32 = marks.iter().sum();
                total / marks.len() as i32
            }
            """, "division-by-zero@3" },
        { "an average that looks first", """
            fn average(marks: &[i32]) -> Option<i32> {
                if marks.is_empty() {
                    return None;
                }
                let total: i32 = marks.iter().sum();
                Some(total / marks.len() as i32)
            }
            """, "" },
        { "an average of decimals, which gives NaN and no panic", """
            fn average(marks: &[f64]) -> f64 {
                let total: f64 = marks.iter().sum();
                total / marks.len() as f64
            }
            """, "" },

        // A usize holds nothing below 0.
        { "the last position of something empty", """
            fn last(marks: &[i32]) -> usize {
                marks.len() - 1
            }
            """, "below-zero@2" },
        { "the last position with checked_sub", """
            fn last(marks: &[i32]) -> Option<usize> {
                marks.len().checked_sub(1)
            }
            """, "" },
        { "the last position with saturating_sub", """
            fn last(marks: &[i32]) -> usize {
                marks.len().saturating_sub(1)
            }
            """, "" },
        { "the last position as a number that can go below 0", """
            fn last(marks: &[i32]) -> i32 {
                marks.len() as i32 - 1
            }
            """, "" },
        { "a position taken down in a loop that stops at 0", """
            fn backwards(marks: &[i32]) {
                let mut at = marks.len();
                while at > 0 {
                    at -= 1;
                    println!("{}", marks[at]);
                }
            }
            """, "" },
        { "two numbers whose difference is always below 0", """
            fn left() -> u32 {
                let had: u32 = 3;
                let spent: u32 = 5;
                had - spent
            }
            """, "below-zero@4" },

        // How long an item is, asked twice, is not two numbers.
        { "the width of a grid whose first row was looked at", """
            fn width(grid: &[Vec<i32>]) -> usize {
                if grid.is_empty() || grid[0].is_empty() {
                    return 0;
                }
                grid[0].len() - 1
            }
            """, "" },
        { "a size worked out for a list before it is made", """
            fn edges(corners: usize) -> Vec<usize> {
                let mut kept = Vec::with_capacity(corners - 1);
                while kept.len() < corners - 1 {
                    kept.push(0);
                }
                kept
            }
            """, "below-zero@2" },

        // None.
        { "a None taken out", """
            fn best(marks: &[i32]) -> i32 {
                let mut found: Option<i32> = None;
                for mark in marks {
                    if *mark > 50 {
                        found = Some(*mark);
                    }
                }
                found.unwrap()
            }
            """, "null-used@8" },
        { "a None given something to be instead", """
            fn best(marks: &[i32]) -> i32 {
                let mut found: Option<i32> = None;
                for mark in marks {
                    if *mark > 50 {
                        found = Some(*mark);
                    }
                }
                found.unwrap_or(0)
            }
            """, "" },
        { "an Option taken out where it was looked at", """
            fn shout(name: Option<&str>) -> String {
                if name.is_none() {
                    return String::new();
                }
                name.unwrap().to_uppercase()
            }
            """, "" },

        // Positions.
        { "a loop to the length and one more", """
            fn show(marks: &[i32]) {
                for i in 0..=marks.len() {
                    println!("{}", marks[i]);
                }
            }
            """, "index-out-of-range@3" },
        { "a loop to the length", """
            fn show(marks: &[i32]) {
                for i in 0..marks.len() {
                    println!("{}", marks[i]);
                }
            }
            """, "" },
        { "a position past an array's end", """
            fn fourth() -> i32 {
                let marks = [70, 80, 90];
                let at = 3;
                marks[at]
            }
            """, "index-out-of-range@4" },

        // What a function's own checks refuse.
        { "a call the function refuses", """
            fn share(total: i32, people: i32) -> i32 {
                assert!(people > 0, "nobody to share with");
                total / people
            }

            fn main() {
                println!("{}", share(12, 0));
            }
            """, "contract-broken@7" },
        { "a call the function accepts", """
            fn share(total: i32, people: i32) -> i32 {
                assert!(people > 0, "nobody to share with");
                total / people
            }

            fn main() {
                println!("{}", share(12, 4));
            }
            """, "" },

        // A value nothing reads, a flag nothing sets, and a count left behind. rustc says itself that a parameter is replaced unread.
        { "a result replaced before anything reads it", """
            fn area(width: i32, height: i32) -> i32 {
                let mut result = width * height;
                result = width * width;
                result
            }
            """, "overwritten-before-read@2" },
        { "a parameter replaced before anything reads it", """
            fn total(price: i32, mut quantity: i32) -> i32 {
                quantity = 1;
                price * quantity
            }
            """, "" },
        { "a search that never says it found anything", """
            fn search(numbers: &[i32], wanted: i32) {
                let mut found = false;
                for number in numbers {
                    if *number == wanted {
                        println!("here");
                    }
                }
                if found {
                    println!("found it");
                }
            }
            """, "flag-never-set@8" },
        { "a count that pop leaves as it was", """
            struct Stack {
                items: Vec<i32>,
                size: usize,
            }

            impl Stack {
                fn push(&mut self, item: i32) {
                    self.items.push(item);
                    self.size += 1;
                }

                fn pop(&mut self) -> Option<i32> {
                    self.items.pop()
                }
            }
            """, "count-out-of-step@13" },
        { "a yes or no that is always yes", """
            fn is_prime(number: u32) -> bool {
                for divisor in 2..number {
                    if number % divisor == 0 {
                        return true;
                    }
                }
                return true;
            }
            """, "same-answer-always@1" },

        // Tests that decide nothing.
        { "a grade no mark can get", """
            fn grade(score: i32) -> char {
                if score >= 50 {
                    'P'
                } else if score >= 70 {
                    'A'
                } else {
                    'F'
                }
            }
            """, "never-true@4" },
        { "a length that is never below 0", """
            fn any(marks: &[i32]) -> bool {
                let count = marks.len();
                if count >= 0 {
                    return true;
                }
                false
            }
            """, "always-true@3" },
        { "the arms of a match, each of which is there for a value", """
            fn name(day: u8) -> &'static str {
                match day {
                    0 => "Monday",
                    1..=4 => "a weekday",
                    _ => "the weekend",
                }
            }
            """, "" },
        { "a condition built in only on some computers", """
            fn separator() -> char {
                let mut sign = '/';
                #[cfg(windows)]
                {
                    sign = '\\';
                }
                if sign == '/' { 'u' } else { 'w' }
            }
            """, "" },

        // Loops that come back to where they were.
        { "halving onto the middle", """
            fn find(wanted: i32, marks: &[i32]) -> usize {
                let mut low = 0;
                let mut high = marks.len();
                while low < high {
                    let middle = (low + high) / 2;
                    if marks[middle] < wanted {
                        low = middle;
                    } else {
                        high = middle;
                    }
                }
                low
            }
            """, "loop-can-get-stuck@4" },
        { "halving past the middle", """
            fn find(wanted: i32, marks: &[i32]) -> usize {
                let mut low = 0;
                let mut high = marks.len();
                while low < high {
                    let middle = (low + high) / 2;
                    if marks[middle] < wanted {
                        low = middle + 1;
                    } else {
                        high = middle;
                    }
                }
                low
            }
            """, "" },
        { "the greatest common divisor", """
            fn greatest(mut first: u64, mut second: u64) -> u64 {
                while second != 0 {
                    let kept = second;
                    second = first % second;
                    first = kept;
                }
                first
            }
            """, "" },
        { "a turn taken off by a constant worked out", """
            const TURN: f64 = 2.0 * std::f64::consts::PI;

            fn within(mut angle: f64) -> f64 {
                while angle >= TURN {
                    angle -= TURN;
                }
                angle
            }
            """, "" },
        { "a function that only calls itself", """
            fn count(number: u64) -> u64 {
                count(number + 1)
            }
            """, "recursion-never-ends@2" },

        // Constants: a table's items are what is written in it, and a function can have one of its own.
        { "a division by the items of a table", """
            const NUMERALS: [(&str, u32); 3] = [("X", 10), ("V", 5), ("I", 1)];

            fn written(mut number: u32) -> String {
                let mut said = String::new();
                for (letters, value) in NUMERALS.iter() {
                    for _ in 0..number / value {
                        said.push_str(letters);
                    }
                    number %= value;
                }
                said
            }
            """, "" },
        { "a division by a constant of the function's own", """
            fn share(done: usize) -> usize {
                const LEAST: usize = 10;
                done * 100 / LEAST
            }
            """, "" },

        // Names that are not the program's own, though they are spelt the same.
        { "a function of the library's with the name of one that panics", """
            fn current_dir() -> i32 {
                panic!("not written yet")
            }

            fn show() {
                let here = std::env::current_dir();
                println!("{:?}", here);
            }
            """, "" },
        { "tests that are there to see a panic", """
            fn share(total: i32, people: i32) -> i32 {
                assert!(people > 0);
                total / people
            }

            #[cfg(test)]
            mod tests {
                #[test]
                #[should_panic]
                fn nobody() {
                    super::share(1, 0);
                }
            }
            """, "" },
    };

    [Theory]
    [MemberData(nameof(Programs))]
    public async Task TheWrongOneIsFoundAndTheRightOneIsNot(string about, string code, string expected)
    {
        var findings = await FoundAsync(code);
        foreach (var finding in findings) output.WriteLine($"{about}: line {finding.Span.Line}: {finding.Message}");

        Assert.Equal(expected, string.Join(" ", findings.Select(finding => $"{finding.CheckId["analysis-".Length..]}@{finding.Span.Line}")));
    }

    /// <summary>What is said, in the words Rust itself was seen to stop with.</summary>
    public static TheoryData<string, string> Messages => new()
    {
        { "fn share(total: u32, people: u32) -> u32 {\n    total / people\n}\n",
          "`people` is 0 when it is passed 0, so `total / people` fails with the panic \"attempt to divide by zero\"" },
        { "fn left(total: u32, people: u32) -> u32 {\n    total % people\n}\n",
          "`people` is 0 when it is passed 0, so `total % people` fails with the panic \"attempt to calculate the remainder with a divisor of zero\"" },
        { "fn left(mut total: u32, people: u32) -> u32 {\n    total %= people;\n    total\n}\n",
          "`people` is 0 when it is passed 0, so `total %= people` fails with the panic \"attempt to calculate the remainder with a divisor of zero\"" },
        { "fn last(marks: &[i32]) -> usize {\n    marks.len() - 1\n}\n",
          "`marks.len() - 1` is below 0 when `marks` is empty, so it fails with the panic \"attempt to subtract with overflow\"" },
        { "fn first() -> i32 {\n    let found: Option<i32> = None;\n    found.unwrap()\n}\n",
          "`found` is None here, so `found.unwrap()` fails with the panic \"called `Option::unwrap()` on a `None` value\"" },
        { "fn first() -> i32 {\n    let found: Option<i32> = None;\n    found.expect(\"no marks yet\")\n}\n",
          "`found` is None here, so `found.expect(\"no marks yet\")` fails with the panic \"no marks yet\"" },
        { "fn count(number: u64) -> u64 {\n    count(number + 1)\n}\n",
          "`count` cannot return without calling itself - every way through it reaches `count(number + 1)` - so each call makes another, and they never end: " +
          "Rust ends the whole program, saying that the thread \"has overflowed its stack\"" },
    };

    [Theory]
    [MemberData(nameof(Messages))]
    public async Task WhatIsSaidIsWhatRustDoes(string code, string said) => Assert.Equal(said, Assert.Single(await FoundAsync(code)).Message);

    /// <summary>
    /// A loop that can go round any number of times does not use up the search before the ways on past it are looked at, and what code that is not
    /// here gives back is said to be a number any type has: the type of this one has none below 0.
    /// </summary>
    [Fact]
    public async Task AFailurePastAnEarlierWayOutIsFoundWithNumbersTheTypeHas()
    {
        var findings = await FoundAsync("""
            use super::{signs_of_a_factor, step};

            pub fn factor(number: u64, check: bool) -> u64 {
                if number <= 1 {
                    return number;
                }
                if check && signs_of_a_factor(number) == 0 {
                    return number;
                }
                let mut found = 1u64;
                while found == 1 || found == number {
                    found = step(number, found % (number - 3));
                }
                found
            }
            """);

        Assert.Contains(findings, finding => finding.CheckId == "analysis-division-by-zero" && finding.Span.Line == 12 && finding.Message.StartsWith("`number - 3` is 0 when `number` is 3", StringComparison.Ordinal));
        Assert.DoesNotContain(findings, finding => finding.Message.Contains(" is -", StringComparison.Ordinal) || finding.Message.Contains("returns is -", StringComparison.Ordinal));
    }

    private async Task<IReadOnlyList<AnalysisFinding>> FoundAsync(string code)
    {
        var path = Path.Combine(_temp.Path, "marks.rs");
        await File.WriteAllTextAsync(path, code.ReplaceLineEndings("\n") + "\n");
        var program = await RustFrontend.ReadAsync([path]);
        Assert.Empty(program.Problems);
        return AbstractChecks.Run(program, new SourceText());
    }
}
