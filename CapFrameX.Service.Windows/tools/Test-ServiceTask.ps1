<#
.SYNOPSIS
The service through its scheduled task, on a real PC (Windows service plan 2.2, work package W1).

.DESCRIPTION
What no test can do without administrator rights and without showing somebody something:

  1. a copy of the build in "Program Files\CapFrameX W1 Test", where only administrators can write, and the task registered by the
     program itself
  2. the task started from a program without administrator rights: no prompt, no window, not even for a moment
  3. a taskbar that is created anew, told by a program with fewer rights than the service
  4. the icon in the notification area, its menu, and Exit; the task ends with the service's exit code
  5. the same with Windows Terminal as the default terminal, where it is not already
  6. the exit code of a service that cannot start, because its port is taken, as the task's last result
  7. two variables of the user in the registry: the port comes through the starter, everything else does not
  8. what "End" in the Task Scheduler does to the service

One UAC prompt, about three minutes, of which one is for looking at the icon. Run it with no CapFrameX 2.0 service running, in a PowerShell
window without administrator rights. Step 5 says so where that window's app keeps changes of the registry to itself.
The copy is portable: it touches no setting, no capture and no log of an installed CapFrameX. No hotkey is taken.

Whatever happens - an error, Ctrl+C, the window closed - a second, elevated PowerShell puts everything back: the service ends, the
task and the copy are removed. The default terminal and the two variables are put back by this window, and by the other one if this
one is gone.

.PARAMETER Icon
Only the icon: registers the task, starts it and waits up to five minutes for Exit in the menu. Says as it happens what the service has
of it - the icon shown, a click on it, the menu, the line that was chosen - and puts everything back.

.PARAMETER Build
The Release output of CapFrameX.Service.Windows.

.PARAMETER Target
Where the copy goes; the folder must not be there yet. From one that a user can write to the program refuses to register its task, so
together with -Elevated this is a way to try the clean-up without rights.

.PARAMETER Rehearsal
Without a task, a prompt or a copy, and without a change of the registry: runs the starter as the task would, to check this script
itself. Needs a build that asks for no administrator rights and shows no icon; there is none in the repository.
#>
param(
    [string]$Build = "$PSScriptRoot\..\src\CapFrameX.Service.Windows\bin\Release\net11.0-windows",
    [switch]$Icon,
    [switch]$Rehearsal,
    [string]$Target = "$env:ProgramFiles\CapFrameX W1 Test",
    [string]$Elevated,
    [int]$Caller
)

$ErrorActionPreference = 'Stop'
$name = 'CapFrameX Service'
$copy = $Target
$schtasks = "$env:SystemRoot\System32\schtasks.exe"
$program = 'CapFrameX.Service.Windows.exe'
$starter = 'CapFrameX.Service.Start.exe'
$otherPort = 17338
$startup = 'HKCU:\Console\%%Startup'
$terminal = '{E12CFF52-A866-4C77-9A90-F570A7AA2C6B}'
$console = '{2EACA947-7F5F-4CFA-BA87-8F7FBEEFBE69}'

# Runs a program and returns its exit code with all it said. Windows PowerShell 5.1 makes an error of every line a program writes
# to stderr, also with 2>$null, and under 'Stop' the first one ends the script.
function Invoke-Program([string]$path, [string[]]$arguments) {
    $ErrorActionPreference = 'Continue'
    $said = & $path @arguments 2>&1 | ForEach-Object { if ($_ -is [Management.Automation.ErrorRecord]) { $_.TargetObject } else { "$_" } }
    [pscustomobject]@{ Exit = $LASTEXITCODE; Says = ($said -join "`n").Trim() }
}

# The task as the Task Scheduler has it; nothing where there is none.
function Get-ServiceTaskXml { $asked = Invoke-Program $schtasks @('/query', '/tn', $name, '/xml'); if ($asked.Exit -eq 0) { $asked.Says } }

# Puts the default terminal back to what terminal.json says it was.
function Restore-DefaultTerminal($before) {
    foreach ($value in 'DelegationConsole', 'DelegationTerminal') {
        if ($before.$value) { Set-ItemProperty -LiteralPath $startup -Name $value -Value $before.$value }
        else { Remove-ItemProperty -LiteralPath $startup -Name $value -ErrorAction SilentlyContinue }
    }
    if (-not $before.KeyWasThere) { Remove-Item -LiteralPath $startup -ErrorAction SilentlyContinue }
}

# The user's variables, which every program he starts gets. The third argument has Windows tell the running ones.
function Get-UserVariable([string]$variable) { [Environment]::GetEnvironmentVariable($variable, 'User') }
function Set-UserVariable([string]$variable, $value) { [Environment]::SetEnvironmentVariable($variable, $(if ($null -eq $value) { [NullString]::Value } else { $value }), 'User') }

# Puts the variables back to what environment.json says they were, as far as they are still what this script set.
function Restore-UserVariables($changed) {
    foreach ($one in $changed) { if ((Get-UserVariable $one.name) -eq $one.set) { Set-UserVariable $one.name $one.before } }
}

# ---------------------------------------------------------------------------------------------------------------------------------
# The elevated half: prepares, measures, puts back. It takes no orders but "enough", and leaves alone what it did not make itself.
if ($Elevated) {
    $report = [ordered]@{}
    $end = [ordered]@{ problems = @() }
    $made = $false

    # Whoever reads the file finds all of it or none.
    function Publish([string]$file, $what) {
        $what | ConvertTo-Json -Depth 5 | Set-Content -LiteralPath "$Elevated\$file.tmp" -Encoding utf8
        Move-Item -LiteralPath "$Elevated\$file.tmp" -Destination "$Elevated\$file" -Force
    }

    # One step of the clean-up. What goes wrong in it is written down and keeps no other step from its turn.
    function Undo([string]$what, [scriptblock]$step) { try { . $step } catch { $end.problems += "$what`: $_" } }

    function Get-Ours { @(Get-CimInstance Win32_Process | Where-Object { $_.ExecutablePath -and $_.ExecutablePath.StartsWith("$copy\", 'OrdinalIgnoreCase') }) }

    try {
        try {
            if (Get-ServiceTaskXml) { throw "There is already a task '$name'." }

            # Fails where the folder is there already. From here on it is this run's, and only then is it removed.
            New-Item -ItemType Directory -Path $copy | Out-Null
            $made = $true

            Copy-Item -Path "$Build\*" -Destination $copy -Recurse
            foreach ($left in 'run', 'Logs', 'Configuration', 'Captures') { if (Test-Path -LiteralPath "$copy\$left") { Remove-Item -LiteralPath "$copy\$left" -Recurse -Force } }
            '{}' | Set-Content -LiteralPath "$copy\portable.json" -Encoding ascii
            New-Item -ItemType Directory -Path "$copy\Configuration" | Out-Null
            '{ "capture": { "hotkey": "", "resetHistoryHotkey": "" } }' | Set-Content -LiteralPath "$copy\Configuration\ServiceSettings.json" -Encoding ascii

            foreach ($switches in @('--register-task', '--autostart=on'), @('--register-task'), @('--register-task', '--autostart=off')) {
                $done = Invoke-Program "$copy\$program" $switches
                $report["$switches"] = [ordered]@{ exit = $done.Exit; says = $done.Says; atLogon = "$(Get-ServiceTaskXml)".Contains('<LogonTrigger>') }
                if ($done.Exit -ne 0) { throw "'$program $switches' ended with $($done.Exit): $($done.Says)" }
            }
            $report.xml = Get-ServiceTaskXml
            $report.ready = $true
        }
        catch { $report.error = "$_" }
        Publish 'prepared.json' $report

        # Until the other half has had enough, or is gone. What it may not ask of an elevated process it reads here.
        $until = (Get-Date).AddMinutes(20)
        while ($report.ready -and -not (Test-Path -LiteralPath "$Elevated\enough") -and (Get-Process -Id $Caller -ErrorAction SilentlyContinue) -and (Get-Date) -lt $until) {
            Start-Sleep -Milliseconds 500
            try {
                $now = [ordered]@{ terminal = (Get-ItemProperty -LiteralPath $startup -ErrorAction SilentlyContinue).DelegationTerminal }
                $service = Get-Process -Name ([IO.Path]::GetFileNameWithoutExtension($program)) -ErrorAction SilentlyContinue | Where-Object { $_.Path -and $_.Path.StartsWith("$copy\", 'OrdinalIgnoreCase') } | Select-Object -First 1
                if ($service) { $now.pid = $service.Id; $now.processor = $service.TotalProcessorTime.TotalSeconds; $now.memory = $service.WorkingSet64 / 1MB; $now.private = $service.PrivateMemorySize64 / 1MB; $now.priority = "$($service.PriorityClass)" }
                Publish 'measured.json' $now
            }
            catch { }
        }
    }
    catch { $end.problems += "waiting: $_" }
    finally {
        # Only where the change of the other half is still there; it does this itself as long as it runs.
        Undo 'the default terminal' {
            if ((Test-Path -LiteralPath "$Elevated\terminal.json") -and (Get-ItemProperty -LiteralPath $startup -ErrorAction SilentlyContinue).DelegationTerminal -eq $terminal) {
                Restore-DefaultTerminal (Get-Content -LiteralPath "$Elevated\terminal.json" -Raw | ConvertFrom-Json)
            }
        }
        Undo 'the variables of the user' { if (Test-Path -LiteralPath "$Elevated\environment.json") { Restore-UserVariables (Get-Content -LiteralPath "$Elevated\environment.json" -Raw | ConvertFrom-Json) } }
        if ($made) {
            Undo 'the service' { foreach ($process in Get-Ours) { $end.stopped += @($process.Name); Stop-Process -Id $process.ProcessId -Force }; if ($end.stopped) { Start-Sleep -Seconds 1 } }
            Undo 'the task, by the program' { if ("$(Get-ServiceTaskXml)".Contains($copy)) { $end.removed = (Invoke-Program "$copy\$program" @('--remove-task')).Says } }
            Undo 'the task, by Windows' { if ("$(Get-ServiceTaskXml)".Contains($copy)) { $end.removed = (Invoke-Program $schtasks @('/delete', '/tn', $name, '/f')).Says } }
            Undo 'the copy' {
                # A virus scanner may still read what was just written.
                for ($try = 1; Test-Path -LiteralPath $copy; $try++) { try { Remove-Item -LiteralPath $copy -Recurse -Force } catch { if ($try -ge 10) { throw }; Start-Sleep -Milliseconds 500 } }
            }
        }
        Undo 'the last look at the task' { $end.taskLeft = "$(Get-ServiceTaskXml)".Contains($copy) }
        Undo 'the last look at the copy' { $end.copyLeft = $made -and (Test-Path -LiteralPath $copy) }
        Undo 'the report' { Publish 'ended.json' $end }
        if (-not (Test-Path -LiteralPath "$Elevated\ended.json")) { '{ "problems": [ "the report could not be written" ], "taskLeft": true, "copyLeft": true }' | Set-Content -LiteralPath "$Elevated\ended.json" -Encoding ascii }
    }
    return
}

# ---------------------------------------------------------------------------------------------------------------------------------
Add-Type -TypeDefinition @'
using System; using System.Collections.Generic; using System.Diagnostics; using System.Runtime.InteropServices; using System.Text; using System.Threading;
public static class CfxDesktop {
    delegate bool Each(IntPtr w, IntPtr p);
    [DllImport("user32.dll")] static extern bool EnumWindows(Each e, IntPtr p);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr w);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowText(IntPtr w, StringBuilder s, int n);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr w, StringBuilder s, int n);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr w, out uint pid);
    [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr w, int a, out int v, int n);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern uint RegisterWindowMessage(string s);
    [DllImport("user32.dll", SetLastError = true)] static extern bool PostMessage(IntPtr w, uint m, IntPtr a, IntPtr b);
    static volatile bool on; static Thread thread; static readonly List<string> seen = new List<string>(); static int rounds;
    static HashSet<IntPtr> Visible(List<string> names, HashSet<IntPtr> known) {
        var now = new HashSet<IntPtr>();
        EnumWindows((w, p) => { if (IsWindowVisible(w)) { now.Add(w); if (known != null && known.Add(w)) names.Add(Describe(w)); } return true; }, IntPtr.Zero);
        return now;
    }
    static string Describe(IntPtr w) {
        var t = new StringBuilder(200); var c = new StringBuilder(200); uint pid; int cloaked; string n = "?";
        GetWindowText(w, t, 200); GetClassName(w, c, 200); GetWindowThreadProcessId(w, out pid); DwmGetWindowAttribute(w, 14, out cloaked, 4);
        try { n = Process.GetProcessById((int)pid).ProcessName; } catch { }
        return n + " (" + pid + "): \"" + t + "\", class " + c + (cloaked != 0 ? ", cloaked" : "");
    }
    // Every window that becomes visible, however shortly: all of them are looked at without a pause, which keeps one processor busy.
    // With a pause of a millisecond Windows makes it fifteen.
    public static void Watch() { var known = Visible(null, null); seen.Clear(); rounds = 0; on = true;
        thread = new Thread(() => { while (on) { Visible(seen, known); rounds++; Thread.Sleep(0); } }) { IsBackground = true, Priority = ThreadPriority.AboveNormal }; thread.Start(); }
    public static string[] Seen() { on = false; thread.Join(); return seen.ToArray(); }
    public static int Rounds { get { return rounds; } }
    // Whether a menu of the process is there to see: every menu of Windows is a window of this class.
    public static bool MenuOf(int pid) { bool found = false;
        EnumWindows((w, p) => { uint of; GetWindowThreadProcessId(w, out of); if (of == pid && IsWindowVisible(w)) { var c = new StringBuilder(200); GetClassName(w, c, 200); found |= c.ToString() == "#32768"; } return true; }, IntPtr.Zero); return found; }
    // The service's own hidden window, by its class.
    public static IntPtr WindowOf(int pid) { IntPtr found = IntPtr.Zero;
        EnumWindows((w, p) => { var c = new StringBuilder(200); GetClassName(w, c, 200); if (c.ToString().StartsWith("CapFrameX.Service." + pid + ".")) found = w; return true; }, IntPtr.Zero); return found; }
    // An empty name for none: that is what PowerShell makes of $null.
    public static int Post(IntPtr w, string name, uint number) { return PostMessage(w, !string.IsNullOrEmpty(name) ? RegisterWindowMessage(name) : number, IntPtr.Zero, IntPtr.Zero) ? 0 : Marshal.GetLastWin32Error(); }
}
'@

$failures = New-Object System.Collections.Generic.List[string]
function Step([string]$text) { Write-Host "`n$text" -ForegroundColor Cyan }
function Check([string]$what, [bool]$good, [string]$detail = '') {
    Write-Host ('  {0,-6} {1}{2}' -f $(if ($good) { 'ok' } else { 'FAILED' }), $what, $(if ($detail) { " - $detail" })) -ForegroundColor $(if ($good) { 'Green' } else { 'Red' })
    if (-not $good) { $failures.Add("$what $detail") }
}
# Not a plain Connect: Windows tries a closed port again for about two seconds.
function Test-Port([int]$port = 17337) { $c = New-Object Net.Sockets.TcpClient; try { $c.BeginConnect('127.0.0.1', $port, $null, $null).AsyncWaitHandle.WaitOne(100) -and $c.Connected } catch { $false } finally { $c.Dispose() } }

# What the elevated half says, once it says what is waited for; nothing where it never does.
function Wait-Measured([scriptblock]$wanted, [int]$seconds) {
    $until = (Get-Date).AddSeconds($seconds)
    while ((Get-Date) -lt $until) {
        $now = try { Get-Content -LiteralPath "$notes\measured.json" -Raw | ConvertFrom-Json } catch { }
        if ($now -and (& $wanted $now)) { return $now }
        Start-Sleep -Milliseconds 200
    }
}
function Get-OwnService { @(Get-Process -Name 'CapFrameX.Service.Windows' -ErrorAction SilentlyContinue | Where-Object { [CfxDesktop]::WindowOf($_.Id) -ne [IntPtr]::Zero }) }
function Invoke-Api([string]$path, [string]$method = 'Get', [int]$port = 17337) {
    $token = (Get-Content -LiteralPath "$folder\run\service.token" -Raw).Trim()
    Invoke-RestMethod "http://127.0.0.1:$port/api/$path" -Method $method -Headers @{ 'X-CapFrameX-Token' = $token } -TimeoutSec 5
}

# Runs the task as the frontend will; in a rehearsal what the task runs.
function Start-Task([string]$how) {
    if ($Rehearsal) { $script:direct = Start-Process "$folder\$starter" -PassThru; $null = $script:direct.Handle; return }
    $before = (Get-Task).Ran
    $run = Invoke-Program $schtasks @('/run', '/tn', $name)
    Check "$how`: a program without administrator rights may run the task" ($run.Exit -eq 0) $run.Says
    # Until the Task Scheduler has begun with it: before that the last result is still the one of the run before.
    $until = (Get-Date).AddSeconds(10)
    while ((Get-Task).Ran -eq $before -and (Get-Date) -lt $until) { Start-Sleep -Milliseconds 50 }
}

# How the task stands, as the frontend can ask: whether it runs, and what it ended with.
function Get-Task {
    if ($Rehearsal) { return [pscustomobject]@{ Ran = $script:direct.StartTime; Running = -not $script:direct.HasExited; Result = $(if ($script:direct.HasExited) { $script:direct.ExitCode }) } }
    $scheduler = New-Object -ComObject Schedule.Service
    $scheduler.Connect()
    $task = $scheduler.GetFolder('\').GetTask($name)
    [pscustomobject]@{ Ran = $task.LastRunTime; Running = $task.State -eq 4; Result = $task.LastTaskResult }
}
function Wait-Result([int]$seconds) {
    $until = (Get-Date).AddSeconds($seconds)
    do { Start-Sleep -Milliseconds 200; $task = Get-Task } while ($task.Running -and (Get-Date) -lt $until)
    $task
}

# Starts it, watches for windows and prompts, and says how long it took.
function Start-Watched([string]$how, [int]$port = 17337) {
    [CfxDesktop]::Watch()
    $clock = [Diagnostics.Stopwatch]::StartNew()
    Start-Task $how
    $prompt = $false
    while (-not (Test-Port $port) -and $clock.Elapsed.TotalSeconds -lt 30) { if (Get-Process -Name consent -ErrorAction SilentlyContinue) { $prompt = $true } }
    $answered = $clock.Elapsed.TotalSeconds
    $up = Test-Port $port
    Start-Sleep -Seconds 3
    $windows = @([CfxDesktop]::Seen() | Where-Object { $_ -match 'conhost|CapFrameX|WindowsTerminal|OpenConsole|ConsoleWindowClass|CASCADIA' })
    Check "$how`: it answers" $up ('after {0:0.0} s' -f $answered)
    Check "$how`: no prompt" (-not $prompt)
    Check "$how`: no window of it was ever visible" ($windows.Count -eq 0) ("looked {0} times; {1}" -f [CfxDesktop]::Rounds, $(if ($windows) { $windows -join '; ' } else { 'nothing' }))
    if (-not $up) { throw 'The service does not answer; its log is the next thing to read.' }
}
function Wait-Gone([double]$seconds, [int]$port = 17337) {
    $until = (Get-Date).AddSeconds($seconds)
    do { if (-not (Test-Port $port) -and (Get-OwnService).Count -eq 0) { return $true }; Start-Sleep -Milliseconds 100 } while ((Get-Date) -lt $until)
    $false
}

# Waits for Exit in the icon's menu. Says as it happens what the service writes into its log about it, and whether the menu is there to see:
# nobody clicked, no menu came and nothing was chosen look the same from outside.
function Wait-Exit([int]$service, [int]$seconds) {
    $saw = [pscustomobject]@{ Shown = [bool](Select-String -LiteralPath $log -SimpleMatch 'Tray icon shown.'); Clicks = 0; Menu = $false; Chosen = @(); Gone = $false }
    $read = @(Get-Content -LiteralPath $log).Count
    $open = $false
    $until = (Get-Date).AddSeconds($seconds)
    do {
        $now = [CfxDesktop]::MenuOf($service)
        if ($now -and -not $open) { $saw.Menu = $true; Write-Host '         The menu is there to see.' }
        $open = $now
        $saw.Gone = Wait-Gone 0.05
        $lines = @(Get-Content -LiteralPath $log)
        foreach ($line in $lines | Select-Object -Skip $read) {
            if ($line -notmatch '^\S+ (\S+) \[\w+\] \S+: (Tray .*|Tray: .*)$') { continue }
            Write-Host "         $($Matches[1])  $($Matches[2])"
            if ($Matches[2] -like 'Tray icon clicked*') { $saw.Clicks++ }
            if ($Matches[2] -match '^Tray: (\S+)\.$') { $saw.Chosen += $Matches[1] }
        }
        $read = $lines.Count
    } while (-not $saw.Gone -and (Get-Date) -lt $until)
    $saw
}

# The icon, looked at by somebody, and Exit; without it the script ends the service itself.
function Test-Icon([int]$service, [int]$seconds) {
    Write-Host '         The CapFrameX icon, blue with a white C and a green X, sharp. Windows 11 puts a new one under the arrow beside the clock.'
    Write-Host '         While the mouse rests on it: "CapFrameX - no game".'
    if (Get-Process -Name CapFrameX -ErrorAction SilentlyContinue) { Write-Host '         A CapFrameX 1.9 runs as well. Its icon looks the same and says only "CapFrameX": that is the wrong one.' -ForegroundColor Yellow }
    Write-Host '         A click with either button opens the menu: Open CapFrameX (bold, grey) / Start capture (grey) / Show overlay (grey) / Exit.'
    Write-Host "         A click elsewhere closes it. Then choose Exit in it. ($seconds seconds, then the script ends the service itself.)" -ForegroundColor Yellow
    $saw = Wait-Exit $service $seconds
    Check 'the service has shown its icon' $saw.Shown
    if ($saw.Clicks -eq 0) { Check 'a click on it reached the service' $false 'nobody clicked it, or Windows did not pass the click on' }
    else {
        Check 'a click on it reached the service' $true "clicks: $($saw.Clicks)"
        Check 'the menu was there to see' $saw.Menu
        Check 'Exit was chosen' ($saw.Chosen -contains 'exit') $(if ($saw.Chosen) { "chosen: $($saw.Chosen -join ', ')" } else { 'nothing was chosen' })
    }
    Check 'Exit ended the service' ($saw.Gone -and $saw.Chosen -contains 'exit')
    if (-not $saw.Gone) { Invoke-Api 'app/shutdown' 'Post' | Out-Null; Wait-Gone 10 | Out-Null }
}

# What is left of a service that has ended, and what the task has of it.
function Test-End {
    Check 'token and port are gone' (-not (Test-Path -LiteralPath "$folder\run\service.token") -and -not (Test-Path -LiteralPath "$folder\run\service.port"))
    Check 'the log ends with its end' ((Get-Content -LiteralPath $log -Tail 1) -match 'Ended\.$')
    $result = (Wait-Result 10).Result
    Check 'the task ended with the exit code of the service, 0' ($result -eq 0) "$result"
}

if ($Icon -and $Rehearsal) { throw 'A rehearsal has no icon.' }
if (([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole('Administrators')) { throw 'Run this in a window without administrator rights: that is what it tests.' }
if (Test-Port) { throw 'Something answers on port 17337 already. End the CapFrameX service first.' }
$Build = (Resolve-Path -LiteralPath $Build).Path
if (-not $Icon -and (Test-Port $otherPort)) { throw "Something answers on port $otherPort, which step 7 needs." }
if (-not (Test-Path -LiteralPath "$Build\$program")) { throw "There is no $program in '$Build'. Build CapFrameX.Service.Windows in Release first." }
if (-not (Test-Path -LiteralPath "$Build\$starter")) { throw "There is no $starter in '$Build'. Build native\CapFrameX.Service.Start with msbuild first, then the service again." }

$folder = if ($Rehearsal) { $Build } else { $copy }
$log = "$folder\Logs\CapFrameX.Service.log"
$notes = Join-Path ([IO.Path]::GetTempPath()) "cfx-w1-$PID"
New-Item -ItemType Directory -Path $notes | Out-Null
$helper = $null
$taken = $null

try {
    if (-not $Rehearsal) {
        Step '1  A copy only administrators can change, and its task (this asks once)'
        $helper = Start-Process powershell.exe -Verb RunAs -WindowStyle Hidden -PassThru -ArgumentList "-NoProfile -ExecutionPolicy Bypass -File `"$PSCommandPath`" -Build `"$Build`" -Target `"$Target`" -Elevated `"$notes`" -Caller $PID"
        $until = (Get-Date).AddMinutes(2)
        while (-not (Test-Path -LiteralPath "$notes\prepared.json")) { if ((Get-Date) -gt $until -or (Test-Path -LiteralPath "$notes\ended.json")) { throw 'The elevated half does not answer.' }; Start-Sleep -Milliseconds 200 }
        $prepared = Get-Content -LiteralPath "$notes\prepared.json" -Raw | ConvertFrom-Json
        if ($prepared.error) { throw $prepared.error }
        $on, $kept, $off = $prepared.'--register-task --autostart=on', $prepared.'--register-task', $prepared.'--register-task --autostart=off'
        Check 'registered with the start at logon' ($on.exit -eq 0 -and $on.atLogon) $on.says
        Check 'registered anew, and that stays' ($kept.exit -eq 0 -and $kept.atLogon) $kept.says
        Check 'registered on demand only' ($off.exit -eq 0 -and -not $off.atLogon) $off.says
        foreach ($line in '<RunLevel>HighestAvailable</RunLevel>', '<Priority>5</Priority>', '<ExecutionTimeLimit>PT0S</ExecutionTimeLimit>', '<AllowStartOnDemand>true</AllowStartOnDemand>', '<MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy>') {
            # What equals the default is left out of the XML by some versions of Windows.
            Check "the task has $line" ($prepared.xml.Contains($line) -or ($line -match 'AllowStartOnDemand|IgnoreNew' -and $prepared.xml -notmatch ($line -replace '<(\w+)>.*', '<$1>')))
        }
    }

    if ($Icon) {
        Step '2  To look at: the icon at the right end of the taskbar'
        Start-Task 'for the icon'
        $until = (Get-Date).AddSeconds(30)
        while (-not (Test-Port) -and (Get-Date) -lt $until) { Start-Sleep -Milliseconds 100 }
        if (-not (Test-Port)) { throw 'The service does not answer; its log is the next thing to read.' }
        Test-Icon (Get-OwnService)[0].Id 300
        Test-End
        return
    }

    Step '2  Started on demand'
    Start-Watched 'first start'
    $service = (Get-OwnService)[0]
    Check 'health' ((Invoke-Api 'health').status -eq 'Healthy')
    Start-Sleep -Seconds 5
    if (-not $Rehearsal) {
        # Read by the elevated half: Windows does not say this about an elevated process to a window without rights.
        $measured = Wait-Measured { param($now) $now.pid -eq $service.Id } 10
        if ($measured) { Write-Host ('         processor time so far {0:0.0} s, working set {1:0} MB, private bytes {2:0} MB' -f $measured.processor, $measured.memory, $measured.private) }
        else { Write-Host '         Processor time and memory were not measured: the elevated half said nothing about this process.' }
        Check 'normal priority, which PresentMon inherits' ($measured.priority -eq 'Normal') "$($measured.priority)"

        Invoke-Program $schtasks @('/run', '/tn', $name) | Out-Null
        Start-Sleep -Seconds 2
        Check 'the task run again starts no second one' ((Get-OwnService).Count -eq 1)
    }
    Check 'as long as the service runs, so does the task' (Get-Task).Running

    Step '3  A taskbar created anew, told by a program with fewer rights'
    $window = [CfxDesktop]::WindowOf($service.Id)
    if (-not $Rehearsal) { Check 'any other message is held back by Windows (error 5)' ([CfxDesktop]::Post($window, '', 0x8333) -eq 5) }
    Check '"TaskbarCreated" is let through' ([CfxDesktop]::Post($window, 'TaskbarCreated', 0) -eq 0)
    Start-Sleep -Seconds 1
    if (-not $Rehearsal) { Check 'and the icon was added again' ((Select-String -LiteralPath $log -SimpleMatch 'The taskbar is there anew.').Count -eq 1 -and (Select-String -LiteralPath $log -SimpleMatch 'Tray icon shown.').Count -eq 2) }

    if (-not $Rehearsal) {
        Step '4  To look at: the icon at the right end of the taskbar'
        Test-Icon $service.Id 90
    }
    else { Invoke-Api 'app/shutdown' 'Post' | Out-Null; Check 'the shutdown ended it' (Wait-Gone 10) }
    Test-End

    Step '5  Windows Terminal as the default terminal'
    $before = Get-ItemProperty -LiteralPath $startup -ErrorAction SilentlyContinue
    $set = $before.DelegationTerminal
    $decides = -not $set -or $set -match '^\{[0-]+\}$'
    if (-not (Get-Command wt.exe -ErrorAction SilentlyContinue)) { Write-Host '         Windows Terminal is not installed; nothing to test.' }
    elseif ($set -eq $terminal) { Write-Host '         It is the default already: step 2 was with it.' }
    elseif ($Rehearsal) { Write-Host "         The default is '$set'; a rehearsal changes no setting." }
    else {
        if ($decides) { Write-Host '         No terminal is set, so Windows decides, and with Windows Terminal installed it very likely takes that: then step 2 was with it already. To be certain it is set for one start.' }
        else { Write-Host "         The default is '$set'. Windows Terminal is set for one start." }

        [ordered]@{ KeyWasThere = [bool]$before; DelegationConsole = $before.DelegationConsole; DelegationTerminal = $set } | ConvertTo-Json | Set-Content -LiteralPath "$notes\terminal.json" -Encoding utf8
        if (-not $before) { New-Item -Path $startup -Force | Out-Null }
        Set-ItemProperty -LiteralPath $startup -Name DelegationConsole -Value $console
        Set-ItemProperty -LiteralPath $startup -Name DelegationTerminal -Value $terminal

        if (Wait-Measured { param($now) $now.terminal -eq $terminal } 10) {
            Start-Watched 'with Windows Terminal'
            Invoke-Api 'app/shutdown' 'Post' | Out-Null
            Check 'the shutdown ended it' (Wait-Gone 10)
        }
        else { Check 'the setting reaches other programs' $false 'only this window sees it, so nothing was tested here. Run the script in an ordinary PowerShell window, not in a shell inside another app.' }
    }

    Step '6  A service that cannot start: its port is taken'
    $taken = New-Object Net.Sockets.TcpListener([Net.IPAddress]::Loopback, 17337)
    $taken.Start()
    Start-Task 'with the port taken'
    $result = (Wait-Result 30).Result
    $taken.Stop(); $taken = $null
    Check 'the exit code of the service, 3, is the last result of the task' ($result -eq 3) "$result"

    Step '7  Variables of the user'
    # The second shows that they reach the task at all, and that the one that may come through does.
    $changed = @(
        [ordered]@{ name = 'Logging__LogLevel__Default'; set = 'Debug'; before = $null }
        [ordered]@{ name = 'CAPFRAMEX_SERVICE_PORT'; set = "$otherPort"; before = $null })
    $lines = @(Get-Content -LiteralPath $log).Count
    if ($Rehearsal) { foreach ($one in $changed) { Set-Item "env:$($one.name)" $one.set } }
    else {
        foreach ($one in $changed) { $one.before = Get-UserVariable $one.name }
        $changed | ConvertTo-Json | Set-Content -LiteralPath "$notes\environment.json" -Encoding utf8
        foreach ($one in $changed) { Set-UserVariable $one.name $one.set }
    }
    $port = $otherPort
    try { Start-Watched 'with two variables of the user' $otherPort }
    catch { if (Test-Port) { $port = 17337 } else { throw } }
    finally {
        if ($Rehearsal) { foreach ($one in $changed) { Remove-Item "env:$($one.name)" -ErrorAction SilentlyContinue } }
        else { Restore-UserVariables $changed }
    }
    Check 'the port came through, so the task hands the variables over' ($port -eq $otherPort) "it answers on $port"
    Invoke-Api 'app/shutdown' 'Post' $port | Out-Null
    Check 'the shutdown ended it' (Wait-Gone 10 $port)
    $debug = @(Get-Content -LiteralPath $log | Select-Object -Skip $lines | Where-Object { $_ -match '\[(DBG|VRB)\]' }).Count
    Check 'the other one did not: the starter left it out' ($debug -eq 0) "$debug lines of level Debug"
    if (-not $Rehearsal) { Check 'both are what they were' (-not ($changed | Where-Object { (Get-UserVariable $_.name) -ne $_.before })) }

    if (-not $Rehearsal) {
        Step '8  "End" in the Task Scheduler (to know, nothing here can fail)'
        Start-Task 'for the end'
        $until = (Get-Date).AddSeconds(30)
        while (-not (Test-Port) -and (Get-Date) -lt $until) { Start-Sleep -Milliseconds 100 }
        $clock = [Diagnostics.Stopwatch]::StartNew()
        $said = Invoke-Program $schtasks @('/end', '/tn', $name)
        $task = Wait-Result 30
        Write-Host ('         schtasks /end: exit {0}; the task ended after {1:0.0} s with 0x{2:X}' -f $said.Exit, $clock.Elapsed.TotalSeconds, $task.Result)
        Start-Sleep -Seconds 2
        $ended = (Get-Content -LiteralPath $log -Tail 1) -match 'Ended\.$'
        if (Test-Port) {
            Write-Host '         The service goes on: it left the task''s job. It ends with Exit in its menu, or by the API.' -ForegroundColor Yellow
            Invoke-Api 'app/shutdown' 'Post' | Out-Null
            Wait-Gone 10 | Out-Null
        }
        elseif ($ended) { Write-Host '         The service ended too, in order.' -ForegroundColor Yellow }
        else { Write-Host '         The service was ended with it, without a chance to put anything back: it stayed in the task''s job.' -ForegroundColor Yellow }
    }
}
catch { Write-Host "`n$_" -ForegroundColor Red; $failures.Add("$_") }
finally {
    Step 'Putting everything back'
    try { if ($taken) { $taken.Stop() } } catch { $failures.Add("The taken port: $_") }
    try { if (Test-Path -LiteralPath "$notes\environment.json") { Restore-UserVariables (Get-Content -LiteralPath "$notes\environment.json" -Raw | ConvertFrom-Json) } } catch { $failures.Add("The variables of the user: $_") }
    try {
        if (Test-Path -LiteralPath "$notes\terminal.json") {
            Restore-DefaultTerminal (Get-Content -LiteralPath "$notes\terminal.json" -Raw | ConvertFrom-Json)
        }
    }
    catch { $failures.Add("The default terminal: $_") }
    if ($helper) {
        try { if (Test-Path -LiteralPath "$folder\Logs\CapFrameX.Service.log") { Copy-Item -LiteralPath "$folder\Logs\CapFrameX.Service.log" "$notes\service.log" } } catch { $failures.Add("The service's log: $_") }
        New-Item -ItemType File -Path "$notes\enough" | Out-Null
        $until = (Get-Date).AddSeconds(60)
        while (-not (Test-Path -LiteralPath "$notes\ended.json") -and (Get-Date) -lt $until) { Start-Sleep -Milliseconds 200 }
        $ended = if (Test-Path -LiteralPath "$notes\ended.json") { Get-Content -LiteralPath "$notes\ended.json" -Raw | ConvertFrom-Json }
        Check 'the task is gone' ($ended -and -not $ended.taskLeft) $ended.removed
        Check 'the copy is gone' ($ended -and -not $ended.copyLeft)
        foreach ($problem in $ended.problems) { Check 'every step of the clean-up' $false $problem }
    }
    elseif ($Rehearsal -and (Test-Port)) { Invoke-Api 'app/shutdown' 'Post' | Out-Null; Wait-Gone 10 | Out-Null }
    Check 'nothing answers on the port' (-not (Test-Port))
    Write-Host "`nNotes and the service's log: $notes"
    if ($failures.Count) { Write-Host "$($failures.Count) FAILED:`n  $($failures -join "`n  ")" -ForegroundColor Red } else { Write-Host 'Everything as expected.' -ForegroundColor Green }
}
