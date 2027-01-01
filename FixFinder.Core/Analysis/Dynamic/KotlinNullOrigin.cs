using System.Text.RegularExpressions;
using FixFinder.Core.Checking;
using FixFinder.Core.LocalFixes;
using FixFinder.Core.LocalFixes.Rules;

namespace FixFinder.Core.Analysis.Dynamic;

/// <summary>
/// The root cause of a Kotlin program stopping on a null at a !!: the variable the !! was put after, the line that gave it null,
/// and - when one of the program's own functions gave it - which line gave back null and why the others never ran.
/// </summary>
/// <remarks>
/// A NullPointerException from !! has no message in Kotlin 2.5, so what was null is read from the line: the one name, or the one call
/// of a function, with !! after it. <see cref="BraceMissingValue"/> runs a copy of the program that prints where the null could have come
/// from. Only a function whose body is in braces is followed; one written as fun find(...) = ... is not.
/// </remarks>
public static partial class KotlinNullOrigin
{
    /// <summary>A name or a call with !! after it: <c>grade!!</c>, <c>find(names, "Bob")!!</c>.</summary>
    [GeneratedRegex(@"(?:(?<![\w.])(?<name>[A-Za-z_]\w*)|(?<![\w.])(?<method>[A-Za-z_]\w*)\s*\([^()]*\))\s*!!")]
    private static partial Regex SaidToBeThere();

    private static readonly KotlinDialect Kotlin = new();

    /// <summary>How this language is written, for a copy of a program in it that prints what each condition around a line read.</summary>
    internal static BraceDialect Dialect => Kotlin;

    /// <summary>What the line that stopped did with the null, with {0} where its name goes.</summary>
    public const string Doing = "uses {0} with !!";

    /// <summary>
    /// Runs a copy of the program with the places the null could have come from marked, and says where it came from - or null when the
    /// line has no one !! whose value can be named, the copy does not stop the same way, or it does not show it.
    /// </summary>
    /// <param name="program">The file the program is run from.</param>
    /// <param name="file">The file it stopped in.</param>
    /// <param name="calledFrom">The line of the same file the function it stopped in was called from, when the trace says so.</param>
    public static Task<BraceTraced?> TraceAsync(string program, string file, string? typed, int crashLine, int? calledFrom, CancellationToken cancellationToken)
    {
        if (SourceFile.Read(file) is not { } source || WhatWasNull(source, crashLine) is not var (name, method)) return Task.FromResult<BraceTraced?>(null);

        return BraceMissingValue.TraceAsync(Kotlin, program, source, typed, crashLine, calledFrom, Doing, "null", name, method,
            error => error.ShortExceptionType == "NullPointerException", cancellationToken);
    }

    /// <summary>What the line's one !! was put after: a variable, or what a function gave back. Null for a line with none, or with more than one.</summary>
    internal static (string? Name, string? Method)? WhatWasNull(SourceFile source, int line)
    {
        if (source.Line(line) is null) return null;

        var code = CodeText.MaskAll(source.Lines, Syntax.Kotlin)[line - 1];
        if (Regex.Count(code, "!!") != 1 || SaidToBeThere().Match(code) is not { Success: true } sure) return null;
        return sure.Groups["name"].Success ? (sure.Groups["name"].Value, null) : (null, sure.Groups["method"].Value);
    }

    /// <summary>The change that makes the line it stopped on run only when the variable is not null - or null for a line no such change suits.</summary>
    public static LocalFix? GuardFor(RootCause cause, SourceFile source, string doing) =>
        BraceMissingValue.GuardFor(Kotlin, "kotlin-null-guard", cause, source, doing);

    /// <summary>How Kotlin writes what following a null needs: its functions, what sets a variable, and a line printed to standard error.</summary>
    private sealed partial class KotlinDialect : BraceDialect
    {
        /// <summary>fun name(...): Result {, with what may come before fun, a function's type parameters and the type it is added to.</summary>
        [GeneratedRegex(@"^\s*(?:(?:public|private|protected|internal|override|open|final|inline|tailrec|operator|infix|suspend)\s+)*fun\s+(?:<[^>]*>\s*)?(?:[\w<>?]+\.)?(?<name>[A-Za-z_]\w*)\s*\((?<parameters>[^)]*)\)\s*(?::\s*[^={]+?\s*)?\{")]
        private static partial Regex FunctionHeader();

        /// <summary>A function with no name, before the { of its body: fun(mark: Int): Int {.</summary>
        [GeneratedRegex(@"\bfun\s*\([^)]*\)[^{]*$")]
        private static partial Regex FunctionBodyOpening();

        /// <summary>A return and the like, a block's first line, and a declaration, whose name the lines after it use.</summary>
        [GeneratedRegex(@"^\s*(?:return|throw|break|continue|if|else|for|while|do|when|try|catch|finally|val|var|lateinit|const|fun|class|object|interface|enum|data|import|package)\b|^\s*\}")]
        private static partial Regex NotToSkip();

        /// <summary>
        /// val x = ..., var x: T = ..., x = ... and x += ...: a line that sets a name and ends there, after a name, a number, text, !! or a
        /// closing bracket - not one whose value goes on to the next line after an operator.
        /// </summary>
        [GeneratedRegex(@"^(?!\s*(?:if|else|for|while|do|return|when|try|catch|throw|fun|class|object|interface|import|package)\b)\s*(?:(?:val|var)\s+(?<name>[A-Za-z_]\w*)(?:\s*:\s*(?<type>[^=]+?))?\s*=|(?<name>[A-Za-z_]\w*)\s*[-+*/%]?=)(?![=>]).*(?:[\w)\]}""']|!!)\s*;?\s*$")]
        private static partial Regex SetsAny();

        /// <summary>Where Kotlin ends a statement at the end of a line: after a name, a number, text, !!, a closing bracket or a block's opening.</summary>
        [GeneratedRegex(@"(?:[\w)\]}""'`{]|!!)$")]
        private static partial Regex StatementEnd();

        /// <summary>An item asked of something by its key, with nothing after it: grades[name], grades.get(name).</summary>
        [GeneratedRegex(@"^(?<map>[A-Za-z_]\w*)(?:\[[^\[\]]*\]|\.get\([^()]*\))$")]
        private static partial Regex ItemByKey();

        /// <summary>The end of a value that is null when there is nothing to give: names.find { ... }, readLine(), "12".toIntOrNull().</summary>
        [GeneratedRegex(@"(?:^|\.)(?<asked>find|firstOrNull|lastOrNull|singleOrNull|maxOrNull|minOrNull|getOrNull|toIntOrNull|toDoubleOrNull|toLongOrNull|readLine|readlnOrNull)\s*(?:\([^()]*\))?\s*(?:\{[^{}]*\})?$")]
        private static partial Regex NullWhenNone();

        public override string ErrorName => "NullPointerException";

        public override Regex SetsAnyName => SetsAny();

        public override IReadOnlyList<string> MissingWords { get; } = ["null"];

        public override string SomethingThere => "a value";

        public override string? ReachingTheEndGives => null;

        public override bool StatementsEndInSemicolons => false;

        public override Regex NotAStatementToSkip => NotToSkip();

        public override Syntax Syntax => Syntax.Kotlin;

        public override bool EndsAStatement(string code) => StatementEnd().IsMatch(code);

        public override bool OpensAFunctionBody(string before) => FunctionBodyOpening().IsMatch(before);

        public override IEnumerable<BraceFunction> Functions(IReadOnlyList<string> masked)
        {
            for (var index = 0; index < masked.Count; index++)
            {
                if (FunctionHeader().Match(masked[index]) is not { Success: true } header) continue;
                if (Brackets.BlockEnd(masked, index) is not { } end) continue;
                yield return new BraceFunction(header.Groups["name"].Value, index + 1, end + 1, Parameters(header.Groups["parameters"].Value));
            }
        }

        /// <summary>val x = ..., var x: T = ... and x = ... - with what it gives as "right".</summary>
        public override Regex Sets(string name) =>
            new($@"^\s*(?:(?:val|var)\s+{Regex.Escape(name)}(?:\s*:\s*[^=]+?)?|{Regex.Escape(name)})\s*=(?![=>])\s*(?<right>.*(?:[\w)\]}}""']|!!))\s*;?\s*$");

        /// <summary>Ended with a semicolon, as the if it is put before on the same line needs.</summary>
        public override string Print(string expression) => $"{Says}({expression});";

        /// <summary>
        /// A return with a print before it that is still one statement: the print gives null, so what follows its ?: always runs. Braces would
        /// not do, as in Kotlin they make a function that nothing calls.
        /// </summary>
        public override string WrappedReturn(string print, string returned) => $"{print.TrimEnd(';')} ?: {returned}";

        public override string MissingOrValue(string name) => $"(if (({name} as Any?) == null) \"null\" else \"value\")";

        public override string Shown(string type, string name) => $"{Shows}({name})";

        /// <summary>The names of the two functions the copy has after its last line, which no program is likely to have given one of its own.</summary>
        private const string Says = "saidByTheCopy", Shows = "shownByTheCopy";

        /// <summary>
        /// What the copy's prints call. A value is written as the program would print it - [40, 55], {Ada=70} - but text in quotes, and an
        /// array's items rather than where it is.
        /// </summary>
        public override string AfterTheLastLine =>
            $"private fun {Says}(what: String): Nothing? {{ System.err.println(what); return null }}; " +
            $"private fun {Shows}(value: Any?): String = when (value) {{ null -> \"null\"; is String -> \"\\\"\" + value + \"\\\"\"; " +
            "is IntArray -> value.contentToString(); is LongArray -> value.contentToString(); is DoubleArray -> value.contentToString(); " +
            "is BooleanArray -> value.contentToString(); is CharArray -> value.contentToString(); is Array<*> -> value.contentDeepToString(); " +
            "else -> value.toString() }";

        /// <summary>A Map asked for a key, a find with no item that fits, a text that is no number: each gives null, as Kotlin's documentation says.</summary>
        public override Documented? Library(string right, BraceCode code)
        {
            if (ItemByKey().Match(right) is { Success: true } item && IsAMap(item.Groups["map"].Value, code.Masked))
            {
                return new Documented($"{BraceMissingValue.Code(item.Groups["map"].Value)} is a Map, and a Map gives null for a key it does not have.",
                    "Give a value of your own for a key that is not there with ?:, or ask with getOrDefault - or {check}.");
            }

            if (NullWhenNone().Match(right) is not { Success: true } none) return null;

            var asked = none.Groups["asked"].Value;
            var when = asked switch
            {
                "toIntOrNull" or "toDoubleOrNull" or "toLongOrNull" => "the text is not a number",
                "readLine" or "readlnOrNull" => "there is no more input to read",
                "find" => "no item fits",
                "getOrNull" => "the list has no such position",
                _ => "there is no such item",
            };
            return new Documented($"{BraceMissingValue.Code(asked)} gives back null when {when}.", "Give a value of your own for that with ?: - or {check}.");
        }

        private static bool IsAMap(string name, IReadOnlyList<string> masked) =>
            masked.Any(line => Regex.IsMatch(line, $@"(?<![\w.]){Regex.Escape(name)}\s*(?::\s*(?:Mutable|Hash|LinkedHash|Tree)?Map<|=\s*(?:mapOf|mutableMapOf|hashMapOf|linkedMapOf|HashMap|LinkedHashMap|TreeMap)\b)"));

        /// <summary>Each parameter's name and type: name: Type, or name: Type = default.</summary>
        private static List<(string Type, string Name)> Parameters(string parameters)
        {
            var split = new List<(string, string)>();
            var depth = 0;
            var start = 0;

            for (var index = 0; index <= parameters.Length; index++)
            {
                if (index < parameters.Length && parameters[index] is '<' or '(') depth++;
                else if (index < parameters.Length && parameters[index] is '>' or ')') depth--;
                else if (index == parameters.Length || parameters[index] == ',' && depth == 0)
                {
                    if (Regex.Match(parameters[start..index].Trim(), @"^(?:(?:vararg|noinline|crossinline)\s+)*(?<name>[A-Za-z_]\w*)\s*:\s*(?<type>[^=]+?)\s*(?:=.*)?$") is { Success: true } parameter)
                        split.Add((parameter.Groups["type"].Value, parameter.Groups["name"].Value));
                    start = index + 1;
                }
            }

            return split;
        }
    }
}
