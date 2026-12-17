# Sign only after compiling and testing both sides of the pairing protocol.
param([string]$WorkRoot, [string]$Version, [string]$Sdk)
$ErrorActionPreference = 'Stop'
$source = Split-Path $PSScriptRoot
$phone = Join-Path $source 'phone'
$tools = Join-Path $env:ANDROID_HOME 'build-tools\35.0.0'
$signer = Join-Path $tools 'lib\apksigner.jar'
$keyDir = Join-Path $env:LOCALAPPDATA 'CopyBuffaloSigning'
$pin = (Get-Content "$PSScriptRoot\phone-signer.sha256" -Raw).Trim()
$apk = "$WorkRoot\dist\github\CopyBuffaloPhone.apk"
if (Test-Path -LiteralPath $apk) { throw 'Refusing to replace a signed APK.' }
& "$phone\gradlew.bat" -p $phone --offline --console=plain assembleRelease *> "$WorkRoot\android.log"
if ($LASTEXITCODE) { throw "Android build failed. See $WorkRoot\android.log" }

$build = "$phone\app\build"
$probe = "$WorkRoot\phone-probe"
New-Item -ItemType Directory -Path $probe | Out-Null
Copy-Item "$PSScriptRoot\PhoneProbe.cs.txt" "$probe\Program.cs"
Copy-Item "$PSScriptRoot\PhoneProbe.csproj.txt" "$probe\probe.csproj"
$dll = "$source\bin\Release\net10.0-windows\win-x64\ArkCopyBuffer.dll"
& $Sdk build "$probe\probe.csproj" "-p:DesktopAssembly=$dll" --nologo *> "$probe\build.log"
if ($LASTEXITCODE) { throw "Phone probe build failed. See $probe\build.log" }
function Find-Jar($module, $name) {
    $jar = @(Get-ChildItem "$env:GRADLE_USER_HOME\caches\modules-2\files-2.1\$module" -Recurse -File -Filter $name)
    if ($jar.Count -ne 1) { throw "Expected one cached $name" }
    $jar[0].FullName
}
$kotlin = Find-Jar 'org.jetbrains.kotlin\kotlin-stdlib\2.1.0' 'kotlin-stdlib-2.1.0.jar'
$json = Find-Jar 'org.json\json\20240303' 'json-20240303.jar'
$cp = "$probe;$json;$build\tmp\kotlin-classes\release;$env:ANDROID_HOME\platforms\android-35\android.jar;$kotlin"
& javac -d $probe -cp $cp "$PSScriptRoot\Check.java"
if ($LASTEXITCODE) { throw 'JVM probe compilation failed.' }
& $Sdk "$probe\bin\Debug\net10.0-windows\probe.dll" (Get-Command java.exe).Source -cp $cp Check
if ($LASTEXITCODE) { throw 'Windows/Android TLS pairing check failed.' }

$unsigned = "$build\outputs\apk\release\app-release-unsigned.apk"
$password = Get-Content -LiteralPath "$keyDir\password.dpapi" | ConvertTo-SecureString
try {
    # Never put the password in process arguments, build files or environment variables.
    (ConvertFrom-SecureString $password -AsPlainText) | & java -jar $signer sign --ks "$keyDir\phone.p12" --ks-pass stdin --v4-signing-enabled false --out $apk $unsigned
    if ($LASTEXITCODE) { throw 'APK signing failed.' }
} finally { $password.Dispose() }
$cert = & java -jar $signer verify --verbose --print-certs $apk
if ($LASTEXITCODE -or $pin -notmatch '^[A-F0-9]{64}$' -or $cert -notcontains "Signer #1 certificate SHA-256 digest: $pin" -or
    $cert -notcontains 'Number of signers: 1') { throw 'APK signature or release identity mismatch.' }
$info = & "$tools\aapt.exe" dump badging $apk
$v = [version]$Version
$code = $v.Major * 1000000 + $v.Minor * 1000 + $v.Build + 1
if ($LASTEXITCODE -or $info -match '^application-debuggable' -or
    !$info[0].StartsWith("package: name='com.arkanoid.copybuffalo' versionCode='$code' versionName='$Version'")) {
    throw 'APK package, version or release mode mismatch.'
}
"PASS Android $Version ($code), verified release signature and package."
