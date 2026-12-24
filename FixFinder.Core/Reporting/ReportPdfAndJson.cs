using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using FixFinder.Core.Checking;
using FixFinder.Core.Engine;

namespace FixFinder.Core.Reporting;

/// <summary>The report as a PDF to print or hand in, and as JSON for another program to read.</summary>
public sealed partial record ReportPage
{
    /// <summary>A name to save the PDF as: "Marks.java - Axiom report.pdf".</summary>
    public string SuggestedPdfFileName => $"{Program} - Axiom report.pdf";

    /// <summary>A name to save the JSON as: "Marks.java - Axiom report.json".</summary>
    public string SuggestedJsonFileName => $"{Program} - Axiom report.json";

    /// <summary>What the PDF leaves to the web page, said at its end so nobody takes the PDF for the whole report.</summary>
    public const string PdfLeavesOut =
        "This PDF has the summary, and each finding's cause, fix and code to change. The web page report also has the evidence each " +
        "finding rests on, how the value got there, the variable timelines, the step-by-step explanations, the inputs tried and the " +
        "measures of each function.";

    /// <summary>
    /// The report as a PDF: its summary, the comparison with the last check, the notes, each finding's cause, fix and code to
    /// change and why it matters, and what the program printed - ending with what only the web page has.
    /// </summary>
    public byte[] ToPdf() => PlainPdf.Of($"Axiom report - {Program}", PdfParagraphs());

    /// <summary>The paragraphs the PDF is set from, in the order the web page has them.</summary>
    public IReadOnlyList<PdfParagraph> PdfParagraphs()
    {
        var problems = Findings.Where(finding => finding.Kind != FindingKind.Performance).ToList();
        var efficiency = Findings.Where(finding => finding.Kind == FindingKind.Performance).ToList();

        var paragraphs = new List<PdfParagraph>
        {
            new("Axiom report", PdfTextStyle.Note),
            new(Program, PdfTextStyle.Title),
            new($"{Language}  ·  checked {CheckedAt:d MMMM yyyy} at {CheckedAt:HH:mm}", PdfTextStyle.Note),
            new("Summary", PdfTextStyle.Heading),
            new($"Syntax: {SyntaxSummary}", PdfTextStyle.Body),
            new($"Logic: {LogicSummary}", PdfTextStyle.Body),
        };
        if (HowItRan is { Length: > 0 } how) paragraphs.Add(new($"How it was checked: {how}", PdfTextStyle.Body));
        paragraphs.Add(new($"Found: {Counted(problems, efficiency.Count)}", PdfTextStyle.Body));
        if (Health is { } health) paragraphs.Add(new($"Health: {health}", PdfTextStyle.Body));

        if (SinceLastCheck is { } comparison)
        {
            paragraphs.Add(new("Since the last check", PdfTextStyle.Heading));
            paragraphs.Add(new(comparison.Summary(CheckedAt), PdfTextStyle.Body));
            if (comparison.Trend is { } trend) paragraphs.Add(new(trend, PdfTextStyle.Body));
            foreach (var fixedFinding in comparison.Fixed)
                paragraphs.Add(new($"Fixed: {fixedFinding.Title}  ({FindingText.Location(fixedFinding)})", PdfTextStyle.Body, Indent: 1));
        }

        if (Recurring.Count > 0)
        {
            paragraphs.Add(new("What keeps turning up", PdfTextStyle.Heading));
            paragraphs.AddRange(Recurring.Select(said => new PdfParagraph(said, PdfTextStyle.Body)));
        }

        if (Notes.Count > 0)
        {
            paragraphs.Add(new("Notes", PdfTextStyle.Heading));
            paragraphs.AddRange(Notes.Select(note => new PdfParagraph($"• {note}", PdfTextStyle.Body)));
        }

        paragraphs.Add(new($"Problems ({problems.Count})", PdfTextStyle.Heading));
        if (problems.Count == 0) paragraphs.Add(new("No problems found: nothing in the code looks like a mistake.", PdfTextStyle.Body));
        for (var index = 0; index < problems.Count; index++) AddFinding(paragraphs, problems[index], index + 1);

        if (efficiency.Count > 0)
        {
            paragraphs.Add(new($"Efficiency ({efficiency.Count})", PdfTextStyle.Heading));
            paragraphs.Add(new("Ways the program could do less work as its data grows. None of them is a mistake.", PdfTextStyle.Body));
            for (var index = 0; index < efficiency.Count; index++) AddFinding(paragraphs, efficiency[index], index + 1);
        }

        if (Proofs.Count > 0)
        {
            paragraphs.Add(new("Properties checked", PdfTextStyle.Heading));
            paragraphs.Add(new("Each assert in the code, and each property a declared contract states, checked by formal verification. INCONCLUSIVE and UNSUPPORTED are never taken as proven.",
                PdfTextStyle.Body));
            foreach (var proof in Proofs)
            {
                paragraphs.Add(new($"• {proof.Said}", PdfTextStyle.Body));
                foreach (var assumed in proof.Assumptions) paragraphs.Add(new($"Rests on: {assumed}", PdfTextStyle.Body, Indent: 1));
                if (proof.SolversSaid.Length > 0) paragraphs.Add(new($"Solvers: {proof.SolversSaid}", PdfTextStyle.Body, Indent: 1));
            }
        }

        if (Output.Count > 0)
        {
            paragraphs.Add(new("What it printed", PdfTextStyle.Heading));
            paragraphs.AddRange(Output.Take(MostOutputLines).Select(line => new PdfParagraph(line, PdfTextStyle.Code)));
            if (Output.Count > MostOutputLines) paragraphs.Add(new($"The first {MostOutputLines} of the {Output.Count} lines it printed.", PdfTextStyle.Note));
        }

        paragraphs.Add(new($"Made by Axiom {Version}. There is no AI in it: every finding comes from a compiler, a run of the program, a rule or " +
                           "an analysis, as each one says. " + PdfLeavesOut, PdfTextStyle.Note));
        return paragraphs;
    }

    /// <summary>One finding, as the web page's card has it, less what <see cref="PdfLeavesOut"/> says the PDF leaves out.</summary>
    private void AddFinding(List<PdfParagraph> paragraphs, Finding finding, int number)
    {
        paragraphs.Add(new($"{number}. {finding.Title}", PdfTextStyle.Subheading));

        var tags = $"{finding.Severity}  ·  {Evidence.Labelled(finding)}  ·  {FindingText.Kind(finding)}  ·  {FindingText.Location(finding)}";
        if (SinceLastCheck?.StatusOf(finding) is { } status) tags += status == Engine.SinceLastCheck.New ? "  ·  New since the last check" : "  ·  Still there";
        paragraphs.Add(new(tags, PdfTextStyle.Note));

        if (FindingLayout.Summary(finding) is { } summary) paragraphs.Add(new(summary, PdfTextStyle.Body, Indent: 1));

        AddPart(paragraphs, "Cause", FindingLayout.Cause(finding));
        AddPart(paragraphs, "Most likely fix", FindingLayout.MostLikelyFix(finding));
        if (FindingLayout.FixConfidence(finding) is { } certainty)
            paragraphs.Add(new($"Fix confidence: {certainty.Level}. {certainty.Because}", PdfTextStyle.Note, Indent: 1));

        if (finding.Change is { Lines.Count: > 0 } change)
        {
            paragraphs.Add(new($"Exact code to change  ·  {change.Summary}", PdfTextStyle.Label, Indent: 1));
            if (finding.Fix is { } fix && fix.Title.Length > 0) paragraphs.Add(new(fix.Title, PdfTextStyle.Body, Indent: 1));
            paragraphs.AddRange(change.Lines.Select(line => new PdfParagraph($"{line.Number,4} {MarkOf(line.Kind)} {line.Text}", PdfTextStyle.Code, Indent: 1)));
        }

        if (finding.CorrectedExample.Trim().Length > 0)
        {
            paragraphs.Add(new(finding.ExampleIsFromYourCode ? "Corrected code, from your file" : "An example of corrected code", PdfTextStyle.Label, Indent: 1));
            paragraphs.AddRange(finding.CorrectedExample.TrimEnd().Replace("\r\n", "\n").Split('\n').Select(line => new PdfParagraph(line, PdfTextStyle.Code, Indent: 1)));
        }

        if (FindingText.WhatTheFixBrings(finding) is { Count: > 0 } brought)
        {
            paragraphs.Add(new("What the fix brings", PdfTextStyle.Label, Indent: 1));
            paragraphs.AddRange(brought.Select(broughtSaid => new PdfParagraph(broughtSaid, PdfTextStyle.Body, Indent: 1)));
        }

        if (FindingText.Origin(finding) is { } origin)
            AddPart(paragraphs, "Where this fix came from", finding.CameFrom is { HasLink: true, Url: { } url } ? $"{origin} - {url}" : origin);

        if (FindingLayout.FixStatus(finding) is { } fixStatus)
        {
            paragraphs.Add(new("How this fix was checked", PdfTextStyle.Label, Indent: 1));
            paragraphs.Add(new(fixStatus, PdfTextStyle.Body, Indent: 1));
            paragraphs.AddRange(FindingLayout.HowTheFixWasChecked(finding).Select(stage => new PdfParagraph($"{FindingText.Mark(stage.Mark)} {stage.Text}", PdfTextStyle.Body, Indent: 1)));
        }

        if (FindingLayout.FixAssumptions(finding) is { Count: > 0 } assumptions)
        {
            paragraphs.Add(new("What this fix assumes", PdfTextStyle.Label, Indent: 1));
            paragraphs.AddRange(assumptions.Select(assumption => new PdfParagraph(assumption, PdfTextStyle.Body, Indent: 1)));
        }

        if (FindingLayout.OtherFixesConsidered(finding) is { Count: > 0 } others)
        {
            paragraphs.Add(new("Other fixes considered", PdfTextStyle.Label, Indent: 1));
            paragraphs.AddRange(others.Select(other => new PdfParagraph(other, PdfTextStyle.Body, Indent: 1)));
        }

        AddPart(paragraphs, "Why it matters", finding.WhyItMatters);
    }

    /// <summary>A part of a finding under its name, a paragraph for each the text has - or nothing, when it has no text.</summary>
    private static void AddPart(List<PdfParagraph> paragraphs, string name, string text)
    {
        if (text.Trim().Length == 0) return;

        paragraphs.Add(new(name, PdfTextStyle.Label, Indent: 1));
        foreach (var paragraph in text.Replace("\r\n", "\n").Split("\n\n", StringSplitOptions.RemoveEmptyEntries))
            paragraphs.Add(new(paragraph, PdfTextStyle.Body, Indent: 1));
    }

    /// <summary>How a line of a change is marked, so taken out and put in read apart without colour: - and +.</summary>
    private static char MarkOf(ChangeKind kind) => kind switch
    {
        ChangeKind.Removed => '-',
        ChangeKind.Added => '+',
        _ => ' ',
    };

    /// <summary>
    /// The report as JSON: what was checked and how, what was found, the comparison with the last check, and each finding
    /// with its place, cause, fix, code to change and where the fix came from - for another program to read.
    /// </summary>
    public string ToJson()
    {
        var problems = Findings.Where(finding => finding.Kind != FindingKind.Performance).ToList();

        using var stream = new MemoryStream();
        using (var json = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping }))
        {
            json.WriteStartObject();
            json.WriteString("program", Program);
            json.WriteString("language", Language);
            json.WriteString("checkedAt", CheckedAt);
            json.WriteString("madeBy", $"Axiom {Version}");
            WriteWhenGiven(json, "howItWasChecked", HowItRan);
            json.WriteString("syntax", SyntaxSummary);
            json.WriteString("logic", LogicSummary);
            WriteWhenGiven(json, "health", Health);

            json.WriteStartObject("found");
            json.WriteNumber("errors", problems.Count(finding => finding.Severity == Severity.Error));
            json.WriteNumber("warnings", problems.Count(finding => finding.Severity == Severity.Warning));
            json.WriteNumber("suggestions", problems.Count(finding => finding.Severity == Severity.Suggestion));
            json.WriteNumber("efficiency", Findings.Count - problems.Count);
            json.WriteEndObject();

            if (SinceLastCheck is { } comparison)
            {
                json.WriteStartObject("sinceLastCheck");
                json.WriteString("summary", comparison.Summary(CheckedAt));
                WriteWhenGiven(json, "trend", comparison.Trend);
                json.WriteStartArray("fixed");
                foreach (var fixedFinding in comparison.Fixed)
                {
                    json.WriteStartObject();
                    json.WriteString("title", fixedFinding.Title);
                    json.WriteString("location", FindingText.Location(fixedFinding));
                    json.WriteEndObject();
                }
                json.WriteEndArray();
                json.WriteEndObject();
            }

            json.WriteStartArray("notes");
            foreach (var note in Notes) json.WriteStringValue(note);
            json.WriteEndArray();

            json.WriteStartArray("findings");
            foreach (var finding in Findings) WriteFinding(json, finding);
            json.WriteEndArray();

            json.WriteStartArray("properties");
            foreach (var proof in Proofs)
            {
                json.WriteStartObject();
                json.WriteString("outcome", proof.OutcomeWord);
                json.WriteString("kind", proof.Kind.ToString());
                json.WriteString("function", proof.Function);
                json.WriteString("file", proof.Span.File);
                json.WriteNumber("line", proof.Span.Line);
                json.WriteString("property", proof.Written);
                json.WriteString("declaredBy", proof.DeclaredBy);
                json.WriteString("explained", proof.Explained);
                if (proof.Counterexample is { } counterexample) json.WriteString("counterexample", counterexample.ToString());
                json.WriteStartArray("way");
                foreach (var step in proof.Way) json.WriteStringValue(step);
                json.WriteEndArray();
                json.WriteStartArray("restsOn");
                foreach (var assumed in proof.Assumptions) json.WriteStringValue(assumed);
                json.WriteEndArray();
                json.WriteString("solvers", proof.SolversSaid);
                json.WriteNumber("questionsAsked", proof.QuestionsAsked);
                json.WriteStartArray("smtLib");
                foreach (var question in proof.Questions) json.WriteStringValue(question);
                json.WriteEndArray();
                json.WriteEndObject();
            }
            json.WriteEndArray();

            json.WriteStartArray("output");
            foreach (var line in Output.Take(MostOutputLines)) json.WriteStringValue(line);
            json.WriteEndArray();
            json.WriteBoolean("outputCut", Output.Count > MostOutputLines);

            json.WriteEndObject();
        }

        return Encoding.UTF8.GetString(stream.ToArray());
    }

    private void WriteFinding(Utf8JsonWriter json, Finding finding)
    {
        json.WriteStartObject();
        json.WriteString("id", finding.Id);
        json.WriteString("title", finding.Title);
        json.WriteString("severity", finding.Severity.ToString());
        json.WriteString("confidence", finding.Confidence.ToString());
        json.WriteString("kind", FindingText.Kind(finding));
        json.WriteString("file", finding.InNotebook?.Notebook ?? finding.File);
        if ((finding.InNotebook?.Line ?? finding.Line) is { } line) json.WriteNumber("line", line);
        else json.WriteNull("line");
        json.WriteString("location", FindingText.Location(finding));
        WriteWhenGiven(json, "rule", finding.RuleId.Length > 0 ? finding.RuleId : null);
        if (SinceLastCheck?.StatusOf(finding) is { } status) json.WriteString("sinceLastCheck", status == Engine.SinceLastCheck.New ? "new" : "still there");
        json.WriteString("cause", FindingLayout.Cause(finding));
        WriteWhenGiven(json, "demonstrated", FindingText.Demonstrated(finding));
        if (finding.Schedule is { Count: > 0 } schedule)
        {
            json.WriteStartArray("schedule");
            foreach (var step in schedule) json.WriteStringValue(step);
            json.WriteEndArray();
        }
        json.WriteString("mostLikelyFix", FindingLayout.MostLikelyFix(finding));
        json.WriteString("whyItMatters", finding.WhyItMatters);

        if (finding.Change is { Lines.Count: > 0 } change)
        {
            json.WriteStartObject("codeToChange");
            json.WriteString("summary", change.Summary);
            json.WriteStartArray("lines");
            foreach (var changed in change.Lines)
            {
                json.WriteStartObject();
                json.WriteNumber("number", changed.Number);
                json.WriteString("change", changed.Kind switch { ChangeKind.Removed => "removed", ChangeKind.Added => "added", _ => "unchanged" });
                json.WriteString("text", changed.Text);
                json.WriteEndObject();
            }
            json.WriteEndArray();
            json.WriteEndObject();
        }

        WriteWhenGiven(json, "correctedExample", finding.CorrectedExample.Trim().Length > 0 ? finding.CorrectedExample : null);
        if (finding.FixImpact is { } impact) WriteFixImpact(json, impact);

        if (FindingText.Origin(finding) is { } origin)
        {
            json.WriteStartObject("fixCameFrom");
            json.WriteString("said", origin);
            WriteWhenGiven(json, "url", finding.CameFrom is { HasLink: true, Url: { } url } ? url : null);
            json.WriteEndObject();
        }

        if (finding.Precise is { } precise) WritePreciseFix(json, precise);

        json.WriteEndObject();
    }

    /// <summary>What the fix engine found for a finding, as the saved report's JSON says it, for the command line's JSON to hold as it is.</summary>
    public static JsonElement PreciseFixElement(PreciseFixes.PreciseFix precise)
    {
        using var buffer = new MemoryStream();
        using (var json = new Utf8JsonWriter(buffer))
        {
            json.WriteStartObject();
            WritePreciseFix(json, precise);
            json.WriteEndObject();
        }

        using var written = JsonDocument.Parse(buffer.ToArray());
        return written.RootElement.GetProperty("fixEngine").Clone();
    }

    /// <summary>
    /// What the fix engine found for a finding: what found it and its stable id, and every fix considered - the best first - with
    /// what proposed it, its status and why, what it assumes, its exact changes and every stage that checked it.
    /// </summary>
    private static void WritePreciseFix(Utf8JsonWriter json, PreciseFixes.PreciseFix precise)
    {
        json.WriteStartObject("fixEngine");
        json.WriteString("stableId", precise.Request.StableId);
        json.WriteString("foundBy", precise.Evidence.SourceSaid);
        json.WriteString("examined", precise.Evidence.Examined);
        json.WriteStartArray("candidates");
        foreach (var candidate in precise.Candidates)
        {
            json.WriteStartObject();
            json.WriteString("id", candidate.Candidate.CandidateId);
            json.WriteString("title", candidate.Candidate.Title);
            json.WriteString("rule", candidate.Candidate.RuleId);
            json.WriteString("proposedBy", candidate.Candidate.GeneratorSaid);
            json.WriteBoolean("findingsOwnFix", candidate.IsTheFindingsOwn);
            json.WriteString("status", candidate.StatusSaid);
            json.WriteString("because", candidate.StatusBecause);
            json.WriteStartArray("assumptions");
            foreach (var assumption in candidate.Candidate.Assumptions) json.WriteStringValue(assumption);
            json.WriteEndArray();
            if (candidate.Candidate.Patch is { } patch)
            {
                json.WriteStartArray("edits");
                foreach (var edit in patch.Edits)
                {
                    json.WriteStartObject();
                    json.WriteString("file", edit.FilePath);
                    json.WriteNumber("startOffset", edit.StartOffset);
                    json.WriteNumber("endOffset", edit.EndOffset);
                    json.WriteString("expectedOriginalText", edit.ExpectedOriginalText);
                    json.WriteString("replacementText", edit.ReplacementText);
                    json.WriteEndObject();
                }
                json.WriteEndArray();
                json.WriteString("madeBy", patch.MadeBy);
            }

            json.WriteStartArray("stages");
            foreach (var stage in candidate.Verification.Stages)
            {
                json.WriteStartObject();
                json.WriteString("stage", PreciseFixes.Verification.FixVerificationRecord.Named(stage.Stage));
                json.WriteString("status", PreciseFixes.Verification.FixVerificationRecord.Said(stage.Status));
                json.WriteString("detail", stage.Detail);
                json.WriteEndObject();
            }
            json.WriteEndArray();
            json.WriteEndObject();
        }
        json.WriteEndArray();
        json.WriteEndObject();
    }

    /// <summary>
    /// What a finding's fix was measured to bring, made in a copy and its file read again: the problems found then and not
    /// before, by check, line with the fix made and what each says, and each function whose complexity it changes.
    /// </summary>
    private static void WriteFixImpact(Utf8JsonWriter json, FixImpact impact)
    {
        json.WriteStartObject("fixBrings");
        json.WriteBoolean("readsLessWell", impact.ReadsLessWell);
        json.WriteStartArray("problems");
        foreach (var problem in impact.Brought)
        {
            json.WriteStartObject();
            json.WriteString("rule", problem.RuleId);
            json.WriteNumber("lineWithTheFix", problem.Line);
            json.WriteString("said", problem.Said);
            json.WriteEndObject();
        }
        json.WriteEndArray();

        json.WriteBoolean("complexityCompared", impact.ComplexityMeasured);
        json.WriteStartArray("complexityChanged");
        foreach (var change in impact.ComplexityChanged)
        {
            json.WriteStartObject();
            json.WriteString("function", change.Function.Trim('`'));
            json.WriteNumber("asItIs", change.AsItIs);
            json.WriteNumber("withTheFix", change.WithTheFix);
            json.WriteEndObject();
        }
        json.WriteEndArray();
        json.WriteEndObject();
    }

    /// <summary>Writes a property only when it has a value, so a report reads the same as the web page: nothing is said that was not found.</summary>
    private static void WriteWhenGiven(Utf8JsonWriter json, string name, string? value)
    {
        if (value is not null) json.WriteString(name, value);
    }
}
