<#
.SYNOPSIS
The service through its scheduled task, on a real PC (Windows service plan 2.2, work package W1).

.DESCRIPTION
What no test can do without administrator rights and without showing somebody something:

  1. a copy of the build in "Program Files\CapFrameX W1 Test", where only administrators can write, and the task registered by the
     program itself
  2. the task started from a program without administrator rights: no prompt, no window, not even for a moment
  3. the icon in the notification area, its menu, and Exit
  4. a taskbar that is created anew, told by a program with fewer rights than the service
  5. the same with Windows Terminal as the default terminal, where it is not already

One UAC prompt, about three minutes. Run it with no CapFrameX 2.0 service running, in an ordinary PowerShell window without
administrator rights: not in a shell inside another app, some of which keep changes of the registry to themselves (step 5).
The copy is portable: it touches no setting, no capture and no log of an installed CapFrameX. No hotkey is taken.

Whatever happens - an error, Ctrl+C, the window closed - a second, elevated PowerShell puts everything back: the service ends, the
task and the copy are removed. The default terminal is put back by this window, and by the other one if this one is gone.

.PARAMETER Build
The Release output of CapFrameX.Service.Windows.

.PARAMETER ProbeEnvironment
Shows whether the service takes environment variables from the user's registry when the task starts it: sets
Logging__LogLevel__Default=Debug for the user, starts it once, and removes it again.

.PARAMETER Target
Where the copy goes; the folder must not be there yet. From one that a user can write to the program refuses to register its task, so
together with -Elevated this is a way to try the clean-up without rights.

.PARAMETER Rehearsal
Without a task, a prompt or a copy: starts the build as the task would, to check this script itself. Needs a build that runs
without administrator rights; there is none in the repository.
#>
param(
    [string]$Build = "$PSScriptRoot\..\src\CapFrameX.Service.Windows\bin\Release\net11.0-windows",
    [switch]$ProbeEnvironment,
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
    // The service's own hidden window, by its class.
    public static IntPtr WindowOf(int pid) { IntPtr found = IntPtr.Zero;
        EnumWindows((w, p) => { var c = new StringBuilder(200); GetClassName(w, c, 200); if (c.ToString().StartsWith("CapFrameX.Service." + pid + ".")) found = w; return true; }, IntPtr.Zero); return found; }
    public static int Post(IntPtr w, string name, uint number) { return PostMessage(w, name != null ? RegisterWindowMessage(name) : number, IntPtr.Zero, IntPtr.Zero) ? 0 : Marshal.GetLastWin32Error(); }
}
'@

$failures = New-Object System.Collections.Generic.List[string]
function Step([string]$text) { Write-Host "`n$text" -ForegroundColor Cyan }
function Check([string]$what, [bool]$good, [string]$detail = '') {
    Write-Host ('  {0,-6} {1}{2}' -f $(if ($good) { 'ok' } else { 'FAILED' }), $what, $(if ($detail) { " - $detail" })) -ForegroundColor $(if ($good) { 'Green' } else { 'Red' })
    if (-not $good) { $failures.Add("$what $detail") }
}
# Not a plain Connect: Windows tries a closed port again for about two seconds.
function Test-Port { $c = New-Object Net.Sockets.TcpClient; try { $c.BeginConnect('127.0.0.1', 17337, $null, $null).AsyncWaitHandle.WaitOne(100) -and $c.Connected } catch { $false } finally { $c.Dispose() } }

# What the elevated half says, once it says what is waited for; nothing where it never does.
function Wait-Measured([scriptblock]$wanted, [int]$seconds) {
    $until = (Get-Date).AddSeconds($seconds)
    while ((Get-Date) -lt $until) {
        $now = try { Get-Content -LiteralPath "$notes\measured.json" -Raw | ConvertFrom-Json } catch { }
        if ($now -and (& $wanted $now)) { return $now }
        Start-Sleep -Milliseconds 200
    }
}
function Get-OwnService { @(Get-Process -Name $(if ($Rehearsal) { 'dotnet' } else { 'CapFrameX.Service.Windows' }) -ErrorAction SilentlyContinue | Where-Object { [CfxDesktop]::WindowOf($_.Id) -ne [IntPtr]::Zero }) }
function Invoke-Api([string]$path, [string]$method = 'Get') {
    $token = (Get-Content -LiteralPath "$folder\run\service.token" -Raw).Trim()
    Invoke-RestMethod "http://127.0.0.1:17337/api/$path" -Method $method -Headers @{ 'X-CapFrameX-Token' = $token } -TimeoutSec 5
}

# Starts it as the frontend will, watches for windows and prompts, and says how long it took.
function Start-Watched([string]$how) {
    [CfxDesktop]::Watch()
    $clock = [Diagnostics.Stopwatch]::StartNew()
    if ($Rehearsal) { Start-Process "$env:SystemRoot\System32\conhost.exe" "--headless dotnet `"$folder\CapFrameX.Service.Windows.dll`" --background --no-tray-icon" -WorkingDirectory $folder }
    else {
        $run = Invoke-Program $schtasks @('/run', '/tn', $name)
        Check "$how`: a program without administrator rights may run the task" ($run.Exit -eq 0) $run.Says
    }
    $prompt = $false
    while (-not (Test-Port) -and $clock.Elapsed.TotalSeconds -lt 30) { if (Get-Process -Name consent -ErrorAction SilentlyContinue) { $prompt = $true } }
    $answered = $clock.Elapsed.TotalSeconds
    $up = Test-Port
    Start-Sleep -Seconds 3
    $windows = @([CfxDesktop]::Seen() | Where-Object { $_ -match 'conhost|CapFrameX|WindowsTerminal|OpenConsole|ConsoleWindowClass|CASCADIA' -or $Rehearsal -and $_ -match 'dotnet' })
    Check "$how`: it answers" $up ('after {0:0.0} s' -f $answered)
    Check "$how`: no prompt" (-not $prompt)
    Check "$how`: no window of it was ever visible" ($windows.Count -eq 0) ("looked {0} times; {1}" -f [CfxDesktop]::Rounds, $(if ($windows) { $windows -join '; ' } else { 'nothing' }))
    if (-not $up) { throw 'The service does not answer; its log is the next thing to read.' }
}
function Wait-Gone([int]$seconds) {
    $until = (Get-Date).AddSeconds($seconds)
    while ((Get-Date) -lt $until) { if (-not (Test-Port) -and (Get-OwnService).Count -eq 0) { return $true }; Start-Sleep -Milliseconds 100 }
    $false
}

if (([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole('Administrators')) { throw 'Run this in a window without administrator rights: that is what it tests.' }
if (Test-Port) { throw 'Something answers on port 17337 already. End the CapFrameX service first.' }
$Build = (Resolve-Path -LiteralPath $Build).Path
if (-not (Test-Path -LiteralPath "$Build\$program")) { throw "There is no $program in '$Build'. Build CapFrameX.Service.Windows in Release first." }

$folder = if ($Rehearsal) { $Build } else { $copy }
$notes = Join-Path ([IO.Path]::GetTempPath()) "cfx-w1-$PID"
New-Item -ItemType Directory -Path $notes | Out-Null
$helper = $null
$environmentSet = $false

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
            Check "the task has $line" ($prepared.xml.Contains($line) -or $line -match 'AllowStartOnDemand|IgnoreNew' -and $prepared.xml -notmatch ($line -replace '<(\w+)>.*', '<$1>'))
        }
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

    Step '3  A taskbar created anew, told by a program with fewer rights'
    $window = [CfxDesktop]::WindowOf($service.Id)
    if (-not $Rehearsal) { Check 'any other message is held back by Windows (error 5)' ([CfxDesktop]::Post($window, $null, 0x8333) -eq 5) }
    Check '"TaskbarCreated" is let through' ([CfxDesktop]::Post($window, 'TaskbarCreated', 0) -eq 0)
    Start-Sleep -Seconds 1
    $log = "$folder\Logs\CapFrameX.Service.log"
    if (-not $Rehearsal) { Check 'and the icon was added again' ((Select-String -LiteralPath $log -SimpleMatch 'The taskbar is there anew.').Count -eq 1 -and (Select-String -LiteralPath $log -SimpleMatch 'Tray icon shown.').Count -eq 2) }

    if (-not $Rehearsal) {
        Step '4  To look at: the icon at the right end of the taskbar (perhaps under the arrow)'
        Write-Host '         The CapFrameX icon, blue with a white C and a green X, sharp. Beside it, while the mouse rests on it: "CapFrameX - no game".'
        Write-Host '         A click with either button opens the menu: Open CapFrameX (bold, grey) / Start capture (grey) / Show overlay (grey) / Exit.'
        Write-Host '         A click elsewhere closes it. Then choose Exit in it. (Ninety seconds, then the script ends the service itself.)' -ForegroundColor Yellow
        $gone = Wait-Gone 90
        Check 'Exit ended the service' $gone
        if (-not $gone) { Invoke-Api 'app/shutdown' 'Post' | Out-Null; Wait-Gone 10 | Out-Null }
    }
    else { Invoke-Api 'app/shutdown' 'Post' | Out-Null; Check 'the shutdown ended it' (Wait-Gone 10) }
    Check 'token and port are gone' (-not (Test-Path -LiteralPath "$folder\run\service.token") -and -not (Test-Path -LiteralPath "$folder\run\service.port"))
    Check 'the log ends with its end' ((Get-Content -LiteralPath $log -Tail 1) -match 'Ended\.$')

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

    if ($ProbeEnvironment) {
        Step '6  Does the service take variables from the user''s registry?'
        if ([Environment]::GetEnvironmentVariable('Logging__LogLevel__Default', 'User')) { throw 'Logging__LogLevel__Default is set already.' }
        $environmentSet = $true
        [Environment]::SetEnvironmentVariable('Logging__LogLevel__Default', 'Debug', 'User')
        $lines = (Get-Content -LiteralPath $log).Count
        Start-Watched 'with a variable of the user'
        Invoke-Api 'app/shutdown' 'Post' | Out-Null
        Wait-Gone 10 | Out-Null
        $debug = @(Get-Content -LiteralPath $log | Select-Object -Skip $lines | Where-Object { $_ -match '\[DBG\]' }).Count
        Write-Host "         $debug lines of level Debug: $(if ($debug) { 'yes. So the variables of the profiler and of the .NET host reach it as well, and with them any program of the user.' } else { 'no.' })" -ForegroundColor Yellow
    }
}
catch { Write-Host "`n$_" -ForegroundColor Red; $failures.Add("$_") }
finally {
    Step 'Putting everything back'
    try { if ($environmentSet) { [Environment]::SetEnvironmentVariable('Logging__LogLevel__Default', $null, 'User') } } catch { $failures.Add("Logging__LogLevel__Default of the user: $_") }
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
