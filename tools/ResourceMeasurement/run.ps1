# Idle memory and CPU of two packaged PRIVON.exe builds on the same machine, alternating between them (0.6.1 B3).
#
# It starts the real PRIVON (clipboard monitor, hooks, tray) and deletes PRIVON's local data folder before each start, so it runs ONLY on a disposable CI runner.
# A runner has no GPU and no user session like a desktop's: the numbers compare the two builds with each other; they are not what a user's machine shows.
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$BaselineExe,
    [Parameter(Mandatory)][string]$HeadExe,
    [Parameter(Mandatory)][string]$Report,
    [int]$Rounds = 5,
    [int]$SettleSeconds = 30,
    [int]$IdleSeconds = 60
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

if ($env:GITHUB_ACTIONS -ne 'true') {
    Write-Host 'REFUSED: this starts the real PRIVON and deletes its local data, so it runs only on a disposable CI runner.'
    exit 3
}

$data = Join-Path $env:LOCALAPPDATA 'Privon'
$builds = @{ baseline = (Resolve-Path -LiteralPath $BaselineExe).Path; head = (Resolve-Path -LiteralPath $HeadExe).Path }

function Get-Sample([System.Diagnostics.Process]$Process) {
    $Process.Refresh()
    if ($Process.HasExited) { throw "PRIVON exited by itself with code $($Process.ExitCode)." }
    $perf = Get-CimInstance -ClassName Win32_PerfFormattedData_PerfProc_Process -Filter "IDProcess=$($Process.Id)" -Property WorkingSetPrivate
    [ordered]@{
        privateWorkingSetMB = [math]::Round($perf.WorkingSetPrivate / 1MB, 1)   # what Task Manager calls "Memory"
        workingSetMB        = [math]::Round($Process.WorkingSet64 / 1MB, 1)
        privateBytesMB      = [math]::Round($Process.PrivateMemorySize64 / 1MB, 1)
        threads             = $Process.Threads.Count
        handles             = $Process.HandleCount
    }
}

$runs = [System.Collections.Generic.List[object]]::new()
foreach ($round in 1..$Rounds) {
    $order = if ($round % 2) { 'baseline', 'head' } else { 'head', 'baseline' }
    foreach ($label in $order) {
        if (Test-Path -LiteralPath $data) { Remove-Item -LiteralPath $data -Recurse -Force }
        $process = Start-Process -FilePath $builds[$label] -PassThru
        try {
            Start-Sleep -Seconds $SettleSeconds
            $atStart = Get-Sample $process

            # A first start opens the Settings window; a user's PRIVON sits in the tray, so the window is closed before the idle measurement.
            $window = $process.MainWindowHandle -ne [IntPtr]::Zero
            if ($window) { [void]$process.CloseMainWindow(); Start-Sleep -Seconds 10 }

            $process.Refresh()
            $cpuBefore = $process.TotalProcessorTime
            $watch = [System.Diagnostics.Stopwatch]::StartNew()
            Start-Sleep -Seconds $IdleSeconds
            $idle = Get-Sample $process
            $cpu = ($process.TotalProcessorTime - $cpuBefore).TotalSeconds / $watch.Elapsed.TotalSeconds * 100

            $runs.Add([pscustomobject]@{
                    round = $round; build = $label; closedWindow = $window
                    withWindow = $atStart; idle = $idle
                    idleCpuPercentOfOneCore = [math]::Round($cpu, 3)
                    idleCpuPercentOfMachine = [math]::Round($cpu / [Environment]::ProcessorCount, 3)
                    modules = @($process.Modules | ForEach-Object { $_.ModuleName.ToLowerInvariant() } | Sort-Object -Unique)
                })
            Write-Host ('round {0} {1,-8} private WS {2,7} MB  private bytes {3,7} MB  threads {4,3}  handles {5,4}  idle CPU {6} %% of one core' -f `
                    $round, $label, $idle.privateWorkingSetMB, $idle.privateBytesMB, $idle.threads, $idle.handles, $runs[-1].idleCpuPercentOfOneCore)
        }
        finally {
            if (-not $process.HasExited) { $process.Kill(); [void]$process.WaitForExit(30000) }   # only the process this script started
        }
    }
}

function Get-Median($Values) {
    $sorted = @($Values | Sort-Object)
    $middle = [int][math]::Floor($sorted.Count / 2)
    if ($sorted.Count % 2) { $sorted[$middle] } else { [math]::Round(($sorted[$middle - 1] + $sorted[$middle]) / 2, 3) }
}

$summary = [ordered]@{}
foreach ($label in 'baseline', 'head') {
    $mine = @($runs | Where-Object build -EQ $label)
    $entry = [ordered]@{ runs = $mine.Count }
    foreach ($name in 'privateWorkingSetMB', 'workingSetMB', 'privateBytesMB', 'threads', 'handles') {
        $values = @($mine | ForEach-Object { $_.idle[$name] })
        $entry[$name] = [ordered]@{ median = (Get-Median $values); min = ($values | Measure-Object -Minimum).Minimum; max = ($values | Measure-Object -Maximum).Maximum }
    }
    $cpuValues = @($mine | ForEach-Object idleCpuPercentOfMachine)
    $entry.idleCpuPercentOfMachine = [ordered]@{ median = (Get-Median $cpuValues); max = ($cpuValues | Measure-Object -Maximum).Maximum }
    $summary[$label] = $entry
}

$baselineModules = @($runs | Where-Object build -EQ 'baseline' | ForEach-Object modules | Sort-Object -Unique)
$headModules = @($runs | Where-Object build -EQ 'head' | ForEach-Object modules | Sort-Object -Unique)
$summary.modulesOnlyInBaseline = @($baselineModules | Where-Object { $_ -notin $headModules })
$summary.modulesOnlyInHead = @($headModules | Where-Object { $_ -notin $baselineModules })
$summary.processors = [Environment]::ProcessorCount

$json = [ordered]@{ summary = $summary; runs = $runs } | ConvertTo-Json -Depth 6
Set-Content -LiteralPath $Report -Value $json -Encoding utf8
Write-Host ($summary | ConvertTo-Json -Depth 5)
