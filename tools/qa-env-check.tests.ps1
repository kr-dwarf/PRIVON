# Tests of the registration cleanup in tools\qa-env-check.ps1. The state file lives in a temporary folder and the only process that is
# ever stopped is one this test starts itself.
#   powershell -ExecutionPolicy Bypass -File tools\qa-env-check.tests.ps1
$ErrorActionPreference = 'Stop'
$script:failures = 0
$script:started = @()
$tool = Join-Path $PSScriptRoot 'qa-env-check.ps1'

function Test-Case([string]$Name, [scriptblock]$Body) {
    try { & $Body; Write-Host "ok    $Name" } catch { $script:failures++; Write-Host "FAIL  $Name -- $_" }
}
function Assert-That($Condition, [string]$Message) { if (-not $Condition) { throw $Message } }
function New-Sleeper {
    $p = Start-Process powershell.exe -ArgumentList '-NoProfile -Command Start-Sleep -Seconds 120' -PassThru -WindowStyle Hidden
    $script:started += $p
    Start-Sleep -Milliseconds 500
    $p
}
function New-Record($Process, [string]$StartUtc) {
    . $tool -DefineOnly
    $f = Facts $Process
    if ($StartUtc) { $f.StartUtc = $StartUtc }
    $f | Select-Object *, @{ n = 'Role'; e = { 'test' } }, @{ n = 'RegisteredUtc'; e = { (Get-Date).ToUniversalTime().ToString('o') } }
}
function New-GoneRecord {
    [pscustomobject]@{ Pid = 999999; StartUtc = '2026-01-01T00:00:00.0000000Z'; Session = 1; OwnerSid = 'S-1-5-21-0'; Name = 'gone'; Path = 'C:\gone.exe'; Role = 'test'; RegisteredUtc = '2026-01-01T00:00:00.0000000Z' }
}

try {
    # The script itself, with its state under a temporary folder. An elevated shell (a CI runner) is refused before the cleanup, so there this
    # only shows that nothing is written; the function tests below cover the cleanup on every machine.
    Test-Case '-Cleanup without -Execute writes nothing' {
        $local = Join-Path ([IO.Path]::GetTempPath()) ('qa-env-test-' + [Guid]::NewGuid().ToString('N'))
        $state = Join-Path $local 'QA-STATE-PRIVON'
        [void](New-Item -ItemType Directory -Path $state -Force)
        $file = Join-Path $state 'registered-processes.csv'
        New-GoneRecord | Export-Csv -NoTypeInformation -Encoding UTF8 -Path $file
        $before = (Get-FileHash -LiteralPath $file).Hash
        $stamp = (Get-Item -LiteralPath $file).LastWriteTimeUtc
        $saved = $env:LOCALAPPDATA
        try {
            $env:LOCALAPPDATA = $local
            $ErrorActionPreference = 'Continue'
            [void](& powershell.exe -NoProfile -ExecutionPolicy Bypass -File $tool -Cleanup 2>&1)
        } finally { $env:LOCALAPPDATA = $saved; $ErrorActionPreference = 'Stop' }
        Assert-That (Test-Path -LiteralPath $file) 'the state file is gone'
        Assert-That ((Get-FileHash -LiteralPath $file).Hash -eq $before -and (Get-Item -LiteralPath $file).LastWriteTimeUtc -eq $stamp) 'the state file was rewritten'
    }

    Test-Case 'a dry run keeps every record and stops nothing' {
        . $tool -DefineOnly
        $child = New-Sleeper
        $records = @((New-Record $child), (New-GoneRecord))
        $result = Invoke-QaCleanup -Records $records -Execute $false
        Assert-That ($result.Keep.Count -eq 2) "kept $($result.Keep.Count) of 2"
        Assert-That (-not $child.HasExited) 'the process was stopped'
    }

    Test-Case 'another process that now has a recorded pid is not stopped' {
        . $tool -DefineOnly
        $child = New-Sleeper
        $result = Invoke-QaCleanup -Records @(New-Record $child '2026-01-01T00:00:00.0000000Z') -Execute $true
        Assert-That (-not $child.HasExited) 'stopped'
        Assert-That ($result.Keep.Count -eq 1 -and ($result.Lines -join ' ') -match 'REFUSED') ($result.Lines -join ' | ')
    }

    Test-Case 'a process whose facts cannot be read is refused and said to be unreadable' {
        . $tool -DefineOnly
        $system = Get-Process -Id 4 -ErrorAction SilentlyContinue        # the System process: its start time and path are not readable
        Assert-That ($null -ne $system) 'no process 4'
        $record = New-GoneRecord; $record.Pid = 4
        $result = Invoke-QaCleanup -Records @($record) -Execute $false
        Assert-That ($result.Keep.Count -eq 1 -and ($result.Lines -join ' ') -match 'cannot be read') ($result.Lines -join ' | ')
    }

    Test-Case 'the registration file is written only with -Execute' {
        . $tool -DefineOnly
        $file = Join-Path ([IO.Path]::GetTempPath()) ('qa-env-reg-' + [Guid]::NewGuid().ToString('N') + '.csv')
        New-GoneRecord | Export-Csv -NoTypeInformation -Encoding UTF8 -Path $file
        $before = (Get-FileHash -LiteralPath $file).Hash
        Save-QaRegistry -Keep @() -Path $file -Execute $false
        Assert-That ((Test-Path -LiteralPath $file) -and (Get-FileHash -LiteralPath $file).Hash -eq $before) 'a dry run wrote'
        Save-QaRegistry -Keep @(New-GoneRecord) -Path $file -Execute $true
        Assert-That (@(Import-Csv $file).Count -eq 1) 'not written'
        Save-QaRegistry -Keep @() -Path $file -Execute $true
        Assert-That (-not (Test-Path -LiteralPath $file)) 'an empty registration was left'
    }

    # A stand-in for the process object shows what is done to it and in which order.
    function New-FakeProcess {
        $fake = New-Object psobject
        $fake | Add-Member -MemberType ScriptProperty -Name Handle -Value { [void]$script:log.Add('handle'); 1 }
        $fake | Add-Member -MemberType ScriptMethod -Name CloseMainWindow -Value { [void]$script:log.Add('close'); $false }
        $fake | Add-Member -MemberType ScriptMethod -Name WaitForExit -Value { param($ms) $script:log.Contains('kill') }
        $fake | Add-Member -MemberType ScriptMethod -Name Kill -Value { [void]$script:log.Add('kill') }
        $fake
    }
    function Invoke-FakeCleanup([string]$Name) {
        . $tool -DefineOnly
        $script:log = New-Object Collections.ArrayList
        $script:fake = New-FakeProcess
        $script:record = New-GoneRecord
        $script:record.Name = $Name; $script:record.Session = $mySession; $script:record.OwnerSid = $mySid
        function Get-Process { param($Id, $ErrorAction) [void]$script:log.Add('get'); $script:fake }
        function Stop-Process { [void]$script:log.Add('stop-by-pid') }
        function Facts($p) { [void]$script:log.Add('facts'); [pscustomobject]@{ Pid = 999999; StartUtc = $script:record.StartUtc; Session = $mySession; OwnerSid = $mySid; Name = $script:record.Name; Path = $script:record.Path } }
        Invoke-QaCleanup -Records @($script:record) -Execute $true
    }
    Test-Case 'the process is stopped through the object that was checked, its handle taken first' {
        $result = Invoke-FakeCleanup 'PRIVON'
        Assert-That (($script:log -join ',') -eq 'get,handle,facts,close,kill') ($script:log -join ',')
        Assert-That ($result.Keep.Count -eq 0) "kept $($result.Keep.Count)"
    }
    Test-Case 'Notepad, or any other kind of process QA does not start, is never stopped even when every fact matches' {
        foreach ($name in 'Notepad', 'explorer', 'chrome') {
            $result = Invoke-FakeCleanup $name
            Assert-That (($script:log -join ',') -notmatch 'close|kill') "${name}: $($script:log -join ',')"
            Assert-That ($result.Keep.Count -eq 1 -and ($result.Lines -join ' ') -match 'REFUSED') ($result.Lines -join ' | ')
        }
        . $tool -DefineOnly
        Assert-That ((Test-QaOwnProcessName 'PRIVON') -and (Test-QaOwnProcessName 'powershell') -and -not (Test-QaOwnProcessName 'Notepad')) 'the list is wrong'
    }

    Test-Case 'with -Execute a recorded process is really stopped' {
        . $tool -DefineOnly
        $child = New-Sleeper
        $result = Invoke-QaCleanup -Records @((New-Record $child), (New-GoneRecord)) -Execute $true
        Assert-That ($child.WaitForExit(15000)) 'still running'
        Assert-That ($result.Keep.Count -eq 0) "kept $($result.Keep.Count)"
    }
} finally {
    foreach ($p in $script:started) { try { if (-not $p.HasExited) { $p.Kill() } } catch {} }
}

if ($script:failures -gt 0) { Write-Host "$($script:failures) failed"; exit 1 }
Write-Host 'all passed'
exit 0
