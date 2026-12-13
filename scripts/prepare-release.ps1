# Run in PowerShell 7 on the Windows signing host after a successful main build.
[CmdletBinding()]
param(
    [Parameter(Mandatory)][long]$RunId,
    [Parameter(Mandatory)][string]$BuildTools,
    [Parameter(Mandatory)][string]$JavaHome,
    [string]$SigningDirectory = (Join-Path $env:USERPROFILE '.android\sound-isle-release'),
    [string]$Destination = "dist\release-$RunId"
)
$ErrorActionPreference = 'Stop'
$repo = 'Terry1238832/lan-media-controller'
$sha = git rev-parse HEAD
if ($LASTEXITCODE) { throw 'Run inside the checkout of the release commit' }
$run = gh run view $RunId --repo $repo --json conclusion,headBranch,headSha,workflowName | ConvertFrom-Json
if ($LASTEXITCODE -or $run.conclusion -ne 'success' -or $run.headBranch -ne 'main' -or $run.headSha -ne $sha -or
    $run.workflowName -ne 'Sound Isle · Build release packages') { throw 'Expected a successful main build at HEAD' }
if (Test-Path -LiteralPath $Destination) { throw 'Choose a new output directory' }
$out = (New-Item -ItemType Directory -Path $Destination).FullName
$inputs = New-Item -ItemType Directory -Path "$out\inputs"
foreach ($name in 'android-apk', 'windows-exe', 'macos-dmg', 'ios-ipa') {
    gh run download $RunId --repo $repo -n $name -D $inputs.FullName
    if ($LASTEXITCODE) { throw "Failed to fetch $name" }
}

$base = 'LanMediaController-v4.0.0'
foreach ($file in 'macOS.dmg','Windows-Portable.exe','iOS-Unsigned.ipa') {
    Copy-Item -LiteralPath "$inputs\$base-$file" -Destination $out
}
$apk = "$out\$base-Android.apk"
$jar = Join-Path $BuildTools 'lib\apksigner.jar'
$java = Join-Path $JavaHome 'bin\java.exe'
$key = Join-Path $SigningDirectory 'sound-isle.p12'
$password = Get-Content -LiteralPath "$SigningDirectory\pass.dpapi" -Raw | ConvertTo-SecureString
try {
    $env:ISLE_KEY_PASSWORD = [Net.NetworkCredential]::new('', $password).Password
    & $java -jar $jar sign --ks $key --ks-key-alias sound-isle --ks-pass env:ISLE_KEY_PASSWORD --v4-signing-enabled false --out $apk "$inputs\$base-Android-Unsigned.apk"
    if ($LASTEXITCODE) { throw 'Android signing failed' }
} finally {
    Remove-Item Env:ISLE_KEY_PASSWORD -ErrorAction SilentlyContinue
    $password.Dispose()
}
$info = & $java -jar $jar verify --verbose --print-certs $apk
if ($LASTEXITCODE -or ($info -join ' ') -notmatch '19e5e98ac3fc52e8ada5871f17ffb24e7809c277e7851238e95d4bea8aea2fa4') {
    throw 'APK signature or certificate mismatch'
}
$info
& "$BuildTools\zipalign.exe" -c 4 $apk
if ($LASTEXITCODE) { throw 'APK alignment failed' }
$assets = Get-ChildItem -LiteralPath $out -File | Sort-Object Name
if ($assets.Count -ne 4) { throw 'Expected exactly four release files' }
$lines = foreach ($item in $assets) {
    if ($item.Length -lt 1MB) { throw "Unexpected package size for $item" }
    $hash = (Get-FileHash -LiteralPath $item.FullName -Algorithm SHA256).Hash.ToLowerInvariant()
    "$hash  $($item.Name)"
}
[IO.File]::WriteAllText("$out\SHA256SUMS.txt", ($lines -join [char]10) + [char]10)
$lines
Write-Output "Ready to publish $sha from $out"
