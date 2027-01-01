using System.Runtime.CompilerServices;
using FixFinder.Core.LocalFixes;
using FixFinder.Core.Sql;

namespace FixFinder.Core.Logic;

/// <summary>
/// Mistakes in SQL scripts that the database runs without a word: each found in the statement as it is read, with what the script says of its
/// tables, and the rows they hold when SQLite gets to it.
/// </summary>
internal static class SqlLogicPatterns
{
    private static readonly IReadOnlySet<string> Files = CodePattern.Files(".sql");

    private static readonly ConditionalWeakTable<SourceFile, Lazy<(SqlScript Script, IReadOnlyList<SqlClaim> Claims)>> Read = [];

    /// <summary>All the checks look at a script together, as its statements are run once for them, and each says what is its own.</summary>
    private static (SqlScript Script, IReadOnlyList<SqlClaim> Claims) Of(SourceFile source) => Read.GetValue(source, file => new(() =>
    {
        var script = SqlScript.Read(string.Join("\n", file.Lines));
        var program = SqlProgram.Of(new SqlScriptFile(file.Path, script));
        return (script, SqlChecks.Find(program));
    })).Value;

    private sealed class ClaimPattern(string id) : ILogicPattern
    {
        public string Id => id;

        public IReadOnlySet<string> Extensions => Files;

        public IEnumerable<LogicFinding> Find(SourceFile source)
        {
            var (script, claims) = Of(source);
            return claims.Where(claim => claim.Id == id).Select(claim => new LogicFinding(id, script.LineOf(claim.At.Start), claim.Message, claim.Change?.In(script, source.Path, id))
            {
                Severity = claim.Severity, Confidence = claim.Confidence, Kind = claim.Kind,
            });
        }
    }

    public static IReadOnlyList<ILogicPattern> All { get; } = [.. SqlChecks.Ids.Select(id => new ClaimPattern(id))];
}
