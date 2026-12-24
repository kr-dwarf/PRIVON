# Makes a QA-only copy of the unpublished extension that Chrome gives the SAME ID as the store item, so the installed PRIVON accepts it
# (docs/app-connections.md §5). Nothing is published or packaged. QA account, throwaway Chrome profile, synthetic data only.
#
#   powershell -ExecutionPolicy Bypass -File tools\qa-extension-copy.ps1 -KeyFile <public key from the Developer Dashboard> -Out <new folder> [-LocalTestPage]
#
# The public key is on the store item's Package tab ("View public key"). It is not a secret. The script refuses a key that does not give the
# store item's ID, so a wrong key cannot produce a copy that looks right.
# -LocalTestPage also lets the paste check run on http://localhost (this copy only), so it can be tried without touching an AI site.
param(
    [Parameter(Mandatory = $true)][string]$KeyFile,
    [Parameter(Mandatory = $true)][string]$Out,
    [switch]$LocalTestPage
)

$ErrorActionPreference = 'Stop'
$storeId = 'aieobgphcpmkfnhadocdhenigmackboo'
$source = Join-Path (Split-Path -Parent $PSScriptRoot) 'extension'
if (Test-Path -LiteralPath $Out) { throw "The output folder already exists: $Out" }

$key = ((Get-Content -LiteralPath $KeyFile) | Where-Object { $_ -notmatch '-----' }) -join ''
$key = $key -replace '\s', ''
$hash = [Security.Cryptography.SHA256]::Create().ComputeHash([Convert]::FromBase64String($key))
$id = -join ($hash[0..15] | ForEach-Object { [char](97 + ($_ -shr 4)); [char](97 + ($_ -band 15)) })
if ($id -ne $storeId) { throw "This key gives the ID $id, not the store item's $storeId." }

New-Item -ItemType Directory -Path $Out | Out-Null
foreach ($part in 'manifest.json', 'src', 'paste', 'options', 'icons') {
    Copy-Item -LiteralPath (Join-Path $source $part) -Destination $Out -Recurse
}

$utf8 = New-Object Text.UTF8Encoding($false)
$manifestPath = Join-Path $Out 'manifest.json'
$manifest = [IO.File]::ReadAllText($manifestPath)
$withKey = $manifest.Replace('"manifest_version": 3,', "`"manifest_version`": 3,`n  `"key`": `"$key`",")
if ($withKey -eq $manifest) { throw 'The manifest line for the key was not found.' }
$manifest = $withKey
if ($LocalTestPage) {
    $withLocal = $manifest.Replace('"https://chat.deepseek.com/*"', "`"https://chat.deepseek.com/*`",`n    `"http://localhost/*`"")
    if ($withLocal -eq $manifest) { throw 'The manifest host line was not found.' }
    $manifest = $withLocal
    $registration = Join-Path $Out 'src\pasteRegistration.js'
    $code = [IO.File]::ReadAllText($registration)
    $changed = $code.Replace('matches: SUPPORTED_ORIGINS.map((origin) => `${origin}/*`),', 'matches: [...SUPPORTED_ORIGINS.map((origin) => `${origin}/*`), "http://localhost/*"],')
    if ($changed -eq $code) { throw 'The paste registration line was not found; the test page would not be covered.' }
    [IO.File]::WriteAllText($registration, $changed, $utf8)
    [IO.File]::WriteAllText((Join-Path $Out 'paste-test.html'), @'
<!doctype html><meta charset="utf-8"><title>PRIVON paste test</title>
<p>textarea</p><textarea rows="6" cols="80"></textarea>
<p>contenteditable</p><div contenteditable="true" style="border:1px solid #888;min-height:6em;width:40em"></div>
'@, $utf8)
}
[IO.File]::WriteAllText($manifestPath, $manifest, $utf8)

Write-Output "QA extension copy: $Out (ID $id). Load it with chrome://extensions > Developer mode > Load unpacked, in a new test profile."
if ($LocalTestPage) { Write-Output "Serve paste-test.html on http://localhost from that folder; it is not reachable as a file:// page." }
