namespace FixFinder.Core.Analysis.Dynamic;

/// <summary>
/// The PowerShell script <see cref="PowerShellConfirmation"/> calls a program's function with. It reads the copy of the file
/// with PowerShell's own parser, and calls the function only where it, and every function of the file it can come to call, does
/// nothing but work out values: every command, type and kind of statement in them is on the script's lists. It then loads those
/// functions, in a session of their own and on the lines they are written on, makes the call, and says each error it gave.
/// </summary>
internal static class PowerShellTrialScript
{
    /// <summary>What each line the script says of the call starts with.</summary>
    public const string Said = "FIXFINDER|";

    /// <summary>Said just before the call is made; a function that is not called has nothing said of it.</summary>
    public const string Calling = "calling";

    /// <summary>Said once the function has come back, whatever errors it gave on the way.</summary>
    public const string CameBack = "came back";

    /// <summary>Said where any error happened on the way, one the function caught or silenced among them.</summary>
    public const string MetAnError = "met an error";

    /// <summary>What an error starts with, before its line and its message.</summary>
    public const string Error = "error";

    public const string Source = $$"""
        # Calls one function of a PowerShell file with the values given, and says what errors it gave and on which lines - but only
        # where all the function does, and all that the file's functions it calls do, is work out values.
        param([string]$Copy, [string]$FunctionName, [string]$EncodedCall)

        $said = '{{Said}}'
        $call = [Text.Encoding]::UTF8.GetString([Convert]::FromBase64String($EncodedCall))

        $commandsThatOnlyWorkOutValues = 'Write-Output', 'Write-Host', 'Write-Verbose', 'Write-Debug', 'Write-Warning', 'Write-Information', 'Write-Error',
            'Out-Null', 'Out-String', 'ForEach-Object', 'Where-Object', 'Select-Object', 'Sort-Object', 'Measure-Object', 'Group-Object', 'Compare-Object',
            'New-Object', 'New-TimeSpan', 'Get-Date', 'Get-Random', 'ConvertTo-Json', 'ConvertFrom-Json', 'ConvertTo-Csv', 'ConvertFrom-Csv', 'Set-StrictMode',
            '%', '?', 'foreach', 'where', 'select', 'sort', 'measure', 'group', 'echo', 'write'

        $typesOfPlainValues = 'int', 'int16', 'int32', 'int64', 'long', 'short', 'byte', 'uint16', 'uint32', 'uint64', 'double', 'float', 'single', 'decimal', 'bigint', 'math', 'bool',
            'boolean', 'char', 'string', 'object', 'array', 'hashtable', 'ordered', 'pscustomobject', 'psobject', 'switch', 'void', 'regex', 'datetime', 'timespan', 'convert',
            'text.stringbuilder', 'collections.arraylist', 'collections.hashtable', 'collections.queue', 'collections.stack', 'collections.generic.list',
            'collections.generic.dictionary', 'collections.generic.hashset', 'collections.generic.queue', 'collections.generic.stack', 'collections.generic.keyvaluepair',
            'collections.ienumerable', 'collections.idictionary', 'stringcomparison', 'stringsplitoptions', 'midpointrounding', 'globalization.cultureinfo',
            'exception', 'argumentexception', 'argumentnullexception', 'argumentoutofrangeexception', 'invalidoperationexception', 'dividebyzeroexception', 'formatexception',
            'cmdletbinding', 'parameter', 'alias', 'outputtype', 'allownull', 'allowemptystring', 'allowemptycollection', 'validateset', 'validaterange', 'validatelength',
            'validatecount', 'validatepattern', 'validatescript', 'validatenotnull', 'validatenotnullorempty'

        # What reaches past the values a function is given: PowerShell itself, the console, the program's own files.
        $namesOfMoreThanValues = 'executioncontext', 'host', 'pscmdlet', 'myinvocation', 'psscriptroot', 'pscommandpath', 'stacktrace', 'profile'

        function Test-PlainType([System.Management.Automation.Language.ITypeName]$Type) {
            if ($Type -is [System.Management.Automation.Language.ArrayTypeName]) { return Test-PlainType $Type.ElementType }
            if ($Type -is [System.Management.Automation.Language.GenericTypeName]) {
                if (-not (Test-PlainType $Type.TypeName)) { return $false }
                foreach ($argument in $Type.GenericArguments) { if (-not (Test-PlainType $argument)) { return $false } }
                return $true
            }
            return $typesOfPlainValues -contains ($Type.FullName -replace '^System\.', '')
        }

        # The functions of the file a piece of it calls; $null where the piece does anything but work out values.
        function Get-FunctionsCalled([System.Management.Automation.Language.Ast]$Piece, $FunctionsOfTheFile) {
            $called = New-Object System.Collections.ArrayList
            foreach ($part in $Piece.FindAll({ $true }, $true)) {
                switch ($part.GetType().Name) {
                    'CommandAst' {
                        $name = $part.GetCommandName()
                        if (-not $name) { return $null }
                        if ($FunctionsOfTheFile.ContainsKey($name)) { [void]$called.Add($name); continue }
                        if ($commandsThatOnlyWorkOutValues -notcontains $name) { return $null }
                        if ($name -eq 'New-Object') {
                            $given = @($part.CommandElements | Select-Object -Skip 1)
                            $named = @($given | Where-Object { $_ -is [System.Management.Automation.Language.CommandParameterAst] } | ForEach-Object { $_.ParameterName })
                            if (@($named | Where-Object { 'TypeName', 'ArgumentList', 'Property' -notcontains $_ }).Count -gt 0) { return $null }
                            $type = $given | Where-Object { $_ -isnot [System.Management.Automation.Language.CommandParameterAst] } | Select-Object -First 1
                            if ($type -isnot [System.Management.Automation.Language.StringConstantExpressionAst]) { return $null }
                            $typeName = ([System.Management.Automation.Language.Parser]::ParseInput("[$($type.Value)]", [ref]$null, [ref]$null)).Find({ $args[0] -is [System.Management.Automation.Language.TypeExpressionAst] }, $true)
                            if (-not $typeName -or -not (Test-PlainType $typeName.TypeName)) { return $null }
                        }
                    }
                    { $_ -in 'TypeExpressionAst', 'TypeConstraintAst', 'AttributeAst' } { if (-not (Test-PlainType $part.TypeName)) { return $null } }
                    'VariableExpressionAst' {
                        if ($part.VariablePath.IsDriveQualified -or $namesOfMoreThanValues -contains $part.VariablePath.UserPath) { return $null }
                    }
                    'InvokeMemberExpressionAst' { if ($part.Member -isnot [System.Management.Automation.Language.StringConstantExpressionAst]) { return $null } }
                    { $_ -in 'FileRedirectionAst', 'ExitStatementAst', 'UsingExpressionAst', 'TypeDefinitionAst', 'ConfigurationDefinitionAst', 'DynamicKeywordStatementAst', 'DataStatementAst' } { return $null }
                }
            }
            return , $called
        }

        $problems = $null
        $program = [System.Management.Automation.Language.Parser]::ParseFile($Copy, [ref]$null, [ref]$problems)
        if ($problems.Count -gt 0 -or $program.BeginBlock -or $program.ProcessBlock -or $program.DynamicParamBlock -or -not $program.EndBlock) { exit }

        $statements = @($program.EndBlock.Statements)
        $functions = @{}
        foreach ($statement in $statements) {
            if ($statement -is [System.Management.Automation.Language.FunctionDefinitionAst]) { $functions[$statement.Name] = $statement }
        }

        # A name given a plain value at the top of the file is kept, as its functions may read it.
        $kept = New-Object System.Collections.ArrayList
        foreach ($statement in $statements) {
            $isAPlainValue = $statement -is [System.Management.Automation.Language.AssignmentStatementAst] -and
                $statement.Right -is [System.Management.Automation.Language.CommandExpressionAst] -and
                -not $statement.Find({ $args[0] -is [System.Management.Automation.Language.CommandAst] -or $args[0] -is [System.Management.Automation.Language.InvokeMemberExpressionAst] }, $true) -and
                $null -ne (Get-FunctionsCalled $statement @{})
            if ($isAPlainValue) { [void]$kept.Add($statement) }
        }

        # The function called, and every function of the file it can come to call, looked through before any of it runs.
        $toLookAt = New-Object System.Collections.Queue
        $lookedAt = @{}
        $toLookAt.Enqueue($FunctionName)
        while ($toLookAt.Count -gt 0) {
            $name = $toLookAt.Dequeue()
            if ($lookedAt.ContainsKey($name)) { continue }
            if (-not $functions.ContainsKey($name)) { exit }
            $lookedAt[$name] = $true
            [void]$kept.Add($functions[$name])
            $called = Get-FunctionsCalled $functions[$name] $functions
            if ($null -eq $called) { exit }
            foreach ($other in $called) { $toLookAt.Enqueue($other) }
        }

        # Everything else is left as spaces, so what is kept stays on the lines it was on.
        $text = $program.Extent.StartScriptPosition.GetFullScript()
        $definitions = ($text -replace '[^\r\n]', ' ').ToCharArray()
        foreach ($part in $kept) {
            for ($at = $part.Extent.StartOffset; $at -lt $part.Extent.EndOffset; $at++) { $definitions[$at] = $text[$at] }
        }
        $definitionsFile = Join-Path (Split-Path $Copy) 'definitions.ps1'
        [IO.File]::WriteAllText($definitionsFile, (New-Object string (, $definitions)), (New-Object Text.UTF8Encoding $true))

        $session = [powershell]::Create()
        [void]$session.AddScript(". '" + $definitionsFile.Replace("'", "''") + "'", $false)
        try { [void]$session.Invoke() } catch { exit }
        if ($session.Streams.Error.Count -gt 0) { exit }

        function Write-ErrorGiven($Record) {
            $line = if ($Record.InvocationInfo -and $Record.InvocationInfo.ScriptName -eq $definitionsFile) { $Record.InvocationInfo.ScriptLineNumber } else { 0 }
            [Console]::Out.WriteLine($said + "error|$line|" + ($Record.Exception.Message -replace '[\r\n]+', ' '))
        }

        [Console]::Out.WriteLine($said + 'calling')
        $session.Commands.Clear()
        $errorsBefore = @($session.Runspace.SessionStateProxy.GetVariable('Error')).Count
        [void]$session.AddScript($call, $false)
        $thrown = $null
        try { [void]$session.Invoke() } catch { $thrown = $_.Exception.InnerException }
        foreach ($record in $session.Streams.Error) { Write-ErrorGiven $record }
        if ($thrown -and $thrown.ErrorRecord) { Write-ErrorGiven $thrown.ErrorRecord }
        elseif ($thrown) { [Console]::Out.WriteLine($said + 'error|0|' + ($thrown.Message -replace '[\r\n]+', ' ')) }

        # An error the function caught, or was told to say nothing of, still went into $Error.
        if (@($session.Runspace.SessionStateProxy.GetVariable('Error')).Count -gt $errorsBefore) { [Console]::Out.WriteLine($said + 'met an error') }
        [Console]::Out.WriteLine($said + 'came back')
        """;
}
