param(
    [string]$InputsRepo = (Split-Path $PSScriptRoot),
    [string]$OutputDirectory,
    [string]$AiDir,
    [string]$Iscc,
    [string]$Model
)
$ErrorActionPreference = 'Stop'
$pack = Import-PowerShellDataFile (Join-Path $PSScriptRoot 'AiModel.psd1')
if (!$OutputDirectory) { $OutputDirectory = Join-Path $InputsRepo ('dist/' + $pack.Tag) }
if (!$AiDir) { $AiDir = Join-Path $InputsRepo '.cache/distribution-ai' }
if (!$Iscc) { $Iscc = Join-Path $InputsRepo '.cache/distribution-tools/inno/ISCC.exe' }
if (!$Model) { $Model = Join-Path $InputsRepo ('.cache/models/' + $pack.FileName) }
if ((Get-FileHash -LiteralPath $Model).Hash -ne $pack.Sha256) { throw 'MiniCPM model SHA-256 mismatch.' }
& nvidia-smi --query-gpu=name,memory.total,memory.used,memory.free,utilization.gpu --format=csv,noheader,nounits
& nvidia-smi --query-compute-apps=pid,process_name,used_memory --format=csv,noheader,nounits
foreach ($part in 'cpu','cuda') {
    foreach ($file in 'llama-server.exe','llama.dll','ggml.dll') {
        if (!(Test-Path -LiteralPath (Join-Path $AiDir "$part/$file"))) { throw "Missing AI runtime file: $part/$file" }
    }
    $process = Start-Process -FilePath (Join-Path $AiDir "$part\llama-server.exe") -ArgumentList '--version' -WindowStyle Hidden -PassThru
    if (!$process.WaitForExit(15000)) { $process.Kill(); throw "Timed out checking $part runtime." }
    if ($process.ExitCode) { throw "Failed to start $part runtime." }
}
New-Item -ItemType Directory -Force $OutputDirectory | Out-Null
$modelBytes = (Get-Item -LiteralPath $Model).Length
& $Iscc "/DAiDir=$AiDir" "/DOutputDir=$OutputDirectory" "/DPackVersion=$($pack.Version)" "/DPackTag=$($pack.Tag)" "/DModelName=$($pack.FileName)" "/DModelHash=$($pack.Sha256)" "/DModelSize=$modelBytes" (Join-Path $PSScriptRoot 'AiPack.iss')
if ($LASTEXITCODE) { throw "AI installer compilation failed ($LASTEXITCODE)." }
# Upload the verified model directly from its cache. Its own asset fits GitHub's file limit.
$installer = Get-Item -LiteralPath (Join-Path $OutputDirectory 'CopyBuffalo-AI-Setup.exe')
@(
    (Get-FileHash $installer.FullName).Hash.ToLowerInvariant() + '  ' + $installer.Name
    $pack.Sha256 + '  ' + $pack.FileName
) | Set-Content (Join-Path $OutputDirectory 'SHA256SUMS.txt') -Encoding ascii
