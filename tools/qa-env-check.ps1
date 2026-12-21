<#
.SYNOPSIS
    QA environment report for the isolated QA account, plus registration and ownership-checked cleanup of the processes QA started.

.DESCRIPTION
    Not a test harness. MODES: (1) OBSERVE (default, no switch) is READ-ONLY. (2) -Cleanup alone is a DRY RUN that shows what it would stop.
    (3) -Register and -Cleanup -Execute CHANGE state (write the registration file / stop processes). The pid alone is never trusted.
    Observe mode is READ-ONLY: it reads Windows settings, service/process names and folder NAMES only. It never opens
    browser profiles, account files, master.key or any storage content and prints no secrets. UNKNOWN is reported as UNKNOWN, never as OFF.
    Run it at the start and at the end of a QA session and keep the output with the QA report.

      -Register -ProcessId <id> [-Role <text>]
          Records one process that QA itself started (PRIVON.exe or a background script): pid, start time, session, owner SID, name and
          executable path. Only a process of the CURRENT user in the CURRENT session, not this script's own process, can be registered.
      -Cleanup [-Execute]
          Without -Execute it only reports what it would do. With -Execute it stops ONLY registered processes, and only when every recorded fact still matches the live process (pid, start time, session id,
          owner SID, name, path). It never stops this script's own process or its ancestors, never another account's process, and never a
          process by name alone. It refuses to run from an elevated (administrator) session. A mismatch is reported as REFUSED and the record is kept.
          Unregistered PRIVON/QA processes are only listed. Storage folders are never touched.

      -PreservedBackup <name>[,<name>]
          Names of PRIVON_BACKUP_* folders kept on purpose from EARLIER rounds. Next to a PRIVON folder they get a one-line question
          instead of the interrupted-session warning; every other PRIVON_BACKUP_* folder still warns, and without a PRIVON folder the
          "original store is parked" note is shown for them too. Only an exact folder name is accepted.

    State file: %LOCALAPPDATA%\QA-STATE-PRIVON\registered-processes.csv
#>
[CmdletBinding()]
param([switch]$Register, [int]$ProcessId, [string]$Role = '', [switch]$Cleanup, [switch]$Execute, [string[]]$PreservedBackup = @())
$ErrorActionPreference = 'Continue'

$me = [Security.Principal.WindowsIdentity]::GetCurrent()
$mySid = $me.User.Value
$mySession = [Diagnostics.Process]::GetCurrentProcess().SessionId
$myPid = $PID
$stateDir = Join-Path $env:LOCALAPPDATA 'QA-STATE-PRIVON'
$stateFile = Join-Path $stateDir 'registered-processes.csv'

function IsElevated { ([Security.Principal.WindowsPrincipal]$me).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator) }
function OwnerSidOf([int]$id) {
    try {
        $cim = Get-CimInstance Win32_Process -Filter "ProcessId=$id" -ErrorAction Stop
        $r = Invoke-CimMethod -InputObject $cim -MethodName GetOwnerSid -ErrorAction Stop
        if ($r.ReturnValue -eq 0) { return $r.Sid }
    } catch { }
    return $null
}
function AncestorPids {
    $set = @{}; $cur = $myPid
    for ($i = 0; $i -lt 32; $i++) {
        $set[$cur] = $true
        $p = Get-CimInstance Win32_Process -Filter "ProcessId=$cur" -ErrorAction SilentlyContinue
        if (-not $p -or -not $p.ParentProcessId -or $p.ParentProcessId -eq $cur) { break }
        $cur = [int]$p.ParentProcessId
    }
    return $set
}
function Facts([System.Diagnostics.Process]$p) {
    [pscustomobject]@{
        Pid = $p.Id; StartUtc = $p.StartTime.ToUniversalTime().ToString('o'); Session = $p.SessionId
        OwnerSid = (OwnerSidOf $p.Id); Name = $p.ProcessName
        Path = $(try { $p.MainModule.FileName } catch { (Get-CimInstance Win32_Process -Filter "ProcessId=$($p.Id)" -ErrorAction SilentlyContinue).ExecutablePath })
    }
}

if ($Register) {
    if (IsElevated) { Write-Host 'REFUSED: run from a normal (non-administrator) session.' -ForegroundColor Red; exit 1 }
    if ($ProcessId -le 0) { Write-Host 'REFUSED: -ProcessId is required.' -ForegroundColor Red; exit 1 }
    if ((AncestorPids).ContainsKey($ProcessId)) { Write-Host 'REFUSED: that is this script or one of its parent processes.' -ForegroundColor Red; exit 1 }
    $proc = Get-Process -Id $ProcessId -ErrorAction SilentlyContinue
    if (-not $proc) { Write-Host "REFUSED: no process $ProcessId." -ForegroundColor Red; exit 1 }
    try { $f = Facts $proc } catch { Write-Host 'REFUSED: the process facts cannot be read (not a process of the current user).' -ForegroundColor Red; exit 1 }
    if ($f.OwnerSid -ne $mySid) { Write-Host 'REFUSED: the process is not owned by the current user (or its owner cannot be read).' -ForegroundColor Red; exit 1 }
    if ($f.Session -ne $mySession) { Write-Host 'REFUSED: the process is in another session.' -ForegroundColor Red; exit 1 }
    if (-not $f.Path) { Write-Host 'REFUSED: the executable path cannot be read.' -ForegroundColor Red; exit 1 }
    New-Item -ItemType Directory -Force -Path $stateDir | Out-Null
    $row = $f | Select-Object *, @{ n = 'Role'; e = { $Role } }, @{ n = 'RegisteredUtc'; e = { (Get-Date).ToUniversalTime().ToString('o') } }
    $existing = @(); if (Test-Path $stateFile) { $existing = @(Import-Csv $stateFile) }
    @($existing + $row) | Export-Csv -NoTypeInformation -Encoding UTF8 -Path $stateFile
    "registered: pid $($f.Pid) $($f.Name) started $($f.StartUtc) session $($f.Session) path $($f.Path)"
    exit 0
}

function Section([string]$t){ "`r`n== $t" }
Section 'Identity'
"user: $($me.Name)   sid: $mySid"
"elevated: $(IsElevated)"
"LOCALAPPDATA: $env:LOCALAPPDATA"
"time: $(Get-Date -Format 'yyyy-MM-ddTHH:mm:sszzz')"
$os = Get-CimInstance Win32_OperatingSystem -ErrorAction SilentlyContinue
if ($os) { "OS: $($os.Caption) build $($os.BuildNumber)" }
"interactive session id: $mySession"
try {
    $users = @(Get-CimInstance Win32_LogonSession -ErrorAction Stop | Where-Object { $_.LogonType -in 2, 10, 11 } | ForEach-Object { Get-CimAssociatedInstance -InputObject $_ -Association Win32_LoggedOnUser -ErrorAction SilentlyContinue } | ForEach-Object { $_.Domain + '\' + $_.Name } | Sort-Object -Unique)
    "interactive/remote logons present: $(if ($users.Count) { $users -join ', ' } else { 'none seen' })"
} catch { 'interactive logons: could not be listed -> UNKNOWN' }

Section 'C1-C3 Windows clipboard history / cloud sync / Win+V'
$cb = 'HKCU:\Software\Microsoft\Clipboard'
if (Test-Path $cb) {
    $p = Get-ItemProperty $cb
    "EnableClipboardHistory = $(if ($null -ne $p.EnableClipboardHistory) { $p.EnableClipboardHistory } else { '(not set)' })"
    "CloudClipboardAutomaticUpload = $(if ($null -ne $p.CloudClipboardAutomaticUpload) { $p.CloudClipboardAutomaticUpload } else { '(not set)' })"
} else { 'HKCU Clipboard key absent -> UNKNOWN from registry; confirm in Settings > System > Clipboard' }
try {
    [void][Windows.ApplicationModel.DataTransfer.Clipboard, Windows.ApplicationModel.DataTransfer, ContentType = WindowsRuntime]
    "Clipboard.IsHistoryEnabled() = $([Windows.ApplicationModel.DataTransfer.Clipboard]::IsHistoryEnabled())"
} catch { 'Clipboard.IsHistoryEnabled(): not available from this host -> UNKNOWN' }

Section 'C4-C7 Phone Link / mobile devices / Samsung Multi Control / Quick Share (presence only; presence is NOT proof of ON or OFF)'
Get-Process -ErrorAction SilentlyContinue | Where-Object { $_.ProcessName -match 'PhoneExperienceHost|YourPhone|Samsung|QuickShare|MultiControl' } | Select-Object ProcessName, Id | Sort-Object ProcessName | Format-Table -AutoSize | Out-String
Get-Service -ErrorAction SilentlyContinue | Where-Object { $_.DisplayName -match 'Samsung|Multi Control|Quick Share|Phone Link|Connected Devices' } | Select-Object Name, Status | Format-Table -AutoSize | Out-String
'Confirm the actual sharing toggles in each app UI and record them; this report cannot see them.'

Section 'C8 third-party clipboard managers / remote sharing (process names only)'
$c8 = Get-Process -ErrorAction SilentlyContinue | Where-Object { $_.ProcessName -match 'Ditto|CopyQ|ClipClip|Clipdiary|AnyDesk|TeamViewer|RustDesk|mstsc|MouseWithoutBorders|Parsec' } | Select-Object ProcessName, Id
if ($c8) { $c8 | Format-Table -AutoSize | Out-String } else { 'none seen' }

Section 'C9 browsers (process names only; profiles and account files are never opened)'
$br = Get-Process -ErrorAction SilentlyContinue | Where-Object { $_.ProcessName -match '^(chrome|msedge|firefox|brave)$' } | Group-Object ProcessName | ForEach-Object { "{0}: {1} process(es)" -f $_.Name, $_.Count }
if ($br) { $br } else { 'none running' }

Section 'PRIVON storage folders in this account (NAMES, times and item counts only)'
Get-ChildItem $env:LOCALAPPDATA -Directory -Filter 'PRIVON*' -ErrorAction SilentlyContinue | ForEach-Object {
    "{0}  items={1}  lastwrite={2}" -f $_.Name, @(Get-ChildItem $_.FullName -Force -ErrorAction SilentlyContinue).Count, $_.LastWriteTime.ToString('yyyy-MM-dd HH:mm')
}
$names = @(Get-ChildItem $env:LOCALAPPDATA -Directory -Filter 'PRIVON*' -ErrorAction SilentlyContinue | Select-Object -ExpandProperty Name)
$kept = @($PreservedBackup | ForEach-Object { $_ -split ',' } | ForEach-Object { $_.Trim() } | Where-Object { $_ })
foreach ($k in $kept) { if ($names -notcontains $k -or $k -notlike 'PRIVON_BACKUP_*') { "-PreservedBackup name is not a PRIVON_BACKUP_* folder here, ignored: $k" } }
$allBak = @($names | Where-Object { $_ -like 'PRIVON_BACKUP_*' })
$unknownBak = @($allBak | Where-Object { $kept -notcontains $_ })
if ($names -contains 'PRIVON') {
    if ($unknownBak.Count -gt 0) { 'WARNING: a PRIVON_BACKUP_* folder exists AND a PRIVON folder exists -> a previous QA session may have been interrupted. Do not run PRIVON; follow docs/qa-environment.md "Interrupted session".' }
    foreach ($b in @($allBak | Where-Object { $kept -contains $_ })) { "NOTE: preserved backup $b exists next to a PRIVON folder. You named it as kept from an earlier round; if it belongs to THIS round, stop and follow docs/qa-environment.md `"Interrupted session`"." }
}
elseif ($allBak.Count -gt 0) { 'NOTE: PRIVON_BACKUP_* exists and no PRIVON folder: the original store is parked; restore it before ending QA.' }

Section 'PRIVON / QA processes'
$registered = @(); if (Test-Path $stateFile) { $registered = @(Import-Csv $stateFile) }
"registered processes: $($registered.Count)"
foreach ($r in $registered) { "  registered pid $($r.Pid) $($r.Name) role='$($r.Role)' started $($r.StartUtc)" }
$regPids = @($registered | ForEach-Object { [int]$_.Pid })
$unreg = @(Get-Process -ErrorAction SilentlyContinue | Where-Object { $_.ProcessName -match '^(PRIVON|Privon\.App)$' -and $regPids -notcontains $_.Id })
foreach ($u in $unreg) { "  UNREGISTERED PRIVON process pid $($u.Id) (listed only; it is not stopped by -Cleanup; close it from the tray or register it first)" }

if ($Cleanup) {
    Section 'CLEANUP (registered processes only, ownership-checked)'
    if (IsElevated) { Write-Host 'REFUSED: -Cleanup does not run from an administrator session.' -ForegroundColor Red; exit 1 }
    $anc = AncestorPids
    $keep = @()
    foreach ($r in $registered) {
        $id = [int]$r.Pid
        $why = $null
        if ($anc.ContainsKey($id)) { $why = 'it is this script or one of its parents' }
        $proc = Get-Process -Id $id -ErrorAction SilentlyContinue
        if (-not $why -and -not $proc) { "pid ${id}: already gone (record dropped)"; continue }
        if (-not $why) {
            $f = Facts $proc
            if ($f.StartUtc -ne $r.StartUtc) { $why = 'start time differs (the pid was reused)' }
            elseif ([string]$f.Session -ne [string]$r.Session -or $f.Session -ne $mySession) { $why = 'session differs' }
            elseif ($f.OwnerSid -ne $r.OwnerSid -or $f.OwnerSid -ne $mySid) { $why = 'owner differs or cannot be read' }
            elseif ($f.Name -ne $r.Name) { $why = 'process name differs' }
            elseif ($f.Path -ne $r.Path) { $why = 'executable path differs' }
        }
        if ($why) { "REFUSED pid ${id} $($r.Name): $why (record kept)"; $keep += $r; continue }
        if (-not $Execute) { "DRY RUN: would stop pid ${id} $($r.Name) role='$($r.Role)' (all recorded facts match); re-run with -Execute to stop it"; $keep += $r; continue }
        "stopping pid ${id} $($r.Name) role='$($r.Role)'"
        [void]$proc.CloseMainWindow(); if (-not $proc.WaitForExit(5000)) { Stop-Process -Id $id -ErrorAction SilentlyContinue }
    }
    if ($keep.Count -gt 0) { $keep | Export-Csv -NoTypeInformation -Encoding UTF8 -Path $stateFile } elseif (Test-Path $stateFile) { Remove-Item $stateFile -Force }
    'cleanup done (storage folders were NOT touched; restore them by hand per docs/qa-environment.md)'
}
