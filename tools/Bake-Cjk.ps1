<#
.SYNOPSIS
  Bakes the reading tables behind the CJK groups of the Symbols tab:
    Assets\Cjk\kanji.tsv     Japanese readings, meanings and frequency, from KANJIDIC2 (CC BY-SA 4.0)
    Assets\Cjk\hanzi.tsv     Mandarin and Korean readings, meanings and frequency, from the Unicode Han Database
    Assets\Cjk\frequent.txt  the 100 most frequent hanzi, simplified and traditional: the static "Chinese" group
  Verify new upstream digests independently before updating these pins and Assets\Cjk\README.md.
.DESCRIPTION
  Row order is the search order (most frequent first), so the app never sorts. A traditional form follows its
  simplified form. The script stops when a source field comes out empty: a renamed Unihan property must not
  silently bake a table without readings.
#>
param(
    [ValidateSet('18.0.0')][string]$UnicodeVersion = '18.0.0',
    # Reuse the files already in .cache\cjk instead of downloading them again.
    [switch]$Offline
)
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
$root = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$cache = Join-Path $root '.cache\cjk'
$assets = Join-Path $root 'Assets\Cjk'
# Each download gets its own folder: nothing else is ever read from there.
$unihanZip = Join-Path $cache 'unihan\Unihan.zip'
$unihanDir = Join-Path $cache 'unihan\x'
$kanjidicGz = Join-Path $cache 'kanjidic\kanjidic2.xml.gz'
$unicodeLicence = Join-Path $cache 'licence-unicode\license.txt'
$ccLicence = Join-Path $cache 'licence-cc\legalcode.txt'
New-Item -ItemType Directory -Force (Split-Path $unihanZip), (Split-Path $kanjidicGz), (Split-Path $unicodeLicence), (Split-Path $ccLicence), $assets | Out-Null

function Get-VerifiedArchive($Name, $Url, $Path, $Hash) {
    if ((Test-Path -LiteralPath $Path) -and (Get-FileHash -LiteralPath $Path -Algorithm SHA256).Hash -eq $Hash) { return }
    if ($Offline) { throw "$Name checksum mismatch" }

    # KANJIDIC2 rotates daily. Keep the cached input until a replacement matches its pin.
    $part = "$Path.$([guid]::NewGuid().ToString('N')).partial"
    try {
        Invoke-WebRequest $Url -OutFile $part -UserAgent 'cjk-bake'
        if ((Get-FileHash -LiteralPath $part -Algorithm SHA256).Hash -ne $Hash) { throw "$Name checksum mismatch" }
        [IO.File]::Move($part, $Path, $true)
    } finally { [IO.File]::Delete($part) }
}

Get-VerifiedArchive Unihan "https://www.unicode.org/Public/$UnicodeVersion/ucd/Unihan.zip" $unihanZip '4C93EA9C1F636451729A840978F1667A53886AF37BA854FDCCE109721C63D43E'
Get-VerifiedArchive KANJIDIC2 'https://www.edrdg.org/kanjidic/kanjidic2.xml.gz' $kanjidicGz '7EF5AC1F5705728AE94641C742FED2211514E54A2C6920D76F62F4DDE3045190'
if (-not $Offline) {
    Invoke-WebRequest 'https://www.unicode.org/license.txt' -OutFile $unicodeLicence -UserAgent 'cjk-bake'
    Invoke-WebRequest 'https://creativecommons.org/licenses/by-sa/4.0/legalcode.txt' -OutFile $ccLicence -UserAgent 'cjk-bake'
}
# The licences travel with the tables: both go to licenses\ of a distribution.
Copy-Item $unicodeLicence (Join-Path $assets 'Unicode-License-V3.txt')
$notice = @'
kanji.tsv is derived from KANJIDIC2 (https://www.edrdg.org/wiki/index.php/KANJIDIC_Project), the property of the
Electronic Dictionary Research and Development Group (https://www.edrdg.org/), used in conformance with the
Group's licence (https://www.edrdg.org/edrdg/licence.html).

Changes: a subset of the characters and fields, ordered by frequency (tools/Bake-Cjk.ps1 in the CopyBuffalo source).
kanji.tsv is licensed under the Creative Commons Attribution-ShareAlike 4.0 International licence, which follows.

=======================================================================

'@
[IO.File]::WriteAllText((Join-Path $assets 'KANJIDIC2-CC-BY-SA-4.0.txt'),
    ($notice + [IO.File]::ReadAllText($ccLicence)).Replace("`r`n", "`n"), [Text.UTF8Encoding]::new($false))
if (Test-Path $unihanDir) { Remove-Item $unihanDir -Recurse -Force }
Expand-Archive $unihanZip $unihanDir

function Require($condition, $message) { if (-not $condition) { throw "Bake check failed: $message" } }
function Write-Table($path, $header, $rows) {
    [IO.File]::WriteAllText($path, (($header + $rows) -join "`n") + "`n", [Text.UTF8Encoding]::new($false))
}
function Glyph([int]$code) { [char]::ConvertFromUtf32($code) }

# ---------- KANJIDIC2 ----------
$settings = [Xml.XmlReaderSettings]::new()
# The inline DTD only declares elements ("Ignore" trips over its comments). Nothing external is fetched,
# and a file that suddenly declared entities could expand to no more than a kilobyte.
$settings.DtdProcessing = 'Parse'
$settings.XmlResolver = $null
$settings.MaxCharactersFromEntities = 1024
$gzip = [IO.Compression.GZipStream]::new([IO.File]::OpenRead($kanjidicGz), [IO.Compression.CompressionMode]::Decompress)
try {
    $reader = [Xml.XmlReader]::Create($gzip, $settings)
    $doc = [Xml.XmlDocument]::new()
    $doc.Load($reader)
}
finally { $gzip.Dispose() }
$kanjidicVersion = $doc.SelectSingleNode('/kanjidic2/header/database_version').InnerText

$kanji = foreach ($c in $doc.SelectNodes('/kanjidic2/character')) {
    $grade = $c.SelectSingleNode('misc/grade')
    $freq = $c.SelectSingleNode('misc/freq')
    if (-not $grade -and -not $freq) { continue } # outside jōyō, jinmeiyō and the newspaper ranking
    $text = { param($xpath) @($c.SelectNodes($xpath) | ForEach-Object InnerText) }
    [pscustomobject]@{
        Char    = $c.SelectSingleNode('literal').InnerText
        On      = (& $text "reading_meaning/rmgroup/reading[@r_type='ja_on']") -join ' '
        Kun     = (& $text "reading_meaning/rmgroup/reading[@r_type='ja_kun']") -join ' '
        Meaning = ((& $text 'reading_meaning/rmgroup/meaning[not(@m_lang)]') | Select-Object -First 5) -join ', '
        Freq    = if ($freq) { [int]$freq.InnerText } else { 0 }
        Grade   = if ($grade) { [int]$grade.InnerText } else { 0 }
        Strokes = [int]$c.SelectSingleNode('misc/stroke_count').InnerText
    }
}
# Most used first: newspaper rank, then school grade, then the simpler character.
$kanji = @($kanji | Sort-Object @{ Expression = { if ($_.Freq) { $_.Freq } else { 99999 } } },
    @{ Expression = { if ($_.Grade) { $_.Grade } else { 99 } } }, Strokes, Char)
$kanjiSet = [Collections.Generic.HashSet[string]]::new([string[]]$kanji.Char)

Require ($kanji.Count -ge 2900 -and $kanji.Count -le 3600) "kanji rows: $($kanji.Count)"
Require (@($kanji | Where-Object On).Count -ge 2800) 'kanji with an on reading'
Require (@($kanji | Where-Object Kun).Count -ge 2300) 'kanji with a kun reading'
Require (@($kanji | Where-Object Meaning).Count -ge 2900) 'kanji with a meaning'
$tree = $kanji | Where-Object Char -eq (Glyph 0x6728)
Require ($tree.On -match (Glyph 0x30E2) -and $tree.Kun.Split(' ') -contains (Glyph 0x304D) -and $tree.Meaning -match 'tree') 'row U+6728'

Write-Table (Join-Path $assets 'kanji.tsv') @(
    "# KANJIDIC2 $kanjidicVersion, (c) Electronic Dictionary Research and Development Group, CC BY-SA 4.0. Baked by tools/Bake-Cjk.ps1."
    "# char`ton`tkun`tmeaning`tfreq`tgrade`tstrokes"
) ($kanji | ForEach-Object { $_.Char, $_.On, $_.Kun, $_.Meaning, $_.Freq, $_.Grade, $_.Strokes -join "`t" })

# ---------- Unihan ----------
$fields = 'kMandarin', 'kHanyuPinlu', 'kHangul', 'kDefinition', 'kTGH', 'kGradeLevel', 'kTotalStrokes', 'kSimplifiedVariant', 'kTraditionalVariant'
$u = @{}
foreach ($f in $fields) { $u[$f] = [Collections.Generic.Dictionary[int, string]]::new() }
foreach ($file in 'Unihan_Readings.txt', 'Unihan_OtherMappings.txt', 'Unihan_DictionaryLikeData.txt', 'Unihan_IRGSources.txt', 'Unihan_Variants.txt') {
    foreach ($line in [IO.File]::ReadLines((Join-Path $unihanDir $file))) {
        if ($line.Length -lt 3 -or $line[0] -ne 'U') { continue }
        $parts = $line.Split("`t", 3)
        $table = $u[$parts[1]]
        if ($null -ne $table) { $table[[Convert]::ToInt32($parts[0].Substring(2), 16)] = $parts[2] }
    }
}
foreach ($f in $fields) { Require ($u[$f].Count -gt 2000) "Unihan field $f has $($u[$f].Count) rows" }

function Field($name, [int]$code) { $value = $null; if ($u[$name].TryGetValue($code, [ref]$value)) { $value } else { '' } }
function Codes($name, [int]$code) {
    foreach ($ref in (Field $name $code).Split(' ', [StringSplitOptions]::RemoveEmptyEntries)) {
        $other = [Convert]::ToInt32($ref.Substring(2), 16)
        if ($other -ne $code) { $other }
    }
}
function Count([int]$code) {
    $sum = 0
    foreach ($m in [regex]::Matches((Field 'kHanyuPinlu' $code), '\((\d+)\)')) { $sum += [int]$m.Groups[1].Value }
    $sum
}
function Toneless($reading) {
    ($reading.Normalize('FormD') -replace '[̀́̄̌]', '').Normalize('FormC')
}
function Row([int]$code, $form, [int]$count) {
    # Customary reading first, then the other attested ones; tone marks stay for the tooltip.
    $pinyin = @((Field 'kMandarin' $code).Split(' ', [StringSplitOptions]::RemoveEmptyEntries)) +
        @([regex]::Matches((Field 'kHanyuPinlu' $code), '([^\s(]+)\(') | ForEach-Object { $_.Groups[1].Value }) | Select-Object -Unique
    # The corpus also counts the unstressed form ("shi" beside "shì"): the same syllable, not another reading.
    $pinyin = @($pinyin | Where-Object { $r = $_; (Toneless $r) -cne $r -or -not ($pinyin | Where-Object { $_ -cne $r -and (Toneless $_) -ceq $r }) })
    # "E" marks the reading taught in school: it goes first.
    $hangul = (Field 'kHangul' $code).Split(' ', [StringSplitOptions]::RemoveEmptyEntries) |
        Sort-Object { $_ -notmatch ':\d*E' } -Stable | ForEach-Object { $_.Split(':')[0] } | Select-Object -Unique
    # Three senses are enough for a tooltip; the rest is astronomy and Kangxi radical numbers.
    $senses = ((Field 'kDefinition' $code) -replace ';?\s*Kangxi radical \d+', '').Split(';') | ForEach-Object Trim | Where-Object { $_ } | Select-Object -First 3
    $meaning = $senses -join '; '
    if ($meaning.Length -gt 110) { $meaning = $meaning.Substring(0, $meaning.LastIndexOfAny(';,'.ToCharArray(), 110)) }
    (Glyph $code), ($pinyin -join ' '), ($hangul -join ' '), $meaning, $form, $count -join "`t"
}

# Simplified set: the 3500 first-tier characters of the Table of General Standard Chinese Characters.
$simplified = @($u.kTGH.GetEnumerator() | Where-Object { [int]$_.Value.Split(':')[1] -le 3500 } | ForEach-Object Key)
Require ($simplified.Count -eq 3500) "TGH first tier: $($simplified.Count)"
$inSimplified = [Collections.Generic.HashSet[int]]::new([int[]]$simplified)
$strokes = { param($code) [int]((Field 'kTotalStrokes' $code).Split(' ')[0]) }
# kTraditionalVariant alone cannot tell a living form from a rare one (出 lists 齣, 只 lists 戠) and lists the
# character itself unreliably. The Hong Kong primary-school grade can: a graded character is in everyday traditional use.
$grade = { param($code) $g = Field 'kGradeLevel' $code; if ($g) { [int]$g } else { 0 } }

# Form marks. Base rows: S = simplified only, blank = written the same in both scripts.
# Variant rows follow their base: T = the form a traditional reader expects first, t = traditional, but the base stays first.
$ranked = $simplified | ForEach-Object { [pscustomobject]@{ Code = $_; Count = Count $_; Strokes = & $strokes $_ } } |
    Sort-Object @{ Expression = 'Count'; Descending = $true }, Strokes, Code
$done = [Collections.Generic.HashSet[int]]::new()
$rows = [Collections.Generic.List[string]]::new()
$rare = [Collections.Generic.List[int]]::new()
$frequentSimplified = [Collections.Generic.List[string]]::new()
$frequentTraditional = [Collections.Generic.List[string]]::new()
foreach ($s in $ranked) {
    $own = & $grade $s.Code
    $variants = @(Codes 'kTraditionalVariant' $s.Code | Where-Object { -not $inSimplified.Contains($_) })
    $living = @($variants | Where-Object { (& $grade $_) -or (Field 'kHanyuPinlu' $_) } |
        Sort-Object { $g = & $grade $_; if ($g) { $g } else { 9 } } -Stable)
    $rare.AddRange([int[]]@($variants | Where-Object { $living -notcontains $_ }))
    $rows.Add((Row $s.Code $(if ($living -and -not $own) { 'S' } else { '' }) $s.Count))
    [void]$done.Add($s.Code)
    $preferred = $null
    foreach ($t in $living) {
        $g = & $grade $t
        $first = -not $own -or ($g -and $g -lt $own)
        if ($first -and -not $preferred) { $preferred = $t }
        if ($done.Add($t)) { $rows.Add((Row $t $(if ($first) { 'T' } else { 't' }) $s.Count)) }
    }
    if ($frequentSimplified.Count -lt 100) {
        $frequentSimplified.Add((Glyph $s.Code))
        $frequentTraditional.Add((Glyph $(if ($preferred) { $preferred } else { $s.Code })))
    }
}
# Graded characters the loop has not reached (their simplified partner is outside the first tier), then the rare variants.
$tail = @($u.kGradeLevel.Keys | Where-Object { -not $done.Contains($_) } | Sort-Object { & $grade $_ }, { & $strokes $_ }, { $_ }) +
    @($rare | Sort-Object { & $strokes $_ }, { $_ })
foreach ($t in $tail) { if ($done.Add($t)) { $rows.Add((Row $t 't' 0)) } }
$chineseRows = $rows.Count
# Kanji outside both Chinese sets: kept for the tooltip (pinyin, Korean), never offered as a Chinese character.
foreach ($k in $kanji) {
    $code = [char]::ConvertToUtf32($k.Char, 0)
    if ($done.Add($code) -and ((Field 'kMandarin' $code) -or (Field 'kHangul' $code))) { $rows.Add((Row $code 'J' 0)) }
}

$parsed = $rows | ForEach-Object { , $_.Split("`t") }
Require ($chineseRows -ge 4500 -and $chineseRows -le 8500) "hanzi rows: $chineseRows"
Require (@($parsed | Where-Object { $_[4] -ne 'J' -and $_[1] }).Count -ge $chineseRows * 0.99) 'hanzi with pinyin'
Require (@($parsed | Where-Object { $_[4] -ne 'J' -and $_[3] }).Count -ge $chineseRows * 0.97) 'hanzi with a meaning'
Require (@($parsed | Where-Object { $_[2] }).Count -ge 3000) 'hanzi with a Korean reading'
Require (@($parsed | Where-Object { [int]$_[5] -gt 0 }).Count -ge 3000) 'hanzi with a frequency count'
$walk = $parsed | Where-Object { $_[0] -eq (Glyph 0x884C) }
Require ($walk[1].Split(' ') -contains "h$([char]0xE1)ng" -and $walk[1].StartsWith("x$([char]0xED)ng")) 'row U+884C'
Require ($frequentSimplified.Count -eq 100 -and $frequentSimplified[0] -eq (Glyph 0x7684)) 'frequent hanzi'

Write-Table (Join-Path $assets 'hanzi.tsv') @(
    "# Unicode Han Database $UnicodeVersion, (c) Unicode, Inc., Unicode License V3. Baked by tools/Bake-Cjk.ps1."
    "# char`tpinyin`thangul`tmeaning`tform (S simplified, T traditional, J Japanese only)`tcount"
) $rows
Write-Table (Join-Path $assets 'frequent.txt') @() @(($frequentSimplified -join ' '), ($frequentTraditional -join ' '))

'kanji.tsv   {0,5} rows   KANJIDIC2 {1}' -f $kanji.Count, $kanjidicVersion
'hanzi.tsv   {0,5} rows   ({1} Chinese, {2} tooltip-only)   Unihan {3}' -f $rows.Count, $chineseRows, ($rows.Count - $chineseRows), $UnicodeVersion
foreach ($file in $unihanZip, $kanjidicGz) { '{0,-18} {1}' -f (Split-Path $file -Leaf), (Get-FileHash $file -Algorithm SHA256).Hash }
foreach ($file in 'kanji.tsv', 'hanzi.tsv', 'frequent.txt') { '{0,-18} {1,9:N0} bytes' -f $file, (Get-Item (Join-Path $assets $file)).Length }
