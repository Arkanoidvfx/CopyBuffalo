# Verification is local by default. Only the explicit upload modes may contact GitHub.
[CmdletBinding(DefaultParameterSetName='Check')]
param(
    [string]$WorkRoot,
    [Parameter(ParameterSetName='Draft')][switch]$Draft,
    [Parameter(ParameterSetName='Publish')][switch]$Publish
)
$ErrorActionPreference = 'Stop'
$repo = Split-Path $PSScriptRoot
$version = ([xml](Get-Content "$repo\ArkCopyBuffer.csproj" -Raw)).Project.PropertyGroup.Version | Where-Object { $_ } | Select-Object -First 1
$tag = "v$version"
$commit = git -C $repo rev-parse --verify HEAD
if ($LASTEXITCODE) { throw 'No release commit.' }
$root = if ($WorkRoot) { [IO.Path]::GetFullPath($WorkRoot) } else { "$repo\.tmp\release-$tag-$($commit.Substring(0,8))" }
$assetsDir = Join-Path $root 'dist\github'
$notes = Join-Path $root 'release-notes.md'
$validation = Get-Content "$root\validation.json" -Raw | ConvertFrom-Json
$records = $validation.assets
if ($LASTEXITCODE -or $commit -ne $validation.sourceCommit -or $validation.version -ne $version -or
    $validation.productVersion -ne "$version+$commit" -or !(Test-Path -LiteralPath "$root\PASS.txt") -or
    (Get-FileHash $notes).Hash -ne $validation.notesHash) { throw 'Release commit, notes or version failed validation.' }
$dirty = git -C $repo status --porcelain
if ($LASTEXITCODE -or $dirty) { throw 'Release requires a clean working tree.' }
$expected = @('CopyBuffalo-Setup.exe','CopyBuffaloPhone.apk',"CopyBuffalo-$version.patch",'INSTALL.txt','INSTALL-RU.txt','LICENSE','manifest.json','SHA256SUMS.txt')
if ((Compare-Object $expected @($records.name) -CaseSensitive) -or
    (Compare-Object $expected @((Get-ChildItem -LiteralPath $assetsDir -File -Force).Name) -CaseSensitive)) { throw 'Unexpected release file list.' }
$sums = Get-Content "$assetsDir\SHA256SUMS.txt"
if ($sums.Count -ne $expected.Count-1) { throw 'Unexpected checksum count.' }
foreach ($record in $records) {
    $file = Get-Item -LiteralPath (Join-Path $assetsDir $record.name)
    $hash = (Get-FileHash -LiteralPath $file.FullName).Hash.ToLowerInvariant()
    if ($file.Length -ne $record.bytes -or "sha256:$hash" -ne $record.digest -or
        ($file.Name -ne 'SHA256SUMS.txt' -and $sums -cnotcontains "$hash  $($file.Name)")) { throw "Changed release asset: $($file.Name)" }
}
"Verified $tag at $commit. $($records.Count) local assets in $assetsDir"
if (!$Draft -and !$Publish) { return }

$slug = 'Arkanoidvfx/CopyBuffalo'
$env:GH_PROMPT_DISABLED = '1'
$origin = git -C $repo remote get-url --push origin
if ($LASTEXITCODE -or $origin -notmatch '^(https://github\.com/|git@github\.com:)Arkanoidvfx/CopyBuffalo(\.git)?$') { throw 'Unexpected release remote.' }
$tip = git -C $repo ls-remote origin "refs/tags/$tag"
if ($LASTEXITCODE -or ($tip -and ($tip -split '\s+')[0] -ne $commit)) { throw 'Cannot verify the tag or it already refers to another commit.' }
$latest = gh api "repos/$slug/releases/latest" --jq .tag_name
if ($LASTEXITCODE -or $latest -ne $validation.previous) { throw 'Latest release has changed. Review the patch base.' }
& git -C $repo push --atomic origin "${commit}:refs/heads/main" "${commit}:refs/tags/$tag"
if ($LASTEXITCODE) { throw 'Atomic push failed.' }
& git -C $repo fetch --no-tags origin "refs/tags/${tag}:refs/tags/$tag"
if ($LASTEXITCODE) { throw 'Could not verify local release tag.' }

function Get-Release([int64]$Id) {
    $result = gh api "repos/$slug/releases/$Id" | ConvertFrom-Json
    if ($LASTEXITCODE -or !$result.draft -or $result.tag_name -cne $tag) { throw 'Expected a matching draft.' }
    $result
}
$releaseId = gh release view $tag --repo $slug --json databaseId --jq .databaseId 2>$null
if ($LASTEXITCODE) {
    gh release create $tag --repo $slug --verify-tag --draft --title "CopyBuffalo $tag" --notes-file $notes
    if ($LASTEXITCODE) { throw 'Draft creation failed.' }
    $releaseId = gh release view $tag --repo $slug --json databaseId --jq .databaseId
    if ($LASTEXITCODE -or !$releaseId) { throw 'Draft ID not found.' }
}
$remote = Get-Release $releaseId
function Test-Asset($Remote, $Local) {
    $Remote -and $Remote.state -eq 'uploaded' -and $Remote.size -eq $Local.bytes -and $Remote.digest -eq $Local.digest
}
function Assert-Assets($Release) {
    if ($Release.assets.Count -ne $records.Count) { throw 'Unexpected remote asset count.' }
    foreach ($record in $records) {
        if (!(Test-Asset ($Release.assets | Where-Object name -CEQ $record.name) $record)) { throw "Remote checksum mismatch: $($record.name)" }
    }
}
foreach ($record in ($records | Sort-Object bytes)) {
    $existing = $remote.assets | Where-Object name -CEQ $record.name
    if (Test-Asset $existing $record) { continue }
    if ($existing) { throw "Review conflicting draft asset: $($record.name)" }
    gh release upload $tag (Join-Path $assetsDir $record.name) --repo $slug
    if ($LASTEXITCODE) { throw "Upload interrupted at $($record.name). Rerun to resume." }
}
$remote = Get-Release $releaseId
Assert-Assets $remote
if ($remote.body.Replace("`r",'').Trim() -cne (Get-Content $notes -Raw).Replace("`r",'').Trim()) { throw 'Draft notes differ.' }
if (!$Publish) { "Draft verified. $($remote.html_url)"; return }
gh release edit $tag --repo $slug --draft=false --latest=true
if ($LASTEXITCODE) { throw 'Publication failed.' }
$public = Invoke-RestMethod -Uri "https://api.github.com/repos/$slug/releases/latest" -Headers @{'User-Agent'='CopyBuffalo-release'}
if ($public.tag_name -ne $tag -or $public.draft -or $public.id -ne $releaseId) { throw 'The public API has not confirmed Latest.' }
Assert-Assets $public
foreach ($file in $public.assets | Where-Object name -in 'CopyBuffalo-Setup.exe','CopyBuffaloPhone.apk') {
    $status = curl.exe -L -I -sS -o NUL -w '%{http_code}' -- $file.browser_download_url
    if ($LASTEXITCODE -or $status -ne '200') { throw "Anonymous download failed: $($file.name) HTTP $status" }
}
@{url=$public.html_url;sourceCommit=$commit;assets=$records;published=[DateTime]::UtcNow.ToString('o')} | ConvertTo-Json -Depth 6 | Set-Content "$root\publication.json"
"Public release verified. $($public.html_url)"
