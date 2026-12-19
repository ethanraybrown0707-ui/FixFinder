using System.Text.RegularExpressions;
using FixFinder.Core.Checking;
using FixFinder.Core.LocalFixes;
using FixFinder.Core.LocalFixes.Rules;

namespace FixFinder.Core.Analysis.Dynamic;

/// <summary>
/// The root cause of a Scala program stopping on null: the variable the JVM's message names, the line that gave it null,
/// and - when one of the program's own methods gave it - which line gave back null and why the others never ran.
/// </summary>
/// <remarks>
/// Scala runs on the JVM, whose message names what was null - Cannot invoke "String.toUpperCase()" because "mark" is null -
/// as it does for Java; what it does not say is where that null came from. <see cref="BraceMissingValue"/> runs a copy of
/// the program that prints where it could have come from. Only a method whose body is in braces opened on its own line,
/// def find(...): String = {, is followed; one written by indentation alone, as Scala 3 allows, is not read as a method.
/// </remarks>
public static partial class ScalaNullOrigin
{
    /// <summary>
    /// A local var that a function written inside its method changes - the body of a for, a foreach - which Scala keeps in a
    /// scala.runtime.ObjectRef, so the JVM names it by that box's field: because "best.elem" is null.
    /// </summary>
    [GeneratedRegex(@"because ""(?<name>[A-Za-z_]\w*)\.elem"" is null$")]
    private static partial Regex BoxedVariable();

    private static readonly ScalaDialect Scala = new();

    /// <summary>How this language is written, for a copy of a program in it that prints what each condition around a line read.</summary>
    internal static BraceDialect Dialect => Scala;

    /// <summary>
    /// Runs a copy of the program with the places the null could have come from marked, and says where it came from - or
    /// null when the copy does not stop the same way, or does not show it.
    /// </summary>
    /// <param name="program">The file the program is run from.</param>
    /// <param name="file">The file it stopped in.</param>
    /// <param name="message">The JVM's message: Cannot invoke "String.toUpperCase()" because "mark" is null.</param>
    /// <param name="calledFrom">The line of the same file the method it stopped in was called from, when the trace says so.</param>
    public static Task<BraceTraced?> TraceAsync(string program, string file, string? typed, string message, int crashLine, int? calledFrom,
        CancellationToken cancellationToken)
    {
        if (SourceFile.Read(file) is not { } source || WhatWasNull(message) is not var (name, method)) return Task.FromResult<BraceTraced?>(null);

        return BraceMissingValue.TraceAsync(Scala, program, source, typed, crashLine, calledFrom, JavaNullOrigin.DoingIn(message), "null", name, method,
            error => error.ShortExceptionType == "NullPointerException" && error.Message == message, cancellationToken);
    }

    /// <summary>What the JVM's message says was null: a variable - one kept in a box, best.elem, by its own name - or what a method gave back.</summary>
    internal static (string? Name, string? Method)? WhatWasNull(string message) =>
        BoxedVariable().Match(message) is { Success: true } boxed ? (boxed.Groups["name"].Value, null) : JavaNullOrigin.WhatWasNull(message);

    /// <summary>The change that makes the line it stopped on run only when the variable is not null - or null for a line no such change suits.</summary>
    public static LocalFix? GuardFor(RootCause cause, SourceFile source, string doing) =>
        BraceMissingValue.GuardFor(Scala, "scala-null-guard", cause, source, doing);

    /// <summary>How Scala writes what following a null needs: its methods, what sets a variable, and a line printed to standard error.</summary>
    private sealed partial class ScalaDialect : BraceDialect
    {
        /// <summary>
        /// def name(...) = { or def name(...): Result = {, with what may come before def and a method's type parameters - the
        /// body's { on the header's line. A method with more than one list of parameters is not read.
        /// </summary>
        [GeneratedRegex(@"^\s*(?:(?:override|private|protected|final|implicit|inline|transparent)(?:\[\w+\])?\s+)*def\s+(?<name>[A-Za-z_]\w*)\s*(?:\[[^\]]*\]\s*)?\((?<parameters>[^)]*)\)\s*(?::\s*(?<result>[^={]+?)\s*)?(?<equals>=)?\s*\{\s*$")]
        private static partial Regex MethodHeader();

        /// <summary>A function's =&gt;, before the { of its body: xs.foreach(x =&gt; {.</summary>
        [GeneratedRegex(@"=>\s*$")]
        private static partial Regex FunctionBodyOpening();

        /// <summary>A return and the like, a block's first line, and a declaration, whose name the lines after it use.</summary>
        [GeneratedRegex(@"^\s*(?:return|throw|if|else|for|while|do|match|case|try|catch|finally|yield|val|var|lazy|def|class|object|trait|import|package)\b|^\s*\}")]
        private static partial Regex NotToSkip();

        /// <summary>
        /// val x = ..., var x: T = ..., x = ... and x += ...: a line that sets a name and ends there, after a name, a number,
        /// text or a closing bracket - not one whose value goes on to the next line after an operator.
        /// </summary>
        [GeneratedRegex(@"^(?!\s*(?:if|else|for|while|do|return|case|match|try|catch|throw|yield|def|class|object|trait|import|package)\b)\s*(?:(?:val|var)\s+(?<name>[A-Za-z_]\w*)(?:\s*:\s*(?<type>[^=]+?))?\s*=|(?<name>[A-Za-z_]\w*)\s*[-+*/%]?=)(?![=>])\s*.*[\w)\]}""']\s*;?\s*$")]
        private static partial Regex SetsAny();

        /// <summary>Where Scala ends a statement at the end of a line: after a name, a number, text, a closing bracket or a block's opening.</summary>
        [GeneratedRegex(@"[\w)\]}""'`{]$")]
        private static partial Regex StatementEnd();

        public override string ErrorName => "NullPointerException";

        public override Regex SetsAnyName => SetsAny();

        public override IReadOnlyList<string> MissingWords { get; } = ["null"];

        public override string SomethingThere => "a value";

        /// <summary>A method that reaches its end gives back its last line's value, read by <see cref="GivesBackItsLastLine"/>, not null.</summary>
        public override string? ReachingTheEndGives => null;

        public override bool StatementsEndInSemicolons => false;

        public override Regex NotAStatementToSkip => NotToSkip();

        public override Syntax Syntax => Syntax.Scala;

        public override bool EndsAStatement(string code) => StatementEnd().IsMatch(code);

        public override bool OpensAFunctionBody(string before) => FunctionBodyOpening().IsMatch(before);

        /// <summary>A method with = before its body, whose result is not Unit: def find(...): String = { gives back its last line.</summary>
        public override bool GivesBackItsLastLine(string maskedHeader) =>
            MethodHeader().Match(maskedHeader) is { Success: true } header && header.Groups["equals"].Success && header.Groups["result"].Value.Trim() != "Unit";

        public override IEnumerable<BraceFunction> Functions(IReadOnlyList<string> masked)
        {
            for (var index = 0; index < masked.Count; index++)
            {
                if (MethodHeader().Match(masked[index]) is not { Success: true } header) continue;
                if (Brackets.BlockEnd(masked, index) is not { } end) continue;
                yield return new BraceFunction(header.Groups["name"].Value, index + 1, end + 1, Parameters(header.Groups["parameters"].Value));
            }
        }

        /// <summary>val x = ..., var x: T = ... and x = ... - with what it gives as "right".</summary>
        public override Regex Sets(string name) =>
            new($@"^\s*(?:(?:val|var)\s+{Regex.Escape(name)}(?:\s*:\s*[^=]+?)?|{Regex.Escape(name)})\s*=(?![=>])\s*(?<right>.*[\w)\]}}""'])\s*;?\s*$");

        /// <summary>Ended with a semicolon, as the if or return it is put before on the same line needs.</summary>
        public override string Print(string expression) => $"System.err.println({expression});";

        /// <summary>Asked of the value as Any, as Scala will not compare a number with null.</summary>
        public override string MissingOrValue(string name) => $"(if (({name}: Any) == null) \"null\" else \"value\")";

        /// <summary>
        /// The value as the program would print it - List(40, 55), Map(Ada -&gt; a) - but text in quotes, an array's items rather
        /// than where it is, and null as null: told while the copy runs, as a value's type is often not written.
        /// </summary>
        public override string Shown(string type, string name) =>
            $"(({name}: Any) match {{ case null => \"null\"; case fixFinderText: String => \"\\\"\" + fixFinderText + \"\\\"\"; " +
            $"case fixFinderItems: Array[_] => fixFinderItems.mkString(\"Array(\", \", \", \")\"); case fixFinderValue => String.valueOf(fixFinderValue) }})";

        /// <summary>Scala's own maps give back an Option from get, never null, so no library call is said to give it.</summary>
        public override Documented? Library(string right, BraceCode code) => null;

        /// <summary>Each parameter's name and type: name: Type, name: Type = default, or one after implicit or using.</summary>
        private static List<(string Type, string Name)> Parameters(string parameters)
        {
            var split = new List<(string, string)>();
            var depth = 0;
            var start = 0;

            for (var index = 0; index <= parameters.Length; index++)
            {
                if (index < parameters.Length && parameters[index] is '[' or '(') depth++;
                else if (index < parameters.Length && parameters[index] is ']' or ')') depth--;
                else if (index == parameters.Length || parameters[index] == ',' && depth == 0)
                {
                    if (Regex.Match(parameters[start..index].Trim(), @"^(?:(?:implicit|using|val|var)\s+)?(?<name>[A-Za-z_]\w*)\s*:\s*(?<type>[^=]+?)\s*(?:=.*)?$") is { Success: true } parameter)
                        split.Add((parameter.Groups["type"].Value, parameter.Groups["name"].Value));
                    start = index + 1;
                }
            }

            return split;
        }
    }
}
