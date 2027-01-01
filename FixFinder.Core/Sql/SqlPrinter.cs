using System.Text;

namespace FixFinder.Core.Sql;

/// <summary>Prints rows as SQLite's own shell does: the values with a | between them, or as .mode and .headers ask for.</summary>
internal sealed class SqlPrinter(Action<string> print)
{
    private static readonly HashSet<string> InColumns = new(StringComparer.Ordinal) { "column", "box", "table", "markdown" };

    private readonly List<IReadOnlyList<object?>> _waiting = [];
    private string _mode = "list";
    private bool? _headers;
    private string _separator = "|";
    private string _missing = "";

    /// <summary>The modes that are drawn as they are in the shell. Rows are printed as a list in any other.</summary>
    public static bool Draws(string mode) => mode is "list" or "csv" or "tabs" || InColumns.Contains(mode);

    public void Mode(string mode)
    {
        _mode = Draws(mode) ? mode : "list";
        _separator = _mode switch { "csv" => ",", "tabs" => "\t", _ => "|" };
    }

    public void Headers(bool shown) => _headers = shown;

    public void Separator(string separator) => _separator = separator;

    /// <summary>What is printed for NULL: nothing, unless .nullvalue says.</summary>
    public void NullAs(string shown) => _missing = shown;

    public void Row(IReadOnlyList<string> columns, IReadOnlyList<object?> row)
    {
        if (!InColumns.Contains(_mode))
        {
            if (_waiting.Count == 0 && _headers == true) print(string.Join(_separator, columns.Select(Written)));
            if (_waiting.Count == 0) _waiting.Add([]);
            print(string.Join(_separator, row.Select(value => Written(value as string ?? _missing))));
            return;
        }

        _waiting.Add(row);
    }

    /// <summary>The rows of a statement have all come.</summary>
    public void Done(IReadOnlyList<string> columns)
    {
        if (_waiting.Count > 0 && InColumns.Contains(_mode)) Draw(columns);
        _waiting.Clear();
    }

    private string Written(string value) =>
        _mode == "csv" && value.AsSpan().IndexOfAny(",\"\r\n '") >= 0 ? $"\"{value.Replace("\"", "\"\"")}\"" : value;

    private void Draw(IReadOnlyList<string> columns)
    {
        var rows = _waiting.Select(row => row.Select(value => (value as string ?? _missing).ReplaceLineEndings(" ")).ToList()).ToList();
        var widths = columns.Select((name, at) => Math.Max(WidthOf(name), rows.Max(row => WidthOf(row[at])))).ToList();
        string Line(string left, string dash, string between, string right) => left + string.Join(between, widths.Select(width => new StringBuilder().Insert(0, dash, width + (_mode == "column" ? 0 : 2)).ToString())) + right;
        string Cells(IReadOnlyList<string> values, string edge, bool centred) => _mode == "column"
            ? string.Join("  ", values.Select((value, at) => Padded(value, widths[at], false))).TrimEnd()
            : $"{edge} {string.Join($" {edge} ", values.Select((value, at) => Padded(value, widths[at], centred)))} {edge}";

        var shown = _headers != false;
        switch (_mode)
        {
            case "column":
                if (shown) print(Cells(columns, "", false));
                if (shown) print(Line("", "-", "  ", ""));
                foreach (var row in rows) print(Cells(row, "", false));
                break;
            case "box":
                print(Line("┌", "─", "┬", "┐"));
                print(Cells(columns, "│", true));
                print(Line("├", "─", "┼", "┤"));
                foreach (var row in rows) print(Cells(row, "│", false));
                print(Line("└", "─", "┴", "┘"));
                break;
            case "table":
                print(Line("+", "-", "+", "+"));
                print(Cells(columns, "|", true));
                print(Line("+", "-", "+", "+"));
                foreach (var row in rows) print(Cells(row, "|", false));
                print(Line("+", "-", "+", "+"));
                break;
            case "markdown":
                print(Cells(columns, "|", true));
                print(Line("|", "-", "|", "|"));
                foreach (var row in rows) print(Cells(row, "|", false));
                break;
        }
    }

    private static int WidthOf(string text) => text.EnumerateRunes().Count();

    private static string Padded(string text, int width, bool centred)
    {
        var left = centred ? (width - WidthOf(text)) / 2 : 0;
        return new string(' ', left) + text + new string(' ', width - WidthOf(text) - left);
    }
}
