using System.Text.RegularExpressions;
using static FixFinder.Core.LocalFixes.Rules.KotlinCode;

namespace FixFinder.Core.LocalFixes.Rules;

/// <summary>A whole number divided by 0 in a Kotlin program: the division is given an answer for when the divisor is 0, as an if, which gives a value either way.</summary>
public sealed class KotlinDivisionGuard : ILocalFixRule
{
    public string Id => "kotlin-division-guard";

    public LocalFix? Propose(LocalFixContext context)
    {
        if (!Crashed(context, "ArithmeticException") || !(context.Error.Message ?? "").Contains("by zero", StringComparison.Ordinal)) return null;
        if (Where(context) is not { } at || Guards.GuardDivision(at.Line, Syntax.Kotlin, python: false) is not { } guarded) return null;

        return LocalFix.ReplaceLine(Id, "Give an answer for when the divisor is 0",
            "A whole number divided by 0 has no answer, so the program stops with an ArithmeticException. Checking the divisor first and giving 0 in that case keeps it going - change the 0 " +
            "to whatever an empty case should give.",
            at.Source.Path, at.Number, guarded);
    }
}

/// <summary>A position past the end, from a loop over <c>0..marks.size</c>, which holds marks.size too: <c>marks.indices</c> holds just the positions there are.</summary>
public sealed class KotlinRangeToSize : ILocalFixRule
{
    public string Id => "kotlin-range-to-size";

    /// <summary>How far above the line that stopped a loop's heading is looked for.</summary>
    private const int LinesAboveLooked = 6;

    public LocalFix? Propose(LocalFixContext context)
    {
        if (!Crashed(context, "ArrayIndexOutOfBoundsException", "IndexOutOfBoundsException", "StringIndexOutOfBoundsException") || Where(context) is not { } at) return null;

        var masked = CodeText.MaskAll(at.Source.Lines, Syntax.Kotlin);
        for (var index = at.Number - 1; index >= Math.Max(0, at.Number - 1 - LinesAboveLooked); index--)
            if (KotlinLoops.RangeToSize().Match(masked[index]) is { Success: true } range) return KotlinLoops.IndicesFix(Id, at.Source, index + 1, range);

        return null;
    }
}

/// <summary>The change both the crash rule and the logic check make to a range that runs one past the end, so the two are one fix.</summary>
internal static partial class KotlinLoops
{
    /// <summary><c>0..marks.size</c> or <c>0..word.length</c> - and not <c>0..marks.size - 1</c>, which stops in time.</summary>
    [GeneratedRegex(@"(?<![\w.])0\s*\.\.\s*(?<collection>[A-Za-z_]\w*(?:\.[A-Za-z_]\w*)*?)\.(?:size|length)\b(?!\s*[-(])")]
    public static partial Regex RangeToSize();

    public static LocalFix IndicesFix(string id, SourceFile source, int number, Match range)
    {
        var line = source.Lines[number - 1];
        var collection = range.Groups["collection"].Value;
        return LocalFix.ReplaceLine(id, $"Go through {collection}.indices",
            $"`{range.Value}` holds both of its ends, so its last number is one past the last position - the positions run from 0 to one less than the size. `{collection}.indices` holds exactly those.",
            source.Path, number, line[..range.Index] + $"{collection}.indices" + line[(range.Index + range.Length)..]);
    }
}

/// <summary>
/// Something taken from an empty list, or text that is no number turned into one: the call that stops the program is changed to the one
/// that gives null instead - with, for a number, 0 in its place.
/// </summary>
public sealed partial class KotlinOrNull : ILocalFixRule
{
    public string Id => "kotlin-or-null";

    [GeneratedRegex(@"\.(?<name>toInt|toDouble|toLong|toFloat)\s*\(\s*\)")]
    private static partial Regex MakesANumber();

    [GeneratedRegex(@"\.(?<name>first|last|single|random|max|min|removeFirst|removeLast|reduce)(?=\s*[({])")]
    private static partial Regex Takes();

    public LocalFix? Propose(LocalFixContext context)
    {
        if (Crashed(context, "NumberFormatException")) return Changed(context, MakesANumber(), name => name is "toDouble" ? "0.0" : name is "toLong" ? "0L" : name is "toFloat" ? "0f" : "0");
        return Crashed(context, "NoSuchElementException") || Crashed(context, "UnsupportedOperationException") && (context.Error.Message ?? "").Contains("can't be reduced", StringComparison.Ordinal)
            ? Changed(context, Takes(), _ => null) : null;
    }

    private LocalFix? Changed(LocalFixContext context, Regex call, Func<string, string?> instead)
    {
        if (Where(context) is not { } at || call.Matches(at.Masked).ToList() is not [var only]) return null;

        var name = only.Groups["name"];
        var line = at.Line[..name.Index] + name.Value + "OrNull" + at.Line[(name.Index + name.Length)..];
        if (instead(name.Value) is not { } value)
        {
            return LocalFix.ReplaceLine(Id, $"Use {name.Value}OrNull", $"`{name.Value}` stops the program when there is nothing to give. `{name.Value}OrNull` gives null then, and the program goes on.",
                at.Source.Path, at.Number, line) with { OnlyStopsTheFailure = true };
        }

        var end = only.Index + only.Length + "OrNull".Length;
        var start = StartOfValue(at.Masked, only.Index);
        return start < 0 ? null : LocalFix.ReplaceLine(Id, $"Use {name.Value}OrNull, and {value} when it is no number",
            $"`{name.Value}` stops the program when the text is not a number. `{name.Value}OrNull` gives null then, and ?: says what to use - change the {value} to whatever suits.",
            at.Source.Path, at.Number, $"{line[..start]}({line[start..end]} ?: {value}){line[end..]}") with { OnlyStopsTheFailure = true };
    }
}

/// <summary>A list changed by the loop that goes through it: the loop goes through a copy, so that the list itself can change.</summary>
public sealed partial class KotlinLoopOverACopy : ILocalFixRule
{
    public string Id => "kotlin-loop-over-a-copy";

    [GeneratedRegex(@"^\s*for\s*\(\s*\w+\s+in\s+(?<all>[A-Za-z_][\w.]*)(?<end>)\s*\)")]
    private static partial Regex Loop();

    public LocalFix? Propose(LocalFixContext context)
    {
        if (!Crashed(context, "ConcurrentModificationException") || Where(context) is not { } at || Loop().Match(at.Masked) is not { Success: true } loop) return null;

        var all = loop.Groups["all"].Value;
        var masked = CodeText.MaskAll(at.Source.Lines, Syntax.Kotlin);
        var end = Brackets.BlockEnd(masked, at.Number - 1) ?? Math.Min(masked.Count - 1, at.Number);
        if (!Enumerable.Range(at.Number, Math.Max(0, end - at.Number + 1)).Any(index => Regex.IsMatch(masked[index], $@"(?<![\w.]){Regex.Escape(all)}\s*\.\s*(?:add|remove|clear)"))) return null;

        return LocalFix.ReplaceLine(Id, $"Go through a copy: {all}.toList()",
            $"The loop goes through `{all}` and changes it on the way, which it cannot go on after. toList() makes a copy for the loop to go through, so that `{all}` itself can change.",
            at.Source.Path, at.Number, at.Line[..loop.Groups["end"].Index] + ".toList()" + at.Line[loop.Groups["end"].Index..]);
    }
}

/// <summary>A function that gives nothing back, calls itself with one less and never stops: it is given a first line that does.</summary>
public sealed class KotlinRecursionBaseCase : ILocalFixRule
{
    public string Id => "kotlin-recursion-base-case";

    public LocalFix? Propose(LocalFixContext context)
    {
        if (!Crashed(context, "StackOverflowError") || Where(context) is not { } at) return null;

        var masked = CodeText.MaskAll(at.Source.Lines, Syntax.Kotlin);
        if (Recursion.CountingDown(masked, at.Number - 1, FunctionHeading(), python: false) is not var (header, parameter)) return null;
        if (!masked[header].TrimEnd().EndsWith('{') || Regex.IsMatch(FunctionHeading().Match(masked[header]).Groups["after"].Value, @"^\s*:")) return null;

        return LocalFix.Insert(Id, $"Stop when {parameter} reaches 0",
            $"The function calls itself with `{parameter} - 1` every time and nothing stops it, so the calls pile up until there is no room for more. Returning once `{parameter}` reaches 0 ends them.",
            at.Source.Path, header + 2, [$"{CodeText.Indentation(at.Source.Lines[header])}{Logic.BraceBlocks.IndentStep(at.Source.Lines)}if ({parameter} <= 0) return"]);
    }
}
