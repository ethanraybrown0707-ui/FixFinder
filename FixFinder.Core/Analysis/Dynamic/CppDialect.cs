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

    /// <summary>
    /// A type as C++ writes one before a name: its words, its name with the namespaces and classes it is in, a template's
    /// &lt; &gt;, and a * or &amp; - const std::vector&lt;int&gt; *, Node*, auto - with what comes between it and the name.
    /// </summary>
    private const string TypeWritten =
        @"(?:(?:const|static|volatile|register|unsigned|signed|struct|class|enum|union|long|short|constexpr|mutable|thread_local)\s+)*" +
        @"[A-Za-z_]\w*(?:\s*::\s*[A-Za-z_]\w*)*(?:\s*<[^;=(){}]*>)?(?:\s*::\s*[A-Za-z_]\w*)*(?:\s+const\b)?(?:\s*[*&]+\s*|\s+)";

    /// <summary>The words that begin a statement and are no type, though a name follows them as one would follow a type: delete found;.</summary>
    private const string NotAType = @"return|case|goto|if|else|for|while|do|switch|break|continue|default|typedef|using|throw|delete|co_return|co_yield|co_await";

    /// <summary>
    /// A line that gives a name a value and holds nothing else - int total = 0;, std::string *found = find(names, "Ada");,
    /// total += mark;, count++; - with the type it is declared with, when it is.
    /// </summary>
    [GeneratedRegex(@"^(?!\s*(?:" + NotAType + @")\b)\s*(?:(?<type>" + TypeWritten + @")(?=[A-Za-z_]))?(?<name>[A-Za-z_]\w*)\s*(?:[-+*/%&|^]|<<|>>)?=(?!=)[^;]*;\s*$|^\s*(?<name>[A-Za-z_]\w*)\s*(?:\+\+|--)\s*;\s*$|^\s*(?:\+\+|--)\s*(?<name>[A-Za-z_]\w*)\s*;\s*$")]
    private static partial Regex SetsAny();

    /// <summary>A return and the like, a block's first line, and a declaration, whose name the lines after it use.</summary>
    [GeneratedRegex(@"^\s*(?:" + NotAType + @"|try|catch|namespace|template)\b|^\s*" + TypeWritten + @"[A-Za-z_]\w*\s*(?:=|;|\[|,|\{)")]
    private static partial Regex NotToSkip();

    /// <summary>A call of a C library function as C++ names it, in the std namespace - std::strchr( - with a cast in front of it or not.</summary>
    [GeneratedRegex(@"^(?<cast>\([^()]*\)\s*)?std\s*::\s*")]
    private static partial Regex InTheStandardNamespace();

    /// <summary>A dynamic_cast to a pointer, which gives back nullptr when the object is not of that type: dynamic_cast&lt;Dog *&gt;(animal).</summary>
    [GeneratedRegex(@"^(?:\([^()]*\)\s*)?dynamic_cast\s*<[^;]*\*\s*>\s*\(")]
    private static partial Regex DynamicCastToAPointer();

    public override IReadOnlyList<string> MissingWords { get; } = ["nullptr", "NULL"];

    public override string GuardOpening(string name) => $"if ({name} != nullptr) {{";

    public override Regex SetsAnyName => SetsAny();

    public override Regex NotAStatementToSkip => NotToSkip();

    /// <summary>name = ...; or a declaration giving it a value, std::string *name = ...; - not return name = ...;, whose print would never run.</summary>
    public override Regex Sets(string name) =>
        new($@"^(?!\s*(?:{NotAType})\b)\s*(?:{TypeWritten})?{Regex.Escape(name)}\s*=(?!=)\s*(?<right>[^;]*[^;\s])\s*;\s*$");

    /// <summary>A declaration of the name alone, with no value - Node *found; - and the type it declares it with; not delete found;.</summary>
    public override string? DeclaredType(string masked, string name) =>
        Regex.Match(masked, $@"^\s*(?!(?:{NotAType})\b)(?<type>{TypeWritten}){Regex.Escape(name)}\s*;\s*$") is { Success: true } declared
            ? declared.Groups["type"].Value.Trim()
            : null;

    /// <summary>
    /// C's library notes, for its functions called as C++ calls them too - std::strchr - and a dynamic_cast to a pointer,
    /// which in the C++ standard's words gives back a null pointer when the object is not of the type it casts to.
    /// </summary>
    public override Documented? Library(string right, BraceCode code) =>
        DynamicCastToAPointer().IsMatch(right)
            ? new Documented("dynamic_cast to a pointer gives back nullptr when the object it is given is not of that type.",
                "Decide what the program should do when the object is not of that type, and {check}.")
            : base.Library(InTheStandardNamespace().Replace(right, "${cast}", 1), code);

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
