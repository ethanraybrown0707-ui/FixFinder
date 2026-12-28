using System.Text.RegularExpressions;
using FixFinder.Core.Analysis.Ir;

namespace FixFinder.Core.Analysis.Checks;

/// <summary>Where text from outside comes into a PHP program, what keeps it, and where it becomes something that runs.</summary>
internal sealed partial class Taint
{
    /// <summary>Text a page was sent, printed into the page as it came.</summary>
    public const string PageRule = "analysis-page-injection";

    private bool IsPhp => Language == SourceLanguage.Php;

    /// <summary>What a page is sent: in its address, by a form, and by the browser's cookies.</summary>
    private static readonly HashSet<string> SentToThePage = new(StringComparer.Ordinal) { "$_GET", "$_POST", "$_REQUEST", "$_COOKIE" };

    /// <summary>PHP's functions that give back the first text they are given with little of it changed.</summary>
    private static readonly HashSet<string> KeepTheirFirst = new(StringComparer.Ordinal)
    {
        "trim", "ltrim", "rtrim", "chop", "strtolower", "strtoupper", "mb_strtolower", "mb_strtoupper", "ucfirst", "lcfirst", "ucwords", "substr", "mb_substr", "strrev",
        "nl2br", "stripslashes", "urldecode", "rawurldecode", "str_repeat",
    };

    /// <summary>PHP's functions that check the form of the text they are given: which argument it is.</summary>
    private static readonly Dictionary<string, int> ChecksTheForm = new(StringComparer.Ordinal)
    {
        ["\\in_array"] = 0, ["\\array_key_exists"] = 0, ["\\preg_match"] = 1, ["\\ctype_digit"] = 0, ["\\ctype_alpha"] = 0, ["\\ctype_alnum"] = 0, ["\\ctype_xdigit"] = 0,
        ["\\ctype_lower"] = 0, ["\\ctype_upper"] = 0, ["\\filter_var"] = 0, ["\\checkdate"] = 0,
    };

    /// <summary>The classes of PHP's own whose objects are a database.</summary>
    private static readonly HashSet<string> Databases = new(StringComparer.OrdinalIgnoreCase) { "PDO", "mysqli", "SQLite3" };

    private readonly Dictionary<IrFunction, HashSet<string>> _checkedPlaces = new(ReferenceEqualityComparer.Instance);

    /// <summary>
    /// The taint an expression of PHP's own carries, or null where it is worked out as in any language. $_GET['sort'], which has no
    /// variable to follow, carries none anywhere in a function that checks it somewhere.
    /// </summary>
    private HashSet<Origin>? PhpCarried(IrFunction function, Expr expression, IReadOnlyDictionary<string, HashSet<Origin>> state)
    {
        switch (expression)
        {
            case Name { Identifier: var sent } page when SentToThePage.Contains(sent):
                return [new Origin("sent to the page", page.Span, SaysWhere: true) { SentToAPage = true }];

            case Name { Identifier: "$argv" } arguments when function.Name == IrFunction.ModuleBody:
                return [new Origin("from the program's arguments", arguments.Span)];

            case Opaque { What: PhpForms.TypedText } typed:
                return [new Origin("the user typed", typed.Span, SaysWhere: true)];

            case Call { Callee: Name { Identifier: "\\getenv" }, Arguments.Count: > 0 } environment:
                return [new Origin("from the environment, read", environment.Span, SaysWhere: true)];

            case ElementAccess { Target: Name { Identifier: var sent } } item when SentToThePage.Contains(sent) && CheckedPlaces(function).Contains(IrText.Of(item)):
                return [];

            // Handed to a call that may change it, it is what it was when the call is made.
            case AssignValue { Value: Opaque { What: PhpForms.SetByTheCall } } handed:
                return Carried(function, handed.Target, state);

            // + is for numbers alone in PHP: text is joined with a dot.
            case Binary:
                return [];

            case Cast { Type.Name: "str" } text:
                return Carried(function, text.Value, state);

            case Call { Callee: Name { Identifier: ['\\', .. var name] }, Arguments: var given }:
                return name switch
                {
                    _ when KeepTheirFirst.Contains(name) && given.Count > 0 => Carried(function, given[0].Value, state),
                    "implode" or "join" => Union(function, given.Select(argument => argument.Value), state),
                    "explode" when given.Count > 1 => Carried(function, given[1].Value, state),
                    "sprintf" when given is [{ Value: Literal { Value: string form } }, ..] && !AsAnythingButText().IsMatch(form) => Union(function, given.Skip(1).Select(argument => argument.Value), state),
                    _ => [],
                };

            default:
                return null;
        }
    }

    /// <summary>A place in sprintf's form that a value goes in as something other than text: %d makes a number of it.</summary>
    [GeneratedRegex(@"%(?!%)(?:\d+\$)?[^%a-zA-Z]*[a-rt-zA-Z]")]
    private static partial Regex AsAnythingButText();

    /// <summary>What a function's tests compare or check of what the page is sent, without putting it in a variable first.</summary>
    private HashSet<string> CheckedPlaces(IrFunction function)
    {
        if (_checkedPlaces.TryGetValue(function, out var known)) return known;

        return _checkedPlaces[function] = IrWalk.Statements(function.Body).SelectMany(IrWalk.Expressions).SelectMany(IrWalk.Within)
            .Select(expression => PhpSettles(expression)?.Asked ?? (expression is Binary { Operator: BinaryOperator.Equal or BinaryOperator.NotEqual, Left: var compared, Right: Literal { Value: string and not "" } } ? compared : null))
            .OfType<ElementAccess>().Select(IrText.Of).ToHashSet(StringComparer.Ordinal);
    }

    /// <summary>
    /// A test of PHP's that leaves text no longer whatever was sent, on one way out of it: in_array($sort, $columns), isset($columns[$sort]),
    /// preg_match('/^\w+$/', $name), is_numeric($id). Whether a pattern lets too much past is not looked into.
    /// </summary>
    private static (Expr Asked, bool WhenTrue)? PhpSettles(Expr condition) => condition switch
    {
        Opaque { What: PhpForms.IsOfKind, Parts: [var asked, Literal { Value: "numeric" or "int" or "integer" or "float" or "bool" }] } => (asked, true),
        Call { Callee: Name { Identifier: var called }, Arguments: var given } when ChecksTheForm.TryGetValue(called, out var place) && given.Count > place => (Itself(given[place].Value), true),
        Binary { Operator: BinaryOperator.NotEqual or BinaryOperator.Equal, Left: var asked, Right: Literal { Kind: LiteralKind.Null } } there when LastReached(asked) is ElementAccess { Key: not Literal and var key } =>
            (key, there.Operator == BinaryOperator.NotEqual),

        // preg_match(...) === 1, and filter_var($id, FILTER_VALIDATE_INT) !== false.
        Binary { Operator: BinaryOperator.Equal or BinaryOperator.NotEqual, Left: Call call, Right: Literal { Value: var answer } } said when answer is bool or long && PhpSettles(call) is { } settled =>
            (settled.Asked, (answer is true or not (false or 0L)) == (said.Operator == BinaryOperator.Equal)),
        _ => null,
    };

    /// <summary>What isset asks about once every part on the way to it is there: $columns[$sort] is asked about only where $columns is something.</summary>
    private static Expr LastReached(Expr asked) => asked is Conditional { WhenTrue: var last, WhenFalse: Literal { Kind: LiteralKind.Null } } ? LastReached(last) : asked;

    /// <summary>What is handed to a call that may change it is still what is asked about.</summary>
    private static Expr Itself(Expr handed) => handed is AssignValue { Target: var given, Value: Opaque { What: PhpForms.SetByTheCall } } ? given : handed;

    /// <summary>The variables given a value inside an expression, or by the call they are handed to.</summary>
    private void GivenInside(IrFunction function, Dictionary<string, HashSet<Origin>> state, Expr expression)
    {
        foreach (var given in IrWalk.Within(expression).OfType<AssignValue>())
        {
            if (given.Target is not Name { Identifier: var name }) continue;
            if (given.Value is not Opaque { What: PhpForms.SetByTheCall } && Carried(function, given.Value, state) is { Count: > 0 } carried) state[name] = carried;
            else state.Remove(name);
        }
    }

    private Sink? PhpSinkOf(Call call, IrFunction function)
    {
        var text = call.Callee switch
        {
            Name { Identifier: "eval" } => (CodeRule, call.Arguments[0]),
            Name { Identifier: "\\exec" or "\\shell_exec" or "\\system" or "\\passthru" or "\\popen" } => (CommandRule, call.Arguments[0]),
            Name { Identifier: "\\mysqli_query" or "\\mysqli_real_query" or "\\mysqli_multi_query" or "\\mysqli_prepare" } when call.Arguments.Count > 1 => (SqlRule, call.Arguments[1]),
            Name { Identifier: "\\pg_query" } => (SqlRule, call.Arguments[^1]),
            Member { Target: var asked, MemberName: var method } when AsksADatabase().IsMatch(method) && targets.Resolve(call, function, targets.LocalsOf(function)) is null &&
                                                                     (IsADatabase(asked, function) || SaysSql(Itself(call.Arguments[0].Value), function)) => (SqlRule, call.Arguments[0]),
            _ => ((string Rule, Argument Text)?)null,
        };

        return text is var (rule, becoming) ? new Sink(rule, call.Span, call with { Arguments = [becoming] }) : null;
    }

    [GeneratedRegex("^(?:query|exec|prepare|multi_query|real_query|querySingle)$", RegexOptions.IgnoreCase)]
    private static partial Regex AsksADatabase();

    /// <summary>Whether what a method is called on is a database by what the code says of it: the type written, or what it is given.</summary>
    private bool IsADatabase(Expr asked, IrFunction function) => asked switch
    {
        Name { Identifier: var name } => function.Parameters.Any(parameter => parameter.Name == name && Databases.Contains(parameter.Type.Name)) ||
                                         IrWalk.Statements(function.Body).OfType<Assign>().Any(given => given.Target is Name { Identifier: var target } && target == name && MakesADatabase(given.Value)),
        Member { Target: Name { Identifier: "this" }, MemberName: var field } => program.Classes.Where(type => type.Name == function.Owner)
            .Any(type => type.Fields.Any(declared => declared.Name == field && Databases.Contains(declared.Type.Name)) ||
                         type.Methods.SelectMany(method => IrWalk.Statements(method.Body)).OfType<Assign>()
                             .Any(given => given.Target is Member { Target: Name { Identifier: "this" }, MemberName: var target } && target == field && MakesADatabase(given.Value))),
        _ => false,
    };

    private static bool MakesADatabase(Expr given) => given is NewObject { Type.Name: var made } && Databases.Contains(made) || given is Call { Callee: Name { Identifier: "\\mysqli_connect" } };

    /// <summary>Whether text starts as SQL does - written where it is used, or where the variable that holds it was given it.</summary>
    private static bool SaysSql(Expr text, IrFunction function) => text switch
    {
        Name { Identifier: var name } => IrWalk.Statements(function.Body).OfType<Assign>().Any(given => given.Target is Name { Identifier: var target } && target == name && given.Value is not Name && SaysSql(given.Value, function)),
        Literal { Value: string written } => StartsAsSql().IsMatch(written),
        Opaque { What: "formatted text", Parts: [var first, ..] } => SaysSql(first, function),
        Call { Callee: Name { Identifier: "\\sprintf" }, Arguments: [{ Value: Literal form }, ..] } => SaysSql(form, function),
        _ => false,
    };

    [GeneratedRegex(@"^\s*(?:SELECT\s|INSERT\s+INTO\s|REPLACE\s+INTO\s|UPDATE\s|DELETE\s+FROM\s|DROP\s|ALTER\s|CREATE\s|WITH\s)", RegexOptions.IgnoreCase)]
    private static partial Regex StartsAsSql();

    /// <summary>Whether the program says that what it prints is not a page: header('Content-Type: application/json').</summary>
    private bool PrintsNoPage => _printsNoPage ??= program.AllFunctions.SelectMany(function => IrWalk.Statements(function.Body)).SelectMany(IrWalk.Expressions).SelectMany(IrWalk.Within)
        .Any(expression => expression is Call { Callee: Name { Identifier: "\\header" }, Arguments: [{ Value: var line }, ..] } &&
                           IrWalk.Within(line).Any(part => part is Literal { Value: string said } && said.StartsWith("Content-Type", StringComparison.OrdinalIgnoreCase) && !said.Contains("html", StringComparison.OrdinalIgnoreCase)));

    private bool? _printsNoPage;

    /// <summary>What a page prints as it came: echo, print and &lt;?= ... ?&gt;, and printf.</summary>
    private void Printed(IrFunction function, IReadOnlyDictionary<string, HashSet<Origin>> state, Expr expression, bool reporting)
    {
        if (PrintsNoPage) return;

        foreach (var part in IrWalk.Within(expression))
        {
            var shown = part switch
            {
                Opaque { What: "what is printed", Parts: var parts } => parts,
                Call { Callee: Name { Identifier: "\\printf" }, Arguments: [{ Value: Literal { Value: string form } }, ..] given } when !AsAnythingButText().IsMatch(form) => given.Skip(1).Select(argument => argument.Value),
                _ => null,
            };
            if (shown is null || Union(function, shown, state) is not { Count: > 0 } carried) continue;

            var by = part is Call { Callee: var printer } ? printer : new Name(part.Span, "echo");
            Reach(function, carried, new Sink(PageRule, part.Span, new Call(part.Span, by, [])), reporting);
        }
    }

    private static string PhpMessage(Sink sink, Origin source)
    {
        var call = sink.Call.Callee is Name { Identifier: "echo" } ? "`echo`"
            : IrText.AsWritten(sink.Call.Callee) is var written && written.StartsWith('\\') ? "The command in backticks" : $"`{written}(...)`";
        var text = source.DescribedFrom(sink.At);
        var does = sink.Rule switch
        {
            CodeRule => "runs, as PHP code,",
            CommandRule => "runs, as a shell command,",
            SqlRule => "runs, as SQL,",
            _ => "puts in the page, as it came,",
        };
        var what = sink is { Through: { } helper, ThroughAt: { } inside }
            ? $"{call} passes text {text} to `{helper}`, which {does.TrimEnd(',').Replace("runs, as", "runs it as", StringComparison.Ordinal).Replace("puts in the page, as it came", "puts it in the page as it came", StringComparison.Ordinal)} at {Places.Line(inside, sink.At)}"
            : $"{call} {does} text {text}";

        return sink.Rule switch
        {
            CodeRule => $"{what} - so whatever it holds runs, with every permission the program has. Compare it with the answers the program knows, as a match does, and never run the text itself",
            CommandRule => $"{what} - so a `;` or a `|` and another command in it runs that too. Put `escapeshellarg()` round it, which makes it one argument whatever it holds",
            SqlRule => $"{what} - so `' OR '1'='1` in it changes what the query does (SQL injection). Put a `?` where the value goes, make the query with `prepare`, and give the value to `execute`",
            _ => $"{what} - so HTML in it becomes part of the page, and a `<script>` runs in the browser of whoever reads it (cross-site scripting). Put `htmlspecialchars()` round it, which makes the page show `<` rather than start a tag",
        };
    }
}
