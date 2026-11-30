param(
    [switch]$WithAI,
    [string]$Sdk,
    [string]$Iscc,
    [string]$FfmpegDir,
    [string]$Model
)
$ErrorActionPreference = 'Stop'
$repo = Split-Path $PSScriptRoot
if (!(Test-Path -LiteralPath (Join-Path $repo 'Assets\Ocr\copybuffalo-ocr.exe'))) {
    throw 'Build OCR first: pwsh -File tools/ocr/Build-Ocr.ps1'
}
$tools = Join-Path $repo '.cache\distribution-tools'
if (!$Sdk) { $Sdk = Join-Path $tools 'dotnet\dotnet.exe'; if (!(Test-Path $Sdk)) { $Sdk = (Get-Command dotnet).Source } }
if ([int]((& $Sdk --version).Split('.')[0]) -lt 10) { throw '.NET 10 SDK required.' }
if (!$Iscc) { $Iscc = Join-Path $tools 'inno\ISCC.exe' }
if (!(Test-Path $Iscc)) { throw 'Specify -Iscc with the Inno Setup 7 compiler path.' }
if (!$FfmpegDir) { $FfmpegDir = Split-Path (Get-Command ffmpeg).Source }
$aiModel = Import-PowerShellDataFile (Join-Path $PSScriptRoot 'AiModel.psd1')
$stage = Join-Path $repo '.tmp\distribution\main'
$out = Join-Path $repo 'dist'
# Reused publish directories retain removed files and synthetic previews from previous checks.
foreach ($part in @('main')) {
    $cleanTarget = [IO.Path]::GetFullPath((Join-Path $repo ('.tmp\distribution\' + $part)))
    if (!$cleanTarget.StartsWith([IO.Path]::GetFullPath($repo).TrimEnd('\') + '\.tmp\distribution\', [StringComparison]::OrdinalIgnoreCase)) { throw 'Unsafe staging cleanup path.' }
    if (Test-Path -LiteralPath $cleanTarget) {
        if ((Get-Item -LiteralPath $cleanTarget).Attributes -band [IO.FileAttributes]::ReparsePoint) { throw 'Staging directory must not be a link.' }
        Remove-Item -LiteralPath $cleanTarget -Recurse -Force
    }
}
New-Item -ItemType Directory -Force $stage, $out, (Join-Path $stage 'licenses') | Out-Null
$env:TMP = Join-Path $repo '.tmp\distribution\temp'
$env:TEMP = $env:TMP
New-Item -ItemType Directory -Force $env:TMP | Out-Null
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$version = ([xml](Get-Content (Join-Path $repo 'ArkCopyBuffer.csproj') -Raw)).Project.PropertyGroup.Version | Where-Object { $_ } | Select-Object -First 1
$log = Join-Path $repo '.tmp\distribution\publish.log'
& $Sdk publish (Join-Path $repo 'ArkCopyBuffer.csproj') -c Release --nologo -o $stage -p:DebugType=None *> $log
if ($LASTEXITCODE) { Get-Content $log -Tail 30; throw 'Publish failed.' }
foreach ($name in @('ffmpeg.exe','ffprobe.exe')) { Copy-Item -LiteralPath (Join-Path $FfmpegDir $name) -Destination $stage -Force }
foreach ($notice in @(@('LICENSE', 'FFmpeg-GPLv3.txt'), @('README.txt', 'FFmpeg-build.txt'))) {
    $source = Join-Path (Split-Path $FfmpegDir) $notice[0]
    if (!(Test-Path -LiteralPath $source)) { $source = Join-Path $FfmpegDir ('licenses\' + $notice[1]) }
    Copy-Item -LiteralPath $source -Destination (Join-Path $stage ('licenses\' + $notice[1])) -Force
}
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'INSTALL-RU.txt') -Destination $stage -Force
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'INSTALL.txt') -Destination $stage -Force
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'THIRD-PARTY-NOTICES.txt') -Destination $stage -Force
foreach ($name in @('Dotnet-LICENSE.txt','Dotnet-THIRD-PARTY-NOTICES.txt')) {
    Copy-Item -LiteralPath (Join-Path $tools $name) -Destination (Join-Path $stage "licenses\$name") -Force
}
& $Iscc "/DAppVersion=$version" "/DStageDir=$stage" "/DOutputDir=$out" (Join-Path $PSScriptRoot 'ArkCopyBuffer.iss') *> (Join-Path $repo '.tmp\distribution\setup.log')
if ($LASTEXITCODE) { Get-Content (Join-Path $repo '.tmp\distribution\setup.log') -Tail 25; throw 'Setup compilation failed.' }
if ($WithAI) {
    & (Join-Path $PSScriptRoot 'Build-AiPack.ps1') -InputsRepo $repo -Iscc $Iscc -Model $Model
}
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'INSTALL-RU.txt') -Destination $out -Force
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'INSTALL.txt') -Destination $out -Force
Copy-Item -LiteralPath (Join-Path $repo 'LICENSE') -Destination $out -Force
$manifest = [ordered]@{
    version = $version
    platform = 'Windows 10 1809+ / Windows 11, Intel/AMD x64'
    dotnet = '10.0.12 self-contained'
    ffmpeg = '9.0.1 full_build-www.gyan.dev'
    ai = if ($WithAI) { $aiModel.Description } else { $null }
    modelSha256 = if ($WithAI) { $aiModel.Sha256 } else { $null }
}
$manifest | ConvertTo-Json | Set-Content -LiteralPath (Join-Path $out 'manifest.json') -Encoding utf8
Get-ChildItem $out -Filter 'CopyBuffalo*.exe' -File | ForEach-Object { (Get-FileHash $_.FullName).Hash.ToLowerInvariant() + '  ' + $_.Name } |
    Set-Content -LiteralPath (Join-Path $out 'SHA256SUMS.txt') -Encoding ascii
Get-ChildItem $out -File | Select-Object Name,Length
