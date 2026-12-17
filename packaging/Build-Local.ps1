param([switch]$Installers)
$ErrorActionPreference='Stop'
if ($Installers) { & "$PSScriptRoot\Build-Release.ps1"; return }
$repo=Split-Path $PSScriptRoot
$root=Join-Path $repo '.tmp\local-runner'
$stage=Join-Path $root 'app'
New-Item -ItemType Directory -Force $root,$stage,(Join-Path $root 'temp') | Out-Null
$env:TEMP=Join-Path $root 'temp';$env:TMP=$env:TEMP
[Diagnostics.Process]::GetCurrentProcess().PriorityClass='BelowNormal'
$sdk=Join-Path $repo '.cache\distribution-tools\dotnet\dotnet.exe'
if (!(Test-Path -LiteralPath $sdk)) { throw 'Project-local .NET 10 SDK is missing.' }
. "$PSScriptRoot\Isolation.ps1"
$station=[LocalBuildIsolation]::Open()
try {
    & $sdk publish (Join-Path $repo 'ArkCopyBuffer.csproj') -c Release --nologo -o $stage *> (Join-Path $root 'build.log')
    if ($LASTEXITCODE) { Get-Content -LiteralPath (Join-Path $root 'build.log') -Tail 25; throw 'Local publish failed.' }
    $exe=Join-Path $stage 'ArkCopyBuffer.exe'
    $output=Join-Path $root 'checks'
    $testPid=[LocalBuildIsolation]::Start($exe,('--selftest "'+$output+'" en'))
    $code=[LocalBuildIsolation]::Wait($testPid,150000)
    if ($code -ne 0) {
        [LocalBuildIsolation]::Stop($testPid)
        $log=Join-Path $output 'selftest.log'
        if (Test-Path -LiteralPath $log) { Get-Content -LiteralPath $log -Tail 20 }
        throw "Local checks failed: $code"
    }
    $log=Join-Path $output 'selftest.log'
    $count=(Select-String -LiteralPath $log -Pattern "^ok ").Count
    $head=(& git -C $repo rev-parse HEAD).Trim()
    $dirty=[bool](& git -C $repo status --porcelain)
    @{pid=$PID;station=$station;exe=$exe;sha256=(Get-FileHash -LiteralPath $exe).Hash;checks=$count;head=$head;workingTreeDirty=$dirty;finished=[DateTime]::UtcNow.ToString('o')} | ConvertTo-Json | Set-Content -LiteralPath (Join-Path $root 'result.json')
    "PASS: $count checks; built the local working copy (uncommitted changes: $dirty)."
    if ($env:GITHUB_STEP_SUMMARY) { "Local Windows build passed $count checks. Working-copy changes included: $dirty. No release was published." | Add-Content -LiteralPath $env:GITHUB_STEP_SUMMARY }
} finally { [LocalBuildIsolation]::Close() }
