param([string]$WorkRoot, [string]$InputsRepo)
$ErrorActionPreference='Stop'
$repo=Split-Path $PSScriptRoot
$inputs=if ($InputsRepo) { (Resolve-Path -LiteralPath $InputsRepo).Path } else { $repo }
$version=([xml](Get-Content -LiteralPath (Join-Path $repo 'ArkCopyBuffer.csproj') -Raw)).Project.PropertyGroup.Version | Where-Object { $_ } | Select-Object -First 1
$root=if ($WorkRoot) { [IO.Path]::GetFullPath($WorkRoot) } else { Join-Path $repo (".tmp/release-v"+$version) }
$commit=(& git -C $repo rev-parse HEAD).Trim()
$source=Join-Path $root 'source'
$stage=Join-Path $root 'main'
$output=Join-Path $root 'dist'
$sdk=Join-Path $inputs '.cache\distribution-tools\dotnet\dotnet.exe'

$env:TEMP=Join-Path $root 'temp'; $env:TMP=$env:TEMP
[Diagnostics.Process]::GetCurrentProcess().PriorityClass='BelowNormal'
function Run-Low([string]$Exe,[string[]]$Parameters,[string]$Log,[int]$Timeout=1200000) {
    $process=Start-Process -FilePath $Exe -ArgumentList $Parameters -WindowStyle Hidden -PassThru -RedirectStandardOutput $Log -RedirectStandardError ($Log+'.err')
    $process.PriorityClass='BelowNormal'
    if (!$process.WaitForExit($Timeout)) { $process.Kill(); throw "Timed out: $Log" }
    if ($process.ExitCode) { throw "Command failed ($($process.ExitCode)): $Log" }
}
if ((Get-PSDrive ([IO.Path]::GetPathRoot($root).TrimEnd(':\'))).Free -lt 4GB -or (Get-PSDrive C).Free -lt 3GB) { throw 'Insufficient disk space for release build.' }
if ((Test-Path -LiteralPath $source) -or (Test-Path -LiteralPath $stage) -or (Test-Path -LiteralPath $output)) { throw 'Refusing to overwrite an existing versioned release.' }
New-Item -ItemType Directory -Force $env:TEMP,$source,$stage,$output,(Join-Path $stage 'licenses') | Out-Null
$archive=Join-Path $root 'source.zip'
& git -C $repo archive --format=zip -o $archive $commit
if ($LASTEXITCODE) { throw 'Source export failed.' }
Expand-Archive -LiteralPath $archive -DestinationPath $source
Copy-Item -LiteralPath (Join-Path $inputs 'Assets\Ocr') -Destination (Join-Path $source 'Assets') -Recurse
Run-Low $sdk @('publish',(Join-Path $source 'ArkCopyBuffer.csproj'),'-c','Release','-m:1','-p:UseSharedCompilation=false','-p:DebugType=None',('-p:SourceRevisionId='+$commit),'--nologo','-o',$stage) (Join-Path $root 'publish.log')
$exe=Join-Path $stage 'ArkCopyBuffer.exe'
$product=(Get-Item -LiteralPath $exe).VersionInfo
if ($product.ProductVersion -ne ($version+'+'+$commit) -or $product.ProductName -ne 'CopyBuffalo') { throw 'Staged source/version mismatch.' }
foreach ($name in @('ffmpeg.exe','ffprobe.exe')) { Copy-Item -LiteralPath (Join-Path $inputs ('publish\'+$name)) -Destination $stage }
Get-ChildItem -LiteralPath (Join-Path $inputs '.cache\distribution-licenses') -File | Copy-Item -Destination (Join-Path $stage 'licenses') -Force
foreach ($name in @('INSTALL.txt','INSTALL-RU.txt','THIRD-PARTY-NOTICES.txt')) { Copy-Item -LiteralPath (Join-Path $source ('packaging\'+$name)) -Destination $stage }
$runtime=@(Get-ChildItem -LiteralPath $stage -File -Recurse | ForEach-Object { @{name=[IO.Path]::GetRelativePath($stage,$_.FullName);hash=(Get-FileHash -LiteralPath $_.FullName).Hash} })
$runtime | ConvertTo-Json | Set-Content -LiteralPath (Join-Path $root 'runtime-files.json')
$aiModel=Import-PowerShellDataFile (Join-Path $source 'packaging/AiModel.psd1')
$manifest=[ordered]@{platform='Windows 10 1809+ / Windows 11, Intel/AMD x64'; dotnet='10.0.12 self-contained'; ffmpeg='9.0.1 full_build-www.gyan.dev'}
$compiler=Join-Path $inputs '.cache\distribution-tools\inno\ISCC.exe'
$iss=Join-Path $source 'packaging\ArkCopyBuffer.iss'
Run-Low $compiler @(('/DAppVersion='+$version),('/DStageDir='+$stage),('/DOutputDir='+$output),$iss) (Join-Path $root 'core-setup.log')
foreach ($name in @('INSTALL.txt','INSTALL-RU.txt')) { Copy-Item -LiteralPath (Join-Path $source ('packaging\'+$name)) -Destination $output }
Copy-Item -LiteralPath (Join-Path $source 'LICENSE') -Destination $output
$manifest.version=$version
$manifest.ai=$aiModel.Description
$manifest.modelSha256=$aiModel.Sha256
$manifest.sourceCommit=$commit
$manifest.languages=@('en','ru','zh-Hans','zh-Hant','zh-HK','ja','hi')
$manifest.aiInstaller="https://github.com/Arkanoidvfx/CopyBuffalo/releases/download/$($aiModel.Tag)/CopyBuffalo-AI-Setup.exe"
$assets=Join-Path $output 'github'
New-Item -ItemType Directory -Path $assets | Out-Null
$manifest | ConvertTo-Json | Set-Content -LiteralPath (Join-Path $assets 'manifest.json') -Encoding utf8
foreach ($name in 'CopyBuffalo-Setup.exe','INSTALL.txt','INSTALL-RU.txt','LICENSE') {
    Move-Item -LiteralPath (Join-Path $output $name) -Destination $assets
}
Get-ChildItem -LiteralPath $assets -File | ForEach-Object { (Get-FileHash -LiteralPath $_.FullName).Hash.ToLowerInvariant()+'  '+$_.Name } | Set-Content -LiteralPath (Join-Path $assets 'SHA256SUMS.txt') -Encoding ascii
foreach ($language in @('en','ru','zh-Hans','zh-Hant','zh-HK','ja','hi')) {
    $directory=Join-Path $root ('regression-'+$language)
    Run-Low $exe @('--selftest',$directory,$language) (Join-Path $root ('regression-'+$language+'.process.log')) 60000
    $count=(Get-Content -LiteralPath (Join-Path $directory 'selftest.log') | Measure-Object -Line).Lines
    if ($count -lt 542 -or (Select-String -LiteralPath (Join-Path $directory 'selftest.log') -Pattern '^FAIL')) { throw "Incomplete regressions: $language $count" }
    "PASS $language $count checks"
    Run-Low $exe @('--localization-selftest',(Join-Path $root ('locale-'+$language)),$language) (Join-Path $root ('locale-'+$language+'.process.log')) 60000
}
& (Join-Path $source 'packaging\Test-Distribution.ps1') -StageRoot $root *> (Join-Path $root 'distribution-check.log')
& (Join-Path $source 'packaging\Test-Updater.ps1') -Sdk $sdk -App $exe *> (Join-Path $root 'helper-check.log')
if ($LASTEXITCODE) { throw 'Updater helper verification failed.' }
$records=@()
foreach ($file in Get-ChildItem -LiteralPath $assets -File) {
    $records+=[ordered]@{name=$file.Name;bytes=$file.Length;digest=('sha256:'+(Get-FileHash -LiteralPath $file.FullName).Hash.ToLowerInvariant())}
}
if ($records.Count -ne 6) { throw 'Incomplete app release assets.' }
@{version=$version;sourceCommit=$commit;productVersion=$product.ProductVersion;assets=$records;validated=[DateTime]::UtcNow.ToString('o')} | ConvertTo-Json -Depth 6 | Set-Content -LiteralPath (Join-Path $root 'validation.json')
'PASS: app installer, seven-language regressions, distribution, updater helper and checksums.' | Set-Content -LiteralPath (Join-Path $root 'PASS.txt')
Get-Content -LiteralPath (Join-Path $root 'PASS.txt')
