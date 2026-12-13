# Exercises the real per-user install locations only on an ephemeral GitHub runner.
[CmdletBinding()]
param()
$ErrorActionPreference = 'Stop'
if ($env:GITHUB_ACTIONS -ne 'true' -or $env:RUNNER_ENVIRONMENT -ne 'github-hosted') {
    throw 'Use build.ps1 -Test -Setup for an isolated test on your own account.'
}
foreach ($dir in "$env:ProgramFiles\Intel\oneAPI", "${env:ProgramFiles(x86)}\Intel\oneAPI") {
    if (Test-Path -LiteralPath $dir) { throw "Found oneAPI at $dir" }
}
if ($env:ONEAPI_ROOT -or (Get-Command icx.exe -ErrorAction SilentlyContinue)) { throw 'oneAPI in environment' }
$dir = "$env:LOCALAPPDATA\Programs\Arcane Desktop"
$exe = "$dir\ArcaneDesktop.exe"
$key = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\ArcaneDesktop'
$link = Join-Path ([Environment]::GetFolderPath('Programs')) 'Arcane Desktop.lnk'
foreach ($path in $dir,$key,$link) {
    if (Test-Path -LiteralPath $path) { throw "Existing installation at $path" }
}
$before = [Environment]::GetEnvironmentVariable('Path','User')
function Invoke-DesktopInstaller([string]$File) {
    $result = Start-Process -FilePath $File -ArgumentList '/S' -Wait -WindowStyle Hidden -PassThru
    if ($result.ExitCode) { throw "Installation exited $($result.ExitCode)" }
}
$build = (Resolve-Path -LiteralPath .\build).Path
$setup = Get-Item "$build\ArcaneDesktop-Setup-x64-*.exe"
$version = ([version](Get-Item "$build\ArcaneDesktop.exe").VersionInfo.FileVersion).ToString(3)
Invoke-DesktopInstaller $setup.FullName
if ((Get-ItemProperty -LiteralPath $key).DisplayVersion -ne $version) { throw 'Registration failed' }
if ((New-Object -ComObject WScript.Shell).CreateShortcut($link).TargetPath -ne $exe) { throw 'Broken Start shortcut' }
if ((Get-FileHash -LiteralPath $exe).Hash -ne (Get-FileHash -LiteralPath "$build\ArcaneDesktop.exe").Hash) {
    throw 'Incorrect payload'
}
# Use the executable actually installed, with the Microsoft desktop runtime alone.
$process = Start-Process -FilePath $exe -PassThru -WindowStyle Hidden
try {
    if (!$process.WaitForInputIdle(30000)) { throw 'No input loop' }
    Start-Sleep -Seconds 2
    $process.Refresh()
    if ($process.HasExited -or $process.MainWindowTitle -ne 'Arcane Desktop') { throw 'Desktop failed to open' }
    if (!$process.CloseMainWindow() -or !$process.WaitForExit(10000) -or $process.ExitCode) { throw 'Shutdown failed' }
} finally { if (!$process.HasExited) { $process.Kill() } }
Set-Content -LiteralPath "$dir\keep.txt" -Value 'owned by user'
Invoke-DesktopInstaller $setup.FullName
Invoke-DesktopInstaller "$dir\Uninstall.exe"
foreach ($path in $exe,$key,$link) {
    if (Test-Path -LiteralPath $path) { throw "Left behind $path" }
}
if (!(Test-Path -LiteralPath "$dir\keep.txt") -or $before -cne [Environment]::GetEnvironmentVariable('Path','User')) {
    throw 'User file or PATH changed'
}
Write-Host "PASS Windows x64 $version without oneAPI, real setup, launch, reinstall and removal"
