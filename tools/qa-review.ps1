<#
.SYNOPSIS
    Development-account review of a returned QA result: evidence hashes, test totals, coverage of the expected values and, when asked,
    the difference between the QA candidate ZIP and the release ZIP.

.DESCRIPTION
    Not a test harness. It runs no test and no product code; it only reads files and prints what they say. It never changes the result
    folder. With -PreserveTo it copies the result folder there, and refuses when that folder already exists.

      -ResultDir     the returned out\ folder (RESULT-*.md and evidence\)
      -Expected      expected values, one per line:  EXP|<config>|<ON|OFF>|<copied text>|<expected text or (unchanged)>
      -CandidateZip  the ZIP QA ran, and -ReleaseZip the ZIP that will be published: entry-by-entry comparison
      -PreserveTo    a folder that does not exist yet

    Case lines are read from evidence\cases-*.txt in this one-line form (see docs/qa-environment.md, "Report"):
      <id> | cfg=<config> | mail=<ON|OFF> | fg=<window> | in: <copied text> | out: <clipboard after> | ...
    A line break inside a text is written as \n. A line whose fg is not followed by both in: and out: is not an observation.

    Exit code 1: an evidence hash differs or is missing, a test failed, or an observed case differs from its expected value.
    A case that was not observed is reported as NOT_RUN and does not change the exit code.
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$ResultDir,
    [string]$Expected,
    [string]$CandidateZip,
    [string]$ReleaseZip,
    [string]$PreserveTo
)
$ErrorActionPreference = 'Stop'
$script:fail = 0
function Problem([string]$m) { Write-Host "FAIL: $m" -ForegroundColor Red; $script:fail++ }
function Section([string]$t) { Write-Host "`r`n== $t" }
function Fail([string]$m) { Write-Host "FAILED: $m" -ForegroundColor Red; exit 1 }

if (-not (Test-Path -LiteralPath $ResultDir -PathType Container)) { Fail "Result folder not found: $ResultDir" }
$root = (Resolve-Path -LiteralPath $ResultDir).Path.TrimEnd('\')
$evidence = Join-Path $root 'evidence'

Section 'Evidence hashes'
$manifest = Join-Path $evidence 'MANIFEST-SHA256.txt'
if (-not (Test-Path -LiteralPath $manifest)) { Problem 'evidence\MANIFEST-SHA256.txt is missing' }
else {
    $listed = @{}
    foreach ($line in Get-Content -LiteralPath $manifest -Encoding UTF8) {
        if ($line -notmatch '^\s*([0-9A-Fa-f]{64})\s+\*?(.+?)\s*$') { continue }
        $hash = $Matches[1]; $rel = $Matches[2] -replace '/', '\'
        $path = @((Join-Path $evidence $rel), (Join-Path $root $rel)) | Where-Object { Test-Path -LiteralPath $_ -PathType Leaf } | Select-Object -First 1
        if (-not $path) { Problem "listed in the manifest but missing: $rel"; continue }
        $listed[(Resolve-Path -LiteralPath $path).Path] = $true
        if ((Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash -ne $hash) { Problem "hash differs: $rel" }
    }
    $unlisted = @(Get-ChildItem -LiteralPath $evidence -Recurse -File | Where-Object { -not $listed.ContainsKey($_.FullName) -and $_.Name -ne 'MANIFEST-SHA256.txt' })
    Write-Host "listed files: $($listed.Count)   not listed: $($unlisted.Count)"
    foreach ($u in $unlisted) { Write-Host "  not in the manifest: $($u.FullName.Substring($root.Length + 1))" }
}

Section 'Test result files (trx)'
$trx = @(Get-ChildItem -LiteralPath $root -Recurse -Filter *.trx -File)
if ($trx.Count -eq 0) { Write-Host 'none (no automated run in this result)' }
else {
    $total = 0; $passed = 0; $failed = 0; $notRun = 0
    foreach ($file in $trx) {
        [xml]$x = Get-Content -LiteralPath $file.FullName -Encoding UTF8
        $c = $x.TestRun.ResultSummary.Counters
        $total += [int]$c.total; $passed += [int]$c.passed; $failed += [int]$c.failed; $notRun += [int]$c.total - [int]$c.executed
    }
    Write-Host "files=$($trx.Count) total=$total passed=$passed failed=$failed notExecuted=$notRun"
    if ($failed -gt 0) { Problem "$failed test(s) failed" }
}

if ($Expected) {
    Section 'Expected values'
    if (-not (Test-Path -LiteralPath $Expected -PathType Leaf)) { Fail "Expected file not found: $Expected" }
    $observed = @{}
    foreach ($file in @(Get-ChildItem -LiteralPath $evidence -Filter 'cases-*.txt' -File)) {
        foreach ($line in Get-Content -LiteralPath $file.FullName -Encoding UTF8) {
            if ($line -cnotmatch '^\S+ \| cfg=([^|]+?) \| mail=(ON|OFF) \| fg=[^|]+ \| in: (.*?) \| out: (.*?)(?: \| |$)') { continue }
            $key = "$($Matches[1])|$($Matches[2])|$($Matches[3])"
            if (-not $observed.ContainsKey($key)) { $observed[$key] = New-Object System.Collections.Generic.List[string] }
            $observed[$key].Add($Matches[4])
        }
    }
    $cells = 0; $match = 0; $missing = New-Object System.Collections.Generic.List[string]; $used = @{}
    foreach ($line in Get-Content -LiteralPath $Expected -Encoding UTF8) {
        if (-not $line.StartsWith('EXP|')) { continue }
        $f = $line.Split('|')
        if ($f.Count -ne 5) { Problem "expected line does not have five fields: $line"; continue }
        $cells++
        $key = "$($f[1].Trim())|$($f[2].Trim())|$($f[3])"
        $want = if ($f[4] -ceq '(unchanged)') { $f[3] } else { $f[4] }
        if (-not $observed.ContainsKey($key)) { $missing.Add($key); continue }
        $used[$key] = $true
        $wrong = @($observed[$key] | Where-Object { $_ -cne $want })
        if ($wrong.Count -gt 0) { Problem "DIFF $key   expected=$want   observed=$($wrong -join ' / ')" } else { $match++ }
    }
    if ($cells -eq 0) { Problem 'the expected file has no EXP| lines' }
    $extraKeys = @($observed.Keys | Where-Object { -not $used.ContainsKey($_) })
    Write-Host "expected=$cells observed=$($cells - $missing.Count) match=$match NOT_RUN=$($missing.Count)   observed without an expected value=$($extraKeys.Count)"
    foreach ($m in $missing) { Write-Host "  NOT_RUN $m" }
}

if ($CandidateZip -or $ReleaseZip) {
    Section 'QA candidate ZIP against release ZIP'
    if (-not ($CandidateZip -and $ReleaseZip)) { Fail 'Give both -CandidateZip and -ReleaseZip.' }
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    function Get-ZipHashes([string]$Path) {
        $hashes = @{}
        $zip = [IO.Compression.ZipFile]::OpenRead((Resolve-Path -LiteralPath $Path).Path)
        $sha = [Security.Cryptography.SHA256]::Create()
        try { foreach ($e in $zip.Entries) { $s = $e.Open(); try { $hashes[($e.FullName -replace '/', '\')] = [BitConverter]::ToString($sha.ComputeHash($s)) } finally { $s.Dispose() } } }
        finally { $sha.Dispose(); $zip.Dispose() }
        return $hashes
    }
    $a = Get-ZipHashes $CandidateZip; $b = Get-ZipHashes $ReleaseZip
    $added = @($b.Keys | Where-Object { -not $a.ContainsKey($_) }); $removed = @($a.Keys | Where-Object { -not $b.ContainsKey($_) })
    $changed = @($b.Keys | Where-Object { $a.ContainsKey($_) -and $a[$_] -ne $b[$_] })
    Write-Host "candidate=$($a.Count) release=$($b.Count) identical=$($b.Count - $added.Count - $changed.Count)"
    foreach ($n in $changed) { Write-Host "  differs: $n" }
    foreach ($n in $added) { Write-Host "  only in the release ZIP: $n" }
    foreach ($n in $removed) { Write-Host "  only in the candidate ZIP: $n" }
    Write-Host 'Differences are reported, not judged: see docs/github-release-manual.md section 3a.'
}

if ($PreserveTo) {
    Section 'Preserve'
    if (Test-Path -LiteralPath $PreserveTo) { Problem "not copied: $PreserveTo already exists" }
    else { Copy-Item -LiteralPath $root -Destination $PreserveTo -Recurse; Write-Host "copied to $PreserveTo" }
}

Write-Host ''
if ($script:fail -eq 0) { Write-Host 'REVIEW: no mismatch found in what was checked.' -ForegroundColor Green; exit 0 }
Write-Host "REVIEW: $($script:fail) problem(s)." -ForegroundColor Red
exit 1
