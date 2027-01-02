using System.Text.RegularExpressions;
using FixFinder.Core.Analysis.Checks;
using FixFinder.Core.Analysis.Dynamic;
using FixFinder.Core.Checking.Guides;
using FixFinder.Core.LocalFixes;
using FixFinder.Core.Logic;
using FixFinder.Core.Parsing;
using FixFinder.Core.Sources;

namespace FixFinder.Core.Checking;

/// <summary>Turns what a compiler, a run or a pattern found into a finding, with the guide's words filled in.</summary>
public static partial class FindingFactory
{
    [GeneratedRegex(@"^\[[\w-]+\]\s*")]
    private static partial Regex LintCategory();

    public static Finding FromError(
        ParsedError error, FindingKind kind, Severity severity, Confidence confidence, string fallbackFile, FixCandidate? fix = null) =>
        FromReported(error, kind, severity, confidence, fallbackFile, fix, isWarning: false);

    /// <summary>A finding from what a compiler or a run reported - an error, or a compiler's warning.</summary>
    private static Finding FromReported(
        ParsedError error, FindingKind kind, Severity severity, Confidence confidence, string fallbackFile, FixCandidate? fix, bool isWarning)
    {
        var frame = LocalFixContext.OwnFrame(error);
        var file = frame?.File is { Length: > 0 } named ? FileNamed(named, fallbackFile) : fallbackFile;
        var guide = Guidebook.For(file, kind, fix?.LocalFix?.RuleId ?? (BashRunErrors.IsItsOwnCheck(error, file) ? BashGuides.ItsOwnCheck : null), error, isWarning);

        // A line of a file that is not there - node:internal/modules/esm/resolve:271 - is no line of the chosen file's. With no
        // line of its own, the finding is at the line its change makes, when the change is to that file: the import it fixes.
        var line = frame?.File is { Length: > 0 } framed && !string.Equals(Path.GetFileName(framed), Path.GetFileName(file), StringComparison.OrdinalIgnoreCase)
            ? null
            : frame?.Line;
        if (line is null && fix?.LocalFix is { } change && string.Equals(Path.GetFullPath(change.File), Path.GetFullPath(file), StringComparison.OrdinalIgnoreCase))
            line = change.StartLine;

        // What is left open at the end of a Swift file is said of the line after its last, where there is nothing to show.
        if (line is { } said && Path.GetExtension(file).Equals(".swift", StringComparison.OrdinalIgnoreCase)) line = NoFurtherThanTheEnd(file, said);

        var written = line is { } numbered ? SourceFile.Read(file)?.Line(numbered) : null;

        // An error the program raised itself, on purpose - the line it stopped at is its own raise or throw - is explained as
        // that: a check refusing a value. The guide for the error's name says what goes wrong when the language raises it -
        // ValueError's is int("forty-two") - which a raise ValueError("count must not be 0") in a check is not.
        if (!isWarning && kind == FindingKind.Runtime && fix?.LocalFix is null && RaisedOn(written) is { } raises)
            guide = GeneralGuides.RaisedOnPurpose(Guidebook.LanguageName(file), raises);

        // A guide's fix is written for any program, and names nothing of this one's. With no change worked out for this code,
        // the fix is said in the names of the line it stopped on, where those show what the error was about - or after the
        // line itself, so the program's own code is in it.
        if (fix is null && line is { } shown && written is not null)
            guide = guide with { SuggestedFix = FixInTheLinesNames(file, shown, written, error) ?? LineThenFix(shown, written, guide.SuggestedFix) };

        return Build(kind, severity, confidence, file, line, TitleOf(error), guide.Explanation, guide, fix) with
        {
            RuleId = fix?.LocalFix?.RuleId ?? error.ErrorCode ?? error.ShortExceptionType ?? "",
            Error = error,
            Family = CrashFamily(error, file),
        };
    }

    /// <summary>A line, or the last that has anything on it where the line comes after that.</summary>
    private static int NoFurtherThanTheEnd(string file, int line)
    {
        var last = SourceFile.Read(file)?.Lines.ToList().FindLastIndex(text => !string.IsNullOrWhiteSpace(text)) + 1 ?? 0;
        return last > 0 ? Math.Min(line, last) : line;
    }

    [GeneratedRegex(@"^\s*(?<raises>raise|throw)\b")]
    private static partial Regex RaiseOrThrow();

    /// <summary>"raise" or "throw" when the line is one in the program's own code - raise ValueError(...), throw new ... - or null.</summary>
    private static string? RaisedOn(string? written) =>
        written is not null && RaiseOrThrow().Match(written) is { Success: true } said ? said.Groups["raises"].Value : null;

    /// <summary>What to do, in the names of the line it stopped on - for an Elixir map given nil - or null when the guide's words stand.</summary>
    private static string? FixInTheLinesNames(string file, int line, string written, ParsedError error) =>
        Path.GetExtension(file).ToLowerInvariant() is ".ex" or ".exs"
            ? ElixirNilOrigin.FixInTheLinesNames(error.ExceptionType, error.Message, error.RawText, written, line)
            : null;

    /// <summary>The longest line quoted before a guide's fix: a longer one is left to the finding's own line number.</summary>
    private const int LongestQuotedLine = 120;

    /// <summary>
    /// A guide's fix after the line it is for, as written - "Line 12 is `longest = length + 1`. Keep the better of the two..." -
    /// so the program's own names are in it. The fix alone for a line with nothing to read in it - a closing brace - one too
    /// long to quote, or one with a ` of its own, which would end the quote.
    /// </summary>
    internal static string LineThenFix(int line, string? written, string fix)
    {
        var code = written?.Trim() ?? "";
        return code.Length is 0 or > LongestQuotedLine || !code.Any(char.IsLetterOrDigit) || code.Contains('`')
            ? fix
            : $"Line {line} is `{code}`. {fix}";
    }

    [GeneratedRegex(@"^pop from (?:an )?empty (?:list|deque)$")]
    private static partial Regex PoppedFromEmpty();

    /// <summary>
    /// The check that finds the mistake a crash is, so the run that crashed and the analysis that proved it are one finding:
    /// by the exception's name, and by its message where one name means more than one mistake - Python's IndexError is a
    /// list read past its end, or pop() on an empty list; NoSuchElementException is Scala's None.get, Java's get() on an empty
    /// Optional, or Java's getFirst() on an empty list. Each message is the one Python 3.13, Java 21 and .NET 10 were seen to give.
    /// </summary>
    private static string? CrashFamily(ParsedError error, string file) =>
        (error.ShortExceptionType, error.Message ?? "", Path.GetExtension(file).ToLowerInvariant()) switch
        {
            ("IndexError", var said, _) when PoppedFromEmpty().IsMatch(said) => "analysis-empty-collection",
            ("IndexError", "list index out of range", _) => "analysis-index-out-of-range",
            ("EmptyStackException", _, ".java") => "analysis-empty-collection",
            ("NoSuchElementException", "No value present", ".java") => "logic-java-optional-get-unchecked",
            ("NoSuchElementException", _, ".java") => "analysis-empty-collection",
            // Scala's None.get: the crash, and the check that finds .get on an Option nothing checked first, are one mistake.
            ("NoSuchElementException", _, ".scala" or ".sc") => "logic-scala-option-get",
            ("NoSuchElementException", null or "" or "List is empty." or "Collection is empty." or "Array is empty." or "Char sequence is empty." or "ArrayDeque is empty.", ".kt") => "analysis-empty-collection",
            ("NullPointerException", _, ".kt") => "analysis-null-used",
            ("IndexOutOfBoundsException" or "ArrayIndexOutOfBoundsException" or "StringIndexOutOfBoundsException", _, ".kt") => "analysis-index-out-of-range",
            ("StackOverflowError", _, ".kt") => KotlinCallsNeverEnd,

            // What Swift 6.4 printed as it stopped a program, and what it says of a line it works out would always stop one.
            (_, "Division by zero" or "Division by zero in remainder operation" or "division by zero", ".swift") => "analysis-division-by-zero",
            (_, "Index out of range" or "Array index is out of range" or "Negative Array index is out of range" or "String index is out of bounds", ".swift") => "analysis-index-out-of-range",
            (_, "Range requires lowerBound <= upperBound" or "Range requires lowerBound <= upperBound (from range expression)", ".swift") => Analysis.Checks.Failures.RangeBackwards,
            (_, "Can't remove first element from an empty collection" or "Can't remove last element from an empty collection", ".swift") => "analysis-empty-collection",
            (_, var said, ".swift") when said.StartsWith("Unexpectedly found nil while ", StringComparison.Ordinal) => "analysis-null-used",
            (_, var said, ".swift") when said.StartsWith("Error raised at top level", StringComparison.Ordinal) || said.StartsWith("'try!' expression unexpectedly raised", StringComparison.Ordinal) => "analysis-contract-broken",
            (_, "arithmetic overflow", ".swift") => "analysis-below-zero",
            (_, "Dictionary literal contains duplicate keys", ".swift") => SwiftKeyWrittenTwice,
            (Parsing.Parsers.SwiftRuntimeParser.StackOverflow, _, ".swift") => "analysis-recursion-never-ends",
            ("InvalidOperationException", "Stack empty." or "Queue empty." or "Sequence contains no elements", ".cs") => "analysis-empty-collection",

            // A file, a connection or a socket used when closed, and a socket used before it was connected - as Python 3.13 on
            // Windows, Java 21 and .NET 10 said it.
            ("ValueError", "I/O operation on closed file.", _) => "analysis-used-after-close",
            ("ProgrammingError", "Cannot operate on a closed database.", _) => "analysis-connection-used-after-close",
            ("OSError", var said, ".py" or ".pyw") when said.StartsWith("[WinError 10057]", StringComparison.Ordinal) => "analysis-used-before-connect",
            ("OSError", var said, ".py" or ".pyw") when said.StartsWith("[WinError 10038]", StringComparison.Ordinal) => "analysis-connection-used-after-close",
            ("SocketException", "Socket is not connected", ".java") => "analysis-used-before-connect",
            ("SocketException", "Socket is closed", ".java") => "analysis-connection-used-after-close",
            ("InvalidOperationException", "The operation is not allowed on non-connected sockets.", ".cs") => "analysis-used-before-connect",
            ("SocketException", var said, ".cs") when said.Contains("the socket is not connected", StringComparison.Ordinal) => "analysis-used-before-connect",
            ("ObjectDisposedException", var said, ".cs") when said.Contains("System.Net.Sockets.", StringComparison.Ordinal) => "analysis-connection-used-after-close",

            // asyncio.run inside an async def: the crash, and the check that finds the call, are one mistake.
            ("RuntimeError", "asyncio.run() cannot be called from a running event loop", ".py" or ".pyw") => "logic-python-asyncio-run-in-async",

            // Imports that go round in a circle: the crash, and the check that plays the imports out to where they stop, are one
            // mistake. Python 3.13 was seen to say it as cannot import name 'price_with_tax' from 'prices', with a word about renaming.
            ("ImportError", var said, ".py" or ".pyw") when said.StartsWith("cannot import name", StringComparison.Ordinal) => "analysis-circular-import",

            // A function that called itself until there was no room left for the calls.
            ("RecursionError", _, ".py" or ".pyw") => "analysis-recursion-never-ends",
            ("StackOverflowError", _, ".java") => "analysis-recursion-never-ends",
            ("RangeError", "Maximum call stack size exceeded", _) => "analysis-recursion-never-ends",

            // Node.js 24 of a missing value asked for a part of itself, or given one.
            ("TypeError", var said, ".js" or ".mjs" or ".cjs" or ".jsx" or ".ts" or ".mts" or ".cts") when ReadOfNothing().IsMatch(said) => "analysis-null-used",

            // Bash 5.3's words for it, after the sum it was working out.
            (_, var said, ".sh" or ".bash") when said.Contains(": division by 0", StringComparison.Ordinal) => "analysis-division-by-zero",

            // A test given text where it wants a whole number says so, and is not true: the error, and the claim that the test is never
            // true, are one mistake.
            (_, var said, ".sh" or ".bash") when said.EndsWith(": integer expected", StringComparison.Ordinal) => BashTestDecidesNothing,

            // The errors Windows PowerShell 5.1 prints for what the analyses find, and those PHP 8.4 gives.
            (_, var said, ".ps1" or ".psm1") => PowerShellFamily(said),
            (var type, var said, ".php") => PhpFamily(type ?? "", said),

            // The panics rustc 1.98.1's programs were seen to stop with. A position past the end is found by a check of its own too.
            ("panic", "attempt to divide by zero" or "attempt to calculate the remainder with a divisor of zero", ".rs") => "analysis-division-by-zero",
            ("panic", "attempt to subtract with overflow", ".rs") => Analysis.Checks.Failures.BelowZero,
            ("panic", "called `Option::unwrap()` on a `None` value", ".rs") => "analysis-null-used",
            ("panic", var said, ".rs") when said.StartsWith("index out of bounds", StringComparison.Ordinal) => "logic-rust-range-to-length",

            // rustc 1.98.1 refuses to build a line it works out would always panic, naming the panic.
            ("compile error", var said, ".rs") when said.StartsWith("this operation will panic at runtime: attempt to ", StringComparison.Ordinal) => "analysis-division-by-zero",
            ("compile error", var said, ".rs") when said.StartsWith("this operation will panic at runtime: index out of bounds", StringComparison.Ordinal) => "logic-rust-range-to-length",
            ("compile error", var said, ".rs") when said.StartsWith("this arithmetic operation will overflow", StringComparison.Ordinal) && said.Contains(" - ", StringComparison.Ordinal) =>
                Analysis.Checks.Failures.BelowZero,
            var (type, _, _) => CrashExplainedBy.GetValueOrDefault(type ?? ""),
        };

    /// <summary>
    /// The file a frame names: as named, when that is a whole path; else the file of that name beside the chosen one, when
    /// there is one - an OCaml backtrace, or a Java stack trace, names only the file - else the chosen file.
    /// </summary>
    private static string FileNamed(string named, string chosen)
    {
        if (Path.IsPathRooted(named)) return named;

        try
        {
            var beside = Path.Combine(Path.GetDirectoryName(chosen) ?? "", named);
            return File.Exists(beside) ? Path.GetFullPath(beside) : chosen;
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return chosen;
        }
    }

    /// <summary>
    /// The pattern check that reports the same mistake at the same line, so the two become one finding. A collection
    /// changed while a loop walks it is found by a pattern where the code says so plainly and by analysis where it does not.
    /// </summary>
    private static string? SameMistakeAs(string checkId, string file) => (checkId, Path.GetExtension(file).ToLowerInvariant()) switch
    {
        ("analysis-changed-while-looping", ".py" or ".pyw") => "logic-python-modified-while-looping",
        ("analysis-changed-while-looping", ".java" or ".cs") => "logic-modified-while-looping",
        ("analysis-resource-not-closed", ".py" or ".pyw") => "logic-python-file-not-closed",
        ("analysis-text-built-in-loop", ".java" or ".cs") => "logic-string-built-in-loop",
        ("analysis-loop-never-ends", ".py" or ".pyw") => "logic-python-loop-never-advances",
        (_, ".ps1" or ".psm1") => PowerShellPatternFor.GetValueOrDefault(checkId),
        (_, ".rs") => RustPatternFor.GetValueOrDefault(checkId),
        (_, ".php") => PhpPatternFor.GetValueOrDefault(checkId),
        (_, ".sh" or ".bash") => BashPatternFor.GetValueOrDefault(checkId),
        (_, ".kt") => KotlinPatternFor.GetValueOrDefault(checkId),
        (_, ".swift") => SwiftPatternFor.GetValueOrDefault(checkId),
        ("analysis-loop-never-ends", ".c" or ".cpp" or ".cc" or ".cxx" or ".c++" or ".java" or ".cs" or ".js" or ".mjs" or ".cjs") => "logic-loop-never-advances",
        _ => null,
    };

    /// <summary>The pattern check that finds in a PowerShell script what an analysis also does, on the same line.</summary>
    private static readonly IReadOnlyDictionary<string, string> PowerShellPatternFor = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["analysis-loop-never-ends"] = "logic-powershell-loop-never-advances",
        ["analysis-loop-can-get-stuck"] = "logic-powershell-halving-never-stops",
        ["analysis-recursion-never-ends"] = "logic-powershell-recursion-never-stops",
        ["analysis-overwritten-before-read"] = "logic-powershell-overwritten-before-read",
        ["analysis-parameter-ignored"] = "logic-powershell-parameter-ignored",
        ["analysis-flag-never-set"] = "logic-powershell-flag-never-set",
        ["analysis-count-out-of-step"] = "logic-powershell-count-out-of-step",
        ["analysis-never-true"] = "logic-powershell-comparisons-of-one-number",
        ["analysis-always-true"] = "logic-powershell-comparisons-of-one-number",
    };

    /// <summary>The pattern check that finds in a PHP program what an analysis also does, on the same line.</summary>
    private static readonly IReadOnlyDictionary<string, string> PhpPatternFor = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["analysis-loop-never-ends"] = "logic-php-loop-never-advances",
        ["analysis-loop-can-get-stuck"] = "logic-php-halving-never-stops",
        ["analysis-recursion-never-ends"] = "logic-php-recursion-never-stops",
        ["analysis-overwritten-before-read"] = "logic-php-overwritten-before-read",
        ["analysis-parameter-ignored"] = "logic-php-parameter-ignored",
        ["analysis-flag-never-set"] = "logic-php-flag-never-set",
        ["analysis-count-out-of-step"] = "logic-php-count-out-of-step",
        ["analysis-total-replaced-each-time"] = "logic-php-plus-equals-reversed",
        ["analysis-never-true"] = "logic-php-comparisons-of-one-number",
        ["analysis-always-true"] = "logic-php-comparisons-of-one-number",
    };

    /// <summary>
    /// The pattern check that finds in a Rust program what an analysis also does, on the same line. Two find a test that decides
    /// nothing - an else if that can never run, and two comparisons of one number - so those two are one family here.
    /// </summary>
    private static readonly IReadOnlyDictionary<string, string> RustPatternFor = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["analysis-index-out-of-range"] = "logic-rust-range-to-length",
        ["analysis-loop-never-runs"] = "logic-rust-loop-never-runs",
        ["analysis-loop-never-ends"] = "logic-rust-loop-never-advances",
        ["analysis-loop-can-get-stuck"] = "logic-rust-halving-never-stops",
        ["analysis-flag-never-set"] = "logic-rust-flag-never-set",
        ["analysis-count-out-of-step"] = "logic-rust-count-out-of-step",
        ["analysis-never-true"] = TestDecidesNothing,
        ["analysis-always-true"] = TestDecidesNothing,
        ["logic-rust-branch-never-reached"] = TestDecidesNothing,
        ["analysis-overwritten-before-read"] = ValueNeverRead,
        ["analysis-parameter-change-lost"] = ValueNeverRead,
    };

    /// <summary>
    /// The pattern check that finds in a Bash script what an analysis also does, on the same line. Several find a test that decides nothing,
    /// each for a reason of its own, so those are one family here.
    /// </summary>
    private static readonly IReadOnlyDictionary<string, string> BashPatternFor = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["analysis-always-true"] = BashTestDecidesNothing,
        ["analysis-never-true"] = BashTestDecidesNothing,
        ["analysis-flag-never-set"] = BashTestDecidesNothing,
        ["logic-bash-assigns-in-condition"] = BashTestDecidesNothing,
        ["logic-bash-status-of-another"] = BashTestDecidesNothing,
        ["logic-bash-or-one-word"] = BashTestDecidesNothing,
        ["logic-bash-not-empty-unquoted"] = BashTestDecidesNothing,
        ["logic-bash-case-never-reached"] = BashTestDecidesNothing,
        ["analysis-value-never-read"] = "logic-bash-local-hides-status",
    };

    /// <summary>
    /// What a check finds in a Kotlin program that an analysis, a crash or the compiler's own warning also says, on the same line: each is
    /// one mistake, whichever of them found it.
    /// </summary>
    private static readonly IReadOnlyDictionary<string, string> KotlinPatternFor = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["analysis-never-true"] = TestDecidesNothing,
        ["analysis-always-true"] = TestDecidesNothing,
        ["logic-kotlin-branch-never-reached"] = TestDecidesNothing,
        ["logic-kotlin-float-equality"] = TestDecidesNothing,
        ["analysis-overwritten-before-read"] = ValueNeverRead,
        ["analysis-parameter-change-lost"] = ValueNeverRead,
        ["analysis-loop-never-runs"] = "logic-kotlin-loop-never-runs",
        ["analysis-recursion-never-ends"] = KotlinCallsNeverEnd,
        ["analysis-loop-can-get-stuck"] = KotlinCallsNeverEnd,
        ["logic-kotlin-halving-never-stops"] = KotlinCallsNeverEnd,
        ["logic-kotlin-euclid-pair-not-moved"] = KotlinCallsNeverEnd,
        ["logic-kotlin-visited-never-added"] = KotlinCallsNeverEnd,
        ["logic-kotlin-taken-from-empty"] = "analysis-empty-collection",
        ["logic-kotlin-no-stop-when-empty"] = "analysis-empty-collection",
        ["logic-kotlin-mirror-index"] = "analysis-index-out-of-range",
        ["logic-kotlin-range-to-size"] = "analysis-index-out-of-range",
        ["logic-kotlin-not-found-as-position"] = "analysis-index-out-of-range",
        ["logic-kotlin-two-steps-one-asked"] = "analysis-null-used",
    };

    /// <summary>What a check finds in a Swift program that an analysis, a crash or the compiler's own warning also says, on the same line.</summary>
    private static readonly IReadOnlyDictionary<string, string> SwiftPatternFor = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["analysis-never-true"] = TestDecidesNothing,
        ["analysis-always-true"] = TestDecidesNothing,
        ["logic-swift-branch-never-reached"] = TestDecidesNothing,
        ["logic-swift-float-equality"] = TestDecidesNothing,
        ["analysis-overwritten-before-read"] = ValueNeverRead,
        ["analysis-parameter-change-lost"] = ValueNeverRead,
        ["logic-swift-copy-changed"] = ValueNeverRead,
        ["analysis-loop-can-get-stuck"] = "analysis-recursion-never-ends",
        ["logic-swift-recursion-never-stops"] = "analysis-recursion-never-ends",
        ["logic-swift-halving-never-stops"] = "analysis-recursion-never-ends",
        ["logic-swift-euclid-pair-not-moved"] = "analysis-recursion-never-ends",
        ["logic-swift-visited-never-added"] = "analysis-recursion-never-ends",
        ["logic-swift-taken-from-empty"] = "analysis-empty-collection",
        // Swift's marks[0] of an array with nothing in it stops as any position past its end does.
        ["logic-swift-no-stop-when-empty"] = "analysis-index-out-of-range",
        ["logic-swift-mirror-index"] = "analysis-index-out-of-range",
        ["logic-swift-not-found-as-position"] = "analysis-index-out-of-range",
        ["logic-swift-range-to-count"] = "analysis-index-out-of-range",
        ["logic-swift-two-steps-one-asked"] = "analysis-null-used",
    };

    internal const string KotlinCallsNeverEnd = "logic-kotlin-recursion-never-stops";

    internal const string BashTestDecidesNothing = "logic-bash-test-of-one-word";

    internal const string TestDecidesNothing = "logic-rust-comparisons-of-one-number";

    /// <summary>rustc warns of a value nothing reads on the line that gives it, whether another replaces it or the function ends.</summary>
    /// <summary>A key written twice in a dictionary, which swiftc warns of and the program stops at: one mistake, said twice.</summary>
    internal const string SwiftKeyWrittenTwice = "swift-key-written-twice";

    internal const string ValueNeverRead = "analysis-value-never-read";

    [GeneratedRegex(@"^Cannot (?:read|set) properties of (?:undefined|null)\b")]
    private static partial Regex ReadOfNothing();

    /// <summary>The analysis that finds what a PowerShell error says went wrong, by the words of its message; null for any other error.</summary>
    public static string? PowerShellFamily(string said) =>
        PowerShellSaysOf.Where(each => said.Contains(each.Words, StringComparison.Ordinal)).Select(each => each.CheckId).FirstOrDefault();

    /// <summary>Whether PowerShell has an error, in words of its own, for what an analysis finds.</summary>
    public static bool PowerShellSays(string checkId) => PowerShellSaysOf.Any(each => each.CheckId == checkId);

    private static readonly IReadOnlyList<(string Words, string CheckId)> PowerShellSaysOf =
    [
        ("You cannot call a method on a null-valued expression.", "analysis-null-used"),
        ("Cannot index into a null array.", "analysis-null-used"),
        ("cannot be found on this object. Verify that the property exists and can be set.", "analysis-null-used"),
        ("Input string was not in a correct format.", "analysis-not-a-number"),
        ("Cannot validate argument on parameter", "analysis-contract-broken"),
        ("Cannot bind argument to parameter", "analysis-contract-broken"),
        ("Attempted to divide by zero.", "analysis-division-by-zero"),
        ("Collection was of a fixed size.", "analysis-fixed-size-array"),
        ("Collection was modified; enumeration operation may not execute.", "analysis-changed-while-looping"),
        ("Stack empty.", "analysis-empty-collection"),
        ("Queue empty.", "analysis-empty-collection"),
        ("Index was outside the bounds of the array.", "analysis-index-out-of-range"),
        ("Index was out of range. Must be non-negative and less than the size of the collection.", "analysis-index-out-of-range"),
        ("Cannot read from a closed TextReader.", "analysis-used-after-close"),
        ("Cannot write to a closed TextWriter.", "analysis-used-after-close"),
        ("The script failed due to call depth overflow.", "logic-powershell-recursion-never-stops"),
    ];

    /// <summary>
    /// The analysis that finds what a PHP error or warning says went wrong: by its class, and by its message where the class alone
    /// means more than one mistake. Each message is one PHP 8.4.29 was seen to give; before 8.3 it wrote "on value of type null".
    /// </summary>
    public static string? PhpFamily(string type, string said) => type switch
    {
        "DivisionByZeroError" => "analysis-division-by-zero",
        "Error" when PhpUsedNull().IsMatch(said) => "analysis-null-used",
        "Warning" when PhpWarnedOfNull().IsMatch(said) => "analysis-null-used",
        "TypeError" when said == "count(): Argument #1 ($value) must be of type Countable|array, null given" => "analysis-null-used",
        "TypeError" when PhpWrongType().IsMatch(said) => "analysis-type-mismatch",
        "TypeError" when said.EndsWith("(): supplied resource is not a valid stream resource", StringComparison.Ordinal) => "analysis-used-after-close",
        "ValueError" when PhpGivenNothing().IsMatch(said) => "analysis-empty-collection",
        "ArgumentCountError" => "analysis-wrong-arguments",
        _ => null,
    };

    [GeneratedRegex(@"^(?:Call to a member function \S+\(\)|Attempt to (?:assign|modify|increment/decrement) property "".*"") on null$")]
    private static partial Regex PhpUsedNull();

    [GeneratedRegex(@"^(?:Attempt to read property "".*"" on null|Trying to access array offset on (?:value of type )?null|foreach\(\) argument must be of type array\|object, null given)$")]
    private static partial Regex PhpWarnedOfNull();

    [GeneratedRegex(@"^(?:\w|[\\:{}])+\(\): (?:Argument #\d+ \(\$\w+\)|Return value) must be of type .+, .+ (?:given|returned)")]
    private static partial Regex PhpWrongType();

    [GeneratedRegex(@"^(?:(?:max|min)\(\): Argument #1 \(\$value\) must contain at least one element|array_rand\(\): Argument #1 \(\$array\) must not be empty)$")]
    private static partial Regex PhpGivenNothing();

    private static readonly Dictionary<string, string> CrashExplainedBy = new(StringComparer.Ordinal)
    {
        ["KeyNotFoundException"] = "logic-count-from-missing-key",
        ["NullPointerException"] = "logic-count-from-missing-key",
        ["ZeroDivisionError"] = "analysis-division-by-zero",
        ["DivideByZeroException"] = "analysis-division-by-zero",
        ["ArithmeticException"] = "analysis-division-by-zero",
        ["NullReferenceException"] = "analysis-null-used",
    };

    public static Finding FromWarning(ParsedError warning, WarningRating rating, string fallbackFile, FixCandidate? fix = null) =>
        FromReported(warning, rating.Kind, rating.Severity, rating.Confidence, fallbackFile, fix, isWarning: true) with
        {
            Family = rating.SamePatternAs,
            RuleId = fix?.LocalFix?.RuleId ?? warning.ErrorCode ?? WarningName(warning),
        };

    private static string TitleThen(string title, string explanation)
    {
        var trimmed = title.TrimEnd();
        return (trimmed.Length > 0 && trimmed[^1] is '.' or ':' or ';' ? trimmed : trimmed + ".") + " " + explanation;
    }

    private static string WarningName(ParsedError warning) =>
        LintCategory().Match(warning.Message ?? "") is { Success: true } category
            ? $"{warning.LanguageId}-{category.Value.Trim().Trim('[', ']')}"
            : $"{warning.LanguageId}-warning";

    public static Finding FromPattern(LogicFinding finding, SourceFile source, string? fixCheckedBy, bool fixCompiles)
    {
        var guide = Guidebook.For(source.Path, finding.Kind, finding.PatternId);
        var fix = fixCompiles ? finding.Fix : null;

        var suggested = fix is not null ? TitleThen(fix.Title, fix.Explanation) : LineThenFix(finding.Line, source.Line(finding.Line), guide.SuggestedFix);
        var found = Sentence(finding.Message, source, finding.Line);
        var example = fix is not null ? CorrectedCode.From(fix, source) : guide.Example;

        return new Finding
        {
            Kind = finding.Kind,
            Severity = finding.Severity,
            Confidence = fixCompiles || finding.Fix is null ? finding.Confidence : Lower(finding.Confidence),
            File = source.Path,
            Line = finding.Line,
            Title = guide.Title ?? found,
            Explanation = FoundThenExplained(found, guide),
            Found = found,
            WhyItMatters = guide.WhyItMatters,
            SuggestedFix = suggested,
            CorrectedExample = example,
            ExampleIsFromYourCode = fix is not null,
            FixCheckedBy = fix is not null ? fixCheckedBy : null,
            RuleId = finding.PatternId,
            Fix = fix,
            Change = fix is not null ? CodeChange.From(fix, source) : null,
            CameFrom = FixOrigin.OwnRule(fix?.RuleId),
            Family = RustPatternFor.GetValueOrDefault(finding.PatternId) ?? BashPatternFor.GetValueOrDefault(finding.PatternId) ?? KotlinPatternFor.GetValueOrDefault(finding.PatternId) ?? SwiftPatternFor.GetValueOrDefault(finding.PatternId) ?? finding.PatternId,
        };
    }

    /// <param name="source">The file the finding is in, needed to show a change to it side by side.</param>
    /// <param name="fixCheckedBy">What checking the change showed, when it was checked.</param>
    /// <param name="fixCompiles">False when a copy of the file with the change did not compile, so it is not offered.</param>
    public static Finding FromAnalysis(AnalysisFinding finding, SourceFile? source = null, string? fixCheckedBy = null, bool fixCompiles = false)
    {
        var guide = Guidebook.For(finding.Span.File, finding.Kind, finding.CheckId);

        // A change worked out for this very code shows what it would be, in place of the guide's general example - but
        // only once a copy of the file with it has been checked, and never when that copy did not compile.
        var fix = source is not null && fixCompiles ? finding.Fix : null;
        var found = Sentence(finding.Message, source ?? SourceFile.Read(finding.Span.File), finding.Span.Line);

        return new Finding
        {
            Kind = finding.Kind,
            Severity = finding.Severity,
            Confidence = finding.Confidence,
            File = finding.Span.File,
            Line = finding.Span.Line,
            Title = guide.Title ?? found,
            Explanation = FoundThenExplained(found, guide),
            Found = found,
            WhyItMatters = guide.WhyItMatters,
            SuggestedFix = fix is not null
                ? TitleThen(fix.Title, fix.Explanation)
                : LineThenFix(finding.Span.Line, (source ?? SourceFile.Read(finding.Span.File))?.Line(finding.Span.Line), guide.SuggestedFix),
            CorrectedExample = fix is not null ? CorrectedCode.From(fix, source!) : guide.Example,
            ExampleIsFromYourCode = fix is not null,
            FixCheckedBy = fix is not null ? fixCheckedBy : null,
            Fix = fix,
            Change = fix is not null ? CodeChange.From(fix, source) : null,
            CameFrom = fix is not null ? FixOrigin.OwnRule(fix.RuleId) : null,
            RuleId = finding.CheckId,
            Family = SameMistakeAs(finding.CheckId, finding.Span.File) ?? finding.CheckId,
            FoundBy = finding.FoundBy,
            Witness = finding.Witness,
            Slice = finding.Slice,
            Schedule = finding.Schedule,
            Confirmation = finding.Confirmation,
            Contested = finding.Contested,
            State = finding.State,
        };
    }

    /// <summary>A change to the code the tests call that every test still passed with: a suggestion on the line it was made to.</summary>
    public static Finding FromMissedChange(MissedChange missed, int tests)
    {
        const string rule = "tests-miss-change";
        var guide = Guidebook.For(missed.File, FindingKind.Logic, rule);
        var found = $"Every one of the {tests} tests still passed with line {missed.Line} changed from `{missed.Was.Trim()}` to `{missed.Became.Trim()}` - " +
                    $"{missed.Kind} - in a copy of the program, so that mistake there would go unnoticed.";

        return new Finding
        {
            Kind = FindingKind.Logic,
            Severity = Severity.Suggestion,
            Confidence = Confidence.Certain,
            File = missed.File,
            Line = missed.Line,
            Title = $"The tests do not notice `{missed.From}` changed to `{missed.To}` on line {missed.Line}",
            Explanation = $"{found} {guide.Explanation}",
            Found = found,
            WhyItMatters = guide.WhyItMatters,
            SuggestedFix = guide.SuggestedFix,
            CorrectedExample = guide.Example,
            RuleId = rule,
            Family = rule,
        };
    }

    public static Finding FromWrongOutput(LogicRepairResult result, int runs, string file, SourceFile? source)
    {
        var stopped = result.Mismatch.Ending != RunEnding.Finished;
        var rule = stopped ? "stopped-before-expected-output" : "wrong-output";
        var guide = Guidebook.For(file, FindingKind.Logic, rule);
        var run = runs == 1 ? "The program" : $"Run {result.FailingRun} of {runs}";
        var line = result.Fix?.StartLine ?? result.Suspicious.FirstOrDefault()?.Line;

        var suspects = result.Suspicious.Take(5).Select(s => s.Line.ToString()).ToList();

        var suggested = result.Fix is { } fix
            ? TitleThen(fix.Title, fix.Explanation)
            : suspects.Count > 0
                ? $"Look first at line{(suspects.Count == 1 ? "" : "s")} {string.Join(", ", suspects)} - the wrong runs went through " +
                  "them more than the right ones. Axiom tried small changes there and none made every run right, so the mistake " +
                  "probably needs more than a one-word change."
                : guide.SuggestedFix;

        return new Finding
        {
            Kind = FindingKind.Logic,
            Severity = Severity.Error,
            Confidence = result.Fix is null ? Confidence.Certain : result.Runs > 1 ? Confidence.Likely : Confidence.Possible,
            File = file,
            Line = line,
            Title = stopped ? $"{run} stopped before printing what you expected" : $"{run} printed the wrong output",
            Explanation = $"{guide.Explanation} {Sentence(result.Mismatch.Describe())}",
            Found = Sentence(result.Mismatch.Describe()),
            WhyItMatters = guide.WhyItMatters,
            SuggestedFix = suggested,
            CorrectedExample = result.Fix is { } found ? CorrectedCode.From(found, source) : "",
            ExampleIsFromYourCode = result.Fix is not null,
            FixCheckedBy = result.Fix is not null ? LogicRepair.Describe(result) : null,
            RuleId = rule,
            Fix = result.Fix,
            Change = result.Fix is { } repaired ? CodeChange.From(repaired, source) : null,
            CameFrom = result.Fix is null ? null : FixOrigin.OwnRule(rule),
            Family = rule,
        };
    }

    /// <summary>
    /// What a finding of a check says: what was found in this program first, then the guide's account of this kind of
    /// mistake, so what is particular to this program is never hidden behind the general idea.
    /// </summary>
    private static string FoundThenExplained(string found, MistakeGuide guide) =>
        string.IsNullOrWhiteSpace(guide.Explanation) ? found : $"{found} {guide.Explanation}";

    private static Finding Build(
        FindingKind kind, Severity severity, Confidence confidence, string file, int? line, string title, string explanation,
        MistakeGuide guide, FixCandidate? fix)
    {
        var example = fix is not null ? CorrectedCode.From(fix) : null;

        // A candidate from a source other than a local rule carries no structural edit, and without one there is
        // nothing to lay side by side: the example is shown on its own rather than as a change to the user's code.
        var edit = fix?.LocalFix;

        return new Finding
        {
            Kind = kind,
            Severity = severity,
            Confidence = confidence,
            File = file,
            Line = line,
            Title = title,
            Explanation = explanation,
            WhyItMatters = guide.WhyItMatters,
            SuggestedFix = fix is null ? guide.SuggestedFix : FixText(fix),
            CorrectedExample = example ?? guide.Example,
            ExampleIsFromYourCode = example is not null,
            FixCheckedBy = example is not null ? fix?.CheckedBy : null,
            Fix = edit,
            Change = edit is not null ? CodeChange.From(edit, SourceFile.Read(edit.File)) : null,
            CameFrom = Origin(fix, edit),
        };
    }

    /// <summary>
    /// Where a fix came from: the page, when it was taken from one, and otherwise the rule of FixFinder's own that
    /// worked it out. A candidate with neither is left unattributed rather than credited to something plausible.
    /// </summary>
    private static FixOrigin? Origin(FixCandidate? candidate, LocalFix? edit)
    {
        if (candidate is { Url.Length: > 0 } page)
        {
            return new FixOrigin { SourceName = page.SourceName, Title = page.Title, Url = page.Url };
        }

        // What the language suggested itself is credited to it, not to a rule of FixFinder's.
        if (candidate is not null && edit is not null && RuntimeSuggestion.SuggestedBy(candidate) is { } language)
        {
            return FixOrigin.FromTheLanguage(language);
        }

        return FixOrigin.OwnRule(edit?.RuleId);
    }

    private static string FixText(FixCandidate fix) => fix.LocalFix is { } local
        ? TitleThen(local.Title, local.Explanation)
        : fix.Title;

    public static string TitleOf(ParsedError error)
    {
        var message = (error.Message ?? "").ReplaceLineEndings(" ").Trim();
        message = LintCategory().Replace(message, "");

        if (message.Length > 160) message = message[..157] + "...";

        return error.ExceptionType switch
        {
            "compile error" or "compile warning" or "link error" when error.ErrorCode is { Length: > 0 } code => $"{code}: {message}",
            "compile error" or "compile warning" or "link error" => Capitalised(message),
            _ when message.Length == 0 => error.ShortExceptionType ?? "Error",
            // Go's "runtime error: invalid memory address or nil pointer dereference" and Bash's "syntax error near unexpected token" already start with their kind.
            _ when error.ShortExceptionType is { Length: > 0 } kind && (message.StartsWith(kind + ":", StringComparison.Ordinal) || message.StartsWith(kind + " ", StringComparison.Ordinal)) => message,
            _ => $"{error.ShortExceptionType ?? error.ErrorCode ?? "Error"}: {message}",
        };
    }

    private static Confidence Lower(Confidence confidence) => confidence switch
    {
        Confidence.Certain => Confidence.Likely,
        _ => Confidence.Possible,
    };

    private static string Capitalised(string text) => text.Length == 0 ? text : char.ToUpperInvariant(text[0]) + text[1..];

    [GeneratedRegex(@"^\p{Ll}\w*")]
    private static partial Regex FirstWord();

    /// <summary>The words a sentence begins with that a line of code can hold as well.</summary>
    private static readonly HashSet<string> EnglishFirst = new(StringComparer.Ordinal)
    {
        "a", "all", "an", "and", "any", "both", "each", "every", "for", "from", "if", "in", "is", "it", "no", "not", "of", "on", "one", "only", "or", "the", "this", "to", "when", "while", "with",
    };

    /// <summary>
    /// A message as a sentence. One that begins with a name written where it was found keeps it as the program writes it: total and
    /// Total can be two names.
    /// </summary>
    private static string Sentence(string text, SourceFile? source = null, int line = 0)
    {
        var first = FirstWord().Match(text.Trim()).Value;
        var isAName = first.Length > 0 && source is not null && !EnglishFirst.Contains(first) &&
                      Enumerable.Range(line, 4).Any(near => source.Line(near) is { } code && Regex.IsMatch(code, $@"(?<!\w){first}(?!\w)"));
        var trimmed = isAName ? text.Trim() : Capitalised(text.Trim());
        return trimmed.Length == 0 || trimmed.EndsWith('.') || trimmed.EndsWith('?') ? trimmed : trimmed + ".";
    }
}
