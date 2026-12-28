using System.Collections;
using System.Runtime.CompilerServices;
using FixFinder.Core.Analysis.Frontends;
using FixFinder.Core.Analysis.Ir;
using Xunit.Abstractions;

namespace FixFinder.Tests;

/// <summary>
/// Where each part of a Rust program is: every part ends after it starts, and inside the part it belongs to. What a finding
/// quotes, and the line it is on, are read from these places.
/// </summary>
public class RustPlacesTests(ITestOutputHelper output)
{
    private const string Program = """
        use std::{collections::HashMap as Map, fmt};
        pub const LEAST: [i32; 2] = [-1, 2];
        struct Pair<T>(pub T, Vec<T>) where T: Copy;
        enum Shape { Circle(f64), Oblong { wide: f64, high: f64 } = 3, Nothing }
        impl<T: Copy> Pair<T> { fn first(&self) -> T { self.0 } }
        trait Named { fn name(&self) -> String { String::new() } }

        fn told(mark: Option<i32>, sure: bool, (left, right): (i32, i32)) -> i32 {
            let shown = match sure { true => 1, false => -1 };
            let Some(given) = mark else { return shown; };
            match given {
                -5..=-1 | 0 => left,
                low @ 1..=9 => low,
                ..=20 if sure => right,
                21.. => { let [first, .., last] = [1, 2, 3]; first + last }
                ref other => *other,
            }
        }

        fn main() {
            let mut seen: Map<&str, usize> = Map::new();
            *seen.entry("a").or_insert(0) += 1;
            let add = |a: i32, &b: &i32| -> i32 { a + b };
            for (at, word) in ["a", "b"].iter().enumerate().skip(1) {
                if let ("b", true) | ("a", false) = (*word, at > 0) { println!("{at} {word:>4} {}", add(1, &2)); }
            }
            let made = Shape::Oblong { wide: 1.0, high: 2.0 };
            let within = 'out: loop { while seen.len() < 3 { break 'out Pair(1u8, vec![0; 4]).1[0] as i32; } };
            println!("{}", told(Some(within), !matches!(made, Shape::Circle(r) if r > 0.0), (1, 2)));
        }
        """;

    [Fact]
    public void EveryPartIsWhereItsWordsAre()
    {
        var places = new Places();
        places.Read("a.rs", Program.ReplaceLineEndings("\n"));
        Assert.True(places.Parts > 200, $"{places.Parts} parts were looked at");
        Assert.Empty(places.Wrong);
    }

    /// <summary>The same over a folder of Rust projects: set FIXFINDER_RUST_CORPUS to one.</summary>
    [Fact]
    public void EveryPartOfAFolderOfProjectsIsWhereItsWordsAre()
    {
        if (Environment.GetEnvironmentVariable("FIXFINDER_RUST_CORPUS") is not { Length: > 0 } folder) return;

        var places = new Places();
        var files = Directory.GetFiles(folder, "*.rs", SearchOption.AllDirectories);
        foreach (var file in files) places.Read(file, File.ReadAllText(file));

        output.WriteLine($"{files.Length} files, {places.Parts} parts, {places.Wrong.Count} wrong");
        foreach (var kind in places.Wrong.GroupBy(each => each.Kind).OrderByDescending(kind => kind.Count())) output.WriteLine($"{kind.Count()} {kind.Key}: {kind.First().Where}");
        Assert.Empty(places.Wrong);
    }

    private sealed class Places
    {
        public int Parts { get; private set; }

        public List<(string Kind, string Where)> Wrong { get; } = [];

        public void Read(string file, string source)
        {
            var lexer = new RustLexer(source);
            var parser = new RustParser(file, lexer.Tokens());
            if (lexer.Problem is null && parser.ParseFile() is var items && parser.Problem is null) Look(items, null, "a file");
        }

        private void Look(object? part, SourceSpan? around, string owner)
        {
            switch (part)
            {
                case null or string:
                    return;

                case IEnumerable several:
                    foreach (var each in several) Look(each, around, owner);
                    return;

                case ITuple tuple:
                    for (var at = 0; at < tuple.Length; at++) Look(tuple[at], around, owner);
                    return;
            }

            var type = part.GetType();
            if (type.IsEnum || type.Namespace != typeof(RustParser).Namespace) return;

            if (type.GetProperty("Span")?.GetValue(part) is SourceSpan span)
            {
                Parts++;
                var kind = $"{type.Name} of {owner}";
                if (Compared(span.EndLine, span.EndColumn, span.Line, span.Column) <= 0) Wrong.Add(($"{kind} ends before it starts", $"{span.File} {Shown(span)}"));
                else if (around is not null && (Compared(span.Line, span.Column, around.Line, around.Column) < 0 || Compared(span.EndLine, span.EndColumn, around.EndLine, around.EndColumn) > 0))
                    Wrong.Add(($"{kind} is outside it", $"{span.File} {Shown(span)}, outside {Shown(around)}"));

                around = span;
            }

            foreach (var property in type.GetProperties().Where(property => property.Name != "Span" && property.GetIndexParameters().Length == 0))
                Look(property.GetValue(part), around, type.Name);
        }

        private static int Compared(int line, int column, int otherLine, int otherColumn) => (line, column).CompareTo((otherLine, otherColumn));

        private static string Shown(SourceSpan span) => $"{span.Line}:{span.Column} to {span.EndLine}:{span.EndColumn}";
    }
}
