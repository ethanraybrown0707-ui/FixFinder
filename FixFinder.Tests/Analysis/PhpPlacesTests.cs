using System.Collections;
using System.Runtime.CompilerServices;
using FixFinder.Core.Analysis.Frontends;
using FixFinder.Core.Analysis.Ir;

namespace FixFinder.Tests;

/// <summary>
/// Where each part of a PHP program is: every part ends after it starts, and inside the part it belongs to. What a finding
/// quotes, and the line it is on, are read from these places.
/// </summary>
public class PhpPlacesTests
{
    private const string Program = """
        <?php
        declare(strict_types=1);
        namespace Shop\Till;
        use InvalidArgumentException as Refused;
        interface Shown { public function show(): string; }
        enum Suit: string { case Hearts = 'H'; case Clubs = 'C'; }
        abstract class Report implements Shown
        {
            private array $lines = [], $kept = ['a' => 1, 2];
            public const MOST = 10;
            public function __construct(private readonly string $title = "Marks", protected ?int $size = null) {}
            public function show(): string { return $this->title . "{$this->lines[0]} and $this->title"; }
            public static function mean(int|float ...$marks): float { return array_sum($marks) / count($marks); }
        }
        function told(?int $mark, bool $sure, array &$seen): int
        {
            [$first, , 'x' => $third] = [1, 2, 'x' => 3];
            $seen[] = $first ?? $third;
            $shown = match (true) { $sure, $mark > 3 => 1, default => -1 };
            switch ($mark) {
                case 1:
                case 2: return $shown;
                default: $mark?->thing(...)(4);
            }
            for ($at = 0, $end = count($seen); $at < $end; $at++) { if (!isset($seen[$at])) continue; }
            do { $end--; } while ($end > 0 && $sure);
            foreach ($seen as $key => &$value) { $value = (int) $value ** 2; }
            try { throw new Refused("no"); } catch (Refused | \Exception $e) { echo $e->getMessage(), PHP_EOL; } finally { unset($seen[0]); }
            $add = function (int $a) use ($first): int { return $a + $first; };
            $double = fn ($a) => $a * 2;
            return $sure ? $add($double(2)) : Report::mean(...$seen);
        }
        ?>
        <p><?= told(1, true, $all) ?></p>
        """;

    [Fact]
    public void EveryPartIsWhereItsWordsAre()
    {
        var places = new Places();
        places.Read("a.php", Program.ReplaceLineEndings("\n"));
        Assert.True(places.Parts > 200, $"{places.Parts} parts were looked at");
        Assert.Empty(places.Wrong);
    }

    private sealed class Places
    {
        public int Parts { get; private set; }

        public List<(string Kind, string Where)> Wrong { get; } = [];

        public void Read(string file, string source)
        {
            var lexer = new PhpLexer(source);
            var parser = new PhpParser(file, lexer.Tokens());
            var statements = parser.ParseFile();
            Assert.Null(lexer.Problem ?? parser.Problem);
            Look(statements, null, "a file");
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
            if (type.IsEnum || type.Namespace != typeof(PhpParser).Namespace) return;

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
