using System.Text;
using System.Text.RegularExpressions;

namespace FixFinder.Core.Sql;

/// <summary>
/// What SQLite's own shell has and the SQLite that is a part of Windows was built without. A script that uses it has no mistake. The maths
/// functions are given to each database here, with what SQLite's own source has them do, and the others are said to be missing.
/// </summary>
internal static partial class SqliteExtras
{
    private const int Utf8 = 1;
    private const int GivesTheSameEachTime = 0x800;
    private const int SafeInAnyPlace = 0x200000;

    private static readonly Dictionary<string, Func<double, double>> OfOneNumber = new(StringComparer.Ordinal)
    {
        ["exp"] = Math.Exp, ["sqrt"] = Math.Sqrt, ["radians"] = degrees => degrees * (Math.PI / 180), ["degrees"] = radians => radians * (180 / Math.PI),
        ["sin"] = Math.Sin, ["cos"] = Math.Cos, ["tan"] = Math.Tan, ["asin"] = Math.Asin, ["acos"] = Math.Acos, ["atan"] = Math.Atan,
        ["sinh"] = Math.Sinh, ["cosh"] = Math.Cosh, ["tanh"] = Math.Tanh, ["asinh"] = Math.Asinh, ["acosh"] = Math.Acosh, ["atanh"] = Math.Atanh,
    };

    private static readonly Dictionary<string, Func<double, double>> ToAWholeNumber = new(StringComparer.Ordinal) { ["ceil"] = Math.Ceiling, ["ceiling"] = Math.Ceiling, ["floor"] = Math.Floor, ["trunc"] = Math.Truncate };

    private static readonly Dictionary<string, Func<double, double>> Logarithms = new(StringComparer.Ordinal) { ["ln"] = Math.Log, ["log"] = Math.Log10, ["log10"] = Math.Log10, ["log2"] = Math.Log2 };

    private static readonly Dictionary<string, Func<double, double, double>> OfTwoNumbers = new(StringComparer.Ordinal)
    {
        ["pow"] = Math.Pow, ["power"] = Math.Pow, ["mod"] = (number, divisor) => number % divisor, ["atan2"] = Math.Atan2,
    };

    /// <summary>Kept for as long as the program runs, as SQLite calls them whenever a script does.</summary>
    private static readonly IReadOnlyList<(string Name, int Takes, SqliteLibrary.Function Function)> Maths =
    [
        ("pi", 0, (answer, _, _) => SqliteLibrary.GiveReal(answer, Math.PI)),
        .. OfOneNumber.Select(each => (each.Key, 1, Given(1, (answer, values) => SqliteLibrary.GiveReal(answer, each.Value(Number(values, 0)))))),
        .. OfTwoNumbers.Select(each => (each.Key, 2, Given(2, (answer, values) => SqliteLibrary.GiveReal(answer, each.Value(Number(values, 0), Number(values, 1)))))),
        .. ToAWholeNumber.Select(each => (each.Key, 1, Given(1, (answer, values) =>
        {
            if (TypeOf(values, 0) == SqliteLibrary.TypeInteger) SqliteLibrary.GiveInteger(answer, SqliteLibrary.ValueInteger(At(values, 0)));
            else SqliteLibrary.GiveReal(answer, each.Value(Number(values, 0)));
        }))),
        .. Logarithms.Select(each => (each.Key, 1, Given(1, (answer, values) =>
        {
            if (Number(values, 0) > 0) SqliteLibrary.GiveReal(answer, each.Value(Number(values, 0)));
        }))),
        ("log", 2, Given(2, (answer, values) =>
        {
            if (Number(values, 0) > 0 && Math.Log(Number(values, 0)) is var below and not 0 && Number(values, 1) > 0) SqliteLibrary.GiveReal(answer, Math.Log(Number(values, 1)) / below);
        })),
    ];

    /// <summary>A function that gives NULL unless each value it is given is a number.</summary>
    private static SqliteLibrary.Function Given(int count, Action<nint, nint> function) => (answer, _, values) =>
    {
        if (Enumerable.Range(0, count).All(at => TypeOf(values, at) is SqliteLibrary.TypeInteger or SqliteLibrary.TypeReal)) function(answer, values);
    };

    private static nint At(nint values, int at) => System.Runtime.InteropServices.Marshal.ReadIntPtr(values, at * nint.Size);

    private static int TypeOf(nint values, int at) => SqliteLibrary.NumberType(At(values, at));

    private static double Number(nint values, int at) => SqliteLibrary.ValueReal(At(values, at));

    /// <summary>Gives a database the maths functions, where it has none.</summary>
    public static void AddMaths(nint database)
    {
        foreach (var (name, takes, function) in Maths) SqliteLibrary.AddFunction(database, [.. Encoding.ASCII.GetBytes(name), 0], takes, Utf8 | GivesTheSameEachTime | SafeInAnyPlace, 0, function, 0, 0);
    }

    /// <summary>By the source of the shell and of the extensions it is built with, and the functions SQLite's manual says it has only when it is built to.</summary>
    private static readonly HashSet<string> Missing = new(StringComparer.OrdinalIgnoreCase)
    {
        "median", "percentile", "percentile_cont", "percentile_disc", "regexp", "regexpi", "regexp_bytecode", "generate_series", "soundex", "sqlite_offset", "load_extension",
        "decimal", "decimal_add", "decimal_sub", "decimal_mul", "decimal_cmp", "decimal_sum", "decimal_exp", "decimal_pow2", "base64", "base85", "is_base85", "sha1", "sha1b", "sha1_query", "sha3", "sha3_agg", "sha3_query",
        "ieee754", "ieee754_mantissa", "ieee754_exponent", "ieee754_to_blob", "ieee754_from_blob", "ieee754_to_int", "ieee754_from_int", "ieee754_inc", "strtod", "dtostr", "stmtrand", "strdup", "uint", "usleep",
        "readfile", "writefile", "lsmode", "realpath", "fsdir", "zipfile", "completion", "tryeval", "edit",
    };

    /// <summary>The functions SQLite has now and had not in 3.28, of 2019, by asking both: Windows 10 has one nearly as old.</summary>
    private static readonly HashSet<string> Later = new(StringComparer.OrdinalIgnoreCase)
    {
        "concat", "concat_ws", "format", "if", "iif", "octet_length", "string_agg", "substring", "timediff", "unhex", "unistr", "unistr_quote", "unixepoch", "subtype",
        "json", "json_array", "json_array_insert", "json_array_length", "json_each", "json_error_position", "json_extract", "json_group_array", "json_group_object", "json_insert", "json_object", "json_patch",
        "json_pretty", "json_quote", "json_remove", "json_replace", "json_set", "json_tree", "json_type", "json_valid", "jsonb", "jsonb_array", "jsonb_array_insert", "jsonb_extract", "jsonb_group_array",
        "jsonb_group_object", "jsonb_insert", "jsonb_object", "jsonb_patch", "jsonb_remove", "jsonb_replace", "jsonb_set",
    };

    /// <summary>What SQLite has learnt to read since 3.28: what a version without it says, the version that first had it by SQLite's own list of changes, and how it is written.</summary>
    private static readonly (string Said, Version Since, string Name, Regex Written)[] LearntSince =
    [
        ("near \"NULLS\": syntax error", new(3, 30), "NULLS FIRST or NULLS LAST", Word(@"NULLS\s+(?:FIRST|LAST)")),
        ("near \"FROM\": syntax error", new(3, 30), "FILTER after COUNT or SUM", Word(@"FILTER\s*\(\s*WHERE")),
        ("near \"AS\": syntax error", new(3, 31), "a column worked out from others", Word(@"CREATE\s+(?:TEMP\w*\s+)?TABLE\s.*\sAS\s*\(")),
        ("near \"FROM\": syntax error", new(3, 33), "UPDATE ... FROM", new Regex(@"^\s*(?:WITH\b.*)?UPDATE\b.*\bSET\b.*\bFROM\b", RegexOptions.IgnoreCase | RegexOptions.Singleline)),
        ("near \"RETURNING\": syntax error", new(3, 35), "RETURNING", Word("RETURNING")),
        ("near \"DROP\": syntax error", new(3, 35), "ALTER TABLE ... DROP COLUMN", Word(@"ALTER\s+TABLE\s.*\sDROP\b(?!\s+CONSTRAINT)")),
        ("near \"MATERIALIZED\": syntax error", new(3, 35), "AS MATERIALIZED", Word(@"AS\s+MATERIALIZED")),
        ("near \"NOT\": syntax error", new(3, 35), "AS NOT MATERIALIZED", Word(@"AS\s+NOT\s+MATERIALIZED")),
        ("near \"UPDATE\": syntax error", new(3, 35), "ON CONFLICT DO UPDATE with no column named", Word(@"ON\s+CONFLICT\s+DO\s+UPDATE")),
        ("near \"STRICT\": syntax error", new(3, 37), "STRICT", Word("STRICT")),
        ("near \",\": syntax error", new(3, 37), "STRICT", Word(@"WITHOUT\s+ROWID\s*,\s*STRICT")),
        ("near \">\": syntax error", new(3, 38), "->", new Regex("->(?!>)")),
        ("near \">>\": syntax error", new(3, 38), "->>", new Regex("->>")),
        ("RIGHT and FULL OUTER JOINs are not currently supported", new(3, 39), "RIGHT JOIN and FULL JOIN", Word(@"(?:RIGHT|FULL)\s+(?:OUTER\s+)?JOIN")),
        ("near \"DISTINCT\": syntax error", new(3, 39), "IS DISTINCT FROM", Word(@"IS\s+(?:NOT\s+)?DISTINCT\s+FROM")),
        ("near \"ORDER\": syntax error", new(3, 44), "ORDER BY inside the brackets of a function", new Regex(@"\w\s*\([^()]*\bORDER\s+BY\b[^()]*\)", RegexOptions.IgnoreCase)),
        ("near \"CONSTRAINT\": syntax error", new(3, 53), "ALTER TABLE ... CONSTRAINT", Word(@"ALTER\s+TABLE\s.*\s(?:ADD\s+CONSTRAINT\s+\S+\s+CHECK|DROP\s+CONSTRAINT)")),
        ("near \"DROP\": syntax error", new(3, 53), "ALTER TABLE ... DROP CONSTRAINT", Word(@"ALTER\s+TABLE\s.*\sDROP\s+CONSTRAINT")),
        ("near \"ALTER\": syntax error", new(3, 53), "ALTER TABLE ... ALTER COLUMN", Word(@"ALTER\s+TABLE\s.*\sALTER\s.*\sNOT\s+NULL")),
    ];

    private static Regex Word(string words) => new($@"\b{words}", RegexOptions.IgnoreCase | RegexOptions.Singleline);

    [GeneratedRegex(@"^no such (?:function|table|module|collation sequence): (?<name>\w+)$")]
    private static partial Regex NoSuch();

    /// <summary>Why a statement SQLite refused here is none the worse for it: what it needs, and who has that. Null where the message is about something else.</summary>
    /// <param name="version">The version that refused it.</param>
    public static string? NotHere(string message, string statement, string version)
    {
        if (message == "not authorized") return NotBuiltIn("load_extension");
        if (NoSuch().Match(message) is { Success: true } named)
        {
            var name = named.Groups["name"].Value;
            return Missing.Contains(name) ? NotBuiltIn(name) : Later.Contains(name) ? OfLater(name) : null;
        }

        return Version.TryParse(version, out var here) ? LearntSince.Where(each => here < each.Since && each.Said == message && each.Written.IsMatch(statement)).Select(each => OfLater(each.Name)).FirstOrDefault() : null;

        static string NotBuiltIn(string what) => $"{what}, which SQLite's own shell has or can have, and {SqliteLibrary.Named} has not";

        string OfLater(string what) => $"{what}, which later versions of SQLite have, and the one {SqliteLibrary.Whose.Replace("a part of Windows", "a part of this Windows")}, {version}, has not";
    }
}
