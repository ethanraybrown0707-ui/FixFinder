<#
.SYNOPSIS
  Publishes Axiom as a single self-contained exe - Axiom.exe - and signs it.

.DESCRIPTION
  Produces one file with the .NET runtime and the window's drawing library bundled inside, so it runs on a machine with no
  .NET installed. That is what makes it worth doing at all - a framework-dependent
  exe is a few hundred KB but is just a launcher for a runtime that has to already be there, which
  is no more portable than the DLL it replaces.

  Compression is off unless -Compress is given. A compressed exe is less than half the size, but
  the .NET code in it - Axiom's and .NET's own - is unpacked into memory as it starts; from an exe
  that is not compressed it is read from the disk a part at a time, as each is needed, and Windows
  can drop those parts again when memory runs short. On an older computer the memory is what is
  short. Measured here on 2026-12-11, built with .NET 8, from starting the exe to its first page
  being there, the middle of five tries each: compressed, 73.1 MB, open in 0.92 s holding 242 MB;
  not compressed, 163.8 MB, open in 0.72 s holding 131 MB.

  -ReadyToRun compiles Axiom's code to machine code as it is built, so less of it is compiled as
  it runs: not compressed, it opened in 0.59 s holding 145 MB, from an exe of 247.6 MB.

  Built with .NET 10 and not compressed, measured later the same day in turn with that .NET 8
  exe, which then opened in 0.88 s holding 130 MB: the 64-bit exe, 151.5 MB, opened in 0.86 s
  holding 129 MB, and the 32-bit one, 144.1 MB, in 0.88 s holding 119 MB.

  All of these had the window Axiom had until version 6.6. README.md, under On an older computer, has what
  the exe with the window that took its place measured.

  The exe is Authenticode-signed with the same local certificate the Debug DLLs use. Read the
  warning printed at the end before assuming that makes them runnable everywhere: local trust
  satisfies an Application Control policy, and it does not satisfy Smart App Control, which
  judges by reputation rather than by signature.

.PARAMETER Runtime
  The Windows the exe is for: win-x64, the default, for 64-bit Windows on an Intel or AMD processor, win-arm64
  for Windows on an Arm one, or win-x86 for 32-bit Windows, which .NET 10 supports too. An exe for anything but
  win-x64 is written to publish-<runtime>, as
  publish-win-x86\Axiom.exe, so the 64-bit exe stays in publish, where make-shortcut.ps1 looks for it.

.PARAMETER CertificateSubject
  Which certificate to sign with, for example "CN=Your Name". Defaults to the
  FIXFINDER_CERT_SUBJECT environment variable, and failing that to the newest code-signing
  certificate in the personal store - so a fresh clone works without editing anything.

.PARAMETER Version
  The release being built, for example 2.4.1: the exe's file version, and the version a report
  saved as a web page names at its foot, with the commit after it. Left out, the build is numbered
  1.0.0, as .NET numbers a build nobody has given a version.
#>
[CmdletBinding()]
param(
    [string]$Configuration = "Release",
    [string]$Runtime = "win-x64",

    [ValidatePattern('^\d+\.\d+\.\d+$')]
    [string]$Version,

    # Skip the runtime bundle: much smaller, but requires the .NET 10 runtime installed.
    [switch]$FrameworkDependent,

    # Compress the bundle: less than half the size, for sharing, but it holds more memory and opens more slowly.
    [switch]$Compress,

    # Compile Axiom's code to machine code as it is built: it opens sooner, from a larger exe.
    [switch]$ReadyToRun,

    [switch]$SkipSigning,

    [string]$CertificateSubject = $env:FIXFINDER_CERT_SUBJECT
)

$ErrorActionPreference = "Stop"

$root = $PSScriptRoot
$output = if ($Runtime -eq "win-x64") { Join-Path $root "publish" } else { Join-Path $root "publish-$Runtime" }

# The application: its project, the exe dotnet names after its assembly, and the name a person sees. AxiomApp is
# the assembly, but the thing a person double-clicks should just be Axiom.
$applications = @(
    @{ Project = "FixFinder.App\FixFinder.App.csproj"; Built = "AxiomApp.exe"; Final = "Axiom.exe" }
)

foreach ($application in $applications) {
    $projectPath = Join-Path $root $application.Project
    if (-not (Test-Path $projectPath)) { throw "Not found: $projectPath" }
}

Write-Host ""
Write-Host "Publishing Axiom ($Configuration, $Runtime, $(if ($FrameworkDependent) { 'framework-dependent' } else { 'self-contained' })$(if ($Compress -and -not $FrameworkDependent) { ', compressed' })$(if ($ReadyToRun) { ', ReadyToRun' }))..."
Write-Host ""

# Everything except Logs, which is not ours to throw away: it is the record of what Axiom
# ran and what it wrote, for a tool whose whole job is modifying source. Keeping it also means a
# republish no longer fails outright when the app happens to be open holding today's log.
if (Test-Path $output) {
    Get-ChildItem $output -Force |
        Where-Object { $_.Name -ne "Logs" } |
        Remove-Item -Recurse -Force
}

$sharedArguments = @(
    "-c", $Configuration,
    "-r", $Runtime,
    "-o", $output,
    "--nologo",
    "-p:PublishSingleFile=true",
    "-p:IncludeNativeLibrariesForSelfExtract=true",
    "-p:DebugType=embedded",
    "-p:SatelliteResourceLanguages=en"
)

if ($Version) { $sharedArguments += "-p:Version=$Version" }
if ($ReadyToRun) { $sharedArguments += "-p:PublishReadyToRun=true" }

if ($FrameworkDependent) {
    $sharedArguments += "--self-contained:false"
} else {
    $sharedArguments += "--self-contained:true"
    # Compression only applies to a self-contained bundle.
    if ($Compress) { $sharedArguments += "-p:EnableCompressionInSingleFile=true" }
}

$finishedExes = @()

foreach ($application in $applications) {
    & dotnet publish (Join-Path $root $application.Project) @sharedArguments
    if ($LASTEXITCODE -ne 0) { throw "dotnet publish of $($application.Project) failed with exit code $LASTEXITCODE" }

    $published = Join-Path $output $application.Built
    $final = Join-Path $output $application.Final

    if (-not (Test-Path $published)) { throw "Expected $published but it was not produced" }
    if (Test-Path $final) { Remove-Item $final -Force }
    Move-Item $published $final

    $finishedExes += $final
}

# Signing comes after the rename: Authenticode covers the file's bytes, and renaming afterwards
# would be fine, but signing the final artifact keeps "what was signed" unambiguous.
if (-not $SkipSigning) {
    # -CodeSigningCert is a dynamic parameter from the certificate provider and is not always
    # available; where it is missing the call throws rather than returning nothing. Publishing
    # unsigned is a warning, not a failure, so the lookup must degrade to "no certificate".
    $candidates = @()

    try { $candidates = @(Get-ChildItem Cert:\CurrentUser\My -CodeSigningCert -ErrorAction Stop) }
    catch { $candidates = @() }

    $candidates = $candidates | Sort-Object NotAfter -Descending
    if ($CertificateSubject) { $candidates = $candidates | Where-Object { $_.Subject -eq $CertificateSubject } }

    $cert = $candidates | Select-Object -First 1

    if ($cert) {
        foreach ($finishedExe in $finishedExes) {
            $sig = Set-AuthenticodeSignature -FilePath $finishedExe -Certificate $cert -HashAlgorithm SHA256
            Write-Host "Signed $(Split-Path $finishedExe -Leaf): $($sig.Status)  [$($cert.Subject)]"
        }
    } else {
        Write-Warning "No code-signing certificate found - the exes are unsigned."
    }
}

Write-Host ""
foreach ($finishedExe in $finishedExes) {
    $size = [Math]::Round((Get-Item $finishedExe).Length / 1MB, 1)
    Write-Host "Built: $finishedExe  ($size MB)"
}

$finalNames = $applications | ForEach-Object { $_.Final }
$extra = Get-ChildItem $output -File | Where-Object { $finalNames -notcontains $_.Name }
if ($extra) {
    Write-Host ""
    Write-Host "Alongside them:"
    $extra | ForEach-Object { Write-Host ("  {0}  ({1:N0} bytes)" -f $_.Name, $_.Length) }
}

Write-Host ""
Write-Host "Note: this machine enforces Smart App Control, which judges an executable by"
Write-Host "reputation rather than by signature. A self-signed exe has none, so Windows may"
Write-Host "refuse to start these here even though they are signed and the certificate is"
Write-Host "trusted locally. If that happens, run-fixfinder.cmd still works - it launches the"
Write-Host "DLL through dotnet.exe, which is already trusted."
Write-Host ""
