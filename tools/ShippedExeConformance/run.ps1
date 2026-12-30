# The Claude Code hook as the PACKAGED PRIVON.exe answers it (0.6.1 B1). The managed tests cover the hook logic and the pipe; this is the one place
# that runs the single-file executable a release actually ships.
#
# It starts the real PRIVON (clipboard monitor, hooks, tray), so it runs ONLY on a disposable CI runner. Synthetic values only.
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$Exe,
    [Parameter(Mandatory)][string]$Report
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

if ($env:GITHUB_ACTIONS -ne 'true') {
    Write-Host 'REFUSED: this starts the real PRIVON and runs only on a disposable CI runner.'
    exit 3
}

$Exe = (Resolve-Path -LiteralPath $Exe).Path
$work = Join-Path $env:RUNNER_TEMP 'shipped-conformance'
New-Item -ItemType Directory -Force $work | Out-Null
$value = '010-1234-5678'   # synthetic
$dirtyFile = Join-Path $work 'notes-with-value.txt'
$cleanFile = Join-Path $work 'notes-clean.txt'
Set-Content -LiteralPath $dirtyFile -Value "contact: $value" -Encoding utf8
Set-Content -LiteralPath $cleanFile -Value 'the build finished without errors' -Encoding utf8

function Invoke-Hook([string]$Json) {
    $start = [System.Diagnostics.ProcessStartInfo]::new($Exe)
    $start.Arguments = '--hook claude-code'
    $start.UseShellExecute = $false
    $start.RedirectStandardInput = $true
    $start.RedirectStandardOutput = $true
    $start.RedirectStandardError = $true
    $process = [System.Diagnostics.Process]::Start($start)
    $out = $process.StandardOutput.ReadToEndAsync()
    $err = $process.StandardError.ReadToEndAsync()
    $bytes = [System.Text.Encoding]::UTF8.GetBytes($Json)
    $process.StandardInput.BaseStream.Write($bytes, 0, $bytes.Length)
    $process.StandardInput.Close()
    if (-not $process.WaitForExit(60000)) { $process.Kill(); throw 'The hook did not finish within 60 seconds.' }
    [pscustomobject]@{ Exit = $process.ExitCode; Out = $out.Result; Err = $err.Result }
}

function New-Prompt([string]$Text) { @{ hook_event_name = 'UserPromptSubmit'; cwd = $work; prompt = $Text } | ConvertTo-Json -Compress }
function New-Read([string]$Path) { @{ hook_event_name = 'PreToolUse'; cwd = $work; tool_name = 'Read'; tool_input = @{ file_path = $Path } } | ConvertTo-Json -Compress }

$results = [System.Collections.Generic.List[object]]::new()
function Add-Result([string]$Name, [bool]$Passed, $Answer) {
    $results.Add([pscustomobject]@{ name = $Name; passed = $Passed; exit = $Answer.Exit; blocked = ($Answer.Out -match '"block"|"deny"') -or $Answer.Exit -eq 2 })
    Write-Host ('{0}  {1} (exit {2})' -f $(if ($Passed) { 'PASS' } else { 'FAIL' }), $Name, $Answer.Exit)
}

$app = $null
try {
    $a = Invoke-Hook (New-Prompt 'hello')
    Add-Result 'without PRIVON running the call is blocked' ($a.Exit -eq 2 -and $a.Err -match 'Is PRIVON running') $a

    $app = Start-Process -FilePath $Exe -PassThru
    $deadline = (Get-Date).AddSeconds(120)
    do {
        Start-Sleep -Milliseconds 1000
        if ($app.HasExited) { throw "PRIVON ended during startup (exit $($app.ExitCode))." }
        $a = Invoke-Hook (New-Prompt 'hello')
    } while ($a.Err -match 'Is PRIVON running' -and (Get-Date) -lt $deadline)

    $a = Invoke-Hook (New-Prompt 'the build finished without errors')
    Add-Result 'a clean prompt passes' ($a.Exit -eq 0 -and $a.Out.Length -eq 0 -and $a.Err.Length -eq 0) $a

    $a = Invoke-Hook (New-Prompt "call me at $value")
    Add-Result 'a prompt with a value is blocked and the value is not echoed' ($a.Exit -eq 0 -and $a.Out -match '"block"' -and ($a.Out + $a.Err) -notmatch [regex]::Escape($value)) $a

    $a = Invoke-Hook (New-Read $dirtyFile)
    Add-Result 'reading a file with a value is denied and the value is not echoed' ($a.Exit -eq 0 -and $a.Out -match '"deny"' -and ($a.Out + $a.Err) -notmatch [regex]::Escape($value)) $a

    $a = Invoke-Hook (New-Read $cleanFile)
    Add-Result 'reading a clean file passes' ($a.Exit -eq 0 -and $a.Out.Length -eq 0) $a

    $a = Invoke-Hook 'not json'
    Add-Result 'input that cannot be read is blocked' ($a.Exit -eq 2) $a
}
finally {
    # only the process this script started, by its own handle
    if ($app -and -not $app.HasExited) { $app.Kill(); [void]$app.WaitForExit(30000) }
}

$a = Invoke-Hook (New-Prompt 'hello')
Add-Result 'after PRIVON ended the call is blocked again' ($a.Exit -eq 2) $a

$version = (Get-Item -LiteralPath $Exe).VersionInfo.ProductVersion
[pscustomobject]@{ productVersion = $version; results = $results } | ConvertTo-Json -Depth 5 | Set-Content -LiteralPath $Report -Encoding utf8

$failed = @($results | Where-Object { -not $_.passed }).Count
Write-Host "cases $($results.Count), failed $failed, ProductVersion $version"
if ($failed -gt 0) { exit 1 }
