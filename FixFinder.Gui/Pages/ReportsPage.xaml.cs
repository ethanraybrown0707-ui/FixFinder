using System.IO;
using System.Windows;
using System.Windows.Controls;
using FixFinder.Core.Engine;

namespace FixFinder.Gui.Pages;

/// <summary>The three forms the report of the program open can be saved in.</summary>
public enum ReportFormat
{
    /// <summary>A web page with everything the report shows.</summary>
    WebPage,

    /// <summary>A PDF of the summary and each finding's cause, fix and code to change.</summary>
    Pdf,

    /// <summary>JSON of what was found and where, for another program to read.</summary>
    Json,
}

/// <summary>
/// Every analysis in the history, two analyses of one program set side by side by the fingerprints each kept, and the report
/// of the program open saved as a web page, a PDF or JSON - or the history itself.
/// </summary>
public partial class ReportsPage : UserControl
{
    private IReadOnlyList<ReportRow> _reports = [];

    /// <summary>Set while the compare boxes are filled, so filling them is not taken for somebody choosing.</summary>
    private bool _filling;

    public ReportsPage()
    {
        InitializeComponent();
    }

    public event Action<ReportRow>? OpenRequested;

    public event Action<ReportFormat>? ExportRequested;

    /// <summary>The report open asked for as plain text, on the clipboard.</summary>
    public event Action? CopyRequested;

    public event Action? ExportHistoryRequested;

    /// <summary>
    /// Lists the analyses, the most recent first; fills the compare boxes with each program analysed more than once; and says
    /// which report the export buttons save - <paramref name="reportOpen"/>, or none.
    /// </summary>
    /// <param name="historyKept">Whether analyses are written to the history, or kept only until Axiom closes.</param>
    public void Show(IReadOnlyList<ReportRow> reports, string? reportOpen, bool historyKept)
    {
        _reports = reports;
        Rows.ItemsSource = reports;
        EmptyText.Visibility = reports.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        KeptText.Text = historyKept
            ? $"The history keeps the last {CheckHistory.MostKept} analyses: their counts and a fingerprint of each finding, never code or findings."
            : "Analyses are not being saved - Settings, Save analysis history - so those of this session are listed only until Axiom closes.";

        _filling = true;
        var chosenProgram = (CompareProjectBox.SelectedItem as ComboBoxItem)?.Tag as string;
        CompareProjectBox.Items.Clear();
        foreach (var program in reports.GroupBy(report => report.Check.File, StringComparer.OrdinalIgnoreCase).Where(checks => checks.Count() >= 2))
        {
            var item = new ComboBoxItem { Content = Path.GetFileName(program.Key), Tag = program.Key, ToolTip = program.Key };
            CompareProjectBox.Items.Add(item);
            if (string.Equals(program.Key, chosenProgram, StringComparison.OrdinalIgnoreCase)) CompareProjectBox.SelectedItem = item;
        }
        if (CompareProjectBox.SelectedIndex < 0 && CompareProjectBox.Items.Count > 0) CompareProjectBox.SelectedIndex = 0;
        _filling = false;

        FillAnalysesToCompare();
        ShowReportOpen(reportOpen);
    }

    /// <summary>Says which report the export buttons save, and turns them off when no report is open.</summary>
    public void ShowReportOpen(string? reportOpen)
    {
        ReportOpenText.Text = reportOpen is null
            ? "No report is open: analyse a program in Analyse, or open one analysed in this session, and its report is the one saved."
            : $"The report open: {reportOpen}.";
        ExportWebPageButton.IsEnabled = ExportPdfButton.IsEnabled = ExportJsonButton.IsEnabled = CopyReportButton.IsEnabled = reportOpen is not null;
    }

    private void CompareProject_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (!_filling && IsInitialized) FillAnalysesToCompare();
    }

    /// <summary>The chosen program's analyses in both boxes: the one before its last as the earlier, and its last as the later.</summary>
    private void FillAnalysesToCompare()
    {
        var program = (CompareProjectBox.SelectedItem as ComboBoxItem)?.Tag as string;
        var analyses = _reports
            .Where(report => string.Equals(report.Check.File, program, StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(report => report.Check.When)
            .ToList();

        EarlierBox.ItemsSource = analyses;
        LaterBox.ItemsSource = analyses;
        EarlierBox.SelectedIndex = analyses.Count >= 2 ? 1 : -1;
        LaterBox.SelectedIndex = analyses.Count >= 2 ? 0 : -1;
        CompareButton.IsEnabled = analyses.Count >= 2;

        ComparisonNumbers.Visibility = Visibility.Collapsed;
        ComparisonText.Text = CompareProjectBox.Items.Count == 0
            ? "Nothing to compare yet: a program analysed twice can be compared here."
            : "";
    }

    private void Compare_Click(object sender, RoutedEventArgs e)
    {
        if (EarlierBox.SelectedItem is not ReportRow first || LaterBox.SelectedItem is not ReportRow second) return;

        if (ReferenceEquals(first, second))
        {
            ComparisonNumbers.Visibility = Visibility.Collapsed;
            ComparisonText.Text = "Choose two different analyses.";
            return;
        }

        var (earlier, later) = first.Check.When <= second.Check.When ? (first.Check, second.Check) : (second.Check, first.Check);
        if (RecordComparison.Of(earlier, later) is not { } comparison)
        {
            ComparisonNumbers.Visibility = Visibility.Collapsed;
            ComparisonText.Text = "One of the two was analysed before Axiom kept a fingerprint of each finding, so their findings cannot be set side by side.";
            return;
        }

        FixedNumber.Text = comparison.Fixed.ToString();
        NewNumber.Text = comparison.New.ToString();
        StillThereNumber.Text = comparison.StillThere.ToString();
        NotLookedForNumber.Text = comparison.NotLookedFor.ToString();
        ComparisonNumbers.Visibility = Visibility.Visible;

        var issuesBefore = earlier.Errors + earlier.Warnings + earlier.Suggestions;
        var issuesAfter = later.Errors + later.Warnings + later.Suggestions;
        var said = $"From {earlier.When.ToLocalTime():d MMM, HH:mm} to {later.When.ToLocalTime():d MMM, HH:mm}: issues {issuesBefore} → {issuesAfter}";
        said += earlier.Health is { } healthBefore && later.Health is { } healthAfter
            ? $", health {healthBefore} → {healthAfter} ({(healthAfter - healthBefore >= 0 ? "+" : "")}{healthAfter - healthBefore})."
            : ". One of the two was analysed before Axiom kept its health score, so no change in health is said.";
        if (comparison.NotLookedFor > 0)
            said += $" {Shown.Counted(comparison.NotLookedFor, "finding", "findings")} only a run finds {(comparison.NotLookedFor == 1 ? "was" : "were")} not looked for, as the later analysis did not run the program.";
        ComparisonText.Text = said;
    }

    private void Open_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is ReportRow row) OpenRequested?.Invoke(row);
    }

    private void Export_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is string formatName && Enum.TryParse<ReportFormat>(formatName, out var format)) ExportRequested?.Invoke(format);
    }

    private void ExportHistory_Click(object sender, RoutedEventArgs e) => ExportHistoryRequested?.Invoke();

    private void CopyReport_Click(object sender, RoutedEventArgs e) => CopyRequested?.Invoke();

    /// <summary>Says on the Copy button, for a moment, that the report is on the clipboard.</summary>
    public void SayCopied()
    {
        var shownBefore = CopyReportButton.Content;
        CopyReportButton.Content = "Copied";
        var showingCopied = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(1.5) };
        showingCopied.Tick += (_, _) =>
        {
            CopyReportButton.Content = shownBefore;
            showingCopied.Stop();
        };
        showingCopied.Start();
    }
}
