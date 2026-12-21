<#
.SYNOPSIS
    Development-account review of a returned QA result: evidence hashes, test totals, coverage of the expected values and, when asked,
    the difference between the QA candidate ZIP and the release ZIP.

.DESCRIPTION
    Not a test harness. It runs no test and no product code; it only reads files and prints what they say. It never changes the result
    folder. It fails closed: what it cannot read is a problem, and what was not observed is not reported as a success.

      -ResultDir     the returned out\ folder (RESULT-*.md and evidence\)
      -Expected      expected values, one per line:  EXP|<config>|<ON or OFF>|<copied text>|<expected text or (unchanged)>
                     Blank lines and lines starting with # are comments.
      -CandidateZip  the ZIP QA ran, and -ReleaseZip the ZIP that will be published: entry-by-entry comparison (reported, not judged)
      -PreserveTo    a folder that does not exist yet and is not inside -ResultDir

    A line without the cfg=, mail= and fg= fields (the form used up to 0.4.7) does not pass the case-line check.
    Files must be UTF-8 (or carry a byte order mark). Case lines are read from evidence\cases-*.txt (see docs/qa-environment.md, "Report").
    Every line that contains | must be one of:
      <id> | cfg=<config> | mail=<ON or OFF> | fg=<window> | in: <copied text> | out: <clipboard after> | <MATCH or DIFF or OBS> | <n> ms
      <id> | cfg=<config> | mail=<ON or OFF> | fg=<window> | INVALID ATTEMPT | <reason>      (in: and out: fields before INVALID ATTEMPT are allowed; such a line is never an observation)
    (an "| expected: <text>" field may precede the status, and "| <n> ms" may be left out). A line break inside a text is written as \n.
    Lines without | and lines starting with # are comments. The status written by QA is not trusted: the result is recomputed.

    Exit code 0: everything checked is consistent and every expected value was observed.
    Exit code 1: a problem (hash, manifest, unreadable line, failed or aborted test run, a case that differs from its expected value).
    Exit code 2: no problem found, but INCOMPLETE: an expected value was not observed, a case has no expected value, or there are
    case lines and no -Expected file.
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
$script:incomplete = 0
function Problem([string]$m) { Write-Host "FAIL: $m" -ForegroundColor Red; $script:fail++ }
function Section([string]$t) { Write-Host "`r`n== $t" }
function Stop-Review([string]$m) { Write-Host "FAILED: $m" -ForegroundColor Red; exit 1 }
# Text of a file as lines; nothing (and a problem) when it is not UTF-8 and carries no byte order mark.
function Read-Text([string]$Path) {
    try { return [IO.File]::ReadAllLines($Path, (New-Object Text.UTF8Encoding($false, $true))) }
    catch { Problem "not readable as UTF-8: $(Split-Path -Leaf $Path)" }
}

if (-not (Test-Path -LiteralPath $ResultDir -PathType Container)) { Stop-Review "Result folder not found: $ResultDir" }
$root = (Resolve-Path -LiteralPath $ResultDir).Path.TrimEnd('\')
$evidence = Join-Path $root 'evidence'

Section 'Evidence hashes'
$verified = @{}
$manifest = Join-Path $evidence 'MANIFEST-SHA256.txt'
if (-not (Test-Path -LiteralPath $manifest)) { Problem 'evidence\MANIFEST-SHA256.txt is missing' }
else {
    foreach ($line in @(Read-Text $manifest)) {
        if ($null -eq $line -or $line.Trim() -eq '' -or $line.TrimStart().StartsWith('#')) { continue }
        if ($line -notmatch '^\s*([0-9A-Fa-f]{64})\s+\*?(.+?)\s*$') { Problem "manifest line is not '<sha256>  <path>': $line"; continue }
        $hash = $Matches[1]; $rel = $Matches[2] -replace '/', '\'
        if ([IO.Path]::IsPathRooted($rel) -or ($rel.Split('\') -contains '..')) { Problem "manifest path leaves the result folder: $rel"; continue }
        $path = @((Join-Path $evidence $rel), (Join-Path $root $rel)) | Where-Object { Test-Path -LiteralPath $_ -PathType Leaf } | Select-Object -First 1
        if (-not $path) { Problem "listed in the manifest but missing: $rel"; continue }
        if ((Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash -ne $hash) { Problem "hash differs: $rel"; continue }
        $verified[(Get-Item -LiteralPath $path -Force).FullName] = $true
    }
    if ($verified.Count -eq 0) { Problem 'the manifest verifies no file' }
    $unlisted = @(Get-ChildItem -LiteralPath $evidence -Recurse -File -Force | Where-Object { -not $verified.ContainsKey($_.FullName) -and $_.Name -ne 'MANIFEST-SHA256.txt' })
    Write-Host "verified files: $($verified.Count)   not verified: $($unlisted.Count)"
    foreach ($u in $unlisted) { Problem "evidence file not verified by the manifest: $($u.FullName.Substring($root.Length + 1))" }
}

Section 'Test result files (trx)'
$trx = @(Get-ChildItem -LiteralPath $root -Recurse -Filter *.trx -File -Force)
if ($trx.Count -eq 0) { Write-Host 'none (no automated run in this result)' }
else {
    $total = 0; $passed = 0; $failed = 0; $notRun = 0
    foreach ($file in $trx) {
        if (-not $verified.ContainsKey($file.FullName)) { Problem "test result file not verified by the manifest: $($file.Name)" }
        try { [xml]$x = Get-Content -LiteralPath $file.FullName -Raw -Encoding UTF8 } catch { Problem "not a readable trx: $($file.Name)"; continue }
        $summary = $x.TestRun.ResultSummary; $c = $summary.Counters
        if ($null -eq $c) { Problem "no result counters in $($file.Name)"; continue }
        if ([int]$c.total -eq 0) { Problem "no test ran in $($file.Name)" }
        if ($summary.outcome -ne 'Completed') { Problem "test run outcome is '$($summary.outcome)' in $($file.Name)" }
        foreach ($bad in 'error', 'timeout', 'aborted') { if ([int]$c.$bad -gt 0) { Problem "$($c.$bad) $bad in $($file.Name)" } }
        $skipped = [int]$c.total - [int]$c.executed
        if ($skipped -gt 0) { Write-Host "  not executed in $($file.Name): $skipped" }
        $total += [int]$c.total; $passed += [int]$c.passed; $failed += [int]$c.failed; $notRun += $skipped
    }
    Write-Host "files=$($trx.Count) total=$total passed=$passed failed=$failed notExecuted=$notRun"
    if ($failed -gt 0) { Problem "$failed test(s) failed" }
}

Section 'Case lines'
$casePattern = '^\s*[^|]+? \| cfg=([^|]+?) \| mail=((?i:ON|OFF)) \| fg=[^|]+? \| in: (.*?) \| out: (.*?)(?: \| expected: [^|]*)? \| (MATCH|DIFF|OBS)(?: \| \d+(?: ms)?)?\s*$'
$invalidPattern = '^\s*[^|]+? \| cfg=[^|]+? \| mail=(?i:ON|OFF) \| fg=[^|]+? \| (?:in: .*? \| out: .*? \| )?INVALID ATTEMPT(?: \|.*)?$'
$observed = New-Object 'System.Collections.Generic.Dictionary[string,object]' ([StringComparer]::Ordinal)
$invalid = 0; $caseCount = 0
foreach ($file in @(Get-ChildItem -LiteralPath $evidence -Filter 'cases-*.txt' -File -Force -ErrorAction SilentlyContinue)) {
    if (-not $verified.ContainsKey($file.FullName)) { continue }   # already a problem above
    $number = 0
    $unreadable = New-Object System.Collections.Generic.List[int]
    foreach ($line in @(Read-Text $file.FullName)) {
        $number++
        if ($null -eq $line -or -not $line.Contains('|') -or $line.TrimStart().StartsWith('#')) { continue }
        if ($line -cmatch $invalidPattern) { $invalid++; continue }
        if ($line -cnotmatch $casePattern) { $unreadable.Add($number); continue }
        $caseCount++
        $key = "$($Matches[1].Trim())|$($Matches[2].ToUpperInvariant())|$($Matches[3])"
        $out = $Matches[4]; $status = $Matches[5]
        if ($out.Contains(' | ')) { Problem "$($file.Name):$number has ' | ' inside the output text" }
        if ($status -ceq 'DIFF') { Problem "$($file.Name):$number is marked DIFF by QA" }
        if (-not $observed.ContainsKey($key)) { $observed[$key] = New-Object System.Collections.Generic.List[string] }
        $observed[$key].Add($out)
    }
    if ($unreadable.Count -gt 0) {
        $first = ($unreadable | Select-Object -First 5) -join ', '
        Problem "$($file.Name): $($unreadable.Count) line(s) are not case lines in the required form (line $first$(if ($unreadable.Count -gt 5) { ', ...' }))"
    }
}
Write-Host "case lines=$caseCount   invalid attempts (not observations)=$invalid"
if (-not $Expected -and $caseCount -gt 0) {
    Write-Host 'No -Expected file: the case lines were not compared with anything.'
    $script:incomplete += $caseCount
}

if ($Expected) {
    Section 'Expected values'
    if (-not (Test-Path -LiteralPath $Expected -PathType Leaf)) { Stop-Review "Expected file not found: $Expected" }
    $wanted = New-Object 'System.Collections.Generic.Dictionary[string,string]' ([StringComparer]::Ordinal)
    foreach ($line in @(Read-Text (Resolve-Path -LiteralPath $Expected).Path)) {
        if ($null -eq $line -or $line.Trim() -eq '' -or $line.TrimStart().StartsWith('#')) { continue }
        $f = $line.TrimStart().Split('|')
        if ($f.Count -ne 5 -or $f[0] -ne 'EXP' -or $f[2].Trim() -notmatch '^(ON|OFF)$') { Problem "expected line is not EXP|config|ON or OFF|text|result: $line"; continue }
        $key = "$($f[1].Trim())|$($f[2].Trim().ToUpperInvariant())|$($f[3])"
        $want = if ($f[4] -ceq '(unchanged)') { $f[3] } else { $f[4] }
        if ($wanted.ContainsKey($key) -and $wanted[$key] -cne $want) { Problem "two different expected values for $key" }
        $wanted[$key] = $want
    }
    if ($wanted.Count -eq 0) { Problem 'the expected file has no EXP| lines' }
    $match = 0; $missing = New-Object System.Collections.Generic.List[string]
    foreach ($key in $wanted.Keys) {
        if (-not $observed.ContainsKey($key)) { $missing.Add($key); continue }
        $wrong = @($observed[$key] | Where-Object { $_ -cne $wanted[$key] })
        if ($wrong.Count -gt 0) { Problem "DIFF $key   expected=$($wanted[$key])   observed=$($wrong -join ' / ')" } else { $match++ }
    }
    $extra = @($observed.Keys | Where-Object { -not $wanted.ContainsKey($_) })
    Write-Host "expected=$($wanted.Count) observed=$($wanted.Count - $missing.Count) match=$match NOT_RUN=$($missing.Count)   observed without an expected value=$($extra.Count)"
    foreach ($m in $missing) { Write-Host "  NOT_RUN $m" }
    foreach ($e in $extra) { Write-Host "  no expected value: $e" }
    $script:incomplete += $missing.Count + $extra.Count
}

$zipDifferences = $null
if ($CandidateZip -or $ReleaseZip) {
    Section 'QA candidate ZIP against release ZIP'
    if (-not ($CandidateZip -and $ReleaseZip)) { Stop-Review 'Give both -CandidateZip and -ReleaseZip.' }
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    function Get-ZipHashes([string]$Path) {
        $hashes = New-Object 'System.Collections.Generic.Dictionary[string,string]' ([StringComparer]::Ordinal)
        $zip = [IO.Compression.ZipFile]::OpenRead((Resolve-Path -LiteralPath $Path).Path)
        $sha = [Security.Cryptography.SHA256]::Create()
        try {
            foreach ($e in $zip.Entries) {
                $name = $e.FullName -replace '/', '\'
                if ($hashes.ContainsKey($name)) { Problem "the ZIP holds the entry twice: $name" }
                $s = $e.Open(); try { $hashes[$name] = [BitConverter]::ToString($sha.ComputeHash($s)) } finally { $s.Dispose() }
            }
        } finally { $sha.Dispose(); $zip.Dispose() }
        return $hashes
    }
    $a = Get-ZipHashes $CandidateZip; $b = Get-ZipHashes $ReleaseZip
    $added = @($b.Keys | Where-Object { -not $a.ContainsKey($_) }); $removed = @($a.Keys | Where-Object { -not $b.ContainsKey($_) })
    $changed = @($b.Keys | Where-Object { $a.ContainsKey($_) -and $a[$_] -ne $b[$_] })
    Write-Host "candidate=$($a.Count) release=$($b.Count) identical=$($b.Count - $added.Count - $changed.Count)"
    foreach ($n in $changed) { Write-Host "  differs: $n" }
    foreach ($n in $added) { Write-Host "  only in the release ZIP: $n" }
    foreach ($n in $removed) { Write-Host "  only in the candidate ZIP: $n" }
    $zipDifferences = $changed.Count + $added.Count + $removed.Count
    Write-Host 'Differences are reported, not judged: see docs/github-release-manual.md section 3a.'
}

if ($PreserveTo) {
    Section 'Preserve'
    $target = [IO.Path]::GetFullPath($ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($PreserveTo)).TrimEnd('\')
    if (($target + '\').StartsWith($root + '\', [StringComparison]::OrdinalIgnoreCase)) { Problem "not copied: the target is inside the result folder: $target" }
    elseif (Test-Path -LiteralPath $target) { Problem "not copied: $target already exists" }
    else {
        Copy-Item -LiteralPath $root -Destination $target -Recurse -Force
        $copyBad = @(Get-ChildItem -LiteralPath $root -Recurse -File -Force | Where-Object {
                $c = Join-Path $target $_.FullName.Substring($root.Length + 1)
                -not (Test-Path -LiteralPath $c) -or (Get-FileHash -LiteralPath $c).Hash -ne (Get-FileHash -LiteralPath $_.FullName).Hash })
        if ($copyBad.Count -gt 0) { Problem "$($copyBad.Count) file(s) did not copy correctly to $target" } else { Write-Host "copied and compared: $target" }
    }
}

Write-Host ''
if ($null -ne $zipDifferences) { Write-Host "ZIP differences: $zipDifferences (not judged)" }
if ($script:fail -gt 0) { Write-Host "REVIEW: $($script:fail) problem(s)." -ForegroundColor Red; exit 1 }
if ($script:incomplete -gt 0) { Write-Host "REVIEW: INCOMPLETE -- no problem found, but $($script:incomplete) item(s) were not observed or had no expected value." -ForegroundColor Yellow; exit 2 }
Write-Host 'REVIEW: no mismatch found in what was checked.' -ForegroundColor Green
exit 0
