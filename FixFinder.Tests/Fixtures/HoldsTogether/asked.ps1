function By-Text($Mode) {
    $box = $null
    if ($Mode -eq 'fast') { $box = Get-Date }
    Write-Host one
    if ($Mode -eq 'fast') { return $box.AddDays(1) }
}
function By-TextAndNone($Mode) {
    $box = Get-Date
    if ($Mode -eq 'fast') { $box = $null }
    Write-Host one
    if ($null -eq $Mode) { return $box.AddDays(1) }
}
function Still-Wrong($Mode) {
    $box = $null
    if ($Mode -eq 'fast') { $box = Get-Date }
    if ($Mode -eq 'slow') { return $box.AddDays(1) }  # fails: null-used
}
