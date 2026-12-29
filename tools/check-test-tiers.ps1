<#
.SYNOPSIS
    Checks the test classification described in docs/qa-environment.md ("Test tiers") against the repository, using only the files
    that already define it. No test is built or run; it only reads files, so it is safe on any account.

.DESCRIPTION
    T0  pure managed code        run by .github/workflows/ci.yml            (required checks)
    T1  temp store / DPAPI       run by .github/workflows/windows-managed-tests.yml (App tests minus .github/windows-native-test-classes.txt)
    T2/T3  native, real machine  QA account only (never in a workflow)

    It fails when:
      1. a test project is in no tier, in two tiers, or a workflow names a test project that does not exist;
      2. a T0 project references an app/native project, or its source uses a storage, registry, clipboard-hook, window or composition API;
      3. an entry of windows-native-test-classes.txt matches no test class (stale), or matches a class of a T0 project (a native class in CI);
      4. a test file that constructs the real clipboard/foreground/session-lock adapters (parameterless constructor) has a top-level
         class that is not covered by the native class list, so the managed workflow would run it;
      5. the managed workflow no longer filters the App tests with the native class list;
      6. a regression guard (long input, linear-time e-mail, coordinator) is missing, or excluded from the tier that runs it.

    Exit code 0 = consistent, 1 = at least one finding (each is printed).
#>
[CmdletBinding()]
param([string]$Root)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

if (-not $Root) {
    $here = if ($PSScriptRoot) { $PSScriptRoot } else { Split-Path -Parent $MyInvocation.MyCommand.Path }
    $Root = Split-Path -Parent $here
}

# Test projects that run only in the isolated QA account (T2/T3). Every other project under tests\ must be run by a workflow.
$qaOnlyProjects = @('Privon.Windows.IntegrationTests')

# Regression guards that must keep running automatically (see docs/release-gate.md, "긴 연속 문자열의 보호 지연").
$guards = @(
    @{ Class = 'EmailLinearTimeTests';              Project = 'Privon.Detection.Tests'; Tier = 'T0' },
    @{ Class = 'LongInputDetectionRegressionTests'; Project = 'Privon.Detection.Tests'; Tier = 'T0' },
    @{ Class = 'LongInputCoordinatorTests';         Project = 'Privon.App.Tests';       Tier = 'T1' }
)

# A T0 project must not reach these projects ...
$t0ForbiddenReferences = @('Privon.App', 'Privon.Windows', 'Privon.UsOptInHost', 'Privon.Updater', 'Privon.UI')
# ... and its source (outside comments) must not use these.
$t0ForbiddenTokens = 'PrivonLocalStore|ProtectedData|Microsoft\.Win32|using System\.Windows|DllImport|LibraryImport|ClipboardChangeMonitor|ForegroundChangeMonitor|SessionLockNotificationAdapter|PrivonAppComposition|LocalApplicationData|Process\.Start'
# The real (parameterless) native adapters. A constructor that is given a fake source is not native.
$nativeConstructor = 'new\s+(ClipboardChangeMonitor|ForegroundChangeMonitor|SessionLockNotificationAdapter)\s*\(\s*\)'

$problems = New-Object System.Collections.Generic.List[string]
function Add-Problem([string]$Message) { $script:problems.Add($Message) }

function Get-Code([string]$Path) {
    $lines = [IO.File]::ReadAllLines($Path)
    ($lines | Where-Object { -not $_.TrimStart().StartsWith('//') }) -join "`n"
}
function Get-SourceFiles([string]$Directory) {
    Get-ChildItem -Path $Directory -Recurse -Filter *.cs -File | Where-Object { $_.FullName -notmatch '[\\/](bin|obj)[\\/]' }
}

$testsDir = Join-Path $Root 'tests'
$ciPath = Join-Path $Root '.github/workflows/ci.yml'
$managedPath = Join-Path $Root '.github/workflows/windows-managed-tests.yml'
$nativePath = Join-Path $Root '.github/windows-native-test-classes.txt'
foreach ($p in @($ciPath, $managedPath, $nativePath)) { if (-not (Test-Path $p)) { Add-Problem "missing file: $p" } }
if ($problems.Count -gt 0) { $problems | ForEach-Object { Write-Host "FAIL  $_" }; exit 1 }

$ci = [IO.File]::ReadAllText($ciPath)
$managed = [IO.File]::ReadAllText($managedPath)
$projectPattern = 'tests/([A-Za-z0-9_.]+)/[A-Za-z0-9_.]+\.csproj'
$t0 = @([regex]::Matches($ci, $projectPattern) | ForEach-Object { $_.Groups[1].Value } | Sort-Object -Unique)
$t1 = @([regex]::Matches($managed, $projectPattern) | ForEach-Object { $_.Groups[1].Value } | Sort-Object -Unique)

$projects = @(Get-ChildItem -Path $testsDir -Recurse -Filter *.csproj -File | Where-Object { $_.FullName -notmatch '[\\/](bin|obj)[\\/]' })
$projectNames = @($projects | ForEach-Object { $_.BaseName })

$native = @([IO.File]::ReadAllLines($nativePath) | ForEach-Object { $_.Trim() } | Where-Object { $_ -and -not $_.StartsWith('#') })
function Test-Native([string]$ClassName) { foreach ($n in $native) { if ($ClassName.Contains($n)) { return $true } }; return $false }

# 1. every project is in exactly one tier; workflows name only real projects
foreach ($project in $projects) {
    $name = $project.BaseName
    $tiers = @()
    if ($t0 -contains $name) { $tiers += 'T0 (ci.yml)' }
    if ($t1 -contains $name) { $tiers += 'T1 (windows-managed-tests.yml)' }
    if ($qaOnlyProjects -contains $name) { $tiers += 'QA-only' }
    if ($tiers.Count -eq 0) { Add-Problem "$name is in no tier: add it to ci.yml (T0), to windows-managed-tests.yml (T1) or to the QA-only list of this script" }
    elseif ($tiers.Count -gt 1) { Add-Problem "$name is in more than one tier: $($tiers -join ', ')" }
}
foreach ($name in @($t0 + $t1)) { if ($projectNames -notcontains $name) { Add-Problem "a workflow runs tests/$name, which does not exist" } }
foreach ($name in $qaOnlyProjects) { if ($projectNames -notcontains $name) { Add-Problem "QA-only project $name does not exist" } }

# class names per project (any nesting), and top-level classes per project
$allClasses = @{}
$topLevel = @{}
foreach ($project in $projects) {
    $all = New-Object System.Collections.Generic.List[string]
    foreach ($file in Get-SourceFiles $project.DirectoryName) {
        $code = Get-Code $file.FullName
        foreach ($m in [regex]::Matches($code, '\b(?:class|record)\s+(\w+)')) { $all.Add($m.Groups[1].Value) }
    }
    $allClasses[$project.BaseName] = $all
}

# 2. T0 purity
foreach ($name in $t0) {
    $project = $projects | Where-Object { $_.BaseName -eq $name } | Select-Object -First 1
    if (-not $project) { continue }
    $xml = [IO.File]::ReadAllText($project.FullName)
    foreach ($m in [regex]::Matches($xml, 'ProjectReference\s+Include="[^"]*?([A-Za-z0-9_.]+)\.csproj"')) {
        if ($t0ForbiddenReferences -contains $m.Groups[1].Value) { Add-Problem "T0 project $name references $($m.Groups[1].Value)" }
    }
    foreach ($file in Get-SourceFiles $project.DirectoryName) {
        $hit = [regex]::Match((Get-Code $file.FullName), $t0ForbiddenTokens)
        if ($hit.Success) { Add-Problem "T0 project $name uses '$($hit.Value)' in $($file.Name)" }
    }
}

# 3. native list: no stale entries, no entry covering a T0 class
$everyClass = @($allClasses.Values | ForEach-Object { $_ })
foreach ($entry in $native) {
    if (-not ($everyClass | Where-Object { $_.Contains($entry) })) { Add-Problem "windows-native-test-classes.txt: '$entry' matches no test class (stale entry)" }
    foreach ($name in $t0) {
        $hit = $allClasses[$name] | Where-Object { $_.Contains($entry) } | Select-Object -First 1
        if ($hit) { Add-Problem "windows-native-test-classes.txt: '$entry' matches $hit in T0 project $name (a native class would run in CI)" }
    }
}

# 4. a file that builds the real native adapters must have its top-level classes on the native list (T1 projects and any other non-QA-only project)
foreach ($project in $projects) {
    if ($qaOnlyProjects -contains $project.BaseName) { continue }
    foreach ($file in Get-SourceFiles $project.DirectoryName) {
        $code = Get-Code $file.FullName
        if (-not [regex]::IsMatch($code, $nativeConstructor)) { continue }
        $tops = @([regex]::Matches($code, '(?m)^(?:public\s+|internal\s+)?(?:sealed\s+|static\s+|abstract\s+|partial\s+)*(?:class|record)\s+(\w+)') | ForEach-Object { $_.Groups[1].Value })
        foreach ($class in $tops) {
            if (-not (Test-Native $class)) { Add-Problem "$($project.BaseName)/$($file.Name): class $class builds the real clipboard/foreground/session-lock adapters but is not in windows-native-test-classes.txt" }
        }
    }
}

# 5. the managed workflow must still exclude the native classes from the App tests
if ($t1 -contains 'Privon.App.Tests') {
    if ($managed -notmatch 'windows-native-test-classes\.txt' -or $managed -notmatch '--filter') {
        Add-Problem 'windows-managed-tests.yml runs the App tests without the native class filter'
    }
}

# A class a workflow picks by name must exist: a filter that matches nothing runs no test.
foreach ($m in [regex]::Matches($managed, 'FullyQualifiedName~([A-Za-z0-9_]+)')) {
    $class = $m.Groups[1].Value
    if (-not ($allClasses['Privon.App.Tests'] -contains $class)) { Add-Problem "windows-managed-tests.yml selects tests of '$class', which is no test class" }
}

# 6. regression guards exist and are not excluded
foreach ($guard in $guards) {
    $runs = if ($guard.Tier -eq 'T0') { $t0 } else { $t1 }
    if ($runs -notcontains $guard.Project) { Add-Problem "guard $($guard.Class): $($guard.Project) is not run as $($guard.Tier)" }
    $declared = $allClasses[$guard.Project]
    if (-not $declared -or -not ($declared -contains $guard.Class)) { Add-Problem "guard $($guard.Class) is missing from $($guard.Project)" }
    if (Test-Native $guard.Class) { Add-Problem "guard $($guard.Class) is excluded by windows-native-test-classes.txt" }
}

if ($problems.Count -gt 0) {
    $problems | ForEach-Object { Write-Host "FAIL  $_" }
    Write-Host "Test tier check: $($problems.Count) finding(s)."
    exit 1
}
Write-Host "Test tier check OK: $($projects.Count) test projects (T0 $($t0.Count), T1 $($t1.Count), QA-only $($qaOnlyProjects.Count)), $($native.Count) native class entries, $($guards.Count) regression guards."
exit 0
