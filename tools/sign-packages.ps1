# Hosted candidate packaging. Never run the downloaded engines with signing permissions.
$ErrorActionPreference = 'Stop'
if (!$env:WINDOWS_SIGNER -or $env:RUNNER_ENVIRONMENT -ne 'github-hosted') { throw 'Expected hosted signing job' }
$nsis = "${env:ProgramFiles(x86)}\NSIS\makensis.exe"
$common = @('/V2', "/DSIGNER=$env:WINDOWS_SIGNER", "/X!include $PWD\tools\sign-uninstaller.nsh")
$dist = (New-Item -ItemType Directory downloads).FullName
$version = ([version](Get-Item build/ArcaneDesktop.exe).VersionInfo.FileVersion).ToString(3)
$hashes = @{
    b70 = '47be71bd81bb2bb82124860a73eb4d084b8a9e326beaf6d81cab6b9fac650e7f'
    'xe-lpg' = '4b5e4b66e34ab2eb0d22dc6cb42bfbf2fb203045d52a01e5482733f69fe582ca'
}
$packages = @{}
foreach ($target in 'b70','xe-lpg') {
    $name = "Arcane-Setup-x64-$target-0.1.0.exe"
    $source = "build/$name"
    if ((Get-FileHash $source).Hash -ne $hashes[$target]) { throw "Unexpected engine package $target" }
    $dir = (New-Item -ItemType Directory "build/$target").FullName
    & 7z.exe x $source "-o$dir" -y
    if ($LASTEXITCODE) { throw 'Engine extraction failed' }
    # Use the engine's installer script and preserve the bundled vendor DLLs and notices.
    $script = "$dir\arcane\windows\installer"
    $loaders = "$dir\arcane\include\loaders"
    New-Item -ItemType Directory $script,$loaders -Force | Out-Null
    Copy-Item "$dir/LICENSE.txt" "$dir/LICENSE"
    Copy-Item "$dir/UNICODE-NFC-LICENSE.txt" $loaders
    if ((Get-FileHash build/Arcane.nsi).Hash -ne 'c68d7e7a96b6b8df1af7e7f3416fb98f3f96651f0db9638f1cd0f371090afa7a') { throw 'Unexpected engine recipe' }
    Copy-Item build/Arcane.nsi $script
    foreach ($exe in 'arcane.exe','arcane_tokenizer.exe','ArcaneSetupHelper.exe') {
        & $env:WINDOWS_SIGNER "$dir/$exe"
    }
    $output = "$dist\$name"
    & $nsis @common '/DVERSION=0.1.0' "/DTARGET=$target" "/DBIN=$dir" "/DINTELLICENSE=$dir\Intel-EULA.rtf" `
        "/DHELPERFILE=$dir\ArcaneSetupHelper.exe" "/DOUTPUT=$output" "$script\Arcane.nsi"
    if ($LASTEXITCODE) { throw "Failed to package $target" }
    & $env:WINDOWS_SIGNER $output
    $packages[$target] = $output
}
& $env:WINDOWS_SIGNER build/ArcaneDesktop.exe
& $env:WINDOWS_SIGNER build/DetectGpu.exe
Copy-Item build/ArcaneDesktop.exe,build/Arcane-Worker-*.zip $dist
foreach ($bundle in $false,$true) {
    $options = @("/DVERSION=$version")
    $name = "ArcaneDesktop-Setup-x64-$version.exe"
    if ($bundle) {
        $name = "Arcane-Setup-x64-$version.exe"
        $options += @('/DBUNDLE', "/DLPG=$($packages['xe-lpg'])", "/DB70=$($packages.b70)")
    }
    & $nsis @common @options .\installer.nsi
    if ($LASTEXITCODE) { throw "Failed to package $name" }
    & $env:WINDOWS_SIGNER "build/$name"
    Copy-Item "build/$name" $dist
}
Get-ChildItem $dist -File | ForEach-Object {
    '{0}  {1}' -f (Get-FileHash -LiteralPath $_.FullName).Hash.ToLowerInvariant(), $_.Name
} | Set-Content "$dist/SHA256SUMS.txt" -Encoding ascii
