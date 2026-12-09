<#
.SYNOPSIS
    Stages a release candidate for the isolated QA account: copies the ZIP, its .sha256 and (optionally) a source archive into a
    versioned exchange folder and writes HASHES.txt next to them. Run from the development account.

.DESCRIPTION
    Not a test harness. It only copies files and records hashes, so that QA never starts with a missing or unverified input.
      - refuses to overwrite an existing <Version> folder (earlier candidates stay as they are)
      - verifies the ZIP against its .sha256 file BEFORE copying and every copied file against the source AFTER copying
      - refuses a ZIP that contains a forbidden entry (master.key, *.pdb, test binaries, diagnostic logs, *.bin)
      - writes HASHES.txt (name, bytes, SHA-256) -- the QA session verifies against this file
    Exchange layout:  <ExchangeRoot>\<Version>\in\   (candidate files, written here)
                      <ExchangeRoot>\<Version>\out\  (QA results go here, created empty)
    Put only synthetic data and reports in the exchange folder.
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$Version,
    [Parameter(Mandatory)][string]$ZipPath,
    [string]$SourceArchive,
    [string]$ExchangeRoot = 'C:\Users\Public\PRIVON-QA'
)
$ErrorActionPreference = 'Stop'
function Fail([string]$m){ Write-Host "FAILED: $m" -ForegroundColor Red; exit 1 }

if ($Version -notmatch '^[0-9A-Za-z][0-9A-Za-z._+-]*$') { Fail "Unsafe version label: $Version" }
if (-not (Test-Path -LiteralPath $ZipPath)) { Fail "ZIP not found: $ZipPath" }
$shaFile = "$ZipPath.sha256"
if (-not (Test-Path -LiteralPath $shaFile)) { Fail "Checksum file not found next to the ZIP: $shaFile" }
if ($SourceArchive -and -not (Test-Path -LiteralPath $SourceArchive)) { Fail "Source archive not found: $SourceArchive" }

$expected = ((Get-Content -LiteralPath $shaFile -Raw).Trim() -split '\s+')[0].ToLowerInvariant()
$actual = (Get-FileHash -LiteralPath $ZipPath -Algorithm SHA256).Hash.ToLowerInvariant()
if ($expected -ne $actual) { Fail "ZIP does not match its .sha256 (expected $expected, actual $actual)" }

Add-Type -AssemblyName System.IO.Compression.FileSystem
$zip = [IO.Compression.ZipFile]::OpenRead((Resolve-Path -LiteralPath $ZipPath))
try {
    $bad = @($zip.Entries | Where-Object { $_.Name -match '^master\.key$|\.pdb$|Tests?\b.*\.(dll|exe)$|^privon-diagnostic-.*\.log$|\.bin$|^settings\.bin$' })
    if ($bad.Count -gt 0) { Fail ("ZIP contains forbidden entries: " + (($bad | ForEach-Object FullName) -join ', ')) }
    $entries = @($zip.Entries | ForEach-Object { "{0} ({1:N0} B)" -f $_.FullName, $_.Length })
} finally { $zip.Dispose() }

$dest = Join-Path $ExchangeRoot $Version
if (Test-Path -LiteralPath $dest) { Fail "Exchange folder already exists, not overwriting: $dest" }
$in = Join-Path $dest 'in'; $out = Join-Path $dest 'out'
New-Item -ItemType Directory -Path $in, $out | Out-Null

$files = @($ZipPath, $shaFile) + @($(if ($SourceArchive) { $SourceArchive }))
$lines = @("PRIVON QA exchange -- $Version -- staged $(Get-Date -Format 'yyyy-MM-ddTHH:mm:sszzz')", "format: bytes  sha256  name", '')
foreach ($f in $files) {
    $name = Split-Path -Leaf $f
    Copy-Item -LiteralPath $f -Destination (Join-Path $in $name)
    $a = (Get-FileHash -LiteralPath $f -Algorithm SHA256).Hash.ToLowerInvariant()
    $b = (Get-FileHash -LiteralPath (Join-Path $in $name) -Algorithm SHA256).Hash.ToLowerInvariant()
    if ($a -ne $b) { Fail "Copy of $name does not match its source" }
    $lines += ("{0}  {1}  {2}" -f (Get-Item -LiteralPath (Join-Path $in $name)).Length, $b, $name)
}
$lines += ''; $lines += 'ZIP entries:'; $lines += $entries
[IO.File]::WriteAllText((Join-Path $in 'HASHES.txt'), (($lines -join "`r`n") + "`r`n"), [Text.UTF8Encoding]::new($false))

Write-Host "Staged $Version at $dest" -ForegroundColor Green
Write-Host "QA reads from: $in    QA writes results to: $out"
