# This test changes a disposable runner's real HKCU and installation directory.
param([switch]$Combined)
$ErrorActionPreference = 'Stop'
if ($env:GITHUB_ACTIONS -ne 'true' -or $env:RUNNER_ENVIRONMENT -ne 'github-hosted') {
    throw 'Requires a disposable GitHub-hosted Windows runner.'
}
$dir = "$env:LOCALAPPDATA\Programs\Arcane"
$key = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\ArcaneEngine'
$run = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run'
function Get-ArcaneUpdate { (Get-ItemProperty -LiteralPath $run -ErrorAction SilentlyContinue).ArcaneEngineUpdateCheck }
function Get-UserPath { [Environment]::GetEnvironmentVariable('Path','User') }
function Invoke-EngineSetup([string]$File, [string]$Target = 'xe-lpg') {
    $options = '/S'
    if ($Combined -and $File -eq $setup) { $options += " /ENGINE=$Target" }
    $p = Start-Process -FilePath $File -ArgumentList $options -WindowStyle Hidden -Wait -PassThru
    if ($p.ExitCode) { throw "$File ($options) exited $($p.ExitCode)" }
}
foreach ($path in $dir,$key,"$env:ProgramFiles\Intel\oneAPI","${env:ProgramFiles(x86)}\Intel\oneAPI") {
    if (Test-Path -LiteralPath $path) { throw "Existing installation at $path" }
}
if ((Get-ArcaneUpdate) -or $env:ONEAPI_ROOT -or (Get-Command icx.exe -ErrorAction SilentlyContinue)) {
    throw 'Existing runtime or update check'
}
$before = Get-UserPath
$setup = (Resolve-Path .\engine-setup.exe).Path
$desktop = "$env:LOCALAPPDATA\Programs\Arcane Desktop"
if ($Combined) {
    # Exercise the public upgrade path only on this disposable release runner.
    $desktopKey = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\ArcaneDesktop'
    $prefs = "$env:LOCALAPPDATA\Arcane Desktop\settings.services"
    foreach ($path in $desktop,$desktopKey,$prefs) {
        if (Test-Path -LiteralPath $path) { throw "Existing Desktop state at $path" }
    }
    $old = Join-Path $env:RUNNER_TEMP 'ArcaneDesktop-Setup-x64-0.10.0.exe'
    $url = 'https://github.com/steveseguin/arcane-desktop/releases/download/v0.10.0-preview.1/ArcaneDesktop-Setup-x64-0.10.0.exe'
    Invoke-WebRequest -UseBasicParsing -Uri $url -OutFile $old
    if ((Get-FileHash -LiteralPath $old).Hash -ne 'd943ea3710e79929fa67cd38a3bc366ad4e9edbdb7683de490363140ad9e06ca') {
        throw 'Unexpected previous release installer'
    }
    Invoke-EngineSetup $old
    if ((Get-ItemProperty -LiteralPath $desktopKey).DisplayVersion -ne '0.10.0') { throw 'Previous setup failed' }
    [IO.Directory]::CreateDirectory((Split-Path -Parent $prefs)) | Out-Null
    Set-Content -LiteralPath $prefs -Encoding ascii -Value '{"Idle":7,"Updates":false,"Tray":false}'
    $prefsHash = (Get-FileHash -LiteralPath $prefs).Hash
}
Invoke-EngineSetup $setup
if ($Combined) {
    $version = (Get-Item -LiteralPath $setup).VersionInfo.FileVersion
    $appVersion = ([version](Get-Item -LiteralPath "$desktop\ArcaneDesktop.exe").VersionInfo.FileVersion).ToString(3)
    if ([version]$version -le [version]'0.10.0' -or $appVersion -ne $version -or
        (Get-ItemProperty -LiteralPath $desktopKey).DisplayVersion -ne $version -or
        (Get-FileHash -LiteralPath $prefs).Hash -ne $prefsHash) { throw 'Desktop upgrade failed' }
    Write-Host "PASS Desktop 0.10.0 to $version with saved preferences"
}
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
if ($Combined) {
    $link = Join-Path ([Environment]::GetFolderPath('Programs')) 'Arcane Desktop.lnk'
    if ((Get-ItemProperty -LiteralPath $desktopKey).InstallLocation -ne $desktop -or
        (New-Object -ComObject WScript.Shell).CreateShortcut($link).TargetPath -ne "$desktop\ArcaneDesktop.exe") {
        throw 'Combined setup did not register the Desktop app'
    }
    $p = Start-Process -FilePath "$desktop\ArcaneDesktop.exe" -WindowStyle Hidden -PassThru
    if (!$p.WaitForInputIdle(30000)) { throw 'No Desktop input loop' }
    Start-Sleep -Seconds 2
    $p.Refresh()
    if ($p.MainWindowTitle -ne 'Arcane Desktop' -or !$p.CloseMainWindow() -or !$p.WaitForExit(10000)) {
        throw 'Combined setup Desktop failed to launch or close'
    }
    Remove-Item -LiteralPath "$dir\keep.txt"
    # The sentinel deliberately kept this directory alive during uninstall.
    # Setup refuses pre-existing, unregistered locations, even when empty.
    [IO.Directory]::Delete($dir, $false)
    Invoke-EngineSetup $setup 'b70'
    $help = & "$dir\arcane.exe" --help
    if ($LASTEXITCODE -or $help[0] -notmatch 'Xe2 SYCL' -or (Get-ItemProperty $key).Target -ne 'b70') {
        throw 'B70 package runtime failed to start'
    }
    Invoke-EngineSetup "$desktop\Uninstall.exe"
    if ((Test-Path $desktopKey) -or (Test-Path $link) -or !(Test-Path "$dir\arcane.exe")) {
        throw 'Independent Desktop uninstall failed'
    }
    Invoke-EngineSetup "$dir\Uninstall.exe"
    if ((Test-Path $key) -or (Get-ArcaneUpdate) -or (Get-UserPath) -cne $before) { throw 'B70 cleanup failed' }
    Write-Host 'PASS combined setup, Desktop launch, independent removal and B70 runtime startup without inference'
}
