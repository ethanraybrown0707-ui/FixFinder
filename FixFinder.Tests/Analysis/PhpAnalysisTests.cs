using FixFinder.Core.Analysis.Checks;
using FixFinder.Core.Analysis.Frontends;
using Xunit.Abstractions;

namespace FixFinder.Tests;

/// <summary>
/// PHP programs read by Axiom's own reader and followed value by value: pairs that differ in one thing, the wrong one drawing
/// exactly what it should and the right one nothing. What each does was seen in PHP 8.4.29. Many of the right ones are shapes of
/// code in three open-source projects - 807 files - that the analyses were wrong about when their claims were read against the code.
/// </summary>
public class PhpAnalysisTests(ITestOutputHelper output) : IDisposable
{
    private readonly TempFolder _temp = new();

    public void Dispose()
    {
        _temp.Dispose();
        GC.SuppressFinalize(this);
    }

    /// <summary>What the program is about, its code after the opening tag, and what is found in it: each check, without "analysis-", and its line.</summary>
    public static TheoryData<string, string, string> Programs => new()
    {
        { "an average of nothing", """
            function average(array $marks): float
            {
                return array_sum($marks) / count($marks);
            }
            """, "division-by-zero@4" },
        { "an average that asks count first", """
            function average(array $marks): float
            {
                if (count($marks) === 0) {
                    return 0;
                }
                return array_sum($marks) / count($marks);
            }
            """, "" },
        { "an average that asks count as a truth", """
            function average(array $marks): float
            {
                return count($marks) ? array_sum($marks) / count($marks) : 0.0;
            }
            """, "" },
        { "an average that asks empty first", """
            function average(array $marks): float
            {
                if (empty($marks)) {
                    return 0;
                }
                return array_sum($marks) / count($marks);
            }
            """, "" },
        { "an average that asks !$marks first", """
            function average(array $marks): float
            {
                if (!$marks) {
                    return 0;
                }
                return array_sum($marks) / count($marks);
            }
            """, "" },
        { "an average over at least one", """
            function average(array $marks): float
            {
                return array_sum($marks) / max(count($marks), 1);
            }
            """, "" },
        { "fdiv, which gives INF and stops nothing", """
            function share(float $total, float $people): float
            {
                return fdiv($total, $people);
            }
            """, "" },

        // What a caller passes is the caller's to keep from 0, as in every other language here.
        { "a division by what the caller passes", """
            function share(int $total, int $people): float
            {
                return $total / $people;
            }
            """, "" },
        { "a division its own catch takes", """
            function share(int $total, int $people): float
            {
                try {
                    return $total / $people;
                } catch (DivisionByZeroError) {
                    return 0;
                }
            }
            """, "" },

        // Exception does not take a DivisionByZeroError, which is an Error.
        { "a division whose catch is of the other family", """
            function share(int $total): float
            {
                $people = 0;
                try {
                    return $total / $people;
                } catch (Exception $e) {
                    return 0;
                }
            }
            """, "division-by-zero@6" },

        { "the largest of nothing", """
            function best(array $marks): int
            {
                return max($marks);
            }
            """, "empty-collection@4" },
        { "the largest where === [] was asked", """
            function best(array $marks): ?int
            {
                return $marks === [] ? null : max($marks);
            }
            """, "" },
        { "the largest where == [] was asked", """
            function best(array $marks): ?int
            {
                if ($marks == []) {
                    return null;
                }
                return max($marks);
            }
            """, "" },
        { "the largest where !== [] was asked, the other way round", """
            function best(array $marks): int
            {
                if ([] !== $marks) {
                    return max($marks);
                }
                return 0;
            }
            """, "" },
        { "the largest where it is known to be empty", """
            function best(array $marks): int
            {
                if ($marks === []) {
                    return max($marks);
                }
                return 0;
            }
            """, "empty-collection@5" },

        { "a method on what may be null", """
            class User { public function name(): string { return "Ada"; } }
            function greeting(?User $user): string
            {
                return "Hi " . $user->name();
            }
            """, "null-used@5" },
        { "a method after ?->", """
            class User { public function name(): string { return "Ada"; } }
            function greeting(?User $user): string
            {
                return "Hi " . ($user?->name() ?? "nobody");
            }
            """, "" },
        { "a method after a test", """
            class User { public function name(): string { return "Ada"; } }
            function greeting(?User $user): string
            {
                if ($user === null) {
                    return "Hi";
                }
                return "Hi " . $user->name();
            }
            """, "" },
        { "a method after instanceof", """
            class User { public function name(): string { return "Ada"; } }
            function greeting(?User $user): string
            {
                return $user instanceof User ? $user->name() : "nobody";
            }
            """, "" },
        { "an item with ??, of what may be null", """
            function size(?array $options): int
            {
                return $options["size"] ?? 10;
            }
            """, "" },
        { "a loop over what may be null", """
            function total(?array $marks): int
            {
                $total = 0;
                foreach ($marks as $mark) {
                    $total += $mark;
                }
                return $total;
            }
            """, "null-used@5" },
        { "a loop over ?? []", """
            function total(?array $marks): int
            {
                $total = 0;
                foreach ($marks ?? [] as $mark) {
                    $total += $mark;
                }
                return $total;
            }
            """, "" },

        // The same type asked about twice on one way through has one answer.
        { "what one instanceof ruled in, a second rules in too", """
            class Cat { public function purr(): string { return "purr"; } }
            function sound(mixed $animal): string
            {
                $cat = null;
                if ($animal instanceof Cat) {
                    $cat = $animal;
                }
                if ($animal instanceof Cat) {
                    return $cat->purr();
                }
                return "";
            }
            """, "" },

        { "a call without an argument it needs", """
            function area(int $width, int $height): int
            {
                return $width * $height;
            }
            echo area(3);
            """, "wrong-arguments@6" },
        { "a call without an argument it can do without", """
            function area(int $width, int $height = 1): int
            {
                return $width * $height;
            }
            echo area(3);
            """, "" },
        { "null for an int", """
            function twice(int $number): int
            {
                return $number * 2;
            }
            echo twice(null);
            """, "type-mismatch@6" },
        { "null for an int that may be null", """
            function twice(?int $number): int
            {
                return ($number ?? 0) * 2;
            }
            echo twice(null);
            """, "" },
        { "what the function refuses", """
            function share(int $total, int $people): float
            {
                if ($people <= 0) {
                    throw new InvalidArgumentException("nobody");
                }
                return $total / $people;
            }
            echo share(10, 0);
            """, "contract-broken@9" },

        { "a binary search that keeps the middle", """
            function position(array $marks, int $wanted): int
            {
                $low = 0;
                $high = count($marks) - 1;
                while ($low < $high) {
                    $middle = intdiv($low + $high, 2);
                    if ($marks[$middle] < $wanted) {
                        $low = $middle;
                    } else {
                        $high = $middle;
                    }
                }
                return $low;
            }
            """, "loop-can-get-stuck@6" },
        { "a binary search that goes past the middle", """
            function position(array $marks, int $wanted): int
            {
                $low = 0;
                $high = count($marks) - 1;
                while ($low < $high) {
                    $middle = intdiv($low + $high, 2);
                    if ($marks[$middle] < $wanted) {
                        $low = $middle + 1;
                    } else {
                        $high = $middle;
                    }
                }
                return $low;
            }
            """, "" },
        { "a loop nothing moves on", """
            function countdown(int $left): void
            {
                while ($left > 0) {
                    echo $left;
                }
            }
            """, "loop-never-ends@4" },
        { "a loop that takes one out each time round", """
            function drained(array $items): int
            {
                $total = 0;
                while (count($items) > 0) {
                    $total += array_pop($items);
                }
                return $total;
            }
            """, "" },
        { "recursion with no way out", """
            function down(int $left): int
            {
                return down($left - 1);
            }
            """, "recursion-never-ends@4" },
        { "a number above one value and below a smaller one", """
            function inRange(int $mark): bool
            {
                if ($mark > 100 && $mark < 0) {
                    return false;
                }
                return true;
            }
            """, "never-true@4" },

        // strpos gives a place or false, and 0 is a place.
        { "a place that may be 0 with 1 added", """
            function share(string $text): float
            {
                $at = strpos($text, "x");
                if ($at === false) {
                    return 0;
                }
                return 100 / ($at + 1);
            }
            """, "" },

        { "a total each time round replaces", """
            function total(array $prices): int
            {
                $total = 0;
                foreach ($prices as $price) {
                    $total = $price;
                }
                return $total;
            }
            """, "total-replaced-each-time@6" },
        { "a change to a copy", """
            function reset_count(int $clicks): void
            {
                $clicks = 0;
            }
            """, "parameter-change-lost@4" },
        { "a change to the caller's own variable", """
            function reset_count(int &$clicks): void
            {
                $clicks = 0;
            }
            """, "" },
        { "an object changed and the call refused", """
            class Account
            {
                private int $balance = 10;
                public function withdraw(int $amount): void
                {
                    $this->balance -= $amount;
                    if ($this->balance < 0) {
                        throw new InvalidArgumentException("not enough");
                    }
                }
            }
            """, "changed-before-refusing@9" },
        { "a count one method forgets", """
            class Pile
            {
                private array $items = [];
                private int $size = 0;
                public function push(string $item): void { $this->items[] = $item; $this->size++; }
                public function pop(): ?string { return array_pop($this->items); }
                public function size(): int { return $this->size; }
            }
            """, "count-out-of-step@7" },
        { "a count every method keeps", """
            class Pile
            {
                private array $items = [];
                private int $size = 0;
                public function push(string $item): void { array_push($this->items, $item); $this->size++; }
                public function pop(): ?string { $this->size--; return array_shift($this->items); }
                public function tidy(): void { sort($this->items); }
                public function size(): int { return $this->size; }
            }
            """, "" },

        { "a file read after it is closed", """
            function second(string $path): string
            {
                $file = fopen($path, "r");
                $first = fgets($file);
                fclose($file);
                return $first . fgets($file);
            }
            """, "used-after-close@7" },
        { "a file closed twice", """
            function closed(string $path): void
            {
                $file = fopen($path, "r");
                fclose($file);
                fclose($file);
            }
            """, "used-after-close@6" },
        { "a file closed, and opened again", """
            function second(string $path): string|false
            {
                $file = fopen($path, "r");
                if ($file === false) {
                    return false;
                }
                fclose($file);
                $file = fopen($path, "r");
                $first = fgets($file);
                fclose($file);
                return $first;
            }
            """, "" },
        { "a file closed, and given to what may open it again", """
            function opened(&$file, string $path): void { $file = fopen($path, "r"); }
            function second(string $path): string|false
            {
                $file = fopen($path, "r");
                fclose($file);
                opened($file, $path);
                return fgets($file);
            }
            """, "" },

        // PHP closes a file as soon as nothing holds it.
        { "a file nothing closes", """
            function first(string $path): string|false
            {
                $file = fopen($path, "r");
                return fgets($file);
            }
            """, "" },
        { "a variable something else can change", """
            function counted(array $rows): float
            {
                $seen = 0;
                array_walk($rows, function ($row) use (&$seen) { $seen++; });
                return $seen > 0 ? 100 / $seen : 0;
            }
            """, "" },
    };

    [Theory]
    [MemberData(nameof(Programs))]
    public async Task TheWrongOneIsFoundAndTheRightOneIsNot(string about, string code, string expected)
    {
        var findings = await FoundAsync(code);
        foreach (var finding in findings) output.WriteLine($"{about}: line {finding.Span.Line}: {finding.Message}");

        Assert.Equal(expected, string.Join(" ", findings.Select(Named).Order(StringComparer.Ordinal)));
    }

    /// <summary>What a page is sent, a person types or a program is started with, and where it is run or printed: each check and its line.</summary>
    public static TheoryData<string, string, string> FromOutside => new()
    {
        { "joined into SQL", """
            $db = new PDO("sqlite::memory:");
            $db->query("SELECT * FROM people WHERE name = '" . $_GET["name"] . "'");
            """, "sql-injection@3" },
        { "joined into SQL a variable holds", """
            function named($db)
            {
                $name = trim($_POST["name"] ?? "");
                $sql = "SELECT * FROM people WHERE name = '$name'";
                return $db->query($sql);
            }
            """, "sql-injection@6" },
        { "given to execute", """
            $db = new PDO("sqlite::memory:");
            $statement = $db->prepare("SELECT * FROM people WHERE name = ?");
            $statement->execute([$_GET["name"]]);
            """, "" },
        { "made a number of", """
            $db = new PDO("sqlite::memory:");
            $id = (int) $_GET["id"];
            $db->query("SELECT * FROM people WHERE id = $id");
            $db->query(sprintf("SELECT * FROM people WHERE id = %d", $_GET["id"]));
            """, "" },
        { "escaped", """
            $link = mysqli_connect("localhost", "me", "", "shop");
            mysqli_query($link, "SELECT * FROM people WHERE name = '" . mysqli_real_escape_string($link, $_GET["name"]) . "'");
            """, "" },
        { "not escaped", """
            $link = mysqli_connect("localhost", "me", "", "shop");
            mysqli_query($link, "SELECT * FROM people WHERE name = '" . $_GET["name"] . "'");
            """, "sql-injection@3" },
        { "one of the program's own answers", """
            $db = new PDO("sqlite::memory:");
            $sort = $_GET["sort"] ?? "name";
            if (!in_array($sort, ["name", "mark"], true)) {
                $sort = "name";
            }
            $db->query("SELECT * FROM people ORDER BY $sort");
            """, "" },
        { "looked up in the program's own", """
            $page = $_GET["page"];
            $titles = ["home" => "Home", "help" => "Help"];
            if (isset($titles[$page])) {
                echo "<h1>$page</h1>";
            }
            """, "" },
        { "checked before it is used, in no variable", """
            if (!ctype_alnum($_GET["name"])) {
                exit;
            }
            echo "Hello {$_GET["name"]}";
            """, "" },
        { "a pattern's answer compared with 1", """
            $name = $_GET["name"];
            if (preg_match('/^\w+$/', $name) !== 1) {
                exit;
            }
            echo $name;
            """, "" },
        { "a query that is not of a database", """
            $paths = new DOMXPath(new DOMDocument());
            $paths->query("//person[@name='" . $_GET["name"] . "']");
            """, "" },
        { "printed into the page", "echo '<h1>', $_GET['title'], '</h1>';", "page-injection@2" },
        { "printed with <?=", "?>\n<h1><?= $_GET['title'] ?></h1>\n<?php", "page-injection@3" },
        { "printed by the program's own function", """
            function heading(string $title): void
            {
                echo "<h1>$title</h1>";
            }
            heading($_GET["title"]);
            """, "page-injection@6" },
        { "printed as text", "echo '<h1>', htmlspecialchars($_GET['title']), '</h1>';", "" },
        { "printed as something that is not a page", """
            header("Content-Type: text/plain");
            echo $_GET["title"];
            """, "" },
        { "typed, and printed back", "echo readline('Name: ');", "" },
        { "typed, and run", "system('ping ' . readline('Host: '));", "command-injection@2" },
        { "typed, and run as one argument", "system('ping ' . escapeshellarg(readline('Host: ')));", "" },
        { "what the program is started with, in backticks", "echo `ping {$argv[1]}`;", "command-injection@2" },
        { "typed, and run as PHP", "$sum = readline('Sum: ');\neval('echo ' . $sum . ';');", "code-injection@3" },
    };

    [Theory]
    [MemberData(nameof(FromOutside))]
    public async Task TextFromOutsideIsFollowedToWhereItRuns(string about, string code, string expected)
    {
        var findings = (await FoundAsync(code)).Where(finding => finding.CheckId.EndsWith("-injection", StringComparison.Ordinal)).ToList();
        foreach (var finding in findings) output.WriteLine($"{about}: line {finding.Span.Line}: {finding.Message}");

        Assert.Equal(expected, string.Join(" ", findings.Select(Named)));
    }

    /// <summary>What is said, in the words PHP itself was seen to give.</summary>
    public static TheoryData<string, string> Messages => new()
    {
        { "function share(int $total, array $people) {\n    return $total % count($people);\n}\n",
          "`count($people)` is 0 when `$people` is empty, so `$total % count($people)` fails with a DivisionByZeroError" },
        { "function title() {\n    $report = null;\n    return $report->title;\n}\n",
          "`$report` is null here, so reading `->title` gives null, with the warning \"Attempt to read property \"title\" on null\"" },
        { "function named() {\n    $report = null;\n    $report->title = \"Marks\";\n}\n",
          "`$report` is null here, so setting `->title` fails with the Error \"Attempt to assign property \"title\" on null\"" },
        { "function best() {\n    $marks = [];\n    return max($marks);\n}\n",
          "`$marks` is empty here, so `max($marks)` fails with the ValueError \"max(): Argument #1 ($value) must contain at least one element\"" },
        { "function closed(string $path) {\n    $file = fopen($path, 'r');\n    fclose($file);\n    return feof($file);\n}\n",
          "`$file` was closed on line 4, so `feof($file)` fails with a TypeError: \"supplied resource is not a valid stream resource\"" },
        { "echo $_COOKIE['name'];\n",
          "`echo` puts in the page, as it came, text sent to the page at line 2 - so HTML in it becomes part of the page, and a `<script>` runs in the browser of whoever reads it " +
          "(cross-site scripting). Put `htmlspecialchars()` round it, which makes the page show `<` rather than start a tag" },
        { "function reset_count(int $clicks) {\n    $clicks = 0;\n}\n",
          "`$clicks` holds a copy of what the caller of `reset_count` passes, so giving it `0` on line 3 changes nothing outside `reset_count`, and no line of `reset_count` reads it after; " +
          "to change the caller's variable, give the new value back with return and assign it there, or have `reset_count` take `&$clicks`, which is the caller's variable" },
    };

    [Theory]
    [MemberData(nameof(Messages))]
    public async Task WhatIsSaidIsWhatPhpDoes(string code, string said) => Assert.Equal(said, Assert.Single(await FoundAsync(code)).Message);

    private static string Named(AnalysisFinding finding) => $"{finding.CheckId["analysis-".Length..]}@{finding.Span.Line}";

    private async Task<IReadOnlyList<AnalysisFinding>> FoundAsync(string code)
    {
        var path = Path.Combine(_temp.Path, "marks.php");
        await File.WriteAllTextAsync(path, "<?php\n" + code.ReplaceLineEndings("\n") + "\n");
        var program = await PhpFrontend.ReadAsync([path]);
        Assert.Empty(program.Problems);
        return AbstractChecks.Run(program, new SourceText());
    }
}
