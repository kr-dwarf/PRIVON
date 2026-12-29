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
  - One allowance, for a target taken with New-QaMenuTarget (an open tray menu): while the menu is showing, Windows keeps an invisible
    window of the same process in front and hands it the keys. That window counts only if it is invisible and of the same process.
  - Alt+F4 is not sent to the shell, a menu or Notepad.
  - Notepad gets input only while it shows a file this run made with New-QaNoteFile (the name carries a random part, so an older tab
    cannot pass for it): no key, text or click otherwise, and of keys only the editing ones below - nothing that opens a menu, closes
    or changes the tab - and nothing in it is clicked. Such a tab is closed only with Close-QaNoteTab, once saved; its name is given up
    before Ctrl+W goes, because Notepad's title follows a moment after the key. Tabs that were already there are not typed into, saved
    or closed.
  - A click is made only when the point belongs to the target window itself.
  - A step that finished is never run again. A step that was running when the session ended is marked "interrupted" and runs as a new
    attempt; what the earlier attempt left stays where it is. One driver at a time holds a run.
  - A step ends as "done", "failed" (a check did not hold: Assert-Qa), "invalid" (an input was refused), "absent" (the window looked
    for was not there: that can be the product) or "error" (the script or the tool broke). The number of inputs already sent is
    recorded. Every attempt stays in the history and in its own folder.
This is QA tooling: it is not part of the product and is never packaged.
#>

$script:QaProtectedNames = @('windowsterminal', 'openconsole', 'conhost', 'cmd', 'powershell', 'powershell_ise', 'pwsh', 'bash', 'mintty', 'wsl', 'wezterm-gui', 'alacritty', 'claude', 'code', 'cursor', 'devenv')
$script:QaProtectedClasses = @('ConsoleWindowClass', 'CASCADIA_HOSTING_WINDOW_CLASS', 'mintty')

$script:QaVk = @{ ctrl = 0x11; shift = 0x10; alt = 0x12; win = 0x5B; enter = 0x0D; esc = 0x1B; tab = 0x09; space = 0x20
    home = 0x24; end = 0x23; up = 0x26; down = 0x28; left = 0x25; right = 0x27; apps = 0x5D; f4 = 0x73; f5 = 0x74; f10 = 0x79 }
$script:QaExtendedVk = @(0x5B, 0x24, 0x23, 0x25, 0x26, 0x27, 0x28, 0x5D)
# closing one of these closes the desktop, the taskbar or a menu's host (Alt+F4 on the desktop asks to shut Windows down)
$script:QaShellClasses = @('Shell_TrayWnd', 'Shell_SecondaryTrayWnd', 'Progman', 'WorkerW', 'TopLevelWindowForOverflowXamlIsland', 'Xaml_WindowedPopupClass')
$script:QaMenuOwners = @('PRIVON', 'Privon.App')          # the one menu that needs the allowance: PRIVON's tray menu (a WinForms popup)
$script:QaNoteNames = @{}          # the files New-QaNoteFile made: the only tabs of Notepad that get input ($false: closed, given up)
$script:QaInputs = 0               # inputs delivered so far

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
  [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr h);
  [DllImport("user32.dll", EntryPoint="GetWindowLongW")] static extern int GetWindowLong(IntPtr h, int index);
  public static bool IsPopup(IntPtr h) { return (GetWindowLong(h, -16) & unchecked((int)0x80000000)) != 0; }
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
    [pscustomobject]@{ Handle = $Handle.ToInt64(); ProcessId = [int]$processId; ProcessName = [string]$process.ProcessName; ProcessStart = $start; Title = $title.ToString(); ClassName = $class.ToString(); Visible = [PrivonQa.Input]::IsWindowVisible($Handle); Popup = [PrivonQa.Input]::IsPopup($Handle) }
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
    try { & $Call; $script:QaInputs++ } catch {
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
    $asked = "process='$ProcessName' title='$TitlePattern' class='$ClassName'"
    if ($found.Count -eq 0) { Stop-QaInput "not found, 0 windows match $asked" } elseif ($found.Count -ne 1) { Stop-QaInput "$($found.Count) windows match $asked" } else { $found[0] }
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

function Test-QaMenuWindow($Window) {
    return [bool]($Window -and $Window.Visible -and $Window.Popup -and -not $Window.Title -and $script:QaMenuOwners -contains $Window.ProcessName -and
        $Window.ClassName -match '^WindowsForms10\.')
}

function Find-QaMenu {
    # The one open menu of a process: a visible popup without a title.
    param([string]$ProcessName)
    $ErrorActionPreference = 'Stop'
    if (-not $ProcessName) { Stop-QaInput 'say whose menu: -ProcessName'; return }
    $found = @(& $script:QaBackend.Windows | Where-Object { $_ -and $_.ProcessName -eq $ProcessName -and (Test-QaMenuWindow $_) })
    if ($found.Count -eq 0) { Stop-QaInput "not found, 0 open menus of '$ProcessName'" } elseif ($found.Count -ne 1) { Stop-QaInput "$($found.Count) open menus of '$ProcessName'" } else { $found[0] }
}

function New-QaMenuTarget {
    # A target that may also receive keys while an invisible window of the same process is in front: how Windows shows a tray menu.
    param($Window, [string]$ProcessName)
    $ErrorActionPreference = 'Stop'
    if (-not $ProcessName) { Stop-QaInput 'say whose menu: -ProcessName'; return }
    if (-not (Test-QaMenuWindow $Window)) { Stop-QaInput 'that window is not an open menu (a visible popup without a title)'; return }
    $target = New-QaTarget -Window $Window -ProcessName $ProcessName
    $target | Add-Member -NotePropertyName Menu -NotePropertyValue $true -PassThru
}

function Test-QaOwnNoteTitle([string]$Title) {
    return $Title -match '^\*?(?<file>qa-[0-9a-f]{8}-[A-Za-z0-9-]+\.txt) - ' -and [bool]$script:QaNoteNames[$Matches['file']]
}

function Get-QaTargetRefusal($Target) {
    # Why the target may not receive input now; $null when it is still the same, unprotected window.
    $now = & $script:QaBackend.Describe $Target.Handle
    if (-not $now) { return 'the window is gone' }
    if ($now.ProcessId -ne $Target.ProcessId -or $now.ProcessStart -ne $Target.ProcessStart -or $now.ClassName -ne $Target.ClassName) { return "the window handle now belongs to '$($now.ProcessName)'" }
    if (Test-QaProtectedWindow $now) { return 'it is a terminal, the agent or unidentified' }
    if ($Target.Menu -and -not (Test-QaMenuWindow $now)) { return 'the menu is not open' }
    if ($Target.TitlePattern -and $now.Title -notmatch $Target.TitlePattern) { return "it now shows '$($now.Title)'" }
    if ($now.ProcessName -eq 'Notepad' -and -not (Test-QaOwnNoteTitle $now.Title)) { return "Notepad shows '$($now.Title)', not a file this run made (New-QaNoteFile)" }
    return $null
}

function Get-QaInputWindow($Target) {
    # The window that has to be in front for keys to reach this target now: @{ Handle }, or @{ Reason } when nothing may be sent.
    $reason = Get-QaTargetRefusal $Target
    if ($reason) { return @{ Reason = $reason } }
    $front = & $script:QaBackend.Foreground
    if ($front -and $front.Handle -eq $Target.Handle) { return @{ Handle = $front.Handle } }
    if ($Target.Menu -and $front -and -not $front.Visible -and $front.ProcessId -eq $Target.ProcessId -and $front.ProcessStart -eq $Target.ProcessStart -and
        -not (Test-QaProtectedWindow $front)) { return @{ Handle = $front.Handle } }
    return @{ Reason = "in front is '$($front.ProcessName)' ('$($front.Title)'), not the target" }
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

# Editing keys only: moving and selecting, Enter, Esc, Tab, Space, and Ctrl with A C V X Z S.
function Test-QaNoteChord([string[]]$Parts) {
    $key = $Parts[$Parts.Count - 1]
    $mods = @(if ($Parts.Count -gt 1) { $Parts[0..($Parts.Count - 2)] })
    if (@($mods | Where-Object { @('ctrl', 'shift') -notcontains $_ }).Count) { return $false }
    if (@('home', 'end', 'up', 'down', 'left', 'right') -contains $key) { return $true }
    if ($mods -contains 'ctrl') { return $mods.Count -eq 1 -and @('a', 'c', 'v', 'x', 'z', 's') -contains $key }
    return @('enter', 'esc', 'tab', 'space') -contains $key
}

function Send-QaKeys($Target, [string]$Keys) {
    $ErrorActionPreference = 'Stop'
    $parts = @($Keys.ToLowerInvariant().Split('+'))
    $moves = $parts -contains 'win' -or (($parts -contains 'esc' -or $parts -contains 'tab') -and ($parts -contains 'alt')) -or ($parts -contains 'esc' -and $parts -contains 'ctrl')
    if ($moves) { Stop-QaInput "'$Keys' moves the focus and is not sent"; return }
    if ($parts -contains 'alt' -and $parts -contains 'f4' -and ($Target.Menu -or $Target.ProcessName -eq 'Notepad' -or $script:QaShellClasses -contains $Target.ClassName)) {
        Stop-QaInput "'$Keys' is not sent to the shell, a menu or Notepad"; return
    }
    if ($Target.ProcessName -eq 'Notepad' -and -not (Test-QaNoteChord $parts)) {
        Stop-QaInput "'$Keys' is not sent to Notepad (only editing keys: it could open a menu, or close or change the tab)"; return
    }
    Send-QaChordTo $Target $Keys
}

function Send-QaChordTo($Target, [string]$Keys) {
    # The send itself, for Send-QaKeys and Close-QaNoteTab only: the target is checked, then the chord goes to whatever must be in front.
    $ErrorActionPreference = 'Stop'
    $events = @(ConvertTo-QaChord $Keys)
    if (-not $events.Count) { return }
    $to = Get-QaInputWindow $Target
    if ($to.Reason) { Stop-QaInput "nothing was sent, $($to.Reason)" } else { Invoke-QaBackendInput { & $script:QaBackend.Send $events $to.Handle } }
}

function Send-QaText($Target, [string]$Text) {
    $ErrorActionPreference = 'Stop'
    $events = @(foreach ($c in $Text.ToCharArray()) {
            [pscustomobject]@{ Kind = 'char'; Code = [int]$c; Up = $false }
            [pscustomobject]@{ Kind = 'char'; Code = [int]$c; Up = $true }
        })
    if (-not $events.Count) { return }
    $to = Get-QaInputWindow $Target
    if ($to.Reason) { Stop-QaInput "nothing was sent, $($to.Reason)" } else { Invoke-QaBackendInput { & $script:QaBackend.Send $events $to.Handle } }
}

# ---- Notepad and text files -------------------------------------------------------------------------------------------------------
function New-QaNoteFile($Run, [string]$Folder, [string]$Name, [string]$Text) {
    # A file for Notepad under a name nothing else can have. It is noted in the run, so that a resumed script still knows its tab.
    $ErrorActionPreference = 'Stop'
    if ($Name -notmatch '^[A-Za-z0-9-]+$') { Stop-QaInput "a note name is letters, digits and '-': '$Name'"; return }
    $file = "qa-$([Guid]::NewGuid().ToString('N').Substring(0, 8))-$Name.txt"
    $path = Join-Path (Resolve-Path -LiteralPath $Folder).ProviderPath $file
    $Run.Notes = [string[]](@($Run.Notes | Where-Object { $_ }) + $file)
    Save-QaRun $Run
    $script:QaNoteNames[$file] = $true
    Write-QaFile $path $Text
    [pscustomobject]@{ Name = $file; Path = $path }
}

function Close-QaNoteTab($Target, [string]$FileName) {
    # Closes the tab that shows a file this run made, after saving it. No other tab is saved, closed or discarded.
    $ErrorActionPreference = 'Stop'
    if ($Target.ProcessName -ne 'Notepad') { Stop-QaInput 'the target is not Notepad'; return }
    if (-not $script:QaNoteNames.ContainsKey($FileName)) { Stop-QaInput "'$FileName' is not a file this run made (New-QaNoteFile)"; return }
    $name = [regex]::Escape($FileName)
    $tab = $Target.PSObject.Copy()
    $tab.TitlePattern = "^\*?$name - "          # this file, saved or not
    $now = & $script:QaBackend.Describe $tab.Handle
    if (-not $now -or $now.Title -notmatch $tab.TitlePattern) { Stop-QaInput "nothing was sent, the window does not show '$FileName'"; return }
    if ($now.Title.StartsWith('*')) {
        Send-QaChordTo $tab 'ctrl+s'
        for ($i = 0; $i -lt 25; $i++) {
            $now = & $script:QaBackend.Describe $tab.Handle
            if (-not $now -or -not $now.Title.StartsWith('*')) { break }
            & $script:QaBackend.Sleep 200
        }
    }
    $tab.TitlePattern = "^$name - "              # saved: checked again as Ctrl+W is sent
    if (-not $now -or $now.Title -notmatch $tab.TitlePattern) { Stop-QaInput "'$FileName' is not shown as saved; it is left open"; return }
    $to = Get-QaInputWindow $tab
    if ($to.Reason) { Stop-QaInput "nothing was sent, $($to.Reason)"; return }
    # Given up before the key goes: Notepad's title follows a moment later, and a neighbouring tab may be the one in front by then.
    $script:QaNoteNames[$FileName] = $false
    Invoke-QaBackendInput { & $script:QaBackend.Send @(ConvertTo-QaChord 'ctrl+w') $to.Handle }
    for ($i = 0; $i -lt 25; $i++) {
        $now = & $script:QaBackend.Describe $tab.Handle
        if (-not $now -or $now.Title -notmatch $tab.TitlePattern) { return }
        & $script:QaBackend.Sleep 200
    }
    Stop-QaInput "'$FileName' was sent Ctrl+W but is still shown; nothing more goes to it"
}

function Remove-QaLineEnd([string]$Text) { [regex]::Replace($Text, '(\r\n|\r|\n)\z', '') }

# Notepad reads back "`r" line ends and selects the line end with Shift+End; compare by lines.
function Get-QaLines([string]$Text) { (Remove-QaLineEnd $Text) -split "`r`n|`r|`n" }

function Write-QaFile([string]$Path, [string]$Text) {
    # UTF-8 with a byte order mark, which Windows PowerShell 5.1 and Notepad both read as UTF-8.
    $ErrorActionPreference = 'Stop'
    [IO.File]::WriteAllText($ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Path), $Text, (New-Object Text.UTF8Encoding($true)))
}

function Assert-QaScriptEncoding([string]$Path) {
    # Windows PowerShell 5.1 reads a script without a byte order mark in the ANSI code page: non-ASCII patterns then never match.
    $ErrorActionPreference = 'Stop'
    $bytes = [IO.File]::ReadAllBytes((Resolve-Path -LiteralPath $Path).ProviderPath)
    if ($bytes.Length -ge 3 -and $bytes[0] -eq 0xEF -and $bytes[1] -eq 0xBB -and $bytes[2] -eq 0xBF) { return }
    if ($bytes.Length -ge 2 -and (($bytes[0] -eq 0xFF -and $bytes[1] -eq 0xFE) -or ($bytes[0] -eq 0xFE -and $bytes[1] -eq 0xFF))) { return }
    foreach ($b in $bytes) { if ($b -gt 127) { Stop-QaInput "$Path has non-ASCII text and no byte order mark; save it as UTF-8 with BOM (Write-QaFile)"; return } }
}

function Assert-Qa($Condition, [string]$Message) {
    # A judged check: a step that fails one is recorded as "failed", not as a broken script.
    $ErrorActionPreference = 'Stop'
    if (-not $Condition) { throw "CHECK FAILED: $Message" }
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
    if ($Target.ProcessName -eq 'Notepad') { Stop-QaInput 'nothing in Notepad is clicked (a click can close a tab); bring it forward with its taskbar button'; return }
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
    [IO.File]::WriteAllText($temp, (@{ steps = $Run.Steps; waits = $Run.Waits; notes = [string[]]@($Run.Notes | Where-Object { $_ }) } | ConvertTo-Json -Depth 6), (New-Object Text.UTF8Encoding($false)))
    if ([IO.File]::Exists($path)) { [IO.File]::Replace($temp, $path, "$path.bak") } else { [IO.File]::Move($temp, $path) }
}

function Open-QaRun([string]$Directory) {
    # Holds the run for this process until Close-QaRun or the process ends, so that a driver still running is never taken over.
    $ErrorActionPreference = 'Stop'
    if ($MyInvocation.PSCommandPath) { Assert-QaScriptEncoding $MyInvocation.PSCommandPath }
    if (-not (Test-Path -LiteralPath $Directory)) { [void](New-Item -ItemType Directory -Path $Directory -Force) }
    $folder = (Resolve-Path -LiteralPath $Directory).Path
    try { $lock = [IO.File]::Open((Join-Path $folder 'run.lock'), 'OpenOrCreate', 'ReadWrite', 'None') }
    catch { Stop-QaInput 'another driver holds this run; stop it before starting again' }
    $run = [pscustomobject]@{ Directory = $folder; Steps = @{}; Waits = @{}; Notes = [string[]]@(); Lock = $lock }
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
                $run.Steps[$p.Name] = @{ status = $p.Value.status; attempt = [int]$p.Value.attempt; note = [string]$p.Value.note; started = [string]$p.Value.started; ended = [string]$p.Value.ended; freeMemoryMB = $p.Value.freeMemoryMB
                    history = [string[]]@($p.Value.history | Where-Object { $_ }); inputs = [int]$p.Value.inputs }
            }
            foreach ($p in @($saved.waits.PSObject.Properties)) { $run.Waits[$p.Name] = [string]$p.Value }
            $run.Notes = [string[]]@($saved.notes | Where-Object { $_ })
            foreach ($n in $run.Notes) { if (-not $script:QaNoteNames.ContainsKey($n)) { $script:QaNoteNames[$n] = $true } }
            if ($source -ne $path) { Save-QaRun $run }
        } elseif (Get-ChildItem -LiteralPath (Join-Path $folder 'steps') -ErrorAction SilentlyContinue) {
            Stop-QaInput "$folder has step evidence but no run state; look at it before running again"
        }
        $left = @($run.Steps.Keys | Where-Object { $run.Steps[$_].status -eq 'running' })
        foreach ($id in $left) {
            $run.Steps[$id].status = 'interrupted'
            $run.Steps[$id].note = "the session ended during attempt $($run.Steps[$id].attempt); found at $((& $script:QaBackend.Now).ToString('o'))"
            Add-QaStepHistory $run $id
        }
        if ($left.Count) { Save-QaRun $run; foreach ($id in $left) { Write-QaStepOutcome $run $id } }
    } catch { $run.Lock.Dispose(); throw }
    $run
}

function Add-QaStepHistory($Run, [string]$Id) {
    # One line per attempt that ended, kept in the run state.
    $step = $Run.Steps[$Id]
    $step.history = [string[]](@($step.history | Where-Object { $_ }) + "$($step.attempt) $($step.status) $($step.note)".TrimEnd())
}

function Write-QaStepOutcome($Run, [string]$Id) {
    # The same, in the attempt's own folder; written after the run state, so that a failed write cannot leave the step "running".
    $step = $Run.Steps[$Id]
    $folder = Join-Path $Run.Directory "steps\$Id\attempt-$($step.attempt)"
    if (Test-Path -LiteralPath $folder) { Write-QaFile (Join-Path $folder 'qa-step-outcome.txt') "$($step.status)`r`n$($step.note)`r`ninputs sent: $(if ($step.inputs -lt 0) { 'unknown' } else { $step.inputs })`r`n" }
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
    $history = [string[]]@()
    if ($Run.Steps.ContainsKey($Id)) { $history = [string[]]@($Run.Steps[$Id].history | Where-Object { $_ }) }
    $Run.Steps[$Id] = @{ status = 'running'; attempt = $attempt; note = ''; started = (& $script:QaBackend.Now).ToString('o'); ended = ''; freeMemoryMB = (& $script:QaBackend.FreeMemoryMB); history = $history; inputs = -1 }          # -1: not known (the step did not end)
    Save-QaRun $Run
    $folder
}

function Invoke-QaStep($Run, [string]$Id, [scriptblock]$Body, [switch]$Retry) {
    # Returns the step's status: 'done', or 'failed' / 'invalid' / 'absent' / 'error' for a step kept from before (the caller decides what may still run).
    # A failure in this call is thrown. What the body writes is shown, not returned.
    $ErrorActionPreference = 'Stop'
    $status = (Get-QaStepState $Run $Id).status
    if ($status -eq 'done') { Write-Host "step $Id is done already; not run again"; return 'done' }
    if ((@('failed', 'invalid', 'absent', 'error') -contains $status) -and -not $Retry) { Write-Host "step $Id is recorded as $status and kept; use -Retry for another attempt"; return $status }
    $folder = Start-QaStepRecord $Run $Id
    $sentBefore = $script:QaInputs
    try {
        & $Body $folder | Out-Host
        $Run.Steps[$Id].status = 'done'
    } catch {
        $Run.Steps[$Id].status = if ("$_" -like 'INVALID ATTEMPT: not found*') { 'absent' } elseif ("$_" -like 'INVALID ATTEMPT*') { 'invalid' } elseif ("$_" -like 'CHECK FAILED*') { 'failed' } else { 'error' }
        $Run.Steps[$Id].note = "$_"
        throw
    } finally {
        # not reached when the session is killed: the step then stays "running" and the next Open-QaRun marks it "interrupted"
        if ($Run.Steps[$Id].status -ne 'running') {
            $Run.Steps[$Id].ended = (& $script:QaBackend.Now).ToString('o'); $Run.Steps[$Id].inputs = $script:QaInputs - $sentBefore
            Add-QaStepHistory $Run $Id; Save-QaRun $Run; Write-QaStepOutcome $Run $Id
        }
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
