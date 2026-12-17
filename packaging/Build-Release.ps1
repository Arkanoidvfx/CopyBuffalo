param([string]$WorkRoot, [string]$InputsRepo, [switch]$Worker)
$ErrorActionPreference = 'Stop'
$repo = Split-Path $PSScriptRoot
$inputs = if ($InputsRepo) { (Resolve-Path -LiteralPath $InputsRepo).Path } else { $repo }
$version = ([xml](Get-Content "$repo\ArkCopyBuffer.csproj" -Raw)).Project.PropertyGroup.Version | Where-Object { $_ } | Select-Object -First 1
if ($version -notmatch '^\d+\.\d+\.\d+$') { throw 'Expected a stable, three-part project version.' }
$commit = git -C $repo rev-parse --verify HEAD
if ($LASTEXITCODE) { throw 'No release commit.' }
$root = if ($WorkRoot) { [IO.Path]::GetFullPath($WorkRoot) } else { "$repo\.tmp\release-v$version-$($commit.Substring(0,8))" }
$changes = git -C $repo status --porcelain --untracked-files=normal
if ($LASTEXITCODE -or $changes) { throw "Commit the intended release files first. Pending changes: $changes" }
$previous = git -C $repo describe --tags --abbrev=0 --match 'v[0-9]*'
if ($LASTEXITCODE -or $previous -notmatch '^v\d+\.\d+\.\d+$' -or [version]$version -le [version]$previous.Substring(1)) {
    throw "Version $version must be newer than $previous."
}
$source = Join-Path $root 'source'
$stage = Join-Path $root 'main'
$output = Join-Path $root 'dist'
$sdk = Join-Path $inputs '.cache\distribution-tools\dotnet\dotnet.exe'
$compiler = Join-Path $inputs '.cache\distribution-tools\inno\ISCC.exe'
if (!$env:ANDROID_HOME) { $env:ANDROID_HOME = 'D:\Tools\Android\Sdk' }
if (!$env:GRADLE_USER_HOME) { $env:GRADLE_USER_HOME = 'D:\Tools\Android\gradle-home' }
$env:TEMP = $env:TMP = Join-Path $root 'temp'
$env:DOTNET_BUNDLE_EXTRACT_BASE_DIR = Join-Path $root 'dotnet-bundle'
if (!$Worker) {
    foreach ($file in $sdk,$compiler,"$inputs\Assets\Ocr\copybuffalo-ocr.exe","$inputs\publish\ffmpeg.exe","$inputs\publish\ffprobe.exe",
        "$env:ANDROID_HOME\build-tools\35.0.0\lib\apksigner.jar","$env:LOCALAPPDATA\CopyBuffaloSigning\phone.p12","$env:LOCALAPPDATA\CopyBuffaloSigning\password.dpapi") {
        if (!(Test-Path -LiteralPath $file -PathType Leaf)) { throw "Missing input: $file" }
    }
    Get-Command java.exe,javac.exe | Out-Null
    if (Test-Path -LiteralPath $root) { throw "Output already exists. Use a fresh -WorkRoot or verify the existing build: $root" }
    New-Item -ItemType Directory -Force $env:TEMP | Out-Null
    . "$PSScriptRoot\Isolation.ps1"
    $station = [LocalBuildIsolation]::Open()
    try {
        $workerPid = [LocalBuildIsolation]::Start((Get-Command pwsh.exe).Source,('-NoProfile -File "{0}" -Worker -WorkRoot "{1}" -InputsRepo "{2}"' -f $PSCommandPath,$root,$inputs))
        do { $code = [LocalBuildIsolation]::Wait($workerPid,30000) } while ($code -eq [int]::MinValue)
        if ($code -or !(Test-Path -LiteralPath "$root\PASS.txt")) {
            if (Test-Path "$root\failure.txt") { throw (Get-Content "$root\failure.txt" -Raw) }
            throw "Isolated build failed ($code). Inspect $root."
        }
        Get-Content "$root\PASS.txt"
        & "$PSScriptRoot\Publish-Release.ps1" -WorkRoot $root
    } finally { [LocalBuildIsolation]::Close() }
    return
}

$timer = [Diagnostics.Stopwatch]::StartNew()
$timings = [ordered]@{}
function Mark([string]$phase) {
    $timings[$phase] = [math]::Round($timer.Elapsed.TotalSeconds,1)
    $timings | ConvertTo-Json | Set-Content "$root\elapsed-seconds.json"
}
function Run-Low([string]$Exe,[string[]]$Parameters,[string]$Log,[int]$Timeout=1200000,[switch]$Background) {
    $arguments = foreach ($value in $Parameters) { if ($value -match '\s') { '"'+$value+'"' } else { $value } }
    $process = Start-Process -FilePath $Exe -ArgumentList $arguments -WindowStyle Hidden -PassThru -RedirectStandardOutput $Log -RedirectStandardError ($Log+'.err')
    if ($Background) { return $process }
    if (!$process.WaitForExit($Timeout)) { $process.Kill(); throw "Timed out after $Timeout ms. See $Log" }
    if ($process.ExitCode) { throw "Command failed ($($process.ExitCode)). See $Log and $Log.err" }
}
function Assert-Checks($Directory, $Minimum, $Required) {
    $log = Join-Path $Directory 'selftest.log'
    $count = (Select-String -LiteralPath $log -Pattern '^ok ').Count
    if ($count -lt $Minimum -or (Select-String -LiteralPath $log -Pattern '^FAIL')) { throw "Incomplete checks ($count) in $log" }
    foreach ($name in $Required) {
        if (!(Select-String -LiteralPath $log -Pattern ('^ok +'+[regex]::Escape($name)) -Quiet)) { throw "Missing check '$name' in $log" }
    }
    $count
}

try {
    [Diagnostics.Process]::GetCurrentProcess().PriorityClass='BelowNormal'
    if ((Get-PSDrive ([IO.Path]::GetPathRoot($root).TrimEnd(':\'))).Free -lt 5GB -or (Get-PSDrive C).Free -lt 3GB) { throw 'Insufficient disk space for release build.' }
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
    Mark 'windows'
    $assets = "$output\github"
    New-Item -ItemType Directory -Path $assets | Out-Null
    # Freeze the installer's inputs before the tests write screenshots beside their executable.
    $package = "$root\installer-input"
    Copy-Item -LiteralPath $stage -Destination $package -Recurse
    if (@(Get-ChildItem -LiteralPath $package -File -Recurse -Force).Count -ne $runtime.Count) { throw 'Unexpected installer files.' }
    foreach ($entry in $runtime) {
        if ((Get-FileHash -LiteralPath "$package\$($entry.name)").Hash -ne $entry.hash) { throw "Installer input changed: $($entry.name)" }
    }
    $installer = Run-Low $compiler @(('/DAppVersion='+$version),('/DStageDir='+$package),('/DOutputDir='+$assets),"$source\packaging\ArkCopyBuffer.iss") "$root\core-setup.log" -Background
    foreach ($name in 'INSTALL.txt','INSTALL-RU.txt','LICENSE') { Copy-Item -LiteralPath "$package\$name" -Destination $assets }
    & "$source\packaging\Build-Phone.ps1" -WorkRoot $root -Version $version -Sdk $sdk *> "$root\phone.log"
    Mark 'phone'

    & "$source\packaging\Test-Distribution.ps1" -StageRoot $root *> "$root\distribution-check.log"
    $regressions = Assert-Checks "$root\distribution-selftest" 1285 @(
        'phone: TLS pairing','explicitly protected links','delayed Ctrl+V rejects','delayed paste requires',
        'folder ZIP inherits','original rich copy remains','full editor retains','cancel clears inline draft',
        'animation: second frame moves','animation: a stall','animation: closing releases')
    Mark 'distribution'
    $map = "$root\history-map-checks"
    Run-Low $exe @('--history-map-selftest',$map) "$root\history-map.log" 150000
    $history = Assert-Checks $map 210 @('cloud-only exclusion survives','intervening copy cancels','clipboard sequence belongs')
    Mark 'history'
    $languages = @('en','ru','zh-Hans','zh-Hant','zh-HK','ja','hi')
    foreach ($language in $languages) {
        $directory = "$root\locale-$language"
        $options = @('--localization-selftest',$directory,$language)
        if ($language -ne 'en') { $options += '--symbols' } # English ran in the full regression suite.
        Run-Low $exe $options "$root\locale-$language.process.log" 120000
        if (!(Select-String -LiteralPath "$directory\PASS.txt" -SimpleMatch "($language)." -Quiet)) { throw "Localization failed for $language" }
    }
    Mark 'localization'
    & "$source\packaging\Test-Updater.ps1" -Sdk $sdk -App $exe *> "$root\helper-check.log"
    if ($LASTEXITCODE) { throw 'Updater helper verification failed.' }
    Mark 'updater'
    if (!$installer.WaitForExit(600000) -or $installer.ExitCode -ne 0) { throw "Installer failed. See $root\core-setup.log" }
    $setup = Get-Item -LiteralPath "$assets\CopyBuffalo-Setup.exe"
    if ($setup.VersionInfo.ProductVersion.Trim() -ne $version -or $setup.VersionInfo.ProductName.Trim() -ne 'CopyBuffalo') {
        throw 'Unexpected installer version or product.'
    }
    $timings['installerDuration'] = [math]::Round(($installer.ExitTime - $installer.StartTime).TotalSeconds,1)

    # Apply the exact exported source patch to the previous tree in a private index.
    $patch = "$assets\CopyBuffalo-$version.patch"
    git -C $repo diff --binary --full-index --no-ext-diff --no-textconv $previous $commit "--output=$patch"
    if ($LASTEXITCODE) { throw 'Source patch export failed.' }
    $oldIndex = $env:GIT_INDEX_FILE
    try {
        $env:GIT_INDEX_FILE = "$root\temp\patch.index"
        git -C $repo read-tree $previous
        if ($LASTEXITCODE) { throw 'Cannot read previous release tree.' }
        git -C $repo apply --cached --whitespace=nowarn $patch
        if ($LASTEXITCODE) { throw 'Cannot apply source patch.' }
        $tree = git -C $repo write-tree
        if ($LASTEXITCODE -or $tree -ne (git -C $repo rev-parse "$commit^{tree}")) { throw 'Source patch produced the wrong Git tree.' }
    } finally { $env:GIT_INDEX_FILE = $oldIndex }

    $manifest.version = $version
    $manifest.sourceCommit = $commit
    $manifest.previous = $previous
    $manifest.languages = $languages
    $manifest.ai = $aiModel.Description
    $manifest.modelSha256 = $aiModel.Sha256
    $manifest.aiInstaller = "https://github.com/Arkanoidvfx/CopyBuffalo/releases/download/$($aiModel.Tag)/CopyBuffalo-AI-Setup.exe"
    $manifest.phoneCertificateSha256 = (Get-Content "$source\packaging\phone-signer.sha256" -Raw).Trim()
    $manifest | ConvertTo-Json | Set-Content "$assets\manifest.json" -Encoding utf8
    $notes = Get-Content "$source\packaging\ReleaseNotes.md" -Raw
    $notes.TrimEnd() + [Environment]::NewLine + [Environment]::NewLine +
        "The source patch applies to $previous. Checks passed for $regressions regressions, $history isolated clipboard and history checks, $($languages.Count) languages, the updater helper, FFmpeg, OCR and Android pairing." |
        Set-Content "$root\release-notes.md" -Encoding utf8
    function AssetRecord($file) {
        [ordered]@{name=$file.Name;bytes=$file.Length;digest='sha256:'+(Get-FileHash -LiteralPath $file.FullName).Hash.ToLowerInvariant()}
    }
    $records = @(Get-ChildItem -LiteralPath $assets -File | Sort-Object Name | ForEach-Object { AssetRecord $_ })
    $records | ForEach-Object { $_.digest.Substring(7)+'  '+$_.name } | Set-Content "$assets\SHA256SUMS.txt" -Encoding ascii
    $records += AssetRecord (Get-Item "$assets\SHA256SUMS.txt")
    Mark 'verified'
    @{version=$version;sourceCommit=$commit;previous=$previous;productVersion=$product.ProductVersion;assets=$records;
        notesHash=(Get-FileHash "$root\release-notes.md").Hash;regressions=$regressions;history=$history;languages=$languages;
        validated=[DateTime]::UtcNow.ToString('o')} | ConvertTo-Json -Depth 6 | Set-Content "$root\validation.json"
    "PASS v$version in $($timings.verified)s. $regressions regressions, $history history checks, $($languages.Count) languages, Windows installer, Android pairing and signature, patch verified." | Set-Content "$root\PASS.txt"
} catch {
    $_ | Out-String | Set-Content "$root\failure.txt"
    if ($installer -and !$installer.HasExited) { $installer.Kill() }
    exit 1
}
