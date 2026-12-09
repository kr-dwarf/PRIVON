<#
.SYNOPSIS
    QA-side check of a staged candidate against a BASELINE that arrived by a separate channel, plus a check of the shared folder itself
    (reparse points, who can write to it).

.DESCRIPTION
    Not a test harness. Read-only. BEFORE running this script, hash the script itself and compare it with the baseline line for
    tools\qa-verify.ps1:   (Get-FileHash <in>\tools\qa-verify.ps1 -Algorithm SHA256).Hash
    Save the baseline text you were sent as a file in your OWN profile (not in the shared folder) and pass it with -Baseline.
    Exit code 0 only if every check passes.
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$InDir,
    [Parameter(Mandatory)][string]$Baseline
)
$ErrorActionPreference = 'Stop'
$fail = 0
function Bad([string]$m){ Write-Host "FAIL: $m" -ForegroundColor Red; $script:fail++ }
function Ok([string]$m){ Write-Host "ok:   $m" -ForegroundColor Green }

$inFull = [IO.Path]::GetFullPath($InDir).TrimEnd('\')
$blFull = [IO.Path]::GetFullPath($Baseline)
if ($blFull.StartsWith($inFull + '\', [StringComparison]::OrdinalIgnoreCase)) { Bad 'the baseline must not be read from the shared folder (it must come from a separate channel)'; exit 1 }
if (-not (Test-Path -LiteralPath $InDir -PathType Container)) { Bad "in\ not found: $InDir"; exit 1 }
if (-not (Test-Path -LiteralPath $Baseline)) { Bad "baseline file not found: $Baseline"; exit 1 }

# 1. reparse points on the path and inside the tree
$cur = $inFull; $chain = @()
while ($cur) { $chain += $cur; $p = Split-Path -Parent $cur; if ($p -eq $cur) { break }; $cur = $p }
$rp = @($chain | Where-Object { Test-Path -LiteralPath $_ } | Where-Object { (Get-Item -LiteralPath $_ -Force).Attributes -band [IO.FileAttributes]::ReparsePoint })
if ($rp.Count) { Bad ("reparse point on the path: " + ($rp -join ', ')) } else { Ok 'no reparse point on the path to in\' }
$inside = @(Get-ChildItem -LiteralPath $InDir -Recurse -Force | Where-Object { $_.Attributes -band [IO.FileAttributes]::ReparsePoint })
if ($inside.Count) { Bad ("reparse point inside in\: " + (($inside | ForEach-Object FullName) -join ', ')) } else { Ok 'no reparse point inside in\' }

# 2. every baseline file present with the same hash; nothing extra
$expected = @{}
foreach ($line in Get-Content -LiteralPath $Baseline) {
    if ($line -match '^([0-9a-fA-F]{64})\s+(.+)$') { $expected[$Matches[2].Trim()] = $Matches[1].ToLowerInvariant() }
}
if ($expected.Count -eq 0) { Bad 'the baseline lists no files' }
foreach ($k in $expected.Keys) {
    $f = Join-Path $InDir $k
    if (-not (Test-Path -LiteralPath $f -PathType Leaf)) { Bad "missing: $k"; continue }
    $h = (Get-FileHash -LiteralPath $f -Algorithm SHA256).Hash.ToLowerInvariant()
    if ($h -ne $expected[$k]) { Bad "hash differs: $k" } else { Ok "hash matches: $k" }
}
foreach ($c in Get-ChildItem -LiteralPath $InDir -Recurse -File -Force) {
    $rel = $c.FullName.Substring($inFull.Length + 1)
    if ($rel -eq 'HASHES.txt') { continue }
    if (-not $expected.ContainsKey($rel)) { Bad "file not in the baseline: $rel" }
}

# 3. who can write to in\ ? (QA, Users, Everyone, Authenticated Users must not)
$acl = Get-Acl -LiteralPath $InDir
$me = [Security.Principal.WindowsIdentity]::GetCurrent().User
$writers = @()
foreach ($ace in $acl.Access) {
    if ($ace.AccessControlType -ne 'Allow') { continue }
    $rights = [int]$ace.FileSystemRights
    $canWrite = ($rights -band 0x2) -or ($rights -band 0x4) -or ($rights -band 0x100) -or ($rights -band 0x10000) -or ($rights -band 0x40000) -or ($rights -band 0x80000)  # WriteData, AppendData, WriteAttributes, Delete, ChangePermissions, TakeOwnership
    if (-not $canWrite) { continue }
    $sid = try { $ace.IdentityReference.Translate([Security.Principal.SecurityIdentifier]).Value } catch { $ace.IdentityReference.Value }
    if ($sid -in 'S-1-5-18', 'S-1-5-32-544', 'S-1-3-0') { continue }
    $writers += "$($ace.IdentityReference) ($($ace.FileSystemRights))"
}
$mine = $writers | Where-Object { $_ -like "$env:COMPUTERNAME\$env:USERNAME*" }
$others = @($writers | Where-Object { $_ -notlike "$env:COMPUTERNAME\$env:USERNAME*" })
if ($mine) { Bad "the QA account itself can modify in\ (it must be read-only): $($mine -join '; ')" }
if ($others.Count -gt 0) { Write-Host "note: other principals with write access to in\ (expected: the staging owner only): $($others -join '; ')" -ForegroundColor Yellow }
if (-not $mine) { Ok 'the QA account has no write access to in\' }

if ($fail -eq 0) { Write-Host "`r`nVERIFIED: in\ matches the baseline." -ForegroundColor Green; exit 0 } else { Write-Host "`r`nNOT VERIFIED: $fail problem(s). Do not use these files." -ForegroundColor Red; exit 1 }
