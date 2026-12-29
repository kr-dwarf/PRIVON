<#
.SYNOPSIS
    QA environment report for the isolated QA account, plus registration and ownership-checked cleanup of the processes QA started.

.DESCRIPTION
    Not a test harness. MODES: (1) OBSERVE (default, no switch) is READ-ONLY. (2) -Cleanup alone is a DRY RUN that shows what it would stop.
    (3) -Register and -Cleanup -Execute CHANGE state (write the registration file / stop processes). The pid alone is never trusted.
    (4) -VerifyView writes two temporary markers and removes them again (see below).

    EXECUTION CONTEXT. A shell started from an app that is installed as a Windows package (MSIX) can see a registry and an %LOCALAPPDATA% that are not the
    ones Windows uses, so PRIVON started from it does not write where Windows reads. A packaged process among this script's parents makes observe mode exit 3
    and -Register refuse. -VerifyView additionally checks the view itself: it writes a marker key under HKCU and a marker file under %LOCALAPPDATA%, asks a
    process started by Windows Management Instrumentation (outside any package) whether it sees them, and removes them. Exit 0 only when it does, else 3.
    Run it first, from the shell QA will use, before anything that touches PRIVON's storage, AutoStart or a target app.
    Observe mode is READ-ONLY: it reads Windows settings, service/process names and folder NAMES only. It never opens
    browser profiles, account files, master.key or any storage content and prints no secrets. UNKNOWN is reported as UNKNOWN, never as OFF.
    Run it at the start and at the end of a QA session and keep the output with the QA report.

      -Register -ProcessId <id> [-Role <text>]
          Only the kinds of process QA itself starts: PRIVON.exe and its own script hosts (powershell, pwsh, cmd). Notepad and
          other applications are refused here and by -Cleanup, whatever the record says: they may hold someone's documents.
          Records one process that QA itself started (PRIVON.exe or a background script): pid, start time, session, owner SID, name and
          executable path. Only a process of the CURRENT user in the CURRENT session, not this script's own process, can be registered.
      -Cleanup [-Execute]
          Without -Execute it only reports what it would do and writes nothing: the registration file is left exactly as it is. With -Execute it stops ONLY registered processes, and only when every recorded fact still matches the live process (pid, start time, session id,
          owner SID, name, path). It never stops this script's own process or its ancestors, never another account's process, and never a
          process by name alone. It refuses to run from an elevated (administrator) session. A mismatch is reported as REFUSED and the record is kept.
          A handle to the process is taken first and the process is stopped through it, so a pid that is reused meanwhile is not touched.
          Unregistered PRIVON/QA processes are only listed. Storage folders are never touched.

      -PreservedBackup <name>[,<name>]
          Names of PRIVON_BACKUP_* folders kept on purpose from EARLIER rounds. Next to a PRIVON folder they get a one-line question
          instead of the interrupted-session warning; every other PRIVON_BACKUP_* folder still warns, and without a PRIVON folder the
          "original store is parked" note is shown for them too. Only an exact folder name is accepted.

    State file: %LOCALAPPDATA%\QA-STATE-PRIVON\registered-processes.csv
#>
[CmdletBinding()]
param([switch]$Register, [int]$ProcessId, [string]$Role = '', [switch]$Cleanup, [switch]$Execute, [switch]$VerifyView, [string[]]$PreservedBackup = @(),
    [switch]$DefineOnly)        # for tools\qa-env-check.tests.ps1: define the functions and stop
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
    $started = $p.StartTime        # $null when the process cannot be read
    [pscustomobject]@{
        Pid = $p.Id; StartUtc = $(if ($started) { $started.ToUniversalTime().ToString('o') }); Session = $p.SessionId
        OwnerSid = (OwnerSidOf $p.Id); Name = $p.ProcessName
        Path = $(try { $p.MainModule.FileName } catch { (Get-CimInstance Win32_Process -Filter "ProcessId=$($p.Id)" -ErrorAction SilentlyContinue).ExecutablePath })
    }
}

function Get-PackageName([int]$id) {
    if (-not ('QaContext.Native' -as [type])) {
        Add-Type -Namespace QaContext -Name Native -MemberDefinition '[DllImport("kernel32.dll", CharSet = CharSet.Unicode)] public static extern int GetPackageFullName(System.IntPtr process, ref int length, System.Text.StringBuilder name);'
    }
    try {
        $length = 256; $name = New-Object System.Text.StringBuilder 256
        $code = [QaContext.Native]::GetPackageFullName((Get-Process -Id $id -ErrorAction Stop).Handle, [ref]$length, $name)
    } catch { return '(unreadable)' }
    if ($code -eq 0) { return $name.ToString() }
    if ($code -eq 15700) { return '' }        # APPMODEL_ERROR_NO_PACKAGE
    return '(unreadable)'
}
# This process and its parents, nearest first. A parent that started after its child is a reused pid, not a parent.
function Get-ContextChain([int]$start) {
    $id = $start; $childStarted = $null
    for ($i = 0; $i -lt 32 -and $id; $i++) {
        $p = Get-CimInstance Win32_Process -Filter "ProcessId=$id" -ErrorAction SilentlyContinue
        if (-not $p -or ($childStarted -and $p.CreationDate -gt $childStarted)) { break }
        [pscustomobject]@{ Pid = [int]$p.ProcessId; Name = $p.Name; Package = (Get-PackageName ([int]$p.ProcessId)) }
        $childStarted = $p.CreationDate
        $id = if ($p.ParentProcessId -eq $p.ProcessId) { 0 } else { [int]$p.ParentProcessId }
    }
}
# '' when no parent is packaged; otherwise the reason this shell must not be used.
function Get-ContextProblem($chain) {
    $packaged = @($chain | Where-Object { $_.Package })
    if ($packaged.Count -eq 0) { return '' }
    $first = $packaged[0]
    return "a parent process is packaged or cannot be read: pid $($first.Pid) $($first.Name) package=$($first.Package)"
}
# Asks a process outside any package whether it sees a marker this shell just wrote. $keyRoot is an HKCU path and $fileRoot a folder; both markers are removed.
function Test-OutsideView([string]$keyRoot, [string]$fileRoot, [string]$replyDir = $env:PUBLIC) {
    $token = [guid]::NewGuid().ToString('N')
    $key = Join-Path $keyRoot $token
    $file = Join-Path $fileRoot "view-$token.txt"
    $reply = Join-Path $replyDir "privon-view-$token.txt"
    $hadKeyRoot = Test-Path -LiteralPath $keyRoot
    $hadFileRoot = Test-Path -LiteralPath $fileRoot
    try {
        New-Item -Path $key -Force -ErrorAction Stop | Out-Null
        New-Item -ItemType Directory -Force -Path $fileRoot -ErrorAction Stop | Out-Null
        Set-Content -LiteralPath $file -Value $token -ErrorAction Stop
        $q = { param($v) $v.Replace("'", "''") }
        $script = "`$a = Test-Path -LiteralPath '$(& $q $key)'; `$b = Test-Path -LiteralPath '$(& $q $file)'; " +
                  "Set-Content -LiteralPath '$(& $q $reply)' -Encoding UTF8 -Value @([Security.Principal.WindowsIdentity]::GetCurrent().User.Value, (Get-Process -Id `$PID).SessionId, `$a, `$b)"
        $encoded = [Convert]::ToBase64String([Text.Encoding]::Unicode.GetBytes($script))
        $made = Invoke-CimMethod -ClassName Win32_Process -MethodName Create -ErrorAction Stop -Arguments @{
            CommandLine = "powershell.exe -NoProfile -NonInteractive -WindowStyle Hidden -EncodedCommand $encoded" }
        if ($made.ReturnValue -ne 0) { return "UNVERIFIED: the outside process could not be started (code $($made.ReturnValue))" }
        $lines = @()
        for ($i = 0; $i -lt 120 -and $lines.Count -lt 4; $i++) {
            Start-Sleep -Milliseconds 250
            if (Test-Path -LiteralPath $reply) { $lines = @(Get-Content -LiteralPath $reply -ErrorAction SilentlyContinue) }
        }
        if ($lines.Count -lt 4) { return 'UNVERIFIED: the outside process did not answer' }
        if ($lines[0] -ne [Security.Principal.WindowsIdentity]::GetCurrent().User.Value) { return 'UNVERIFIED: the outside process runs as another user' }
        if ([int]$lines[1] -ne (Get-Process -Id $PID).SessionId) { return 'UNVERIFIED: the outside process runs in another session' }
        if ($lines[2] -ne 'True' -or $lines[3] -ne 'True') { return "NOT THE WINDOWS VIEW: outside, registry marker visible=$($lines[2]), file marker visible=$($lines[3])" }
        return 'OK'
    }
    catch { return "UNVERIFIED: $($_.Exception.Message)" }
    finally {
        Remove-Item -LiteralPath $key -Recurse -Force -ErrorAction SilentlyContinue
        Remove-Item -LiteralPath $file, $reply -Force -ErrorAction SilentlyContinue
        if (-not $hadKeyRoot -and (Test-Path -LiteralPath $keyRoot) -and -not (Get-ChildItem -LiteralPath $keyRoot)) { Remove-Item -LiteralPath $keyRoot -Force -ErrorAction SilentlyContinue }
        if (-not $hadFileRoot -and (Test-Path -LiteralPath $fileRoot) -and -not (Get-ChildItem -LiteralPath $fileRoot -Force)) { Remove-Item -LiteralPath $fileRoot -Force -ErrorAction SilentlyContinue }
    }
}

# Other Windows sessions, from the process list: a standard user sees every process's session id, but Win32_LogonSession shows only the caller's own logons.
# A session with a desktop shell is signed in (also when it was only switched away from).
function Get-SessionReport($processes, [int]$mine) {
    if (@($processes | Where-Object { $_.SessionId -eq $mine }).Count -eq 0) { 'other sessions: the process list could not be read -> UNKNOWN'; return }
    $others = @($processes | Where-Object { $_.SessionId -ne 0 -and $_.SessionId -ne $mine } | Group-Object SessionId | Sort-Object { [int]$_.Name })
    if ($others.Count -eq 0) { 'other sessions: none'; return }
    foreach ($g in $others) {
        if (@($g.Group | Where-Object { $_.ProcessName -eq 'explorer' }).Count -gt 0) {
            "WARNING: another account or session is signed in (session $($g.Name), desktop shell running). Record it, and sign it out before clipboard tests if possible."
        } else { "NOTE: session $($g.Name) exists without a desktop shell (sign-in screen, or UNKNOWN)" }
    }
}

function Test-QaOwnProcessName([string]$Name) { @('PRIVON', 'Privon.App', 'powershell', 'pwsh', 'cmd') -contains $Name }

function Save-QaRegistry($Keep, [string]$Path, [bool]$Execute) {
    if (-not $Execute) { return }
    if (@($Keep).Count -gt 0) { @($Keep) | Export-Csv -NoTypeInformation -Encoding UTF8 -Path $Path } elseif (Test-Path -LiteralPath $Path) { Remove-Item -LiteralPath $Path -Force }
}

# Keep: the records that stay registered. Lines: what is reported. Without -Execute nothing is stopped and every record stays.
function Invoke-QaCleanup($Records, [bool]$Execute) {
    $anc = AncestorPids
    $keep = @(); $lines = @()
    foreach ($r in @($Records)) {
        $id = [int]$r.Pid
        $why = $null; $handle = $null; $f = $null
        if ($anc.ContainsKey($id)) { $why = 'it is this script or one of its parents' }
        $proc = Get-Process -Id $id -ErrorAction SilentlyContinue
        if (-not $why -and -not $proc) {
            if ($Execute) { $lines += "pid ${id}: already gone (record dropped)" } else { $lines += "DRY RUN: pid ${id} is gone; -Execute would drop its record"; $keep += $r }
            continue
        }
        if (-not $why) {
            # The handle is taken first: the checks and the stop are then about one process, and its pid cannot be given to another meanwhile.
            $handle = $proc.Handle
            $f = if ($handle) { Facts $proc }
            if (-not $f -or -not $f.StartUtc -or -not $f.Path) { $why = 'the process cannot be read (it may belong to someone else, or the pid was reused)' }
            elseif ($f.StartUtc -ne $r.StartUtc) { $why = 'start time differs (the pid was reused)' }
            elseif ([string]$f.Session -ne [string]$r.Session -or $f.Session -ne $mySession) { $why = 'session differs' }
            elseif ($f.OwnerSid -ne $r.OwnerSid -or $f.OwnerSid -ne $mySid) { $why = 'owner differs or cannot be read' }
            elseif ($f.Name -ne $r.Name) { $why = 'process name differs' }
            elseif ($f.Path -ne $r.Path) { $why = 'executable path differs' }
            elseif (-not (Test-QaOwnProcessName $f.Name)) { $why = 'QA does not stop this kind of process; close it yourself' }
        }
        if ($why) { $lines += "REFUSED pid ${id} $($r.Name): $why (record kept)"; $keep += $r; continue }
        if (-not $Execute) { $lines += "DRY RUN: would stop pid ${id} $($r.Name) role='$($r.Role)' (all recorded facts match); re-run with -Execute to stop it"; $keep += $r; continue }
        $lines += "stopping pid ${id} $($r.Name) role='$($r.Role)'"
        try { [void]$proc.CloseMainWindow(); if (-not $proc.WaitForExit(5000)) { $proc.Kill() } } catch { }
        if (-not $proc.WaitForExit(5000)) { $lines += "STILL RUNNING pid ${id} $($r.Name) (record kept)"; $keep += $r }
    }
    [pscustomobject]@{ Keep = @($keep); Lines = @($lines) }
}

if ($DefineOnly) { return }

$chain = @(Get-ContextChain $myPid)
$contextProblem = Get-ContextProblem $chain

if ($VerifyView) {
    $chain | ForEach-Object { "pid $($_.Pid)  $($_.Name)  package=$(if ($_.Package) { $_.Package } else { '(none)' })" }
    if ($contextProblem) { Write-Host "VIEW: NOT THE WINDOWS VIEW ($contextProblem). Start QA from Windows PowerShell opened from the Start menu." -ForegroundColor Red; exit 3 }
    $result = Test-OutsideView 'HKCU:\Software\PRIVON-QA-View' $stateDir
    "user: $($me.Name)   sid: $mySid   session: $mySession"
    if ($result -ne 'OK') { Write-Host "VIEW: $result" -ForegroundColor Red; exit 3 }
    'VIEW: OK (a process outside any package sees what this shell writes)'
    exit 0
}

if ($Register) {
    if ($contextProblem) { Write-Host "REFUSED: $contextProblem" -ForegroundColor Red; exit 3 }
    if (IsElevated) { Write-Host 'REFUSED: run from a normal (non-administrator) session.' -ForegroundColor Red; exit 1 }
    if ($ProcessId -le 0) { Write-Host 'REFUSED: -ProcessId is required.' -ForegroundColor Red; exit 1 }
    if ((AncestorPids).ContainsKey($ProcessId)) { Write-Host 'REFUSED: that is this script or one of its parent processes.' -ForegroundColor Red; exit 1 }
    $proc = Get-Process -Id $ProcessId -ErrorAction SilentlyContinue
    if (-not $proc) { Write-Host "REFUSED: no process $ProcessId." -ForegroundColor Red; exit 1 }
    if (-not (Test-QaOwnProcessName $proc.ProcessName)) { Write-Host "REFUSED: '$($proc.ProcessName)' is not a kind of process QA starts (PRIVON, powershell, pwsh, cmd)." -ForegroundColor Red; exit 1 }
    try { $f = Facts $proc } catch { Write-Host 'REFUSED: the process facts cannot be read (not a process of the current user).' -ForegroundColor Red; exit 1 }
    if ($f.OwnerSid -ne $mySid) { Write-Host 'REFUSED: the process is not owned by the current user (or its owner cannot be read).' -ForegroundColor Red; exit 1 }
    if ($f.Session -ne $mySession) { Write-Host 'REFUSED: the process is in another session.' -ForegroundColor Red; exit 1 }
    if (-not $f.StartUtc -or -not $f.Path) { Write-Host 'REFUSED: the start time or the executable path cannot be read.' -ForegroundColor Red; exit 1 }
    New-Item -ItemType Directory -Force -Path $stateDir | Out-Null
    $row = $f | Select-Object *, @{ n = 'Role'; e = { $Role } }, @{ n = 'RegisteredUtc'; e = { (Get-Date).ToUniversalTime().ToString('o') } }
    $existing = @(); if (Test-Path $stateFile) { $existing = @(Import-Csv $stateFile) }
    @($existing + $row) | Export-Csv -NoTypeInformation -Encoding UTF8 -Path $stateFile
    "registered: pid $($f.Pid) $($f.Name) started $($f.StartUtc) session $($f.Session) path $($f.Path)"
    exit 0
}

function Section([string]$t){ "`r`n== $t" }
Section 'Execution context'
$chain | ForEach-Object { "pid $($_.Pid)  $($_.Name)  package=$(if ($_.Package) { $_.Package } else { '(none)' })" }
if ($contextProblem) { "STOP: $contextProblem. What this report shows for the registry and %LOCALAPPDATA% may not be what Windows uses. Start QA from Windows PowerShell opened from the Start menu." }
else { 'no packaged parent (run -VerifyView to check the view itself)' }
Section 'Identity'
"user: $($me.Name)   sid: $mySid"
"elevated: $(IsElevated)"
"LOCALAPPDATA: $env:LOCALAPPDATA"
"time: $(Get-Date -Format 'yyyy-MM-ddTHH:mm:sszzz')"
$os = Get-CimInstance Win32_OperatingSystem -ErrorAction SilentlyContinue
if ($os) { "OS: $($os.Caption) build $($os.BuildNumber)" }
"interactive session id: $mySession"
$processes = @(Get-Process -ErrorAction SilentlyContinue | Select-Object ProcessName, SessionId)
Get-SessionReport $processes $mySession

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
# C3: what Win+V would show. Only the status and, when history is on, the NUMBER of entries are read -- never an entry.
try {
    Add-Type -AssemblyName System.Runtime.WindowsRuntime
    $asTask = @([System.WindowsRuntimeSystemExtensions].GetMethods() | Where-Object { $_.Name -eq 'AsTask' -and $_.GetParameters().Count -eq 1 -and $_.GetParameters()[0].ParameterType.Name -eq 'IAsyncOperation`1' })[0]
    $task = $asTask.MakeGenericMethod([Windows.ApplicationModel.DataTransfer.ClipboardHistoryItemsResult]).Invoke($null, @([Windows.ApplicationModel.DataTransfer.Clipboard]::GetHistoryItemsAsync()))
    if (-not $task.Wait(5000)) { 'C3 history entries: no answer -> UNKNOWN' }
    elseif ($task.Result.Status -eq 'ClipboardHistoryDisabled') { 'C3 history entries: history is disabled, nothing accumulates' }
    elseif ($task.Result.Status -eq 'Success') { "C3 history entries: $($task.Result.Items.Count) (count only)" }
    else { "C3 history entries: $($task.Result.Status) -> UNKNOWN" }
} catch { 'C3 history entries: not available from this host -> UNKNOWN' }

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
    $result = Invoke-QaCleanup -Records $registered -Execute $Execute.IsPresent
    $result.Lines
    if (-not $Execute) { 'DRY RUN: nothing was stopped and nothing was written' }
    else {
        Save-QaRegistry -Keep $result.Keep -Path $stateFile -Execute $true
        'cleanup done (storage folders were NOT touched; restore them by hand per docs/qa-environment.md)'
    }
}
if ($contextProblem) { exit 3 }
