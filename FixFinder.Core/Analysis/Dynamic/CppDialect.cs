using System.Text.RegularExpressions;
using FixFinder.Core.LocalFixes.Rules;

namespace FixFinder.Core.Analysis.Dynamic;

/// <summary>
/// How C++ is written, for a copy of a program in it: as C is, with C++'s own function headers - a method written inside its
/// class, or after it as Class::method; const, noexcept or override after its parameters; a type with :: or &lt; &gt; in it - and
/// nullptr as well as NULL for nothing. Axiom's functions in the copy are C's, which C++ compiles as they are.
/// </summary>
/// <remarks>
/// A file with a raw string in it - R"(...)" - or a number with a ' between its digits - 1'000 - is read as having no
/// functions at all: the masking C++ shares with C knows neither, so a quote or a brace inside a raw string, or the text
/// after a number's ', could be taken for code.
/// </remarks>
internal sealed partial class CppDialect : CNullOrigin.CDialect
{
    public static CppDialect Instance { get; } = new();

    /// <summary>
    /// A function's or a method's header, with its { on the line or the next: its words before the type, its type, what it
    /// points or refers to, the classes it is written for, its name and its parameters - Node *List::find(int id) const {.
    /// </summary>
    [GeneratedRegex(@"^(?!\s*(?:return|else|case|goto|do|typedef|using|namespace|delete|new|throw|co_return|co_yield)\b)\s*(?:template\s*<.*>\s+)?(?:(?:static|inline|extern|constexpr|consteval|virtual|explicit|friend|const|volatile|unsigned|signed|long|short|struct|class|enum|union|typename|\[\[[\w:, ]+\]\])\s+)*(?<type>[A-Za-z_]\w*(?:\s*::\s*[A-Za-z_]\w*)*(?:\s*<[^;{}()]*>)?(?:\s*::\s*[A-Za-z_]\w*)*)(?:\s+const\b)?[\s*&]+(?:[A-Za-z_]\w*(?:\s*<[^;{}()<>]*>)?\s*::\s*)*(?<name>[A-Za-z_]\w*)\s*\((?<parameters>[^()]*)\)\s*(?:(?:const|noexcept|override|final|volatile|&&?)\s*)*\{?\s*$")]
    private static partial Regex FunctionHeader();

    /// <summary>The start of a raw string, R" - or u8R", uR", UR", LR" - which can hold anything up to its own )".</summary>
    [GeneratedRegex(@"(?<![\w""])(?:u8|[uUL])?R""")]
    private static partial Regex RawString();

    /// <summary>A number with a ' between its digits, as C++14 lets one be written: 1'000'000, 0xFF'FF.</summary>
    [GeneratedRegex(@"(?<![\w'])\d[\dA-Fa-fxXbB]*'[\dA-Fa-f]")]
    private static partial Regex DigitSeparator();

    /// <summary>A parameter: its type and its name, with the [ ] of one written as an array, and the value given when it is left out.</summary>
    [GeneratedRegex(@"^(?<type>.*?[\s*&])(?<name>[A-Za-z_]\w*)\s*(?<array>(?:\[[^\]]*\]\s*)*)(?:=.*)?$")]
    private static partial Regex Parameter();

    public override IReadOnlyList<string> MissingWords { get; } = ["nullptr", "NULL"];

    public override string GuardOpening(string name) => $"if ({name} != nullptr) {{";

    public override IReadOnlyList<string> Blanked(IReadOnlyList<string> lines) =>
        lines.Any(line => RawString().IsMatch(line) || DigitSeparator().IsMatch(line))
            ? [.. lines.Select(line => new string(' ', line.Length))]
            : base.Blanked(lines);

    public override IEnumerable<BraceFunction> Functions(IReadOnlyList<string> masked)
    {
        for (var index = 0; index < masked.Count; index++)
        {
            if (FunctionHeader().Match(masked[index]) is not { Success: true } header ||
                header.Groups["name"].Value is "if" or "for" or "while" or "switch" or "return" or "sizeof" or "catch" or "decltype" or "alignof" or "static_assert" or "operator") continue;
            if (Brackets.BlockEnd(masked, index) is not { } end) continue;
            yield return new BraceFunction(header.Groups["name"].Value, index + 1, end + 1, Parameters(header.Groups["parameters"].Value));
        }
    }

    /// <summary>Each parameter's type and name, split at the commas that are not inside a template's &lt; &gt; - or none, when one cannot be read.</summary>
    private static List<(string Type, string Name)> Parameters(string parameters)
    {
        var read = new List<(string Type, string Name)>();
        var start = 0;
        var depth = 0;

        for (var at = 0; at <= parameters.Length; at++)
        {
            if (at < parameters.Length)
            {
                if (parameters[at] == '<') depth++;
                else if (parameters[at] == '>') depth--;
                if (parameters[at] != ',' || depth > 0) continue;
            }

            var parameter = parameters[start..at].Trim();
            start = at + 1;
            if (parameter is "" or "void" or "...") continue;
            if (Parameter().Match(parameter) is not { Success: true } match) return [];

            var type = match.Groups["type"].Value.Trim();
            read.Add((match.Groups["array"].Length > 0 ? type + " *" : type, match.Groups["name"].Value));
        }

        return read;
    }
}
