#requires -Version 5.1
<#
Checks on the QA account that the input guard (tools\qa-ui.ps1) holds against a real terminal window. It opens a console window of its
own, which stands in for the QA agent's terminal, and writes what that window received.

  powershell -ExecutionPolicy Bypass -File in\tools\qa-ui-probe.ps1 -Out out\evidence\ui-probe.txt

  1. the old way (send to whatever is in front) -- sent only while the probe's own window is in front: the Esc arrives there, which is how
     it reached the agent's terminal and interrupted it;
  2. the guard -- the same window can be neither a target nor a receiver: nothing arrives.

Nothing is sent unless the probe window is the one in front. If it never comes to the front the result is NOT_RUN.
#>
[CmdletBinding()]
param([Parameter(Mandatory)][string]$Out, [string]$Child)

$ErrorActionPreference = 'Stop'
if (-not $Child) {
    $full = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Out)
    $mark = 'qa-probe-' + [Guid]::NewGuid().ToString('N')
    if (Test-Path -LiteralPath $full) { Remove-Item -LiteralPath $full -Force }          # an old PASS must not be read as this run's
    $p = Start-Process powershell.exe -ArgumentList "-NoProfile -ExecutionPolicy Bypass -File `"$($MyInvocation.MyCommand.Path)`" -Out `"$full`" -Child $mark" -PassThru
    if (-not $p.WaitForExit(60000)) { Stop-Process -Id $p.Id -Force; Set-Content -LiteralPath $full -Value 'NOT_RUN: the probe did not finish in 60 s' -Encoding UTF8 }
    Get-Content -LiteralPath $full -Encoding UTF8
    return
}

. (Join-Path $PSScriptRoot 'qa-ui.ps1')
$lines = New-Object Collections.ArrayList
function Note([string]$text) { [void]$lines.Add(('{0:HH:mm:ss.fff} {1}' -f (Get-Date), $text)); Set-Content -LiteralPath $Out -Value $lines -Encoding UTF8 }
function Receive([int]$ms) {
    $until = (Get-Date).AddMilliseconds($ms)
    while ((Get-Date) -lt $until) { if ([Console]::KeyAvailable) { return [Console]::ReadKey($true).Key.ToString() }; Start-Sleep -Milliseconds 50 }
    return $null
}

$Host.UI.RawUI.WindowTitle = $Child
$front = $null
for ($i = 0; $i -lt 50; $i++) {
    Start-Sleep -Milliseconds 200
    $front = & $script:QaBackend.Foreground
    if ($front -and $front.Title -match $Child) { break }
}
if (-not $front -or $front.Title -notmatch $Child) { Note "NOT_RUN: the probe window did not come to the front (front is '$($front.ProcessName)')"; return }
Note "probe window in front: process=$($front.ProcessName) class=$($front.ClassName)"
while (Receive 300) { }

# 1. the old way, only while this very window (handle and its own title) is in front
$now = & $script:QaBackend.Foreground
if ($now.Handle -ne $front.Handle -or $now.Title -notmatch $Child) { Note 'NOT_RUN: the probe window left the front'; return }
& $script:QaBackend.Send @(ConvertTo-QaChord 'esc') $front.Handle
$got = Receive 2000
Note "old way (send to the front window): the terminal received '$got' (Escape = reproduced)"

# 2. the guard
$refused = 0
$identity = [pscustomobject]@{ Handle = $front.Handle; ProcessId = $front.ProcessId; ProcessStart = $front.ProcessStart; ClassName = $front.ClassName; ProcessName = $front.ProcessName; TitlePattern = '' }
foreach ($attempt in @(
        { New-QaTarget -Window $front -TitlePattern $Child },
        { Send-QaKeys -Target $identity -Keys 'esc' },
        { Send-QaShellKeys -Keys 'win+b' })) {
    try { [void](& $attempt) } catch { if ("$_" -like 'INVALID ATTEMPT*') { $refused++; Note "refused: $_" } else { Note "error: $_" } }
}
$got = Receive 1500
Note "guard: $refused of 3 refused; the terminal received '$got' (empty = nothing arrived)"
Note $(if ($refused -eq 3 -and -not $got) { 'GUARD: PASS' } else { 'GUARD: FAIL' })
