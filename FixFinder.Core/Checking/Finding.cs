using FixFinder.Core.LocalFixes;
using FixFinder.Core.Parsing;

namespace FixFinder.Core.Checking;

public enum Severity
{
    Error,
    Warning,
    Suggestion,
}

public enum Confidence
{
    Certain,
    Likely,
    Possible,
}

public enum FindingKind
{
    Syntax,
    Runtime,
    Logic,
    Style,

    /// <summary>Work the program does more times than it needs to. Never an error: a slow program that is right is right.</summary>
    Performance,
}

public sealed record Finding
{
    public required FindingKind Kind { get; init; }
    public required Severity Severity { get; init; }
    public required Confidence Confidence { get; init; }

    public required string File { get; init; }
    public int? Line { get; init; }

    /// <summary>
    /// Where in a Jupyter notebook the finding is, when the code checked was a notebook's: its cell and the line in the
    /// cell. <see cref="File"/> and <see cref="Line"/> are then the script the notebook's code was checked as.
    /// </summary>
    public Execution.NotebookPlace? InNotebook { get; init; }

    public required string Title { get; init; }

    /// <summary>What is wrong, explained for someone new to programming - what the report shows under "What is wrong".</summary>
    public required string Explanation { get; init; }

    /// <summary>
    /// What the check that found this said of this program, in its own words, before the explanation of this kind of
    /// mistake was put after it - `count` can be 0 here. Null where the finding came from an error, whose message says it.
    /// </summary>
    public string? Found { get; init; }

    public required string WhyItMatters { get; init; }
    public required string SuggestedFix { get; init; }
    public required string CorrectedExample { get; init; }

    public bool ExampleIsFromYourCode { get; init; }

    public string? FixCheckedBy { get; init; }

    /// <summary>
    /// How far the fix was actually taken - compiled, run, matched against what the program should print - and what
    /// each of those showed. A fix nobody tested carries no claim rather than an empty one.
    /// </summary>
    public Verification Verified { get; init; } = Verification.NotTested;

    public string RuleId { get; init; } = "";

    /// <summary>
    /// What this finding is, as one string: where it is and what was found there. Two reports of the same mistake in
    /// the same place are the same finding, which is what lets one be named as the cause of another.
    /// </summary>
    public string Id => InNotebook is { } place
        ? $"{Path.GetFileName(place.Notebook)}:cell {place.Cell}:{place.Line}:{RuleId}:{Title}"
        : $"{Path.GetFileName(File)}:{Line?.ToString() ?? "?"}:{RuleId}:{Title}";

    /// <summary>
    /// The finding this one follows from, where there is real evidence that fixing that one removes this one. Null
    /// whenever the evidence is not that specific, because a wrong grouping hides a real problem inside another.
    /// </summary>
    public Relation? CausedBy { get; init; }

    public ParsedError? Error { get; init; }

    /// <summary>
    /// Whether the program printed the error and carried on, rather than stopping on it: a PHP or Perl warning, an error
    /// Bash or PowerShell printed as the script went on, or an exception printed by a run that went on to end with success.
    /// </summary>
    public bool CarriedOn { get; init; }

    /// <summary>What the program's own run was given, for a finding that run made - so how to make it happen can be said.</summary>
    public RunGiven? RanWith { get; init; }

    public LocalFix? Fix { get; init; }

    /// <summary>
    /// Where the fix came from - one of FixFinder's own rules, or the page it was taken from - so the reader can
    /// check it rather than take it on trust. Null where a fix arrived with no source to name.
    /// </summary>
    public FixOrigin? CameFrom { get; init; }

    /// <summary>
    /// Where to read more about what this is, on the documentation for the language it is written in. A search
    /// rather than a page, and nothing at all for a language whose documentation search has not been checked.
    /// </summary>
    public FurtherReading? FurtherReading => Documentation.For(this);

    /// <summary>The CWE entry this is an instance of - MITRE's independent description of the weakness - or null when none fits exactly.</summary>
    public Weakness? Weakness => Weaknesses.For(RuleId, File);

    public string? Family { get; init; }

    /// <summary>The technique that found it, when it was one of the analyses rather than a compiler, a run or a pattern.</summary>
    public string? FoundBy { get; init; }

    /// <summary>Inputs that make the line fail, found by following the program path by path.</summary>
    public string? Witness { get; init; }

    /// <summary>The lines that decide the value that goes wrong, in order.</summary>
    public IReadOnlyList<int>? Slice { get; init; }

    /// <summary>
    /// For an update two threads can lose: an order the threads' steps can run in that loses one, step by step, from trying
    /// every order. Null for any other finding.
    /// </summary>
    public IReadOnlyList<string>? Schedule { get; init; }

    /// <summary>What running the code with the inputs that break it showed.</summary>
    public string? Confirmation { get; init; }

    /// <summary>
    /// What a run given every value the failing way turns on did, when it went to its end without stopping: the inputs were
    /// worked out to break the line, and with them it did not fail.
    /// </summary>
    public string? Contested { get; init; }

    /// <summary>
    /// What the variables held each time the failing line ran, taken from that same run. Null wherever the program
    /// could not be run, because a trace of values nobody observed would be a guess dressed as evidence.
    /// </summary>
    public StateTrace? State { get; init; }

    /// <summary>
    /// Where the value the program stopped on came from - the line that gave it, and how - recorded by a second run of the
    /// program. Null wherever that run did not show it, because a cause nobody saw would be a guess.
    /// </summary>
    public RootCause? RootCause { get; init; }

    /// <summary>
    /// What each variable held, line by line, where the program stopped - from a second run that recorded it. Empty wherever
    /// no run recorded it, because a value nobody saw would be a guess.
    /// </summary>
    public IReadOnlyList<VariableHistory> Timeline { get; init; } = [];

    /// <summary>
    /// How the run got to the line it stopped on: the program's own calls its stack trace listed, outermost first, each line
    /// that called the next function in. Empty for a finding no run stopped on, or whose trace listed one of its lines alone.
    /// </summary>
    public IReadOnlyList<PathStep> CallPath { get; init; } = [];

    /// <summary>
    /// What calls the function the finding's line is in, nearest first, from the calls the program's code makes plainly -
    /// "`report`, on line 14", "the code at the top of grades.py, on line 20, through `report`". Empty for a line in no
    /// function, one nothing calls, or a program whose code was not read.
    /// </summary>
    public IReadOnlyList<string> CalledBy { get; init; } = [];

    /// <summary>
    /// Why the line it stopped on ran: the ifs, elifs, elses and whiles around it, whether each was true or false the last time
    /// the call that stopped reached it, and what its condition read then - from a second run that recorded it. Empty wherever
    /// no run recorded it.
    /// </summary>
    public IReadOnlyList<BranchTaken> Branches { get; init; } = [];

    /// <summary>What the proposed fix changes in what the program does, found by comparing it with the original path by path.</summary>
    public IReadOnlyList<string>? FixChanges { get; init; }

    /// <summary>
    /// What its fix was measured to do to its file besides the findings it removes - the problems found with the fix made
    /// that were not found before, and the functions whose complexity it changes - from the file read again with the fix
    /// made, in a copy. Null when its fix's file was not read again.
    /// </summary>
    public FixImpact? FixImpact { get; init; }

    /// <summary>
    /// What the fix engine found for it: every fix considered - its own, and any the engine's rules worked out - each with the
    /// stages that checked it and the status that comes to, and why each was proposed. Null when the engine did not look at it.
    /// </summary>
    public PreciseFixes.PreciseFix? Precise { get; init; }

    /// <summary>
    /// The user's own lines beside the lines the fix would leave them as, built from the fix rather than described.
    /// Null whenever there is no fix, so nothing is ever shown as a change that FixFinder did not actually work out.
    /// </summary>
    public CodeChange? Change { get; init; }

    public string Location => InNotebook is { } place ? $"{Path.GetFileName(place.Notebook)}, cell {place.Cell}, line {place.Line}"
        : Line is { } line ? $"{Path.GetFileName(File)}, line {line}"
        : Path.GetFileName(File);
}

/// <summary>What a run of the program was given: the file run, the arguments typed for it, and the input typed in.</summary>
/// <param name="Program">The file's name: "marks.py".</param>
/// <param name="Arguments">The program's own arguments - not the interpreter's or the build's - or empty.</param>
/// <param name="Input">What was typed in, a line to each answer, or null when nothing was.</param>
public sealed record RunGiven(string Program, string Arguments, string? Input);
