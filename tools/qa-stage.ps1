<#
.SYNOPSIS
    Stages a release candidate for the isolated QA account (run from the development account) and prints a BASELINE of hashes that must travel
    to QA by a DIFFERENT channel than the shared folder.

.DESCRIPTION
    Not a test harness. It copies files, hardens the destination and records hashes.
      - verifies the ZIP against its .sha256 before copying, and every copied file against its source afterwards
      - refuses a ZIP with a forbidden entry (master.key, *.pdb, test binaries, diagnostic logs, *.bin)
      - refuses to overwrite an existing <Version> folder
      - refuses an exchange path that is, or sits under, a reparse point (junction / symlink); re-checks the copied tree
      - copies tools\qa-verify.ps1, tools\qa-env-check.ps1, tools\qa-ui.ps1 and tools\qa-ui-probe.ps1 into in\tools\ so QA can run the checked versions
      - copies the hand-off document (-Handoff) and the files it needs (-Attach) into in\, so they are listed in the BASELINE like every other file;
        refuses to stage when the hand-off declares an input (a line "INPUT: <file name>") that is not among the staged files
      - sets in\ to read-only for the QA account (owner, Administrators and SYSTEM keep full control; inheritance removed) and
        out\ to modify for the QA account, then shows the resulting ACL
      - writes the BASELINE (sha256  relative-name, one line per file in in\) to -BaselineOut, which must be OUTSIDE the exchange root
    The HASHES.txt written inside in\ is for convenience only and is NOT trusted: the shared folder is not a trusted channel for its own
    hashes. Send the BASELINE text to the QA session in a separate channel (chat / hand-off message). QA verifies with tools\qa-verify.ps1.
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$Version,
    [Parameter(Mandatory)][string]$ZipPath,
    [string]$SourceArchive,
    [string]$Handoff,
    [string[]]$Attach = @(),
    [string]$QaAccount = 'onall-dev',
    [string]$ExchangeRoot = 'C:\Users\Public\PRIVON-QA',
    [string]$BaselineOut
)
$ErrorActionPreference = 'Stop'
function Fail([string]$m){ Write-Host "FAILED: $m" -ForegroundColor Red; exit 1 }
function ReparseOnPath([string]$p) {
    $cur = [IO.Path]::GetFullPath($p)
    while ($cur) {
        if (Test-Path -LiteralPath $cur) { if ((Get-Item -LiteralPath $cur -Force).Attributes -band [IO.FileAttributes]::ReparsePoint) { return $cur } }
        $parent = Split-Path -Parent $cur
        if ($parent -eq $cur) { break }
        $cur = $parent
    }
    return $null
}

if ($Version -notmatch '^[0-9A-Za-z][0-9A-Za-z._+-]*$') { Fail "Unsafe version label: $Version" }
if (-not (Test-Path -LiteralPath $ZipPath)) { Fail "ZIP not found: $ZipPath" }
$shaFile = "$ZipPath.sha256"
if (-not (Test-Path -LiteralPath $shaFile)) { Fail "Checksum file not found next to the ZIP: $shaFile" }
if ($SourceArchive -and -not (Test-Path -LiteralPath $SourceArchive)) { Fail "Source archive not found: $SourceArchive" }
$rootFull = [IO.Path]::GetFullPath($ExchangeRoot).TrimEnd('\')
# powershell -File passes "a,b" as one string; accept both forms
$Attach = @($Attach | ForEach-Object { $_ -split ',' } | ForEach-Object { $_.Trim() } | Where-Object { $_ })
foreach ($a in $Attach) { if (-not (Test-Path -LiteralPath $a -PathType Leaf)) { Fail "Attachment not found: $a" } }
if ($Handoff -and -not (Test-Path -LiteralPath $Handoff -PathType Leaf)) { Fail "Hand-off document not found: $Handoff" }
$extra = @($(if ($Handoff) { $Handoff })) + $Attach
# Attachments reach a shared folder: documents only (no key, store, log, binary or archive), never a link, never something taken from the exchange root itself.
foreach ($x in $extra) {
    $item = Get-Item -LiteralPath $x -Force
    if (@('.md', '.txt', '.csv', '.json') -notcontains $item.Extension.ToLowerInvariant() -or $item.Name -match '^privon-diagnostic-') { Fail "Only .md .txt .csv .json documents can be attached: $($item.Name)" }
    if ($item.Attributes -band [IO.FileAttributes]::ReparsePoint) { Fail "An attachment must not be a link: $($item.Name)" }
    if ($item.FullName.StartsWith($rootFull + '\', [StringComparison]::OrdinalIgnoreCase)) { Fail "An attachment must not come from the exchange root: $($item.Name)" }
}
$stagedNames = @(@($ZipPath, $shaFile) + @($(if ($SourceArchive) { $SourceArchive })) + $extra | ForEach-Object { Split-Path -Leaf $_ })
$dup = @($stagedNames + 'HASHES.txt' + 'tools' | Group-Object | Where-Object { $_.Count -gt 1 } | ForEach-Object Name)
if ($dup.Count -gt 0) { Fail ("Two staged files have the same name (or use HASHES.txt): " + ($dup -join ', ')) }
if ($Handoff) {
    # Any line that looks like a declaration must be a plain one: "INPUT: <file name>" (optionally as a - or * list item, the name optionally in backticks).
    $declared = @(Get-Content -LiteralPath $Handoff -Encoding UTF8 | Where-Object { $_ -cmatch '(?<![A-Za-z])INPUT[*_`]*\s*[:\uFF1A]' -or $_ -match '^[\s>#|*_`-]*(?:\d+[.)][\s*_`]*)?input[*_`]*\s*[:\uFF1A]' } | ForEach-Object {
            if ($_ -cmatch '^\s*(?:[-*]\s+)?INPUT:\s*`?([^`\s\\/|*<>]+)`?\s*$') { $Matches[1] } else { Fail "The hand-off has an INPUT line that is not 'INPUT: <file name>': $_" }
        })
    $missing = @($declared | Where-Object { $stagedNames -notcontains $_ })
    if ($missing.Count -gt 0) { Fail ("The hand-off declares inputs that would not be staged: " + ($missing -join ', ') + ". Pass them with -Attach.") }
    Write-Host "Hand-off inputs declared: $($declared.Count), all staged."
    foreach ($a in $Attach) { if ($declared -notcontains (Split-Path -Leaf $a)) { Write-Host "note: attached but not declared as INPUT: $(Split-Path -Leaf $a)" -ForegroundColor Yellow } }
}
if (-not $BaselineOut) { $BaselineOut = Join-Path (Get-Location) "qa-baseline-$Version.txt" }
$baseFull = [IO.Path]::GetFullPath($BaselineOut)
if ($baseFull.StartsWith($rootFull + '\', [StringComparison]::OrdinalIgnoreCase)) { Fail "-BaselineOut must be outside the exchange root (it travels by a separate channel): $BaselineOut" }
if (Test-Path -LiteralPath $BaselineOut) { Fail "Baseline file already exists, not overwriting: $BaselineOut" }

try { $qaSid = ([Security.Principal.NTAccount]"$env:COMPUTERNAME\$QaAccount").Translate([Security.Principal.SecurityIdentifier]).Value } catch { Fail "QA account not found on this computer: $QaAccount" }
$ownerSid = [Security.Principal.WindowsIdentity]::GetCurrent().User.Value
$hit = ReparseOnPath $rootFull
if ($hit) { Fail "The exchange root or one of its parents is a reparse point (junction/symlink): $hit" }

$expected = ((Get-Content -LiteralPath $shaFile -Raw).Trim() -split '\s+')[0].ToLowerInvariant()
$actual = (Get-FileHash -LiteralPath $ZipPath -Algorithm SHA256).Hash.ToLowerInvariant()
if ($expected -ne $actual) { Fail "ZIP does not match its .sha256 (expected $expected, actual $actual)" }

Add-Type -AssemblyName System.IO.Compression.FileSystem
$zip = [IO.Compression.ZipFile]::OpenRead((Resolve-Path -LiteralPath $ZipPath))
try {
    $bad = @($zip.Entries | Where-Object { $_.Name -match '^master\.key$|\.pdb$|Tests?\b.*\.(dll|exe)$|^privon-diagnostic-.*\.log$|\.bin$' })
    if ($bad.Count -gt 0) { Fail ("ZIP contains forbidden entries: " + (($bad | ForEach-Object FullName) -join ', ')) }
    $entries = @($zip.Entries | ForEach-Object { "{0} ({1:N0} B)" -f $_.FullName, $_.Length })
} finally { $zip.Dispose() }

$dest = Join-Path $rootFull $Version
if (Test-Path -LiteralPath $dest) { Fail "Exchange folder already exists, not overwriting: $dest" }
$in = Join-Path $dest 'in'; $out = Join-Path $dest 'out'; $tools = Join-Path $in 'tools'
New-Item -ItemType Directory -Path $in, $out, $tools | Out-Null

$scriptDir = Split-Path -Parent $MyInvocation.MyCommand.Path
foreach ($t in 'qa-verify.ps1', 'qa-env-check.ps1', 'qa-ui.ps1', 'qa-ui-probe.ps1') {
    $src = Join-Path $scriptDir $t
    if (-not (Test-Path -LiteralPath $src)) { Fail "Helper script missing next to qa-stage.ps1: $t" }
    Copy-Item -LiteralPath $src -Destination (Join-Path $tools $t)
}
$files = @($ZipPath, $shaFile) + @($(if ($SourceArchive) { $SourceArchive })) + $extra
foreach ($f in $files) { Copy-Item -LiteralPath $f -Destination (Join-Path $in (Split-Path -Leaf $f)) }

$baseline = @()
foreach ($c in Get-ChildItem -LiteralPath $in -Recurse -File -Force) {
    $rel = $c.FullName.Substring($in.Length + 1)
    $srcFile = if ($rel -like 'tools\*') { Join-Path $scriptDir (Split-Path -Leaf $rel) } else { @($files | Where-Object { (Split-Path -Leaf $_) -eq $rel })[0] }
    $a = (Get-FileHash -LiteralPath $srcFile -Algorithm SHA256).Hash.ToLowerInvariant()
    $b = (Get-FileHash -LiteralPath $c.FullName -Algorithm SHA256).Hash.ToLowerInvariant()
    if ($a -ne $b) { Fail "Copy of $rel does not match its source" }
    $baseline += "{0}  {1}" -f $b, $rel
}
$bad2 = @(Get-ChildItem -LiteralPath $dest -Recurse -Force | Where-Object { $_.Attributes -band [IO.FileAttributes]::ReparsePoint })
if ($bad2.Count -gt 0) { Fail ("Reparse point inside the staged tree: " + (($bad2 | ForEach-Object FullName) -join ', ')) }

$hashesLines = @("PRIVON QA exchange -- $Version -- staged $(Get-Date -Format 'yyyy-MM-ddTHH:mm:sszzz')", 'NOT TRUSTED: verify against the BASELINE that was sent by a separate channel.', 'format: sha256  name', '') + $baseline + @('', 'ZIP entries:') + $entries
[IO.File]::WriteAllText((Join-Path $in 'HASHES.txt'), (($hashesLines -join "`r`n") + "`r`n"), [Text.UTF8Encoding]::new($false))

# ACL: in\ read-only for QA; out\ modify for QA. No inherited entries.
& icacls $in  /inheritance:r /grant:r "*S-1-5-18:(OI)(CI)F" "*S-1-5-32-544:(OI)(CI)F" "*${ownerSid}:(OI)(CI)F" "*${qaSid}:(OI)(CI)RX" | Out-Null
& icacls $out /inheritance:r /grant:r "*S-1-5-18:(OI)(CI)F" "*S-1-5-32-544:(OI)(CI)F" "*${ownerSid}:(OI)(CI)F" "*${qaSid}:(OI)(CI)M" | Out-Null
if ($LASTEXITCODE -ne 0) { Fail 'icacls failed to set the exchange ACLs' }
$aclIn = (& icacls $in) -join "`r`n"
$aclOut = (& icacls $out) -join "`r`n"

$bl = @("PRIVON QA BASELINE -- $Version -- $(Get-Date -Format 'yyyy-MM-ddTHH:mm:sszzz')", 'Send this text to the QA session by a channel OTHER than the shared folder. QA verifies in\ against it with tools\qa-verify.ps1.', 'format: sha256  relative-name', '') + $baseline
[IO.File]::WriteAllText($baseFull, (($bl -join "`r`n") + "`r`n"), [Text.UTF8Encoding]::new($false))

Write-Host "Staged $Version at $dest" -ForegroundColor Green
Write-Host "in\  ACL:`r`n$aclIn"
Write-Host "out\ ACL:`r`n$aclOut"
Write-Host ""
Write-Host "BASELINE written to: $baseFull   (send it to QA by a separate channel; do NOT put it in the shared folder)" -ForegroundColor Yellow
$bl | ForEach-Object { Write-Host $_ }
