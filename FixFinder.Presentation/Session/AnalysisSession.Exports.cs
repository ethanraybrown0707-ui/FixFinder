using System.Text;
using System.Text.Json;
using FixFinder.Core;
using FixFinder.Core.Engine;
using FixFinder.Core.Reporting;

namespace FixFinder.Presentation;

/// <summary>The forms the report of the program open can be saved in.</summary>
public enum ReportFormat
{
    /// <summary>A web page with everything the report shows.</summary>
    WebPage,

    /// <summary>A PDF of the summary and each finding's cause, fix and code to change.</summary>
    Pdf,

    /// <summary>JSON of what was found and where, for another program to read.</summary>
    Json,
}

/// <summary>The report of the program open, and the history, saved as files or copied.</summary>
public sealed partial class AnalysisSession
{
    private static readonly UTF8Encoding WithoutMark = new(encoderShouldEmitUTF8Identifier: false);

    /// <summary>Everything the report of the program open says, as it is saved; null where none is open.</summary>
    public ReportPage? ReportToSave()
    {
        if (OpenReport is not { Report: var report } held) return null;
        return new ReportPage
        {
            Program = held.Pasted ? "Pasted code" : Launch?.ShownFile ?? held.File,
            Language = held.LanguageSaid,
            CheckedAt = held.AnalysedAt,
            HowItRan = held.Kind switch
            {
                AnalysisKind.ReadAgainOnSave => "Read again as it was saved, and not compiled or run.",
                AnalysisKind.Quick => "Analysed in Quick mode: the code was read as it was saved, and nothing was built or run.",
                _ => Launch?.Explanation,
            },
            SyntaxSummary = report.SyntaxSummary,
            LogicSummary = report.LogicSummary,
            Notes = [.. SaidOfTheFix, .. held.Notes],
            Tried = report.Tried,
            Recognised = report.Recognised,
            FileMap = report.FileMap,
            RanAgain = report.RanAgain,
            WhatIf = report.WhatIf,
            Proofs = report.Proofs,
            Complexity = report.Complexity,
            Coverage = report.Coverage,
            ReliedOn = report.ReliedOn,
            OftenChanged = report.OftenChanged,
            Criticality = report.Criticality,
            CriticalityOutOf = report.CriticalityOutOf,
            CriticalityByFile = report.CriticalityByFile,
            CriticalityMap = report.CriticalityMap,
            Suspicion = report.Suspicion,
            Escalation = report.Escalation,
            VisualChanges = report.VisualChanges,
            Priority = report.Priority,
            PriorityOutOf = report.PriorityOutOf,
            HistoricalRisk = report.HistoricalRisk,
            Health = held.HealthSaid,
            Findings = held.Findings,
            SinceLastCheck = held.Comparison,
            Recurring = held.Recurring,
            Output = [.. held.Output.Select(row => row.DisplayLine)],
        };
    }

    /// <summary>Saves the report of the program open where the person says: beside the program to begin with, unless it was pasted.</summary>
    public async Task SaveReportAsync(ReportFormat format)
    {
        if (ReportToSave() is not { } page) return;
        var (kind, name) = format switch
        {
            ReportFormat.Pdf => (new FileKind("PDF document", [".pdf"]), page.SuggestedPdfFileName),
            ReportFormat.Json => (new FileKind("JSON", [".json"]), page.SuggestedJsonFileName),
            _ => (new FileKind("Web page", [".html"]), page.SuggestedFileName),
        };
        await SaveAsync("Save the report", name, kind, IsPasted(OpenFile) ? null : Path.GetDirectoryName(OpenFile), () => format switch
        {
            ReportFormat.Pdf => page.ToPdf(),
            ReportFormat.Json => WithoutMark.GetBytes(page.ToJson()),
            _ => WithoutMark.GetBytes(page.ToHtml()),
        });
    }

    /// <summary>Saves the history as Axiom keeps it, as JSON: counts, times and fingerprints, never code.</summary>
    public Task SaveHistoryAsync() =>
        SaveAsync("Save the analysis history", "Axiom history.json", new FileKind("JSON", [".json"]), null, () => WithoutMark.GetBytes(JsonSerializer.Serialize(History, JsonOptions.Default)));

    private async Task SaveAsync(string title, string suggestedName, FileKind kind, string? startIn, Func<byte[]> made)
    {
        if (await _desktop.ChooseWhereToSaveAsync(title, suggestedName, kind, Directory.Exists(startIn) ? startIn : null) is not { } path) return;
        try
        {
            await File.WriteAllBytesAsync(path, made());
            Log($"Saved {path}");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            await _desktop.TellAsync($"It could not be saved there: {ex.Message}");
        }
    }

    /// <summary>The report of the program open as plain text, to paste: its notes and each finding.</summary>
    public string ReportAsText => OpenReport is not { } held ? ""
        : string.Join(Environment.NewLine + Environment.NewLine,
            new[] { $"Axiom report for {NameOf(held.File)} ({held.LanguageSaid})" }.Concat(SaidOfTheFix).Concat(held.Notes)
                .Concat(held.Findings.Select(finding => new FindingRow(finding) { Program = held.File }.AsText())));
}
