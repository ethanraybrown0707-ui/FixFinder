using FixFinder.Core.Sql;

namespace FixFinder.Core.LocalFixes.Rules;

/// <summary>
/// One of the changes that may put right a statement SQLite refused. Whether it does is asked of SQLite before it is offered, on the tables the
/// script had made by then, and again of the whole script once it is made.
/// </summary>
internal sealed class SqlRule(string id, Func<SqlRefused, SqlChange?> change) : ILocalFixRule
{
    public string Id => id;

    public LocalFix? Propose(LocalFixContext context)
    {
        if (context.Error.LanguageId != Parsing.Parsers.SqlErrorParser.Id || context.Frame is not { Line: { } line } frame || context.Read(frame.File) is not { } source || !SqlProgram.IsSql(source.Path)) return null;
        var text = string.Join("\n", source.Lines);
        return SqlRefused.Of(context.Error, source.Path, text, line) is { } refused && change(refused) is { } made ? made.In(refused.Script, source.Path, id) : null;
    }
}

internal static class SqlRules
{
    public static IReadOnlyList<ILocalFixRule> All { get; } = [.. SqlRepairs.All.Select(repair => new SqlRule(repair.Id, repair.Change))];
}
