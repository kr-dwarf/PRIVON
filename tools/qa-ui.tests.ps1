# Tests of tools\qa-ui.ps1 against a simulated window system: nothing here sends a key, moves the mouse or reads a real window.
#   powershell -ExecutionPolicy Bypass -File tools\qa-ui.tests.ps1
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'qa-ui.ps1')

$script:failures = 0
function Test-Case([string]$Name, [scriptblock]$Body) {
    Reset-World
    try { & $Body; Write-Host "ok    $Name" } catch { $script:failures++; Write-Host "FAIL  $Name -- $_" }
    finally { foreach ($r in $script:opened) { try { Close-QaRun $r } catch {} } }
}
function Assert-That($Condition, [string]$Message) { if (-not $Condition) { throw $Message } }
function Assert-Refused([scriptblock]$Body) {
    try { & $Body } catch { if ("$_" -like 'INVALID ATTEMPT*') { return }; throw }
    throw 'it was not refused'
}

function New-FakeWindow([long]$Handle, [int]$ProcessId, [string]$ProcessName, [string]$Title, [string]$ClassName = 'Window', [string]$Start = 't1', [bool]$Visible = $true, [bool]$Popup = $false) {
    [pscustomobject]@{ Handle = $Handle; ProcessId = $ProcessId; ProcessName = $ProcessName; ProcessStart = $Start; Title = $Title; ClassName = $ClassName; Visible = $Visible; Popup = $Popup }
}

# The window system. Each protected window is protected by ONE rule only, so that no rule can hide another's absence:
#   12 by its process name, 13 by its title, 14 by its window class, 11 by being one of the script's own parents, 15 by an unknown identity.
function Reset-World {
    $script:windows = @{}
    foreach ($w in @(
            (New-FakeWindow 11 111 'agenthost' 'agent' 'Host'),
            (New-FakeWindow 12 120 'WindowsTerminal' 'shell' 'Frame'),
            (New-FakeWindow 13 130 'node' 'Claude Code' 'Frame'),
            (New-FakeWindow 14 140 'python' 'script' 'ConsoleWindowClass'),
            (New-FakeWindow 15 150 '' 'unknown' 'Frame' ''),
            (New-FakeWindow 20 200 'editor' 'R1.txt - Editor' 'Editor'),
            (New-FakeWindow 21 210 'Notepad' '*shopping.txt - Notepad' 'Notepad'),
            (New-FakeWindow 30 300 'explorer' '' 'Shell_TrayWnd'),
            (New-FakeWindow 31 300 'explorer' 'Downloads' 'CabinetWClass'),
            # a tray menu as Windows shows it: the invisible owner window is in front, the visible popup is the menu
            (New-FakeWindow 40 400 'PRIVON' '' 'WindowsForms10.Window.0.app' 't1' $false),
            (New-FakeWindow 41 400 'PRIVON' '' 'WindowsForms10.Window.20808.app' 't1' $true $true),
            (New-FakeWindow 42 400 'PRIVON' '' 'SysShadow' 't1' $true $true),
            (New-FakeWindow 43 400 'PRIVON' 'PRIVON Settings' 'HwndWrapper'))) { $script:windows[[long]$w.Handle] = $w }
    $script:QaNoteNames = @{}
    $script:front = 20
    $script:pointOwner = 20
    $script:sent = New-Object Collections.ArrayList
    $script:sentTo = New-Object Collections.ArrayList
    $script:clicks = New-Object Collections.ArrayList
    $script:clock = [DateTime]::SpecifyKind([DateTime]'2026-01-01T00:00:00', 'Utc')
    $script:slept = 0
    $script:opened = New-Object Collections.ArrayList
    $script:QaBackend = @{
        Foreground   = { $script:windows[[long]$script:front] }
        Describe     = { param($handle) $script:windows[[long]$handle] }
        RootAt       = { param($x, $y) $script:windows[[long]$script:pointOwner] }
        Windows      = { @($script:windows.Values) }
        Send         = { param($events, $handle) [void]$script:sent.Add(@($events)); [void]$script:sentTo.Add($handle) }
        Click        = { param($x, $y, $double, $handle) [void]$script:clicks.Add("$x,$y@$handle") }
        Ancestors    = { @(111) }
        Now          = { $script:clock }
        Sleep        = { param($ms) $script:clock = $script:clock.AddMilliseconds($ms); $script:slept += $ms }
        FreeMemoryMB = { 1234 }
    }
}
function Pad { New-QaTarget -Window $script:windows[[long]20] -TitlePattern 'R1\.txt' }
function Identity([long]$h) { $w = $script:windows[$h]; [pscustomobject]@{ Handle = $w.Handle; ProcessId = $w.ProcessId; ProcessStart = $w.ProcessStart; ClassName = $w.ClassName; ProcessName = $w.ProcessName; TitlePattern = '' } }
function New-RunFolder { $d = Join-Path ([IO.Path]::GetTempPath()) ('qa-ui-test-' + [Guid]::NewGuid().ToString('N')); [void](New-Item -ItemType Directory -Path $d); $d }
function Open-Run([string]$Directory) { $r = Open-QaRun -Directory $Directory; [void]$script:opened.Add($r); $r }

# ---- input ------------------------------------------------------------------------------------------------------------------------
Test-Case 'no key is sent while another window is in front (the recorded interruption: Esc to the terminal)' {
    $pad = Pad
    $script:front = 12
    Assert-Refused { Send-QaKeys -Target $pad -Keys 'esc' }
    Assert-That ($script:sent.Count -eq 0) "something was sent: $($script:sent.Count) batch(es)"
}
foreach ($case in @(@{ h = 12; why = 'process name' }, @{ h = 13; why = 'title' }, @{ h = 14; why = 'window class' }, @{ h = 11; why = 'being the script''s own parent' }, @{ h = 15; why = 'unknown identity' })) {
    Test-Case "a window protected by $($case.why) is never a target and never receives" {
        Assert-Refused { New-QaTarget -Window $script:windows[[long]$case.h] -ClassName $script:windows[[long]$case.h].ClassName }
        $script:front = $case.h
        Assert-Refused { Send-QaKeys -Target (Identity $case.h) -Keys 'esc' }
        Assert-Refused { Send-QaShellKeys -Keys 'win+b' }
        Assert-That ($script:sent.Count -eq 0) 'sent'
    }
}
# Without a try around it, "throw" under SilentlyContinue is skipped over: this needs a process of its own, with no try anywhere.
# Each input function runs in its own process, and whatever reaches the simulated Windows is written to a file.
Test-Case 'a refusal sends nothing even when the script has turned errors off' {
    $folder = New-RunFolder
    $child = Join-Path $folder 'child.ps1'
    Set-Content -LiteralPath $child -Encoding UTF8 -Value @'
param($Tool, $Call, $Log)
. $Tool
$w = [pscustomobject]@{ Handle = 12; ProcessId = 120; ProcessName = 'WindowsTerminal'; ProcessStart = 't1'; Title = 'shell'; ClassName = 'Frame' }
$pad = [pscustomobject]@{ Handle = 20; ProcessId = 200; ProcessStart = 't1'; ClassName = 'Notepad'; ProcessName = 'Notepad'; TitlePattern = '' }
$script:QaBackend = @{ Foreground = { $w }; Describe = { param($h) $null }; RootAt = { param($x, $y) $w }; Windows = { @($w) }
    Send = { param($events, $handle) Add-Content -LiteralPath $Log -Value 'sent' }; Click = { param($x, $y, $double, $handle) Add-Content -LiteralPath $Log -Value 'clicked' }; Ancestors = { @() } }
Add-Content -LiteralPath $Log -Value "ran $Call"
$ErrorActionPreference = 'SilentlyContinue'
switch ($Call) {
    'keys'  { Send-QaKeys -Target $pad -Keys 'esc' }
    'text'  { Send-QaText -Target $pad -Text 'x' }
    'shell' { Send-QaShellKeys -Keys 'win+b' }
    'click' { Invoke-QaClick -Target $pad -X 1 -Y 1 }
}
'@
    $log = Join-Path $folder 'log.txt'
    $ErrorActionPreference = 'Continue'
    foreach ($call in 'keys', 'text', 'shell', 'click') { [void](& powershell.exe -NoProfile -ExecutionPolicy Bypass -File $child -Tool (Join-Path $PSScriptRoot 'qa-ui.ps1') -Call $call -Log $log 2>&1) }
    $ErrorActionPreference = 'Stop'
    $seen = (Get-Content -LiteralPath $log) -join ','
    Assert-That ($seen -eq 'ran keys,ran text,ran shell,ran click') $seen
}
Test-Case 'a target needs something to expect of it' {
    Assert-Refused { New-QaTarget -Window $script:windows[[long]20] }
    Assert-Refused { New-QaTarget -Window $script:windows[[long]20] -ProcessName 'chrome' }
}
Test-Case 'a window is found only when exactly one matches' {
    Assert-That ((Find-QaWindow -ProcessName 'editor' -TitlePattern 'R1\.txt').Handle -eq 20) 'not found'
    Assert-Refused { Find-QaWindow -ProcessName 'explorer' }
    Assert-Refused { Find-QaWindow -ProcessName 'chrome' }
}
Test-Case 'a chord goes in one batch, downs then ups, to the handle that was checked' {
    Send-QaKeys -Target (Pad) -Keys 'ctrl+c'
    Assert-That ($script:sent.Count -eq 1) "batches: $($script:sent.Count)"
    $seen = ($script:sent[0] | ForEach-Object { "$($_.Code):$(if ($_.Up) { 'up' } else { 'down' })" }) -join ' '
    Assert-That ($seen -eq '17:down 67:down 67:up 17:up') $seen
    Assert-That ($script:sentTo[0] -eq 20) "expected handle: $($script:sentTo[0])"
}
Test-Case 'punctuation is not guessed into another key, and keys that move the focus are refused' {
    $pad = Pad
    foreach ($k in 'ctrl+-', 'ctrl+.', '[', 'alt+tab', 'alt+esc', 'ctrl+esc', 'ctrl+shift+esc', 'win+1', 'win+d') { Assert-Refused { Send-QaKeys -Target $pad -Keys $k } }
    Assert-That ($script:sent.Count -eq 0) "sent $($script:sent.Count)"
}
Test-Case 'only Win+B and Win+D can be sent without a target' {
    $script:front = 30
    foreach ($k in 'esc', 'win+1', 'win+r', 'win') { Assert-Refused { Send-QaShellKeys -Keys $k } }
    Assert-That ($script:sent.Count -eq 0) 'sent'
    Send-QaShellKeys -Keys 'win+b'
    Send-QaShellKeys -Keys 'win+d'
    Assert-That ($script:sent.Count -eq 2) "sent $($script:sent.Count)"
}
Test-Case 'another process under the same window handle, a closed window and a changed title are refused' {
    $pad = Pad
    $script:windows[[long]20] = New-FakeWindow 20 200 'editor' 'R1.txt - Editor' 'Editor' 't2'
    Assert-Refused { Send-QaKeys -Target $pad -Keys 'enter' }
    $script:windows[[long]20] = New-FakeWindow 20 200 'editor' 'notes.txt - Editor' 'Editor'
    Assert-Refused { Send-QaKeys -Target $pad -Keys 'enter' }
    $script:windows.Remove([long]20)
    Assert-Refused { Send-QaKeys -Target $pad -Keys 'enter' }
    Assert-That ($script:sent.Count -eq 0) 'sent'
}
Test-Case 'a click is made only on the target window itself, not on another window of the same process' {
    $folder = New-QaTarget -Window $script:windows[[long]31] -TitlePattern 'Downloads'
    $script:pointOwner = 30
    Assert-Refused { Invoke-QaClick -Target $folder -X 5 -Y 5 }
    Assert-That ($script:clicks.Count -eq 0) 'clicked the taskbar'
    $script:pointOwner = 31
    Invoke-QaClick -Target $folder -X 5 -Y 6
    Assert-That (($script:clicks -join ';') -eq '5,6@31') ($script:clicks -join ';')
}

# The real backend refuses from inside a .NET method, and PowerShell wraps that in its own exception (a scriptblock "throw" is not wrapped).
Add-Type -TypeDefinition 'public static class QaTestRefusal { public static void Now() { throw new System.Exception("INVALID ATTEMPT: nothing was sent, the front window changed"); } }'
Test-Case 'a refusal made at the last moment is recorded as a tool refusal, not as a failure' {
    $script:QaBackend.Send = { param($events, $handle) [QaTestRefusal]::Now() }
    $script:QaBackend.Click = { param($x, $y, $double, $handle) [QaTestRefusal]::Now() }
    $run = Open-Run (New-RunFolder)
    $pad = Pad
    foreach ($pair in @(@{ id = 'keys'; body = { Send-QaKeys -Target $pad -Keys 'enter' } }, @{ id = 'text'; body = { Send-QaText -Target $pad -Text 'x' } },
            @{ id = 'click'; body = { Invoke-QaClick -Target $pad -X 1 -Y 1 } })) {
        try { [void](Invoke-QaStep -Run $run -Id $pair.id -Body $pair.body) } catch {}
        Assert-That ((Get-QaStepState -Run $run -Id $pair.id).status -eq 'invalid') "$($pair.id): $((Get-QaStepState -Run $run -Id $pair.id).status)"
    }
    $script:front = 30
    try { [void](Invoke-QaStep -Run $run -Id 'shell' -Body { Send-QaShellKeys -Keys 'win+b' }) } catch {}
    Assert-That ((Get-QaStepState -Run $run -Id 'shell').status -eq 'invalid') "shell: $((Get-QaStepState -Run $run -Id 'shell').status)"
}

# ---- steps and waits --------------------------------------------------------------------------------------------------------------
Test-Case 'a finished step is not run again, and says so to the caller' {
    $dir = New-RunFolder
    $script:ran = 0
    $run = Open-Run $dir
    Assert-That ((Invoke-QaStep -Run $run -Id 'S1' -Body { $script:ran++; 'output' }) -eq 'done') 'first'
    Close-QaRun $run
    Assert-That ((Invoke-QaStep -Run (Open-Run $dir) -Id 'S1' -Body { $script:ran++ }) -eq 'done') 'second'
    Assert-That ($script:ran -eq 1) "ran $($script:ran) times"
}
Test-Case 'two drivers cannot hold the same run' {
    $dir = New-RunFolder
    $run = Open-Run $dir
    Assert-Refused { Open-QaRun -Directory $dir }
}
Test-Case 'an interrupted step runs again as a new attempt and keeps what the first one left' {
    $dir = New-RunFolder
    $run = Open-Run $dir
    Set-Content -LiteralPath (Join-Path (Start-QaStepRecord -Run $run -Id 'S2') 'partial.txt') -Value 'first'   # the session dies here
    Close-QaRun $run
    $resumed = Open-Run $dir
    Assert-That ((Get-QaStepState -Run $resumed -Id 'S2').status -eq 'interrupted') (Get-QaStepState -Run $resumed -Id 'S2').status
    [void](Invoke-QaStep -Run $resumed -Id 'S2' -Body { param($evidence) Set-Content -LiteralPath (Join-Path $evidence 'result.txt') -Value 'second' })
    Assert-That (Test-Path (Join-Path $dir 'steps\S2\attempt-1\partial.txt')) 'the first attempt is gone'
    Assert-That (Test-Path (Join-Path $dir 'steps\S2\attempt-2\result.txt')) 'no second attempt'
}
Test-Case 'a lost state file never makes finished evidence be written over' {
    $dir = New-RunFolder
    $run = Open-Run $dir
    [void](Invoke-QaStep -Run $run -Id 'S4' -Body { param($evidence) Set-Content -LiteralPath (Join-Path $evidence 'e.txt') -Value 'first' })
    Close-QaRun $run
    Move-Item (Join-Path $dir 'run-state.json') (Join-Path $dir 'run-state.json.tmp')      # killed while saving
    $again = Open-Run $dir
    Assert-That ((Get-QaStepState -Run $again -Id 'S4').status -eq 'done') 'the leftover state was not recovered'
    Close-QaRun $again
    Remove-Item (Join-Path $dir 'run-state.json*')
    Assert-Refused { Open-QaRun -Directory $dir }                                          # evidence without any state: a person looks first
    Assert-That ((Get-Content (Join-Path $dir 'steps\S4\attempt-1\e.txt')) -eq 'first') 'overwritten'
}
Test-Case 'a failed or refused step is kept, told to the caller, and rerun only when asked' {
    $dir = New-RunFolder
    $run = Open-Run $dir
    try { Invoke-QaStep -Run $run -Id 'S3' -Body { throw 'INVALID ATTEMPT: front is another window' } } catch {}
    $script:ran = 0
    Assert-That ((Invoke-QaStep -Run $run -Id 'S3' -Body { $script:ran++ }) -eq 'invalid') 'the caller was not told'
    Assert-That ($script:ran -eq 0) 'rerun without being asked'
    Assert-That ((Invoke-QaStep -Run $run -Id 'S3' -Body { $script:ran++ } -Retry) -eq 'done') 'not rerun when asked'
}
Test-Case 'an error that would only be printed still ends the step, as a broken script' {
    $run = Open-Run (New-RunFolder)
    $ErrorActionPreference = 'Continue'
    try { [void](Invoke-QaStep -Run $run -Id 'S5' -Body { Get-Item 'Z:\no-such-qa-file' }) } catch {}
    $ErrorActionPreference = 'Stop'
    Assert-That ((Get-QaStepState -Run $run -Id 'S5').status -eq 'error') (Get-QaStepState -Run $run -Id 'S5').status
}
Test-Case 'a resumed long wait waits only what is left, in slices if asked' {
    $dir = New-RunFolder
    $run = Open-Run $dir
    Start-QaWait -Run $run -Name 'L1-off'
    $first = Wait-QaElapsed -Run $run -Name 'L1-off' -Seconds 720 -SliceSeconds 480
    Assert-That ($first -eq $false -and $script:slept -eq 480000) "first: $first, slept $($script:slept)"
    Close-QaRun $run
    $script:clock = $script:clock.AddSeconds(100)
    $second = Wait-QaElapsed -Run (Open-Run $dir) -Name 'L1-off' -Seconds 720 -SliceSeconds 480
    Assert-That ($second -eq $true -and $script:slept -eq 620000) "second: $second, slept $($script:slept)"
}
Test-Case 'setting up the condition again starts its wait again; a wait never started is refused' {
    $run = Open-Run (New-RunFolder)
    Assert-Refused { Wait-QaElapsed -Run $run -Name 'L1-off' -Seconds 720 }
    Start-QaWait -Run $run -Name 'L1-off'
    $script:clock = $script:clock.AddSeconds(800)
    Start-QaWait -Run $run -Name 'L1-off'                      # the second attempt disconnects again
    [void](Wait-QaElapsed -Run $run -Name 'L1-off' -Seconds 720)
    Assert-That ($script:slept -eq 720000) "slept $($script:slept)"
}

# ---- tray menu, F4, Notepad -------------------------------------------------------------------------------------------------------
Test-Case 'a menu gets keys while the invisible owner window of its own process is in front' {
    $menu = New-QaMenuTarget -Window (Find-QaMenu -ProcessName 'PRIVON') -ProcessName 'PRIVON'
    Assert-That ($menu.Handle -eq 41) "found $($menu.Handle)"
    $script:front = 40
    Send-QaKeys -Target $menu -Keys 'up'
    Assert-That ($script:sent.Count -eq 1 -and $script:sentTo[0] -eq 40) "sent $($script:sent.Count) to $($script:sentTo -join ',')"
}
Test-Case 'the menu allowance covers nothing else' {
    $menu = New-QaMenuTarget -Window $script:windows[[long]41] -ProcessName 'PRIVON'
    $plain = New-QaTarget -Window $script:windows[[long]43] -TitlePattern 'Settings'
    $script:front = 40
    Assert-Refused { Send-QaKeys -Target $plain -Keys 'enter' }                        # an ordinary target keeps the strict rule
    Assert-Refused { Send-QaKeys -Target (New-QaTarget -Window $script:windows[[long]41] -ProcessName 'PRIVON') -Keys 'enter' }
    $script:front = 43
    Assert-Refused { Send-QaKeys -Target $menu -Keys 'enter' }                         # a visible window of the same process is in front
    $script:windows[[long]50] = New-FakeWindow 50 500 'other' '' 'Hidden' 't1' $false
    $script:front = 50
    Assert-Refused { Send-QaKeys -Target $menu -Keys 'enter' }                         # an invisible window of another process
    $script:windows[[long]40] = New-FakeWindow 40 400 'PRIVON' '' 'WindowsForms10.Window.0.app' 't2' $false
    $script:front = 40
    Assert-Refused { Send-QaKeys -Target $menu -Keys 'enter' }                         # the same number, another process
    $script:windows[[long]40] = New-FakeWindow 40 400 'PRIVON' '' 'WindowsForms10.Window.0.app' 't1' $false
    $script:windows[[long]41] = New-FakeWindow 41 400 'PRIVON' '' 'WindowsForms10.Window.20808.app' 't1' $false $true
    Assert-Refused { Send-QaKeys -Target $menu -Keys 'enter' }                         # the menu is closed
    Assert-Refused { New-QaMenuTarget -Window $script:windows[[long]43] -ProcessName 'PRIVON' }   # not a popup
    Assert-That ($script:sent.Count -eq 0) "sent $($script:sent.Count)"
}
Test-Case 'F4 and Alt+F4 are sent to an ordinary window' {
    $folder = New-QaTarget -Window $script:windows[[long]31] -TitlePattern 'Downloads'
    $script:front = 31
    Send-QaKeys -Target $folder -Keys 'f4'
    Send-QaKeys -Target $folder -Keys 'alt+f4'
    Assert-That ($script:sent.Count -eq 2) "sent $($script:sent.Count)"
    Assert-That (($script:sent[1] | ForEach-Object { $_.Code }) -join ',' -eq '18,115,115,18') (($script:sent[1] | ForEach-Object { $_.Code }) -join ',')
}
Test-Case 'Alt+F4 never closes the shell, a menu or Notepad with whatever tabs it holds' {
    $script:windows[[long]22] = New-FakeWindow 22 220 'Notepad' 'a.txt - Notepad' 'Notepad'
    $script:front = 22
    $tab = New-QaTarget -Window $script:windows[[long]22] -ProcessName 'Notepad'
    Assert-Refused { Send-QaKeys -Target $tab -Keys 'alt+f4' }
    Assert-Refused { Send-QaKeys -Target $tab -Keys 'ctrl+shift+w' }
    $bar = New-QaTarget -Window $script:windows[[long]30] -ClassName 'Shell_TrayWnd'
    $script:front = 30
    Assert-Refused { Send-QaKeys -Target $bar -Keys 'alt+f4' }
    $menu = New-QaMenuTarget -Window $script:windows[[long]41] -ProcessName 'PRIVON'
    $script:front = 40
    Assert-Refused { Send-QaKeys -Target $menu -Keys 'alt+f4' }
    Assert-That ($script:sent.Count -eq 0) "sent $($script:sent.Count)"
}
function Set-PadTitle([string]$Title) { $script:windows[[long]21] = New-FakeWindow 21 210 'Notepad' $Title 'Notepad' }
function Keys-Sent { ($script:sent | ForEach-Object { ($_ | Where-Object { -not $_.Up } | ForEach-Object { $_.Code }) -join '+' }) -join ' ' }
function New-Note($Run, [string]$Name = 'u5') { if (-not $Run) { $Run = Open-Run (New-RunFolder) }; New-QaNoteFile -Run $Run -Folder $Run.Directory -Name $Name -Text 'a' }
function Note-Target { $script:front = 21; $script:pointOwner = 21; New-QaTarget -Window $script:windows[[long]21] -ProcessName 'Notepad' }
Test-Case 'a Notepad tab that this run did not make gets no key, no text, no click and is not closed' {
    [void](New-Note)
    foreach ($title in '*shopping.txt - Notepad', '*qa-note.txt - Notepad', 'qa-0a1b2c3d-u5.txt - Notepad') {
        Set-PadTitle $title
        $tab = Note-Target
        foreach ($k in 'ctrl+s', 'ctrl+a', 'n', 'enter') { Assert-Refused { Send-QaKeys -Target $tab -Keys $k } }
        Assert-Refused { Send-QaText -Target $tab -Text 'x' }
        Assert-Refused { Invoke-QaClick -Target $tab -X 1 -Y 1 }
        Assert-Refused { Close-QaNoteTab -Target $tab -FileName (($title -replace '^\*', '') -replace ' - .*$', '') }
    }
    Assert-That ($script:sent.Count -eq 0 -and $script:clicks.Count -eq 0) "sent $($script:sent.Count), clicked $($script:clicks.Count)"
}
Test-Case 'a tab this run made gets keys and text, but no menu, no closing chord and no click' {
    $note = New-Note
    Set-PadTitle "$($note.Name) - Notepad"
    $tab = Note-Target
    Send-QaKeys -Target $tab -Keys 'ctrl+c'
    Send-QaText -Target $tab -Text 'x'
    Assert-That ($script:sent.Count -eq 2) "sent $($script:sent.Count)"
    foreach ($k in 'alt', 'alt+f', 'apps', 'f10', 'shift+f10', 'alt+f4', 'ctrl+w', 'ctrl+f4', 'ctrl+shift+w',
        'ctrl+tab', 'ctrl+shift+tab', 'ctrl+1', 'ctrl+2', 'ctrl+n', 'ctrl+t', 'ctrl+o', 'ctrl+shift+s', 'ctrl+shift+n', 'f5', 'n') { Assert-Refused { Send-QaKeys -Target $tab -Keys $k } }
    Assert-Refused { Invoke-QaClick -Target $tab -X 1 -Y 1 }
    Assert-That ($script:sent.Count -eq 2 -and $script:clicks.Count -eq 0) "sent $($script:sent.Count), clicked $($script:clicks.Count)"
    foreach ($k in 'ctrl+a', 'ctrl+x', 'ctrl+v', 'ctrl+z', 'ctrl+s', 'ctrl+home', 'ctrl+end', 'ctrl+shift+end', 'shift+end', 'shift+down', 'home', 'enter', 'esc') { Send-QaKeys -Target $tab -Keys $k }
    Assert-That ($script:sent.Count -eq 15) "sent $($script:sent.Count)"
}
# Notepad as it behaves: a key is delivered at once, the title follows a moment later (here: at the next Sleep).
function Use-SlowNotepad([string]$After) {
    $script:after = $After; $script:pending = $null
    $script:QaBackend.Send = { param($events, $handle) [void]$script:sent.Add(@($events)); $script:pending = $script:after }
    $script:QaBackend.Sleep = { param($ms) $script:clock = $script:clock.AddMilliseconds($ms); if ($script:pending) { Set-PadTitle $script:pending; $script:pending = $null } }
}
Test-Case 'a QA tab is closed once saved, and the call returns only when the title has moved on' {
    $note = New-Note
    Set-PadTitle "$($note.Name) - Notepad"
    $tab = Note-Target
    Use-SlowNotepad '*shopping.txt - Notepad'                      # the neighbouring old tab comes forward
    Close-QaNoteTab -Target $tab -FileName $note.Name
    Assert-That ((Keys-Sent) -eq '17+87') (Keys-Sent)
    Assert-That ($script:windows[[long]21].Title -eq '*shopping.txt - Notepad') 'returned before the tab was gone'
    Assert-Refused { Send-QaText -Target $tab -Text 'x' }
}
Test-Case 'an unsaved QA tab is saved first' {
    $note = New-Note
    Set-PadTitle "*$($note.Name) - Notepad"
    $script:QaBackend.Send = { param($events, $handle) [void]$script:sent.Add(@($events)); if (@($events)[1].Code -eq 83) { Set-PadTitle $script:saved } else { Set-PadTitle 'x - Notepad' } }
    $script:saved = "$($note.Name) - Notepad"
    Close-QaNoteTab -Target (Note-Target) -FileName $note.Name
    Assert-That ((Keys-Sent) -eq '17+83 17+87') (Keys-Sent)
}
Test-Case 'a title that still shows the closed file gets nothing more' {
    $note = New-Note
    Set-PadTitle "$($note.Name) - Notepad"
    $tab = Note-Target
    Assert-Refused { Close-QaNoteTab -Target $tab -FileName $note.Name }        # Ctrl+W went, the title never moved
    Assert-Refused { Close-QaNoteTab -Target $tab -FileName $note.Name }
    Assert-Refused { Send-QaText -Target $tab -Text 'x' }
    Assert-Refused { Send-QaKeys -Target $tab -Keys 'ctrl+s' }
    Assert-That ((Keys-Sent) -eq '17+87') (Keys-Sent)
}
Test-Case 'a tab that stays unsaved is left open' {
    $note = New-Note
    Set-PadTitle "*$($note.Name) - Notepad"
    Assert-Refused { Close-QaNoteTab -Target (Note-Target) -FileName $note.Name }
    Assert-That ((Keys-Sent) -eq '17+83') "after a save that did not take: $(Keys-Sent)"
}
Test-Case 'a tab switched after the saved check is not the one that gets Ctrl+W' {
    $run = Open-Run (New-RunFolder)
    $note = New-Note $run 'one'
    $other = New-Note $run 'two'
    Set-PadTitle "$($note.Name) - Notepad"
    $tab = Note-Target
    $script:looks = 0
    $script:next = "$($other.Name) - Notepad"
    $script:QaBackend.Describe = { param($handle) $w = $script:windows[[long]$handle]; $script:looks++; if ($script:looks -eq 1) { Set-PadTitle $script:next }; $w }
    Assert-Refused { Close-QaNoteTab -Target $tab -FileName $note.Name }
    Assert-That ($script:sent.Count -eq 0) (Keys-Sent)
}
Test-Case 'a resumed run still knows the tabs it made' {
    $run = Open-Run (New-RunFolder)
    $note = New-Note $run
    Close-QaRun $run
    $script:QaNoteNames = @{}
    [void](Open-Run $run.Directory)
    Set-PadTitle "$($note.Name) - Notepad"
    Send-QaKeys -Target (Note-Target) -Keys 'ctrl+c'
    Assert-That ($script:sent.Count -eq 1) "sent $($script:sent.Count)"
}
Test-Case 'the menu allowance is for the PRIVON tray menu and nothing else' {
    $script:windows[[long]60] = New-FakeWindow 60 300 'explorer' '' 'Shell_TrayWnd' 't1' $true $true
    $script:windows[[long]61] = New-FakeWindow 61 400 'PRIVON' '' 'HwndWrapper' 't1' $true $true
    Assert-Refused { Find-QaMenu -ProcessName 'explorer' }
    Assert-Refused { New-QaMenuTarget -Window $script:windows[[long]60] -ProcessName 'explorer' }
    Assert-Refused { New-QaMenuTarget -Window $script:windows[[long]61] -ProcessName 'PRIVON' }
}
Test-Case 'text read back is compared by lines, whatever the line ends' {
    Assert-That (((Get-QaLines "a`rb`r`nc`n") -join '|') -eq 'a|b|c') ((Get-QaLines "a`rb`r`nc`n") -join '|')
    Assert-That ((Remove-QaLineEnd "alpha`r`n") -eq 'alpha') 'the selected line end stayed'
}
Test-Case 'a script with non-ASCII text and no byte order mark is refused' {
    $dir = New-RunFolder
    $bad = Join-Path $dir 'bad.ps1'; $good = Join-Path $dir 'good.ps1'
    $text = "`$x = '" + [char]0xAC00 + "'"
    [IO.File]::WriteAllText($bad, $text, (New-Object Text.UTF8Encoding($false)))
    Write-QaFile -Path $good -Text $text
    Assert-Refused { Assert-QaScriptEncoding -Path $bad }
    Assert-QaScriptEncoding -Path $good
}
Test-Case 'a broken script, a refused input and a failed check are recorded as different things, and the first stays' {
    $run = Open-Run (New-RunFolder)
    try { [void](Invoke-QaStep -Run $run -Id 'E' -Body { Get-Item 'Z:\no-such' }) } catch {}
    try { [void](Invoke-QaStep -Run $run -Id 'I' -Body { throw 'INVALID ATTEMPT: another window' }) } catch {}
    try { [void](Invoke-QaStep -Run $run -Id 'F' -Body { Assert-Qa $false 'the pasted line differs' }) } catch {}
    Assert-That ((Get-QaStepState $run 'E').status -eq 'error') (Get-QaStepState $run 'E').status
    Assert-That ((Get-QaStepState $run 'I').status -eq 'invalid') (Get-QaStepState $run 'I').status
    Assert-That ((Get-QaStepState $run 'F').status -eq 'failed') (Get-QaStepState $run 'F').status
    [void](Invoke-QaStep -Run $run -Id 'F' -Body { } -Retry)
    Close-QaRun $run
    $again = Open-Run $run.Directory
    $history = @((Get-QaStepState $again 'F').history)
    Assert-That ($history.Count -eq 2 -and $history[0] -match '^1 failed .*the pasted line differs' -and $history[1] -match '^2 done') ($history -join ' / ')
    Assert-That ((Get-Content (Join-Path $run.Directory 'steps\F\attempt-1\qa-step-outcome.txt') -Raw) -match 'failed') 'no outcome in the first attempt folder'
}

Test-Case 'a window that is not there is recorded as absent, with what was already sent' {
    $run = Open-Run (New-RunFolder)
    $pad = Pad
    try { [void](Invoke-QaStep -Run $run -Id 'A' -Body { Send-QaKeys -Target $pad -Keys 'enter'; [void](Find-QaWindow -ProcessName 'PRIVON' -TitlePattern 'no such') }) } catch {}
    $state = Get-QaStepState $run 'A'
    Assert-That ($state.status -eq 'absent' -and $state.inputs -eq 1) "$($state.status) inputs=$($state.inputs)"
    Assert-That ((Invoke-QaStep -Run $run -Id 'A' -Body { }) -eq 'absent') 'rerun without being asked'
    Close-QaRun $run
    Assert-That ((Get-QaStepState (Open-Run $run.Directory) 'A').inputs -eq 1) 'the count was not kept'
}
Test-Case 'the outcome file does not write over what the step itself left' {
    $run = Open-Run (New-RunFolder)
    [void](Invoke-QaStep -Run $run -Id 'O' -Body { param($evidence) Set-Content -LiteralPath (Join-Path $evidence 'outcome.txt') -Value 'mine' })
    Assert-That ((Get-Content -LiteralPath (Join-Path $run.Directory 'steps\O\attempt-1\outcome.txt')) -eq 'mine') 'overwritten'
}

Test-Case 'an interrupted step says it does not know how much it sent' {
    $run = Open-Run (New-RunFolder)
    [void](Start-QaStepRecord -Run $run -Id 'K')                    # the session dies here, after whatever it sent
    Close-QaRun $run
    $again = Open-Run $run.Directory
    Assert-That ((Get-Content -LiteralPath (Join-Path $run.Directory 'steps\K\attempt-1\qa-step-outcome.txt') -Raw) -match 'inputs sent: unknown') 'a number was given'
}

if ($script:failures -gt 0) { Write-Host "$($script:failures) failed"; exit 1 }
Write-Host 'all passed'
# the child processes of the errors-off test end with 1 by design (a refusal stops them): say what this run itself found
exit 0
