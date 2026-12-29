#requires -Version 5.1
<#
Guarded keyboard and mouse input, and checkpointed steps, for scripts that drive the isolated QA account.
Dot-source it:  . in\tools\qa-ui.ps1          (docs/qa-environment.md, section 7)

Why it exists: a driver script sent Esc as the first key of its tray routine while the QA agent's own terminal was in front. The Esc
interrupted the agent, and the run stood still until someone noticed (co5r, ext033co1).

Rules it enforces:
  - Every key goes to a target window taken beforehand. It is sent only when that very window (handle, process id, process start time,
    class, title) is in front; the front is compared once more right before SendInput. Otherwise nothing is sent and the call throws
    "INVALID ATTEMPT: ...". A gap of well under a millisecond remains between that comparison and Windows delivering the input.
  - A terminal (by process name, window class or title), the agent, a window whose process cannot be identified, and any process that
    started this script are never a target and never receive input.
  - A chord is sent in one SendInput call, so nothing can come in between its keys. Keys that move the focus are not sent.
  - A click is made only when the point belongs to the target window itself.
  - A step that finished is never run again. A step that was running when the session ended is marked "interrupted" and runs as a new
    attempt; what the earlier attempt left stays where it is. One driver at a time holds a run.
This is QA tooling: it is not part of the product and is never packaged.
#>

$script:QaProtectedNames = @('windowsterminal', 'openconsole', 'conhost', 'cmd', 'powershell', 'powershell_ise', 'pwsh', 'bash', 'mintty', 'wsl', 'wezterm-gui', 'alacritty', 'claude', 'code', 'cursor', 'devenv')
$script:QaProtectedClasses = @('ConsoleWindowClass', 'CASCADIA_HOSTING_WINDOW_CLASS', 'mintty')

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
  public delegate bool EnumProc(IntPtr h, IntPtr p);
  [DllImport("user32.dll")] static extern bool EnumWindows(EnumProc cb, IntPtr p);
  [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
  public static IntPtr[] Visible() {
    var all = new System.Collections.Generic.List<IntPtr>();
    EnumWindows((h, p) => { if (IsWindowVisible(h)) all.Add(h); return true; }, IntPtr.Zero);
    return all.ToArray();
  }
  static void RequireFront(long expected) {
    if (GetForegroundWindow().ToInt64() != expected) throw new Exception("INVALID ATTEMPT: nothing was sent, the front window changed");
  }
  static void RequireUnder(int x, int y, long expected) {
    var p = new POINT(); p.x = x; p.y = y;
    if (GetAncestor(WindowFromPoint(p), 2).ToInt64() != expected) throw new Exception("INVALID ATTEMPT: nothing was clicked, another window came under the point");
  }
  public static void Click(int x, int y, bool twice, long expected) {
    RequireUnder(x, y, expected);
    if (!SetCursorPos(x, y)) throw new Exception("INVALID ATTEMPT: nothing was clicked, the cursor could not be moved");
    System.Threading.Thread.Sleep(150);
    for (int n = 0; n < (twice ? 2 : 1); n++) {
      if (n > 0) System.Threading.Thread.Sleep(90);
      RequireUnder(x, y, expected);
      Button(2); System.Threading.Thread.Sleep(40); Button(4);
    }
  }
  public static void Keys(int[] codes, bool[] up, bool[] extended, bool unicode, long expected) {
    var all = new INPUT[codes.Length];
    for (int n = 0; n < codes.Length; n++) {
      all[n].type = 1;
      if (unicode) { all[n].u.ki.scan = (ushort)codes[n]; all[n].u.ki.flags = (uint)(4 | (up[n] ? 2 : 0)); }
      else { all[n].u.ki.vk = (ushort)codes[n]; all[n].u.ki.flags = (uint)((up[n] ? 2 : 0) | (extended[n] ? 1 : 0)); }
    }
    RequireFront(expected);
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
    Windows      = { Initialize-QaNative; @([PrivonQa.Input]::Visible() | ForEach-Object { Get-QaNativeWindow $_ }) }
    Send         = {
        param($events, $handle)
        Initialize-QaNative
        [PrivonQa.Input]::Keys([int[]]@($events.Code), [bool[]]@($events.Up), [bool[]]@($events | ForEach-Object { $script:QaExtendedVk -contains $_.Code }), ($events[0].Kind -eq 'char'), [long]$handle)
    }
    Click        = { param($x, $y, $double, $handle) Initialize-QaNative; [PrivonQa.Input]::Click($x, $y, $double, [long]$handle) }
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
# Every function here sets $ErrorActionPreference to 'Stop' and puts the input inside the branch that was checked: a script that turned
# errors off would otherwise run on past a "throw" and send.
function Stop-QaInput([string]$Why) { $ErrorActionPreference = 'Stop'; throw "INVALID ATTEMPT: $Why" }

function Invoke-QaBackendInput([scriptblock]$Call) {
    # A refusal thrown inside .NET arrives wrapped: it is thrown again as it was said, so that a step records it as "invalid".
    $ErrorActionPreference = 'Stop'
    try { & $Call } catch {
        $said = $_.Exception.GetBaseException().Message
        if ($said -like 'INVALID ATTEMPT*') { throw $said }
        throw
    }
}

function Test-QaProtectedWindow($Window) {
    if (-not $Window.ProcessName -or -not $Window.ProcessStart) { return $true }          # cannot be identified
    if ($script:QaProtectedNames -contains ([string]$Window.ProcessName).ToLowerInvariant()) { return $true }
    if ($script:QaProtectedClasses -contains [string]$Window.ClassName) { return $true }
    if (([string]$Window.Title) -match 'Claude Code') { return $true }
    return @(& $script:QaBackend.Ancestors) -contains $Window.ProcessId
}

function Find-QaWindow {
    # The one visible window that matches; none or several is refused.
    param([string]$ProcessName, [string]$TitlePattern, [string]$ClassName)
    $ErrorActionPreference = 'Stop'
    if (-not ($ProcessName -or $TitlePattern -or $ClassName)) { Stop-QaInput 'say which window: -ProcessName, -TitlePattern or -ClassName' }
    $found = @(& $script:QaBackend.Windows | Where-Object {
            $_ -and (-not $ProcessName -or $_.ProcessName -eq $ProcessName) -and (-not $TitlePattern -or $_.Title -match $TitlePattern) -and (-not $ClassName -or $_.ClassName -eq $ClassName) })
    if ($found.Count -ne 1) { Stop-QaInput "$($found.Count) windows match process='$ProcessName' title='$TitlePattern' class='$ClassName'" } else { $found[0] }
}

function New-QaTarget {
    # Takes the identity of a window now, to be checked again before every input to it. Say what is expected of it.
    param($Window, [string]$TitlePattern, [string]$ProcessName, [string]$ClassName)
    $ErrorActionPreference = 'Stop'
    $why = $null
    if (-not $Window) { $why = 'there is no such window' }
    elseif (-not ($TitlePattern -or $ProcessName -or $ClassName)) { $why = 'say what is expected of the window: -TitlePattern, -ProcessName or -ClassName' }
    elseif (Test-QaProtectedWindow $Window) { $why = "'$($Window.ProcessName)' ($($Window.ClassName)) is a terminal, the agent or unidentified, and is never a target" }
    elseif ($ProcessName -and $Window.ProcessName -ne $ProcessName) { $why = "the window belongs to '$($Window.ProcessName)', not '$ProcessName'" }
    elseif ($ClassName -and $Window.ClassName -ne $ClassName) { $why = "the window class is '$($Window.ClassName)', not '$ClassName'" }
    elseif ($TitlePattern -and $Window.Title -notmatch $TitlePattern) { $why = "the window shows '$($Window.Title)', not /$TitlePattern/" }
    if ($why) { Stop-QaInput $why } else {
        [pscustomobject]@{ Handle = $Window.Handle; ProcessId = $Window.ProcessId; ProcessStart = $Window.ProcessStart; ClassName = $Window.ClassName; ProcessName = $Window.ProcessName; TitlePattern = $TitlePattern }
    }
}

function Get-QaTargetRefusal($Target) {
    # Why the target may not receive input now; $null when it is still the same, unprotected window.
    $now = & $script:QaBackend.Describe $Target.Handle
    if (-not $now) { return 'the window is gone' }
    if ($now.ProcessId -ne $Target.ProcessId -or $now.ProcessStart -ne $Target.ProcessStart -or $now.ClassName -ne $Target.ClassName) { return "the window handle now belongs to '$($now.ProcessName)'" }
    if (Test-QaProtectedWindow $now) { return 'it is a terminal, the agent or unidentified' }
    if ($Target.TitlePattern -and $now.Title -notmatch $Target.TitlePattern) { return "it now shows '$($now.Title)'" }
    return $null
}

function Get-QaFrontRefusal($Target) {
    $reason = Get-QaTargetRefusal $Target
    if ($reason) { return $reason }
    $front = & $script:QaBackend.Foreground
    if (-not $front -or $front.Handle -ne $Target.Handle) { return "in front is '$($front.ProcessName)' ('$($front.Title)'), not the target" }
    return $null
}

function ConvertTo-QaChord([string]$Keys) {
    $ErrorActionPreference = 'Stop'
    $codes = @()
    foreach ($k in $Keys.Split('+')) {
        if ($script:QaVk.ContainsKey($k)) { $codes += $script:QaVk[$k] }
        elseif ($k -cmatch '^[A-Za-z0-9]$') { $codes += [int][char]$k.ToUpperInvariant() }
        else { Stop-QaInput "unknown key '$k' (punctuation is typed with Send-QaText)"; return }
    }
    $events = @(foreach ($c in $codes) { [pscustomobject]@{ Kind = 'key'; Code = $c; Up = $false } })
    for ($i = $codes.Count - 1; $i -ge 0; $i--) { $events += [pscustomobject]@{ Kind = 'key'; Code = $codes[$i]; Up = $true } }
    $events
}

function Send-QaKeys($Target, [string]$Keys) {
    $ErrorActionPreference = 'Stop'
    $parts = @($Keys.ToLowerInvariant().Split('+'))
    $moves = $parts -contains 'win' -or (($parts -contains 'esc' -or $parts -contains 'tab') -and ($parts -contains 'alt')) -or ($parts -contains 'esc' -and $parts -contains 'ctrl')
    if ($moves) { Stop-QaInput "'$Keys' moves the focus and is not sent"; return }
    $events = @(ConvertTo-QaChord $Keys)
    if (-not $events.Count) { return }
    $reason = Get-QaFrontRefusal $Target
    if ($reason) { Stop-QaInput "nothing was sent, $reason" } else { Invoke-QaBackendInput { & $script:QaBackend.Send $events $Target.Handle } }
}

function Send-QaText($Target, [string]$Text) {
    $ErrorActionPreference = 'Stop'
    $events = @(foreach ($c in $Text.ToCharArray()) {
            [pscustomobject]@{ Kind = 'char'; Code = [int]$c; Up = $false }
            [pscustomobject]@{ Kind = 'char'; Code = [int]$c; Up = $true }
        })
    if (-not $events.Count) { return }
    $reason = Get-QaFrontRefusal $Target
    if ($reason) { Stop-QaInput "nothing was sent, $reason" } else { Invoke-QaBackendInput { & $script:QaBackend.Send $events $Target.Handle } }
}

function Send-QaShellKeys([string]$Keys) {
    # The two combinations Windows itself takes: the tray (Win+B) and the desktop (Win+D). Anything else needs a target: Send-QaKeys.
    $ErrorActionPreference = 'Stop'
    if (@('win+b', 'win+d') -notcontains $Keys.ToLowerInvariant()) { Stop-QaInput "'$Keys' is not Win+B or Win+D; it needs a target window"; return }
    $front = & $script:QaBackend.Foreground
    if (-not $front -or (Test-QaProtectedWindow $front)) { Stop-QaInput "nothing was sent, in front is '$($front.ProcessName)'; bring the desktop or the QA window to the front with a click first" }
    else { Invoke-QaBackendInput { & $script:QaBackend.Send @(ConvertTo-QaChord $Keys) $front.Handle } }
}

function Invoke-QaClick($Target, [int]$X, [int]$Y, [switch]$Double) {
    $ErrorActionPreference = 'Stop'
    $reason = Get-QaTargetRefusal $Target
    if (-not $reason) {
        $under = & $script:QaBackend.RootAt $X $Y
        if (-not $under -or $under.Handle -ne $Target.Handle) { $reason = "the point $X,$Y belongs to '$($under.ProcessName)' ('$($under.Title)'), not the target window" }
    }
    if ($reason) { Stop-QaInput "nothing was clicked, $reason" } else { Invoke-QaBackendInput { & $script:QaBackend.Click $X $Y $Double.IsPresent $Target.Handle } }
}

# ---- checkpointed steps: run the same script again to resume ----------------------------------------------------------------------
function Save-QaRun($Run) {
    $ErrorActionPreference = 'Stop'
    $path = Join-Path $Run.Directory 'run-state.json'
    $temp = "$path.tmp"
    [IO.File]::WriteAllText($temp, (@{ steps = $Run.Steps; waits = $Run.Waits } | ConvertTo-Json -Depth 6), (New-Object Text.UTF8Encoding($false)))
    if ([IO.File]::Exists($path)) { [IO.File]::Replace($temp, $path, "$path.bak") } else { [IO.File]::Move($temp, $path) }
}

function Open-QaRun([string]$Directory) {
    # Holds the run for this process until Close-QaRun or the process ends, so that a driver still running is never taken over.
    $ErrorActionPreference = 'Stop'
    if (-not (Test-Path -LiteralPath $Directory)) { [void](New-Item -ItemType Directory -Path $Directory -Force) }
    $folder = (Resolve-Path -LiteralPath $Directory).Path
    try { $lock = [IO.File]::Open((Join-Path $folder 'run.lock'), 'OpenOrCreate', 'ReadWrite', 'None') }
    catch { Stop-QaInput 'another driver holds this run; stop it before starting again' }
    $run = [pscustomobject]@{ Directory = $folder; Steps = @{}; Waits = @{}; Lock = $lock }
    try {
        $path = Join-Path $folder 'run-state.json'
        # the saved state, or what a save that was cut off left behind; a half-written file is passed over
        $source = $null; $saved = $null
        foreach ($candidate in @($path, "$path.tmp", "$path.bak")) {
            if (-not (Test-Path -LiteralPath $candidate)) { continue }
            try { $saved = [IO.File]::ReadAllText($candidate) | ConvertFrom-Json; if ($saved.steps) { $source = $candidate; break } } catch {}
        }
        if ($source) {
            foreach ($p in @($saved.steps.PSObject.Properties)) {
                $run.Steps[$p.Name] = @{ status = $p.Value.status; attempt = [int]$p.Value.attempt; note = [string]$p.Value.note; started = [string]$p.Value.started; ended = [string]$p.Value.ended; freeMemoryMB = $p.Value.freeMemoryMB }
            }
            foreach ($p in @($saved.waits.PSObject.Properties)) { $run.Waits[$p.Name] = [string]$p.Value }
            if ($source -ne $path) { Save-QaRun $run }
        } elseif (Get-ChildItem -LiteralPath (Join-Path $folder 'steps') -ErrorAction SilentlyContinue) {
            Stop-QaInput "$folder has step evidence but no run state; look at it before running again"
        }
        $left = @($run.Steps.Keys | Where-Object { $run.Steps[$_].status -eq 'running' })
        foreach ($id in $left) {
            $run.Steps[$id].status = 'interrupted'
            $run.Steps[$id].note = "the session ended during attempt $($run.Steps[$id].attempt); found at $((& $script:QaBackend.Now).ToString('o'))"
        }
        if ($left.Count) { Save-QaRun $run }
    } catch { $run.Lock.Dispose(); throw }
    $run
}

function Close-QaRun($Run) { if ($Run.Lock) { $Run.Lock.Dispose() } }

function Get-QaStepState($Run, [string]$Id) {
    if ($Run.Steps.ContainsKey($Id)) { [pscustomobject]$Run.Steps[$Id] } else { [pscustomobject]@{ status = 'not run'; attempt = 0 } }
}

function Start-QaStepRecord($Run, [string]$Id) {
    # Marks the step running under a new attempt folder and returns that folder. A number that was used is never used again.
    $ErrorActionPreference = 'Stop'
    $root = Join-Path $Run.Directory "steps\$Id"
    $used = @(Get-ChildItem -LiteralPath $root -Directory -ErrorAction SilentlyContinue | ForEach-Object { if ($_.Name -match '^attempt-(\d+)$') { [int]$Matches[1] } })
    if ($Run.Steps.ContainsKey($Id)) { $used += [int]$Run.Steps[$Id].attempt }
    $attempt = 1 + [int](($used | Measure-Object -Maximum).Maximum)
    $folder = Join-Path $root "attempt-$attempt"
    [void](New-Item -ItemType Directory -Path $folder)
    $Run.Steps[$Id] = @{ status = 'running'; attempt = $attempt; note = ''; started = (& $script:QaBackend.Now).ToString('o'); ended = ''; freeMemoryMB = (& $script:QaBackend.FreeMemoryMB) }
    Save-QaRun $Run
    $folder
}

function Invoke-QaStep($Run, [string]$Id, [scriptblock]$Body, [switch]$Retry) {
    # Returns the step's status: 'done', or 'failed' / 'invalid' for a step kept from before (the caller decides what may still run).
    # A failure in this call is thrown. What the body writes is shown, not returned.
    $ErrorActionPreference = 'Stop'
    $status = (Get-QaStepState $Run $Id).status
    if ($status -eq 'done') { Write-Host "step $Id is done already; not run again"; return 'done' }
    if (($status -eq 'failed' -or $status -eq 'invalid') -and -not $Retry) { Write-Host "step $Id is recorded as $status and kept; use -Retry for another attempt"; return $status }
    $folder = Start-QaStepRecord $Run $Id
    try {
        & $Body $folder | Out-Host
        $Run.Steps[$Id].status = 'done'
    } catch {
        $Run.Steps[$Id].status = if ("$_" -like 'INVALID ATTEMPT*') { 'invalid' } else { 'failed' }
        $Run.Steps[$Id].note = "$_"
        throw
    } finally {
        # not reached when the session is killed: the step then stays "running" and the next Open-QaRun marks it "interrupted"
        if ($Run.Steps[$Id].status -ne 'running') { $Run.Steps[$Id].ended = (& $script:QaBackend.Now).ToString('o'); Save-QaRun $Run }
    }
    'done'
}

function Start-QaWait($Run, [string]$Name) {
    # Call this where the condition being waited under is set up (the step that disconnects, say). Setting it up again starts the wait again.
    $ErrorActionPreference = 'Stop'
    $Run.Waits[$Name] = 't' + (& $script:QaBackend.Now).ToUniversalTime().Ticks
    Save-QaRun $Run
}

function Wait-QaElapsed($Run, [string]$Name, [int]$Seconds, [int]$SliceSeconds = 0) {
    # Waits until that many seconds have passed since Start-QaWait, however often the session stopped in between. With -SliceSeconds it
    # returns $false after about that long, so that a wait longer than one tool call is finished by calling again; $true: done. The step
    # that uses the wait must check that the condition still holds (that nothing restarted what was stopped).
    $ErrorActionPreference = 'Stop'
    if (-not $Run.Waits.ContainsKey($Name)) { Stop-QaInput "the wait '$Name' was never started (Start-QaWait)"; return }
    $start = New-Object DateTime -ArgumentList ([long]$Run.Waits[$Name].Substring(1)), ([DateTimeKind]::Utc)
    $end = $start.AddSeconds($Seconds)
    $sliceEnd = (& $script:QaBackend.Now).ToUniversalTime().AddSeconds($SliceSeconds)
    while ($true) {
        $now = (& $script:QaBackend.Now).ToUniversalTime()
        $left = [int][Math]::Ceiling(($end - $now).TotalMilliseconds)
        if ($left -le 0) { return $true }
        if ($SliceSeconds -gt 0 -and $now -ge $sliceEnd) { return $false }
        if ($SliceSeconds -gt 0) { $left = [Math]::Min($left, [int][Math]::Max(1, ($sliceEnd - $now).TotalMilliseconds)) }
        & $script:QaBackend.Sleep ([Math]::Min($left, 30000))
    }
}
