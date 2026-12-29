# Skeleton with the behaviour of the QA driver scripts so far: keys go to whatever is in front, and a resumed run starts every step over.
$script:QaVk = @{ ctrl = 0x11; shift = 0x10; alt = 0x12; win = 0x5B; enter = 0x0D; esc = 0x1B }
$script:QaBackend = @{}

function ConvertTo-QaChord([string]$Keys) {
    $codes = @(foreach ($k in $Keys.Split('+')) { if ($script:QaVk.ContainsKey($k)) { $script:QaVk[$k] } else { [int][char]$k.ToUpper() } })
    $events = @(foreach ($c in $codes) { [pscustomobject]@{ Kind = 'key'; Code = $c; Up = $false } })
    for ($i = $codes.Count - 1; $i -ge 0; $i--) { $events += [pscustomobject]@{ Kind = 'key'; Code = $codes[$i]; Up = $true } }
    $events
}
function New-QaTarget($Window, [string]$TitlePattern) { $Window }
function Send-QaKeys($Target, [string]$Keys) { & $script:QaBackend.Send (ConvertTo-QaChord $Keys) }
function Send-QaText($Target, [string]$Text) { & $script:QaBackend.Send @([pscustomobject]@{ Kind = 'char'; Code = 0; Up = $false }) }
function Send-QaShellKeys([string]$Keys) { & $script:QaBackend.Send (ConvertTo-QaChord $Keys) }
function Invoke-QaClick($Target, [int]$X, [int]$Y) { & $script:QaBackend.Click $X $Y $false }

function Open-QaRun([string]$Directory) { [pscustomobject]@{ Directory = $Directory } }
function Start-QaStepRecord($Run, [string]$Id) { $d = Join-Path $Run.Directory "steps\$Id\attempt-1"; [void](New-Item -ItemType Directory -Path $d -Force); $d }
function Get-QaStepState($Run, [string]$Id) { [pscustomobject]@{ status = 'unknown' } }
function Invoke-QaStep($Run, [string]$Id, [scriptblock]$Body, [switch]$Retry) { & $Body (Start-QaStepRecord $Run $Id) }
function Start-QaWaitRecord($Run, [string]$Name) { }
function Wait-QaElapsed($Run, [string]$Name, [int]$Seconds) { & $script:QaBackend.Sleep ($Seconds * 1000) }
