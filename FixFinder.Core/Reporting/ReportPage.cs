using System.Reflection;
using System.Text;
using FixFinder.Core.Checking;
using FixFinder.Core.Engine;

namespace FixFinder.Core.Reporting;

/// <summary>
/// A check's report as one web page, to keep, print or hand in: what was checked and how, the comparison with the last
/// check, the notes, and every finding with all the window shows of it.
/// </summary>
/// <remarks>
/// The page stands on its own: its style is in it, it runs no script and fetches nothing, so it opens the same on any
/// computer, offline, and shows nothing it was not written with. Everything taken from the program or the check is
/// escaped as text, so code that happens to look like HTML is shown, never run.
/// </remarks>
public sealed partial record ReportPage
{
    /// <summary>The program as the reader knows it: the file they chose.</summary>
    public required string Program { get; init; }

    public required string Language { get; init; }

    public required DateTimeOffset CheckedAt { get; init; }

    /// <summary>How it was built and run, as the check explained it, or null for code that was only read.</summary>
    public string? HowItRan { get; init; }

    public required string SyntaxSummary { get; init; }

    public required string LogicSummary { get; init; }

    public IReadOnlyList<string> Notes { get; init; } = [];

    /// <summary>Inputs that take the program each of its ways, and what it printed with each.</summary>
    public IReadOnlyList<Analysis.Dynamic.InputTried> Tried { get; init; } = [];

    /// <summary>The algorithms the program's functions have the shape of, with what makes them look so.</summary>
    public IReadOnlyList<Analysis.Recognition.AlgorithmSeen> Recognised { get; init; } = [];

    /// <summary>How the program's own files use each other, a line for each that uses others.</summary>
    public IReadOnlyList<string> FileMap { get; init; } = [];

    /// <summary>Each failing input kept from an earlier check, run again, with what came of it.</summary>
    public IReadOnlyList<string> RanAgain { get; init; } = [];

    /// <summary>For each function that can give back None, what the program did when one of its values was made None.</summary>
    public IReadOnlyList<string> WhatIf { get; init; } = [];

    /// <summary>Each property the code states, and what formal verification made of it, with what it rests on.</summary>
    public IReadOnlyList<Analysis.Proofs.PropertyProof> Proofs { get; init; } = [];

    /// <summary>The most complex functions of the file checked, by McCabe's cyclomatic complexity, most complex first.</summary>
    public IReadOnlyList<string> Complexity { get; init; } = [];

    /// <summary>What the check looked for, with what came of each part, and what it could not look at, with why.</summary>
    public Checking.Coverage Coverage { get; init; } = Checking.Coverage.None;

    /// <summary>The functions of the file checked the rest of the program relies on most, most first.</summary>
    public IReadOnlyList<string> ReliedOn { get; init; } = [];

    /// <summary>How often each of the program's own files has changed, from the git history of its repository, most first.</summary>
    public IReadOnlyList<string> OftenChanged { get; init; } = [];

    /// <summary>How critical each function of the file checked is, the most first, with each part's points.</summary>
    public IReadOnlyList<string> Criticality { get; init; } = [];

    /// <summary>What the scores are out of, and the parts not measured.</summary>
    public string? CriticalityOutOf { get; init; }

    /// <summary>Each of the program's files by its most critical function, the most critical first, with how many of its functions are in each band.</summary>
    public IReadOnlyList<string> CriticalityByFile { get; init; } = [];

    /// <summary>The importance map: every function of each file by its score and band, each file's in the order the file has them.</summary>
    public IReadOnlyList<Analysis.Measures.HeatOfFile> CriticalityMap { get; init; } = [];

    /// <summary>How suspicious each function of the file checked looks, the most first, with the signals it showed.</summary>
    public IReadOnlyList<string> Suspicion { get; init; } = [];

    /// <summary>The V8 plan's escalation level of each function at the enhanced level or above, or lowered by verification, the highest first.</summary>
    public IReadOnlyList<string> Escalation { get; init; } = [];

    /// <summary>How each page drawn changed since its last drawing, and what changed the same way on more than one page.</summary>
    public IReadOnlyList<string> VisualChanges { get; init; } = [];

    /// <summary>Which functions of the file checked to look at first, the highest priority first, with each part and its weight.</summary>
    public IReadOnlyList<string> Priority { get; init; } = [];

    /// <summary>What the priorities are out of: the plan's weights and the parts that could not be measured.</summary>
    public string? PriorityOutOf { get; init; }

    /// <summary>The program's historical risk, from git's history of its file and Axiom's earlier checks of it.</summary>
    public string? HistoricalRisk { get; init; }

    /// <summary>
    /// How healthy the code is, as HealthScore says it - given only for a full check, as reading the code again on a save
    /// leaves out what building and running the program finds.
    /// </summary>
    public string? Health { get; init; }

    public required IReadOnlyList<Finding> Findings { get; init; }

    /// <summary>This check beside the last check of the same program, when there was one.</summary>
    public CheckComparison? SinceLastCheck { get; init; }

    /// <summary>What the check said of the kinds of mistake that turned up in the person's other programs lately.</summary>
    public IReadOnlyList<string> Recurring { get; init; } = [];

    /// <summary>What the program printed, line by line, as the window showed it.</summary>
    public IReadOnlyList<string> Output { get; init; } = [];

    /// <summary>More printed lines than this, and the page keeps the first of them and says how many there were.</summary>
    public const int MostOutputLines = 400;

    /// <summary>A name to save the page as: "Marks.java - FixFinder report.html".</summary>
    public string SuggestedFileName => $"{Program} - Axiom report.html";

    public string ToHtml()
    {
        var page = new StringBuilder();
        var problems = Findings.Where(finding => finding.Kind != FindingKind.Performance).ToList();
        var efficiency = Findings.Where(finding => finding.Kind == FindingKind.Performance).ToList();
        var links = FindingLinks.Of(Findings);
        var register = EvidenceRegister.Of(Findings, Recognised, Tried);
        // Each finding's steps quote the code on its line: its file is read once for the whole page, not once for each finding.
        var filesRead = new LocalFixes.FilesReadOnce();

        page.Append("<!doctype html>\n<html lang=\"en\">\n<head>\n<meta charset=\"utf-8\">\n")
            .Append("<meta name=\"viewport\" content=\"width=device-width, initial-scale=1\">\n")
            .Append("<meta name=\"generator\" content=\"Axiom ").Append(Text(Version)).Append("\">\n")
            .Append("<title>").Append(Text($"Axiom report - {Program}")).Append("</title>\n")
            .Append("<style>").Append(Style).Append("</style>\n</head>\n<body>\n<main>\n");

        page.Append("<header>\n<p class=\"brand\">Axiom report</p>\n<h1>").Append(Text(Program)).Append("</h1>\n")
            .Append("<p class=\"meta\">").Append(Text($"{Language}  ·  checked {CheckedAt:d MMMM yyyy} at {CheckedAt:HH:mm}"))
            .Append("</p>\n</header>\n");

        page.Append("<section class=\"summary\">\n<h2>Summary</h2>\n<dl>\n")
            .Append("<dt>Syntax</dt><dd>").Append(Prose(SyntaxSummary)).Append("</dd>\n")
            .Append("<dt>Logic</dt><dd>").Append(Prose(LogicSummary)).Append("</dd>\n");
        if (HowItRan is { Length: > 0 } how) page.Append("<dt>How it was checked</dt><dd>").Append(Prose(how)).Append("</dd>\n");
        page.Append("<dt>Found</dt><dd>").Append(Text(Counted(problems, efficiency.Count))).Append("</dd>\n");
        if (Health is { } health) page.Append("<dt>Health</dt><dd>").Append(Text(health)).Append("</dd>\n");
        page.Append("</dl>\n</section>\n");

        if (SinceLastCheck is { } comparison) AppendComparison(page, comparison);

        if (Recurring.Count > 0)
        {
            page.Append("<section class=\"recurring\">\n<h2>What keeps turning up</h2>\n");
            foreach (var said in Recurring) page.Append("<p>").Append(Text(said)).Append("</p>\n");
            page.Append("</section>\n");
        }

        if (Notes.Count > 0)
        {
            page.Append("<section class=\"notes\">\n<h2>Notes</h2>\n<ul>\n");
            foreach (var note in Notes) page.Append("<li>").Append(Prose(note)).Append("</li>\n");
            page.Append("</ul>\n</section>\n");
        }

        if (Tried.Count > 0)
        {
            page.Append("<section class=\"tried\">\n<h2>Try these inputs</h2>\n")
                .Append("<p class=\"intro\">One input for each way through the program that what is typed decides, worked out from the code, and what it printed with each.</p>\n<ul>\n");
            foreach (var tried in Tried)
            {
                page.Append("<li><strong>Typing ").Append(Text(tried.TypedSaid)).Append("</strong><pre>").Append(Text(string.Join("\n", tried.Printed))).Append("</pre>");
                if (tried.StoppedWith is { } stopped) page.Append("<p>It stopped: ").Append(Text(stopped)).Append("</p>");
                page.Append("</li>\n");
            }

            page.Append("</ul>\n</section>\n");
        }

        if (Recognised.Count > 0)
        {
            page.Append("<section class=\"recognised\">\n<h2>What the code looks like</h2>\n")
                .Append("<p class=\"intro\">The algorithms the code has the shape of, recognised from the code itself - what each needs, and what it costs.</p>\n<ul>\n");
            foreach (var seen in Recognised)
            {
                var who = seen.Function == Analysis.Recognition.AlgorithmRecognition.TopLevelCode ? "The top-level code" : $"`{seen.Function}`";
                page.Append("<li><strong>").Append(Prose($"{who}, line {seen.Line}: {seen.Algorithm}")).Append("</strong>")
                    .Append("<p>").Append(Prose(char.ToUpperInvariant(seen.HowItWorks[0]) + seen.HowItWorks[1..] + ".")).Append("</p>")
                    .Append("<p>").Append(Prose(seen.WhatToKnow)).Append("</p>");
                if (seen.Tried is { } tried) page.Append("<p>").Append(Prose(tried)).Append("</p>");
                page.Append("</li>\n");
            }

            page.Append("</ul>\n</section>\n");
        }

        if (FileMap.Count > 0)
        {
            page.Append("<section class=\"files\">\n<h2>How the files use each other</h2>\n")
                .Append("<p class=\"intro\">Each of the program's own files that uses others of them, named from the folder of the file checked.</p>\n<ul>\n");
            foreach (var uses in FileMap) page.Append("<li>").Append(Prose(uses)).Append("</li>\n");
            page.Append("</ul>\n</section>\n");
        }

        if (RanAgain.Count > 0)
        {
            page.Append("<section class=\"kept\">\n<h2>Failing inputs kept from earlier checks</h2>\n")
                .Append("<p class=\"intro\">Each call an earlier check of this program ran and saw fail as worked out, run again in the program as it is now.</p>\n<ul>\n");
            foreach (var again in RanAgain) page.Append("<li>").Append(Prose(again)).Append("</li>\n");
            page.Append("</ul>\n</section>\n");
        }

        if (Proofs.Count > 0)
        {
            page.Append("<section class=\"proofs\">\n<h2>Properties checked</h2>\n")
                .Append("<p class=\"intro\">Each assert in the code, and each property a contract it declares states, checked by formal verification: ")
                .Append("PROVEN only when every way to its failure was followed to its end and ruled out; COUNTEREXAMPLE with inputs that break it; ")
                .Append("INCONCLUSIVE or UNSUPPORTED - never taken as proven - when a limit was reached or it is outside what Axiom models. Each says what it rests on, ")
                .Append("and the questions the solver was asked are given in SMT-LIB 2, so another solver can check them.</p>\n<ul>\n");
            foreach (var proof in Proofs)
            {
                page.Append("<li><b>").Append(Text(proof.OutcomeWord)).Append("</b> ").Append(Prose(proof.Said[(proof.OutcomeWord.Length + 3)..]));
                if (proof.Way.Count > 0) page.Append("<br>The way that breaks it: ").Append(Prose(string.Join("; ", proof.Way.Select(step => $"`{step}`"))));
                if (proof.Assumptions.Count > 0)
                {
                    page.Append("<br>It rests on:<ul>");
                    foreach (var assumed in proof.Assumptions) page.Append("<li>").Append(Prose(assumed)).Append("</li>");
                    page.Append("</ul>");
                }
                if (proof.SolversSaid.Length > 0) page.Append("Solvers: ").Append(Prose(proof.SolversSaid));
                if (proof.Questions.Count > 0)
                {
                    var asked = proof.QuestionsAsked > proof.Questions.Count ? $"the first {proof.Questions.Count} of {proof.QuestionsAsked}" : $"{proof.Questions.Count}";
                    page.Append("<details><summary>The questions asked, in SMT-LIB 2 (").Append(Text(asked)).Append(")</summary>");
                    foreach (var question in proof.Questions) page.Append("<pre>").Append(Text(question)).Append("</pre>");
                    page.Append("</details>");
                }
                page.Append("</li>\n");
            }
            page.Append("</ul>\n</section>\n");
        }

        if (WhatIf.Count > 0)
        {
            page.Append("<section class=\"what-if\">\n<h2>What if a function gave back nothing</h2>\n")
                .Append("<p class=\"intro\">Each of the program's functions whose own code can give back nothing - None, null, undefined or nil, as its language calls it - run with the first value one of its calls gave back made that, in a copy of the program run as it was.</p>\n<ul>\n");
            foreach (var tried in WhatIf) page.Append("<li>").Append(Prose(tried)).Append("</li>\n");
            page.Append("</ul>\n</section>\n");
        }

        if (Complexity.Count > 0)
        {
            page.Append("<section class=\"complexity\">\n<h2>How complex each function is</h2>\n")
                .Append("<p class=\"intro\">McCabe's cyclomatic complexity of the most complex functions in the file checked: 1 for the ")
                .Append("function, and 1 more for each if, loop, case of a switch, catch and conditional expression in it, and for each ")
                .Append("<code>&amp;&amp;</code> and <code>||</code> - <code>and</code> and <code>or</code> in Python.</p>\n<ul>\n");
            foreach (var complex in Complexity) page.Append("<li>").Append(Prose(complex)).Append("</li>\n");
            page.Append("</ul>\n</section>\n");
        }

        if (Criticality.Count > 0)
        {
            page.Append("<section class=\"criticality\">\n<h2>How critical each function is</h2>\n")
                .Append("<p class=\"intro\">").Append(Prose(CriticalityOutOf ?? "")).Append(" 90 or more is critical, 70 to 89 high, 40 to 69 ")
                .Append("standard, and below that low.</p>\n<ul>\n");
            foreach (var critical in Criticality) page.Append("<li>").Append(Prose(critical)).Append("</li>\n");
            page.Append("</ul>\n");
            if (HistoricalRisk is { } historicalRisk) page.Append("<p class=\"hint\">").Append(Prose(historicalRisk)).Append("</p>\n");
            if (CriticalityByFile.Count > 0)
            {
                page.Append("<h3>By file</h3>\n<ul>\n");
                foreach (var file in CriticalityByFile) page.Append("<li>").Append(Prose(file)).Append("</li>\n");
                page.Append("</ul>\n");
            }

            // The importance map: a row for each file, a chip for each of its functions in the file's order, coloured by its band -
            // and in a check, the V8 plan's heat map: each chip with the function's suspicion, priority and findings beside its score.
            if (CriticalityMap.Count > 0)
            {
                var anythingBeside = CriticalityMap.Any(file => file.Functions.Any(function => function.Beside is not null));
                page.Append("<h3>Map</h3>\n<p class=\"hint\">Every function of each file, in the order the file has them, with its score, ")
                    .Append("coloured by its band")
                    .Append(anythingBeside ? ", and beside it its suspicion, its priority, how many findings are in it and how sure the surest of them is" : "")
                    .Append(".</p>\n");
                foreach (var file in CriticalityMap)
                {
                    page.Append("<p class=\"heatrow\"><span class=\"heatfile\">").Append(Text(file.File)).Append("</span>");
                    foreach (var function in file.Functions)
                    {
                        var besideSaid = function.Beside is { } beside ? $", {beside.Said}" : "";
                        page.Append(" <span class=\"heat ").Append(function.Band).Append("\" title=\"")
                            .Append(Text($"line {function.Line}: {function.Score} of 100, {function.Band}{besideSaid}"))
                            .Append("\">").Append(Prose(function.Name)).Append(' ').Append(function.Score);
                        if (function.Beside is { } shownBeside) page.Append(" <span class=\"beside\">").Append(Text(shownBeside.Said)).Append("</span>");
                        page.Append("</span>");
                    }
                    if (file.LeftOut > 0) page.Append(' ').Append(Text(file.LeftOutSaid));
                    page.Append("</p>\n");
                }
            }

            page.Append("</section>\n");
        }

        if (Suspicion.Count > 0)
        {
            page.Append("<section class=\"suspicion\">\n<h2>How suspicious each function looks</h2>\n")
                .Append("<p class=\"intro\">The signals each function showed, as the V8 plan names them and with the points it gives them, ")
                .Append("added up and kept from 0 to 100 - each read from what Axiom found: a finding's rule, a failing input worked out, a ")
                .Append("run, a trial, a root cause followed, how deep its code nests.</p>\n<ul>\n");
            foreach (var suspicious in Suspicion) page.Append("<li>").Append(Prose(suspicious)).Append("</li>\n");
            page.Append("</ul>\n</section>\n");
        }

        if (Escalation.Count > 0)
        {
            page.Append("<section class=\"escalation\">\n<h2>How far each function's analysis goes</h2>\n")
                .Append("<p class=\"intro\">The V8 plan's escalation levels, from each function's suspicion: over 40 enhanced, over 60 deep, ")
                .Append("over 80 proof. A security issue, data corruption, a problem in a function whose names say money, or a failure a run ")
                .Append("showed puts a function at the proof level whatever its score, and a run or a trial that showed it safe can lower it. ")
                .Append("Every failing input worked out in a function at the proof level before any run is run first, past the check's limit.</p>\n<ul>\n");
            foreach (var escalated in Escalation) page.Append("<li>").Append(Prose(escalated)).Append("</li>\n");
            page.Append("</ul>\n</section>\n");
        }

        if (VisualChanges.Count > 0)
        {
            page.Append("<section class=\"visual-changes\">\n<h2>How the pages look since the last check</h2>\n")
                .Append("<p class=\"intro\">Each page drawn is compared with its drawing at the last check, pixel by pixel and element by element. ")
                .Append("A difference is expected when the browser or Windows changed since, which draw text and edges their own way; confirmed ")
                .Append("when a file of the page changed; possible when nothing of its own changed. Smoothing at edges, colours changed too faintly ")
                .Append("to see, and pixels that change between two drawings of the page now are left out as noise.</p>\n<ul>\n");
            foreach (var changed in VisualChanges) page.Append("<li>").Append(Prose(changed)).Append("</li>\n");
            page.Append("</ul>\n</section>\n");
        }

        if (Priority.Count > 0)
        {
            page.Append("<section class=\"priority\">\n<h2>Which functions to look at first</h2>\n")
                .Append("<p class=\"intro\">").Append(Prose(PriorityOutOf ?? "")).Append("</p>\n<ul>\n");
            foreach (var prioritised in Priority) page.Append("<li>").Append(Prose(prioritised)).Append("</li>\n");
            page.Append("</ul>\n</section>\n");
        }

        if (OftenChanged.Count > 0)
        {
            page.Append("<section class=\"changes\">\n<h2>How often its files have changed</h2>\n")
                .Append("<p class=\"intro\">Of the last commits in the git history of the program's repository that changed any of its ")
                .Append("files, how many changed each, and when the last of those was - the code worked on most first.</p>\n<ul>\n");
            foreach (var changed in OftenChanged) page.Append("<li>").Append(Prose(changed)).Append("</li>\n");
            page.Append("</ul>\n</section>\n");
        }

        if (ReliedOn.Count > 0)
        {
            page.Append("<section class=\"relied\">\n<h2>What the rest relies on most</h2>\n")
                .Append("<p class=\"intro\">The functions of the file checked that the most of the program calls, itself or through what calls ")
                .Append("them - read from the calls the code makes plainly - so a mistake in one reaches the most.</p>\n<ul>\n");
            foreach (var relied in ReliedOn) page.Append("<li>").Append(Prose(relied)).Append("</li>\n");
            page.Append("</ul>\n</section>\n");
        }

        if (!Coverage.IsEmpty)
        {
            page.Append("<section class=\"coverage\">\n<h2>What was looked for</h2>\n")
                .Append("<p class=\"intro\">Each part of the check that looked, and what came of it; then what it could not look at, and why. ")
                .Append("Finding nothing in a part is said only where that part looked.</p>\n");
            if (Coverage.LookedFor.Count > 0)
            {
                page.Append("<h3>Looked for</h3>\n<ul>\n");
                foreach (var looked in Coverage.LookedFor) page.Append("<li>").Append(Prose(looked)).Append("</li>\n");
                page.Append("</ul>\n");
            }

            if (Coverage.NotLookedFor.Count > 0)
            {
                page.Append("<h3>Not looked for</h3>\n<ul>\n");
                foreach (var notLooked in Coverage.NotLookedFor) page.Append("<li>").Append(Prose(notLooked)).Append("</li>\n");
                page.Append("</ul>\n");
            }

            page.Append("</section>\n");
        }

        page.Append("<section class=\"findings\">\n<h2>Problems <span class=\"count\">").Append(problems.Count).Append("</span></h2>\n");
        if (problems.Count == 0) page.Append("<p class=\"empty\">No problems found: nothing in the code looks like a mistake.</p>\n");
        foreach (var finding in problems) AppendFinding(page, finding, links, register, filesRead);
        page.Append("</section>\n");

        if (efficiency.Count > 0)
        {
            page.Append("<section class=\"findings\">\n<h2>Efficiency <span class=\"count\">").Append(efficiency.Count).Append("</span></h2>\n")
                .Append("<p class=\"intro\">Ways the program could do less work as its data grows. None of them is a mistake.</p>\n");
            foreach (var finding in efficiency) AppendFinding(page, finding, links, register, filesRead);
            page.Append("</section>\n");
        }

        if (register.Observations.Count > 0)
        {
            page.Append("<section class=\"evidence\">\n<h2>Evidence <span class=\"count\">").Append(register.Observations.Count).Append("</span></h2>\n")
                .Append("<p class=\"intro\">Everything the check saw that a finding can rest on - what the compiler said, each run and call, each ")
                .Append("trial and each value worked out from the code to run with - numbered once, and cited by the findings that rest on it. ")
                .Append("What goes against a finding is marked so.</p>\n<ul class=\"steps\">\n");
            foreach (var seen in register.Observations)
                page.Append("<li id=\"").Append(Anchor(seen.Id)).Append("\" class=\"").Append(seen.Against ? "failed" : "passed").Append("\"><strong>")
                    .Append(Text(seen.Id)).Append("</strong> ").Append(Text(seen.Against ? $"{seen.Source}, against its finding" : seen.Source)).Append(": ")
                    .Append(Prose(seen.Said)).Append("</li>\n");
            page.Append("</ul>\n</section>\n");
        }

        if (Output.Count > 0)
        {
            page.Append("<section class=\"output\">\n<h2>What it printed</h2>\n<pre>");
            page.Append(Text(string.Join("\n", Output.Take(MostOutputLines))));
            page.Append("</pre>\n");
            if (Output.Count > MostOutputLines) page.Append("<p class=\"hint\">").Append(Text($"The first {MostOutputLines} of the {Output.Count} lines it printed.")).Append("</p>\n");
            page.Append("</section>\n");
        }

        page.Append("<footer>\n<p>").Append(Text($"Made by Axiom {Version}. There is no AI in it: every finding comes from a compiler, a run of " +
                                                  "the program, a rule or an analysis, as each one says. Axiom changes a program's code only when Apply this fix, or " +
                                                  "Apply it in all its files, is pressed on a finding in its window; every other fix is for you to make."))
            .Append("</p>\n</footer>\n</main>\n</body>\n</html>\n");

        return page.ToString();
    }

    private void AppendComparison(StringBuilder page, CheckComparison comparison)
    {
        page.Append("<section class=\"since\">\n<h2>Since the last check</h2>\n<p>").Append(Text(comparison.Summary(CheckedAt))).Append("</p>\n");
        if (comparison.Trend is { } trend) page.Append("<p class=\"trend\">").Append(Text(trend)).Append("</p>\n");

        if (comparison.Fixed.Count > 0)
        {
            page.Append("<ul class=\"fixed\">\n");
            foreach (var finding in comparison.Fixed)
                page.Append("<li><span class=\"tag fixed\">Fixed</span> ").Append(Prose(finding.Title))
                    .Append(" <span class=\"where\">").Append(Text(FindingText.Location(finding))).Append("</span></li>\n");
            page.Append("</ul>\n");
        }

        page.Append("</section>\n");
    }

    private void AppendFinding(StringBuilder page, Finding finding, FindingLinks links, EvidenceRegister register, LocalFixes.FilesReadOnce filesRead)
    {
        var severity = finding.Severity.ToString().ToLowerInvariant();

        page.Append("<article class=\"finding ").Append(severity).Append("\">\n<p class=\"tags\">")
            .Append("<span class=\"tag ").Append(severity).Append("\">").Append(Text(finding.Severity.ToString())).Append("</span> ")
            .Append("<span class=\"tag\">").Append(Text(Evidence.Labelled(finding))).Append("</span> ")
            .Append("<span class=\"tag\">").Append(Text(FindingText.Kind(finding))).Append("</span>");

        if (SinceLastCheck?.StatusOf(finding) is { } status)
        {
            page.Append(" <span class=\"tag ").Append(status == Engine.SinceLastCheck.New ? "new\">New since the last check" : "still\">Still there").Append("</span>");
            if (SinceLastCheck.StreakOf(finding) is { } streak) page.Append(" <span class=\"streak\">").Append(Text(streak.Said(CheckedAt))).Append("</span>");
        }

        // In the order the window's card has them, so the page reads as the window does.
        page.Append(" <span class=\"where\">").Append(Text(FindingText.Location(finding))).Append("</span></p>\n")
            .Append("<h3>").Append(Prose(finding.Title)).Append("</h3>\n");

        // 1 Summary: where it went wrong and where it showed, under the title.
        if (FindingLayout.Summary(finding) is { } summary) page.Append("<p class=\"summary\">").Append(Prose(summary)).Append("</p>\n");

        foreach (var said in new[] { FindingText.FoundBy(finding), FindingText.Witness(finding), FindingText.Confirmation(finding), FindingText.Contested(finding), FindingText.Demonstrated(finding) })
            if (said is not null) page.Append("<p class=\"found\">").Append(Prose(said)).Append("</p>\n");

        // The order of two threads' steps that loses an update, found by trying every order.
        if (FindingText.Schedule(finding) is { Count: > 0 } schedule)
        {
            page.Append("<h4>An order that loses an update</h4>\n<ul class=\"schedule\">\n");
            foreach (var step in schedule) page.Append("<li>").Append(Prose(step)).Append("</li>\n");
            page.Append("</ul>\n");
        }

        // 2 Cause: this program first, never the language first.
        Section(page, "Cause", FindingLayout.Cause(finding));

        // How it got there: the way the value went, call by call, as the run recorded it - each call further in.
        if (FindingLayout.Path(finding) is { Count: > 0 } path)
        {
            page.Append("<h4>How it got there</h4>\n<ol class=\"path\">\n");
            foreach (var step in path)
                page.Append("<li style=\"margin-left: ").Append(step.Depth * 22).Append("px\">").Append(Prose(FindingLayout.PathLine(step))).Append("</li>\n");
            page.Append("</ol>\n");
        }

        // Why this line ran: the decisions around it, and what their conditions read as the call that stopped reached them.
        if (FindingLayout.WhyThisLineRan(finding) is { Count: > 0 } branches)
        {
            page.Append("<h4>Why this line ran</h4>\n<ul class=\"branches\">\n");
            foreach (var branch in branches) page.Append("<li>").Append(Prose(branch)).Append("</li>\n");
            page.Append("</ul>\n");
        }

        if (links.LeadsTo(finding) is { Count: > 0 } consequences) page.Append("<p class=\"relation\">").Append(Prose(FindingText.Explains(consequences))).Append("</p>\n");
        if (links.FollowsFrom(finding) is { } cause) page.Append("<p class=\"relation\">").Append(Prose(FindingText.Follows(cause, finding))).Append("</p>\n");

        // 3 Most likely fix, and how sure FixFinder is of it - which is not how sure it is of the finding.
        Section(page, "Most likely fix", FindingLayout.MostLikelyFix(finding));
        if (FindingLayout.FixConfidence(finding) is { } certainty)
            page.Append("<p class=\"certainty\"><span class=\"tag\">").Append(Text($"Fix confidence: {certainty.Level}")).Append("</span> ")
                .Append(Prose(certainty.Because)).Append("</p>\n");

        // 4 Exact code to change: the lines as they are, and as the fix leaves them.
        if (finding.Change is { Lines.Count: > 0 } change)
        {
            page.Append("<h4>").Append(Text($"Exact code to change  ·  {change.Summary}")).Append("</h4>\n");
            if (finding.Fix is { } fix && fix.Title.Length > 0) page.Append("<p>").Append(Prose(fix.Title)).Append("</p>\n");

            // Side by side: the code as it is now beside the code as the fix leaves it, each line taken out beside the one put in its place.
            page.Append("<table class=\"change\">\n<tr><th>Current</th><th>Suggested</th></tr>\n");
            foreach (var row in change.SideBySide) page.Append("<tr>").Append(ChangeCell(row.Now)).Append(ChangeCell(row.AfterTheFix)).Append("</tr>\n");
            page.Append("</table>\n");
        }

        if (finding.CorrectedExample.Trim().Length > 0)
        {
            page.Append("<h4>").Append(finding.ExampleIsFromYourCode ? "Corrected code, from your file" : "An example of corrected code").Append("</h4>\n")
                .Append("<pre>").Append(Text(finding.CorrectedExample)).Append("</pre>\n");
        }

        if (finding.FixChanges is { Count: > 0 } fixChanges)
        {
            page.Append("<h4>What the fix changes</h4>\n<ul>\n");
            foreach (var fixChange in fixChanges) page.Append("<li>").Append(Prose(fixChange)).Append("</li>\n");
            page.Append("</ul>\n");
        }

        if (FindingText.WhatTheFixBrings(finding) is { Count: > 0 } brought)
        {
            page.Append("<h4>What the fix brings</h4>\n<ul>\n");
            foreach (var broughtSaid in brought) page.Append("<li>").Append(Prose(broughtSaid)).Append("</li>\n");
            page.Append("</ul>\n");
        }

        if (FindingText.Origin(finding) is { } origin)
        {
            page.Append("<h4>Where this fix came from</h4>\n<p>")
                .Append(finding.CameFrom is { HasLink: true, Url: { } originUrl } ? Link(origin, originUrl) : Prose(origin)).Append("</p>\n");
        }

        // How the fix engine checked the fix, what it assumes, and the other fixes it considered.
        if (FindingLayout.FixStatus(finding) is { } fixStatus)
        {
            page.Append("<h4>How this fix was checked</h4>\n<p class=\"certainty\">").Append(Prose(fixStatus)).Append("</p>\n<ul class=\"steps\">\n");
            foreach (var stage in FindingLayout.HowTheFixWasChecked(finding))
                page.Append("<li class=\"").Append(stage.Mark.ToString().ToLowerInvariant()).Append("\">")
                    .Append(Text(FindingText.Mark(stage.Mark))).Append(' ').Append(Prose(stage.Text)).Append("</li>\n");
            page.Append("</ul>\n");
        }

        if (FindingLayout.FixAssumptions(finding) is { Count: > 0 } assumptions)
        {
            page.Append("<h4>What this fix assumes</h4>\n<ul>\n");
            foreach (var assumption in assumptions) page.Append("<li>").Append(Prose(assumption)).Append("</li>\n");
            page.Append("</ul>\n");
        }

        if (FindingLayout.OtherFixesConsidered(finding) is { Count: > 0 } others)
        {
            page.Append("<h4>Other fixes considered</h4>\n<ul>\n");
            foreach (var other in others) page.Append("<li>").Append(Prose(other)).Append("</li>\n");
            page.Append("</ul>\n");
        }

        // 5 Why FixFinder thinks this: what was seen, and how trying the fix went.
        page.Append("<h4>Why Axiom thinks this</h4>\n<ul class=\"steps\">\n");
        foreach (var reason in FindingLayout.WhyItThinksThis(finding))
            page.Append("<li class=\"").Append(reason.Mark.ToString().ToLowerInvariant()).Append("\">")
                .Append(Text(FindingText.Mark(reason.Mark))).Append(' ').Append(Prose(reason.Text)).Append("</li>\n");
        page.Append("</ul>\n");

        // What it rests on, by the ids of the evidence listed after the findings.
        var cited = register.CitedBy(finding);
        page.Append("<p class=\"hint\">");
        if (cited.Count == 0) page.Append(Text(FindingText.RestsOnNothingThatRan));
        else
        {
            page.Append("Rests on ");
            for (var index = 0; index < cited.Count; index++)
                page.Append(index == 0 ? "" : ", ").Append("<a href=\"#").Append(Anchor(cited[index].Id)).Append("\">").Append(Text(cited[index].Id)).Append("</a>");
            page.Append('.');
        }
        page.Append("</p>\n");

        // The variable timeline: one variable to a fold, the one the program stopped on open, each value with the line that gave it.
        if (finding.Timeline.Count > 0)
        {
            page.Append("<h4>Variable timeline</h4>\n<p class=\"hint\">").Append(Text(FindingText.TimelineIntroduction)).Append("</p>\n");
            foreach (var variable in finding.Timeline)
            {
                page.Append(variable.Name == FindingText.TimelineShownFirst(finding) ? "<details class=\"timeline\" open>" : "<details class=\"timeline\">")
                    .Append("<summary><code>").Append(Text(variable.Name)).Append("</code> - ").Append(Text(variable.Summary)).Append("</summary>\n")
                    .Append("<table>\n<thead><tr><th>Given by</th><th>Value</th></tr></thead>\n<tbody>\n");
                foreach (var given in variable.Changes)
                    page.Append("<tr><td>").Append(Text(given.GivenBy)).Append("</td><td><code>").Append(Text(given.Value)).Append("</code></td></tr>\n");
                page.Append("</tbody>\n</table>\n</details>\n");
            }
        }

        if (FindingText.Slice(finding) is { Length: > 0 } slice) page.Append("<h4>The lines that decide it</h4>\n<pre>").Append(Text(slice)).Append("</pre>\n");

        if (finding.CalledBy.Count > 0)
        {
            page.Append("<h4>What calls it</h4>\n<ul>\n");
            foreach (var caller in finding.CalledBy) page.Append("<li>").Append(Prose(caller)).Append("</li>\n");
            page.Append("</ul>\n");
        }

        if (finding.State is { Rows.Count: > 0 } state)
        {
            page.Append("<h4>").Append(Text(FindingText.StateHeading(finding))).Append("</h4>\n<table>\n<thead><tr><th>Time</th>");
            foreach (var column in state.Columns) page.Append("<th>").Append(Text(column)).Append("</th>");
            page.Append("</tr></thead>\n<tbody>\n");

            foreach (var row in state.Rows)
            {
                page.Append(row.IsWhereItFailed ? "<tr class=\"failed\">" : "<tr>").Append("<td>").Append(row.Number).Append("</td>");
                foreach (var value in row.Values) page.Append("<td><code>").Append(Text(value)).Append("</code></td>");
                page.Append("</tr>\n");
            }

            page.Append("</tbody>\n</table>\n");
            if (state.WasCut) page.Append("<p class=\"hint\">").Append(Text(state.CutNote)).Append("</p>\n");
        }

        if (finding.FixCheckedBy is { Length: > 0 } checkedBy) page.Append("<p class=\"checked\">").Append(Prose(checkedBy)).Append("</p>\n");

        // 6 Learn more: what this kind of mistake is, in general, once this program's own has been said.
        var further = Teaching.FurtherExplanation.For(finding, filesRead);
        page.Append("<h4 class=\"part\">Learn more</h4>\n");

        Section(page, "What this kind of mistake is", FindingLayout.LearnMore(finding));
        Section(page, "Why it matters", finding.WhyItMatters);

        page.Append("<h4>Step by step</h4>\n<ol class=\"walkthrough\">\n");
        foreach (var step in further.Steps) page.Append("<li>").Append(Prose(step)).Append("</li>\n");
        page.Append("</ol>\n");

        if (further.Message is { } message)
        {
            page.Append("<h4>").Append(Text($"What {message.SaidBy} said")).Append("</h4>\n<pre>")
                .Append(Text(message.Message + (message.WasShortened ? "\n..." : ""))).Append("</pre>\n")
                .Append("<p>").Append(Prose(message.HowToRead)).Append("</p>\n");
        }

        if (further.Words.Count > 0)
        {
            page.Append("<h4>Words used here</h4>\n<ul class=\"words\">\n");
            foreach (var word in further.Words) page.Append("<li><strong>").Append(Text(word.Word)).Append("</strong> - ").Append(Prose(word.Meaning)).Append("</li>\n");
            page.Append("</ul>\n");
        }

        var concept = Teaching.ConceptMap.Of(finding);
        page.Append("<h4>").Append(Text($"The idea behind it: {concept.Title}")).Append("</h4>\n<p>").Append(Prose(concept.Idea)).Append("</p>\n");

        if (FindingText.FurtherReading(finding) is { } reading && finding.FurtherReading?.Url is { } readingUrl)
            page.Append("<h4>Read more about this</h4>\n<p>").Append(Link(reading, readingUrl)).Append("</p>\n");
        if (FindingText.Weakness(finding) is { } weakness) page.Append("<p>").Append(Link(weakness, finding.Weakness!.Url)).Append("</p>\n");

        if (further.Reproduce is { } reproduce) page.Append("<p><strong>To see it happen:</strong> ").Append(Prose(reproduce)).Append("</p>\n");
        page.Append("<p><strong>Next time:</strong> ").Append(Prose(further.NextTime)).Append("</p>\n");

        page.Append("</article>\n");
    }

    private static void Section(StringBuilder page, string heading, string text)
    {
        if (text.Trim().Length == 0) return;
        page.Append("<h4>").Append(Text(heading)).Append("</h4>\n");
        foreach (var paragraph in text.Replace("\r\n", "\n").Split("\n\n", StringSplitOptions.RemoveEmptyEntries))
            page.Append("<p>").Append(Prose(paragraph)).Append("</p>\n");
    }

    /// <summary>How many of each, as the window's tabs count them: "2 errors, 1 warning and no suggestions; 1 way to do less work".</summary>
    private static string Counted(IReadOnlyList<Finding> problems, int efficiency)
    {
        string Of(int count, string thing) => count switch { 0 => $"no {thing}s", 1 => $"1 {thing}", _ => $"{count} {thing}s" };

        var counts = $"{Of(problems.Count(f => f.Severity == Severity.Error), "error")}, {Of(problems.Count(f => f.Severity == Severity.Warning), "warning")} " +
                     $"and {Of(problems.Count(f => f.Severity == Severity.Suggestion), "suggestion")}";
        return efficiency == 0 ? counts : $"{counts}; {(efficiency == 1 ? "1 way" : $"{efficiency} ways")} to do less work";
    }


    /// <summary>
    /// Text made safe to show: the five characters that mean something in HTML are escaped, and nothing else - the page is
    /// UTF-8, so a · or an é is written as itself.
    /// </summary>
    /// <summary>The page's own anchor for an evidence id: ev-3 for EV-3.</summary>
    private static string Anchor(string id) => id.ToLowerInvariant();

    private static string Text(string text) => new StringBuilder(text)
        .Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;").Replace("\"", "&quot;").Replace("'", "&#39;")
        .ToString();

    /// <summary>
    /// One side of a row of a change: the line's number and the line, marked - or + as well as coloured, so taken out and put in
    /// read apart without the colour - or an empty cell where the other side has a line with no partner.
    /// </summary>
    private static string ChangeCell(ChangeLine? line)
    {
        if (line is null) return "<td class=\"empty\"></td>";

        var (kind, mark) = line.Kind switch
        {
            ChangeKind.Removed => ("removed", "-"),
            ChangeKind.Added => ("added", "+"),
            _ => ("context", " "),
        };

        return $"<td class=\"{kind}\"><span class=\"number\">{line.Number,4} {mark}</span>{Text(line.Text)}</td>";
    }

    /// <summary>
    /// Text written as the findings write it, escaped, with what is between backticks shown as code - when the backticks
    /// pair up, as the window shows them.
    /// </summary>
    internal static string Prose(string text)
    {
        var parts = text.Split('`');
        if (parts.Length % 2 == 0) return Text(text);

        var written = new StringBuilder();
        for (var i = 0; i < parts.Length; i++)
            written.Append(i % 2 == 1 ? $"<code>{Text(parts[i])}</code>" : Text(parts[i]));
        return written.ToString();
    }

    /// <summary>A link, only to a web page: any other kind of address is shown as text, never made something to click.</summary>
    internal static string Link(string text, string address) =>
        Uri.TryCreate(address, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https"
            ? $"<a href=\"{Text(uri.AbsoluteUri)}\" rel=\"noopener noreferrer\">{Prose(text)}</a>"
            : Prose(text);

    private static string Version =>
        typeof(ReportPage).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "";

    /// <summary>
    /// FixFinder's own colours, light and dark, as its window has them - its blue, white and black and blends of them,
    /// with red, amber and green for what an error, a warning and a success are; printed, always light.
    /// </summary>
    private const string Style = """

        :root { color-scheme: light dark; --page: #F3F8FE; --card: #FFFFFF; --subtle: #F7FAFE; --border: #DCE2E9; --text: #060B13;
          --secondary: #49525F; --hint: #747D8A; --accent: #0E6CE9; --error: #D92D20; --error-soft: #FEF3F2; --warning: #C4570B;
          --warning-soft: #FFF5EB; --suggestion: #0E6CE9; --suggestion-soft: #EAF2FD; --success: #12823B; --success-soft: #ECFDF3; }
        @media (prefers-color-scheme: dark) {
          :root { --page: #010409; --card: #10161D; --subtle: #161D27; --border: #252E3B; --text: #F0F4F9; --secondary: #B3B9C0;
            --hint: #868D98; --accent: #5798F0; --error: #FF8A80; --error-soft: #2E1A1C; --warning: #F4B267; --warning-soft: #2C2318;
            --suggestion: #5798F0; --suggestion-soft: #102643; --success: #6FD18F; --success-soft: #16281F; }
        }
        * { box-sizing: border-box; }
        body { margin: 0; background: var(--page); color: var(--text); font: 15px/1.55 "Segoe UI", system-ui, sans-serif; }
        main { max-width: 900px; margin: 0 auto; padding: 32px 20px 48px; }
        h1 { font-size: 28px; margin: 2px 0 4px; word-break: break-word; }
        h2 { font-size: 19px; margin: 0 0 12px; }
        h2 .count { color: var(--hint); font-weight: normal; }
        h3 { font-size: 17px; margin: 6px 0 4px; }
        h4 { font-size: 13px; text-transform: uppercase; letter-spacing: .04em; color: var(--secondary); margin: 16px 0 4px; }
        p { margin: 4px 0; }
        .brand { color: var(--accent); font-weight: 600; margin: 0; }
        .meta, .hint, .intro, .where { color: var(--secondary); }
        .hint { font-size: 13px; }
        section { background: var(--card); border: 1px solid var(--border); border-radius: 10px; padding: 18px 20px; margin: 16px 0; }
        section.findings { background: transparent; border: none; padding: 0; }
        dl { display: grid; grid-template-columns: max-content 1fr; gap: 6px 16px; margin: 0; }
        dt { color: var(--secondary); }
        dd { margin: 0; }
        ul { margin: 6px 0; padding-left: 22px; }
        article { background: var(--card); border: 1px solid var(--border); border-left: 4px solid var(--border); border-radius: 10px;
          padding: 14px 18px; margin: 0 0 14px; break-inside: avoid; }
        article.error { border-left-color: var(--error); }
        article.warning { border-left-color: var(--warning); }
        article.suggestion { border-left-color: var(--suggestion); }
        .tags { font-size: 12.5px; margin: 0; }
        .tag { display: inline-block; padding: 1px 8px; border-radius: 999px; background: var(--subtle); border: 1px solid var(--border); margin-right: 2px; }
        .tag.error { color: var(--error); background: var(--error-soft); }
        .tag.warning { color: var(--warning); background: var(--warning-soft); }
        .heatrow { margin: 4px 0; }
        .heatfile { font-weight: 600; margin-right: 4px; }
        .heat { display: inline-block; padding: 1px 8px; border-radius: 6px; margin: 2px 0; border: 1px solid var(--border); background: var(--subtle); color: var(--secondary); }
        .heat.critical { color: var(--error); background: var(--error-soft); }
        .heat.high { color: var(--warning); background: var(--warning-soft); }
        .heat.standard { color: var(--suggestion); background: var(--suggestion-soft); }
        .heat .beside { font-size: 0.9em; }
        .tag.suggestion { color: var(--suggestion); background: var(--suggestion-soft); }
        .tag.new { color: var(--warning); background: var(--warning-soft); }
        .tag.still { color: var(--secondary); }
        .tag.fixed { color: var(--success); background: var(--success-soft); }
        .streak { color: var(--secondary); font-size: .9em; }
        p.trend { color: var(--secondary); }
        .relation, .found { font-style: italic; color: var(--secondary); }
        .summary { font-weight: 600; }
        details.timeline { margin: 4px 0; }
        ol.path { list-style: none; padding-left: 0; margin: 4px 0 8px; }
        ol.path li { margin: 2px 0; }
        ul.branches { padding-left: 18px; margin: 4px 0 8px; }
        ul.branches li { margin: 2px 0; }
        ol.path li::before { content: "\2192  "; color: var(--secondary); }
        details.timeline summary { cursor: pointer; }
        .label { font-size: 12.5px; color: var(--secondary); margin: 8px 0 2px; }
        h4.part { border-top: 1px solid var(--border); padding-top: 12px; margin-top: 20px; color: var(--accent); }
        .checked { background: var(--success-soft); border: 1px solid var(--border); border-radius: 8px; padding: 7px 10px; margin-top: 12px; }
        code, pre { font-family: "Cascadia Mono", Consolas, monospace; font-size: 13px; }
        code { background: var(--subtle); border-radius: 4px; padding: 0 4px; }
        pre { background: var(--subtle); border: 1px solid var(--border); border-radius: 8px; padding: 10px 12px; overflow-x: auto; white-space: pre-wrap; word-break: break-word; }
        table.change { width: 100%; table-layout: fixed; font-family: "Cascadia Mono", Consolas, monospace; }
        table.change td { white-space: pre-wrap; word-break: break-word; vertical-align: top; }
        table.change td.removed { background: var(--error-soft); }
        table.change td.added { background: var(--success-soft); }
        table.change td.context { color: var(--secondary); }
        table.change .number { display: inline-block; min-width: 4.5em; color: var(--secondary); user-select: none; }
        table { border-collapse: collapse; font-size: 13px; margin: 4px 0; }
        th, td { border: 1px solid var(--border); padding: 3px 10px; text-align: left; }
        tr.failed td { background: var(--error-soft); }
        .steps { list-style: none; padding-left: 4px; }
        .steps .passed { color: var(--success); }
        .steps .failed { color: var(--error); }
        .verified { font-weight: 600; }
        a { color: var(--accent); }
        footer { color: var(--hint); font-size: 13px; margin-top: 24px; }
        @media print {
          :root { color-scheme: light; --page: #FFFFFF; --card: #FFFFFF; --subtle: #F7FAFE; --border: #CDD2DA; --text: #000000; --secondary: #343B46;
            --hint: #585F6A; --accent: #0B51AF; --error: #B42318; --warning: #9A4508; --suggestion: #0B51AF; --success: #0E6B30; }
          main { max-width: none; padding: 0; }
          section, article { break-inside: avoid; }
        }

        """;
}
