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

    Test-Case 'with -Execute the recorded process is stopped, through the handle that was checked' {
        . $tool -DefineOnly
        $child = New-Sleeper
        $result = Invoke-QaCleanup -Records @((New-Record $child), (New-GoneRecord)) -Execute $true
        Assert-That ($child.WaitForExit(15000)) 'still running'
        Assert-That ($result.Keep.Count -eq 0) "kept $($result.Keep.Count)"
        $text = Get-Content -LiteralPath $tool -Raw
        Assert-That ($text -notmatch 'Stop-Process') 'a process is still stopped by its number'
    }
} finally {
    foreach ($p in $script:started) { try { if (-not $p.HasExited) { $p.Kill() } } catch {} }
}

if ($script:failures -gt 0) { Write-Host "$($script:failures) failed"; exit 1 }
Write-Host 'all passed'
exit 0
