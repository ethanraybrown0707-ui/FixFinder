using FixFinder.Core.LocalFixes;
using FixFinder.Core.Logic;
using FixFinder.Core.PreciseFixes.Intake;
using FixFinder.Core.PreciseFixes.Rules.Arithmetic;
using FixFinder.Core.PreciseFixes.Rules.Concurrency;
using FixFinder.Core.PreciseFixes.Rules.Loops;
using FixFinder.Core.PreciseFixes.Rules.Objects;
using FixFinder.Core.PreciseFixes.Rules.Variables;

namespace FixFinder.Core.PreciseFixes.Rules;

/// <summary>One entry of the catalogue: a rule's metadata, and which of Axiom's sets of rules it belongs to.</summary>
/// <param name="Kind"><see cref="FixRuleRegistry.ErrorRule"/>, <see cref="FixRuleRegistry.LogicCheck"/> or <see cref="FixRuleRegistry.FixEngineRule"/>.</param>
public sealed record CatalogueEntry(FixRuleMetadata Metadata, string Kind);

/// <summary>
/// Every rule Axiom can work a change out with, in one catalogue - the rules that read an error, the logic checks that
/// recognise a shape of code, and the fix engine's own rules - indexed by language and by the findings each answers, so a
/// finding is only ever given the rules that could answer it, never every rule there is.
/// </summary>
/// <remarks>
/// The error rules and logic checks keep their own way of being chosen - by the language selected, and by the file's
/// extension - which this catalogue only describes; the fix engine's own rules are chosen through <see cref="RulesFor"/>.
/// A check of a page, a stylesheet or an app's components is Frontend, by the family <see cref="Web.FrontendChecks"/> has it in;
/// any other rule's category is read from the words in its id, as it has no other: "python-forgotten-import" is about imports.
/// </remarks>
public static class FixRuleRegistry
{
    /// <summary>The kind of a rule that reads an error.</summary>
    public const string ErrorRule = "error rule";

    /// <summary>The kind of a check that recognises a mistake in the code.</summary>
    public const string LogicCheck = "logic check";

    /// <summary>The kind of the fix engine's own rules.</summary>
    public const string FixEngineRule = "fix-engine rule";

    /// <summary>The fix engine's own rules, each answering findings of the analyses that come with no change of their own.</summary>
    public static IReadOnlyList<IPreciseFixRule> PreciseRules { get; } =
    [
        new DivisionGuardRule(),
        new LoopBoundRule(),
        new TotalAddedRule(),
        new ThreadStartRule(),
        new WaitInLoopRule(),
        new NullGuardRule(),
    ];

    private static readonly Lazy<IReadOnlyDictionary<(string Language, string Answers), IReadOnlyList<IPreciseFixRule>>> Index = new(() =>
        PreciseRules
            .SelectMany(rule => rule.Metadata.Languages.SelectMany(language => rule.Metadata.Answers.Select(answers => (Key: (language, answers), Rule: rule))))
            .GroupBy(entry => entry.Key)
            .ToDictionary(group => group.Key, group => (IReadOnlyList<IPreciseFixRule>)[.. group.Select(entry => entry.Rule)]));

    /// <summary>The fix engine's rules for a request: those for its language that answer its finding's rule - looked up, not tried in turn.</summary>
    public static IReadOnlyList<IPreciseFixRule> RulesFor(FixRequest request) =>
        Index.Value.TryGetValue((request.Language, request.RuleId), out var rules) ? rules : [];

    /// <summary>Every rule in the catalogue, the error rules first, then the logic checks, then the fix engine's own.</summary>
    public static IReadOnlyList<CatalogueEntry> Catalogue => CatalogueMade.Value;

    private static readonly Lazy<IReadOnlyList<CatalogueEntry>> CatalogueMade = new(() =>
    [
        .. LocalFixEngine.Rules
            .Where(rule => rule is not LogicPatternRule)
            .Select(rule => new CatalogueEntry(Described(rule.Id, FixRuleTrigger.Error, LanguagesOfErrorRule(rule.Id)), ErrorRule)),
        .. LogicPatterns.All
            .Select(pattern => new CatalogueEntry(Described(pattern.Id, FixRuleTrigger.CodeShape, LanguagesOf(pattern.Extensions)), LogicCheck)),
        .. PreciseRules.Select(rule => new CatalogueEntry(rule.Metadata, FixEngineRule)),
    ]);

    /// <summary>How many rules of the catalogue read each language, the most first.</summary>
    public static IReadOnlyList<(string Language, int Rules)> CountByLanguage() =>
    [
        .. Catalogue
            .SelectMany(entry => entry.Metadata.Languages)
            .GroupBy(language => language, StringComparer.Ordinal)
            .Select(group => (group.Key, group.Count()))
            .OrderByDescending(entry => entry.Item2)
            .ThenBy(entry => entry.Key, StringComparer.Ordinal),
    ];

    /// <summary>How many rules of the catalogue are in each category, the most first.</summary>
    public static IReadOnlyList<(FixRuleCategory Category, int Rules)> CountByCategory() =>
    [
        .. Catalogue
            .GroupBy(entry => entry.Metadata.Category)
            .Select(group => (group.Key, group.Count()))
            .OrderByDescending(entry => entry.Item2)
            .ThenBy(entry => entry.Key.ToString(), StringComparer.Ordinal),
    ];

    /// <summary>The metadata of an error rule or logic check, which say only their id, how they are set off and their languages.</summary>
    private static FixRuleMetadata Described(string id, FixRuleTrigger trigger, IReadOnlySet<string> languages) =>
        new(id, CategoryOf(id), trigger, languages, new HashSet<string>(), new HashSet<string>(), RequiresSemanticModel: false,
            SupportsBatchApplication: false, "a copy with the change must build, where it can be built");

    /// <summary>The languages an error rule reads, by the prefix of its id - python-, java-, c- - as the language selector reads them.</summary>
    private static IReadOnlySet<string> LanguagesOfErrorRule(string id) =>
        CodeLanguage.All.Where(language => language.RulePrefixes.Any(prefix => id.StartsWith(prefix, StringComparison.Ordinal)))
            .Select(language => language.Name).ToHashSet(StringComparer.Ordinal);

    /// <summary>
    /// The languages of the files a logic check reads, by their extensions: a header, a test or a fixed-form file Axiom does
    /// not choose a language by is named for the language it belongs to, and any other is "other files".
    /// </summary>
    private static IReadOnlySet<string> LanguagesOf(IReadOnlySet<string> extensions) =>
        extensions.Select(extension => CodeLanguage.Of("file" + extension)?.Name ?? LanguageOfOtherFile(extension))
            .ToHashSet(StringComparer.Ordinal);

    /// <summary>The language a file Axiom does not choose a language by belongs to, by its extension.</summary>
    private static string LanguageOfOtherFile(string extension) => extension.ToLowerInvariant() switch
    {
        ".h" => CodeLanguage.C.Name,
        ".hh" or ".hpp" or ".hxx" or ".h++" => CodeLanguage.Cpp.Name,
        ".f" or ".for" or ".f77" => CodeLanguage.Fortran.Name,
        ".fs" or ".fsi" => CodeLanguage.FSharp.Name,
        ".hrl" => CodeLanguage.Erlang.Name,
        ".t" => CodeLanguage.Perl.Name,
        _ => "other files",
    };

    /// <summary>
    /// A rule's category: Frontend for a check of a page, a stylesheet or an app's components, by the family
    /// <see cref="Web.FrontendChecks"/> has it in; otherwise read from the words in its id, the first that fits in this order -
    /// words about tests, threads, security, speed, imports, syntax, loops, arithmetic, text, collections, objects, methods,
    /// conditions, exceptions, names, types and algorithms; anything else is other.
    /// </summary>
    public static FixRuleCategory CategoryOf(string id)
    {
        if (Web.FrontendChecks.IsFrontend(id)) return FixRuleCategory.Frontend;

        foreach (var (category, words) in CategoryWords)
        {
            if (words.Any(word => id.Contains(word, StringComparison.Ordinal))) return category;
        }

        return FixRuleCategory.Other;
    }

    private static readonly (FixRuleCategory Category, string[] Words)[] CategoryWords =
    [
        (FixRuleCategory.Testing, ["test", "assert", "junit", "pytest", "doctest"]),
        (FixRuleCategory.Concurrency, ["thread", "race", "lock", "async", "await", "goroutine", "mutex", "concurren"]),
        (FixRuleCategory.Security, ["sql", "inject", "password", "secret", "pickle", "shell", "eval"]),
        (FixRuleCategory.Performance, ["perf", "slow", "quadratic", "repeated"]),
        (FixRuleCategory.Imports, ["import", "include", "require", "module", "package", "using"]),
        (FixRuleCategory.Syntax, ["syntax", "semicolon", "colon", "brace", "bracket", "paren", "indent", "quote", "unterminated", "keyword", "token", "eof", "missing-end"]),
        (FixRuleCategory.Loops, ["loop", "range", "iterat", "off-by-one", "while", "-for-"]),
        (FixRuleCategory.Arithmetic, ["divis", "divide", "integer", "overflow", "float", "round", "modulo", "power", "caret", "octal", "nan", "percent", "number"]),
        (FixRuleCategory.Strings, ["string", "text", "format", "concat", "char", "printf", "-str"]),
        (FixRuleCategory.Collections, ["list", "array", "index", "dict", "map", "set-", "collection", "empty", "append", "slice", "key", "tuple", "vector"]),
        (FixRuleCategory.Objects, ["null", "none", "nil", "undefined", "self", "this", "object", "class", "constructor", "instance", "field", "attribute", "property"]),
        (FixRuleCategory.Methods, ["method", "function", "call", "argument", "parameter", "return", "result", "signature", "recurs", "override"]),
        (FixRuleCategory.Conditions, ["condition", "compar", "equal", "branch", "if-", "else", "switch", "case", "bool", "always", "never"]),
        (FixRuleCategory.Exceptions, ["exception", "catch", "try", "raise", "throw", "panic", "unwrap"]),
        (FixRuleCategory.Variables, ["name", "variable", "misspel", "typo", "declare", "assign", "shadow", "scope", "unused", "uninitiali"]),
        (FixRuleCategory.Types, ["type", "cast", "convert", "generic", "hint"]),
        (FixRuleCategory.Algorithms, ["algorithm", "search", "sort", "gcd", "fibonacci", "dijkstra"]),
    ];
}
