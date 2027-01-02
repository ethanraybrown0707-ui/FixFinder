using System.Text.RegularExpressions;
using static FixFinder.Core.LocalFixes.Rules.SwiftCode;

namespace FixFinder.Core.LocalFixes.Rules;

/// <summary>A whole number divided by 0 in a Swift program: the division is given an answer for when the divisor is 0.</summary>
public sealed class SwiftDivisionGuard : ILocalFixRule
{
    public string Id => "swift-division-guard";

    public LocalFix? Propose(LocalFixContext context)
    {
        if (!StoppedWith(context, "Division by zero") || Where(context) is not { } at || Guards.GuardDivision(at.Line, Syntax.Swift, python: false) is not { } guarded) return null;

        return LocalFix.ReplaceLine(Id, "Give an answer for when the divisor is 0",
            "A whole number divided by 0 has no answer, so the program stops. Checking the divisor first and giving 0 in that case keeps it going - change the 0 to whatever an empty case should give.",
            at.Source.Path, at.Number, guarded);
    }
}

/// <summary>A position past the end, from a loop over <c>0...marks.count</c>, which holds marks.count too.</summary>
public sealed partial class SwiftRangeToCount : ILocalFixRule
{
    public string Id => "swift-range-to-count";

    /// <summary>How far above the line that stopped a loop's heading is looked for.</summary>
    private const int LinesAboveLooked = 6;

    /// <summary><c>0...marks.count</c>, and not <c>0...marks.count - 1</c>, which stops in time.</summary>
    [GeneratedRegex(@"(?<from>\b\w+\s*)\.\.\.(?<to>\s*[A-Za-z_]\w*(?:\.\w+)*\.count\b)(?!\s*[-(])")]
    private static partial Regex RangeToCount();

    public LocalFix? Propose(LocalFixContext context)
    {
        if (!StoppedWith(context, "Index out of range", "Array index is out of range") || Where(context) is not { } at) return null;

        for (var index = at.Number - 1; index >= Math.Max(0, at.Number - 1 - LinesAboveLooked); index--)
        {
            if (RangeToCount().Match(at.Code[index]) is not { Success: true } range) continue;

            var line = at.Source.Lines[index];
            return LocalFix.ReplaceLine(Id, "Stop before the count: ..<",
                $"`{range.Value.Trim()}` holds both of its ends, so its last number is one past the last position - the positions run from 0 to one less than the count. ..< leaves the end out.",
                at.Source.Path, index + 1, line[..range.Groups["to"].Index][..^3] + "..<" + line[range.Groups["to"].Index..]);
        }

        return null;
    }
}

/// <summary>A range whose end comes before its start, which stops the program: stride gives nothing then, or counts down when it was meant to.</summary>
public sealed partial class SwiftRangeBackwards : ILocalFixRule
{
    public string Id => "swift-range-backwards";

    [GeneratedRegex(@"^(?<before>\s*for\s+\w+\s+in\s+)\(?(?<from>[\w.]+(?:\s*[-+]\s*\w+)?)\s*(?<sign>\.\.\.|\.\.<)\s*(?<to>[\w.]+(?:\s*[-+]\s*\w+)?)\)?(?<after>\s*\{.*)$")]
    private static partial Regex Loop();

    public LocalFix? Propose(LocalFixContext context)
    {
        if (!StoppedWith(context, "Range requires lowerBound") || Where(context) is not { } at || Loop().Match(at.Line) is not { Success: true } loop) return null;

        var (from, to) = (loop.Groups["from"].Value, loop.Groups["to"].Value);
        var isDown = int.TryParse(from, out var first) && first > 1;
        var written = $"stride(from: {from}, {(loop.Groups["sign"].Value == "..." ? "through" : "to")}: {to}, by: {(isDown ? "-1" : "1")})";
        return LocalFix.ReplaceLine(Id, $"Write {written}",
            isDown ? $"A range only counts up, and `{from}` is more than `{to}` here. stride with by: -1 counts down."
                : "A range whose end comes before its start stops the program. stride goes round no times at all then, which is what a loop over nothing should do.",
            at.Source.Path, at.Number, loop.Groups["before"].Value + written + loop.Groups["after"].Value);
    }
}

/// <summary>
/// A ! on a value that was not there, where the line shows what kind it is: a number made of text, or a line read from the keyboard. It is
/// given something to use instead.
/// </summary>
public sealed partial class SwiftNilUsed : ILocalFixRule
{
    public string Id => "swift-nil-used";

    [GeneratedRegex(@"(?<number>\b(?:Int|Double)\s*\()|(?<line>\breadLine\s*\(\s*\)\s*!)")]
    private static partial Regex Given();

    public LocalFix? Propose(LocalFixContext context)
    {
        if (!StoppedWith(context, "Unexpectedly found nil while unwrapping") || Where(context) is not { } at || Given().Match(at.Masked) is not { Success: true } given) return null;

        var close = given.Groups["line"].Success ? at.Masked.IndexOf('!', given.Index) : Brackets.Closing(at.Masked, given.Index + given.Length - 1) + 1;
        if (close <= 0 || close >= at.Masked.Length || at.Masked[close] != '!' || at.Masked.Count(letter => letter == '!') != 1) return null;

        var (value, instead) = (at.Line[given.Index..close], given.Groups["line"].Success ? "\"\"" : "0");
        return LocalFix.ReplaceLine(Id, $"Say what to use when it is nil: ?? {instead}",
            $"`{value}` gives nil when {(given.Groups["line"].Success ? "there is nothing more to read" : "the text is not a number")}, and ! stops the program there. ?? gives what comes after it instead - change the {instead} to whatever suits.",
            at.Source.Path, at.Number, $"{at.Line[..given.Index]}({value} ?? {instead}){at.Line[(close + 1)..]}") with { OnlyStopsTheFailure = true };
    }
}

/// <summary>Something taken from an empty list by a line that does nothing else: the line is left out when there is nothing to take.</summary>
public sealed partial class SwiftTakenFromEmpty : ILocalFixRule
{
    public string Id => "swift-taken-from-empty";

    [GeneratedRegex(@"^(?<indent>\s*)(?<list>[A-Za-z_][\w.]*)\.(?:removeFirst|removeLast)\s*\(\s*\)\s*$")]
    private static partial Regex Alone();

    public LocalFix? Propose(LocalFixContext context)
    {
        if (!StoppedWith(context, "Can't remove first element from an empty", "Can't remove last element from an empty") || Where(context) is not { } at || Alone().Match(at.Masked) is not { Success: true } taken) return null;

        var (indent, list) = (taken.Groups["indent"].Value, taken.Groups["list"].Value);
        return LocalFix.ReplaceLine(Id, $"Take one only when {list} is not empty", $"`{list}` had nothing in it, and taking an item from nothing stops the program. Asking first leaves the line out then.",
            at.Source.Path, at.Number, $"{indent}if !{list}.isEmpty {{ {at.Line.Trim()} }}") with { OnlyStopsTheFailure = true };
    }
}

/// <summary>A function that gives nothing back, calls itself with one less and never stops: it is given a first line that does.</summary>
public sealed class SwiftRecursionBaseCase : ILocalFixRule
{
    public string Id => "swift-recursion-base-case";

    public LocalFix? Propose(LocalFixContext context)
    {
        if (context.Error is not { LanguageId: "swift", ExceptionType: Parsing.Parsers.SwiftRuntimeParser.StackOverflow } || Where(context) is not { } at) return null;
        if (Recursion.CountingDown(at.Code, at.Number - 1, FunctionHeading(), python: false) is not var (header, parameter)) return null;
        if (!at.Code[header].TrimEnd().EndsWith('{') || FunctionHeading().Match(at.Code[header]).Groups["after"].Value.Contains("->", StringComparison.Ordinal)) return null;

        return LocalFix.Insert(Id, $"Stop when {parameter} reaches 0",
            $"The function calls itself with `{parameter} - 1` every time and nothing stops it, so the calls pile up until there is no room for more. Returning once `{parameter}` reaches 0 ends them.",
            at.Source.Path, header + 2, [$"{CodeText.Indentation(at.Source.Lines[header])}{Step(at.Source)}if {parameter} <= 0 {{ return }}"]);
    }
}
