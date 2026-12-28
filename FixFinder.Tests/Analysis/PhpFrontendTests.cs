using FixFinder.Core.Analysis.Checks;
using FixFinder.Core.Analysis.Frontends;
using FixFinder.Core.Analysis.Ir;

namespace FixFinder.Tests;

/// <summary>PHP read by Axiom's own reader into the shared IR: what each piece of a program becomes, as PHP 8.4.29 runs it.</summary>
public class PhpFrontendTests : IDisposable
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

        return await PhpFrontend.ReadAsync(paths);
    }

    private async Task<IrFunction> FunctionAsync(string code, string name)
    {
        var program = await ReadAsync(("a.php", "<?php\n" + code));
        Assert.Empty(program.Problems);
        return program.AllFunctions.Single(function => function.Name == name);
    }

    private static IEnumerable<T> Parts<T>(IrFunction function) where T : Expr =>
        IrWalk.Statements(function.Body).SelectMany(IrWalk.Expressions).SelectMany(IrWalk.Within).OfType<T>();

    [Fact]
    public async Task AFunctionsParametersAreReadWithTheirNamesAndTypes()
    {
        var share = await FunctionAsync("function share(int $total, ?array $people = null, &$left = 0, ...$rest): float { return $total / 2; }\n", "share");

        Assert.Equal(["$total", "$people", "$left", "$rest"], share.Parameters.Select(parameter => parameter.Name));
        Assert.Equal("long", share.Parameters[0].Type.Name);
        Assert.Equal(ParameterKind.Rest, share.Parameters[3].Kind);
    }

    /// <summary>/ makes a decimal of what does not come out even, and intdiv leaves off what is after the point.</summary>
    [Fact]
    public async Task IntdivIsTheDivisionWithWhatIsAfterThePointLeftOff()
    {
        var middle = await FunctionAsync("function middle(int $low, int $high) { return intdiv($low + $high, 2); }\n", "middle");

        var cast = Assert.Single(Parts<Cast>(middle));
        Assert.Equal(BinaryOperator.Divide, Assert.IsType<Binary>(cast.Value).Operator);
    }

    /// <summary>PHP's functions are shown as the program writes them, and are never taken for one of the program's own.</summary>
    [Fact]
    public async Task PhpsOwnFunctionsKeepTheNameTheProgramWrites()
    {
        var program = await ReadAsync(("a.php", "<?php\nfunction trim(string $text): string { return $text; }\nfunction tidy(string $text): string { return trim(StrToUpper($text)); }\n"));
        var called = Parts<Call>(program.AllFunctions.Single(function => function.Name == "tidy")).Select(call => call.CalleeName).ToList();

        Assert.Equal(["trim", "\\strtoupper"], called);
        Assert.Contains(Parts<Call>(program.AllFunctions.Single(function => function.Name == "tidy")), call => IrText.AsWritten(call.Callee) == "StrToUpper");
    }

    /// <summary>An array is a value: adding to one gives the variable another array, and leaves every other variable's as it was.</summary>
    [Theory]
    [InlineData("$names[] = 'Ada';", PhpForms.OneMore)]
    [InlineData("array_push($names, 'Ada');", PhpForms.OneMore)]
    [InlineData("array_pop($names);", PhpForms.OneFewer)]
    [InlineData("sort($names);", PhpForms.Reordered)]
    [InlineData("unset($names['Ada']);", PhpForms.WithoutAKey)]
    public async Task ChangingAnArrayGivesItsVariableAnother(string change, string form)
    {
        var changed = await FunctionAsync($"function changed(array $names) {{ {change} return $names; }}\n", "changed");

        var given = IrWalk.Statements(changed.Body).OfType<Assign>().Select(assign => (assign.Target, assign.Value))
            .Concat(Parts<AssignValue>(changed).Select(assign => (assign.Target, assign.Value))).ToList();
        Assert.Contains(given, each => each is { Target: Name { Identifier: "$names" }, Value: Opaque { What: var what } } && what == form);
    }

    [Fact]
    public async Task AFileWithNothingOfPhpsIsAProgramThatDoesNothing()
    {
        var program = await ReadAsync(("page.php", "<html>\n<body>Hello</body>\n</html>\n"));

        Assert.Empty(program.Problems);
    }

    /// <summary>What does not read is said, with the line it stopped at, and the files beside it are read all the same.</summary>
    [Theory]
    [InlineData("<?php\n\nfunction broken( {\n}\n", 3)]
    [InlineData("<?php\n$total = ;\n", 2)]
    [InlineData("<?php\nif ($a) {\n    echo 1;\n", 4)]
    public async Task AFileThatDoesNotReadIsNamedWithItsLine(string code, int line)
    {
        var program = await ReadAsync(("broken.php", code), ("whole.php", "<?php\nfunction whole() { return 1; }\n"));

        var problem = Assert.Single(program.Problems);
        Assert.Contains("broken.php", problem.ToString(), StringComparison.Ordinal);
        Assert.Contains($"{line}", problem.ToString(), StringComparison.Ordinal);
        Assert.Contains(program.AllFunctions, function => function.Name == "whole");
    }

    /// <summary>Everything PHP 8 can be written with that a program may hold, read with no problem and gone through by every check.</summary>
    [Theory]
    [InlineData("enum Suit: string { case Hearts = 'H'; const LAST = self::Hearts; public static function of(string $c): self { return self::from($c); } }")]
    [InlineData("abstract class Shape { abstract public function area(): float; public function __toString(): string { return static::class . $this?->area(); } }")]
    [InlineData("trait Named { private ?string $name = null; public function named(string $n): static { $this->name = $n; return $this; } } class Cat { use Named { named as protected called; } }")]
    [InlineData("final readonly class Point { public function __construct(public int $x = 0, protected ?int $y = null) {} }")]
    [InlineData("function gen(int $n): iterable { for ($i = 0; $i < $n; $i++) { $got = yield $i => $i * 2; } yield from [1, 2]; return 3; }")]
    [InlineData("$add = fn (int ...$n): int => array_sum($n); echo $add(...[1, 2], ...[3]), (function () use (&$add) { return $add; })()(4);")]
    [InlineData("['a' => $a, 'b' => [, $b]] = ['a' => 1, 'b' => [2, 3]]; [$a, $b] = [$b, $a]; foreach ([[1, 2]] as [$c, $d]): echo $c; endforeach;")]
    [InlineData("$text = <<<HTML\n  <p>{$_SERVER['a']} $x->y ${z}</p>\n  HTML;\n$raw = <<<'RAW'\nno $value\nRAW;\n")]
    [InlineData("echo match (true) { $x > 1, $x < 0 => 'out', default => throw new LogicException('in') };")]
    [InlineData("try { run(); } catch (TypeError | ValueError $e) { } catch (Exception) { } finally { done: goto done; }")]
    [InlineData("#[Attribute(flags: 1)] class Kept { #[Old] public const int MOST = 1_000; public function &all(): ?array { static $kept = []; return $kept; } }")]
    [InlineData("class Hooked { public string $name { get => strtoupper($this->name); set(string $n) { $this->name = trim($n); } } }")]
    [InlineData("switch ($x): case 1; case 2: echo 1; break 1; default: echo 2; endswitch; ?>\n<b><?= $x ?></b>\n<?php while (false): endwhile;")]
    [InlineData("namespace A\\B { use function C\\d; use const C\\E; use X\\{Y, Z as W}; function f() { return d(E) + \\strlen(namespace\\g()); } }")]
    [InlineData("$n = 0x1F + 0b11 + 0o17 + 017 + 1e3 + .5 + 1_0; $n **= 2; $n <<= 1; $n ??= 3; $m = $n <=> 2 ?: 3; $f = strlen(...);")]
    public async Task WhatPhpCanBeWrittenWithIsRead(string code)
    {
        var program = await ReadAsync(("a.php", "<?php\n" + code));

        Assert.Empty(program.Problems);
        AbstractChecks.Run(program, new SourceText());
        PerformanceChecks.Run(program, new SourceText());
    }
}
