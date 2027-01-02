using System.Text;
using FixFinder.Core.Analysis.Checks;
using FixFinder.Core.Analysis.Frontends;
using FixFinder.Core.Analysis.Ir;
using Xunit.Abstractions;

namespace FixFinder.Tests;

/// <summary>
/// Mangled source, fed to the parsers FixFinder wrote itself.
/// </summary>
/// <remarks>
/// Python, Java, C# and Go are read by their own compilers' parsers, which have met every kind of broken program there
/// is. JavaScript, C, C++, Rust, PHP, Bash, Kotlin and Swift are read by parsers written here, and those have only met the programs somebody thought to
/// try - one of them has already hung on a class member it did not expect. Students hand in code that is half written,
/// mid-edit or pasted wrong, so these have to survive anything.
/// <para>
/// The contract is the one the parsers set themselves: none of them throws, anywhere, so trouble is reported through
/// their Problem instead - and nothing may hang. An exception on any input is therefore a bug by their own design, and
/// so is a parse that does not come back. The analyses that run over whatever the parser made of it are held to the
/// same, because a half-read program is exactly what they will be given.
/// </para>
/// <para>
/// Every case comes from a fixed seed, so a failure names a case that can be run again exactly.
/// </para>
/// </remarks>
public class FrontendFuzzTests(ITestOutputHelper output) : IDisposable
{
    /// <summary>
    /// How many damaged programs each starting program is turned into. Sixty keeps the suite quick; set
    /// FIXFINDER_FUZZ_CASES for a deep sweep, and FIXFINDER_FUZZ_SEED to explore different damage from the same starts.
    /// </summary>
    private static readonly int CasesPerSeed =
        int.TryParse(Environment.GetEnvironmentVariable("FIXFINDER_FUZZ_CASES"), out var asked) && asked > 0 ? asked : 60;

    private static readonly int SeedOffset =
        int.TryParse(Environment.GetEnvironmentVariable("FIXFINDER_FUZZ_SEED"), out var offset) ? offset : 0;

    /// <summary>
    /// Far longer than any honest parse takes - they take milliseconds - so a parse still going after this is stuck, not
    /// slow. Generous on purpose: a real hang never ends, so a longer limit loses nothing in catching one, and a limit
    /// tuned to this machine's speed only turns a slower machine's ordinary pace into a failure.
    /// </summary>
    private static readonly TimeSpan LongestParse = TimeSpan.FromSeconds(30);

    private readonly TempFolder _temp = new();

    public void Dispose()
    {
        _temp.Dispose();
        GC.SuppressFinalize(this);
    }

    /// <summary>Pieces that, dropped into the middle of a program, are most likely to confuse a parser.</summary>
    private static readonly string[] Awkward =
    [
        "{", "}", "(", ")", "[", "]", "\"", "'", "`", "/*", "*/", "//", "\\", "\n", ";", ",", "<", ">", "...", "=>",
        "?.", "${", "/", "#", "#define X", "#if 1", "#endif", "#include <", "*", "&", "->", "::", "template <", "class ",
        "function", "=", "==", "!", "?", ":", "0x", "1e", ".", "\"unterminated", "'\\", "/[", "@", "\t\t", "é", "\0",
    ];

    private static readonly string[] JavaScript =
    [
        """
        const basket = ["apples", "bread"];
        function total(items) {
            let sum = 0;
            for (const item of items) { sum += item.price ?? 0; }
            return sum / items.length;
        }
        class Till {
            #count = 0;
            add(x) { this.#count++; return x?.price; }
            static make() { return new Till(); }
        }
        const pick = (a, b = 2) => `${a}-${b}`;
        const found = /ab+c/gi.test("abbc");
        async function load() { const r = await fetch("x"); return r?.body?.length; }
        """,
        """
        const counts = {};
        for (let i = 0; i <= words.length; i++) {
            counts[words[i]] = (counts[words[i]] || 0) + 1;
        }
        const { a, b: [c, ...rest] } = counts;
        label: while (true) { if (a) break label; else continue; }
        switch (typeof a) { case "string": x = a / 2; break; default: throw new Error("no"); }
        """,
    ];

    private static readonly string[] C =
    [
        """
        #include <stdio.h>
        #include <stdlib.h>
        #define SIZE 3
        struct point { int x; int y; };
        typedef int (*compare)(const void *, const void *);
        static int total_of(const int *lines, int count) {
            int total = 0;
            for (int i = 0; i < count; i++) { total += lines[i]; }
            return total;
        }
        int main(void) {
            int *lines = malloc(SIZE * sizeof(int));
            if (lines == NULL) return 1;
            struct point p = { .x = 1, .y = 2 };
            lines[0] = p.x ? 1 : 0;
            printf("%d\n", total_of(lines, SIZE));
            free(lines);
            return 0;
        }
        """,
        """
        #include <iostream>
        #include <vector>
        template <typename T> T biggest(const std::vector<T>& items) {
            T best = items[0];
            for (auto& item : items) if (item > best) best = item;
            return best;
        }
        class Stock { public: int *levels = new int[3]; ~Stock() { delete[] levels; } };
        int main() {
            std::vector<int> v{3, 1, 2};
            auto f = [&](int x) -> int { return x * 2; };
            std::cout << biggest(v) << f(4) << std::endl;
            return 0;
        }
        """,
    ];

    private static readonly string[] Php =
    [
        """
        <?php
        namespace Shop;
        use InvalidArgumentException;
        final class Till implements \Countable
        {
            private array $items = [];
            public function __construct(private readonly string $name = "till") {}
            public function add(string $item, int $price): static { $this->items[$item] = ($this->items[$item] ?? 0) + $price; return $this; }
            public function count(): int { return count($this->items); }
            public function mean(): float { return array_sum($this->items) / count($this->items); }
        }
        function best(?array $marks, int ...$more): ?int
        {
            if (!$marks) { throw new InvalidArgumentException("no {$more[0]} marks"); }
            foreach ($marks as $at => $mark) { if ($mark > max($marks)) { unset($marks[$at]); } }
            return match (true) { count($marks) > 1 => $marks[0], default => null };
        }
        echo (new Till())->add("tea", 2)->mean(), best([1, 2]);
        """,
        """
        <html><body>
        <?php if (isset($_GET['name'])): ?>
            <p>Hello <?= htmlspecialchars($_GET['name']) ?></p>
        <?php else: $text = <<<END
            Nobody, $name and {$rows[0]['x']}
            END; echo $text; endif;
        $rows = array_map(fn ($row) => [...$row, 'x' => 1], [[1], [2]]);
        ['a' => $a, 'b' => [$b, ]] = $rows;
        for ($i = 0, $n = count($rows); $i < $n; $i++) { switch ($i % 2) { case 0: continue 2; default: break; } }
        $file = fopen("a.txt", "r"); while (($line = fgets($file)) !== false) { $a .= trim($line); } fclose($file);
        ?>
        </body></html>
        """,
    ];

    private static readonly string[] Bash =
    [
        """
        #!/usr/bin/env bash
        set -euo pipefail
        declare -A ages=([Ada]=36 ["Alan Turing"]=41)
        marks=(70 80 [5]=90); marks+=(60)
        average() {
          local -a given=("$@"); local total=0 mark
          for mark in "${given[@]}"; do (( total += mark )) || true; done
          (( ${#given[@]} )) || { echo "none" >&2; return 1; }
          echo $(( total / ${#given[@]} * 2 ** 1 ))
        }
        while IFS=, read -r name mark; do
          [[ $mark =~ ^[0-9]+$ && ( -n $name || $mark -ge 50 ) ]] && echo "${name^^}: ${mark:-0}"
        done < <(printf '%s\n' "Ada,70" "Alan,x") | sort -t: -k2 | tee "${TMPDIR:-/tmp}/out.$$" >/dev/null
        average "${marks[@]:1:2}" || exit $?
        """,
        """
        for (( i = 0; i < 3; i++ )); do
          case "$1" in
            -h | --help) cat <<-END ;;
        	usage: ${0##*/} [-h] $(date +%Y)
        	END
            *.txt) until [ -z "${x:=}" ]; do x=${x#?}; done ;&
            *) if ! grep -q "$1" <<< "`echo hi`"; then echo $'a\tb' {1..5} "$((i<<1))"; elif [ "$1" = "" ]; then :; else break; fi ;;
          esac
        done
        function tidy { sed 's/a/b/' "$1" 2>&1 & wait $!; }
        select pick in a b; do eval "echo \$pick"; break; done
        """,
    ];

    private static readonly string[] Rust =
    [
        """
        use std::collections::HashMap;
        const LEAST: usize = 3;
        #[derive(Debug, Clone)]
        struct Student<'a> { name: &'a str, marks: Vec<i32> }
        impl<'a> Student<'a> {
            fn best(&self) -> Option<i32> { self.marks.iter().copied().max() }
            fn last(&self) -> i32 { self.marks[self.marks.len() - 1] }
        }
        fn counts(words: &[String]) -> HashMap<&str, usize> {
            let mut seen = HashMap::new();
            for (i, word) in words.iter().enumerate() {
                if i < LEAST { *seen.entry(word.as_str()).or_insert(0) += 1; }
            }
            seen
        }
        fn main() {
            let ana = Student { name: r#"An"a"#, marks: vec![70, 80] };
            println!("{} {:?} {}", ana.name, ana.best(), ana.last() as f64 / 2.0);
        }
        """,
        """
        enum Shape { Circle(f64), Oblong { wide: f64, high: f64 }, Nothing }
        fn area(shape: &Shape) -> f64 {
            match shape {
                Shape::Circle(r) if *r > 0.0 => 3.14 * r.powi(2),
                Shape::Oblong { wide, high } => wide * high,
                Shape::Circle(_) | Shape::Nothing => 0.0,
            }
        }
        fn halve(mut left: u64) -> Result<u32, String> {
            let mut rounds = 0u32;
            let ended = 'out: loop {
                while left > 1 { left /= 2; rounds += 1; if rounds > 0xFF { break 'out false; } }
                break true;
            };
            let Some(first) = Some(rounds) else { return Err(format!("{left}")); };
            let add = |a: u32| -> u32 { a + first };
            if let (true, 1..=9) = (ended, add(1)) { Ok(first) } else { Err("no".to_string())? }
        }
        """,
    ];

    private static readonly string[] Swift =
    [
        """"
        import Foundation
        indirect enum Tree<Item> { case leaf; case node(Tree, value: Item, Tree) }
        struct Student: Equatable { let name: String; var marks: [Int] = []; var best: Int { marks.max() ?? 0 } }
        extension Array where Element == Int { mutating func drop(first count: Int = 1) { removeFirst(Swift.min(count, self.count)) } }
        func best(of marks: [String: Int], atLeast least: Int = 50) throws -> (String, Int)? {
            guard !marks.isEmpty, let top = marks.max(by: { $0.value < $1.value }) else { return nil }
            defer { print("done") }
            return top.value >= least ? (top.key, top.value) : nil
        }
        outer: for (place, name) in ["Ada", "Alan"].enumerated() where name.count > 2 { for i in stride(from: 10, to: 0, by: -3) { if i < place { continue outer } else { break } } }
        var text = """
            line \(ages["Ada"]! + 1) of "these" \(ages.isEmpty ? "none" : "\(ages.count)")
            """
        switch (1, 2) { case (0, _): break; case (1...5, let high) where high > 3: print(high); default: fallthrough }
        do { _ = try best(of: [:]) } catch BankError.tooLittle(let short) { print(short) } catch { print(error) }
        print([3, 1].map { [weak self] (n: Int) -> Int in n << 1 &+ 2 }, #"raw \#(1)"#, Student(name: "a")?.best as? Int ?? 0)
        """",
    ];

    private static readonly string[] Kotlin =
    [
        """"
        package school.marks
        import kotlin.math.max as larger
        data class Student(val name: String, var marks: List<Int> = emptyList()) { val best get() = marks.maxOrNull() ?: 0 }
        sealed interface Shape { class Circle(val r: Double) : Shape; object Nothing : Shape }
        fun <T : Comparable<T>> List<T>.top(count: Int = 1, by: (T) -> T = { it }): List<T> = sortedByDescending(by).take(count)
        fun area(shape: Shape?): Double = when (shape) { is Shape.Circle -> 3.14 * shape.r * shape.r; null, Shape.Nothing -> 0.0 }
        fun main(args: Array<String>) {
            val ages = mutableMapOf("Ada" to 36, "Alan" to 41); ages["Grace"] = 85
            outer@ for ((index, name) in ages.keys.withIndex()) { for (i in 10 downTo 0 step 3) { if (i < index) continue@outer else break } }
            val text = """line ${ages["Ada"]!! + 1} of "$args" ${if (ages.isEmpty()) "none" else "${ages.size}"}
                done""".trimMargin()
            println(Student("Ada", listOf(70, 80)).copy(name = "x").marks.top(2) { -it }.map { (it * 2) shr 1 })
        }
        """",
        """
        class Account private constructor(private val owner: String?) : Comparable<Account> {
            var balance: Int = 0
                private set(value) { field = if (value < 0) throw IllegalArgumentException("$value") else value }
            lateinit var note: String
            companion object { const val LIMIT = 1_000L; @JvmStatic fun of(name: String) = Account(name).apply { balance = 5; note = "" } }
            override operator fun compareTo(other: Account) = balance.compareTo(other.balance)
            tailrec fun halve(n: Int = balance): Int = if (n <= 1) n else halve(n / 2)
            fun tried(): Int? = try { owner?.length?.let { it + 1 } ?: return null } catch (e: Exception) { e.message!!.length } finally { println('\'') }
        }
        /* one /* two */ */
        fun run(vararg all: Int) { var i = 0; do { i++; if (i in all || i !in 1..9) continue } while (i < all.size); while (true) { break } }
        """,
    ];

    /// <summary>One of five kinds of damage, done to a program at a place the seed picks.</summary>
    private static (string Source, string What) Mangle(string source, Random random)
    {
        if (source.Length == 0) return (Awkward[random.Next(Awkward.Length)], "empty, then a piece added");

        var at = random.Next(source.Length);
        var length = random.Next(1, Math.Min(40, source.Length - at) + 1);

        return random.Next(5) switch
        {
            0 => (source.Remove(at, length), $"{length} characters cut at {at}"),
            1 => (source.Insert(at, source.Substring(at, length)), $"{length} characters doubled at {at}"),
            2 => (source.Insert(at, Awkward[random.Next(Awkward.Length)]), $"a piece dropped in at {at}"),
            3 => (source[..at], $"cut off after {at} characters"),
            _ => (Swapped(source, random), "two stretches swapped"),
        };
    }

    private static string Swapped(string source, Random random)
    {
        var first = random.Next(source.Length);
        var second = random.Next(source.Length);
        var (a, b) = (Math.Min(first, second), Math.Max(first, second));
        var length = Math.Min(20, Math.Min(b - a, source.Length - b));

        if (length <= 0) return source;

        return source[..a] + source.Substring(b, length) + source.Substring(a + length, b - a - length) +
               source.Substring(a, length) + source[(b + length)..];
    }

    private async Task<List<string>> AttackAsync(string[] seeds, string extension, Func<IReadOnlyList<string>, Task<IrProgram>> read, int seed)
    {
        seed += SeedOffset;
        var random = new Random(seed);
        var failures = new List<string>();
        var index = 0;

        // How long each case took, so a reader that is slow but not yet stuck shows up before it becomes a timeout on a
        // slower machine - which is how a pathological input first shows itself.
        var slowest = new List<(double Milliseconds, int Case, string What)>();

        // Each starting program twice: with Unix line endings and with Windows ones, set here rather than inherited. The
        // programs are written inside this file, and a fresh Windows checkout gives it CRLF where this copy has LF - so
        // left to the checkout, the same seed damaged different programs on different machines, and "seed 1972, case 7"
        // named a different program on CI than here. Setting the endings makes the seed mean the same thing everywhere,
        // and doing both covers what students on Windows actually hand in.
        var starts = seeds.SelectMany(program => new[] { program.ReplaceLineEndings("\n"), program.ReplaceLineEndings("\r\n") });

        foreach (var original in starts)
        {
            var source = original;

            for (var round = 0; round < CasesPerSeed; round++, index++)
            {
                // Damage piles up across a run, the way a half-finished edit does, rather than always starting clean.
                if (random.Next(4) == 0) source = original;

                var (mangled, what) = Mangle(source, random);
                source = mangled;

                var file = Path.Combine(_temp.Path, $"case{index}{extension}");
                await File.WriteAllTextAsync(file, source, Encoding.UTF8);

                var clock = System.Diagnostics.Stopwatch.StartNew();
                var trouble = await TryAsync(file, read);
                clock.Stop();

                slowest.Add((clock.Elapsed.TotalMilliseconds, index, what));

                if (trouble is null) continue;

                var shown = source.Length > 160 ? source[..160] + "…" : source;
                failures.Add($"seed {seed}, case {index} ({what}): {trouble}\n    {shown.Replace("\n", "\n    ")}");
            }
        }

        foreach (var (milliseconds, slowCase, what) in slowest.OrderByDescending(s => s.Milliseconds).Take(3))
        {
            output.WriteLine($"slowest: seed {seed}, case {slowCase} ({what}) took {milliseconds:0} ms");
        }

        return failures;
    }

    /// <summary>What went wrong with one case, or null when the parser and the analyses behaved.</summary>
    private static async Task<string?> TryAsync(string file, Func<IReadOnlyList<string>, Task<IrProgram>> read)
    {
        var (program, readingTrouble) = await TimedAsync(() => read([file]), "reading it");
        if (readingTrouble is not null) return readingTrouble;

        var (_, analysingTrouble) = await TimedAsync(() =>
        {
            AbstractChecks.Run(program!, new SourceText());
            PerformanceChecks.Run(program!, new SourceText());
            return Task.FromResult(true);
        }, "the analyses of what it read");

        return analysingTrouble;
    }

    /// <summary>
    /// Runs one piece of work, and says what went wrong if it threw or never came back.
    /// </summary>
    /// <remarks>
    /// The clock starts when the work does, not when it is handed over. The suite runs these alongside tests that
    /// compile and run whole programs, and on a busy CI runner a job that takes a millisecond can wait a long time for a
    /// thread to run on: counted from the hand-over, two such jobs once looked like ten-second hangs (CI run on 33b1c7b,
    /// 2026-09-25) when the same programs, reproduced exactly, finished in a millisecond here. Waiting for a thread is the
    /// machine being busy, not the reader being stuck.
    /// </remarks>
    private static async Task<(T? Value, string? Trouble)> TimedAsync<T>(Func<Task<T>> work, string what)
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        var running = Task.Run(() =>
        {
            started.TrySetResult();
            return work();
        });

        await started.Task;

        try
        {
            return (await running.WaitAsync(LongestParse), null);
        }
        catch (TimeoutException)
        {
            return (default, $"{what} was still going {LongestParse.TotalSeconds:0} seconds after it started");
        }
        catch (Exception ex)
        {
            return (default, $"{what} threw {ex.GetType().Name}: {ex.Message}{Where(ex)}");
        }
    }

    /// <summary>The innermost line of FixFinder's own code the exception came from, so a failure says where to look.</summary>
    private static string Where(Exception ex) =>
        (ex.StackTrace ?? "").Split('\n')
            .Select(line => line.Trim())
            .FirstOrDefault(line => line.Contains("FixFinder.Core", StringComparison.Ordinal)) is { } frame
            ? $"\n    at {frame}"
            : "";

    private void Report(List<string> failures)
    {
        foreach (var failure in failures) output.WriteLine(failure);

        Assert.True(failures.Count == 0,
            $"{failures.Count} mangled programs broke the reader:\n\n{string.Join("\n\n", failures.Take(5))}");
    }

    [Fact]
    public async Task TheJavaScriptReaderSurvivesAnythingItIsGiven()
    {
        Report(await AttackAsync(JavaScript, ".js", files => JavaScriptFrontend.ReadAsync(files), seed: 20260925));
    }

    [Fact]
    public async Task TheRustReaderSurvivesAnythingItIsGiven()
    {
        Report(await AttackAsync(Rust, ".rs", files => RustFrontend.ReadAsync(files), seed: 2015));
    }

    [Fact]
    public async Task ThePhpReaderSurvivesAnythingItIsGiven()
    {
        Report(await AttackAsync(Php, ".php", files => PhpFrontend.ReadAsync(files), seed: 1995));
    }

    [Fact]
    public async Task TheSwiftReaderSurvivesAnythingItIsGiven()
    {
        Report(await AttackAsync(Swift, ".swift", files => SwiftFrontend.ReadAsync(files), seed: 2014));
    }

    [Fact]
    public async Task TheKotlinReaderSurvivesAnythingItIsGiven()
    {
        Report(await AttackAsync(Kotlin, ".kt", files => KotlinFrontend.ReadAsync(files), seed: 2011));
    }

    [Fact]
    public async Task TheBashReaderSurvivesAnythingItIsGiven()
    {
        Report(await AttackAsync(Bash, ".sh", files => BashFrontend.ReadAsync(files), seed: 1989));
    }

    [Fact]
    public async Task TheCReaderSurvivesAnythingItIsGiven()
    {
        Report(await AttackAsync([C[0]], ".c", files => CFrontend.ReadAsync(files), seed: 1972));
    }


    [Fact]
    public async Task TheCppReaderSurvivesAnythingItIsGiven()
    {
        Report(await AttackAsync([C[1]], ".cpp", files => CFrontend.ReadAsync(files), seed: 1985));
    }
}
