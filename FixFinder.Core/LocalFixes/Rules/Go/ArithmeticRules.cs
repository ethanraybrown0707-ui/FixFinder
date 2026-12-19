using System.Text.RegularExpressions;

namespace FixFinder.Core.LocalFixes.Rules;

/// <summary>
/// <c>runtime error: integer divide by zero</c> - a whole number divided, or its remainder taken, by zero on the line the
/// panic names. Go has no ?:, so the line is given an if: a function's return of one number returns 0 first when the divisor
/// is zero, and an assignment gives its name 0 then - declared first with the type the division gives, when the line
/// declared it. A division anywhere else on a line - an argument, a condition - is left as it is.
/// </summary>
public sealed partial class GoDivisionGuard : ILocalFixRule
{
    public string Id => "go-division-guard";

    private const string Title = "Give an answer for when the divisor is zero";

    private const string Explanation =
        "Dividing a whole number by zero has no answer, so Go stops the program with a panic. Go has no ?:, so an if checks the " +
        "divisor first and gives 0 in that case, which keeps the program going - change the 0 to whatever an empty case should give.";

    [GeneratedRegex(@"^runtime error: integer divide by zero$")]
    private static partial Regex Message();

    /// <summary><c>return total / len(marks)</c>.</summary>
    [GeneratedRegex(@"^(?<indent>\s*)return\s+\S")]
    private static partial Regex Returned();

    /// <summary>
    /// One name given the value: <c>average = total / count</c>, or declared with it - <c>average := total / count</c>,
    /// <c>var average = total / count</c>.
    /// </summary>
    [GeneratedRegex(@"^(?<indent>\s*)(?<declared>var\s+)?(?<name>[A-Za-z_]\w*)\s*(?<sign>:=|=(?!=))\s*(?<value>\S.*?)\s*$")]
    private static partial Regex Assigned();

    /// <summary>A function's heading that gives back one value of a named type: <c>func average(marks []int) int {</c>.</summary>
    [GeneratedRegex(@"^func\s+(?:\([^)]*\)\s*)?[A-Za-z_]\w*\s*(?:\[[^\]]*\]\s*)?\((?<parameters>[^)]*)\)\s*(?<result>[A-Za-z_]\w*)\s*\{")]
    private static partial Regex Heading();

    /// <summary>A function written inside another: <c>func(</c>.</summary>
    [GeneratedRegex(@"\bfunc\s*\(")]
    private static partial Regex FunctionLiteral();

    public LocalFix? Propose(LocalFixContext context)
    {
        if (GoCode.RuntimeMessage(context.Error, Message()) is null || GoCode.Locate(context) is not { } at) return null;
        if (Guards.OneDivision(at.Line, Syntax.CLike) is not { } division) return null;
        var (_, _, dividend, divisor) = division;

        var masked = CodeText.MaskAll(at.Source.Lines, Syntax.CLike, Backticks.RawStrings);
        var lineIndex = at.Number - 1;
        if (GoCode.EnclosingFunction(masked, lineIndex) is not { } function) return null;
        var header = function.Header;

        // A function written inside this one has a return of its own, which the heading does not say.
        if (Enumerable.Range(header + 1, lineIndex - header).Any(inside => FunctionLiteral().IsMatch(masked[inside]))) return null;

        var heading = Heading().Match(masked[header]);
        var newLines = Returned().Match(at.Line) is { Success: true } returned
            ? ReturnZeroFirst(returned.Groups["indent"].Value, divisor, at.Line, heading)
            : Assigned().Match(at.Line) is { Success: true } assigned
                ? GiveZero(assigned, divisor, masked, header, lineIndex, heading, dividend)
                : null;
        if (newLines is null) return null;

        return new LocalFix
        {
            RuleId = Id, Title = Title, Explanation = Explanation, File = at.Source.Path,
            StartLine = at.Number, RemoveCount = 1, NewLines = newLines,
        };
    }

    /// <summary><c>if len(marks) == 0 { return 0 }</c> before the return - when the function gives back one number.</summary>
    private static IReadOnlyList<string>? ReturnZeroFirst(string indent, string divisor, string line, Match heading)
    {
        if (!heading.Success || !GoCode.NumericTypes.Contains(heading.Groups["result"].Value)) return null;

        var inner = Inside(indent);
        return [$"{indent}if {divisor} == 0 {{", $"{inner}return 0", $"{indent}}}", line];
    }

    /// <summary>
    /// The name given 0 when the divisor is zero: an if and else around an assignment, and for a declaration the name
    /// declared first with the division's type - <c>var average int</c> - and given the value only when the divisor is not zero.
    /// </summary>
    private static IReadOnlyList<string>? GiveZero(Match assigned, string divisor, IReadOnlyList<string> masked, int header, int lineIndex, Match heading, string dividend)
    {
        var (indent, name, value) = (assigned.Groups["indent"].Value, assigned.Groups["name"].Value, assigned.Groups["value"].Value);
        var inner = Inside(indent);

        if (!assigned.Groups["declared"].Success && assigned.Groups["sign"].Value == "=")
            return [$"{indent}if {divisor} == 0 {{", $"{inner}{name} = 0", $"{indent}}} else {{", $"{inner}{name} = {value}", $"{indent}}}"];

        if ((TypeOf(dividend, masked, header, lineIndex, heading) ?? TypeOf(divisor, masked, header, lineIndex, heading)) is not { } type) return null;
        return [$"{indent}var {name} {type}", $"{indent}if {divisor} != 0 {{", $"{inner}{name} = {value}", $"{indent}}}"];
    }

    /// <summary>One step further in than the line: a tab where the line is indented with tabs, as gofmt writes Go, else four spaces.</summary>
    private static string Inside(string indent) => indent.Length == 0 || indent.EndsWith('\t') ? indent + "\t" : indent + "    ";

    /// <summary>
    /// The whole-number type a side of the division has, as the function shows it: int for len(...) or cap(...), the type a
    /// conversion names - int64(total) - or the type a name was declared with in the function, in its heading, or at the top
    /// of the file. Null for a number written out, which takes the other side's type, and for anything else.
    /// </summary>
    private static string? TypeOf(string side, IReadOnlyList<string> masked, int header, int lineIndex, Match heading)
    {
        var written = side.Trim();
        if (Regex.IsMatch(written, @"^(?:len|cap)\(")) return "int";
        if (Regex.Match(written, @"^(?<type>[a-z]\w*)\(") is { Success: true } conversion && GoCode.NumericTypes.Contains(conversion.Groups["type"].Value))
            return conversion.Groups["type"].Value;
        if (!Regex.IsMatch(written, @"^[A-Za-z_]\w*$")) return null;

        var name = Regex.Escape(written);
        var declaredWithType = new Regex($@"\bvar\s+{name}\s+(?<type>[a-z]\w*)\b");
        var declaredWithValue = new Regex($@"(?<![\w.]){name}\s*:=\s*(?<value>.+?)\s*$");

        for (var above = lineIndex - 1; above > header; above--)
        {
            if (declaredWithType.Match(masked[above]) is { Success: true } typed) return Numeric(typed.Groups["type"].Value);
            if (declaredWithValue.Match(masked[above]) is { Success: true } given) return TypeOfValue(given.Groups["value"].Value);
        }

        if (heading.Success && ParameterType(heading.Groups["parameters"].Value, written) is { } parameterType) return Numeric(parameterType);

        return Enumerable.Range(0, header).Select(top => Regex.Match(masked[top], $@"^var\s+{name}\s+(?<type>[a-z]\w*)\b"))
            .FirstOrDefault(match => match.Success) is { } atTheTop ? Numeric(atTheTop.Groups["type"].Value) : null;
    }

    /// <summary>The type a value gives a name declared with it: a whole number written out is int; len, cap and a conversion as above.</summary>
    private static string? TypeOfValue(string value) =>
        Regex.IsMatch(value, @"^-?\d+$") ? "int"
        : Regex.IsMatch(value, @"^(?:len|cap)\(") ? "int"
        : Regex.Match(value, @"^(?<type>[a-z]\w*)\(") is { Success: true } conversion ? Numeric(conversion.Groups["type"].Value)
        : null;

    private static string? Numeric(string type) => GoCode.NumericTypes.Contains(type) ? type : null;

    /// <summary>
    /// A parameter's type from the heading's list, where names share the type written after the last of them:
    /// <c>total, count int</c>.
    /// </summary>
    private static string? ParameterType(string parameters, string name)
    {
        string? sharedType = null;
        foreach (var parameter in parameters.Split(',').Select(part => part.Trim()).Reverse())
        {
            var words = parameter.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (words.Length >= 2) sharedType = words[1];
            if (words.Length >= 1 && words[0] == name) return sharedType;
        }

        return null;
    }
}
