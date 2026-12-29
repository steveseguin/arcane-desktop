# Called by build.ps1 from the project root. Keep the native SDK out of
# the application. Only the processor and its redistribution notice ship.
param([Parameter(Mandatory)][string]$VS)
$ErrorActionPreference='Stop'
$dir=(New-Item -ItemType Directory -Path build\echo -Force).FullName
$version='153.8010.1.0'
$sha='5997dfccc3410d2b60275e6029ef9f5cda4d790bff61751ad69a76219aee1dd3'
$archive=Join-Path $dir "webrtc-$version.7z"
if (!(Test-Path -LiteralPath $archive)) {
    $url="https://github.com/crow-misia/libwebrtc-bin/releases/download/$version/libwebrtc-win-x64.7z"
    Write-Host "Downloading WebRTC for Windows x64 ($version)"
    & curl.exe --fail --silent --show-error --location --retry 2 --output "$archive.part" $url
    if ($LASTEXITCODE -or (Get-FileHash -LiteralPath "$archive.part").Hash -ne $sha) { throw 'WebRTC download failed verification.' }
    Move-Item -LiteralPath "$archive.part" -Destination $archive
}
if ((Get-FileHash -LiteralPath $archive).Hash -ne $sha) { throw 'Unexpected WebRTC SDK checksum.' }
Push-Location -LiteralPath $dir
try {
    New-Item -ItemType Directory -Path webrtc -Force | Out-Null
    # The Windows Server 2022 inbox tar lacks the LZMA codec. The hosted
    # build image includes 7-Zip. Recent Windows tar also works on its own.
    $sevenZip=Join-Path $env:ProgramFiles '7-Zip\7z.exe'
    if (Test-Path -LiteralPath $sevenZip -PathType Leaf) {
        & $sevenZip x -y -bd -owebrtc $archive 'include\*' 'release\*' NOTICE
    } else {
        & tar.exe -xf $archive -C webrtc include release NOTICE
    }
    if ($LASTEXITCODE) { throw 'Cannot extract WebRTC SDK. Install 7-Zip or build with -NoEcho.' }
    & ..\..\tools\duplex.cmd $VS
    if ($LASTEXITCODE) { throw 'WebRTC processor build failed.' }
} finally { Pop-Location }
