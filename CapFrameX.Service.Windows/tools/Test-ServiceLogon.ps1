<#
.SYNOPSIS
A real logoff while the service captures, and a real logon that starts it (Windows service plan 2.2 and 2.3, work package W1).

.DESCRIPTION
What Test-ServiceTask.ps1 leaves out, because it ends the session it runs in:

  1. This window, with one UAC prompt: a copy of the build in "Program Files\CapFrameX W1 Test", its task with the start at logon, the
     service started by it, the cube CapFrameX 1.9 ships as its test program, and a capture of it that has no end.
  2. You: sign out of Windows and sign in again. The script never does that. SIGNING OUT CLOSES EVERY PROGRAM: save your work first.
  3. By itself, in the two minutes after the logon: a second task looks for windows, waits for the service, reads what it has left of
     the logoff, puts everything back and writes result.txt into the folder this window names. You see the icon for a minute.

Run it with no CapFrameX 2.0 service running, in a PowerShell window without administrator rights. The copy is portable: it touches no
setting, no capture and no log of an installed CapFrameX. No hotkey is taken and no sound is made.

Whoever does not sign out ends it with Ctrl+C, or by closing the window or after fifteen minutes; then everything is put back too. Where the window was closed, the cube stays open and you close it yourself.
Until then a task of this test starts PowerShell as administrator at the next logon. Its script lies in the copy, which only
administrators can change.

.PARAMETER Remove
Puts everything back by hand, should the second task not have come to it. Asks once.

.PARAMETER Build
The Release output of CapFrameX.Service.Windows.

.PARAMETER Cube
A program that draws something, to be captured.

.PARAMETER Target
Where the copy goes; the folder must not be there yet.
#>
param(
    [string]$Build = "$PSScriptRoot\..\src\CapFrameX.Service.Windows\bin\Release\net11.0-windows",
    [string]$Cube = "$PSScriptRoot\..\..\source\CapFrameX.Overlay\3d-test-app\vkcube.exe",
    [string]$Target = "$env:ProgramFiles\CapFrameX W1 Test",
    [switch]$Remove,
    [string]$Elevated,
    [int]$Caller,
    [string]$After
)

$ErrorActionPreference = 'Stop'
$name = 'CapFrameX Service'
$watcher = 'CapFrameX W1 Logon Test'
$copy = $Target
$log = "$copy\Logs\CapFrameX.Service.log"
$self = 'Test-ServiceLogon.ps1'
$system = "$env:SystemRoot\System32"
$schtasks = "$system\schtasks.exe"
$program = 'CapFrameX.Service.Windows.exe'
$starter = 'CapFrameX.Service.Start.exe'
# PresentMon's trace session, which outlives a PresentMon that was not ended in order.
# The service names it after its port (Program.cs).
$trace = 'CapFrameXService-17337'

# Runs a program and returns its exit code with all it said. Windows PowerShell 5.1 makes an error of every line a program writes
# to stderr, also with 2>$null, and under 'Stop' the first one ends the script.
function Invoke-Program([string]$path, [string[]]$arguments) {
    $ErrorActionPreference = 'Continue'
    $said = & $path @arguments 2>&1 | ForEach-Object { if ($_ -is [Management.Automation.ErrorRecord]) { $_.TargetObject } else { "$_" } }
    [pscustomobject]@{ Exit = $LASTEXITCODE; Says = ($said -join "`n").Trim() }
}
function Get-TaskXml([string]$task) { $asked = Invoke-Program $schtasks @('/query', '/tn', $task, '/xml'); if ($asked.Exit -eq 0) { $asked.Says } }

# Not a plain Connect: Windows tries a closed port again for about two seconds.
function Test-Port([int]$port = 17337) { $c = New-Object Net.Sockets.TcpClient; try { $c.BeginConnect('127.0.0.1', $port, $null, $null).AsyncWaitHandle.WaitOne(100) -and $c.Connected } catch { $false } finally { $c.Dispose() } }
function Wait-For([int]$seconds, [scriptblock]$what) {
    $until = (Get-Date).AddSeconds($seconds)
    do { $found = & $what; if ($found) { return $found }; Start-Sleep -Milliseconds 200 } while ((Get-Date) -lt $until)
}
function Invoke-Api([string]$path, [string]$method = 'Get', $body = $null) {
    $token = (Get-Content -LiteralPath "$copy\run\service.token" -Raw).Trim()
    $more = if ($null -ne $body) { @{ Body = ($body | ConvertTo-Json); ContentType = 'application/json' } } else { @{} }
    Invoke-RestMethod "http://127.0.0.1:17337/api/$path" -Method $method -Headers @{ 'X-CapFrameX-Token' = $token } -TimeoutSec 5 @more
}

# Whoever reads the file finds all of it or none.
function Publish([string]$file, $what) {
    $(if ($what -is [string]) { $what } else { $what | ConvertTo-Json -Depth 5 }) | Set-Content -LiteralPath "$file.tmp" -Encoding utf8
    Move-Item -LiteralPath "$file.tmp" -Destination $file -Force
}

Add-Type -TypeDefinition @'
using System; using System.Collections.Generic; using System.Diagnostics; using System.Runtime.InteropServices; using System.Text; using System.Threading;
public static class CfxSession {
    delegate bool Each(IntPtr w, IntPtr p);
    [DllImport("user32.dll")] static extern bool EnumWindows(Each e, IntPtr p);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr w);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowText(IntPtr w, StringBuilder s, int n);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr w, StringBuilder s, int n);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr w, out uint pid);
    [DllImport("user32.dll")] static extern int GetSystemMetrics(int i);
    static volatile bool on; static Thread thread; static readonly List<string> seen = new List<string>(); static int rounds;
    // SM_SHUTTINGDOWN: the session is ending.
    public static bool Ends { get { return GetSystemMetrics(0x2000) != 0; } }
    static string Describe(IntPtr w) {
        var t = new StringBuilder(300); var c = new StringBuilder(200); uint pid; string n = "?";
        GetWindowText(w, t, 300); GetClassName(w, c, 200); GetWindowThreadProcessId(w, out pid);
        try { n = Process.GetProcessById((int)pid).ProcessName; } catch { }
        return n + " (" + pid + "): \"" + t + "\", class " + c;
    }
    // Every window that becomes visible, for longer than the about 15 ms of a pause: at a logon the PC has other things to do as well.
    public static void Watch() { var known = new HashSet<IntPtr>(); seen.Clear(); rounds = 0; on = true;
        thread = new Thread(() => { while (on) { EnumWindows((w, p) => { if (IsWindowVisible(w) && known.Add(w)) lock (seen) seen.Add(Describe(w)); return true; }, IntPtr.Zero); rounds++; Thread.Sleep(1); } }) { IsBackground = true, Priority = ThreadPriority.AboveNormal }; thread.Start(); }
    public static string[] Seen() { on = false; thread.Join(); return seen.ToArray(); }
    public static int Rounds { get { return rounds; } }
}
'@

# ---------------------------------------------------------------------------------------------------------------------------------
# Reading. What the service's log has of each of its starts: when what happened, and what went wrong.
function Read-Starts([string[]]$lines) {
    $starts = @()
    foreach ($line in $lines) {
        if ($line -notmatch '^(\d{4}-\d\d-\d\d \d\d:\d\d:\d\d\.\d{3}) \[(\w+)\] (\S+): (.*)$') { continue }
        $at = [datetime]::ParseExact($Matches[1], 'yyyy-MM-dd HH:mm:ss.fff', [Globalization.CultureInfo]::InvariantCulture)
        $level, $text = $Matches[2], $Matches[4]
        if ($text -like 'Started: version*') { $starts += [pscustomobject]@{ Started = $at; Icon = $null; Capture = $null; Session = $null; PresentMonStopped = $null; Ended = $null; Errors = @(); Warnings = @() } }
        if (-not $starts) { continue }
        $now = $starts[-1]
        if ($text -eq 'Tray icon shown.') { $now.Icon = $at }
        if ($text -match '^Capture of .+ started\.$') { $now.Capture = $at }
        if ($text -eq 'The session ends.') { $now.Session = $at }
        if ($text -eq 'PresentMon stopped.') { $now.PresentMonStopped = $at }
        if ($text -eq 'Ended.') { $now.Ended = $at }
        if ($level -in 'ERR', 'FTL') { $now.Errors += $line }
        if ($level -eq 'WRN') { $now.Warnings += $text }
    }
    , $starts
}

# A capture file: how many frames it has and how long it is.
function Read-Capture([string]$path) {
    $run = (Get-Content -LiteralPath $path -Raw | ConvertFrom-Json).Runs[0]
    $times = @($run.CaptureData.TimeInSeconds)
    [pscustomobject]@{ Frames = $times.Count; Seconds = $times[-1] - $times[0] }
}

$results = New-Object System.Collections.Generic.List[string]
function Check([string]$what, [bool]$good, [string]$detail = '') { $results.Add(('  {0,-6} {1}{2}' -f $(if ($good) { 'ok' } else { 'FAILED' }), $what, $(if ($detail) { " - $detail" }))) }
function Note([string]$what) { $results.Add("         $what") }

# What the service has left of the logoff.
function Test-Logoff($start, [string]$captures) {
    Check 'the service was told that the session ends' ($null -ne $start.Session) "$($start.Session)"
    $took = if ($start.Session -and $start.Ended) { ($start.Ended - $start.Session).TotalSeconds }
    Check 'and ended in order' ($null -ne $took -and $took -lt 5) $(if ($null -ne $took) { 'after {0:0.00} s; Windows gives five' -f $took } else { 'its log has no end' })
    Check 'PresentMon was stopped before' ($start.PresentMonStopped -and $start.Ended -and $start.PresentMonStopped -le $start.Ended)
    $files = @(Get-ChildItem -LiteralPath $captures -Filter '*.json' -Recurse -File -ErrorAction SilentlyContinue)
    Check 'there is one capture' ($files.Count -eq 1) "$($files.Count): $($files.Name -join ', ')"
    if ($files.Count -eq 1 -and $start.Session -and $start.Capture) {
        try {
            $capture = Read-Capture $files[0].FullName
            $expected = ($start.Session - $start.Capture).TotalSeconds
            Check 'it goes up to the end of the session' ([Math]::Abs($capture.Seconds - $expected) -lt 1.5) ('{0} frames, {1:0.00} s; from the start to the end of the session it was {2:0.00} s' -f $capture.Frames, $capture.Seconds, $expected)
        }
        catch { Check 'it can be read' $false "$_" }
    }
    Test-Errors $start
}

# Errors are one; a warning may be right, and is only passed on.
function Test-Errors($start) {
    Check 'no error in its log' ($start.Errors.Count -eq 0) ($start.Errors -join ' | ')
    foreach ($warning in $start.Warnings) { Note "Its log warns: $warning" }
}

# What the service has done by itself after the logon.
function Test-Logon($start, [datetime]$logon, [bool]$answers, [string[]]$windows) {
    $after = if ($start) { ($start.Started - $logon).TotalSeconds }
    Check 'the logon started it' ($null -ne $after -and $after -ge 0) $(if ($null -ne $after) { '{0:0.0} s after the logon; its task waits 20' -f $after } else { 'there is no second start in its log' })
    Check 'it answers' $answers
    Check 'its icon was shown' ($start -and $start.Icon) $(if ($start -and $start.Icon) { '{0:0.0} s after the logon' -f ($start.Icon - $logon).TotalSeconds })
    $ours = @($windows | Where-Object { $_ -match '^CapFrameX\.Service|CapFrameX\.Service|CapFrameX W1 Test' })
    $consoles = @($windows | Where-Object { $_ -match '^(conhost|OpenConsole|WindowsTerminal|cmd|powershell)\b|ConsoleWindowClass|CASCADIA' -and $_ -notin $ours })
    Check 'no window of it was ever visible' ($ours.Count -eq 0) $(if ($ours) { $ours -join '; ' } else { "looked $([CfxSession]::Rounds) times" })
    if ($consoles) { Note "Consoles that say nothing of whom they belong to: $($consoles -join '; ')" }
    if ($start) { Test-Errors $start }
}

# ---------------------------------------------------------------------------------------------------------------------------------
# Puts everything back, as administrator. What goes wrong in a step is said and keeps no other from its turn.
function Remove-All {
    $problems = New-Object System.Collections.Generic.List[string]
    function Undo([string]$what, [scriptblock]$step) { try { . $step | Out-Null } catch { $problems.Add("$what`: $_") } }
    function Get-Ours { @(Get-CimInstance Win32_Process | Where-Object { $_.ExecutablePath -and $_.ExecutablePath.StartsWith("$copy\", 'OrdinalIgnoreCase') }) }

    Undo 'the task of this test' { if (Get-TaskXml $watcher) { Unregister-ScheduledTask -TaskName $watcher -Confirm:$false } }
    Undo 'the end of the service' { if ((Test-Path -LiteralPath "$copy\run\service.token") -and (Test-Port)) { Invoke-Api 'app/shutdown' 'Post'; Wait-For 10 { (Get-Ours).Count -eq 0 } } }
    Undo 'what still runs' { foreach ($process in Get-Ours) { Stop-Process -Id $process.ProcessId -Force; $problems.Add("$($process.Name) had to be ended"); Start-Sleep -Seconds 1 } }
    Undo 'the task, by the program' { if ("$(Get-TaskXml $name)".Contains($copy)) { Invoke-Program "$copy\$program" @('--remove-task') } }
    Undo 'the task, by Windows' { if ("$(Get-TaskXml $name)".Contains($copy)) { Invoke-Program $schtasks @('/delete', '/tn', $name, '/f') } }
    Undo 'the copy' {
        # Ours has this script in it. A virus scanner may still read what was just written.
        if (Test-Path -LiteralPath "$copy\$self") { for ($try = 1; Test-Path -LiteralPath $copy; $try++) { try { Remove-Item -LiteralPath $copy -Recurse -Force } catch { if ($try -ge 10) { throw }; Start-Sleep -Milliseconds 500 } } }
    }
    [pscustomobject]@{ TaskLeft = "$(Get-TaskXml $name)".Contains($copy); WatcherLeft = [bool](Get-TaskXml $watcher); CopyLeft = Test-Path -LiteralPath $copy; Problems = @($problems) }
}
function Test-Removed($left) {
    Check 'both tasks are gone' (-not $left.TaskLeft -and -not $left.WatcherLeft)
    Check 'the copy is gone' (-not $left.CopyLeft)
    foreach ($problem in $left.Problems) { Check 'every step of the clean-up' $false $problem }
}
function Test-Administrator { ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator) }

# ---------------------------------------------------------------------------------------------------------------------------------
# After the logon: the second task runs this, as administrator and without a window.
if ($After) {
    $logon = Get-Date
    [CfxSession]::Watch()
    try {
        # Before the service's own task has its turn, twenty seconds after the logon.
        $before = Read-Starts (Get-Content -LiteralPath $log)
        $results.Add('At the logoff')
        Check 'token and port are gone' (-not (Test-Path -LiteralPath "$copy\run\service.token") -and -not (Test-Path -LiteralPath "$copy\run\service.port"))
        # 0x80300002: there is none of that name. Any other number is no answer.
        Check "PresentMon's trace session is gone" ((Invoke-Program "$system\logman.exe" @('query', $trace, '-ets')).Exit -eq -2144337918)
        $last = (Get-ScheduledTaskInfo -TaskName $name).LastTaskResult
        Copy-Item -LiteralPath $log "$After\service-before.log"
        Get-ChildItem -LiteralPath "$copy\Captures" -Filter '*.json' -Recurse -File -ErrorAction SilentlyContinue | Copy-Item -Destination $After
        Test-Logoff $before[-1] "$copy\Captures"
        Note ('The last result of the task is 0x{0:X}.' -f $last)

        $results.Add('At the logon')
        $answers = [bool](Wait-For 120 { Test-Port })
        Start-Sleep -Seconds 5
        $windows = [CfxSession]::Seen()
        Publish "$After\windows.txt" ($windows -join "`r`n")
        $starts = Read-Starts (Get-Content -LiteralPath $log)
        Test-Logon $(if ($starts.Count -gt $before.Count) { $starts[-1] }) $logon $answers $windows
        Check 'its task runs' ((Get-ScheduledTask -TaskName $name).State -eq 'Running')
        $service = @(Get-Process -Name ([IO.Path]::GetFileNameWithoutExtension($program)) -ErrorAction SilentlyContinue)
        Check 'there is one service, with normal priority' ($service.Count -eq 1 -and $service[0].PriorityClass -eq 'Normal') "$($service.Count), $($service.PriorityClass)"

        # For whoever wants to see the icon.
        Start-Sleep -Seconds 60
        Copy-Item -LiteralPath $log "$After\service.log"
    }
    catch { Check 'the test itself' $false "$_" }
    finally {
        $results.Add('Putting everything back')
        Test-Removed (Remove-All)
        $failed = @($results | Where-Object { $_ -match '^  FAILED' }).Count
        $results.Add($(if ($failed) { "$failed FAILED" } else { 'Everything as expected.' }))
        Publish "$After\result.txt" ($results -join "`r`n")
    }
    return
}

# ---------------------------------------------------------------------------------------------------------------------------------
# The elevated half of the window: prepares, and puts back where nobody signs out.
if ($Elevated) {
    $made = $false
    $report = [ordered]@{ ready = $false }
    try {
        try {
            foreach ($task in $name, $watcher) { if (Get-TaskXml $task) { throw "There is already a task '$task'." } }
            # Fails where the folder is there already. From here on it is this run's, and only then is it removed.
            New-Item -ItemType Directory -Path $copy | Out-Null
            $made = $true
            Copy-Item -LiteralPath $PSCommandPath "$copy\$self"
            Copy-Item -Path "$Build\*" -Destination $copy -Recurse
            foreach ($left in 'run', 'Logs', 'Configuration', 'Captures') { if (Test-Path -LiteralPath "$copy\$left") { Remove-Item -LiteralPath "$copy\$left" -Recurse -Force } }
            '{}' | Set-Content -LiteralPath "$copy\portable.json" -Encoding ascii
            New-Item -ItemType Directory -Path "$copy\Configuration" | Out-Null
            '{ "capture": { "hotkey": "", "resetHistoryHotkey": "", "captureTimeSeconds": 0, "hotkeySound": "none" } }' | Set-Content -LiteralPath "$copy\Configuration\ServiceSettings.json" -Encoding ascii

            $done = Invoke-Program "$copy\$program" @('--register-task', '--autostart=on')
            if ($done.Exit -ne 0) { throw "The service did not register its task ($($done.Exit)): $($done.Says)" }

            $user = [Security.Principal.WindowsIdentity]::GetCurrent().Name
            $action = New-ScheduledTaskAction -Execute "$system\conhost.exe" -WorkingDirectory $system -Argument "--headless `"$system\WindowsPowerShell\v1.0\powershell.exe`" -NoProfile -ExecutionPolicy Bypass -File `"$copy\$self`" -Target `"$copy`" -After `"$Elevated`""
            $settings = New-ScheduledTaskSettingsSet -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries -ExecutionTimeLimit (New-TimeSpan -Minutes 10) -Priority 5
            Register-ScheduledTask -TaskName $watcher -Action $action -Settings $settings -Trigger (New-ScheduledTaskTrigger -AtLogOn -User $user) -Principal (New-ScheduledTaskPrincipal -UserId $user -LogonType Interactive -RunLevel Highest) | Out-Null
            $report.ready = $true
        }
        catch { $report.error = "$_" }
        Publish "$Elevated\prepared.json" $report

        # Until the window has had enough or is gone - for ten seconds, and not because the session ends: then this process ends too,
        # and the task at the logon has the rest.
        $calm = 0
        $until = (Get-Date).AddMinutes(20)
        while ($report.ready -and $calm -lt 20 -and (Get-Date) -lt $until) {
            Start-Sleep -Milliseconds 500
            $over = (Test-Path -LiteralPath "$Elevated\enough") -or -not (Get-Process -Id $Caller -ErrorAction SilentlyContinue)
            $calm = if ($over -and -not [CfxSession]::Ends) { $calm + 1 } else { 0 }
        }
    }
    finally {
        if (-not [CfxSession]::Ends) {
            $left = if ($made) { Remove-All } else { [pscustomobject]@{ TaskLeft = $false; WatcherLeft = $false; CopyLeft = $false; Problems = @() } }
            Publish "$Elevated\ended.json" $left
        }
    }
    return
}

# ---------------------------------------------------------------------------------------------------------------------------------
if ($Remove) {
    if (-not (Test-Administrator)) {
        Start-Process powershell.exe -Verb RunAs -Wait -ArgumentList "-NoProfile -ExecutionPolicy Bypass -File `"$PSCommandPath`" -Target `"$Target`" -Remove"
        foreach ($task in $name, $watcher) { Write-Host "The task '$task' is $(if (Get-TaskXml $task) { 'STILL THERE' } else { 'gone' })." }
        Write-Host "The copy is $(if (Test-Path -LiteralPath $copy) { 'STILL THERE' } else { 'gone' })."
    }
    else { Test-Removed (Remove-All); $results | Write-Host }
    return
}

if (Test-Administrator) { throw 'Run this in a window without administrator rights.' }
if (Test-Port) { throw 'Something answers on port 17337 already. End the CapFrameX service first.' }
foreach ($file in "$Build\$program", "$Build\$starter", $Cube) { if (-not (Test-Path -LiteralPath $file)) { throw "There is no '$file'. Build native\CapFrameX.Service.Start with msbuild and CapFrameX.Service.Windows in Release first." } }
$Build = (Resolve-Path -LiteralPath $Build).Path
$Cube = (Resolve-Path -LiteralPath $Cube).Path
$notes = Join-Path ([IO.Path]::GetTempPath()) "cfx-w1-logon-$PID"
New-Item -ItemType Directory -Path $notes | Out-Null
$helper = $null
$drawing = $null

try {
    Write-Host 'Preparing: a copy only administrators can change, and two tasks (this asks once).' -ForegroundColor Cyan
    $helper = Start-Process powershell.exe -Verb RunAs -WindowStyle Hidden -PassThru -ArgumentList "-NoProfile -ExecutionPolicy Bypass -File `"$PSCommandPath`" -Build `"$Build`" -Target `"$Target`" -Elevated `"$notes`" -Caller $PID"
    if (-not (Wait-For 120 { Test-Path -LiteralPath "$notes\prepared.json" })) { throw 'The elevated half does not answer.' }
    $prepared = Get-Content -LiteralPath "$notes\prepared.json" -Raw | ConvertFrom-Json
    if (-not $prepared.ready) { throw $prepared.error }

    Write-Host 'The service, started by its task, and a capture without an end.' -ForegroundColor Cyan
    $run = Invoke-Program $schtasks @('/run', '/tn', $name)
    if ($run.Exit -ne 0) { throw $run.Says }
    if (-not (Wait-For 30 { Test-Port })) { throw 'The service does not answer; its log is the next thing to read.' }
    $drawing = Start-Process $Cube -PassThru
    if (-not (Wait-For 30 { @((Invoke-Api 'capture/processes').processes | Where-Object { $_.processId -eq $drawing.Id }).Count })) { throw 'The service does not see the cube.' }
    Invoke-Api 'capture/target' 'Put' @{ processId = $drawing.Id } | Out-Null
    if (-not (Wait-For 15 { (Invoke-Api 'capture/state').state -eq 'armed' })) { throw "Nothing to capture: $((Invoke-Api 'capture/state').message)" }
    Invoke-Api 'capture/start' 'Post' | Out-Null
    if (-not (Wait-For 10 { (Invoke-Api 'capture/state').state -eq 'capturing' })) { throw 'The capture did not start.' }

    Write-Host "`nThe capture runs. Now:" -ForegroundColor Green
    Write-Host '  1. Save your work: signing out closes every program, this one and the Claude app too.'
    Write-Host '  2. Wait ten seconds, then sign out of Windows (Start, your picture, Sign out). Leave the cube open. No restart.'
    Write-Host '  3. Sign in again and watch: about 25 seconds later the CapFrameX icon comes, under the arrow beside the clock, and no window with it.'
    Write-Host '  4. The rest goes by itself, in about two minutes. The result is in:'
    Write-Host "     $notes\result.txt" -ForegroundColor Yellow
    Write-Host "`nNot now? Ctrl+C, and everything is put back. That also happens in fifteen minutes."

    $until = (Get-Date).AddMinutes(15)
    while ((Get-Date) -lt $until) {
        Start-Sleep -Seconds 1
        if ([CfxSession]::Ends) { Start-Sleep -Seconds 30; continue }
        if ((Invoke-Api 'capture/state').state -ne 'capturing') { throw 'The capture does not run any more.' }
    }
}
catch { if (-not [CfxSession]::Ends) { Write-Host "`n$_" -ForegroundColor Red } }
finally {
    # Not where the session ends: that is what this is for.
    if (-not [CfxSession]::Ends) {
        if ($drawing -and -not $drawing.HasExited) { Stop-Process -Id $drawing.Id }
        if ($helper) {
            Write-Host 'Putting everything back.' -ForegroundColor Cyan
            New-Item -ItemType File -Path "$notes\enough" -Force | Out-Null
            if (Wait-For 90 { Test-Path -LiteralPath "$notes\ended.json" }) { Test-Removed (Get-Content -LiteralPath "$notes\ended.json" -Raw | ConvertFrom-Json) }
            else { Check 'the elevated half put everything back' $false "run this script with -Remove" }
            $results | Write-Host
        }
    }
}
