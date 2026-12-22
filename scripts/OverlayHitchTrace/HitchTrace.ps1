<#
.SYNOPSIS
    Records the thread scheduling of a running game and says what its hitches waited for.

.DESCRIPTION
    Written for the single long frames (+4 to 6 ms) that pull down the 0.2 % and 0.1 % low averages
    while the in-game overlay is active. The overlay's own capture trace shows that neither the hook
    nor its producer thread runs during them, so the cause lies outside the overlay's code.

    1. Records with Windows Performance Recorder: context switches, readied threads, interrupts, DPCs,
       1 ms CPU samples with stacks, hard page faults and the game's DXGI presents.
    2. HitchAnalyzer.cs finds the frames that took -HitchMs longer than the median and follows each of
       them back from its Present through every thread the game waited for. It compares them with normal
       frames of the same recording.

    CapFrameX may run, with its overlay on: that is what the recording is for. The analysis needs xperf
    (Windows Performance Toolkit, part of the Windows ADK) and a game that presents through DXGI
    (Direct3D 11 or 12). Recording needs administrator rights; the script asks for elevation.

.PARAMETER Seconds
    Length of the recording. A hitch came about once per 35 s, so 90 s should catch two or three.

.PARAMETER StartDelaySeconds
    Time to switch to the game before the recording starts.

.PARAMETER Label
    Short tag for the folder name, e.g. visible or hidden.

.PARAMETER ProcessName
    The game, e.g. Overwatch. Default: the process with the most DXGI presents.

.PARAMETER HitchMs
    A frame this much longer than the median is a hitch.

.PARAMETER MaxHitches
    How many hitches the report explains, the longest first.

.PARAMETER Gpu
    Also records the DxgKrnl GPU scheduling, for a GPU timeline in WPA. More events, so more overhead.

.PARAMETER EtlFile
    Analyzes an existing trace instead of recording one. Needs no administrator rights.

.PARAMETER OutputDirectory
    Folder that receives the result folder. Default: temp\overlay-hitch-traces of the repository.

.PARAMETER NoPause
    Asks nothing: starts after the delay and closes at the end.
#>
[CmdletBinding()]
param(
    [ValidateRange(5, 300)][int]$Seconds = 90,
    [ValidateRange(0, 120)][int]$StartDelaySeconds = 10,
    [ValidatePattern('^[\w.-]*$')][string]$Label = '',
    [string]$ProcessName = '',
    [ValidateRange(0.2, 100)][double]$HitchMs = 2.0,
    [ValidateRange(1, 100)][int]$MaxHitches = 12,
    [switch]$Gpu,
    [string]$EtlFile,
    [string]$OutputDirectory,
    [switch]$NoPause
)

$ErrorActionPreference = 'Stop'
$Inv = [Globalization.CultureInfo]::InvariantCulture
if (-not $OutputDirectory) { $OutputDirectory = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..\temp\overlay-hitch-traces')) }

function Exit-Trace([int]$code) {
    if (-not $NoPause) { Read-Host 'Press Enter to close' | Out-Null }
    exit $code
}

function Test-IsAdministrator {
    $principal = New-Object Security.Principal.WindowsPrincipal([Security.Principal.WindowsIdentity]::GetCurrent())
    return $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
}

if (-not $EtlFile -and -not (Test-IsAdministrator)) {
    Write-Host 'Recording a trace needs administrator rights. Windows will ask for permission now.'
    $argList = @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', "`"$PSCommandPath`"", '-Seconds', $Seconds,
                 '-StartDelaySeconds', $StartDelaySeconds, '-HitchMs', $HitchMs.ToString($Inv), '-MaxHitches', $MaxHitches,
                 '-OutputDirectory', "`"$OutputDirectory`"")
    if ($Label) { $argList += @('-Label', $Label) }
    if ($ProcessName) { $argList += @('-ProcessName', "`"$ProcessName`"") }
    if ($Gpu) { $argList += '-Gpu' }
    if ($NoPause) { $argList += '-NoPause' }
    try {
        Start-Process powershell.exe -Verb RunAs -ArgumentList $argList | Out-Null
    } catch {
        Write-Host "The recording was not started with administrator rights: $($_.Exception.Message)" -ForegroundColor Red
        Exit-Trace 1
    }
    exit 0
}

function Find-Xperf {
    $command = Get-Command xperf.exe -ErrorAction SilentlyContinue
    if ($command) { return $command.Source }
    foreach ($programFiles in @(${env:ProgramFiles(x86)}, $env:ProgramFiles)) {
        $path = Join-Path $programFiles 'Windows Kits\10\Windows Performance Toolkit\xperf.exe'
        if (Test-Path -LiteralPath $path) { return $path }
    }
    return $null
}

function New-HitchProfile([string]$path) {
    $gpuProvider = ''; $gpuReference = ''
    if ($Gpu) {
        # Base | Profiler | Resource | GPUScheduler | HardwareSchedulingLog | Present, as FrameGenTrace.ps1.
        $gpuProvider = '    <EventProvider Id="EP_DxgKrnl" Name="802EC45A-1E99-4B83-9920-87C98277BA9D" Level="5"><Keywords><Keyword Value="0xC008043"/></Keywords><CaptureStateOnStart><Keyword Value="0xC008043"/></CaptureStateOnStart></EventProvider>'
        $gpuReference = '<EventProviderId Value="EP_DxgKrnl"/>'
    }
    $xml = @"
<?xml version="1.0" encoding="utf-8"?>
<WindowsPerformanceRecorder Version="1.0" Author="CapFrameX" Comments="Overlay hitch trace">
  <Profiles>
    <SystemCollector Id="SC_CfxHitch" Name="NT Kernel Logger"><BufferSize Value="1024"/><Buffers Value="512"/></SystemCollector>
    <EventCollector Id="EC_CfxHitch" Name="CapFrameX Overlay Hitch Trace"><BufferSize Value="1024"/><Buffers Value="128"/></EventCollector>
    <SystemProvider Id="SP_CfxHitch">
      <Keywords>
        <Keyword Value="ProcessThread"/><Keyword Value="Loader"/><Keyword Value="CSwitch"/><Keyword Value="ReadyThread"/>
        <Keyword Value="DPC"/><Keyword Value="Interrupt"/><Keyword Value="SampledProfile"/><Keyword Value="HardFaults"/>
      </Keywords>
      <Stacks><Stack Value="SampledProfile"/></Stacks>
    </SystemProvider>
    <EventProvider Id="EP_DXGI" Name="CA11C036-0102-4A2D-A6AD-F03CFED5D3C9" Level="5"><Keywords><Keyword Value="0xF"/></Keywords></EventProvider>
$gpuProvider
    <Profile Id="CfxHitch.Verbose.File" Name="CfxHitch" Description="CapFrameX overlay hitches" LoggingMode="File" DetailLevel="Verbose">
      <Collectors>
        <SystemCollectorId Value="SC_CfxHitch"><SystemProviderId Value="SP_CfxHitch"/></SystemCollectorId>
        <EventCollectorId Value="EC_CfxHitch"><EventProviders><EventProviderId Value="EP_DXGI"/>$gpuReference</EventProviders></EventCollectorId>
      </Collectors>
    </Profile>
  </Profiles>
</WindowsPerformanceRecorder>
"@
    [IO.File]::WriteAllText($path, $xml, (New-Object Text.UTF8Encoding($false)))
}

function Invoke-Tool([string]$exe, [string[]]$arguments, [switch]$IgnoreFailure) {
    # Windows PowerShell turns redirected stderr of a native tool into errors, which 'Stop' would throw.
    $ErrorActionPreference = 'Continue'
    $output = & $exe @arguments 2>&1 | Out-String
    if ($LASTEXITCODE -ne 0 -and -not $IgnoreFailure) {
        throw "$([IO.Path]::GetFileName($exe)) $($arguments[0]) failed (exit code $LASTEXITCODE): $($output.Trim())"
    }
    return $output
}

# Things that would be measured instead of the overlay. The compiler server of Visual Studio stays for ten
# minutes after a C# build and collects its garbage every 30 s on every core at once: 8 of the 9 frames
# above 4.5 ms of the first Overwatch recording (2026-12-21) were its doing.
function Test-Background($lines) {
    if (Get-Process xperf -ErrorAction SilentlyContinue) {
        Write-Host 'Waiting for the analysis of an earlier recording: it would disturb this one ...' -ForegroundColor Yellow
        while (Get-Process xperf -ErrorAction SilentlyContinue) { Start-Sleep -Seconds 2 }
        Start-Sleep -Seconds 3
    }
    $names = @(Get-Process VBCSCompiler, MSBuild, devenv, cl, link -ErrorAction SilentlyContinue | Select-Object -ExpandProperty ProcessName -Unique)
    if ($names.Count -gt 0) {
        $lines.Add("Build tools:     $($names -join ', ') running")
        if ($names -contains 'VBCSCompiler') {
            Write-Host 'VBCSCompiler (the C# compiler server) is running and causes hitches of its own. End it first, or wait ten minutes after the last build.' -ForegroundColor Yellow
        }
    }
}

# What the overlay was set to while recording. A diagnostic switch left on changes what is measured.
function Add-OverlayState($lines) {
    $lines.Add("CapFrameX:       $(if (Get-Process CapFrameX -ErrorAction SilentlyContinue) { 'running' } else { 'not running' })")
    $configuration = Join-Path $env:APPDATA 'CapFrameX\Configuration'
    try {
        $settings = Get-Content -LiteralPath (Join-Path $configuration 'AppSettings.json') -Raw | ConvertFrom-Json
        $lines.Add("Overlay:         renderer $($settings.OverlayRenderer), active $($settings.IsOverlayActive), auto hide $($settings.AutoDisableOverlay), refresh $($settings.OSDRefreshPeriod) ms")
    } catch { }
    try {
        $debug = Get-Content -LiteralPath (Join-Path $configuration 'OsdDebug.json') -Raw | ConvertFrom-Json
        $on = @($debug.PSObject.Properties | Where-Object { $_.Value -eq $true } | ForEach-Object { $_.Name })
        if ($on.Count -gt 0) {
            $lines.Add("OsdDebug.json:   $($on -join ', ') on")
            Write-Host "OsdDebug.json switches on: $($on -join ', '). For the normal overlay set them to false and restart the game." -ForegroundColor Yellow
        }
    } catch { }
}

$summary = New-Object System.Collections.Generic.List[string]
$workDir = $null
$recording = $false
try {
    $xperf = Find-Xperf
    if (-not $xperf) { throw 'xperf.exe was not found. Install "Windows Performance Toolkit" from the Windows ADK.' }
    # Before the recording, so a problem here does not cost one.
    Add-Type -Path (Join-Path $PSScriptRoot 'HitchAnalyzer.cs') -ReferencedAssemblies System.Core

    $name = "HitchTrace_$(Get-Date -Format 'yyyy-MM-dd_HHmmss')"
    if ($Label) { $name = "${name}_$Label" }
    $workDir = Join-Path $OutputDirectory $name
    New-Item -ItemType Directory -Force -Path $workDir | Out-Null
    $summary.Add("CapFrameX overlay hitch trace - $(Get-Date -Format 'yyyy-MM-dd HH:mm')$(if ($Label) { " - $Label" })")

    if ($EtlFile) {
        $etlPath = (Resolve-Path -LiteralPath $EtlFile).Path
        $summary.Add("Trace:           $etlPath (recorded earlier)")
    } else {
        Test-Background $summary
        Add-OverlayState $summary
        $profilePath = Join-Path $workDir 'HitchTrace.wprp'
        New-HitchProfile $profilePath
        $etlPath = Join-Path $workDir 'HitchTrace.etl'

        Write-Host ''
        Write-Host "The recording takes $Seconds s. It starts $StartDelaySeconds s after Enter: switch to the game meanwhile."
        Write-Host 'One beep marks the start, two beeps the end. Play as usual and do not switch windows.'
        if (-not $NoPause) { Read-Host 'Press Enter to start' | Out-Null }
        for ($s = $StartDelaySeconds; $s -gt 0; $s--) {
            Write-Host -NoNewline "`rRecording starts in $s s "
            Start-Sleep -Seconds 1
        }
        Write-Host ''
        # Refuses to start while another WPR recording runs, which is somebody else's.
        Invoke-Tool 'wpr.exe' @('-start', "$profilePath!CfxHitch", '-filemode') | Out-Null
        $recording = $true
        $startedAt = Get-Date
        [Console]::Beep(880, 200)
        Write-Host "Recording for $Seconds s ..."
        Start-Sleep -Seconds $Seconds
        [Console]::Beep(660, 150); [Console]::Beep(660, 150)
        Write-Host 'Saving the trace, this takes a while ...'
        # Without symbol files for the .NET processes on the PC, which would take minutes.
        Invoke-Tool 'wpr.exe' @('-stop', $etlPath, 'CapFrameX overlay hitch trace', '-skipPdbGen') | Out-Null
        $recording = $false
        $summary.Add(('Recorded:        {0} s from {1}, {2} MB' -f $Seconds, $startedAt.ToString('HH:mm:ss', $Inv),
            ((Get-Item -LiteralPath $etlPath).Length / 1MB).ToString('F0', $Inv)))
    }

    $lost = [regex]::Match((Invoke-Tool $xperf @('-i', $etlPath, '-a', 'tracestats') -IgnoreFailure), 'Total # Lost Events\s*:\s*(\d+)')
    if ($lost.Success -and $lost.Groups[1].Value -ne '0') {
        $summary.Add("Lost events:     $($lost.Groups[1].Value) - parts of the report can be wrong")
    }
    Write-Host 'Analyzing the hitches ...'
    $writer = New-Object IO.StringWriter
    [void][HitchAnalyzer]::Analyze($xperf, $etlPath, $ProcessName, $HitchMs, $MaxHitches, $writer)
    $summary.Add($writer.ToString())

    $reportPath = Join-Path $workDir 'hitches.txt'
    [IO.File]::WriteAllLines($reportPath, $summary, (New-Object Text.UTF8Encoding($false)))
    Write-Host ''
    $summary | ForEach-Object { Write-Host $_ }
    Write-Host "Report: $reportPath" -ForegroundColor Cyan
    Exit-Trace 0
} catch {
    Write-Host ''
    Write-Host "The trace failed: $($_.Exception.Message)" -ForegroundColor Red
    if ($recording) { Invoke-Tool 'wpr.exe' @('-cancel') -IgnoreFailure | Out-Null }
    if ($workDir -and (Test-Path -LiteralPath $workDir)) {
        $summary.Add("The trace failed: $($_.Exception.Message)")
        $summary.Add($_.ScriptStackTrace)
        [IO.File]::WriteAllLines((Join-Path $workDir 'hitches.txt'), $summary, (New-Object Text.UTF8Encoding($false)))
    }
    Exit-Trace 1
}
