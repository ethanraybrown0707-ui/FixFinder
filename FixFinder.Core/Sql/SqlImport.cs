using System.Text;

namespace FixFinder.Core.Sql;

/// <summary>A file of values that a .import line puts into a table.</summary>
/// <param name="From">The script the line is in.</param>
/// <param name="FirstRow">The values on the first line of the file that is read.</param>
/// <param name="IntoATable">The table it goes into, or null where there is none yet and the first line names its columns.</param>
internal sealed record SqlImport(SqlScriptFile From, SqlClientLine Line, string Table, IReadOnlyList<string> FirstRow, SqlRelation? IntoATable)
{
    private const long LargestFile = 2_000_000;

    /// <summary>Whether the first line is the names of the columns, and goes into the table as a row: into one that is there already, every line does.</summary>
    public bool PutsItsHeadingIn => IntoATable is { } table && FirstRow.Take(table.Columns.Count).Select(value => value.Trim()).SequenceEqual(table.Columns.Select(column => column.Name), StringComparer.OrdinalIgnoreCase);

    /// <summary>The file, written as the statements that put its rows into the table, each on the line its row starts on. Null where the line asks for more than is followed here.</summary>
    public static SqlScriptFile? Read(SqlScriptFile from, SqlClientLine line, SqlShellLine command, string separator, SqlCatalog tables)
    {
        var names = new List<string>();
        var skipped = 0;
        for (var at = 0; at < command.Given.Count; at++)
        {
            switch (command.Given[at])
            {
                case "--csv" or "-csv":
                    separator = ",";
                    break;
                case "--skip" or "-skip" when at + 1 < command.Given.Count && int.TryParse(command.Given[at + 1], out skipped):
                    at++;
                    break;
                case "-v" or "--v":
                    break;
                case var option when option.StartsWith('-'):
                    return null;
                case var name:
                    names.Add(name);
                    break;
            }
        }

        if (names is not [var file, var table] || separator.Length != 1 || from.Beside(file) is not { } path || new FileInfo(path).Length > LargestFile) return null;

        var text = File.ReadAllText(path);
        if (text.Contains('\0')) return null;
        var rows = RowsOf(text, separator[0]).Skip(skipped).ToList();
        var known = tables.Find(table);
        if (rows.Count == 0 || known is not null && !(known is { IsTable: true, InFull: true, Columns.Count: > 0 })) return null;

        var columns = known is null ? rows[0].Values.Select(name => name.Length == 0 ? "?" : name).ToList() : [];
        if (columns.Distinct(StringComparer.OrdinalIgnoreCase).Count() < columns.Count) return null;

        var written = new StringBuilder();
        var onLine = 1;
        foreach (var (starts, values) in rows)
        {
            written.Append('\n', starts - onLine);
            var statement = known is null && starts == rows[0].Line
                ? $"CREATE TABLE {Quoted(table, '"')} ({string.Join(", ", columns.Select(name => Quoted(name, '"')))});"
                : $"INSERT INTO {Quoted(table, '"')} VALUES ({string.Join(", ", Enumerable.Range(0, known?.Columns.Count ?? columns.Count).Select(at => at < values.Count ? Quoted(values[at], '\'') : "NULL"))});";
            written.Append(statement);
            onLine = starts + statement.Count(letter => letter == '\n');
        }

        return new SqlScriptFile(path, SqlScript.Read(written.ToString())) { Import = new SqlImport(from, line, table, rows[0].Values, known) };
    }

    private static string Quoted(string text, char quote) => $"{quote}{text.Replace($"{quote}", $"{quote}{quote}", StringComparison.Ordinal)}{quote}";

    /// <summary>The rows of the file, each with the line it starts on. A value in double quotes may hold the separator and go on over a line's end.</summary>
    private static IEnumerable<(int Line, IReadOnlyList<string> Values)> RowsOf(string text, char separator)
    {
        var (at, line) = (0, 1);
        while (at < text.Length)
        {
            var (starts, values, ended) = (line, new List<string>(), false);
            while (!ended)
            {
                var value = new StringBuilder();
                if (at < text.Length && text[at] == '"')
                {
                    for (at++; at < text.Length; at++)
                    {
                        if (text[at] == '"' && at + 1 < text.Length && text[at + 1] == '"') at++;
                        else if (text[at] == '"' && (at + 1 == text.Length || text[at + 1] == separator || text[at + 1] == '\n' || text.AsSpan(at + 1).StartsWith("\r\n"))) break;
                        if (text[at] == '\n') line++;
                        value.Append(text[at]);
                    }

                    at = Math.Min(at + 1, text.Length);
                    if (at < text.Length && text[at] == '\r') at++;
                }
                else
                {
                    for (; at < text.Length && text[at] != separator && text[at] != '\n'; at++) value.Append(text[at]);
                    if (at < text.Length && text[at] == '\n' && value is { Length: > 0 } && value[^1] == '\r') value.Length--;
                }

                values.Add(value.ToString());
                ended = at >= text.Length || text[at] != separator;
                at++;
            }

            line++;
            yield return (starts, values);
        }
    }
}
