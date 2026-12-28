using System.Collections.Frozen;
using System.Text;
using FixFinder.Core.Analysis.Frontends;
using FixFinder.Core.Analysis.Ir;

namespace FixFinder.Core.Analysis.Dynamic;

/// <summary>
/// What a function of a PHP file can come to run, read before any of it is called: whether all of it only works out values and
/// prints, and a copy of the file with nothing else left in it.
/// </summary>
/// <remarks>
/// A PHP function can delete a file or start a program by a name that is itself worked out as it runs, so what is allowed is
/// what is listed: PHP's own functions that work out a value, its classes that hold them, and the file's own functions and
/// classes, each read in its turn. Anything else - another file read in, a function called by a variable's name, a variable
/// shared with the code outside - leaves the function uncalled.
/// </remarks>
internal sealed class PhpReach
{
    /// <summary>PHP's own functions that give back a value worked out from what they are given, or print it, and do nothing else.</summary>
    private static readonly FrozenSet<string> WorksOutAValue = Listed("""
        abs acos acosh asin asinh atan atan2 atanh base_convert bindec ceil cos cosh decbin dechex decoct deg2rad exp expm1 fdiv floor fmod fpow hexdec hypot intdiv
        is_finite is_infinite is_nan log log10 log1p max min octdec pi pow rad2deg round sin sinh sqrt tan tanh
        bcadd bcceil bccomp bcdiv bcdivmod bcfloor bcmod bcmul bcpow bcpowmod bcround bcscale bcsqrt bcsub
        getrandmax lcg_value mt_getrandmax mt_rand mt_srand rand random_bytes random_int srand
        array_change_key_case array_chunk array_column array_combine array_count_values array_diff array_diff_assoc array_diff_key array_fill array_fill_keys array_flip
        array_intersect array_intersect_assoc array_intersect_key array_is_list array_key_exists array_key_first array_key_last array_keys array_merge array_merge_recursive
        array_multisort array_pad array_pop array_product array_push array_rand array_replace array_replace_recursive array_reverse array_search array_shift array_slice array_splice
        array_sum array_unique array_unshift array_values arsort asort compact count current end in_array key key_exists krsort ksort natcasesort natsort next pos prev range reset
        rsort shuffle sizeof sort iterator_count iterator_to_array
        addcslashes addslashes base64_decode base64_encode basename bin2hex chop chr chunk_split convert_uudecode convert_uuencode count_chars crc32 dirname explode hash hex2bin
        html_entity_decode htmlentities htmlspecialchars htmlspecialchars_decode implode join lcfirst levenshtein ltrim md5 metaphone nl2br number_format ord pack print_r printf
        quotemeta rawurldecode rawurlencode rtrim sha1 similar_text soundex sprintf sscanf str_contains str_decrement str_ends_with str_getcsv str_increment str_ireplace str_pad
        str_repeat str_replace str_rot13 str_shuffle str_split str_starts_with str_word_count strcasecmp strchr strcmp strcoll strcspn strip_tags stripcslashes stripos stripslashes
        stristr strlen strnatcasecmp strnatcmp strncasecmp strncmp strpbrk strpos strrchr strrev strripos strrpos strspn strstr strtok strtolower strtoupper strtr substr substr_compare
        substr_count substr_replace trim ucfirst ucwords unpack urldecode urlencode vprintf vsprintf wordwrap http_build_query parse_url
        ctype_alnum ctype_alpha ctype_cntrl ctype_digit ctype_graph ctype_lower ctype_print ctype_punct ctype_space ctype_upper ctype_xdigit
        mb_check_encoding mb_chr mb_convert_case mb_convert_encoding mb_detect_encoding mb_internal_encoding mb_lcfirst mb_ltrim mb_ord mb_rtrim mb_str_pad mb_str_split mb_strcut
        mb_strimwidth mb_stripos mb_stristr mb_strlen mb_strpos mb_strrchr mb_strripos mb_strrpos mb_strstr mb_strtolower mb_strtoupper mb_strwidth mb_substr mb_substr_count mb_trim
        mb_ucfirst iconv_strlen iconv_strpos iconv_strrpos iconv_substr
        preg_grep preg_last_error preg_last_error_msg preg_match preg_match_all preg_quote preg_replace preg_split
        json_decode json_encode json_last_error json_last_error_msg json_validate
        boolval doubleval floatval get_debug_type gettype intval is_array is_bool is_callable is_countable is_double is_float is_int is_integer is_iterable is_long is_null is_numeric
        is_object is_scalar is_string settype strval var_dump var_export
        class_exists defined enum_exists func_get_arg func_get_args func_num_args function_exists get_class get_object_vars get_parent_class interface_exists is_a is_subclass_of
        method_exists property_exists spl_object_hash spl_object_id
        cal_days_in_month checkdate date date_add date_create date_create_from_format date_create_immutable date_create_immutable_from_format date_default_timezone_get
        date_default_timezone_set date_diff date_format date_interval_format date_modify date_parse date_sub date_timestamp_get getdate gmdate gmmktime hrtime idate microtime mktime
        strtotime time
        assert trigger_error user_error memory_get_peak_usage memory_get_usage phpversion uniqid version_compare
        """);

    /// <summary>Those that call a function they are given, and the place of it among what they are given: PHP 8.4.29's own list of its parameters says so.</summary>
    private static readonly FrozenDictionary<string, int> CallsWhatItIsGiven = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase)
    {
        ["array_all"] = 1, ["array_any"] = 1, ["array_filter"] = 1, ["array_find"] = 1, ["array_find_key"] = 1, ["array_map"] = 0, ["array_reduce"] = 1,
        ["array_walk"] = 1, ["array_walk_recursive"] = 1, ["call_user_func"] = 0, ["call_user_func_array"] = 0, ["preg_replace_callback"] = 1, ["uasort"] = 1, ["uksort"] = 1, ["usort"] = 1,
    }.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase);

    /// <summary>PHP's own classes that hold values and do nothing outside the program.</summary>
    private static readonly FrozenSet<string> HoldsValues = Listed("""
        stdClass ArrayObject ArrayIterator SplDoublyLinkedList SplQueue SplStack SplHeap SplMinHeap SplMaxHeap SplPriorityQueue SplFixedArray SplObjectStorage WeakMap
        DateTime DateTimeImmutable DateInterval DatePeriod DateTimeZone
        Exception ErrorException Error TypeError ValueError ArithmeticError DivisionByZeroError ArgumentCountError AssertionError UnhandledMatchError
        LogicException BadFunctionCallException BadMethodCallException DomainException InvalidArgumentException LengthException OutOfRangeException
        RuntimeException OutOfBoundsException OverflowException RangeException UnderflowException UnexpectedValueException JsonException
        Countable Iterator IteratorAggregate Traversable ArrayAccess JsonSerializable Stringable Throwable UnitEnum BackedEnum SplObserver SplSubject
        """);

    /// <summary>What a program is given from outside, or shares with the code outside its functions.</summary>
    private static readonly FrozenSet<string> FromOutside = new[] { "GLOBALS", "_GET", "_POST", "_COOKIE", "_REQUEST", "_SERVER", "_ENV", "_FILES", "_SESSION" }.ToFrozenSet(StringComparer.Ordinal);

    private readonly string _source;
    private readonly IReadOnlyList<PhpStatement> _statements;
    private readonly Dictionary<string, PhpFunction> _functions = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, PhpClass> _classes = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string> _functionsBroughtIn = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string> _classesBroughtIn = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<PhpStatement> _alwaysKept = new(ReferenceEqualityComparer.Instance);
    private readonly bool _isSplit;

    private PhpReach(string source, IReadOnlyList<PhpStatement> statements, IReadOnlyList<PhpItemDeclared> alsoDeclared)
    {
        (_source, _statements) = (source, statements);
        foreach (var item in statements.OfType<PhpDeclareItem>().Select(each => each.Item))
        {
            switch (item)
            {
                case PhpFunction function: _isSplit |= !_functions.TryAdd(function.Name, function); break;
                case PhpClass type: _isSplit |= !_classes.TryAdd(type.Name, type); break;
                case PhpNamespace space when Namespace.Length > 0 || space.Name.Length == 0: _isSplit = true; break;
                case PhpNamespace space: Namespace = space.Name; break;
            }
        }

        foreach (var use in statements.OfType<PhpDeclareItem>().Select(each => each.Item).Concat(alsoDeclared).OfType<PhpUse>())
        {
            var last = use.Path[(use.Path.LastIndexOf('\\') + 1)..];
            if (use.What == "function") _functionsBroughtIn[use.Name] = last;
            else if (use.What.Length == 0) _classesBroughtIn[use.Name] = last;
        }

        foreach (var statement in statements)
            if (statement is PhpDeclareItem { Item: PhpConstant or PhpNamespace or PhpUse or PhpDeclares } || IsAPlainDefine(statement)) _alwaysKept.Add(statement);
    }

    /// <summary>The namespace the file's names are in, or nothing.</summary>
    public string Namespace { get; } = "";

    /// <summary>A function or a method to be called, and the class it is a method of.</summary>
    public sealed record Target(PhpFunction Function, PhpClass? Class);

    /// <summary>What a file's functions can come to run, or null for a file that cannot be read, or whose names are not all in one namespace.</summary>
    public static PhpReach? Of(string file, string source) =>
        Parsed(file, source) is var (statements, alsoDeclared) && new PhpReach(source, statements, alsoDeclared) is { _isSplit: false } reach ? reach : null;

    private static (IReadOnlyList<PhpStatement> Statements, IReadOnlyList<PhpItemDeclared> AlsoDeclared)? Parsed(string file, string source)
    {
        var lexer = new PhpLexer(source);
        var parser = new PhpParser(file, lexer.Tokens());
        if (lexer.Problem is not null) return null;

        var statements = parser.ParseFile();
        return parser.Problem is null ? (statements, parser.AlsoDeclared) : null;
    }

    /// <summary>
    /// The one function or method of this name that the file declares outside every other statement, and that a call can run as it
    /// is: a function, a class's own method, or an object's where the object can be made from nothing.
    /// </summary>
    /// <param name="fullName">The name as the analyses say it: <c>average</c>, or <c>Marks.average</c> for a method.</param>
    public Target? Called(string fullName)
    {
        if (fullName.Split('.') is not [var owner, var name]) return _functions.GetValueOrDefault(fullName) is { } function ? new Target(function, null) : null;

        if (_classes.GetValueOrDefault(owner) is not { Kind: PhpClassKind.Class } type ||
            type.Methods.Where(method => method.Name == name).ToList() is not [{ Body: not null, IsPrivate: false } method]) return null;
        return method.IsStatic || !method.Name.StartsWith("__", StringComparison.Ordinal) && MadeFromNothing(type) ? new Target(method, type) : null;
    }

    private bool MadeFromNothing(PhpClass type) =>
        type.Methods.FirstOrDefault(method => PhpDeclared.Same(method.Name, "__construct")) is { } maker
            ? !maker.IsPrivate && maker.Parameters.All(parameter => parameter.Default is not null || parameter.TakesTheRest)
            : type.Traits.Count == 0 && type.Bases.All(name => OwnClass(name) is { } own && (own.Kind == PhpClassKind.Interface || MadeFromNothing(own)));

    /// <summary>
    /// The file with only what a function can come to run left in it, every line and column of that where it was; null when some
    /// of it does more than work out values, or cannot be told to.
    /// </summary>
    public string? OnlyWhatRuns(Target target)
    {
        var reached = new HashSet<object>(ReferenceEqualityComparer.Instance);
        var waiting = new Queue<object>(_alwaysKept.OfType<PhpDeclareItem>().Select(each => each.Item).OfType<PhpConstant>());
        if (target.Class is { } owner) waiting.Enqueue(owner);
        waiting.Enqueue(target.Function);

        while (waiting.TryDequeue(out var item))
        {
            if (!reached.Add(item)) continue;
            if (!OnlyWorksOutValues(item, waiting)) return null;
        }

        var copy = new StringBuilder(_source);
        var lineStarts = LineStarts(_source);
        foreach (var statement in _statements)
        {
            if (_alwaysKept.Contains(statement) || statement is PhpDeclareItem { Item: var item } && reached.Contains(item) || statement is PhpHtml or PhpBlock { Body.Count: 0 }) continue;
            for (var at = lineStarts[statement.Span.Line - 1] + statement.Span.Column; at < lineStarts[statement.Span.EndLine - 1] + statement.Span.EndColumn; at++)
                if (copy[at] != '\n') copy[at] = ' ';
        }

        // Read again, to be sure that nothing the file does on its own is left, and nothing the function needs is gone.
        var left = copy.ToString();
        return Parsed(target.Function.Span.File, left) is var (statements, _) &&
               statements.All(statement => statement is PhpDeclareItem or PhpHtml or PhpBlock { Body.Count: 0 } || IsAPlainDefine(statement)) &&
               Declarations(statements).Count() == Declarations(_statements).Count(reached.Contains)
            ? left
            : null;
    }

    private static IEnumerable<PhpItemDeclared> Declarations(IReadOnlyList<PhpStatement> statements) =>
        statements.OfType<PhpDeclareItem>().Select(each => each.Item).Where(item => item is PhpFunction or PhpClass);

    private static List<int> LineStarts(string source)
    {
        var starts = new List<int> { 0 };
        for (var at = 0; at < source.Length; at++)
            if (source[at] == '\n') starts.Add(at + 1);
        return starts;
    }

    /// <summary><c>define('MOST', 5);</c>, with nothing to run in it.</summary>
    private static bool IsAPlainDefine(PhpStatement statement) =>
        statement is PhpDo { Value: PhpCall { Callee: PhpName called, Arguments: [{ Value: PhpLiteral { Value: string } }, { Value: var value }] } } && PhpDeclared.Same(called.Last, "define") &&
        PhpWalk.Within(value).All(part => part is PhpLiteral or PhpUnary or PhpBinary or PhpArray or PhpName);

    // ---- What a piece of the program does ----

    private bool OnlyWorksOutValues(object item, Queue<object> alsoRuns) => item switch
    {
        PhpFunction function => function.Parameters.All(parameter => parameter.Default is not { } starting || OnlyWorksOutValues(starting, alsoRuns)) &&
                                (function.Body ?? []).All(statement => OnlyWorksOutValues(statement, alsoRuns)),
        PhpClass type => OfAClass(type, alsoRuns),
        PhpConstant constant => OnlyWorksOutValues(constant.Value, alsoRuns),
        _ => false,
    };

    /// <summary>
    /// A class the function can come to make or name: what its properties start as, and the methods PHP runs without being told to -
    /// <c>__toString</c>, or <c>count</c> where it says it can be counted. Its other methods run only where something calls them.
    /// </summary>
    private bool OfAClass(PhpClass type, Queue<object> alsoRuns)
    {
        if (type.Fields.Any(field => field.RunsCode)) return false;

        var fromPhp = false;
        foreach (var name in type.Bases.Concat(type.Traits))
        {
            if (OwnClass(name) is { } own) alsoRuns.Enqueue(own);
            else if (IsPhps(name, HoldsValues, _classesBroughtIn)) fromPhp = true;
            else return false;
        }

        // A class written where it is made has no name, so none of its methods is found by the calls to it.
        var hasNoName = !_classes.ContainsValue(type);
        foreach (var method in type.Methods.Where(method => fromPhp || hasNoName || method.Name.StartsWith("__", StringComparison.Ordinal))) alsoRuns.Enqueue(method);
        return type.Fields.All(field => field.Initial is not { } starting || OnlyWorksOutValues(starting, alsoRuns)) &&
               type.Constants.All(constant => OnlyWorksOutValues(constant.Value, alsoRuns));
    }

    private bool OnlyWorksOutValues(PhpStatement statement, Queue<object> alsoRuns)
    {
        foreach (var each in PhpWalk.Statements([statement]))
        {
            if (each is PhpGlobal or PhpDeclareItem || !PhpWalk.Expressions(each).All(expression => OnlyWorksOutValues(expression, alsoRuns))) return false;
        }

        return true;
    }

    private bool OnlyWorksOutValues(PhpExpr expression, Queue<object> alsoRuns) =>
        PhpWalk.Within(expression).All(part => part switch
        {
            PhpInclude or PhpVariableVariable or PhpTemplate { RunsIt: true } => false,
            PhpVariable { Name: var name } => !FromOutside.Contains(name),
            PhpClosure { Function: var written } => Also(written, alsoRuns),
            PhpCall { Callee: PhpName called } call => MayCall(called.Name, call.Arguments, alsoRuns),
            PhpCall { Callee: var called } => called is PhpClosure,
            PhpMethodCall { Name: null } or PhpStaticCall { Name: null } => false,
            PhpMethodCall { Name: { } method } => MayCallMethod(method, alsoRuns),
            PhpStaticCall { Type: PhpName type, Name: { } method } => MayUse(type.Name, alsoRuns) && MayCallMethod(method, alsoRuns),
            PhpStaticCall => false,
            PhpNew { Written: { } written } => Also(written, alsoRuns),
            PhpNew { Type: PhpName type } => MayUse(type.Name, alsoRuns),
            PhpNew => false,
            PhpStaticProperty { Type: PhpName type, Name: not null } => MayUse(type.Name, alsoRuns),
            PhpStaticProperty => false,
            PhpClassConstant { Type: PhpName type } when OwnClass(type.Name) is { } own => Also(own, alsoRuns),
            _ => true,
        });

    private static bool Also(object item, Queue<object> alsoRuns)
    {
        alsoRuns.Enqueue(item);
        return true;
    }

    private bool MayCall(string name, IReadOnlyList<PhpArgument>? given, Queue<object> alsoRuns)
    {
        if (OwnFunction(name) is { } own) return Also(own, alsoRuns);
        if (IsPhps(name, WorksOutAValue, _functionsBroughtIn)) return true;
        if (given is null || !CallsWhatItIsGiven.TryGetValue(Resolved(name, _functionsBroughtIn), out var place)) return false;
        if (given.Any(argument => argument.Name is not null || argument.Spread)) return false;

        return given.ElementAtOrDefault(place)?.Value switch
        {
            // array_filter with nothing to ask keeps what is true.
            null or PhpLiteral { Kind: LiteralKind.Null } or PhpClosure or PhpCall { Callee: PhpName, Arguments: null } => true,
            PhpLiteral { Value: string called } => !called.Contains(':') && MayCall(called, null, alsoRuns),
            PhpArray { Items: [{ Value: PhpVariable { Name: "this" } }, { Value: PhpLiteral { Value: string method } }] } => MayCallMethod(method, alsoRuns),
            _ => false,
        };
    }

    /// <summary>A method called by its name: any of the file's own it can be, or one of an object of PHP's own, of which only two are given a function to call.</summary>
    private bool MayCallMethod(string method, Queue<object> alsoRuns)
    {
        var own = _classes.Values.Select(type => (Type: type, Method: type.Methods.FirstOrDefault(each => PhpDeclared.Same(each.Name, method)))).Where(each => each.Method is not null).ToList();
        foreach (var (type, written) in own)
        {
            alsoRuns.Enqueue(type);
            alsoRuns.Enqueue(written!);
        }

        return own.Count > 0 || !PhpDeclared.Same(method, "uasort") && !PhpDeclared.Same(method, "uksort") && !PhpDeclared.Same(method, "fromCallable");
    }

    private bool MayUse(string type, Queue<object> alsoRuns) =>
        type.ToLowerInvariant() is "self" or "static" or "parent" || (OwnClass(type) is { } own ? Also(own, alsoRuns) : IsPhps(type, HoldsValues, _classesBroughtIn));

    // ---- Names ----

    private PhpFunction? OwnFunction(string name) => IsPhpsByItsPath(name) ? null : _functions.GetValueOrDefault(Resolved(name, _functionsBroughtIn));

    private PhpClass? OwnClass(string name) => IsPhpsByItsPath(name) ? null : _classes.GetValueOrDefault(Resolved(name, _classesBroughtIn));

    /// <summary><c>\strlen</c> in a file with a namespace of its own, which is never the file's.</summary>
    private bool IsPhpsByItsPath(string name) => Namespace.Length > 0 && name.LastIndexOf('\\') == 0;

    private static string Resolved(string name, Dictionary<string, string> broughtIn) =>
        name.Contains('\\') ? name[(name.LastIndexOf('\\') + 1)..] : broughtIn.GetValueOrDefault(name, name);

    private static bool IsPhps(string name, FrozenSet<string> listed, Dictionary<string, string> broughtIn) => listed.Contains(Resolved(name, broughtIn));

    private static FrozenSet<string> Listed(string names) => names.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).ToFrozenSet(StringComparer.OrdinalIgnoreCase);
}
