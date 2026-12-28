using FixFinder.Core.Analysis.Abstract;
using FixFinder.Core.Analysis.Checks;
using FixFinder.Core.Analysis.Ir;
using FixFinder.Core.Analysis.Recognition;
using FixFinder.Core.Checking;
using FixFinder.Core.LocalFixes;
using FixFinder.Core.Logic;

namespace FixFinder.Core.Analysis.Partitioning;

/// <summary>A finding made in a part of a file, already at the file's own line, with the part's lines to quote it from.</summary>
/// <param name="Part">The part it was made in.</param>
/// <param name="Window">The file's lines as far as the part holds them, at their numbers in the file.</param>
/// <param name="Logic">A logic check's finding, or null.</param>
/// <param name="Analysis">An analysis's finding, or null.</param>
public sealed record PartFinding(FilePart Part, SourceFile Window, LogicFinding? Logic, AnalysisFinding? Analysis)
{
    /// <summary>Whether it comes with a change, which its report compiles in a copy of the whole file; one without is said as it was found.</summary>
    public bool ComesWithAChange => Logic?.Fix is not null || Analysis?.Fix is not null;

    /// <summary>
    /// The part's reading of the method round the finding's line - that method and what is written inside it, in its class -
    /// for the fix engine, which has no reading of the whole file when it is read in parts; null outside every method, or
    /// when Java's parser could not read the part.
    /// </summary>
    public IrProgram? CodeAround { get; init; }
}

/// <summary>
/// A part read and analysed, before what it found is reported: its outcome without its findings, and what it found, in the
/// order found - reported once its run has given its turn back, as reporting a finding with a change compiles a copy of the
/// whole file.
/// </summary>
public sealed record PartAnalysed(PartOutcome Outcome, IReadOnlyList<PartFinding> ToReport);

/// <summary>A problem Java's parser found in a part of a file, at the file's own line: a mistake in how the code is written.</summary>
public sealed record PartProblem(int Line, string Message);

/// <summary>One of the most complex functions of a part, as <see cref="Measures.Complexity"/> measures it, at the file's own line.</summary>
public sealed record ComplexityKept(int Value, int Line, string Said);

/// <summary>How much of a part each analysis read and followed, so the parts' coverage can be added up and said for the whole file.</summary>
public sealed record PartTally
{
    /// <summary>The functions and blocks of top-level code the deep analysis read in the part.</summary>
    public int Functions { get; init; }

    /// <summary>Those holding a possible mistake or a step that can fail.</summary>
    public int CouldSettle { get; init; }

    /// <summary>Those of them whose paths were followed.</summary>
    public int Followed { get; init; }

    public int NotFollowedForWork { get; init; }

    public int NotFollowedForTime { get; init; }

    public int SearchesStoppedForTime { get; init; }

    /// <summary>Those followed only part of the way, as their equal share of the part's work ran out and too little was left to follow them further.</summary>
    public int StoppedAtShareForWork { get; init; }

    /// <summary>Those followed only part of the way, as their equal share of the part's work ran out and its time ran out before they could be followed further.</summary>
    public int StoppedAtShareForTime { get; init; }

    /// <summary>How many logic checks read the part.</summary>
    public int LogicChecksRun { get; init; }

    /// <summary>The logic checks that gave up reading the part, by id.</summary>
    public IReadOnlyList<string> LogicGaveUp { get; init; } = [];

    /// <summary>
    /// Findings left out because what they said named a line Axiom wrote for the part - its header or a closing brace -
    /// which has no number of its own in the file.
    /// </summary>
    public int LeftOutForWrittenLines { get; init; }

    /// <summary>
    /// Findings left out because they said no line of the file gives a name anything, as none of the part's does, and a line
    /// of another part names it.
    /// </summary>
    public int LeftOutForOtherLines { get; init; }

    /// <summary>Findings left out because they turn on what a name holds, which another part gives it.</summary>
    public int LeftOutForValuesElsewhere { get; init; }

    public int PropertiesProven { get; init; }

    public int PropertiesBroken { get; init; }

    public int PropertiesNeither { get; init; }

    public int PropertiesOutsideTheModel { get; init; }

    /// <summary>Why the deep analysis read nothing of the part, when it could not: Java could not run, or the part could not be parsed.</summary>
    public string? NotRead { get; init; }
}

/// <summary>What was found in one part of a file, kept as it was found so a check stopped part way can go on where it was.</summary>
public sealed record PartOutcome
{
    public required int Number { get; init; }

    public required int FirstLine { get; init; }

    public required int LastLine { get; init; }

    public required IReadOnlyList<Finding> Findings { get; init; }

    public IReadOnlyList<PartProblem> Problems { get; init; } = [];

    public IReadOnlyList<AlgorithmSeen> Recognised { get; init; } = [];

    public IReadOnlyList<ComplexityKept> MostComplex { get; init; } = [];

    public required PartTally Tally { get; init; }

    /// <summary>
    /// What the part's first reading told the other parts, and what it found by the analyses, so a check that goes on from
    /// it - not reading it again - still passes on what its methods give back, and reads again the parts that call them.
    /// </summary>
    public PartAcross? Across { get; init; }
}

/// <summary>
/// What a part's first reading told the readings of the other parts: what each of its static methods gives back, in the
/// order offered; the calls it makes to methods it does not hold; and what the analyses found in it, by check and line.
/// </summary>
public sealed record PartAcross(IReadOnlyList<OfferedValue> Offered, IReadOnlyList<string> Asked, IReadOnlyList<string> Found);

/// <summary>What a method a part holds gives back, under the key calls in other parts name it by; none when not known.</summary>
public sealed record OfferedValue(string Key, AbstractValue? Gives);
