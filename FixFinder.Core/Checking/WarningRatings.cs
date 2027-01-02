using System.Text.RegularExpressions;
using FixFinder.Core.Parsing;

namespace FixFinder.Core.Checking;

/// <summary>How serious a compiler warning is, how sure it is to be a real mistake, and which logic pattern finds the same thing.</summary>
public sealed record WarningRating(FindingKind Kind, Severity Severity, Confidence Confidence, string? SamePatternAs = null);

public static class WarningRatings
{
    /// <param name="LanguageId">The only language whose warnings the rule rates, when its words could mean something else in another's.</param>
    private sealed record Rule(Regex Message, string[] Codes, WarningRating Rating, string? LanguageId = null);

    private static Rule Words(string message, FindingKind kind, Severity severity, Confidence confidence, string? samePattern = null) =>
        new(new Regex(message, RegexOptions.IgnoreCase), [], new WarningRating(kind, severity, confidence, samePattern));

    private static Rule Codes(string[] codes, FindingKind kind, Severity severity, Confidence confidence, string? samePattern = null) =>
        new(new Regex("^"), codes, new WarningRating(kind, severity, confidence, samePattern));

    /// <summary>A Scala compiler's warning, by its words - in Scala 3's and Scala 2's, which differ.</summary>
    private static Rule ScalaWords(string message, FindingKind kind, Severity severity, Confidence confidence) =>
        new(new Regex(message, RegexOptions.IgnoreCase), [], new WarningRating(kind, severity, confidence), "scala");

    /// <summary>OCaml's warnings, by the names OCaml gives them from 4.12 on: Warning 8 [partial-match].</summary>
    private static Rule OCamlNames(string[] names, FindingKind kind, Severity severity, Confidence confidence) =>
        new(new Regex("^"), names, new WarningRating(kind, severity, confidence), "ocaml");

    /// <summary>rustc's warnings, by the names of its lints: unused_variables, unconditional_recursion.</summary>
    private static Rule RustNames(string[] names, FindingKind kind, Severity severity, Confidence confidence, string? samePattern = null) =>
        new(new Regex("^"), names, new WarningRating(kind, severity, confidence, samePattern), "rust");

    /// <summary>Ruby's warnings, by their words: "found `= literal' in conditional, should be ==".</summary>
    private static Rule RubyWords(string message, FindingKind kind, Severity severity, Confidence confidence, string? samePattern = null) =>
        new(new Regex(message, RegexOptions.IgnoreCase), [], new WarningRating(kind, severity, confidence, samePattern), "ruby");

    /// <summary>Swift's warnings, by their words: "will never be executed".</summary>
    private static Rule SwiftWords(string message, FindingKind kind, Severity severity, Confidence confidence, string? samePattern = null) =>
        new(new Regex(message, RegexOptions.IgnoreCase), [], new WarningRating(kind, severity, confidence, samePattern), "swift");

    /// <summary>Kotlin's warnings, by their words, as Kotlin 2.5 writes them: "condition is always 'true'."</summary>
    private static Rule KotlinWords(string message, FindingKind kind, Severity severity, Confidence confidence, string? samePattern = null) =>
        new(new Regex(message, RegexOptions.IgnoreCase), [], new WarningRating(kind, severity, confidence, samePattern), "kotlin");

    /// <summary>
    /// TypeScript's compiler's errors, every one: tsc refuses the program for each, though Node.js, which takes the types out
    /// unchecked, runs it - so each is an error in the code, as certain as the compiler that found it.
    /// </summary>
    private static Rule TypeScriptErrors() =>
        new(new Regex("^"), [], new WarningRating(FindingKind.Syntax, Severity.Error, Confidence.Certain), "typescript");

    private static readonly Rule[] Rules =
    [
        TypeScriptErrors(),

        // Code no run can reach, which a tool warns of and a logic check finds too, with its change: one finding at the line.
        Codes(["-Wzerotrip"], FindingKind.Logic, Severity.Error, Confidence.Certain, "logic-fortran-loop-never-runs"),
        Codes(["dead_code_on_catch_subtype"], FindingKind.Logic, Severity.Error, Confidence.Certain, "logic-dart-handler-never-reached"),
        Words(@"will be caught by earlier handler", FindingKind.Logic, Severity.Error, Confidence.Certain, "logic-cpp-handler-never-reached"),
        RubyWords(@"^statement not reached", FindingKind.Logic, Severity.Warning, Confidence.Certain, "logic-ruby-code-after-return"),
        Words(@"^function test_\w+/0 is unused", FindingKind.Logic, Severity.Error, Confidence.Certain, "logic-erlang-test-never-run"),

        // = in an if always passes and changes the variable; a value worked out and dropped changes nothing.
        RubyWords(@"found [`']= literal' in conditional", FindingKind.Logic, Severity.Warning, Confidence.Certain),
        RubyWords(@"^possibly useless use of", FindingKind.Logic, Severity.Warning, Confidence.Likely),
        RubyWords(@"^assigned but unused variable|^mismatched indentations|^ambiguous first argument", FindingKind.Style, Severity.Suggestion, Confidence.Certain),

        // A function that cannot return without calling itself overflows the stack; code after a return never runs; a
        // Result or a changed copy thrown away changes nothing; a value stored and never read was meant for something.
        RustNames(["unconditional_recursion"], FindingKind.Logic, Severity.Warning, Confidence.Certain, "analysis-recursion-never-ends"),
        RustNames(["unused_comparisons"], FindingKind.Logic, Severity.Warning, Confidence.Certain, FindingFactory.TestDecidesNothing),
        RustNames(["unreachable_code", "unreachable_patterns"], FindingKind.Logic, Severity.Warning, Confidence.Certain),
        RustNames(["unused_assignments"], FindingKind.Logic, Severity.Warning, Confidence.Likely, FindingFactory.ValueNeverRead),
        RustNames(["unused_must_use"], FindingKind.Logic, Severity.Warning, Confidence.Likely),
        RustNames(["unused_variables"], FindingKind.Style, Severity.Suggestion, Confidence.Certain, FindingFactory.ValueNeverRead),
        RustNames(
            ["unused_mut", "dead_code", "unused_imports", "unused_parens", "non_snake_case", "non_camel_case_types",
             "non_upper_case_globals", "while_true"],
            FindingKind.Style, Severity.Suggestion, Confidence.Certain),

        // A match that misses a case stops the program with Match_failure when that case comes; an unused name changes nothing.
        OCamlNames(["partial-match"], FindingKind.Logic, Severity.Warning, Confidence.Likely),
        OCamlNames(["redundant-case", "redundant-subpat"], FindingKind.Logic, Severity.Warning, Confidence.Certain),
        OCamlNames(["non-unit-statement", "ignored-partial-application", "nonreturning-statement"], FindingKind.Logic, Severity.Warning, Confidence.Likely),
        OCamlNames(
            ["unused-var", "unused-var-strict", "unused-value-declaration", "unused-open", "unused-open-bang", "unused-rec-flag", "unused-for-index"],
            FindingKind.Style, Severity.Suggestion, Confidence.Certain),
        OCamlNames(["deprecated"], FindingKind.Style, Severity.Suggestion, Confidence.Certain),

        // A match that misses a case stops the program with a MatchError when that case comes; what is deprecated still works.
        ScalaWords(@"^match may not be exhaustive", FindingKind.Logic, Severity.Warning, Confidence.Likely),
        ScalaWords(@"^Unreachable case|^unreachable code|^patterns after a variable pattern cannot match", FindingKind.Logic, Severity.Warning, Confidence.Certain),
        ScalaWords(@"will always yield (?:false|true)", FindingKind.Logic, Severity.Warning, Confidence.Certain),
        ScalaWords(@"^unused (?:import|local definition|private member)|is never used", FindingKind.Style, Severity.Suggestion, Confidence.Certain),
        ScalaWords(@"is deprecated|^Procedure syntax", FindingKind.Style, Severity.Suggestion, Confidence.Certain),

        // A test that comes out the same every time, code no run reaches and a value thrown away are mistakes; an unused name changes nothing.
        KotlinWords(@"^(?:condition|check for instance) is always", FindingKind.Logic, Severity.Warning, Confidence.Certain, FindingFactory.TestDecidesNothing),
        KotlinWords(@"^unreachable code|^duplicate branch condition|^lambda expression is never invoked|^'==' on arrays compares", FindingKind.Logic, Severity.Warning, Confidence.Certain),
        KotlinWords(@"^this cast can never succeed", FindingKind.Runtime, Severity.Error, Confidence.Certain),
        KotlinWords(@"^division by zero", FindingKind.Runtime, Severity.Error, Confidence.Certain, "analysis-division-by-zero"),
        KotlinWords(@"^unused return value|^expression is unused|^identity equality for|recursive but no tail calls|^recursive call is not a tail call", FindingKind.Logic, Severity.Warning, Confidence.Likely),
        KotlinWords(@"^assigned value is never read", FindingKind.Logic, Severity.Warning, Confidence.Likely, FindingFactory.ValueNeverRead),
        KotlinWords(@"^variable is (?:unused|never read)|^initializer is redundant", FindingKind.Style, Severity.Suggestion, Confidence.Certain, FindingFactory.ValueNeverRead),
        KotlinWords(@"^unnecessary |^cast is redundant|'else' is redundant|^elvis operator|^this extension is shadowed|is never used, consider|^unchecked cast|deprecated", FindingKind.Style, Severity.Suggestion, Confidence.Certain),

        // Swift's, by its words, as Swift 6.4 writes them.
        SwiftWords(@"^comparing non-optional value .* always returns|^'is' test is always|^checking a value with optional type .* against type .* succeeds", FindingKind.Logic, Severity.Warning, Confidence.Certain, FindingFactory.TestDecidesNothing),
        SwiftWords(@"^comparison with '\.nan'", FindingKind.Logic, Severity.Error, Confidence.Certain, "logic-swift-nan-comparison"),
        SwiftWords(@"^will never be executed|^switch condition evaluates to a constant|^(?:case|literal value) is already handled|^instance will be immediately deallocated", FindingKind.Logic, Severity.Warning, Confidence.Certain),
        SwiftWords(@"^dictionary literal .* has duplicate entries", FindingKind.Runtime, Severity.Error, Confidence.Certain, FindingFactory.SwiftKeyWrittenTwice),
        SwiftWords(@"^function call causes an infinite recursion", FindingKind.Runtime, Severity.Error, Confidence.Certain, "analysis-recursion-never-ends"),
        SwiftWords(@"^(?:forced )?cast from .* always fails", FindingKind.Runtime, Severity.Error, Confidence.Certain),
        SwiftWords(@"^result of |literal is unused|^expression of type .* is unused|debug description for an optional|^expression implicitly coerced from", FindingKind.Logic, Severity.Warning, Confidence.Likely),
        SwiftWords(@"^variable '.*' was written to, but never read", FindingKind.Logic, Severity.Warning, Confidence.Likely, FindingFactory.ValueNeverRead),
        SwiftWords(@"was never used", FindingKind.Style, Severity.Suggestion, Confidence.Certain, FindingFactory.ValueNeverRead),
        SwiftWords(@"was never mutated|^left side of nil coalescing|cast from .* always succeeds|^no calls to throwing functions|is deprecated|block is unreachable", FindingKind.Style, Severity.Suggestion, Confidence.Certain),

        Words(@"""is"" with|""is not"" with", FindingKind.Logic, Severity.Warning, Confidence.Likely, "logic-python-is-literal"),
        Words(@"assertion is always true", FindingKind.Logic, Severity.Warning, Confidence.Certain, "logic-python-assert-tuple"),
        Words(@"invalid escape sequence", FindingKind.Style, Severity.Suggestion, Confidence.Likely),
        Words(@"perhaps you missed a comma", FindingKind.Runtime, Severity.Error, Confidence.Likely),
        Words(@"in a 'finally' block", FindingKind.Logic, Severity.Warning, Confidence.Likely),

        Words(@"^\[fallthrough\]", FindingKind.Logic, Severity.Warning, Confidence.Likely, "logic-switch-fallthrough"),
        Words(@"^\[empty\]", FindingKind.Logic, Severity.Warning, Confidence.Likely, "logic-empty-if-body"),
        Words(@"^\[divzero\]", FindingKind.Runtime, Severity.Error, Confidence.Certain, "analysis-division-by-zero"),
        Words(@"^\[finally\]", FindingKind.Logic, Severity.Warning, Confidence.Likely),
        Words(@"^\[overrides\]", FindingKind.Logic, Severity.Warning, Confidence.Likely),
        Words(@"^\[(?:rawtypes|unchecked)\]", FindingKind.Style, Severity.Suggestion, Confidence.Likely),
        Words(@"^\[(?:cast|static|deprecation)\]", FindingKind.Style, Severity.Suggestion, Confidence.Certain),

        Codes(["CS0162"], FindingKind.Logic, Severity.Warning, Confidence.Certain),
        Codes(["CS0168", "CS0219", "CS8321", "CS0169", "CS0414"], FindingKind.Style, Severity.Suggestion, Confidence.Certain),
        Codes(["CS0649"], FindingKind.Logic, Severity.Warning, Confidence.Likely),
        Codes(["CS1717"], FindingKind.Logic, Severity.Warning, Confidence.Likely, "logic-self-assignment"),
        Codes(["CA2200"], FindingKind.Logic, Severity.Warning, Confidence.Certain, "logic-csharp-throw-ex"),
        Codes(["CS1718"], FindingKind.Logic, Severity.Warning, Confidence.Likely),
        Codes(["CS0665"], FindingKind.Logic, Severity.Warning, Confidence.Likely, "logic-assignment-in-condition"),
        Codes(["CS0252", "CS0253", "CS0472"], FindingKind.Logic, Severity.Warning, Confidence.Likely),
        Codes(["CS4014"], FindingKind.Logic, Severity.Warning, Confidence.Likely),
        Codes(["CS1998"], FindingKind.Style, Severity.Suggestion, Confidence.Likely),
        Codes(["CS0108", "CS0114"], FindingKind.Logic, Severity.Warning, Confidence.Possible),
        Codes(["CS0642"], FindingKind.Logic, Severity.Warning, Confidence.Likely, "logic-empty-if-body"),
        Codes(["CS0659", "CS0660", "CS0661"], FindingKind.Logic, Severity.Warning, Confidence.Likely),
        Codes(["CS8602"], FindingKind.Logic, Severity.Warning, Confidence.Possible, "analysis-null-used"),
        Codes(["CS8600", "CS8601", "CS8603", "CS8604", "CS8618", "CS8625"], FindingKind.Logic, Severity.Warning, Confidence.Possible),

        Codes(["C4700", "C4701", "C4703"], FindingKind.Logic, Severity.Warning, Confidence.Likely, "logic-uninitialised-total"),
        Codes(["C4715", "C4716"], FindingKind.Logic, Severity.Warning, Confidence.Likely),
        Codes(["C4477", "C4473", "C4474", "C4313"], FindingKind.Logic, Severity.Warning, Confidence.Likely),
        Codes(["C4172"], FindingKind.Logic, Severity.Error, Confidence.Likely),
        Codes(["C4013"], FindingKind.Syntax, Severity.Warning, Confidence.Likely),
        Codes(["C4996"], FindingKind.Style, Severity.Suggestion, Confidence.Likely),
        Codes(["C4244", "C4267", "C4305"], FindingKind.Logic, Severity.Suggestion, Confidence.Possible),
        Codes(["C4018", "C4389"], FindingKind.Logic, Severity.Warning, Confidence.Possible),
        Codes(["C4101", "C4189"], FindingKind.Style, Severity.Suggestion, Confidence.Certain),
        Codes(["C4706"], FindingKind.Logic, Severity.Warning, Confidence.Likely, "logic-assignment-in-condition"),

        Words(@"unused variable|set but not used|defined but not used|unused function", FindingKind.Style, Severity.Suggestion, Confidence.Certain),
        Words(@"suggest parentheses around assignment", FindingKind.Logic, Severity.Warning, Confidence.Likely, "logic-assignment-in-condition"),
        Words(@"is used uninitialized|may be used uninitialized", FindingKind.Logic, Severity.Warning, Confidence.Likely, "logic-uninitialised-total"),
        Words(@"control reaches end of non-void function|no return statement", FindingKind.Logic, Severity.Warning, Confidence.Likely),
        Words(@"^format '|format specifies type|too many arguments for format|too few arguments for format", FindingKind.Logic, Severity.Warning, Confidence.Likely),
        Words(@"of different signedness|between signed and unsigned", FindingKind.Logic, Severity.Warning, Confidence.Possible),
        Words(@"clause does not guard", FindingKind.Logic, Severity.Warning, Confidence.Likely),
        Words(@"suggest braces around empty body|empty body", FindingKind.Logic, Severity.Warning, Confidence.Likely, "logic-empty-if-body"),
        Words(@"this statement may fall through", FindingKind.Logic, Severity.Warning, Confidence.Likely, "logic-switch-fallthrough"),
        Words(@"comparison with string literal", FindingKind.Logic, Severity.Warning, Confidence.Likely, "logic-c-string-equals"),
        Words(@"address of local variable|reference to local variable", FindingKind.Logic, Severity.Error, Confidence.Likely),
        Words(@"division by zero", FindingKind.Runtime, Severity.Error, Confidence.Likely, "analysis-division-by-zero"),
        Words(@"array bounds|array subscript", FindingKind.Runtime, Severity.Error, Confidence.Likely),
        Words(@"implicit declaration of function", FindingKind.Syntax, Severity.Warning, Confidence.Likely),
        Words(@"catching polymorphic type", FindingKind.Logic, Severity.Suggestion, Confidence.Likely, "logic-cpp-catch-by-value"),
        Words(@"non-virtual destructor", FindingKind.Logic, Severity.Warning, Confidence.Possible, "logic-cpp-non-virtual-destructor"),
        Words(@"mismatched allocation|mismatched-new-delete", FindingKind.Logic, Severity.Error, Confidence.Likely),
        Words(@"comparison is always (?:true|false)|self-comparison|self-assignment", FindingKind.Logic, Severity.Warning, Confidence.Likely),
        Words(@"statement has no effect|value computed is not used|result unused", FindingKind.Logic, Severity.Warning, Confidence.Likely),
        Words(@"incompatible pointer type|makes (?:pointer|integer) from", FindingKind.Logic, Severity.Warning, Confidence.Likely),

        Words(@"unreachable code", FindingKind.Logic, Severity.Warning, Confidence.Certain),
        Words(@"Printf|Println call|format %", FindingKind.Logic, Severity.Warning, Confidence.Likely),
        Words(@"captured by func literal|loop variable", FindingKind.Logic, Severity.Warning, Confidence.Likely),
    ];

    public static WarningRating For(ParsedError warning)
    {
        foreach (var rule in Rules)
        {
            if (rule.LanguageId is { } language && language != warning.LanguageId) continue;

            if (rule.Codes.Length > 0)
            {
                if (rule.Codes.Contains(warning.ErrorCode ?? "", StringComparer.OrdinalIgnoreCase)) return rule.Rating;
                continue;
            }

            if (rule.Message.IsMatch(warning.Message ?? "") || warning.InGnuWords is { } words && rule.Message.IsMatch(words)) return rule.Rating;
        }

        return new WarningRating(FindingKind.Logic, Severity.Warning, Confidence.Possible);
    }
}
