using System.Text.RegularExpressions;

namespace FixFinder.Core.Sql;

/// <summary>
/// The statements of some scripts in the order SQLite's shell comes to them: those of a script that a .read line names, and the rows of a
/// file that a .import line does, come after that line, and nothing comes after .quit.
/// </summary>
internal sealed partial class SqlRunOrder
{
    private const int MostReadInsideOneAnother = 8;

    private readonly List<(SqlScriptFile File, SqlStatement Statement)> _all = [];
    private readonly SqlCatalog _tables = new(SqlDialect.Any);
    private string _separator = "|";

    /// <summary>A statement that opens a database file or writes one.</summary>
    [GeneratedRegex(@"^(?:ATTACH\s+(?:DATABASE\s+)?(?!(?:''|':memory:')\s+AS\b)|VACUUM\b.*\bINTO\b)", RegexOptions.IgnoreCase | RegexOptions.Singleline)]
    private static partial Regex ReachesAFile();

    public IReadOnlyList<(SqlScriptFile File, SqlStatement Statement)> All => _all;

    /// <summary>Why a line that what comes after it may need is not followed, or null where there is none.</summary>
    public string? NotFollowed { get; private set; }

    public static SqlRunOrder Of(IEnumerable<SqlScriptFile> files)
    {
        var order = new SqlRunOrder();
        foreach (var file in files)
        {
            order._separator = "|";
            order.Add(file, inside: 0);
        }

        return order;
    }

    private void Add(SqlScriptFile file, int inside)
    {
        foreach (var statement in file.Script.Statements)
        {
            _all.Add((file, statement));
            if (statement is SqlOtherStatement or SqlUnread && ReachesAFile().IsMatch(file.Script.Written(statement.Span)))
                NotFollowed ??= $"Line {file.Script.LineOf(statement.Span.Start)} of {file.Name} is for a database file on the disk, and Axiom runs a script only in an empty database of its own.";
            if (statement is not SqlClientLine line) _tables.Apply(statement);
            else if (SqlShellLine.Of(line) is { } command && !Follow(file, line, command, inside)) return;
        }
    }

    /// <returns>Whether the script goes on after the line.</returns>
    private bool Follow(SqlScriptFile file, SqlClientLine line, SqlShellLine command, int inside)
    {
        switch (command.Command)
        {
            case "quit" or "exit":
                return false;
            case "mode" when command.Given is ["csv" or "tabs" or "list" or "ascii", ..]:
                _separator = command.Given[0] switch { "csv" => ",", "tabs" => "\t", "list" => "|", _ => "" };
                break;
            case "separator" when command.Given is [var separator, ..]:
                _separator = separator;
                break;
            case "read" when command.Given is [var name] && inside < MostReadInsideOneAnother && file.Beside(name) is { } path && SqlProgram.Read(path) is { } read:
                Add(read, inside + 1);
                break;
            case "import" when file.Path.Length > 0 && SqlImport.Read(file, line, command, _separator, _tables) is { } import:
                Add(import, inside + 1);
                break;
            case "read" or "import":
                NotFollowed ??= command.Given.FirstOrDefault(given => !given.StartsWith('-')) is { } missing && !missing.StartsWith('|') && !missing.StartsWith("<<", StringComparison.Ordinal) && file.Path.Length > 0 && file.Beside(missing) is null
                    ? $"Line {file.Script.LineOf(line.Span.Start)} of {file.Name} reads {missing}, and there is no such file beside it."
                    : NotOneOfThose(file, line);
                break;

            // A database file that is not there yet is an empty one, and that is what a script runs in here.
            case "open" when _all.All(each => each.Statement is SqlClientLine) && command.Given.Where(given => !given.StartsWith('-')).All(given => given.Length == 0 || given == ":memory:" || file.Path.Length > 0 && file.Beside(given) is null):
                break;
            case "open" or "restore" or "recover" or "load" or "parameter":
                NotFollowed ??= NotOneOfThose(file, line);
                break;
        }

        return true;
    }

    private static string NotOneOfThose(SqlScriptFile file, SqlClientLine line) =>
        $"Line {file.Script.LineOf(line.Span.Start)} of {file.Name}, {line.Written.Trim()}, is for SQLite's own shell. Axiom does not follow it, and what comes after it may need what it does.";
}
