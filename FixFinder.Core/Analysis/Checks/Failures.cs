using FixFinder.Core.Analysis.Ir;

namespace FixFinder.Core.Analysis.Checks;

/// <summary>
/// What each language does when a program goes wrong, in the words its own messages use - and the few rules that differ
/// between them: what counts as whole-number division, and what may be nothing without anything going wrong.
/// </summary>
public static class Failures
{
    /// <summary>The check for a number of a type with nothing below 0, Rust's usize or Swift's UInt, taken below it.</summary>
    public const string BelowZero = "analysis-below-zero";

    /// <summary>What taking a number of such a type below 0 fails with, in a Rust program built with cargo run or rustc, and in Swift's.</summary>
    public static string TakingBelowZero(SourceLanguage language) =>
        language == SourceLanguage.Swift ? "the failure \"arithmetic overflow\"" : "the panic \"attempt to subtract with overflow\"";

    /// <summary>The check for a Swift range whose end is below its start, <c>1...0</c>, which no range can be made of.</summary>
    public const string RangeBackwards = "analysis-range-backwards";

    /// <summary>What making such a range fails with.</summary>
    public const string MakingARangeBackwards = "the error \"Range requires lowerBound <= upperBound\"";

    /// <summary>What the language calls this nothing: JavaScript's undefined when it is that one, or else its null.</summary>
    public static string Nothing(SourceLanguage language, NothingKind kind) => kind == NothingKind.Undefined ? "undefined" : Nothing(language);

    /// <summary>What the language calls nothing: None, nil, NULL, nullptr, null.</summary>
    public static string Nothing(SourceLanguage language) => language switch
    {
        SourceLanguage.Python => "None",
        SourceLanguage.Go => "nil",
        SourceLanguage.C => "NULL",
        SourceLanguage.Cpp => "nullptr",
        SourceLanguage.PowerShell => "$null",
        SourceLanguage.Rust => "None",
        SourceLanguage.Swift => "nil",
        _ => "null",
    };

    public static string True(SourceLanguage language) => language switch
    {
        SourceLanguage.Python => "True",
        SourceLanguage.PowerShell => "$true",
        _ => "true",
    };

    public static string False(SourceLanguage language) => language switch
    {
        SourceLanguage.Python => "False",
        SourceLanguage.PowerShell => "$false",
        _ => "false",
    };

    /// <summary>The members None has as well, so asking for one of them says nothing.</summary>
    private static readonly HashSet<string> MembersOfNone = new(StringComparer.Ordinal)
    {
        "__bool__", "__class__", "__delattr__", "__dir__", "__doc__", "__eq__", "__format__", "__ge__", "__getattribute__", "__getstate__", "__gt__",
        "__hash__", "__init__", "__init_subclass__", "__le__", "__lt__", "__ne__", "__new__", "__reduce__", "__reduce_ex__", "__repr__", "__setattr__",
        "__sizeof__", "__str__", "__subclasshook__",
    };

    /// <summary>
    /// Whether Python's isinstance, hasattr or callable, answering yes to these arguments, says that the first is not None:
    /// every class but object and None's own, and every member None does not have.
    /// </summary>
    public static bool RulesOutNothing(string asked, IReadOnlyList<Argument> arguments) => (asked, arguments) switch
    {
        ("callable", [_]) => true,
        ("isinstance", [_, { Value: var types }]) => !IrWalk.Within(types).Any(type => type is Literal { Kind: LiteralKind.Null } or Name { Identifier: "object" or "NoneType" } or Member { MemberName: "NoneType" }),
        ("hasattr", [_, { Value: Literal { Value: string member } }]) => !MembersOfNone.Contains(member),
        _ => false,
    };

    /// <summary>Whether a collection is written out with a None in it.</summary>
    public static bool HoldsNothing(Expr collection) =>
        collection is CollectionLiteral { Items: var items } && items.Any(item => item is Literal { Kind: LiteralKind.Null });

    /// <summary>
    /// What a message calls an error a function throws: the name of its class, but for PowerShell's <c>throw 'not enough money'</c>, which
    /// makes a RuntimeException that nobody wrote.
    /// </summary>
    public static string Thrown(SourceLanguage language, string exception) =>
        language == SourceLanguage.PowerShell && exception == "RuntimeException" ? "an error" : exception;

    /// <param name="forWhatIsLeft">Whether it is what is left over that was asked for, with %, which Rust and Swift say in words of their own.</param>
    public static string DividingByZero(SourceLanguage language, bool forWhatIsLeft = false) => language switch
    {
        SourceLanguage.Rust when forWhatIsLeft => "the panic \"attempt to calculate the remainder with a divisor of zero\"",
        SourceLanguage.Swift => forWhatIsLeft ? "the error \"Division by zero in remainder operation\"" : "the error \"Division by zero\"",
        SourceLanguage.Python => "ZeroDivisionError",
        SourceLanguage.CSharp => "a DivideByZeroException",
        SourceLanguage.Go => "a panic - integer divide by zero",
        SourceLanguage.C or SourceLanguage.Cpp => "undefined behaviour - dividing by zero usually stops the program",
        SourceLanguage.PowerShell => "the error \"Attempted to divide by zero.\"",
        SourceLanguage.Rust => "the panic \"attempt to divide by zero\"",
        SourceLanguage.Php => "a DivisionByZeroError",
        SourceLanguage.Bash => "the error \"division by 0\"",
        _ => "an ArithmeticException",
    };

    /// <summary>What PHP's <c>max</c>, <c>min</c> and <c>array_rand</c> refuse an array with nothing in it with.</summary>
    /// <param name="call">The call as it is written, whose name PHP says in its own spelling.</param>
    public static string GivenNothing(string call)
    {
        var name = call[..Math.Max(call.IndexOf('('), 0)].Trim().TrimStart('\\').ToLowerInvariant();
        return name == "array_rand"
            ? "the ValueError \"array_rand(): Argument #1 ($array) must not be empty\""
            : $"the ValueError \"{name}(): Argument #1 ($value) must contain at least one element\"";
    }

    /// <summary>What taking a value out of a None fails with in Rust: unwrap() has words of its own, and expect(...) says the ones it is given.</summary>
    /// <param name="taking">The code that takes it out: <c>marks.first().expect("no marks")</c>.</param>
    public static string TakingOutOfNone(string taking)
    {
        var words = taking.LastIndexOf(".expect(", StringComparison.Ordinal);
        if (words < 0) return UsingNothing(SourceLanguage.Rust);

        var given = taking[(words + ".expect(".Length)..].TrimEnd(')', ' ');
        return given.Length > 2 && given[0] == '"' && given.IndexOf('"', 1) == given.Length - 1 && !given.Contains('\\') ? $"the panic {given}" : "a panic with the words `expect` is given";
    }

    /// <param name="takingAnItem">Whether the value was indexed rather than read from, which Python reports differently.</param>
    public static string UsingNothing(SourceLanguage language, bool takingAnItem = false) => language switch
    {
        SourceLanguage.Python => takingAnItem ? "TypeError" : "AttributeError",
        SourceLanguage.CSharp => "a NullReferenceException",
        SourceLanguage.Go => "a panic - nil pointer dereference",
        SourceLanguage.C or SourceLanguage.Cpp => "undefined behaviour - going through a null pointer usually stops the program",
        SourceLanguage.JavaScript => "a TypeError",
        SourceLanguage.Rust => "the panic \"called `Option::unwrap()` on a `None` value\"",
        SourceLanguage.Swift => "the error \"Unexpectedly found nil while unwrapping an Optional value\"",
        SourceLanguage.PowerShell => takingAnItem ? "the error \"Cannot index into a null array.\"" : "the error \"You cannot call a method on a null-valued expression.\"",
        _ => "a NullPointerException",
    };

    /// <summary>What PowerShell says when a property of $null is given a value; reading one gives $null, with no error.</summary>
    public static string SettingAPropertyOfNothing(string property) =>
        $"the error \"The property '{property}' cannot be found on this object. Verify that the property exists and can be set.\"";

    /// <summary>
    /// What is asked for a position it does not have, in a word, and what that fails with. Java's brackets are only ever an array's; Kotlin's
    /// are a text's, an array's or a list's, and each fails in its own way.
    /// </summary>
    public static (string Called, string Failure) OutsideOf(SourceLanguage language, IrType? type) => (language, type?.Name) switch
    {
        (SourceLanguage.Java, _) or (SourceLanguage.Kotlin, "Array" or "IntArray" or "LongArray" or "DoubleArray" or "FloatArray" or "BooleanArray" or "CharArray" or "ShortArray" or "ByteArray") =>
            ("array", "an ArrayIndexOutOfBoundsException"),
        (SourceLanguage.Kotlin, "String") => ("text", "a StringIndexOutOfBoundsException"),
        _ => ("list", OutsideTheList(language)),
    };

    public static string OutsideTheList(SourceLanguage language) => language switch
    {
        SourceLanguage.Python => "IndexError",
        SourceLanguage.CSharp => "an index out of range exception",
        SourceLanguage.Go => "a panic - index out of range",
        SourceLanguage.C or SourceLanguage.Cpp => "undefined behaviour - it reads or writes past the end of the array",
        SourceLanguage.PowerShell => "the error \"Index was outside the bounds of the array.\"",
        SourceLanguage.Rust => "the panic \"index out of bounds\"",
        SourceLanguage.Swift => "the error \"Index out of range\"",
        _ => "an IndexOutOfBoundsException",
    };

    /// <param name="taking">The code that takes one, which Swift has different words for: <c>marks.removeFirst()</c>, and <c>marks.first!</c>.</param>
    public static string TakingFromEmpty(SourceLanguage language, string taking = "") => language switch
    {
        SourceLanguage.Swift when taking.Contains("removeFirst", StringComparison.Ordinal) => "the error \"Can't remove first element from an empty collection\"",
        SourceLanguage.Swift when taking.Contains("removeLast", StringComparison.Ordinal) => "the error \"Can't remove last element from an empty collection\"",
        SourceLanguage.Swift => UsingNothing(SourceLanguage.Swift),
        SourceLanguage.Python => "IndexError",
        SourceLanguage.CSharp or SourceLanguage.PowerShell => "an InvalidOperationException",
        _ => "a NoSuchElementException",
    };

    /// <summary>
    /// The exceptions a failure raises, by the names a handler catches them by - except ZeroDivisionError, catch
    /// (ArithmeticException e) - so a failure the code catches on purpose can be told from one that stops the program.
    /// More than one where the code does not show which it will be, and then a handler has to catch them all. Null where
    /// the language raises nothing a handler catches - undefined behaviour in C and C++, a panic in Go - or the check is
    /// not about something failing.
    /// </summary>
    /// <param name="failing">The expression that fails, when it can be found: what it is decides the exception in places.</param>
    /// <param name="declared">The types the function's names are declared with.</param>
    public static IReadOnlyList<string>? Raised(string check, SourceLanguage language, Expr? failing, IReadOnlyDictionary<string, IrType> declared) =>
        (check, language) switch
        {
            ("analysis-division-by-zero", SourceLanguage.Python) => ["ZeroDivisionError"],
            ("analysis-division-by-zero", SourceLanguage.Java) => ["ArithmeticException"],
            ("analysis-division-by-zero", SourceLanguage.CSharp) => ["DivideByZeroException"],

            ("analysis-not-a-number", SourceLanguage.Python) => ["ValueError"],
            ("analysis-not-a-number", SourceLanguage.Java) => ["NumberFormatException"],
            ("analysis-not-a-number", SourceLanguage.CSharp) => ["FormatException"],

            // Python reads an attribute of None as an AttributeError, and takes an item from it or walks it as a TypeError.
            ("analysis-null-used", SourceLanguage.Python) => failing switch
            {
                Member => ["AttributeError"],
                null => ["AttributeError", "TypeError"],
                _ => ["TypeError"],
            },
            ("analysis-null-used", SourceLanguage.Java) => ["NullPointerException"],
            ("analysis-null-used", SourceLanguage.CSharp) => ["NullReferenceException"],
            ("analysis-null-used", SourceLanguage.JavaScript) => ["TypeError"],

            ("analysis-index-out-of-range", SourceLanguage.Python) => ["IndexError"],
            ("analysis-index-out-of-range", SourceLanguage.Java) => failing is ElementAccess ? ["ArrayIndexOutOfBoundsException"] : ["IndexOutOfBoundsException"],
            ("analysis-index-out-of-range", SourceLanguage.CSharp) => CSharpIndexRaises(failing, declared),

            ("analysis-empty-collection", SourceLanguage.Python) => failing is Call { Callee: Member { MemberName: "pop" or "popleft" } } ? ["IndexError"] : null,
            ("analysis-empty-collection", SourceLanguage.Java) => JavaTakingRaises(failing, declared),
            ("analysis-empty-collection", SourceLanguage.CSharp) => ["InvalidOperationException"],

            // listOf(4, 5)[2] is refused by the array inside it, mutableListOf(4, 5)[2] by the list, and "ab"[2] by the text.
            ("analysis-division-by-zero", SourceLanguage.Kotlin) => ["ArithmeticException"],
            ("analysis-not-a-number", SourceLanguage.Kotlin) => ["NumberFormatException"],
            ("analysis-null-used", SourceLanguage.Kotlin) => ["NullPointerException"],
            ("analysis-index-out-of-range", SourceLanguage.Kotlin) => ["ArrayIndexOutOfBoundsException", "IndexOutOfBoundsException", "StringIndexOutOfBoundsException"],
            ("analysis-empty-collection", SourceLanguage.Kotlin) => ["NoSuchElementException"],

            // PowerShell raises each as an error a catch block of any of the types above it takes.
            ("analysis-division-by-zero", SourceLanguage.PowerShell) => ["DivideByZeroException"],
            ("analysis-null-used", SourceLanguage.PowerShell) => ["RuntimeException"],
            ("analysis-index-out-of-range", SourceLanguage.PowerShell) => ["IndexOutOfRangeException"],
            ("analysis-empty-collection", SourceLanguage.PowerShell) => ["InvalidOperationException"],
            ("analysis-fixed-size-array", SourceLanguage.PowerShell) => ["NotSupportedException"],
            ("analysis-changed-while-looping", SourceLanguage.PowerShell) => ["InvalidOperationException"],

            // What null does in PHP depends on how it is used, which the check that finds it says.
            ("analysis-division-by-zero", SourceLanguage.Php) => ["DivisionByZeroError"],
            ("analysis-empty-collection", SourceLanguage.Php) => ["ValueError"],

            // Everything that goes wrong in Rust is a panic, which a test marked #[should_panic] is there to see.
            ("analysis-division-by-zero" or "analysis-null-used" or "analysis-index-out-of-range" or "analysis-empty-collection" or
                "analysis-assert-always-fails" or BelowZero, SourceLanguage.Rust) => [RustForms.Panic],

            ("analysis-type-mismatch" or "analysis-wrong-arguments", SourceLanguage.Python) => ["TypeError"],
            ("analysis-assert-always-fails", SourceLanguage.Python or SourceLanguage.Java) => ["AssertionError"],
            _ => null,
        };

    /// <summary>
    /// An index outside a C# array or string raises an IndexOutOfRangeException; outside a List, an
    /// ArgumentOutOfRangeException. Where the declared type does not say which it is, it may be either.
    /// </summary>
    private static IReadOnlyList<string> CSharpIndexRaises(Expr? failing, IReadOnlyDictionary<string, IrType> declared) =>
        failing is ElementAccess { Target: Name { Identifier: var indexed } } && declared.TryGetValue(indexed, out var type)
            ? type.Name switch
            {
                "array" or "string" or "String" => ["IndexOutOfRangeException"],
                "List" => ["ArgumentOutOfRangeException"],
                _ => ["IndexOutOfRangeException", "ArgumentOutOfRangeException"],
            }
            : ["IndexOutOfRangeException", "ArgumentOutOfRangeException"];

    /// <summary>
    /// Java's Stack raises an EmptyStackException from pop; its deques and lists raise a NoSuchElementException. Where the
    /// declared type does not say which a pop is taken from, it may be either.
    /// </summary>
    private static IReadOnlyList<string> JavaTakingRaises(Expr? failing, IReadOnlyDictionary<string, IrType> declared) => failing switch
    {
        Call { Callee: Member { MemberName: "pop", Target: Name { Identifier: var owner } } } when declared.TryGetValue(owner, out var type) =>
            type.Name == "Stack" ? ["EmptyStackException"] : type.Name is "Deque" or "ArrayDeque" or "LinkedList" ? ["NoSuchElementException"] : ["EmptyStackException", "NoSuchElementException"],
        Call { Callee: Member { MemberName: "pop" } } or null => ["EmptyStackException", "NoSuchElementException"],
        _ => ["NoSuchElementException"],
    };

    /// <summary>
    /// Whether dividing can fail at all, and whether these two values divide as whole numbers. Go gives both sides of a
    /// division the same type, so one side being a whole number settles it; JavaScript has one number type and gives
    /// Infinity rather than failing. PHP fails whatever kind of number either is, and Bash has whole numbers alone.
    /// </summary>
    public static bool WholeNumberDivision(SourceLanguage language, bool leftIsWhole, bool rightIsWhole, bool leftIsReal, bool rightIsReal, bool leftIsLiteral,
        bool rightIsLiteral)
    {
        if (language == SourceLanguage.JavaScript) return false;
        if (language is SourceLanguage.Php or SourceLanguage.Bash || leftIsWhole && rightIsWhole) return true;
        if (language is not (SourceLanguage.Go or SourceLanguage.Rust or SourceLanguage.Swift)) return false;

        return leftIsWhole && !leftIsLiteral && !rightIsReal || rightIsWhole && !rightIsLiteral && !leftIsReal;
    }

    /// <summary>
    /// Whether taking an item from nothing goes wrong. In Go a nil slice has no items and a nil map reads as missing, so
    /// neither fails; walking through either is fine too.
    /// </summary>
    public static bool NothingCanBeIndexed(SourceLanguage language) => language is SourceLanguage.Go or SourceLanguage.Kotlin or SourceLanguage.Swift;

    /// <summary>Whether walking through nothing goes wrong: ranging over a nil slice, map or channel in Go, or over $null in PowerShell, goes round no times.</summary>
    public static bool NothingCanBeWalked(SourceLanguage language) => language is SourceLanguage.Go or SourceLanguage.PowerShell or SourceLanguage.Kotlin or SourceLanguage.Swift;

    /// <summary>
    /// Whether a method can run on nothing. A Go method with a pointer receiver runs even when the pointer is nil - the
    /// standard library relies on it - so only reading a field of nothing is a mistake.
    /// </summary>
    public static bool NothingCanRunMethods(SourceLanguage language) => language is SourceLanguage.Go or SourceLanguage.Kotlin or SourceLanguage.Swift;

    /// <summary>Whether reading a property of nothing goes wrong: PowerShell's $null gives $null for any, with no error.</summary>
    public static bool ReadingAPropertyOfNothingFails(SourceLanguage language) => language is not (SourceLanguage.PowerShell or SourceLanguage.Kotlin or SourceLanguage.Swift);

    /// <summary>Whether dividing always gives a fraction's kind of number: JavaScript has one number type, and Python's / always does.</summary>
    public static bool DivisionGivesReal(SourceLanguage language) => language is SourceLanguage.Python or SourceLanguage.JavaScript;

    /// <summary>Whether whole numbers wrap round when they grow too large: they do not in Python or JavaScript, in PowerShell or PHP, whose int becomes a number with a point, nor in Rust and Swift, which stop. Bash's do only past what 64 bits hold.</summary>
    public static bool NumbersWrapRound(SourceLanguage language) => language is not (SourceLanguage.Python or SourceLanguage.JavaScript or SourceLanguage.PowerShell or SourceLanguage.Php or SourceLanguage.Rust or SourceLanguage.Bash or SourceLanguage.Swift);

    /// <summary>
    /// Whether asking for a position that does not exist goes wrong. JavaScript gives undefined, PowerShell and PHP null, and Bash nothing,
    /// rather than failing, so the mistake shows up later, where that is used.
    /// </summary>
    public static bool ReadingPastTheEndFails(SourceLanguage language) => language is not (SourceLanguage.JavaScript or SourceLanguage.PowerShell or SourceLanguage.Php or SourceLanguage.Bash);

    /// <summary>
    /// Whether an empty collection counts as false. It does in Python; in JavaScript every object and array is true,
    /// however empty, and only 0, "" and nothing are false.
    /// </summary>
    public static bool EmptyIsFalse(SourceLanguage language) => language is not SourceLanguage.JavaScript;

    /// <summary>
    /// Whether handing a list to other code can change how long it is. A Go slice is a value: what the function it was
    /// given to does cannot make the caller's slice longer or shorter, though a map or a set it shares still can. A Bash array is never
    /// handed over itself, only the words it becomes.
    /// </summary>
    public static bool ListsKeepTheirLength(SourceLanguage language) => language is SourceLanguage.Go or SourceLanguage.Bash;

    /// <summary>
    /// Whether an ordinary call can fail in a way that skips the code after it. Go has no exceptions - only a panic,
    /// which is not something ordinary code guards against - so a lock released after a call is not a warning. Nor has Bash, and a call that
    /// can in Swift has try before it.
    /// </summary>
    public static bool CallsCanThrow(SourceLanguage language) => language is not (SourceLanguage.Go or SourceLanguage.Rust or SourceLanguage.Bash or SourceLanguage.Swift);

    /// <summary>
    /// Whether what a method was called on can itself be nothing. In Go it can, and <c>if c == nil</c> at the top of a
    /// method is ordinary code, not a test that can never be true.
    /// </summary>
    public static bool ReceiverCanBeNothing(SourceLanguage language) => language is SourceLanguage.Go or SourceLanguage.Kotlin;
}
