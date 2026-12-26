<#
.SYNOPSIS
The service with administrator rights that touches the user's files with the user's (Windows service plan 4, rule 9, work package W4).

.DESCRIPTION
What the tests can only play without administrator rights:

  1. the tests that need them (ElevatedFact): what the service gives up, that a link to a folder of the administrators leads nowhere, and that
     nobody else can change the folder in which updates wait (one of another name in %ProgramData%, which is removed again)
  2. the service itself for about half a minute, as a portable copy in a folder of the user's: it starts, saves a setting and a design,
     writes its log and its database, all of it belongs to the user, and it ends

One UAC prompt, about a minute, and nothing to look at: no window, no icon, no task, no hotkey, no overlay and no change of the registry.
Port 17339, so a running CapFrameX does not mind. Everything lies in one folder below the temporary one, which is removed at the end. While the
service runs, a hidden file lies in %LOCALAPPDATA%\CapFrameX\hook\x64 and x86 and in %TEMP%\cfx-osd-logs; those folders stay if they were not there.

Run it in a PowerShell window without administrator rights.

.PARAMETER Configuration
Of the build that is tried. Both have to be built: the service, and CapFrameX.Service.Windows.Platform.Tests.

.PARAMETER Rehearsal
Without the prompt, to check this script itself: the tests are skipped then and Windows does not start the service, and both has to be said.
What it makes of a real run it shows with reports that are made up: a good one, and some with one thing wrong each.
#>
param(
    [string]$Configuration = 'Release',
    [switch]$Rehearsal,
    [string]$Elevated
)

$ErrorActionPreference = 'Stop'
$port = 17339
$build = "$PSScriptRoot\..\src\CapFrameX.Service.Windows\bin\$Configuration\net11.0-windows"
$tests = "$PSScriptRoot\..\tests\CapFrameX.Service.Windows.Platform.Tests\bin\$Configuration\net11.0-windows\CapFrameX.Service.Windows.Platform.Tests.dll"

# ---------------------------------------------------------------------------------------------------------------------------------
# The elevated half. It takes the folder for its notes and says there what it found.
if ($Elevated) {
    $ErrorActionPreference = 'Continue'
    $report = [ordered]@{ administrator = ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole('Administrators') }
    $copy = "$Elevated\Copy"

    # Where the service must refuse to put captures. With this run's own name, so that a folder that is there was made by it.
    $closed = [ordered]@{ windows = "$env:SystemRoot\Temp\$(Split-Path $Elevated -Leaf)"; programs = "$env:ProgramFiles\$(Split-Path $Elevated -Leaf)" }

    try {
        $said = & dotnet test $tests --nologo --filter 'FullyQualifiedName~ElevatedTests|FullyQualifiedName~The_folder_is_made_for_administrators' --logger 'console;verbosity=normal' 2>&1 | ForEach-Object { "$_" }
        $report.tests = @($said | Where-Object { $_ -match '^\s+(Passed|Failed|Skipped) \S' } | ForEach-Object { $_.Trim() -replace 'CapFrameX\.Service\.Windows\.Platform\.Tests\.(\w+\.)+', '' })
        $report.errors = @($said | Where-Object { $_ -match 'Assert\.|Exception|Error Message' } | Select-Object -First 20)

        # The copy is made with the user's rights by the other half, so it is a folder like any he has.
        $start = New-Object Diagnostics.ProcessStartInfo "$copy\CapFrameX.Service.Windows.exe", '--background --no-tray-icon'
        $start.UseShellExecute = $false
        $start.CreateNoWindow = $true
        $start.RedirectStandardError = $true
        $start.EnvironmentVariables['CAPFRAMEX_SERVICE_PORT'] = "$port"
        $start.EnvironmentVariables.Remove('CAPFRAMEX_SERVICE_TOKEN')
        $service = [Diagnostics.Process]::Start($start)
        $errors = $service.StandardError.ReadToEndAsync()

        for ($waited = 0; $waited -lt 60 -and -not $service.HasExited -and -not (Test-Path "$copy\run\service.port"); $waited++) { Start-Sleep -Milliseconds 500 }

        if ($service.HasExited) { $report.service = "ended with $($service.ExitCode): $($errors.Result)" }
        else {
            $headers = @{ 'X-CapFrameX-Token' = (Get-Content "$copy\run\service.token" -Raw).Trim() }
            function Ask([string]$method, [string]$route, $body) {
                $asked = @{ Method = $method; Uri = "http://127.0.0.1:$port/api/$route"; Headers = $headers; UseBasicParsing = $true; TimeoutSec = 20 }
                if ($body) { $asked.Body = ($body | ConvertTo-Json -Depth 5); $asked.ContentType = 'application/json' }
                try { (Invoke-WebRequest @asked).StatusCode } catch { if ($_.Exception.Response) { [int]$_.Exception.Response.StatusCode } else { "$_" } }
            }
            $report.answers = [ordered]@{
                health      = Ask 'Get' 'health'
                setting     = Ask 'Patch' 'settings' @{ appearance = @{ theme = 'dark' } }
                design      = Ask 'Post' 'overlay/profiles' @{ name = 'Tried'; copyOf = 'Capture-Session' }
                ignored     = Ask 'Post' 'capture/ignore' @{ name = 'nobody.exe' }
                records     = Ask 'Get' 'records'
                windows     = Ask 'Patch' 'settings' @{ paths = @{ captureDirectory = $closed.windows } }
                programs    = Ask 'Patch' 'settings' @{ paths = @{ captureDirectory = $closed.programs } }
            }
            $report.created = @($closed.Values | Where-Object { Test-Path -LiteralPath $_ })
            $report.made = @(Get-ChildItem -LiteralPath $copy -Recurse -Force -File | Where-Object { $_.CreationTime -gt $service.StartTime } | ForEach-Object {
                    [ordered]@{ file = $_.FullName.Substring($copy.Length + 1); owner = (Get-Acl -LiteralPath $_.FullName).Owner } })
            $report.end = Ask 'Post' 'app/shutdown'
            $report.service = if ($service.WaitForExit(20000)) { "ended with $($service.ExitCode)" } else { $service.Kill(); 'did not end and was stopped' }
        }
    }
    catch { $report.error = "$_" }
    finally {
        if ($service -and -not $service.HasExited) { $service.Kill() }
        foreach ($made in $closed.Values) { if (Test-Path -LiteralPath $made) { try { [IO.Directory]::Delete($made) } catch { $report.left = "$made could not be removed: $_" } } }
        $report | ConvertTo-Json -Depth 5 | Set-Content -LiteralPath "$Elevated\report.tmp" -Encoding utf8
        Move-Item -LiteralPath "$Elevated\report.tmp" -Destination "$Elevated\report.json" -Force
    }
    return
}

# ---------------------------------------------------------------------------------------------------------------------------------
$failures = New-Object Collections.Generic.List[string]
function Check([string]$what, [bool]$good, [string]$detail = '') {
    Write-Host ('  {0,-6} {1}{2}' -f $(if ($good) { 'ok' } else { 'FAILED' }), $what, $(if ($detail) { " - $detail" })) -ForegroundColor $(if ($good) { 'Green' } else { 'Red' })
    if (-not $good) { $failures.Add("$what $detail") }
}

# What a run with the rights has to have shown, one line each.
function Read-Report($report) {
    function Say([string]$what, [bool]$good, [string]$detail = '') { [pscustomobject]@{ what = $what; good = $good; detail = $detail } }

    if ($report.error) { Say 'the administrator''s half' $false $report.error }

    Say 'it was an administrator' $report.administrator
    Say 'the tests ran' (@($report.tests).Count -ge 6) "$(@($report.tests).Count) of them"
    foreach ($test in $report.tests) { Say ($test -replace '^\w+ ', '' -replace '_', ' ') ($test -match '^Passed') }

    foreach ($asked in 'health', 'setting', 'design', 'ignored', 'records') { Say "the service answers: $asked" ($report.answers.$asked -in 200, 201) "$($report.answers.$asked)" }
    foreach ($asked in 'windows', 'programs') { Say "no captures into: $asked" ($report.answers.$asked -eq 400) "$($report.answers.$asked)" }
    Say 'and no folder was made there' (-not @($report.created).Count) ("$($report.created) $($report.left)".Trim())

    # As it was while the service ran: token and port go with it.
    $made = @($report.made)
    foreach ($file in 'Logs\CapFrameX.Service.log', 'capframex.db', 'run\service.port', 'run\service.token', 'Configuration\ServiceSettings.json', 'Configuration\OverlayProfiles\Tried.json') {
        Say "it wrote $file" ([bool]($made | Where-Object { $_.file -eq $file }) -or (Test-Path -LiteralPath "$copy\$file" -PathType Leaf))
    }
    $others = @($made | Where-Object { $_.owner -ne $me -and $_.file -notmatch '^Configuration\\OverlayHook\\' })
    Say 'and all of it is the user''s' ($made.Count -gt 5 -and -not $others.Count) ($(if ($others.Count) { ($others | ForEach-Object { "$($_.file): $($_.owner)" }) -join '; ' } else { "$($made.Count) files" }))
    Say 'it ended by itself' ($report.service -eq 'ended with 0') $report.service
}

foreach ($needed in "$build\CapFrameX.Service.Windows.exe", $tests) { if (-not (Test-Path -LiteralPath $needed)) { throw "Not built: $needed" } }

$notes = Join-Path ([IO.Path]::GetTempPath()) "CfxUserRights_$([Guid]::NewGuid().ToString('N'))"
$copy = "$notes\Copy"
$me = [Security.Principal.WindowsIdentity]::GetCurrent().Name

try {
    New-Item -ItemType Directory -Path $copy | Out-Null
    Copy-Item -Path "$build\*" -Destination $copy -Recurse
    foreach ($left in 'run', 'Logs', 'Configuration', 'Captures', 'capframex.db') { if (Test-Path -LiteralPath "$copy\$left") { Remove-Item -LiteralPath "$copy\$left" -Recurse -Force } }
    '{}' | Set-Content -LiteralPath "$copy\portable.json" -Encoding ascii
    New-Item -ItemType Directory -Path "$copy\Configuration" | Out-Null
    '{ "capture": { "hotkey": "", "resetHistoryHotkey": "" } }' | Set-Content -LiteralPath "$copy\Configuration\ServiceSettings.json" -Encoding ascii

    $arguments = "-NoProfile -ExecutionPolicy Bypass -File `"$PSCommandPath`" -Configuration $Configuration -Elevated `"$notes`""
    Write-Host 'The administrator''s half runs, about a minute ...'
    if ($Rehearsal) { Start-Process powershell.exe -ArgumentList $arguments -WindowStyle Hidden -Wait }
    else { Start-Process powershell.exe -ArgumentList $arguments -Verb RunAs -WindowStyle Hidden -Wait }

    if (-not (Test-Path -LiteralPath "$notes\report.json")) { throw 'It said nothing.' }
    $report = Get-Content -LiteralPath "$notes\report.json" -Raw | ConvertFrom-Json

    if ($Rehearsal) {
        Check 'without the rights the tests are skipped' (@($report.tests).Count -ge 6 -and -not @($report.tests | Where-Object { $_ -notmatch '^Skipped' }).Count) "$(@($report.tests).Count) of them"
        Check 'and Windows does not start the service' ([bool]$report.error -and -not $report.service) $report.error

        $files = 'Logs\CapFrameX.Service.log', 'capframex.db', 'run\service.port', 'run\service.token', 'Configuration\ServiceSettings.json', 'Configuration\OverlayProfiles\Tried.json', 'capframex.db-wal'
        $madeUp = [ordered]@{
            'a good one'                      = { }
            'no administrator'                = { $run.administrator = $false }
            'a test that failed'              = { $run.tests[2] = 'Failed C [1 ms]' }
            'too few tests'                   = { $run.tests = @('Passed A [1 ms]') }
            'a route that does not answer'    = { $run.answers.design = 500 }
            'captures in a folder of Windows' = { $run.answers.windows = 200 }
            'a folder that was made there'    = { $run.created = @('C:\there') }
            'a token that was not written'    = { $run.made = @($run.made | Where-Object { $_.file -ne 'run\service.token' }) }
            'a file of the administrators'    = { $run.made[1].owner = 'BUILTIN\Administrators' }
            'a service that did not end'      = { $run.service = 'did not end and was stopped' }
            'an error'                        = { $run | Add-Member error 'something' }
        }
        foreach ($name in $madeUp.Keys) {
            $run = [ordered]@{
                administrator = $true
                tests         = @('A', 'B', 'C', 'D', 'E', 'F' | ForEach-Object { "Passed $_ [1 ms]" })
                answers       = [ordered]@{ health = 200; setting = 200; design = 201; ignored = 200; records = 200; windows = 400; programs = 400 }
                created       = @()
                made          = @($files | ForEach-Object { [ordered]@{ file = $_; owner = $me } })
                service       = 'ended with 0'
            } | ConvertTo-Json -Depth 5 | ConvertFrom-Json
            . $madeUp[$name]
            $said = @(Read-Report $run | Where-Object { -not $_.good })
            Check "made up, $name" ($said.Count -eq [int]($name -ne 'a good one')) (($said | ForEach-Object { $_.what }) -join '; ')
        }
    }
    else {
        foreach ($said in Read-Report $report) { Check $said.what $said.good $said.detail }
        foreach ($line in $report.errors) { Write-Host "         $line" }
    }
}
finally {
    if (Test-Path -LiteralPath $notes) { Remove-Item -LiteralPath $notes -Recurse -Force -ErrorAction SilentlyContinue }
    if (Test-Path -LiteralPath $notes) { Write-Host "Left behind, please remove it: $notes" -ForegroundColor Yellow }
}

Write-Host ''
if ($failures.Count) { Write-Host "$($failures.Count) failed." -ForegroundColor Red; exit 1 }
Write-Host 'All fine.' -ForegroundColor Green
