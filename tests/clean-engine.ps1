# This test changes a disposable runner's real HKCU and installation directory.
$ErrorActionPreference = 'Stop'
if ($env:GITHUB_ACTIONS -ne 'true' -or $env:RUNNER_ENVIRONMENT -ne 'github-hosted') {
    throw 'Requires a disposable GitHub-hosted Windows runner.'
}
$dir = "$env:LOCALAPPDATA\Programs\Arcane"
$key = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\ArcaneEngine'
$run = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run'
function Get-ArcaneUpdate { (Get-ItemProperty -LiteralPath $run -ErrorAction SilentlyContinue).ArcaneEngineUpdateCheck }
function Get-UserPath { [Environment]::GetEnvironmentVariable('Path','User') }
function Invoke-EngineSetup([string]$File) {
    $p = Start-Process -FilePath $File -ArgumentList '/S' -WindowStyle Hidden -Wait -PassThru
    if ($p.ExitCode) { throw "Installer exited $($p.ExitCode)" }
}
foreach ($path in $dir,$key,"$env:ProgramFiles\Intel\oneAPI","${env:ProgramFiles(x86)}\Intel\oneAPI") {
    if (Test-Path -LiteralPath $path) { throw "Existing installation at $path" }
}
if ((Get-ArcaneUpdate) -or $env:ONEAPI_ROOT -or (Get-Command icx.exe -ErrorAction SilentlyContinue)) {
    throw 'Existing runtime or update check'
}
$before = Get-UserPath
$setup = (Resolve-Path .\engine-setup.exe).Path
Invoke-EngineSetup $setup
$installed = Get-ItemProperty -LiteralPath $key
$expected = if ($before) { "$before;$dir" } else { $dir }
if ($installed.Target -ne 'xe-lpg' -or $installed.InstallLocation -ne $dir -or (Get-UserPath) -cne $expected -or
    (Get-ArcaneUpdate) -notlike '*ArcaneSetupHelper.exe" check xe-lpg *') { throw 'Wrong default installer preferences' }
$env:Path = "$env:SystemRoot\System32;$env:SystemRoot"
$help = & "$dir\arcane.exe" --help
if ($LASTEXITCODE -or $help[0] -notmatch 'Xe-LPG SIMD') { throw 'Missing engine runtime' }
$helper = [Reflection.Assembly]::Load([IO.File]::ReadAllBytes("$dir\ArcaneSetupHelper.exe"))
$method = $helper.GetType('SetupHelper').GetMethod('Latest', [Reflection.BindingFlags]'NonPublic,Static')
$feed = '[{"prerelease":true,"assets":[{"name":"Arcane-Setup-x64-xe-lpg-9.0.0.exe"}]},{"assets":[{"name":"Arcane-Setup-x64-xe-lpg-0.3.0.exe"},{"name":"Arcane-Setup-x64-b70-0.4.0.exe"}]}]'
if ($method.Invoke($null, @($feed,'xe-lpg',[version]'0.1.0')).ToString() -ne '0.3.0') { throw 'Update selection' }
Invoke-EngineSetup $setup
if ((Get-UserPath) -cne $expected) { throw 'Duplicate PATH' }
Set-ItemProperty $key -Name PathEnabled -Value 0
Set-ItemProperty $key -Name UpdatesEnabled -Value 0
Invoke-EngineSetup $setup
if ((Get-UserPath) -cne $before -or (Get-ArcaneUpdate)) { throw 'Upgrade ignored saved preferences' }
Set-Content "$dir\keep.txt" 'user data'
Invoke-EngineSetup "$dir\Uninstall.exe"
if ((Test-Path $key) -or (Test-Path "$dir\arcane.exe") -or !(Test-Path "$dir\keep.txt") -or
    (Get-ArcaneUpdate) -or (Get-UserPath) -cne $before) { throw 'Uninstall failed' }
Write-Host 'PASS no-oneAPI runtime startup, default PATH, sign-in registration, offline update matching, reinstall, opt-out and removal'
