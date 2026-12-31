[CmdletBinding()]
param(
    [switch]$Setup,
    [switch]$NoEcho,
    [string]$EngineInstallers,
    [string]$StageEngineDir,
    [switch]$Test,
    [string]$Engine,
    [string]$Model,
    [string]$SecondModel
)
$ErrorActionPreference = 'Stop'
if ($EngineInstallers) {
    $Setup = $true
    $EngineInstallers = (Resolve-Path -LiteralPath $EngineInstallers).Path
}
if (($Engine -or $Model -or $SecondModel) -and !($Test -and $Engine -and $Model)) {
    throw 'Pass both -Engine and -Model with -Test.'
}
$inputs = @()
foreach ($path in @($Engine, $Model, $SecondModel)) {
    if ($path) { $inputs += (Resolve-Path -LiteralPath $path).Path }
}
$vswhere = "${env:ProgramFiles(x86)}\Microsoft Visual Studio\Installer\vswhere.exe"
if (!(Test-Path -LiteralPath $vswhere)) { throw 'Install Visual Studio Build Tools with the .NET desktop workload.' }
$vs = & $vswhere -latest -products '*' -requires Microsoft.Component.MSBuild -property installationPath
$csc = "$vs\MSBuild\Current\Bin\Roslyn\csc.exe"
if (!(Test-Path -LiteralPath $csc)) { throw 'Could not find the Visual Studio Roslyn C# compiler.' }
$fw = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319"
$wpf = "$fw\WPF"
$flags = @('/nologo','/langversion:7.3','/platform:x64','/optimize+','/utf8output','/codepage:65001',
    "/r:$wpf\WindowsBase.dll", "/r:$wpf\PresentationCore.dll", "/r:$wpf\PresentationFramework.dll",
    "/r:$wpf\UIAutomationClient.dll", "/r:$wpf\UIAutomationTypes.dll",
    "/r:$wpf\System.Speech.dll", '/r:System.Drawing.dll', '/r:System.Windows.Forms.dll',
    '/resource:speech\worker.py,worker.py', '/resource:speech\install.py,install.py', '/resource:agents\work.cjs,work.cjs',
    '/resource:agents\connection-pack.txt,connection-pack.txt','/resource:agents\outbox-7a4c42d.js,outbox.js',
    '/resource:agents\worker.cjs,worker.cjs', '/resource:agents\host.cjs,host.cjs',
    '/resource:agents\fleet.cjs,fleet.cjs',
    '/resource:web\index.html,index.html', '/resource:web\arcane.js,arcane.js', '/resource:web\demo.js,demo.js',
    '/resource:build\Arcane.ico,favicon.ico',
    '/resource:web\creations\game.html,game.html', '/resource:web\creations\calendar.html,calendar.html',
    '/resource:web\creations\tray.html,tray.html', '/resource:web\creations\preview.js,creation-preview.js',
    "/r:$fw\System.Xaml.dll", '/r:System.Core.dll', '/r:System.Xml.dll', '/r:System.Management.dll', '/r:System.IO.Compression.dll',
    '/r:System.Net.Http.dll', '/r:System.Security.dll', '/r:System.Web.Extensions.dll', '/resource:src\Main.xaml,Main.xaml')

Push-Location -LiteralPath $PSScriptRoot
try {
    $out = (New-Item -ItemType Directory -Path 'build' -Force).FullName
    if (!$NoEcho) {
        $cpp = & $vswhere -latest -products '*' -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath
        if ($cpp) {
            & .\tools\duplex.ps1 -VS $cpp
            $flags += @('/resource:build\echo\duplex.dll,duplex.dll','/resource:build\echo\webrtc\NOTICE,WebRTC-NOTICE.txt')
        } else {
            Write-Warning 'Install Visual Studio C++ x64 build tools to include speaker echo cancellation. Building with headphone mode only.'
        }
    }
    & .\tools\icon.ps1
    & $csc @flags /target:winexe /out:build\ArcaneDesktop.exe /win32icon:build\Arcane.ico /win32manifest:src\app.manifest /main:ArcaneDesktop.Program src\*.cs
    if ($LASTEXITCODE) { throw 'Desktop build failed.' }
    $exe = Get-Item -LiteralPath "$out\ArcaneDesktop.exe"
    $version = ([version]$exe.VersionInfo.FileVersion).ToString(3)
    Write-Host "Built $exe"
    if ($StageEngineDir) {
        $srcEngine = (Resolve-Path -LiteralPath $StageEngineDir).Path
        $engineBin = Join-Path $srcEngine 'arcane.exe'
        if (!(Test-Path -LiteralPath $engineBin) -or !(Get-Item -LiteralPath $engineBin).Length) {
            throw "StageEngineDir missing non-empty arcane.exe: $srcEngine"
        }
        $syclDlls = @(Get-ChildItem -LiteralPath $srcEngine -File -Filter 'sycl*.dll' |
            Where-Object { $_.Name -match '^sycl[0-9]+\.dll$' -and $_.Length -gt 0 })
        if ($syclDlls.Count -ne 1) {
            throw "Expected exactly one non-empty release sycl[0-9]+.dll in $srcEngine"
        }
        $requiredDlls = @('libmmd.dll', $syclDlls[0].Name, 'ur_win_proxy_loader.dll', 'umf.dll', 'libhwloc-15.dll')
        if (Test-Path -LiteralPath (Join-Path $srcEngine 'ur_loader_shared.dll')) {
            # oneAPI 2026.3.0+ consolidated UR adapter layout
            $requiredDlls += 'ur_loader_shared.dll'
            $urLayout = 'oneAPI 2026.3+'
        } else {
            # oneAPI <=2026.2 split Level Zero UR adapter layout
            $requiredDlls += 'ur_adapter_level_zero.dll', 'ur_adapter_level_zero_v2.dll'
            $urLayout = 'oneAPI <=2026.2'
        }
        foreach ($dll in $requiredDlls) {
            $p = Join-Path $srcEngine $dll
            if (!(Test-Path -LiteralPath $p) -or !(Get-Item -LiteralPath $p).Length) {
                throw "StageEngineDir missing required $urLayout runtime DLL '$dll' in $srcEngine"
            }
        }
        $stageDst = (New-Item -ItemType Directory -Path (Join-Path $out 'engine') -Force).FullName
        $toStage = @('arcane.exe', 'arcane_tokenizer.exe', 'arcane-build-provenance.json') + $requiredDlls
        foreach ($name in $toStage) {
            $srcFile = Join-Path $srcEngine $name
            if (Test-Path -LiteralPath $srcFile) {
                Copy-Item -Force -LiteralPath $srcFile -Destination (Join-Path $stageDst $name)
            }
        }
        Write-Host "Staged native Windows engine ($urLayout, $($requiredDlls.Count) runtime DLLs) into $stageDst"
    }
    if ($Test) {
        $flags += "/r:$wpf\UIAutomationProvider.dll"
        & $csc @flags /target:exe /out:build\Smoke.exe /win32manifest:src\app.manifest /main:Smoke src\*.cs tests\Smoke.cs tests\Parity.cs tests\Services.cs tests\TinyAsr.cs tests\Cohere.cs tests\StreamingAsr.cs tests\Echo.cs tests\ChatContext.cs tests\Creation*.cs tests\Apps.cs tests\Mcp.cs tests\Work.cs tests\Fleet.cs tests\Observation*.cs tests\Control*.cs
        if ($LASTEXITCODE) { throw 'Test build failed.' }
        & .\build\Smoke.exe @inputs
        if ($LASTEXITCODE) { throw 'Desktop tests failed.' }
    }
    if ($Setup) {
        $nsis = "${env:ProgramFiles(x86)}\NSIS\makensis.exe"
        if (!(Test-Path -LiteralPath $nsis)) { throw 'Install NSIS to build setup.' }
        if ($Test) { & .\tests\setup.ps1 -Nsis $nsis -Version $version }
        & $nsis /V2 "/DVERSION=$version" .\installer.nsi
        if ($LASTEXITCODE) { throw 'Installer build failed.' }
        Write-Host "Built $out\ArcaneDesktop-Setup-x64-$version.exe"
        # Optional worker for the other computer. Keep it out of both installers.
        Compress-Archive -LiteralPath @('.\agents\README.md','.\agents\worker.cjs','.\agents\work.cjs') `
            -DestinationPath "$out\Arcane-Worker-$version.zip" -Force
        Write-Host "Built $out\Arcane-Worker-$version.zip"
        if ($EngineInstallers) {
            & $csc /nologo /target:winexe /langversion:7.3 /codepage:65001 /platform:x64 /r:System.Management.dll /out:build\DetectGpu.exe src\Hardware.cs tools\DetectGpu.cs
            if ($LASTEXITCODE) { throw 'GPU probe build failed.' }
            $packages = @{}
            foreach ($target in 'xe-lpg','b70') {
                $file = "$EngineInstallers\Arcane-Setup-x64-$target-0.1.0.exe"
                $info = (Get-Item -LiteralPath $file).VersionInfo
                $gpu = if ($target -eq 'b70') { 'Intel Arc Pro B70' } else { 'Intel Xe-LPG (experimental)' }
                if ($info.FileDescription -ne "Arcane Engine Setup for $gpu" -or $info.FileVersion -ne '0.1.0') {
                    throw "Unexpected installer $file"
                }
                Write-Host "$target SHA256 $((Get-FileHash -LiteralPath $file).Hash)"
                $packages[$target] = $file
            }
            & $nsis /V2 /DBUNDLE "/DVERSION=$version" "/DLPG=$($packages['xe-lpg'])" "/DB70=$($packages['b70'])" .\installer.nsi
            if ($LASTEXITCODE) { throw 'Combined installer build failed.' }
            Write-Host "Built $out\Arcane-Setup-x64-$version.exe"
        }
    }
} finally { Pop-Location }
