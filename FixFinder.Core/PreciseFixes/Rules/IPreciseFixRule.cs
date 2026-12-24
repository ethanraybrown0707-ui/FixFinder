using FixFinder.Core.PreciseFixes.Context;
using FixFinder.Core.PreciseFixes.Generation;

namespace FixFinder.Core.PreciseFixes.Rules;

/// <summary>What kind of mistake a rule corrects - the folders the catalogue is kept in.</summary>
public enum FixRuleCategory
{
    Syntax,
    Variables,
    Arithmetic,
    Conditions,
    Loops,
    Collections,
    Strings,
    Methods,
    Objects,
    Exceptions,
    Imports,
    Types,
    Algorithms,
    Concurrency,
    Security,
    Performance,
    Testing,
    Frontend,

    /// <summary>None of the others, by the words in the rule's id.</summary>
    Other,
}

/// <summary>What sets a rule off: the error a run or compiler gave, a shape of code, or what the analyses found.</summary>
public enum FixRuleTrigger
{
    /// <summary>An error message - the compiler's, or a run's - that pins the change down.</summary>
    Error,

    /// <summary>A shape of code that is a mistake wherever it appears.</summary>
    CodeShape,

    /// <summary>A finding of the analyses that follow every value through the code.</summary>
    Analysis,
}

/// <summary>
/// What the catalogue keeps of a rule, so that a finding is only ever given the rules that could answer it: its languages,
/// what sets it off and the findings it answers, the code it looks at, whether it needs the program's reading, and whether
/// its changes may be made together with others.
/// </summary>
/// <param name="Answers">The rule ids of the findings it answers; empty for a rule that answers what its own trigger finds.</param>
/// <param name="SyntaxKinds">The kinds of code it changes: "division", "call", "statement".</param>
/// <param name="RequiresSemanticModel">Whether it needs the program's reading - its functions, values and types - and not only the lines.</param>
/// <param name="SupportsBatchApplication">Whether its change may be made in one go with others to the same program.</param>
/// <param name="Validation">The stages its fixes have to pass before they are shown as more than suggested.</param>
public sealed record FixRuleMetadata(
    string RuleId,
    FixRuleCategory Category,
    FixRuleTrigger Trigger,
    IReadOnlySet<string> Languages,
    IReadOnlySet<string> Answers,
    IReadOnlySet<string> SyntaxKinds,
    bool RequiresSemanticModel,
    bool SupportsBatchApplication,
    string Validation);

/// <summary>
/// A rule of the fix engine's own: it is given the context of one finding it answers, says whether it applies, and if it does
/// proposes candidates - each with its assumptions said - without writing to any file.
/// </summary>
public interface IPreciseFixRule
{
    string Id { get; }

    FixRuleMetadata Metadata { get; }

    IReadOnlySet<string> SupportedLanguages => Metadata.Languages;

    bool IsApplicable(FixContext context);

    IEnumerable<RepairCandidate> Generate(FixContext context);
}
