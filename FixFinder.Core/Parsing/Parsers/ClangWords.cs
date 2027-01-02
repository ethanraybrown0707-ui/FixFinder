using System.Text.RegularExpressions;
using FixFinder.Core.Execution;
using FixFinder.Core.LocalFixes;
using FixFinder.Core.LocalFixes.Rules;

namespace FixFinder.Core.Parsing.Parsers;

/// <summary>
/// What gcc says of a mistake clang has reported. clang - which is what gcc is called on macOS - finds the same mistakes in
/// other words, and now and then leaves a name to the line it prints beneath: the operator, or what stood where a bracket
/// should. A mistake is recognised by gcc's words, and what is shown is always what the compiler itself said.
/// </summary>
internal static partial class ClangWords
{
    /// <summary>The line of code clang prints under what it says, where its ^ points on it, and the ~~~ beside that.</summary>
    private sealed record Place(string Code, int At, string Marks, bool Cpp, IReadOnlyList<string> Notes)
    {
        public string Token => At < Code.Length && TokenHere().Match(Code, At) is { Success: true } token ? token.Value : "";

        public string NameBefore => At <= Code.Length && NameAtEnd().Match(Code[..At]) is { Success: true } name ? name.Value.Trim() : "";

        public string NameAfter => At + Token.Length <= Code.Length && NameAtStart().Match(Code[(At + Token.Length)..]) is { Success: true } name ? name.Value.Trim() : "";

        /// <summary>What the ^ points at as gcc writes it after "before": a name or a mark in quotes, and what a value is.</summary>
        public string Before => Token switch
        {
            "" => "end of input",
            ['"', ..] => "string constant",
            [>= '0' and <= '9', ..] => "numeric constant",
            [var first, ..] when char.IsLetter(first) || first == '_' => $"'{Token}'",
            var mark => $"'{mark}' token",
        };
    }

    private sealed record Wording(Regex Clang, Func<Match, Place, string?> Gnu);

    [GeneratedRegex(@"\G(?:\w+|->\*?|\+\+|--|<<=?|>>=?|[-+*/%&|^=!<>]=|&&|\|\||::|""|\S)")]
    private static partial Regex TokenHere();

    [GeneratedRegex(@"[A-Za-z_]\w*\s*$")]
    private static partial Regex NameAtEnd();

    [GeneratedRegex(@"^\s*[A-Za-z_]\w*")]
    private static partial Regex NameAtStart();

    [GeneratedRegex(@"\s*\[-W[\w=+,-]+\]$")]
    private static partial Regex FlagAtEnd();

    [GeneratedRegex(@"^\s*\d* \| ?")]
    private static partial Regex Gutter();

    [GeneratedRegex(@"^(?:[A-Za-z]:)?[^\s:][^:]*?:\d+:\d+:\s*(?<kind>fatal error|error|warning|note):\s*(?<said>.*)$")]
    private static partial Regex Said();

    private static Wording Same(string clang, string gnu) => new(new Regex(clang, RegexOptions.CultureInvariant), (said, _) => said.Result(gnu));

    private static Wording Placed(string clang, Func<Match, Place, string?> gnu) => new(new Regex(clang, RegexOptions.CultureInvariant), gnu);

    private static readonly Wording[] Wordings =
    [
        // Names
        Placed(@"^(?:use of undeclared identifier|unknown type name|no template named) '(?<name>\w+)'(?<meant>; did you mean '[^']+'\?)?", (said, place) =>
        {
            var (name, meant) = (said.Groups["name"].Value, said.Groups["meant"].Value);
            if (place.Cpp) return place.Code.StartsWith(name, StringComparison.Ordinal) ? $"'{name}' does not name a type{meant}" : $"'{name}' was not declared in this scope{meant}";
            return Regex.IsMatch(place.Code, $@"^\s*(?:const\s+|static\s+)*{name}[\s*]+\w+\s*(?:[=;,\[)(]|$)") ? $"unknown type name '{name}'{meant}" : $"'{name}' undeclared (first use in this function){meant}";
        }),
        Same(@"^must use '(?<kind>\w+)' tag to refer to type '(?<name>\w+)'", "unknown type name '${name}'; use '${kind}' keyword to refer to the type"),
        Same(@"^call to undeclared (?:library )?function '(?<name>\w+)'", "implicit declaration of function '${name}'"),
        Same(@"^no member named '(?<name>\w+)' in namespace '(?<space>[\w:]+)'(?<meant>; did you mean '[^']+'\?)?", "'${name}' is not a member of '${space}'${meant}"),
        Same(@"^no member named '(?<name>\w+)' in '(?<type>[^']+)'(?<meant>; did you mean '[^']+'\?)?", "'${type}' has no member named '${name}'${meant}"),
        Same(@"^redefinition of '(?<name>\w+)' with a different type", "conflicting types for '${name}'"),
        Same(@"^missing 'typename' prior to dependent type name '(?<scope>.+)::(?<name>\w+)'", "need 'typename' before '${scope}::${name}' because '${scope}' is a dependent scope"),
        Same(@"^'main' must return 'int'", "'::main' must return 'int'"),

        // Punctuation
        Placed(@"^expected expression$", (_, place) => place.Token switch
        {
            "else" => "'else' without a previous 'if'",
            "\"" when !ClosedText().IsMatch(place.Code, place.At) => "missing terminating \" character",
            _ => $"expected expression before {place.Before}",
        }),
        Placed(@"^expected '(?<mark>[()\]])'(?: after '\w+')?$", (said, place) => $"expected '{said.Groups["mark"].Value}' before {place.Before}"),
        Same(@"^expected '\}'$", "expected '}' at end of input"),
        Placed(@"^extraneous closing brace \('\}'\)", (_, place) => place.Cpp ? "expected declaration before '}' token" : "expected identifier or '(' before '}' token"),
        Placed(@"^expected unqualified-id$", (_, place) => $"expected unqualified-id before {place.Before}"),
        Same(@"^(?:unexpected character <U\+(?<code>\w+)>|character <U\+(?<code>\w+)> not allowed in an identifier)", "stray '\\u${code}' in program"),

        // Pointers, arrays and members
        Placed(@"^member reference type '(?<type>[^']+)' is a pointer; did you mean to use '->'\?", (said, place) => place.Cpp
            ? $"request for member '{place.NameAfter}' in '{place.NameBefore}', which is of pointer type '{Closed(said.Groups["type"].Value)}' (maybe you meant to use '->' ?)"
            : $"'{place.NameBefore}' is a pointer; did you mean to use '->'?"),
        Placed(@"^member reference type '(?<type>[^']+)' is not a pointer; did you mean to use '\.'\?", (said, place) => place.Cpp
            ? $"base operand of '->' has non-pointer type '{said.Groups["type"].Value}'"
            : $"invalid type argument of '->' (have '{said.Groups["type"].Value}')"),
        Placed(@"^base of member reference is a function; perhaps you meant to call it", (_, place) => FirstMember().Match(place.Code, Math.Min(place.At, place.Code.Length)) is { Success: true } used
            ? $"request for member '{used.Groups["member"].Value}' in '{used.Groups["name"].Value}', which is of non-class type 'function()'"
            : null),
        Same(@"^array type '[^']+' is not assignable", "assignment to expression with array type"),
        Same(@"^array has incomplete element type '(?<type>[^']+)'", "array type has incomplete element type '${type}'"),
        Same(@"^(?:argument type 'void' is incomplete|incomplete type 'void' is not assignable)", "invalid use of void expression"),
        Same(@"^initializer-string for char array is too long", "initializer-string for array of 'char' is too long"),
        Same(@"^address of stack memory associated with local variable '\w+' returned", "function returns address of local variable"),
        Same(@"^reference to stack memory associated with local variable '(?<name>\w+)' returned", "reference to local variable '${name}' returned"),
        Same(@"^array index (?<index>-?\d+) is (?:past the end of|before the beginning of) the array", "array subscript ${index} is outside array bounds"),

        // Types
        Placed(@"^format specifies type '(?<want>[^']+)' but the argument has type '(?<have>[^']+)'", (said, place) =>
            Specifier().Match(Marked(place)) is { Success: true } specifier && ArgumentNumber(place) is { } number
                ? $"format '{specifier.Value}' expects argument of type '{said.Groups["want"].Value}', but argument {number} has type '{said.Groups["have"].Value}'"
                : null),
        Placed(@"^incompatible (?:function )?pointer types passing '[^']+'(?: \(aka '[^']+'\))? to parameter of type", (_, place) =>
            ArgumentNumber(place) is { } number && Called(place) is { Length: > 0 } called ? $"passing argument {number} of '{called}' from incompatible pointer type" : null),
        Placed(@"^cannot initialize (?:a|an|return) .*?of type '(?<to>[^']+)' with an? [lrx]?value of type '(?<from>[^']+)'", (said, place) =>
            place.Cpp ? $"invalid conversion from '{Decayed(said.Groups["from"].Value)}' to '{Closed(said.Groups["to"].Value)}'" : null),
        Same(@"^no viable conversion from '(?<from>[^']+?) ?(?<mark>\*?)'(?: \(aka '[^']+'\))? to '(?<to>[^']+)'", "conversion from '${from}${mark}' to non-scalar type '${to}' requested"),
        Placed(@"^invalid operands to binary expression \('(?<left>[^']+)'(?: \(aka '[^']+'\))? and '(?<right>[^']+)'(?: \(aka '[^']+'\))?\)", (said, place) =>
        {
            var (left, right) = (Standard(said.Groups["left"].Value), Standard(said.Groups["right"].Value));
            if (!place.Cpp) return $"invalid operands to binary {place.Token} (have '{left}' and '{right}')";
            return CharArray().IsMatch(left) && CharArray().IsMatch(right)
                ? $"invalid operands of types '{left}' and '{right}' to binary 'operator{place.Token}'"
                : $"no match for 'operator{place.Token}' (operand types are '{left}' and '{right}')";
        }),
        Placed(@"^comparison between pointer and integer", (_, place) => place.Cpp ? "ISO C++ forbids comparison between pointer and integer" : null),
        Same(@"^result of comparison against (?:a string literal|an @encode expression) is unspecified", "comparison with string literal results in unspecified behavior"),
        Same(@"^call to implicitly-deleted copy constructor of '(?:std::)?unique_ptr<(?<held>.*)>'", "use of deleted function 'std::unique_ptr<${held}>::unique_ptr(const std::unique_ptr<${held}>&)'"),
        Same(@"^no viable overloaded operator\[\] for type '(?<type>const std::(?:unordered_)?map<.*?>)'", "passing '${type}' as 'this' argument discards qualifiers"),

        // Classes
        Placed(@"^'(?<member>~?\w+)' is a (?<access>private|protected) member of '(?<class>[\w:]+)'", (said, place) =>
            place.Notes.Any(note => note.StartsWith("constrained by", StringComparison.Ordinal))
                ? said.Result("'${class}::${member}' is inaccessible within this context")
                : said.Result("'${class}::${member}' is ${access} within this context")),
        Same(@"^cannot cast '(?:const )?(?<derived>\w+)' to its private base class '(?:const )?(?<base>\w+)'", "'${base}' is not an accessible base of '${derived}'"),
        Same(@"^variable '(?<name>\w+)' cannot be implicitly captured in a lambda with no capture-default specified", "'${name}' is not captured"),
        Placed(@"^cannot assign to a variable captured by copy in a non-mutable lambda", (_, place) => Changing(place, place.NameBefore.Length > 0 ? place.NameBefore : place.NameAfter)),
        Placed(@"^cannot assign to variable '(?<name>\w+)' with const-qualified type", (said, place) => Changing(place, said.Groups["name"].Value)),
        Placed(@"^non-member function cannot have 'const' qualifier", (_, place) =>
            FunctionNamed().Match(place.Code) is { Success: true } function ? $"non-member function '{function.Groups["name"].Value}()' cannot have cv-qualifier" : null),
        Placed(@"^reference to non-static member function must be called", (_, place) => $"invalid use of non-static member function '::{place.Token}()'"),
        Placed(@"^redefinition of default argument", (_, place) => $"default argument given for parameter {ArgumentNumber(place) ?? 1} of '{Called(place)}'"),
        Same(@"^overloaded '(?<operator>operator(?:<<|>>))' must be a binary operator", "'${operator}()' must have exactly one argument"),
        Same(@"^delete called on (?:non-final )?'(?<class>\w+)' that (?<what>is abstract|has virtual functions) but (?:has )?non-virtual destructor",
            "deleting object of polymorphic class type '${class}' which has non-virtual destructor might cause undefined behavior"),
        Same(@"^'delete(?<array>\[\])?' applied to a pointer that was allocated with 'new", "'void operator delete${array}(void*)' called on pointer returned from a mismatched allocation function"),

        // What is only warned of
        Same(@"^(?:call to 'gets' declared with 'warning' attribute|'gets' is deprecated)", "call to 'gets' declared with attribute warning"),
        Same(@"^non-void (?:function|lambda) does not return a value", "control reaches end of non-void function"),
        Same(@"^using the result of an assignment as a condition without parentheses", "suggest parentheses around assignment used as truth value"),
        Same(@"^variable '(?<name>\w+)' is uninitialized when", "'${name}' is used uninitialized"),
        Same(@"^variable '(?<name>\w+)' is used uninitialized whenever", "'${name}' may be used uninitialized"),
        Same(@"^comparison of integers of different signs", "comparison of integer expressions of different signedness"),
        Same(@"^unannotated fall-through between switch labels", "this statement may fall through"),
        Same(@"^misleading indentation; statement is not part of the previous '(?<word>\w+)'", "this '${word}' clause does not guard..."),
        Same(@"^incompatible (?<from>integer to pointer|pointer to integer) conversion", "${from} conversion: makes pointer from integer without a cast"),
    ];

    [GeneratedRegex(@"\G""(?:[^""\\]|\\.)*""")]
    private static partial Regex ClosedText();

    [GeneratedRegex(@"\G\s*(?<name>[A-Za-z_]\w*)\s*\.\s*(?<member>[A-Za-z_]\w*)")]
    private static partial Regex FirstMember();

    [GeneratedRegex(@"%[^%\s""]+")]
    private static partial Regex Specifier();

    [GeneratedRegex(@"^const char ?\[\d+\]$")]
    private static partial Regex CharArray();

    [GeneratedRegex(@"(?<name>[A-Za-z_]\w*)\s*\(")]
    private static partial Regex FunctionNamed();

    /// <summary>
    /// The words gcc has for what clang said on this line of its output; null for what the two say alike, and for what gcc
    /// has no words for here.
    /// </summary>
    public static string? AsGnu(IReadOnlyList<CapturedLine> output, int index, string message, string file)
    {
        message = FlagAtEnd().Replace(message.Trim(), "");

        foreach (var wording in Wordings)
        {
            if (wording.Clang.Match(message) is not { Success: true } said) continue;
            return wording.Gnu(said, PlaceUnder(output, index, cpp: !Path.GetExtension(file).Equals(".c", StringComparison.OrdinalIgnoreCase)));
        }

        return null;
    }

    private static Place PlaceUnder(IReadOnlyList<CapturedLine> output, int index, bool cpp)
    {
        var (code, at, marks) = ("", 0, "");
        var notes = new List<string>();

        for (var i = index + 1; i < output.Count && i <= index + 40; i++)
        {
            if (Said().Match(output[i].Text) is { Success: true } next)
            {
                if (next.Groups["kind"].Value != "note") break;
                notes.Add(next.Groups["said"].Value);
            }

            if (notes.Count > 0 || marks.Length > 0) continue;

            var pointed = Gutter().Replace(output[i].Text, "");
            if (pointed.Trim() is not { Length: > 0 } drawn || !drawn.Contains('^') || drawn.Any(mark => mark is not ('^' or '~' or ' '))) continue;

            (code, at, marks) = (Gutter().Replace(output[i - 1].Text, ""), pointed.IndexOf('^'), pointed);
        }

        // A second message at the same place is printed without the line of code, which is under the first.
        if (marks.Length == 0 && index > 0 && At().Match(output[index].Text) is { Success: true } here)
            for (var before = index - 1; before >= 0 && before >= index - 12; before--)
                if (At().Match(output[before].Text) is { Success: true } first)
                    return first.Value == here.Value && before + 2 < index ? PlaceUnder(output, before, cpp) with { Notes = notes } : new Place(code, at, marks, cpp, notes);

        return new Place(code, at, marks, cpp, notes);
    }

    /// <summary>The file, line and column a message begins with.</summary>
    [GeneratedRegex(@"^(?:[A-Za-z]:)?[^\s:][^:]*?:\d+:\d+:")]
    private static partial Regex At();

    private static string Marked(Place place)
    {
        var start = place.Marks.IndexOf('~');
        if (start < 0 || start >= place.Code.Length) return place.At < place.Code.Length ? place.Code[place.At..] : "";

        var end = start;
        while (end < place.Marks.Length && end < place.Code.Length && place.Marks[end] is '~' or '^') end++;
        return place.Code[start..end];
    }

    /// <summary>The bracket of the call, or the function's own, that what the ^ points at is inside.</summary>
    private static (string Masked, int Open)? Around(Place place)
    {
        var masked = CodeText.Mask(place.Code, Syntax.CLike);
        var depth = 0;

        for (var i = Math.Min(place.At, masked.Length) - 1; i >= 0; i--)
        {
            if (masked[i] is ')' or ']' or '}') depth++;
            else if (masked[i] is '(' or '[' or '{' && depth-- == 0) return masked[i] == '(' ? (masked, i) : null;
        }

        return null;
    }

    private static int? ArgumentNumber(Place place) => Around(place) is var (masked, open) ? CFormatSpecifier.Arguments(masked, open + 1, place.At).Count : null;

    private static string Called(Place place) => Around(place) is var (masked, open) ? NameAtEnd().Match(masked[..open]).Value.Trim() : "";

    private static string Changing(Place place, string name) => place.Token switch
    {
        "++" => $"increment of read-only variable '{name}'",
        "--" => $"decrement of read-only variable '{name}'",
        _ => $"assignment of read-only variable '{name}'",
    };

    private static string Closed(string type) => type.Replace(" *", "*", StringComparison.Ordinal).Replace(" &", "&", StringComparison.Ordinal);

    /// <summary>An array's type as what it is passed as, a pointer to its first element.</summary>
    private static string Decayed(string type) => Closed(Regex.Replace(type, @"\s*\[\d+\]$", "*"));

    /// <summary>A type of the library by the name gcc's own library has for it.</summary>
    private static string Standard(string type) => type switch
    {
        "ostream" or "istream" or "string" => "std::" + type,
        _ => type.Replace("std::__list_iterator<", "std::_List_iterator<", StringComparison.Ordinal)
            .Replace("std::__list_const_iterator<", "std::_List_const_iterator<", StringComparison.Ordinal),
    };
}
