# Build the optional GPL-3.0-or-later helper locally. Nothing is bundled in Desktop.
[CmdletBinding()]
param([string]$Rustc = 'rustc.exe')
$ErrorActionPreference = 'Stop'
$source = '39021c5372df3d311c9968583c60331e03ab097b'
$models = '7a22af6ecb5b28aab96afb92be6b528b079a4d7d'
$parent = Join-Path ([Environment]::GetFolderPath('LocalApplicationData')) 'Arcane Desktop\Speech'
$pack = Join-Path $parent 'tinyasr'
if (Test-Path -LiteralPath $pack) {
    throw "Pack folder already exists. To replace it, close Desktop and move $pack aside first."
}
$compiler = (Get-Command $Rustc -CommandType Application).Source
$target = 'x86_64-pc-windows-msvc'
$stage = Join-Path $parent ('tinyasr-' + [Guid]::NewGuid().ToString('N'))
$output = Join-Path $stage 'pack'

function Get-VerifiedFile([string]$Url, [string]$Path, [string]$Sha256) {
    [IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($Path)) | Out-Null
    & curl.exe --fail --location --silent --show-error --proto '=https' --retry 2 --max-time 180 --output $Path $Url
    if ($LASTEXITCODE -or (Get-FileHash -LiteralPath $Path -Algorithm SHA256).Hash -ne $Sha256) {
        throw "Download or checksum failed for $Url"
    }
}

function Install-Model([string]$Name, [string]$Sha256) {
    $archive = Join-Path $stage "$Name.gz"
    Get-VerifiedFile "https://huggingface.co/TelegramMessenger/TinyASR/resolve/$models/models/$Name.gz" $archive $Sha256
    $file = [IO.File]::OpenRead($archive)
    try {
        $gzip = [IO.Compression.GZipStream]::new($file, [IO.Compression.CompressionMode]::Decompress)
        try {
            $dest = [IO.File]::Create((Join-Path $output "models\$Name"))
            try { $gzip.CopyTo($dest) } finally { $dest.Dispose() }
        } finally { $gzip.Dispose() }
    } finally { $file.Dispose() }
}

try {
    Write-Host 'Downloading and verifying TinyASR source from GitHub...'
    [IO.Directory]::CreateDirectory((Join-Path $output 'models')) | Out-Null
    foreach ($line in Get-Content -LiteralPath "$PSScriptRoot\upstream.sha256") {
        $hash, $path = $line -split '  ', 2
        Get-VerifiedFile "https://raw.githubusercontent.com/dkaraush/tinyasr/$source/$path" (Join-Path $stage $path) $hash
    }
    Write-Host 'Compiling the x64 microphone worker...'
    $flags = @('--edition', '2024', '--target', $target, '-C', 'opt-level=3', '-C', 'panic=abort')
    # A response file preserves the feature quotes across PowerShell versions.
    Set-Content -LiteralPath "$stage\std.rsp" -Encoding ASCII -Value @('--cfg', 'feature="std"')
    & $compiler @flags --crate-type rlib --crate-name tinyasr "@$stage\std.rsp" "$stage\src\lib.rs" -o "$stage\libtinyasr.rlib"
    if ($LASTEXITCODE) { throw 'TinyASR library build failed.' }
    & $compiler @flags --extern "tinyasr=$stage\libtinyasr.rlib" "$PSScriptRoot\worker.rs" -o "$output\worker.exe"
    if ($LASTEXITCODE) { throw 'TinyASR worker build failed. Check the x64 MSVC linker and Windows SDK.' }
    Write-Host 'Downloading and verifying English recognition and voice activity models...'
    Install-Model 'en-ru-uk.tzf' '5215d4e6c90b9c119f1267862d83833ba5b6ea9c28c5df4ebefe4265e26f2f53'
    Install-Model 'silero_vad.onnx' '4f4fd094f7d05a852d037c5c190c91fd2c0b87047f4f788da63ad7322e7fbc13'
    Copy-Item -LiteralPath "$stage\LICENSE","$stage\README.md","$PSScriptRoot\worker.rs" -Destination $output
    # Load the model successfully before publishing the whole pack in one rename.
    $empty = Join-Path $stage 'empty'
    [IO.File]::WriteAllBytes($empty, [byte[]]@())
    $check = Start-Process -FilePath "$output\worker.exe" -WorkingDirectory $output -RedirectStandardInput $empty -WindowStyle Hidden -Wait -PassThru
    if ($check.ExitCode) { throw 'TinyASR could not load the models.' }
    Set-Content -LiteralPath "$output\ready" -Value @($source, $models) -Encoding ASCII
    [IO.Directory]::Move($output, $pack)
    Write-Host 'Installed. Open Local services > Speech, select TinyASR and save settings.'
} finally {
    if ((Test-Path -LiteralPath $stage) -and (Split-Path -Parent (Resolve-Path -LiteralPath $stage).Path) -eq $parent) {
        Remove-Item -LiteralPath $stage -Recurse -Force
    }
}
