namespace FixFinder.Core.Analysis.Frontends;

/// <summary>
/// Run with Windows PowerShell: reads each file with PowerShell's own parser, which runs none of it, and writes what it found
/// as JSON, a file to a line - every piece in the order it is written, each saying by its place in that order which are inside it.
/// </summary>
internal static class PowerShellAstScript
{
    public const string Source = """
        param([string]$Output, [string]$Listing)
        $ErrorActionPreference = 'Stop'
        $invariant = [System.Globalization.CultureInfo]::InvariantCulture
        $needsEscaping = New-Object System.Text.RegularExpressions.Regex '["\\\x00-\x1f\ud800-\udfff]'
        $everyNode = [Func[System.Management.Automation.Language.Ast, bool]] { $true }

        function Format-Text([string]$text) {
            if (-not $needsEscaping.IsMatch($text)) { return '"' + $text + '"' }
            $escaped = New-Object System.Text.StringBuilder
            foreach ($letter in $text.ToCharArray()) {
                $code = [int]$letter
                if ($code -eq 34) { [void]$escaped.Append('\"') }
                elseif ($code -eq 92) { [void]$escaped.Append('\\') }
                elseif ($code -lt 32 -or ($code -ge 0xd800 -and $code -le 0xdfff)) { [void]$escaped.Append('\u').Append($code.ToString('x4')) }
                else { [void]$escaped.Append($letter) }
            }
            return '"' + $escaped.ToString() + '"'
        }

        function Format-Constant($value) {
            if ($null -eq $value) { return 'null,"k":"null"' }
            if ($value -is [string]) { return (Format-Text $value) + ',"k":"text"' }
            $said = [Convert]::ToString($value, $invariant)
            if ($value -is [double] -or $value -is [single]) { return '"' + $value.ToString('R', $invariant) + '","k":"real"' }
            if ($value -is [decimal]) { return '"' + $said + '","k":"decimal"' }
            if ($value -is [ValueType]) { return '"' + $said + '","k":"whole"' }
            return (Format-Text $said) + ',"k":"other"'
        }

        function Write-File([System.IO.StreamWriter]$writer, [string]$path) {
            $tokens = $null
            $mistakes = $null
            $tree = [System.Management.Automation.Language.Parser]::ParseFile($path, [ref]$tokens, [ref]$mistakes)
            $writer.Write('{"path":' + (Format-Text $path))
            if ($mistakes.Count -gt 0) {
                $first = $mistakes[0]
                $writer.Write(',"problem":' + (Format-Text ('line ' + $first.Extent.StartLineNumber + ': ' + ($first.Message -replace '\r?\n', ' '))) + '}')
                return
            }

            # Every node in the order it is written, a node before what is inside it: a node is named by its place in this list.
            # What PowerShell adds itself, such as a constructor's call to its base's, is at no line and is left out.
            $nodes = New-Object 'System.Collections.Generic.List[System.Management.Automation.Language.Ast]'
            foreach ($node in $tree.FindAll($everyNode, $true)) { if ($node.Extent.StartLineNumber -gt 0) { $nodes.Add($node) } }
            $placeOf = New-Object 'System.Collections.Generic.Dictionary[System.Management.Automation.Language.Ast, int]'
            $place = 0
            foreach ($node in $nodes) { $placeOf[$node] = $place; $place++ }

            $writer.Write(',"nodes":[')
            $line = New-Object System.Text.StringBuilder
            $isFirst = $true
            foreach ($node in $nodes) {
                [void]$line.Clear()
                if ($isFirst) { $isFirst = $false } else { [void]$line.Append(',') }
                $kind = $node.GetType().Name
                $extent = $node.Extent
                [void]$line.Append('{"_":"').Append($kind).Append('","s":[').Append($extent.StartLineNumber).Append(',').Append($extent.StartColumnNumber - 1).Append(',').Append($extent.EndLineNumber).Append(',').Append($extent.EndColumnNumber - 1).Append(']')

                # What is inside a node, in the order it is written; what each is for is said below where the order does not say it.
                switch ($kind) {
                    'VariableExpressionAst' { [void]$line.Append(',"v":').Append((Format-Text $node.VariablePath.UserPath)); if ($node.Splatted) { [void]$line.Append(',"splat":true') }; break }
                    'StringConstantExpressionAst' { [void]$line.Append(',"v":').Append((Format-Text $node.Value)); if ($node.StringConstantType -eq 'BareWord') { [void]$line.Append(',"bare":true') }; break }
                    'ConstantExpressionAst' { [void]$line.Append(',"v":').Append((Format-Constant $node.Value)); break }
                    'CommandAst' {
                        [void]$line.Append(',"op":"').Append($node.InvocationOperator).Append('","in":[')
                        $between = ''
                        foreach ($element in $node.CommandElements) { [void]$line.Append($between).Append($placeOf[$element]); $between = ',' }
                        [void]$line.Append(']')
                        if ($node.Redirections.Count -gt 0) { [void]$line.Append(',"redirected":').Append($node.Redirections.Count) }
                        break
                    }
                    'CommandParameterAst' { [void]$line.Append(',"v":').Append((Format-Text $node.ParameterName)); if ($node.Argument) { [void]$line.Append(',"value":').Append($placeOf[$node.Argument]) }; break }
                    'CommandExpressionAst' { [void]$line.Append(',"value":').Append($placeOf[$node.Expression]); if ($node.Redirections.Count -gt 0) { [void]$line.Append(',"redirected":').Append($node.Redirections.Count) }; break }
                    'PipelineAst' {
                        [void]$line.Append(',"in":[')
                        $between = ''
                        foreach ($element in $node.PipelineElements) { [void]$line.Append($between).Append($placeOf[$element]); $between = ',' }
                        [void]$line.Append(']')
                        if ($node.Background) { [void]$line.Append(',"background":true') }
                        break
                    }
                    'AssignmentStatementAst' { [void]$line.Append(',"op":"').Append($node.Operator).Append('","left":').Append($placeOf[$node.Left]).Append(',"right":').Append($placeOf[$node.Right]); break }
                    'BinaryExpressionAst' { [void]$line.Append(',"op":"').Append($node.Operator).Append('","left":').Append($placeOf[$node.Left]).Append(',"right":').Append($placeOf[$node.Right]); break }
                    'UnaryExpressionAst' { [void]$line.Append(',"op":"').Append($node.TokenKind).Append('","value":').Append($placeOf[$node.Child]); break }
                    'ConvertExpressionAst' { [void]$line.Append(',"type":').Append($placeOf[$node.Attribute]).Append(',"value":').Append($placeOf[$node.Child]); break }
                    'AttributedExpressionAst' { [void]$line.Append(',"type":').Append($placeOf[$node.Attribute]).Append(',"value":').Append($placeOf[$node.Child]); break }
                    'TypeConstraintAst' { [void]$line.Append(',"v":').Append((Format-Text $node.TypeName.FullName)); break }
                    'TypeExpressionAst' { [void]$line.Append(',"v":').Append((Format-Text $node.TypeName.FullName)); break }
                    'AttributeAst' {
                        [void]$line.Append(',"v":').Append((Format-Text $node.TypeName.FullName)).Append(',"in":[')
                        $between = ''
                        foreach ($given in $node.PositionalArguments) { [void]$line.Append($between).Append($placeOf[$given]); $between = ',' }
                        [void]$line.Append('],"named":[')
                        $between = ''
                        foreach ($given in $node.NamedArguments) { [void]$line.Append($between).Append($placeOf[$given]); $between = ',' }
                        [void]$line.Append(']')
                        break
                    }
                    'NamedAttributeArgumentAst' { [void]$line.Append(',"v":').Append((Format-Text $node.ArgumentName)).Append(',"value":').Append($placeOf[$node.Argument]); if ($node.ExpressionOmitted) { [void]$line.Append(',"omitted":true') }; break }
                    { $_ -eq 'MemberExpressionAst' -or $_ -eq 'InvokeMemberExpressionAst' } {
                        [void]$line.Append(',"target":').Append($placeOf[$node.Expression]).Append(',"member":').Append($placeOf[$node.Member])
                        if ($node.Static) { [void]$line.Append(',"static":true') }
                        if ($node.NullConditional) { [void]$line.Append(',"maybe":true') }
                        if ($kind -eq 'InvokeMemberExpressionAst') {
                            [void]$line.Append(',"in":[')
                            $between = ''
                            if ($node.Arguments) { foreach ($given in $node.Arguments) { [void]$line.Append($between).Append($placeOf[$given]); $between = ',' } }
                            [void]$line.Append(']')
                        }
                        break
                    }
                    'IndexExpressionAst' { [void]$line.Append(',"target":').Append($placeOf[$node.Target]).Append(',"index":').Append($placeOf[$node.Index]); if ($node.NullConditional) { [void]$line.Append(',"maybe":true') }; break }
                    'HashtableAst' {
                        [void]$line.Append(',"in":[')
                        $between = ''
                        foreach ($pair in $node.KeyValuePairs) { [void]$line.Append($between).Append($placeOf[$pair.Item1]).Append(',').Append($placeOf[$pair.Item2]); $between = ',' }
                        [void]$line.Append(']')
                        break
                    }
                    'IfStatementAst' {
                        [void]$line.Append(',"in":[')
                        $between = ''
                        foreach ($clause in $node.Clauses) { [void]$line.Append($between).Append($placeOf[$clause.Item1]).Append(',').Append($placeOf[$clause.Item2]); $between = ',' }
                        [void]$line.Append(']')
                        if ($node.ElseClause) { [void]$line.Append(',"else":').Append($placeOf[$node.ElseClause]) }
                        break
                    }
                    'SwitchStatementAst' {
                        [void]$line.Append(',"flags":"').Append($node.Flags).Append('","value":').Append($placeOf[$node.Condition]).Append(',"in":[')
                        $between = ''
                        foreach ($clause in $node.Clauses) { [void]$line.Append($between).Append($placeOf[$clause.Item1]).Append(',').Append($placeOf[$clause.Item2]); $between = ',' }
                        [void]$line.Append(']')
                        if ($node.Default) { [void]$line.Append(',"else":').Append($placeOf[$node.Default]) }
                        if ($node.Label) { [void]$line.Append(',"label":').Append((Format-Text $node.Label)) }
                        break
                    }
                    { $_ -eq 'WhileStatementAst' -or $_ -eq 'DoWhileStatementAst' -or $_ -eq 'DoUntilStatementAst' } {
                        [void]$line.Append(',"value":').Append($placeOf[$node.Condition]).Append(',"body":').Append($placeOf[$node.Body])
                        if ($node.Label) { [void]$line.Append(',"label":').Append((Format-Text $node.Label)) }
                        break
                    }
                    'ForStatementAst' {
                        if ($node.Initializer) { [void]$line.Append(',"left":').Append($placeOf[$node.Initializer]) }
                        if ($node.Condition) { [void]$line.Append(',"value":').Append($placeOf[$node.Condition]) }
                        if ($node.Iterator) { [void]$line.Append(',"right":').Append($placeOf[$node.Iterator]) }
                        [void]$line.Append(',"body":').Append($placeOf[$node.Body])
                        if ($node.Label) { [void]$line.Append(',"label":').Append((Format-Text $node.Label)) }
                        break
                    }
                    'ForEachStatementAst' {
                        [void]$line.Append(',"left":').Append($placeOf[$node.Variable]).Append(',"value":').Append($placeOf[$node.Condition]).Append(',"body":').Append($placeOf[$node.Body])
                        if ($node.Label) { [void]$line.Append(',"label":').Append((Format-Text $node.Label)) }
                        if ($node.Flags -ne 'None') { [void]$line.Append(',"flags":"').Append($node.Flags).Append('"') }
                        break
                    }
                    'TryStatementAst' {
                        [void]$line.Append(',"body":').Append($placeOf[$node.Body]).Append(',"in":[')
                        $between = ''
                        foreach ($clause in $node.CatchClauses) { [void]$line.Append($between).Append($placeOf[$clause]); $between = ',' }
                        [void]$line.Append(']')
                        if ($node.Finally) { [void]$line.Append(',"else":').Append($placeOf[$node.Finally]) }
                        break
                    }
                    'CatchClauseAst' {
                        [void]$line.Append(',"body":').Append($placeOf[$node.Body]).Append(',"in":[')
                        $between = ''
                        foreach ($caught in $node.CatchTypes) { [void]$line.Append($between).Append($placeOf[$caught]); $between = ',' }
                        [void]$line.Append(']')
                        break
                    }
                    { $_ -eq 'ReturnStatementAst' -or $_ -eq 'ExitStatementAst' -or $_ -eq 'ThrowStatementAst' } { if ($node.Pipeline) { [void]$line.Append(',"value":').Append($placeOf[$node.Pipeline]) }; break }
                    { $_ -eq 'BreakStatementAst' -or $_ -eq 'ContinueStatementAst' } { if ($node.Label) { [void]$line.Append(',"value":').Append($placeOf[$node.Label]) }; break }
                    'FunctionDefinitionAst' {
                        [void]$line.Append(',"v":').Append((Format-Text $node.Name)).Append(',"body":').Append($placeOf[$node.Body])
                        if ($node.IsFilter) { [void]$line.Append(',"filter":true') }
                        if ($node.IsWorkflow) { [void]$line.Append(',"workflow":true') }
                        if ($node.Parameters) {
                            [void]$line.Append(',"in":[')
                            $between = ''
                            foreach ($taken in $node.Parameters) { [void]$line.Append($between).Append($placeOf[$taken]); $between = ',' }
                            [void]$line.Append(']')
                        }
                        break
                    }
                    'ParameterAst' {
                        [void]$line.Append(',"v":').Append((Format-Text $node.Name.VariablePath.UserPath)).Append(',"in":[')
                        $between = ''
                        foreach ($said in $node.Attributes) { [void]$line.Append($between).Append($placeOf[$said]); $between = ',' }
                        [void]$line.Append(']')
                        if ($node.DefaultValue) { [void]$line.Append(',"value":').Append($placeOf[$node.DefaultValue]) }
                        break
                    }
                    'ScriptBlockAst' {
                        if ($node.ParamBlock) { [void]$line.Append(',"left":').Append($placeOf[$node.ParamBlock]) }
                        [void]$line.Append(',"in":[')
                        $between = ''
                        foreach ($block in @($node.DynamicParamBlock, $node.BeginBlock, $node.ProcessBlock, $node.EndBlock)) { if ($block) { [void]$line.Append($between).Append($placeOf[$block]); $between = ',' } }
                        [void]$line.Append(']')
                        break
                    }
                    'NamedBlockAst' {
                        [void]$line.Append(',"v":"').Append($node.BlockKind).Append('"')
                        if ($node.Unnamed) { [void]$line.Append(',"unnamed":true') }
                        break
                    }
                    'TypeDefinitionAst' {
                        [void]$line.Append(',"v":').Append((Format-Text $node.Name)).Append(',"flags":"').Append($node.TypeAttributes).Append('","bases":[')
                        $between = ''
                        foreach ($base in $node.BaseTypes) { [void]$line.Append($between).Append($placeOf[$base]); $between = ',' }
                        [void]$line.Append('],"in":[')
                        $between = ''
                        foreach ($member in $node.Members) { [void]$line.Append($between).Append($placeOf[$member]); $between = ',' }
                        [void]$line.Append(']')
                        break
                    }
                    'PropertyMemberAst' {
                        [void]$line.Append(',"v":').Append((Format-Text $node.Name))
                        if ($node.PropertyType) { [void]$line.Append(',"type":').Append($placeOf[$node.PropertyType]) }
                        if ($node.InitialValue) { [void]$line.Append(',"value":').Append($placeOf[$node.InitialValue]) }
                        if ($node.IsStatic) { [void]$line.Append(',"static":true') }
                        break
                    }
                    'FunctionMemberAst' {
                        [void]$line.Append(',"v":').Append((Format-Text $node.Name)).Append(',"body":').Append($placeOf[$node.Body])
                        if ($node.ReturnType) { [void]$line.Append(',"type":').Append($placeOf[$node.ReturnType]) }
                        if ($node.IsStatic) { [void]$line.Append(',"static":true') }
                        if ($node.IsConstructor) { [void]$line.Append(',"constructor":true') }
                        [void]$line.Append(',"in":[')
                        $between = ''
                        foreach ($taken in $node.Parameters) { [void]$line.Append($between).Append($placeOf[$taken]); $between = ',' }
                        [void]$line.Append(']')
                        break
                    }
                }

                if ($node.Parent -and $placeOf.ContainsKey($node.Parent)) { [void]$line.Append(',"up":').Append($placeOf[$node.Parent]) }
                [void]$line.Append('}')
                $writer.Write($line.ToString())
            }

            $writer.Write(']}')
        }

        $writer = New-Object System.IO.StreamWriter $Output, $false, (New-Object System.Text.UTF8Encoding $false)
        try {
            foreach ($path in [System.IO.File]::ReadAllLines($Listing)) {
                if ($path.Length -eq 0) { continue }
                Write-File $writer $path
                $writer.Write("`n")
            }
        }
        finally { $writer.Dispose() }
        """;
}
