#requires -Version 5.1
<#
Guarded keyboard and mouse input, and checkpointed steps, for scripts that drive the isolated QA account.
Dot-source it:  . in\tools\qa-ui.ps1          (docs/qa-environment.md, section 7)

Why it exists: a driver script sent Esc as the first key of its tray routine while the QA agent's own terminal was in front. The Esc
interrupted the agent, and the run stood still until someone noticed (co5r, ext033co1).

Rules it enforces:
  - Every key goes to a target window taken beforehand. It is sent only when that very window (handle, process id, process start time,
    class, title) is in front at the moment of sending; otherwise nothing is sent and the call throws "INVALID ATTEMPT: ...".
  - A terminal, a shell, the agent, and any process that started this script are never a target and never receive input.
  - A chord is sent in one SendInput call, so nothing can come in between its keys.
  - A step that finished is never run again. A step that was running when the session ended is marked "interrupted" and runs as a new
    attempt; what the earlier attempt left stays where it is.
This is QA tooling: it is not part of the product and is never packaged.
#>

$script:QaProtectedNames = @('windowsterminal', 'openconsole', 'conhost', 'cmd', 'powershell', 'pwsh', 'bash', 'mintty', 'wsl', 'claude', 'code', 'devenv')

$script:QaVk = @{ ctrl = 0x11; shift = 0x10; alt = 0x12; win = 0x5B; enter = 0x0D; esc = 0x1B; tab = 0x09; space = 0x20
    home = 0x24; end = 0x23; up = 0x26; down = 0x28; left = 0x25; right = 0x27; apps = 0x5D; f5 = 0x74; f10 = 0x79 }
$script:QaExtendedVk = @(0x5B, 0x24, 0x23, 0x25, 0x26, 0x27, 0x28, 0x5D)

# ---- what touches Windows: replaced by the tests, and compiled only when first used -------------------------------------------------
function Initialize-QaNative {
    if ('PrivonQa.Input' -as [type]) { return }
    Add-Type -TypeDefinition @'
using System; using System.Text; using System.Runtime.InteropServices;
namespace PrivonQa {
 public static class Input {
  [StructLayout(LayoutKind.Sequential)] public struct MI { public int dx, dy; public uint data, flags, time; public IntPtr extra; }
  [StructLayout(LayoutKind.Sequential)] public struct KI { public ushort vk, scan; public uint flags, time; public IntPtr extra; }
  [StructLayout(LayoutKind.Explicit)] public struct U { [FieldOffset(0)] public MI mi; [FieldOffset(0)] public KI ki; }
  [StructLayout(LayoutKind.Sequential)] public struct INPUT { public uint type; public U u; }
  [StructLayout(LayoutKind.Sequential)] public struct POINT { public int x, y; }
  [DllImport("user32.dll", SetLastError=true)] static extern uint SendInput(uint n, INPUT[] i, int cb);
  [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
  [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
  [DllImport("user32.dll")] public static extern bool IsWindow(IntPtr h);
  [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
  [DllImport("user32.dll", CharSet=CharSet.Unicode)] public static extern int GetWindowText(IntPtr h, StringBuilder s, int n);
  [DllImport("user32.dll", CharSet=CharSet.Unicode)] public static extern int GetClassName(IntPtr h, StringBuilder s, int n);
  [DllImport("user32.dll")] public static extern IntPtr WindowFromPoint(POINT p);
  [DllImport("user32.dll")] public static extern IntPtr GetAncestor(IntPtr h, uint flags);
  [DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);
  public static void Keys(int[] codes, bool[] up, bool[] extended, bool unicode) {
    var all = new INPUT[codes.Length];
    for (int n = 0; n < codes.Length; n++) {
      all[n].type = 1;
      if (unicode) { all[n].u.ki.scan = (ushort)codes[n]; all[n].u.ki.flags = (uint)(4 | (up[n] ? 2 : 0)); }
      else { all[n].u.ki.vk = (ushort)codes[n]; all[n].u.ki.flags = (uint)((up[n] ? 2 : 0) | (extended[n] ? 1 : 0)); }
    }
    if (SendInput((uint)all.Length, all, Marshal.SizeOf(typeof(INPUT))) != all.Length) throw new Exception("SendInput failed " + Marshal.GetLastWin32Error());
  }
  public static void Button(uint flags) {
    var i = new INPUT[1]; i[0].type = 0; i[0].u.mi.flags = flags;
    if (SendInput(1, i, Marshal.SizeOf(typeof(INPUT))) != 1) throw new Exception("SendInput failed " + Marshal.GetLastWin32Error());
  }
 }
}
'@
    [void][PrivonQa.Input]::SetProcessDPIAware()
}

function Get-QaNativeWindow([IntPtr]$Handle) {
    Initialize-QaNative
    if ($Handle -eq [IntPtr]::Zero -or -not [PrivonQa.Input]::IsWindow($Handle)) { return $null }
    $processId = [uint32]0; [void][PrivonQa.Input]::GetWindowThreadProcessId($Handle, [ref]$processId)
    $title = New-Object Text.StringBuilder 512; [void][PrivonQa.Input]::GetWindowText($Handle, $title, 512)
    $class = New-Object Text.StringBuilder 256; [void][PrivonQa.Input]::GetClassName($Handle, $class, 256)
    $process = Get-Process -Id $processId -ErrorAction SilentlyContinue
    $start = ''; if ($process) { try { $start = $process.StartTime.Ticks.ToString() } catch { $start = '' } }
    [pscustomobject]@{ Handle = $Handle.ToInt64(); ProcessId = [int]$processId; ProcessName = [string]$process.ProcessName; ProcessStart = $start; Title = $title.ToString(); ClassName = $class.ToString() }
}

$script:QaBackend = @{
    Foreground   = { Initialize-QaNative; Get-QaNativeWindow ([PrivonQa.Input]::GetForegroundWindow()) }
    Describe     = { param($handle) Get-QaNativeWindow ([IntPtr][long]$handle) }
    RootAt       = { param($x, $y) Initialize-QaNative; $p = New-Object PrivonQa.Input+POINT; $p.x = $x; $p.y = $y; $h = [PrivonQa.Input]::WindowFromPoint($p); Get-QaNativeWindow ([PrivonQa.Input]::GetAncestor($h, 2)) }
    Send         = {
        param($events)
        Initialize-QaNative
        [PrivonQa.Input]::Keys([int[]]@($events.Code), [bool[]]@($events.Up), [bool[]]@($events | ForEach-Object { $script:QaExtendedVk -contains $_.Code }), ($events[0].Kind -eq 'char'))
    }
    Click        = {
        param($x, $y, $double)
        Initialize-QaNative
        [void][PrivonQa.Input]::SetCursorPos($x, $y); Start-Sleep -Milliseconds 150
        [PrivonQa.Input]::Button(2); Start-Sleep -Milliseconds 40; [PrivonQa.Input]::Button(4)
        if ($double) { Start-Sleep -Milliseconds 90; [PrivonQa.Input]::Button(2); Start-Sleep -Milliseconds 40; [PrivonQa.Input]::Button(4) }
    }
    Ancestors    = {
        if ($script:QaAncestorCache) { return $script:QaAncestorCache }
        $ids = @(); $current = $PID
        while ($current -and $ids -notcontains $current) {
            $ids += [int]$current
            $current = (Get-CimInstance Win32_Process -Filter "ProcessId=$current" -ErrorAction SilentlyContinue).ParentProcessId
        }
        # explorer starts almost everything, the desktop and the taskbar included: it is not "the script's own"
        $script:QaAncestorCache = @($ids | Where-Object { (Get-Process -Id $_ -ErrorAction SilentlyContinue).ProcessName -ne 'explorer' })
        $script:QaAncestorCache
    }
    Now          = { [DateTime]::UtcNow }
    Sleep        = { param($ms) Start-Sleep -Milliseconds $ms }
    FreeMemoryMB = { [int]((Get-CimInstance Win32_OperatingSystem).FreePhysicalMemory / 1024) }
}

# ---- guarded input ----------------------------------------------------------------------------------------------------------------
function Test-QaProtectedWindow($Window) {
    if ($script:QaProtectedNames -contains ([string]$Window.ProcessName).ToLowerInvariant()) { return $true }
    if (@(& $script:QaBackend.Ancestors) -contains $Window.ProcessId) { return $true }
    return ([string]$Window.Title) -match 'Claude Code'
}

function New-QaTarget {
    # Takes the identity of a window now, to be checked again before every input to it.
    param($Window, [string]$TitlePattern)
    if (-not $Window) { throw 'INVALID ATTEMPT: there is no such window' }
    if (Test-QaProtectedWindow $Window) { throw "INVALID ATTEMPT: '$($Window.ProcessName)' is a terminal or the agent itself and is never a target" }
    if ($TitlePattern -and $Window.Title -notmatch $TitlePattern) { throw "INVALID ATTEMPT: the window shows '$($Window.Title)', not /$TitlePattern/" }
    [pscustomobject]@{ Handle = $Window.Handle; ProcessId = $Window.ProcessId; ProcessStart = $Window.ProcessStart; ClassName = $Window.ClassName; ProcessName = $Window.ProcessName; TitlePattern = $TitlePattern }
}

function Get-QaTargetRefusal($Target) {
    # Why the target may not receive input now; $null when it is still the same, unprotected window.
    $now = & $script:QaBackend.Describe $Target.Handle
    if (-not $now) { return 'the window is gone' }
    if ($now.ProcessId -ne $Target.ProcessId -or $now.ProcessStart -ne $Target.ProcessStart -or $now.ClassName -ne $Target.ClassName) { return "the window handle now belongs to '$($now.ProcessName)'" }
    if (Test-QaProtectedWindow $now) { return 'it is a terminal or the agent itself' }
    if ($Target.TitlePattern -and $now.Title -notmatch $Target.TitlePattern) { return "it now shows '$($now.Title)'" }
    return $null
}

function Assert-QaFront($Target) {
    $reason = Get-QaTargetRefusal $Target
    if (-not $reason) {
        $front = & $script:QaBackend.Foreground
        if (-not $front -or $front.Handle -ne $Target.Handle) { $reason = "in front is '$($front.ProcessName)' ('$($front.Title)'), not the target" }
    }
    if ($reason) { throw "INVALID ATTEMPT: nothing was sent, $reason" }
}

function ConvertTo-QaChord([string]$Keys) {
    $codes = @(foreach ($k in $Keys.Split('+')) {
            if ($script:QaVk.ContainsKey($k)) { $script:QaVk[$k] } elseif ($k.Length -eq 1) { [int][char]$k.ToUpper() } else { throw "unknown key '$k'" }
        })
    $events = @(foreach ($c in $codes) { [pscustomobject]@{ Kind = 'key'; Code = $c; Up = $false } })
    for ($i = $codes.Count - 1; $i -ge 0; $i--) { $events += [pscustomobject]@{ Kind = 'key'; Code = $codes[$i]; Up = $true } }
    $events
}

function Send-QaKeys($Target, [string]$Keys) {
    $events = @(ConvertTo-QaChord $Keys)
    Assert-QaFront $Target
    & $script:QaBackend.Send $events
}

function Send-QaText($Target, [string]$Text) {
    $events = @(foreach ($c in $Text.ToCharArray()) {
            [pscustomobject]@{ Kind = 'char'; Code = [int]$c; Up = $false }
            [pscustomobject]@{ Kind = 'char'; Code = [int]$c; Up = $true }
        })
    if (-not $events.Count) { return }
    Assert-QaFront $Target
    & $script:QaBackend.Send $events
}

function Send-QaShellKeys([string]$Keys) {
    # For the combinations Windows itself takes (Win+B, Win+D). Anything else needs a target: Send-QaKeys.
    if ($Keys.Split('+')[0] -ne 'win') { throw "INVALID ATTEMPT: '$Keys' is not a Windows-key combination; it needs a target window" }
    $front = & $script:QaBackend.Foreground
    if (-not $front -or (Test-QaProtectedWindow $front)) { throw "INVALID ATTEMPT: nothing was sent, in front is '$($front.ProcessName)'; bring the desktop or the QA window to the front with a click first" }
    & $script:QaBackend.Send @(ConvertTo-QaChord $Keys)
}

function Invoke-QaClick($Target, [int]$X, [int]$Y, [switch]$Double) {
    $reason = Get-QaTargetRefusal $Target
    if (-not $reason) {
        $under = & $script:QaBackend.RootAt $X $Y
        if (-not $under -or $under.ProcessId -ne $Target.ProcessId -or (Test-QaProtectedWindow $under)) { $reason = "the point $X,$Y belongs to '$($under.ProcessName)', not the target" }
    }
    if ($reason) { throw "INVALID ATTEMPT: nothing was clicked, $reason" }
    & $script:QaBackend.Click $X $Y $Double.IsPresent
}

# ---- checkpointed steps: run the same script again to resume ----------------------------------------------------------------------
function Save-QaRun($Run) {
    $path = Join-Path $Run.Directory 'run-state.json'
    $temp = "$path.tmp"
    [IO.File]::WriteAllText($temp, (@{ steps = $Run.Steps; waits = $Run.Waits } | ConvertTo-Json -Depth 6), (New-Object Text.UTF8Encoding($false)))
    Move-Item -LiteralPath $temp -Destination $path -Force
}

function Open-QaRun([string]$Directory) {
    if (-not (Test-Path -LiteralPath $Directory)) { [void](New-Item -ItemType Directory -Path $Directory -Force) }
    $run = [pscustomobject]@{ Directory = (Resolve-Path -LiteralPath $Directory).Path; Steps = @{}; Waits = @{} }
    $path = Join-Path $run.Directory 'run-state.json'
    if (Test-Path -LiteralPath $path) {
        $saved = [IO.File]::ReadAllText($path) | ConvertFrom-Json
        foreach ($p in @($saved.steps.PSObject.Properties)) {
            $run.Steps[$p.Name] = @{ status = $p.Value.status; attempt = [int]$p.Value.attempt; note = $p.Value.note; started = $p.Value.started; ended = $p.Value.ended; freeMemoryMB = $p.Value.freeMemoryMB }
        }
        foreach ($p in @($saved.waits.PSObject.Properties)) { $run.Waits[$p.Name] = $p.Value }
    }
    $left = @($run.Steps.Keys | Where-Object { $run.Steps[$_].status -eq 'running' })
    foreach ($id in $left) {
        $run.Steps[$id].status = 'interrupted'
        $run.Steps[$id].note = "the session ended during attempt $($run.Steps[$id].attempt); found at $((& $script:QaBackend.Now).ToString('o'))"
    }
    if ($left.Count) { Save-QaRun $run }
    $run
}

function Get-QaStepState($Run, [string]$Id) {
    if ($Run.Steps.ContainsKey($Id)) { [pscustomobject]$Run.Steps[$Id] } else { [pscustomobject]@{ status = 'not run'; attempt = 0 } }
}

function Start-QaStepRecord($Run, [string]$Id) {
    # Marks the step running under a new attempt folder and returns that folder.
    $attempt = 1; if ($Run.Steps.ContainsKey($Id)) { $attempt = [int]$Run.Steps[$Id].attempt + 1 }
    $folder = Join-Path $Run.Directory "steps\$Id\attempt-$attempt"
    [void](New-Item -ItemType Directory -Path $folder -Force)
    $Run.Steps[$Id] = @{ status = 'running'; attempt = $attempt; note = ''; started = (& $script:QaBackend.Now).ToString('o'); ended = ''; freeMemoryMB = (& $script:QaBackend.FreeMemoryMB) }
    Save-QaRun $Run
    $folder
}

function Invoke-QaStep($Run, [string]$Id, [scriptblock]$Body, [switch]$Retry) {
    $status = (Get-QaStepState $Run $Id).status
    if ($status -eq 'done') { Write-Host "step $Id is done already; not run again"; return }
    if (($status -eq 'failed' -or $status -eq 'invalid') -and -not $Retry) { Write-Host "step $Id is recorded as $status and kept; use -Retry for another attempt"; return }
    $folder = Start-QaStepRecord $Run $Id
    try {
        & $Body $folder
        $Run.Steps[$Id].status = 'done'
    } catch {
        $Run.Steps[$Id].status = if ("$_" -like 'INVALID ATTEMPT*') { 'invalid' } else { 'failed' }
        $Run.Steps[$Id].note = "$_"
        throw
    } finally {
        # not reached when the session is killed: the step then stays "running" and the next Open-QaRun marks it "interrupted"
        if ($Run.Steps[$Id].status -ne 'running') { $Run.Steps[$Id].ended = (& $script:QaBackend.Now).ToString('o'); Save-QaRun $Run }
    }
}

function Start-QaWaitRecord($Run, [string]$Name) {
    if (-not $Run.Waits.ContainsKey($Name)) { $Run.Waits[$Name] = (& $script:QaBackend.Now).ToString('o'); Save-QaRun $Run }
}

function Wait-QaElapsed($Run, [string]$Name, [int]$Seconds, [int]$SliceSeconds = 0) {
    # Waits until that many seconds have passed since the wait was first started, however often the session stopped in between. With
    # -SliceSeconds it returns $false after about that long, so that a wait longer than one tool call is finished by calling again; $true: done.
    Start-QaWaitRecord $Run $Name
    $start = [DateTime]::Parse([string]$Run.Waits[$Name], [Globalization.CultureInfo]::InvariantCulture, [Globalization.DateTimeStyles]::RoundtripKind).ToUniversalTime()
    $sliceEnd = (& $script:QaBackend.Now).ToUniversalTime().AddSeconds($SliceSeconds)
    while ($true) {
        if ($SliceSeconds -gt 0 -and (& $script:QaBackend.Now).ToUniversalTime() -ge $sliceEnd -and (& $script:QaBackend.Now).ToUniversalTime() -lt $start.AddSeconds($Seconds)) { return $false }
        $left = [int][Math]::Ceiling(($start.AddSeconds($Seconds) - (& $script:QaBackend.Now).ToUniversalTime()).TotalMilliseconds)
        if ($left -le 0) { return $true }
        & $script:QaBackend.Sleep ([Math]::Min($left, 30000))
    }
}
