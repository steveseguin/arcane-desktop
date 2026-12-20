[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$Nsis,
    [Parameter(Mandatory)][string]$Version
)
$ErrorActionPreference = 'Stop'
if (![Environment]::Is64BitProcess) { throw 'Run tests in 64-bit Windows PowerShell.' }
$root = Split-Path -Parent $PSScriptRoot
$test = "$root\build\test install"
$key = 'HKCU:\Software\ArcaneDesktopSetupSmoke'
if ((Test-Path -LiteralPath $test) -or (Test-Path -LiteralPath $key)) {
    throw 'Check previous installer test state first.'
}
function Invoke-DesktopSetup([string]$File) {
    $process = Start-Process -FilePath $File -ArgumentList '/S' -WindowStyle Hidden -Wait -PassThru
    if ($process.ExitCode) { throw "Setup returned $($process.ExitCode)." }
}

& $Nsis /V2 /DSMOKE "/DVERSION=$Version" "$root\installer.nsi"
if ($LASTEXITCODE) { throw 'Test setup build failed.' }
Invoke-DesktopSetup "$root\build\test-setup.exe"
if ((Get-ItemProperty -LiteralPath $key).InstallLocation -ne $test) { throw 'Unexpected location.' }
$sentinel = "$test\keep.txt"
Set-Content -LiteralPath $sentinel -Value 'This file belongs to the user.'
Invoke-DesktopSetup "$root\build\test-setup.exe"
if ((Get-ItemProperty -LiteralPath $key).DisplayVersion -ne $Version) { throw 'Unexpected version.' }
$expected = (Get-FileHash -LiteralPath "$root\build\ArcaneDesktop.exe").Hash
if ((Get-FileHash -LiteralPath "$test\ArcaneDesktop.exe").Hash -ne $expected) { throw 'Unexpected executable.' }
function Assert-SetupBlocked([string]$Reason) {
    $blocked = Start-Process -FilePath "$root\build\test-setup.exe" -ArgumentList '/S' -WindowStyle Hidden -Wait -PassThru
    if ($blocked.ExitCode -ne 2 -or (Get-FileHash -LiteralPath "$test\ArcaneDesktop.exe").Hash -ne $expected -or
        (Get-ItemProperty -LiteralPath $key).DisplayVersion -ne $Version) { throw "Setup did not stop cleanly for a $Reason executable." }
}
# Both a running copy and a read-only file must block a silent upgrade.
$lock = [IO.File]::Open("$test\ArcaneDesktop.exe", 'Open', 'Read', 'Read')
try { Assert-SetupBlocked 'locked' } finally { $lock.Dispose() }
$program = Get-Item -LiteralPath "$test\ArcaneDesktop.exe"
$program.IsReadOnly = $true
try { Assert-SetupBlocked 'read-only' } finally { $program.IsReadOnly = $false }
Invoke-DesktopSetup "$root\build\test-setup.exe"
Write-Host 'PASS setup stops for locked and read-only files and finishes once writable'
$link = (New-Object -ComObject WScript.Shell).CreateShortcut("$test\Arcane Desktop.lnk")
if ($link.TargetPath -ne "$test\ArcaneDesktop.exe") { throw 'Unexpected shortcut target.' }
& "$root\build\Smoke.exe" --installed-mcp $link.TargetPath
if ($LASTEXITCODE) { throw 'The installed adapter failed MCP discovery.' }
Invoke-DesktopSetup "$test\Uninstall.exe"
if ((Test-Path -LiteralPath $key) -or !(Test-Path -LiteralPath $sentinel) -or
    (Get-ChildItem -Force -LiteralPath $test).Count -ne 1) { throw 'Unexpected uninstall state.' }
Remove-Item -LiteralPath $sentinel
[IO.Directory]::Delete($test, $false)
Remove-Item -LiteralPath "$root\build\test-setup.exe"
Write-Host 'PASS isolated install, reinstall, shortcut and uninstall, including user file preservation'
