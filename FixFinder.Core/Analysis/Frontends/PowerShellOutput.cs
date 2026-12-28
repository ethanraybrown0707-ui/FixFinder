namespace FixFinder.Core.Analysis.Frontends;

/// <summary>
/// Which statements put something out. A PowerShell function gives back everything its statements put out on the way, not only
/// what return is written with, so what a call gives is known only when a single statement can have given it.
/// </summary>
internal static class PowerShellOutput
{
    /// <summary>PowerShell's own commands that put nothing out unless asked to with -PassThru.</summary>
    private static readonly HashSet<string> GiveNothing = new(StringComparer.OrdinalIgnoreCase)
    {
        "Out-Null", "Write-Host", "Write-Verbose", "Write-Warning", "Write-Error", "Write-Debug", "Write-Information", "Write-Progress", "Out-File", "Set-Content", "Add-Content",
        "Clear-Content", "Start-Sleep", "Import-Module", "Remove-Module", "Set-StrictMode", "Remove-Item", "Set-Location", "Push-Location", "Pop-Location", "Export-Csv",
        "Clear-Host", "Set-Variable", "New-Variable", "Remove-Variable", "Clear-Variable", "Set-Item", "Set-ItemProperty", "Remove-ItemProperty", "Copy-Item", "Move-Item",
        "Rename-Item", "Set-Alias", "New-Alias", "Out-Default", "Out-Host", "Out-Printer", "Write-EventLog", "Export-Clixml", "Set-Acl", "Set-Service", "Start-Service",
        "Stop-Service", "Restart-Service", "Stop-Process", "Start-Process", "Export-ModuleMember", "Set-PSDebug", "Set-ExecutionPolicy", "sleep", "cd", "rm", "del", "cp", "mv",
    };

    public static bool AnyIn(IEnumerable<PowerShellNode> statements, PowerShellNames names) => statements.Any(statement => MayPutOut(statement, names));

    /// <summary>Whether running a statement may put something out, whatever return is written with aside.</summary>
    public static bool MayPutOut(PowerShellNode statement, PowerShellNames names) => statement.Kind switch
    {
        "Pipeline" => LastMayPutOut(statement, names),
        "CommandExpression" => statement.Value is { } value && !IsForItsEffect(value),
        "AssignmentStatement" or "FunctionDefinition" or "TypeDefinition" or "ReturnStatement" or "ThrowStatement" or "ExitStatement" or "BreakStatement" or "ContinueStatement"
            or "ParamBlock" or "UsingStatement" => false,
        "IfStatement" or "SwitchStatement" => Blocks(statement).Any(block => AnyIn(block.Inside, names)),
        "WhileStatement" or "DoWhileStatement" or "DoUntilStatement" or "ForStatement" or "ForEachStatement" => statement.Body is { } body && AnyIn(body.Inside, names),
        "TryStatement" => AnyIn(statement.Body!.Inside, names) || statement.Else is { } last && AnyIn(last.Inside, names) ||
                          statement.Items.Any(clause => clause.Body is { } handled && AnyIn(handled.Inside, names)),
        "TrapStatement" => statement.Inside.Where(node => node.Kind == "StatementBlock").Any(block => AnyIn(block.Inside, names)),
        _ => true,
    };

    /// <summary>The blocks an if or a switch chooses between, its else or default last.</summary>
    public static IEnumerable<PowerShellNode> Blocks(PowerShellNode choice)
    {
        for (var at = 1; at < choice.Items.Count; at += 2) yield return choice.Items[at];
        if (choice.Else is { } otherwise) yield return otherwise;
    }

    private static bool LastMayPutOut(PowerShellNode pipeline, PowerShellNames names)
    {
        if (pipeline.Items is not [.., var last]) return false;
        if (last.Kind == "CommandExpression") return MayPutOut(last, names);
        if (last is not { Kind: "Command", Operator: "Unknown", Items: [{ Kind: "StringConstantExpression", Text: var command }, ..] }) return true;

        // ForEach-Object puts out what its block does.
        if (command.ToLowerInvariant() is "foreach-object" or "foreach" or "%" && !names.Defines(command) && last.Items is [_, { Kind: "ScriptBlockExpression", Inside: [var block] }])
            return block.Items.Any(named => AnyIn(named.Inside, names) || named.WithinItsOwnCode().Any(node => node is { Kind: "ReturnStatement", Value: not null }));

        if (names.Function(command) is { } own) return pipeline.Items.Count > 1 || !names.GivesNothing(own);
        return names.Defines(command) || !GiveNothing.Contains(command) || last.Items.Any(word => word is { Kind: "CommandParameter" } && word.Text.StartsWith("Pass", StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>$i++ on its own, and [void] before anything, put nothing out.</summary>
    private static bool IsForItsEffect(PowerShellNode expression) =>
        expression is { Kind: "UnaryExpression", Operator: "PlusPlus" or "MinusMinus" or "PostfixPlusPlus" or "PostfixMinusMinus" } ||
        expression is { Kind: "ConvertExpression", Type.Text: var type } && type.ToLowerInvariant() is "void" or "system.void";
}
