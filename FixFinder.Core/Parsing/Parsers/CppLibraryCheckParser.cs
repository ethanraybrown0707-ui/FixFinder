using System.Text;
using System.Text.RegularExpressions;
using FixFinder.Core.Execution;

namespace FixFinder.Core.Parsing.Parsers;

/// <summary>
/// Reads what a C++ program prints when a check of gcc's C++ library, libstdc++, fails. The library checks what some of its
/// functions are given - that an index is below a vector's or a string's size, that a vector is not empty for front(),
/// back() or pop_back(), that a unique_ptr or an optional holds something before * - when a program is built with
/// _GLIBCXX_ASSERTIONS, which gcc 15 turns on for every build without optimising, as Axiom's is. A check that fails prints
/// the line of the library's header it is on, the function it is in and what it checked, then aborts:
/// <c>.../include/c++/bits/stl_vector.h:1263: std::vector&lt;_Tp, _Alloc&gt;::reference std::vector&lt;_Tp, _Alloc&gt;::operator[](size_type)
/// [with _Tp = int; ...]: Assertion '__n &lt; this-&gt;size()' failed.</c>
/// </summary>
/// <remarks>
/// The line it names is the library's, not the program's: which line of the program called the function is said only by the
/// crash report of a second copy of the program (<see cref="NativeCrashReport"/>).
/// </remarks>
public sealed partial class CppLibraryCheckParser : IStackTraceParser
{
    /// <summary>What a program a check of its C++ library stopped is said to have stopped with.</summary>
    public const string LibraryCheck = "C++ library check";

    public string LanguageId => "gcc";
    public string DisplayName => "C++ library check";

    /// <summary>
    /// The library's message. The file is a header in the library's include/c++ folder - which tells it from the program's
    /// own assert - and the function, written in full, has colons of its own, so it runs up to the words that follow it.
    /// </summary>
    [GeneratedRegex(@"^(?<file>(?:[A-Za-z]:)?[^:]*?[\\/]include[\\/]c\+\+[\\/][^:]+?):(?<line>\d+): (?<function>.+?): Assertion '(?<checked>.+)' failed\.\s*$")]
    private static partial Regex CheckFailed();

    /// <summary>An operator's name at the end of the text before its parameters: operator[], operator*, operator-&gt;, operator().</summary>
    [GeneratedRegex(@"operator\s*(?:\(\)|\[\]|->\*?|<=>|<<=?|>>=?|&&|\|\||\+\+|--|[-+*/%^&|~!=<>,]=?)$")]
    private static partial Regex OperatorName();

    /// <summary>What the library's message says: the header and its line, the function, and what was checked.</summary>
    public sealed record Check(string File, int Line, string Function, string Checked, string RawLine)
    {
        /// <summary>The function as a program would call it: std::vector::operator[], std::vector::front().</summary>
        public string Shown => ShortName(Function);

        /// <summary>What the finding says stopped the program: <c>'__n &lt; this-&gt;size()' failed in std::vector::operator[]</c>.</summary>
        public string Message => $"'{Checked}' failed in {Shown}";
    }

    /// <summary>The library's message on this line, or null when it holds none.</summary>
    public static Check? Read(string line) =>
        CheckFailed().Match(line.Trim()) is { Success: true } failed
            ? new Check(ParserHelpers.CleanFilePath(failed.Groups["file"].Value) ?? failed.Groups["file"].Value, int.Parse(failed.Groups["line"].Value),
                failed.Groups["function"].Value, failed.Groups["checked"].Value, line.Trim())
            : null;

    /// <summary>The last of the library's messages a run printed, with the line it was printed on.</summary>
    public static (Check Check, CapturedLine Line)? LastIn(IReadOnlyList<CapturedLine> lines)
    {
        for (var index = lines.Count - 1; index >= 0; index--)
            if (Read(lines[index].Text) is { } check) return (check, lines[index]);

        return null;
    }

    public int Detect(IReadOnlyList<string> lines) => lines.Any(line => Read(line) is not null) ? 90 : 0;

    public ParsedError? Parse(IReadOnlyList<CapturedLine> lines)
    {
        if (LastIn(lines) is not { } found) return null;
        var (check, printed) = found;

        return new ParsedError
        {
            LanguageId = LanguageId,
            Confidence = 90,
            RawText = check.RawLine,
            FirstLineSequence = printed.Sequence,
            ExceptionType = LibraryCheck,
            Message = check.Message,
            Frames = [new ErrorFrame { Order = 0, Symbol = check.Shown, File = check.File, Line = check.Line, RawLine = check.RawLine }],
        };
    }

    /// <summary>
    /// The function a check is in as a program would call it, without the type it gives back, what it takes, or the types a
    /// template was made for: std::vector&lt;_Tp, _Alloc&gt;::reference std::vector&lt;_Tp, _Alloc&gt;::front() [with _Tp = int; ...]
    /// is std::vector::front(), and std::__cxx11::basic_string's operator[] is std::basic_string::operator[]. The function as
    /// the library wrote it when it cannot be read that way.
    /// </summary>
    public static string ShortName(string function)
    {
        var withoutTypes = function.IndexOf(" [with ", StringComparison.Ordinal) is var with and >= 0 ? function[..with] : function;

        // The parameters are in the brackets the last ) closes; what is after them - const, &, noexcept - is passed over.
        var parametersEnd = withoutTypes.LastIndexOf(')');
        if (parametersEnd < 0) return function;

        var parametersStart = -1;
        for (int index = parametersEnd, open = 0; index >= 0 && parametersStart < 0; index--)
        {
            if (withoutTypes[index] == ')') open++;
            else if (withoutTypes[index] == '(' && --open == 0) parametersStart = index;
        }
        if (parametersStart <= 0) return function;

        // The name runs back from the parameters to the space before it that is not inside a template's < >; an operator's
        // own < > or -> is part of its name, not a template's.
        var beforeParameters = withoutTypes[..parametersStart].TrimEnd();
        var operatorAt = OperatorName().Match(beforeParameters) is { Success: true } named ? named.Index : beforeParameters.Length;

        var nameStart = 0;
        for (int index = operatorAt - 1, depth = 0; index >= 0; index--)
        {
            var character = beforeParameters[index];
            if (character == '>') depth++;
            else if (character == '<') depth--;
            else if (character == ' ' && depth == 0) { nameStart = index + 1; break; }
        }

        var qualifiers = new StringBuilder();
        for (int index = nameStart, depth = 0; index < operatorAt; index++)
        {
            var character = beforeParameters[index];
            if (character == '<') depth++;
            else if (character == '>') depth--;
            else if (depth == 0) qualifiers.Append(character);
        }

        var name = (qualifiers + beforeParameters[operatorAt..]).Replace("__cxx11::", "", StringComparison.Ordinal);
        if (name.Length == 0) return function;

        return operatorAt < beforeParameters.Length ? name : name + "()";
    }
}
