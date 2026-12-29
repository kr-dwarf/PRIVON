# Tests of tools\qa-ui.ps1 against a simulated window system: nothing here sends a key, moves the mouse or reads a real window.
#   powershell -ExecutionPolicy Bypass -File tools\qa-ui.tests.ps1
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'qa-ui.ps1')

$script:failures = 0
function Test-Case([string]$Name, [scriptblock]$Body) {
    Reset-World
    try { & $Body; Write-Host "ok    $Name" } catch { $script:failures++; Write-Host "FAIL  $Name -- $_" }
}
function Assert-That($Condition, [string]$Message) { if (-not $Condition) { throw $Message } }
function Assert-Refused([scriptblock]$Body) {
    try { & $Body } catch { if ("$_" -like 'INVALID ATTEMPT*') { return }; throw }
    throw 'it was not refused'
}

function New-FakeWindow([long]$Handle, [int]$ProcessId, [string]$ProcessName, [string]$Title, [string]$ClassName = 'Window', [string]$Start = 't1') {
    [pscustomobject]@{ Handle = $Handle; ProcessId = $ProcessId; ProcessName = $ProcessName; ProcessStart = $Start; Title = $Title; ClassName = $ClassName }
}

# The window system: the QA agent's terminal, the script's own parents, a Notepad file of the QA run and the shell.
function Reset-World {
    $script:windows = @{}
    foreach ($w in @(
            (New-FakeWindow 10 100 'WindowsTerminal' 'Claude Code' 'CASCADIA_HOSTING_WINDOW_CLASS'),
            (New-FakeWindow 11 111 'agenthost' 'agent' 'Host'),
            (New-FakeWindow 20 200 'Notepad' 'R1.txt - Notepad' 'Notepad'),
            (New-FakeWindow 30 300 'explorer' 'Taskbar' 'Shell_TrayWnd'))) { $script:windows[[long]$w.Handle] = $w }
    $script:front = 20
    $script:pointOwner = 20
    $script:sent = New-Object Collections.ArrayList
    $script:clicks = New-Object Collections.ArrayList
    $script:clock = [DateTime]'2026-01-01T00:00:00Z'
    $script:slept = 0
    $script:QaBackend = @{
        Foreground   = { $script:windows[[long]$script:front] }
        Describe     = { param($handle) $script:windows[[long]$handle] }
        RootAt       = { param($x, $y) $script:windows[[long]$script:pointOwner] }
        Send         = { param($events) [void]$script:sent.Add(@($events)) }
        Click        = { param($x, $y, $double) [void]$script:clicks.Add("$x,$y") }
        Ancestors    = { @(111, 100) }
        Now          = { $script:clock }
        Sleep        = { param($ms) $script:clock = $script:clock.AddMilliseconds($ms); $script:slept += $ms }
        FreeMemoryMB = { 1234 }
    }
}
function Pad { New-QaTarget -Window $script:windows[[long]20] -TitlePattern 'R1\.txt' }
function New-RunFolder { $d = Join-Path ([IO.Path]::GetTempPath()) ('qa-ui-test-' + [Guid]::NewGuid().ToString('N')); [void](New-Item -ItemType Directory -Path $d); $d }

Test-Case 'no key is sent while the agent terminal is in front (the recorded interruption: Esc)' {
    $pad = Pad
    $script:front = 10
    Assert-Refused { Send-QaKeys -Target $pad -Keys 'esc' }
    Assert-That ($script:sent.Count -eq 0) "something was sent: $($script:sent.Count) batch(es)"
}
Test-Case 'a terminal can never be a target' {
    Assert-Refused { New-QaTarget -Window $script:windows[[long]10] }
}
Test-Case 'a window of a process that started this script is never a target, whatever its name' {
    Assert-Refused { New-QaTarget -Window $script:windows[[long]11] }
}
Test-Case 'a chord goes in one batch: downs, then ups in reverse' {
    Send-QaKeys -Target (Pad) -Keys 'ctrl+c'
    Assert-That ($script:sent.Count -eq 1) "batches: $($script:sent.Count)"
    $seen = ($script:sent[0] | ForEach-Object { "$($_.Code):$(if ($_.Up) { 'up' } else { 'down' })" }) -join ' '
    Assert-That ($seen -eq '17:down 67:down 67:up 17:up') $seen
}
Test-Case 'another process under the same window handle is refused' {
    $pad = Pad
    $script:windows[[long]20] = New-FakeWindow 20 200 'Notepad' 'R1.txt - Notepad' 'Notepad' 't2'
    Assert-Refused { Send-QaKeys -Target $pad -Keys 'enter' }
    Assert-That ($script:sent.Count -eq 0) 'sent'
}
Test-Case 'a closed window is refused' {
    $pad = Pad
    $script:windows.Remove([long]20)
    Assert-Refused { Send-QaKeys -Target $pad -Keys 'enter' }
    Assert-That ($script:sent.Count -eq 0) 'sent'
}
Test-Case 'a window that now shows another file is refused' {
    $pad = Pad
    $script:windows[[long]20].Title = 'notes.txt - Notepad'
    Assert-Refused { Send-QaText -Target $pad -Text 'x' }
    Assert-That ($script:sent.Count -eq 0) 'sent'
}
Test-Case 'shell keys need the Windows key and a safe front: there is no untargeted Esc' {
    Assert-Refused { Send-QaShellKeys -Keys 'esc' }
    $script:front = 10
    Assert-Refused { Send-QaShellKeys -Keys 'win+b' }
    Assert-That ($script:sent.Count -eq 0) 'sent'
    $script:front = 30
    Send-QaShellKeys -Keys 'win+b'
    Assert-That ($script:sent.Count -eq 1) 'not sent with the taskbar in front'
}
Test-Case 'a click whose point belongs to another window is refused' {
    $pad = Pad
    $script:pointOwner = 10
    Assert-Refused { Invoke-QaClick -Target $pad -X 5 -Y 5 }
    Assert-That ($script:clicks.Count -eq 0) 'clicked'
    $script:pointOwner = 20
    Invoke-QaClick -Target $pad -X 5 -Y 6
    Assert-That (($script:clicks -join ';') -eq '5,6') ($script:clicks -join ';')
}
Test-Case 'a finished step is not run again' {
    $dir = New-RunFolder
    $script:ran = 0
    $run = Open-QaRun -Directory $dir
    Invoke-QaStep -Run $run -Id 'S1' -Body { param($evidence) $script:ran++ }
    $again = Open-QaRun -Directory $dir
    Invoke-QaStep -Run $again -Id 'S1' -Body { param($evidence) $script:ran++ }
    Assert-That ($script:ran -eq 1) "ran $($script:ran) times"
}
Test-Case 'an interrupted step runs again as a new attempt and keeps what the first one left' {
    $dir = New-RunFolder
    $run = Open-QaRun -Directory $dir
    Start-QaStepRecord -Run $run -Id 'S2' | ForEach-Object { Set-Content -LiteralPath (Join-Path $_ 'partial.txt') -Value 'first' }   # the session died here
    $resumed = Open-QaRun -Directory $dir
    Assert-That ((Get-QaStepState -Run $resumed -Id 'S2').status -eq 'interrupted') (Get-QaStepState -Run $resumed -Id 'S2').status
    Invoke-QaStep -Run $resumed -Id 'S2' -Body { param($evidence) Set-Content -LiteralPath (Join-Path $evidence 'result.txt') -Value 'second' }
    Assert-That (Test-Path (Join-Path $dir 'steps\S2\attempt-1\partial.txt')) 'the first attempt is gone'
    Assert-That (Test-Path (Join-Path $dir 'steps\S2\attempt-2\result.txt')) 'no second attempt'
}
Test-Case 'a failed or refused step is kept and is not rerun unless asked' {
    $dir = New-RunFolder
    $run = Open-QaRun -Directory $dir
    try { Invoke-QaStep -Run $run -Id 'S3' -Body { throw 'INVALID ATTEMPT: front is another window' } } catch {}
    Assert-That ((Get-QaStepState -Run $run -Id 'S3').status -eq 'invalid') (Get-QaStepState -Run $run -Id 'S3').status
    $script:ran = 0
    Invoke-QaStep -Run $run -Id 'S3' -Body { $script:ran++ }
    Assert-That ($script:ran -eq 0) 'rerun without being asked'
    Invoke-QaStep -Run $run -Id 'S3' -Body { $script:ran++ } -Retry
    Assert-That ($script:ran -eq 1) 'not rerun when asked'
}
Test-Case 'a resumed long wait waits only what is left' {
    $dir = New-RunFolder
    $run = Open-QaRun -Directory $dir
    Start-QaWaitRecord -Run $run -Name 'L1-off'
    $script:clock = $script:clock.AddSeconds(500)   # the session stopped during the wait
    $done = Wait-QaElapsed -Run (Open-QaRun -Directory $dir) -Name 'L1-off' -Seconds 720
    Assert-That $done 'not done'
    Assert-That ($script:slept -eq 220000) "slept $($script:slept) ms"
}

Test-Case 'a wait longer than one call returns in slices and finishes at the same moment' {
    $dir = New-RunFolder
    $run = Open-QaRun -Directory $dir
    $first = Wait-QaElapsed -Run $run -Name 'L2-off' -Seconds 720 -SliceSeconds 480
    Assert-That ($first -eq $false -and $script:slept -eq 480000) "first: $first, slept $($script:slept)"
    $second = Wait-QaElapsed -Run (Open-QaRun -Directory $dir) -Name 'L2-off' -Seconds 720 -SliceSeconds 480
    Assert-That ($second -eq $true -and $script:slept -eq 720000) "second: $second, slept $($script:slept)"
}

if ($script:failures -gt 0) { Write-Host "$($script:failures) failed"; exit 1 }
Write-Host 'all passed'
