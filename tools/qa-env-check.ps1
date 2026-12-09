<#
.SYNOPSIS
    Read-only QA environment report for the isolated QA account (identity, C1-C9 sharing paths, PRIVON storage folders, leftover processes).
    With -Cleanup it also stops PRIVON.exe and the background scripts that QA registered in the pid file.

.DESCRIPTION
    Not a test harness. It reads Windows settings, service/process names and folder NAMES only. It never opens browser profiles,
    account files, master.key or any storage content, and it prints no secrets. UNKNOWN is reported as UNKNOWN, never as OFF.
    Save the output with the QA report. Run it at the start of a QA session and again at the end.

    Background scripts started by QA must record their process id in  $env:LOCALAPPDATA\PRIVON_QA_STATE\qa-pids.txt  (one id per line)
    so that -Cleanup can stop them after an interrupted session.
#>
[CmdletBinding()]
param([switch]$Cleanup)
$ErrorActionPreference = 'Continue'

function Section([string]$t){ "`r`n== $t" }
Section 'Identity'
"user: $([Security.Principal.WindowsIdentity]::GetCurrent().Name)"
"LOCALAPPDATA: $env:LOCALAPPDATA"
"time: $(Get-Date -Format 'yyyy-MM-ddTHH:mm:sszzz')"
$os = Get-CimInstance Win32_OperatingSystem -ErrorAction SilentlyContinue
if ($os) { "OS: $($os.Caption) build $($os.BuildNumber)" }
"interactive session id: $([Diagnostics.Process]::GetCurrentProcess().SessionId)"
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
$bak = @($names | Where-Object { $_ -like 'PRIVON_BACKUP_*' })
if ($bak.Count -gt 0 -and $names -contains 'PRIVON') { 'WARNING: a PRIVON_BACKUP_* folder exists AND a PRIVON folder exists -> a previous QA session may have been interrupted. Do not run PRIVON; follow docs/qa-environment.md "Interrupted session".' }
elseif ($bak.Count -gt 0) { 'NOTE: PRIVON_BACKUP_* exists and no PRIVON folder: the original store is parked; restore it before ending QA.' }

Section 'PRIVON and leftover QA processes'
Get-Process -ErrorAction SilentlyContinue | Where-Object { $_.ProcessName -match '^(PRIVON|Privon\.App)$' } | Select-Object ProcessName, Id | Format-Table -AutoSize | Out-String
$pidFile = Join-Path $env:LOCALAPPDATA 'PRIVON_QA_STATE\qa-pids.txt'
if (Test-Path $pidFile) { "registered QA background pids: $((Get-Content $pidFile) -join ', ')" } else { 'no registered QA background pids' }

if ($Cleanup) {
    Section 'CLEANUP'
    Get-Process -ErrorAction SilentlyContinue | Where-Object { $_.ProcessName -match '^(PRIVON|Privon\.App)$' } | ForEach-Object { "stopping $($_.ProcessName) $($_.Id)"; Stop-Process -Id $_.Id -Force -ErrorAction SilentlyContinue }
    if (Test-Path $pidFile) {
        foreach ($id in (Get-Content $pidFile | Where-Object { $_ -match '^\d+$' })) {
            $proc = Get-Process -Id ([int]$id) -ErrorAction SilentlyContinue
            if ($proc -and $proc.ProcessName -match '^(powershell|pwsh|dotnet|cmd)$') { "stopping registered $($proc.ProcessName) $id"; Stop-Process -Id $proc.Id -Force -ErrorAction SilentlyContinue }
        }
        Remove-Item $pidFile -Force
    }
    'cleanup done (storage folders were NOT touched; restore them by hand per docs/qa-environment.md)'
}
