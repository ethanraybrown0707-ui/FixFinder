using System.Text;
using System.Text.Json;

namespace FixFinder.Core.Checking;

/// <summary>How findings are written for another program to read.</summary>
public enum DiagnosticFormat
{
    /// <summary>
    /// <c>file(line): error CODE: message</c> - what MSBuild writes, and what Visual Studio, Rider and VS Code's built-in
    /// $msCompile matcher all read into their list of problems.
    /// </summary>
    MsBuild,

    /// <summary><c>file:line:column: error: message</c> - what gcc writes, and what most other tools expect.</summary>
    Gcc,

    /// <summary>Everything a finding says, for a tool that wants more than a line.</summary>
    Json,
}

/// <summary>
/// Findings as the lines an editor reads compiler output from, so FixFinder shows up in the list of problems of
/// whatever editor somebody uses, with a click taking them to the line.
/// </summary>
/// <remarks>
/// This is how every linter reaches every editor: not a plugin for each one, but output in a form they already
/// understand. Editors read it line by line with a pattern, so each finding is exactly one line - an explanation that
/// runs over several would be cut off at the first break - and the path is absolute, so the editor can open it from
/// wherever it was started.
/// </remarks>
public static class DiagnosticLines
{
    /// <summary>
    /// A short code for a rule, of the form MSBuild uses: letters then digits. Worked out from the rule's own name, so the
    /// same rule has the same code in every run and every version, and the full name is given in the message as well.
    /// </summary>
    public static string Code(string ruleId)
    {
        // FNV-1a over the name. string.GetHashCode is different in every process, which would give a rule a new code
        // each time FixFinder ran.
        var hash = 2166136261u;
        foreach (var b in Encoding.UTF8.GetBytes(ruleId))
        {
            hash ^= b;
            hash *= 16777619u;
        }

        return $"FF{1000 + hash % 9000}";
    }

    /// <summary>One finding as one line.</summary>
    public static string Line(Finding finding, DiagnosticFormat format)
    {
        var title = finding.Title.TrimEnd();
        var joined = title.Length > 0 && title[^1] is '.' or '!' or '?' or ':' ? $"{title} " : $"{title}. ";
        var rule = finding.RuleId.Length > 0 ? $" [{finding.RuleId}]" : "";

        // An editor goes to a line of the file it is given; a notebook's is a line of its JSON, not of its code, so the
        // notebook's cell and line are said in the message, and the editor is sent to the notebook's top.
        var (file, line, cell) = finding.InNotebook is { } place
            ? (place.Notebook, 1, $"Cell {place.Cell}, line {place.Line}: ")
            : (finding.File, finding.Line ?? 1, "");
        // What happened in this program, not what the mistake is in general: an editor's list of problems has one line for it.
        var message = OneLine(cell + joined + Reporting.FindingLayout.Cause(finding));

        return format switch
        {
            DiagnosticFormat.Gcc => $"{file}:{line}:1: {GccSeverity(finding.Severity)}: {message}{rule}",
            _ => $"{file}({line}): {MsBuildSeverity(finding.Severity)} {Code(finding.RuleId)}: {message}{rule}",
        };
    }

    /// <summary>
    /// Every finding, with everything it says, as JSON - and, given the check's evidence register, the evidence each rests
    /// on, under the ids the command line lists it by.
    /// </summary>
    public static string Json(IEnumerable<Finding> findings, EvidenceRegister? register = null)
    {
        // Each finding's steps quote the code on its line: its file is read once for them all, not once for each finding.
        var filesRead = new LocalFixes.FilesReadOnce();

        return JsonSerializer.Serialize(findings.Select(finding =>
        {
            var further = Teaching.FurtherExplanation.For(finding, filesRead);

            return new
            {
                file = finding.InNotebook?.Notebook ?? finding.File,
                line = finding.InNotebook?.Line ?? finding.Line,
                cell = finding.InNotebook?.Cell,
                severity = finding.Severity.ToString().ToLowerInvariant(),
                confidence = finding.Confidence.ToString().ToLowerInvariant(),
                confidenceSource = Evidence.Source(finding),
                kind = finding.Kind.ToString().ToLowerInvariant(),
                rule = finding.RuleId,
                code = Code(finding.RuleId),
                title = finding.Title,
                summary = Reporting.FindingLayout.Summary(finding),
                cause = Reporting.FindingLayout.Cause(finding),
                mostLikelyFix = Reporting.FindingLayout.MostLikelyFix(finding),
                fixConfidence = Reporting.FindingLayout.FixConfidence(finding) is { } certainty
                    ? new { level = certainty.Level.ToString().ToLowerInvariant(), because = certainty.Because }
                    : null,
                whyFixFinderThinksThis = Reporting.FindingLayout.WhyItThinksThis(finding)
                    .Select(reason => new { mark = reason.Mark.ToString().ToLowerInvariant(), said = reason.Text }),
                rootCause = finding.RootCause is { } root
                    ? new
                    {
                        name = root.Name, value = root.Value, crashLine = root.CrashLine, introducedLine = root.IntroducedLine, introducedCode = root.IntroducedCode,
                        path = root.Path.Select(step => new { depth = step.Depth, function = step.Function, line = step.Line, happened = step.Happened }),
                    }
                    : null,
                howItGotThere = Reporting.FindingLayout.Path(finding)
                    .Select(step => new { depth = step.Depth, function = step.Function, file = step.File, line = step.Line, happened = step.Happened }),
                whyThisLineRan = finding.Branches.Select(branch => new
                {
                    line = branch.Line, code = branch.Code, kind = branch.Kind.ToString().ToLowerInvariant(), wasTrue = branch.WasTrue,
                    values = branch.Values.Select(value => new { name = value.Name, value = value.Value }),
                }),
                timeline = finding.Timeline.Select(variable => new
                {
                    name = variable.Name,
                    cut = variable.Cut,
                    values = variable.Changes.Select(change => new { line = change.Line, calledFrom = change.CalledFrom, value = change.Value }),
                }),
                learnMore = Reporting.FindingLayout.LearnMore(finding),
                explanation = finding.Explanation,
                whyItMatters = finding.WhyItMatters,
                suggestedFix = finding.SuggestedFix,
                steps = further.Steps,
                reproduce = further.Reproduce,
                message = further.Message?.Message,
                howToReadMessage = further.Message?.HowToRead,
                words = further.Words.Select(word => new { word = word.Word, meaning = word.Meaning }),
                nextTime = further.NextTime,
                verified = finding.Verified.Summary,
                cwe = finding.Weakness is { } weakness ? $"CWE-{weakness.Id}" : null,
                restsOn = register is null ? null : Reporting.FindingText.RestsOn(register, finding),
                evidence = register?.CitedBy(finding).Select(seen => new { id = seen.Id, source = seen.Source, said = seen.Said, against = seen.Against }),
                fixEngine = finding.Precise is { } precise ? Reporting.ReportPage.PreciseFixElement(precise) : (JsonElement?)null,
            };
        }), Engine.JsonOptions.Default);
    }

    /// <summary>
    /// A suggestion is information, not a problem, and MSBuild has a word for that. gcc does not - it has only warning
    /// and error - so there a suggestion is a note, which editors show beside the output but not as a problem.
    /// </summary>
    private static string MsBuildSeverity(Severity severity) => severity switch
    {
        Severity.Error => "error",
        Severity.Warning => "warning",
        _ => "info",
    };

    private static string GccSeverity(Severity severity) => severity switch
    {
        Severity.Error => "error",
        Severity.Warning => "warning",
        _ => "note",
    };

    /// <summary>Everything on one line, with the backticks that mark code in the window taken off.</summary>
    private static string OneLine(string text) =>
        string.Join(" ", text.Replace('`', '\'').Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries).Select(part => part.Trim()));
}
