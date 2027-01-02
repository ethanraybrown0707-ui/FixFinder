<#
.SYNOPSIS
  Opens a built Axiom.exe as a person would, three times, and fails unless its window comes up and is still there five seconds later.

.DESCRIPTION
  Says how long the window took and the memory it held, as open-packaged-axiom.sh does on Linux and macOS.
#>
param([Parameter(Mandatory)][string]$Program)

$ErrorActionPreference = "Stop"
$env:AXIOM_DATA_FOLDER = Join-Path ([IO.Path]::GetTempPath()) "axiom-opened-on-ci"

foreach ($try in 1..3) {
    $sinceStarted = [Diagnostics.Stopwatch]::StartNew()
    $axiom = Start-Process -FilePath $Program -PassThru

    while (-not $axiom.HasExited -and $axiom.MainWindowHandle -eq 0 -and $sinceStarted.Elapsed.TotalSeconds -lt 60) {
        Start-Sleep -Milliseconds 50
        $axiom.Refresh()
    }
    if ($axiom.HasExited) { throw "Axiom stopped with exit code $($axiom.ExitCode) before its window came up." }
    if ($axiom.MainWindowHandle -eq 0) { $axiom.Kill(); throw "Axiom's window did not come up within a minute." }
    "try ${try}: its window was there after {0:n2} s" -f $sinceStarted.Elapsed.TotalSeconds

    Start-Sleep -Seconds 5
    $axiom.Refresh()
    if ($axiom.HasExited) { throw "Axiom stopped by itself with exit code $($axiom.ExitCode) after its window came up." }
    "try ${try}: {0:n0} MB held" -f ($axiom.WorkingSet64 / 1MB)

    $axiom.Kill()
    $axiom.WaitForExit()
}
