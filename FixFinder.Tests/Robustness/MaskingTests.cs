using FixFinder.Core.Checking.Guides;
using FixFinder.Core.LocalFixes;

namespace FixFinder.Tests;

/// <summary>
/// Masking - blanking text and comments, so that a check reads only code - on every program FixFinder holds and on lines made
/// at random from quotes, comment marks and backslashes, under every language's rules: it throws nothing, keeps every line,
/// and every line's length, and changes nothing but to a space.
/// </summary>
/// <remarks>
/// Every logic check and many fix rules find a place in the masked line and use it in the line as written, and count lines in
/// the one to point into the other; a mask that dropped or added a character, or a line, would send them to the wrong place.
/// Each program is masked under all nine rules, its own language's and the others' - the properties hold whatever the code.
/// The lines made at random found a line ending straight after '\ stopping OCaml's and F#'s masking with an exception - and
/// with it every check of theirs, on the whole file.
/// </remarks>
public class MaskingTests
{
    /// <summary>Every program FixFinder holds, by a name that says where it is from: guides and captured programs.</summary>
    private static readonly Lazy<IReadOnlyDictionary<string, string>> EveryProgram = new(() =>
    {
        var programs = new Dictionary<string, string>(StringComparer.Ordinal);

        var guideNumber = 0;
        foreach (var guide in Guidebook.Every())
        {
            guideNumber++;
            if (guide.Example.Length > 0) programs[$"guide {guideNumber}"] = guide.Example;
        }

        var captured = Path.Combine(Fixtures.Root, "Captured");
        foreach (var file in Directory.GetFiles(captured, "*", SearchOption.AllDirectories).Where(file => Path.GetFileName(file) != "output.txt").Order(StringComparer.Ordinal))
            programs[$"captured {Path.GetRelativePath(captured, file).Replace('\\', '/')}"] = File.ReadAllText(file);

        foreach (var (name, code) in LogicCheckRobustnessTests.AwkwardCode) programs[$"awkward {name}"] = code;

        return programs;
    });

    public static TheoryData<string> EveryProgramsName()
    {
        var names = new TheoryData<string>();
        foreach (var name in EveryProgram.Value.Keys) names.Add(name);
        return names;
    }

    /// <summary>The seeds of the lines made at random - the same lines on every run, so a failure can be looked at again.</summary>
    public static TheoryData<int> RandomSeeds()
    {
        var seeds = new TheoryData<int>();
        for (var seed = 1; seed <= 500; seed++) seeds.Add(seed);
        return seeds;
    }

    /// <summary>Up to twelve lines of up to 80 characters, mostly the ones masking acts on: quotes, comment marks, brackets, backslashes.</summary>
    private static string RandomLines(int seed)
    {
        const string Characters = "\"'`\\/*#-[]=!%$@(){}<>;:.,ab1 \t\"'/*";
        var random = new Random(seed);
        var lines = Enumerable.Range(0, random.Next(1, 13))
            .Select(_ => new string(Enumerable.Range(0, random.Next(0, 81)).Select(_ => Characters[random.Next(Characters.Length)]).ToArray()));
        return string.Join("\n", lines);
    }

    /// <summary>Python's text carried on past a \ at a line's end, and three quotes written in one with a \ before them, end where Python ends them.</summary>
    [Theory]
    [InlineData("said = 'one \\\ntwo'; left = 1", "said = '     \n   '; left = 1")]
    [InlineData("said = r\"a\\\nb\\\nc\", 2", "said = r\"  \n  \n \", 2")]
    [InlineData("said = 'a\\\\'\nleft = 1", "said = '   '\nleft = 1")]
    [InlineData("said = 'never ended\nleft = 1", "said = '           \nleft = 1")]
    [InlineData("said = \"\"\"a \\\"\"\" b\nc\"\"\"; left = 1", "said =            \n    ; left = 1")]
    [InlineData("said = \'\'\'a\\\\\'\'\'; left = 1", "said =          ; left = 1")]
    public void PythonsTextEndsWherePythonEndsIt(string code, string expected) =>
        Assert.Equal(expected, string.Join('\n', CodeText.MaskAll(code.Split('\n'), Syntax.Python)));

    private static void AssertMaskingKeepsTheCode(string code)
    {
        var lines = code.ReplaceLineEndings("\n").Split('\n');

        foreach (var syntax in Enum.GetValues<Syntax>())
        {
            var masked = CodeText.MaskAll(lines, syntax);

            Assert.Equal(lines.Length, masked.Count);
            for (var index = 0; index < lines.Length; index++)
            {
                var (line, maskedLine) = (lines[index], masked[index]);
                Assert.True(line.Length == maskedLine.Length, $"{syntax}: line {index + 1} is {line.Length} long, masked {maskedLine.Length}");

                var changedToOtherThanASpace = Enumerable.Range(0, line.Length).FirstOrDefault(at => maskedLine[at] != line[at] && maskedLine[at] != ' ', -1);
                if (changedToOtherThanASpace >= 0)
                    Assert.Fail($"{syntax}: line {index + 1} has {maskedLine[changedToOtherThanASpace]} where it had {line[changedToOtherThanASpace]}");
            }
        }
    }

    [Theory]
    [MemberData(nameof(EveryProgramsName))]
    public void MaskingAProgramKeepsItsLinesAndTheirLengthsAndChangesNothingButToSpaces(string name) =>
        AssertMaskingKeepsTheCode(EveryProgram.Value[name]);

    [Theory]
    [MemberData(nameof(RandomSeeds))]
    public void MaskingLinesMadeAtRandomKeepsTheirLinesAndLengthsAndChangesNothingButToSpaces(int seed) =>
        AssertMaskingKeepsTheCode(RandomLines(seed));

    /// <summary>
    /// JavaScript's regular expressions are text: a //, a quote or a backtick in one starts nothing. A / where a value has just
    /// ended divides, and so does one after a ) - as it does in all but the rarest code.
    /// </summary>
    [Theory]
    [InlineData("const path = name.replace(/^\\//, ''); go(path);", "const path = name.replace(/   /, ''); go(path);")]
    [InlineData("const ticks = /`/g; go(`a ${ticks} b`);", "const ticks = / / ; go(`  ${ticks}  `);")]
    [InlineData("const ends = /[/'\"]/i.test(name);", "const ends = /     / .test(name);")]
    [InlineData("return /\"/.test(name) ? a / b : c / d;", "return / /.test(name) ? a / b : c / d;")]
    [InlineData("const half = (a + b) / 2, third = list[0] / 3; // half", "const half = (a + b) / 2, third = list[0] / 3;        ")]
    [InlineData("const next = count++ / total / 2;", "const next = count++ / total / 2;")]
    [InlineData("const spaced = `${name.replace(/`/g, '')} ok`;", "const spaced = `${name.replace(/ / , '')}   `;")]
    [InlineData("const each = names.filter((name) => /a/.test(name));", "const each = names.filter((name) => / /.test(name));")]
    public void ARegularExpressionsTextIsBlankedAndADivisionIsLeft(string line, string masked) =>
        Assert.Equal(masked, Assert.Single(CodeText.MaskAll([line], Syntax.CLike, Backticks.TemplateStrings)));

    /// <summary>A / starting a line comes after what ends the line above: a value, which it divides, or a ( or a comma, after which it starts a regular expression.</summary>
    [Fact]
    public void ASlashStartingALineIsReadByTheLineAboveIt()
    {
        Assert.Equal(["const clean = name.replace(", "  /    / ,", "  '',", ");"],
            CodeText.MaskAll(["const clean = name.replace(", "  /['\"]/g,", "  '',", ");"], Syntax.CLike, Backticks.TemplateStrings));
        Assert.Equal(["const rate = total // the marks".Replace("// the marks", "            "), "  / count / 2;"],
            CodeText.MaskAll(["const rate = total // the marks", "  / count / 2;"], Syntax.CLike, Backticks.TemplateStrings));
    }

    /// <summary>Go's raw string is text between its backticks, however many lines it is on, with no escape and no code in it.</summary>
    [Theory]
    [InlineData("rx := regexp.MustCompile(`^/[/*]`) // a comment", "rx := regexp.MustCompile(`      `)             ")]
    [InlineData("text := `it's \"${name}\" \\` + name", "text := `                ` + name")]
    [InlineData("quote := \"`\" + name + \"`\"", "quote := \" \" + name + \" \"")]
    [InlineData("tick := '`'; next := `a`", "tick := ' '; next := ` `")]
    [InlineData("/* a ` in a comment */ name := `x // y`", "                       name := `      `")]
    public void AGoRawStringIsBlankedAsText(string line, string masked) =>
        Assert.Equal(masked, Assert.Single(CodeText.MaskAll([line], Syntax.CLike, Backticks.RawStrings)));

    [Fact]
    public void AGoRawStringGoesOnOverLinesToItsClosingBacktick() =>
        Assert.Equal(["usage := `", "         ", "             `", "count := 1"],
            CodeText.MaskAll(["usage := `", "  /* it's", "  return nil `", "count := 1"], Syntax.CLike, Backticks.RawStrings));
}
