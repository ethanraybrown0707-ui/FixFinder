using FixFinder.Core.Analysis.Ir;

namespace FixFinder.Core.Analysis.Frontends;

/// <summary>A function a script defines, with the parameters it takes, as the calls to it are matched with them.</summary>
internal sealed record PowerShellFunction(PowerShellNode Definition, string Name, IReadOnlyList<PowerShellParameter> Parameters)
{
    /// <summary>[CmdletBinding()] or [Parameter()]: it refuses an argument it has no parameter for, and takes -Verbose and the like.</summary>
    public required bool IsAdvanced { get; init; }

    /// <summary>Whether what is written in order goes to the parameters in order, as it does unless the function says otherwise.</summary>
    public required bool TakesArgumentsInOrder { get; init; }
}

/// <param name="Identifier">The parameter as the analyses name it: $People.</param>
/// <param name="Type">The type it turns what it is given into; unknown when it has none.</param>
internal sealed record PowerShellParameter(PowerShellNode Written, string Identifier, IrType Type)
{
    public required bool IsSwitch { get; init; }
    public required bool Mandatory { get; init; }

    /// <summary>Other names it can be given by.</summary>
    public required IReadOnlyList<string> Aliases { get; init; }

    /// <summary>Its name without the dollar sign.</summary>
    public string Plain => Identifier[1..];
}

/// <summary>
/// What the names in a program's scripts mean, gathered from every script before any is read: PowerShell takes no notice of
/// letters' case, so $total and $Total are one variable; a function can be called from another script, and a variable read by
/// a function that never sets it is the one its caller has.
/// </summary>
internal sealed class PowerShellNames
{
    private readonly Dictionary<string, List<PowerShellFunction>> _functions = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _standForSomethingElse = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string> _classes = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string> _members = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, Dictionary<string, string>> _variables = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _keys = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<PowerShellFunction, bool> _givesNothing = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<string> _automaticNamesOfTheirOwn = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Variables one function reads without setting, so that it reads its caller's.</summary>
    public HashSet<string> ReadFromCallers { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Variables written with $script: or $global: inside a function or a script block, which change the script's own.</summary>
    public HashSet<string> SetAcrossScopes { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Scripts that tell PowerShell to say nothing of errors and go on: $ErrorActionPreference = 'SilentlyContinue'.</summary>
    public HashSet<string> SilenceErrors { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Scripts that stop at any error: $ErrorActionPreference = 'Stop'. A function in one can be called from the others.</summary>
    public bool StopsAtErrors { get; private set; }

    /// <summary>The members .NET's own types have that the analyses know by name, as .NET spells them.</summary>
    private static readonly string[] KnownMembers =
    [
        "Count", "Length", "Add", "AddRange", "Remove", "RemoveAt", "RemoveRange", "Insert", "Clear", "Contains", "ContainsKey", "ContainsValue", "Keys", "Values",
        "Enqueue", "Dequeue", "Peek", "Push", "Pop", "ToArray", "Sort", "Reverse", "IndexOf", "LastIndexOf", "Split", "ToCharArray", "Trim", "TrimStart", "TrimEnd",
        "ToUpper", "ToLower", "ToUpperInvariant", "ToLowerInvariant", "Replace", "Substring", "PadLeft", "PadRight", "ToString", "StartsWith", "EndsWith", "Equals",
        "CompareTo", "AddFirst", "AddLast", "RemoveFirst", "RemoveLast", "Max", "Min", "Abs", "Floor", "Ceiling", "Round", "Sqrt", "Pow", "Truncate", "Parse", "TryParse",
        "IsNullOrEmpty", "IsNullOrWhiteSpace", "Join", "Format", "Concat", "WriteLine", "Write", "ReadLine", "ToInt32", "ToInt64", "ToDouble",
    ];

    /// <summary>The names Windows PowerShell 5.1 starts with as other names for commands of its own, which it looks for before any function.</summary>
    private static readonly HashSet<string> BuiltInAliases = new(
        ("% ? ac asnp cat cd cfs chdir clc clear clhy cli clp cls clv cnsn compare copy cp cpi cpp curl cvpa dbp del diff dir dnsn ebp echo epal epcsv epsn erase etsn " +
         "exsn fc fhx fl foreach ft fw gal gbp gc gci gcm gcs gdr ghy gi gjb gl gm gmo gp gps gpv group gsn gsnp gsv gu gv gwmi h history icm iex ihy ii ipal ipcsv ipmo " +
         "ipsn irm ise iwmi iwr kill lp ls man md measure mi mount move mp mv nal ndr ni nmo npssc nsn nv ogv oh popd ps pushd pwd r rbp rcjb rcsn rd rdr ren ri rjb rm " +
         "rmdir rmo rni rnp rp rsn rsnp rujb rv rvpa rwmi sajb sal saps sasv sbp sc select set shcm si sl sleep sls sort sp spjb spps spsv start sujb sv swmi tee trcm " +
         "type wget where wjb write").Split(' '), StringComparer.OrdinalIgnoreCase);

    public PowerShellNames(IReadOnlyList<PowerShellNode> scripts)
    {
        foreach (var member in KnownMembers) _members[member] = member;

        foreach (var script in scripts)
        {
            _variables[script.Span.File] = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var node in script.Within())
            {
                switch (node.Kind)
                {
                    case "TypeDefinition":
                        _classes.TryAdd(node.Text, node.Text);
                        break;

                    case "Hashtable":
                        for (var at = 0; at < node.Items.Count; at += 2) _keys.Add(node.Items[at].Text);
                        break;

                    case "Parameter" when Automatic.Contains(node.Text):
                        _automaticNamesOfTheirOwn.Add(node.Text);
                        break;

                    case "ForEachStatement" when node.Left is { } each && Automatic.Contains(each.Text):
                        _automaticNamesOfTheirOwn.Add(each.Text);
                        break;

                    case "Command":
                        NoteCommand(node);
                        break;

                    case "AssignmentStatement" when node.Left is { Kind: "VariableExpression" } preference &&
                                                   Unscoped(preference.Text).Equals("ErrorActionPreference", StringComparison.OrdinalIgnoreCase) && Silences(node.Right):
                        SilenceErrors.Add(script.Span.File);
                        break;

                    case "AssignmentStatement" when node.Left is { Kind: "VariableExpression" } preference &&
                                                   Unscoped(preference.Text).Equals("ErrorActionPreference", StringComparison.OrdinalIgnoreCase):
                        StopsAtErrors |= node.Right!.Within().Any(said => said is { Kind: "StringConstantExpression", Text: var text } && text.Equals("Stop", StringComparison.OrdinalIgnoreCase));
                        break;

                    case "VariableExpression" when ScopeOf(node.Text) is "script" or "global" && InsideOtherCode(node):
                        SetAcrossScopes.Add(Unscoped(node.Text));
                        break;
                }
            }
        }

        // Every class is known before a parameter's type is read.
        foreach (var definition in scripts.SelectMany(script => script.Within()).Where(node => node is { Kind: "FunctionDefinition", Around.Kind: not "FunctionMember" }))
        {
            var function = Read(definition);
            if (!_functions.TryGetValue(function.Name, out var named)) _functions[function.Name] = named = [];
            named.Add(function);
            ReadFromCallers.UnionWith(ReadWithoutSetting(definition, function));
        }
    }

    /// <summary>The variables every PowerShell session has, whose values come from the session and not from the script.</summary>
    public static readonly HashSet<string> Automatic = new(StringComparer.OrdinalIgnoreCase)
    {
        "$", "?", "^", "args", "ConsoleFileName", "ConfirmPreference", "DebugPreference", "Error", "ErrorActionPreference", "ErrorView", "Event", "EventArgs", "EventSubscriber",
        "ExecutionContext", "foreach", "FormatEnumerationLimit", "HOME", "Host", "InformationPreference", "input", "IsCoreCLR", "IsLinux", "IsMacOS", "IsWindows",
        "LASTEXITCODE", "Matches", "MaximumHistoryCount", "MyInvocation", "NestedPromptLevel", "OFS", "OutputEncoding", "PID", "PROFILE", "ProgressPreference",
        "PSBoundParameters", "PSCmdlet", "PSCommandPath", "PSCulture", "PSDefaultParameterValues", "PSEdition", "PSEmailServer", "PSHOME", "PSModuleAutoLoadingPreference",
        "PSScriptRoot", "PSSenderInfo", "PSUICulture", "PSVersionTable", "PWD", "Sender", "ShellId", "StackTrace", "switch", "VerbosePreference", "WarningPreference",
        "WhatIfPreference",
    };

    /// <summary>Whether a variable is one of the session's own, and no script here has a parameter or a loop variable by its name.</summary>
    public bool IsAutomatic(string name) => Automatic.Contains(name) && !_automaticNamesOfTheirOwn.Contains(name);

    /// <summary>A variable as the analyses name it: with its dollar sign, spelt as the script first spells it.</summary>
    public string Variable(string file, string name)
    {
        var spelt = _variables[file];
        if (!spelt.TryGetValue(name, out var first)) spelt[name] = first = "$" + name;
        return first;
    }

    /// <summary>The scope a variable is written with - script in $script:total - in small letters, or nothing.</summary>
    public static string ScopeOf(string written) => written.IndexOf(':') is > 0 and var colon ? written[..colon].ToLowerInvariant() : "";

    public static string Unscoped(string written) => written[(written.IndexOf(':') + 1)..];

    /// <summary>
    /// The one function a command runs, or null when that is not certain: the program defines none by the name, or more than
    /// one, or the name also stands for something else - an alias, which PowerShell looks for first, or a test's mock.
    /// </summary>
    public PowerShellFunction? Function(string command) =>
        !BuiltInAliases.Contains(command) && !_standForSomethingElse.Contains(command) && _functions.TryGetValue(command, out var named) && named is [var only] ? only : null;

    /// <summary>Whether any script defines a function by the name, so that a command by it may not be PowerShell's own.</summary>
    public bool Defines(string command) => _functions.ContainsKey(command) || _standForSomethingElse.Contains(command);

    /// <summary>The program's own class by a name, as it is spelt where it is written; null when it has none.</summary>
    public string? Class(string name) => _classes.GetValueOrDefault(name);

    /// <summary>A member's name as .NET spells it, or as the scripts first do.</summary>
    public string Member(string written)
    {
        if (!_members.TryGetValue(written, out var first)) _members[written] = first = written;
        return first;
    }

    /// <summary>
    /// Whether a member may be something of the script's own rather than how many there are: a hashtable with a key Count gives
    /// that key's value for .Count.
    /// </summary>
    public bool MayBeAKey(string member) => member is "Count" or "Length" or "Keys" or "Values" && _keys.Contains(member);

    /// <summary>Whether a function certainly gives nothing back: it returns nothing, and nothing in it puts anything out.</summary>
    public bool GivesNothing(PowerShellFunction function)
    {
        if (_givesNothing.TryGetValue(function, out var known)) return known;

        // One that calls itself is taken to give something until it is known not to.
        _givesNothing[function] = false;
        var body = function.Definition.Body!;
        return _givesNothing[function] = !body.Items.Any(block => PowerShellOutput.AnyIn(block.Inside, this)) &&
            !body.WithinItsOwnCode().Any(node => node is { Kind: "ReturnStatement", Value: not null });
    }

    private void NoteCommand(PowerShellNode command)
    {
        if (command.Items is not [{ Kind: "StringConstantExpression", Text: var name }, ..]) return;

        var given = command.Items.Skip(1).ToList();

        var named = name.ToLowerInvariant() switch
        {
            "set-alias" or "new-alias" or "sal" or "nal" => Given(given, "Name"),
            "mock" => Given(given, "CommandName"),
            _ => null,
        };
        if (named is not null) _standForSomethingElse.Add(named);
    }

    /// <summary>The text a command is given for a parameter by name, or first in order.</summary>
    internal static string? Given(IReadOnlyList<PowerShellNode> words, string parameter)
    {
        for (var at = 0; at < words.Count; at++)
        {
            if (words[at] is not { Kind: "CommandParameter" } named || !parameter.StartsWith(named.Text, StringComparison.OrdinalIgnoreCase)) continue;
            var value = named.Value ?? (at + 1 < words.Count ? words[at + 1] : null);
            return value is { Kind: "StringConstantExpression", Text: var text } ? text : null;
        }

        return words is [{ Kind: "StringConstantExpression", Text: var first }, ..] ? first : null;
    }

    private static bool Silences(PowerShellNode? set) => set?.Within().Any(node =>
        node is { Kind: "StringConstantExpression", Text: var text } && text.ToLowerInvariant() is "silentlycontinue" or "ignore" ||
        node is { Kind: "ConstantExpression", Text: "0" or "4" }) == true;

    private static bool InsideOtherCode(PowerShellNode node)
    {
        for (var around = node.Around; around is not null; around = around.Around)
            if (around.Kind is "FunctionDefinition" or "ScriptBlockExpression" or "TypeDefinition") return true;
        return false;
    }

    private PowerShellFunction Read(PowerShellNode definition)
    {
        var block = definition.Body?.Left;
        var written = definition.Items.Count > 0 ? definition.Items : block?.Inside.Where(node => node.Kind == "Parameter").ToList() ?? [];
        var parameters = written.Select(parameter => Parameter(parameter, definition.Span.File)).ToList();
        var binding = block?.Inside.FirstOrDefault(node => node is { Kind: "Attribute", Text: var text } && text.Equals("CmdletBinding", StringComparison.OrdinalIgnoreCase));

        foreach (var alias in (block?.Inside ?? []).Where(node => node is { Kind: "Attribute", Text: var text } && text.Equals("Alias", StringComparison.OrdinalIgnoreCase)))
            _standForSomethingElse.UnionWith(alias.Items.Select(item => item.Text));

        var saidWhere = written.SelectMany(parameter => parameter.Items).Any(said => said.Named.Any(named => named.Text.Equals("Position", StringComparison.OrdinalIgnoreCase)));
        return new PowerShellFunction(definition, Unscoped(definition.Text), parameters)
        {
            IsAdvanced = binding is not null || written.SelectMany(parameter => parameter.Items).Any(IsParameterAttribute),
            TakesArgumentsInOrder = !saidWhere && binding?.Named.Any(named => named.Text.Equals("PositionalBinding", StringComparison.OrdinalIgnoreCase)) != true,
        };
    }

    private static bool IsParameterAttribute(PowerShellNode attribute) => attribute is { Kind: "Attribute", Text: var text } && text.Equals("Parameter", StringComparison.OrdinalIgnoreCase);

    /// <summary>Whether an attribute says its parameter must be given: [Parameter(Mandatory)], [Parameter(Mandatory = $true)].</summary>
    public static bool SaysMandatory(PowerShellNode attribute) => IsParameterAttribute(attribute) && attribute.Named.Any(named =>
        named.Text.Equals("Mandatory", StringComparison.OrdinalIgnoreCase) && (named.Is("omitted") || named.Value is { Kind: "VariableExpression" } said && said.Text.Equals("true", StringComparison.OrdinalIgnoreCase)));

    public PowerShellParameter Parameter(PowerShellNode written, string file)
    {
        var type = written.Items.FirstOrDefault(said => said.Kind == "TypeConstraint")?.Text;
        var isSwitch = type is not null && type[(type.LastIndexOf('.') + 1)..].ToLowerInvariant() is "switch" or "switchparameter";

        // It must be given, and not only for the calls that use one set of the parameters.
        var attributes = written.Items.Where(IsParameterAttribute).ToList();
        return new PowerShellParameter(written, Variable(file, Unscoped(written.Text)), isSwitch || type is null ? IrType.Unknown : TypeOf(type))
        {
            IsSwitch = isSwitch,
            Mandatory = attributes.Any(SaysMandatory) && !attributes.SelectMany(attribute => attribute.Named).Any(named => named.Text.Equals("ParameterSetName", StringComparison.OrdinalIgnoreCase)),
            Aliases = written.Items.Where(said => said is { Kind: "Attribute", Text: var text } && text.Equals("Alias", StringComparison.OrdinalIgnoreCase))
                .SelectMany(said => said.Items).Select(item => item.Text).ToList(),
        };
    }

    /// <summary>The variables a function reads and never sets: those of whatever called it. $total += 1 starts from nothing, not from the caller's.</summary>
    private static IEnumerable<string> ReadWithoutSetting(PowerShellNode definition, PowerShellFunction function)
    {
        var read = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var set = function.Parameters.Select(parameter => parameter.Plain).ToHashSet(StringComparer.OrdinalIgnoreCase);

        foreach (var node in definition.Body!.WithinItsOwnCode(intoBlocks: true))
        {
            switch (node)
            {
                case { Kind: "VariableExpression" } when ScopeOf(node.Text) is "" or "using":
                    read.Add(Unscoped(node.Text));
                    break;
                case { Kind: "AssignmentStatement", Operator: "Equals", Left: { } target }:
                    set.UnionWith(SetBy(target));
                    break;
                case { Kind: "ForEachStatement", Left: { } each }:
                    set.Add(each.Text);
                    break;
                case { Kind: "Parameter" }:
                    set.Add(Unscoped(node.Text));
                    break;
            }
        }

        read.ExceptWith(set);
        read.RemoveWhere(name => Automatic.Contains(name) || name.ToLowerInvariant() is "_" or "psitem" or "true" or "false" or "null" or "this");
        return read;
    }

    /// <summary>The plain variables an assignment's left side sets: [int]$x, and each of $a, $b.</summary>
    public static IEnumerable<string> SetBy(PowerShellNode target) => target switch
    {
        { Kind: "VariableExpression" } => ScopeOf(target.Text) is "" or "local" or "private" ? [Unscoped(target.Text)] : [],
        { Kind: "ConvertExpression" or "AttributedExpression", Value: { } inner } => SetBy(inner),
        { Kind: "ArrayLiteral" or "ParenExpression" or "Pipeline" or "CommandExpression" } => target.Inside.SelectMany(SetBy),
        _ => [],
    };

    /// <summary>A type as the analyses know it, from the name it is written with: [Int32], [System.Int32] and [int] are all int.</summary>
    public IrType TypeOf(string written)
    {
        if (written.EndsWith("[]", StringComparison.Ordinal)) return IrType.Named("tuple");

        var name = written.IndexOf('[') is > 0 and var generic ? written[..generic] : written;
        name = name[(name.LastIndexOf('.') + 1)..];
        if (Class(name) is { } own) return IrType.Named(own);

        return IrType.Named(name.ToLowerInvariant() switch
        {
            "int" or "int32" => "int",
            "long" or "int64" => "long",
            "short" or "int16" => "short",
            "byte" => "byte",
            "float" or "single" => "float",
            "double" => "double",
            "decimal" => "decimal",
            "bool" or "boolean" => "bool",
            "string" => "string",
            "array" => "tuple",
            "arraylist" => "ArrayList",
            "list" => "List",
            "hashtable" or "ordered" or "dictionary" or "ordereddictionary" or "sorteddictionary" or "sortedlist" => "Dictionary",
            "queue" => "Queue",
            "stack" => "Stack",
            "hashset" => "HashSet",
            "sortedset" => "SortedSet",
            "linkedlist" => "LinkedList",
            "collection" => "Collection",
            "observablecollection" => "ObservableCollection",
            "pscustomobject" or "psobject" or "object" => "object",
            "math" => "Math",
            "convert" => "Convert",
            "char" => "character",
            _ => name,
        });
    }
}
