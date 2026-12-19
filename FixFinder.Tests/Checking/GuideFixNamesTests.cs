using System.Text.RegularExpressions;
using FixFinder.Core.Checking;
using FixFinder.Core.Checking.Guides;
using FixFinder.Core.Parsing;

namespace FixFinder.Tests;

/// <summary>
/// A guide's fix is shown for the user's own program, so it names nothing a guide made up - no marks, total or countdown
/// from its example, which the user's program may not have. Where it is shown for a line, the line itself is quoted first,
/// so the program's own names are in what it says.
/// </summary>
public partial class GuideFixNamesTests
{
    /// <summary>Names an example makes: given a value, declared, defined, counted by a loop or named between | |.</summary>
    [GeneratedRegex(@"(?<![\w.$@%:])(?<name>[$@%]?[A-Za-z_]\w*)\s*(?::\s*[\w<>\[\], ]+)?\s*(?::=|<-|\+=|-=|=(?![=>~]))")]
    private static partial Regex GivenAValue();

    [GeneratedRegex(@"\b(?:def|defp|fn|function|func|fun|let|var|val|int|long|double|float|char|bool|String|string|auto|my|our|local|const|sub|proc|integer|real|mut|class|module)\s+\*?&?(?<name>[$@%]?[A-Za-z_]\w*)")]
    private static partial Regex Declared();

    [GeneratedRegex(@"\bfor\s*\(?\s*(?:\w+\s+)?(?<name>[$@%]?[A-Za-z_]\w*)\s+(?:in|<-|:|=)")]
    private static partial Regex CountedByALoop();

    [GeneratedRegex(@"\|\s*(?<names>[A-Za-z_]\w*(?:\s*,\s*[A-Za-z_]\w*)*)\s*\|")]
    private static partial Regex BetweenBars();

    /// <summary>
    /// A name where only code has one: called, indexed, read from with a dot, stepped with ++, given a value, inside
    /// brackets or bars, or after a $ - so a word of the fix's own sentences is not taken for one.
    /// </summary>
    [GeneratedRegex(@"(?<![\w$@%])(?<name>[$@%]?[A-Za-z_]\w*)(?=\(|\[|\.[A-Za-z_]|\+\+|--\w|\s(?:=|\+=|-=|\*=|/=|<-|:=|==|!=|===|!==)\s)|(?:(?<=[(\[|])|(?<=\.\.))(?<inner>[A-Za-z_]\w*)(?=[)\],|])|(?<=\$)(?<sigil>[A-Za-z_]\w*)")]
    private static partial Regex WrittenAsCode();

    /// <summary>Words of the languages themselves, which an example may give a value to - long = ... in a C guide - but are no made-up name.</summary>
    private static readonly HashSet<string> LanguageWords = ["long", "null", "Unit", "iostat", "true", "false", "nil", "None", "self", "this"];

    private static HashSet<string> NamesTheExampleMakes(string example)
    {
        var made = new HashSet<string>(StringComparer.Ordinal);
        foreach (var naming in new[] { GivenAValue(), Declared(), CountedByALoop() })
            foreach (Match found in naming.Matches(example))
                made.Add(found.Groups["name"].Value);
        foreach (Match bars in BetweenBars().Matches(example))
            foreach (var name in bars.Groups["names"].Value.Split(','))
                made.Add(name.Trim());
        made.ExceptWith(LanguageWords);
        return made;
    }

    /// <summary>The example's own names that a fix writes as code.</summary>
    private static List<string> MadeUpNamesIn(string fix, string example)
    {
        var made = NamesTheExampleMakes(example);
        return WrittenAsCode().Matches(fix)
            .Select(found => found.Groups["name"].Success ? found.Groups["name"].Value
                : found.Groups["inner"].Success ? found.Groups["inner"].Value
                : "$" + found.Groups["sigil"].Value)
            .Where(name => made.Contains(name) || made.Contains(name.TrimStart('$', '@', '%')))
            .Distinct(StringComparer.Ordinal)
            .ToList();
    }

    [Fact]
    public void NoGuidesFixNamesWhatItsExampleMadeUp()
    {
        var namingMadeUpNames = Guidebook.Every()
            .Select(guide => (guide.SuggestedFix, MadeUp: MadeUpNamesIn(guide.SuggestedFix, guide.Example)))
            .Where(checkedFix => checkedFix.MadeUp.Count > 0)
            .Select(checkedFix => $"{string.Join(", ", checkedFix.MadeUp)}: {checkedFix.SuggestedFix}")
            .Distinct()
            .ToList();

        Assert.True(namingMadeUpNames.Count == 0, string.Join("\n", namingMadeUpNames));
    }

    /// <summary>The check finds made-up names in fixes as guides were written before - so its passing above means something.</summary>
    [Theory]
    [InlineData("Give it a stopping point before the call - if (n <= 0) return 0; - and make each call get closer to it: countdown(n - 1).",
        "def countdown(n):\n    if n <= 0:\n        return 0\n    return countdown(n - 1)", "countdown")]
    [InlineData("Make every way through the loop move its variables closer to the end - lo = mid + 1 rather than lo = mid.",
        "while (lo < hi) {\n    int mid = (lo + hi) / 2;\n    lo = mid + 1;\n}", "lo")]
    [InlineData("Put do before the |mark|: [70, 80].each do |mark|.", "[70, 80].each do |mark|\n  puts mark\nend", "mark")]
    [InlineData("Compare them as numbers: sort { $a <=> $b }.", "my @sorted = sort { $a <=> $b } @marks;", "")]
    [InlineData("Count from the other end: the length, less 1, less the position.", "for i in range(len(marks)):\n    print(marks[len(marks) - 1 - i])", "")]
    public void MadeUpNamesAreFoundWhereTheyAreWrittenAsCode(string fix, string example, string expected)
    {
        Assert.Equal(expected, string.Join(", ", MadeUpNamesIn(fix, example)));
    }

    [Theory]
    [InlineData(12, "    longest = length + 1", "Keep the better of the two.", "Line 12 is `longest = length + 1`. Keep the better of the two.")]
    [InlineData(3, "}", "Return a value.", "Return a value.")]
    [InlineData(3, "", "Return a value.", "Return a value.")]
    [InlineData(3, "print(`ls`)", "Return a value.", "Return a value.")]
    [InlineData(3, null, "Return a value.", "Return a value.")]
    public void AGuidesFixIsShownAfterTheLineItIsFor(int line, string? written, string fix, string expected)
    {
        Assert.Equal(expected, FindingFactory.LineThenFix(line, written, fix));
    }

    [Fact]
    public void ALineTooLongToQuoteIsLeftToTheLineNumber()
    {
        var written = "total = " + string.Join(" + ", Enumerable.Range(1, 40).Select(number => $"mark{number}"));

        Assert.Equal("Divide as decimals.", FindingFactory.LineThenFix(7, written, "Divide as decimals."));
    }

    /// <summary>A crash with no change worked out for it: the guide's fix follows the program's own line.</summary>
    [Fact]
    public void ACrashWithNoChangeWorkedOutQuotesTheLineBeforeTheGuidesFix()
    {
        var folder = Directory.CreateTempSubdirectory("guide-fix-names-");
        try
        {
            var file = Path.Combine(folder.FullName, "grades.py");
            File.WriteAllText(file, "grades = [70, 80]\nprint(grades[2])\n");
            var error = new ParsedError
            {
                LanguageId = "python", Confidence = 90, RawText = "", FirstLineSequence = 0,
                ExceptionType = "IndexError", Message = "list index out of range",
                Frames = [new ErrorFrame { Order = 0, File = file, Line = 2, RawLine = "" }],
            };
            var guide = Guidebook.For(file, FindingKind.Runtime, error: error);

            var finding = FindingFactory.FromError(error, FindingKind.Runtime, Severity.Error, Confidence.Certain, file);

            Assert.Equal($"Line 2 is `print(grades[2])`. {guide.SuggestedFix}", finding.SuggestedFix);
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }
}
