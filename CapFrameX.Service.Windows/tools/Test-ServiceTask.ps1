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

One UAC prompt, about three minutes. Run it in a window without administrator rights and with no CapFrameX 2.0 service running.
The copy is portable: it touches no setting, no capture and no log of an installed CapFrameX. No hotkey is taken.

Whatever happens - an error, Ctrl+C, the window closed - a second, elevated PowerShell puts everything back: the service ends, the
task and the copy are removed. The default terminal is put back by this window, and by the other one if this one is gone.

.PARAMETER Build
The Release output of CapFrameX.Service.Windows.

.PARAMETER ProbeEnvironment
Shows whether the service takes environment variables from the user's registry when the task starts it: sets
Logging__LogLevel__Default=Debug for the user, starts it once, and removes it again.

.PARAMETER Rehearsal
Without a task, a prompt or a copy: starts the build as the task would, to check this script itself. Needs a build that runs
without administrator rights; there is none in the repository.
#>
param(
    [string]$Build = "$PSScriptRoot\..\src\CapFrameX.Service.Windows\bin\Release\net11.0-windows",
    [switch]$ProbeEnvironment,
    [switch]$Rehearsal,
    [string]$Elevated,
    [int]$Caller
)

$ErrorActionPreference = 'Stop'
$name = 'CapFrameX Service'
$copy = Join-Path $env:ProgramFiles 'CapFrameX W1 Test'
$program = 'CapFrameX.Service.Windows.exe'
$startup = 'HKCU:\Console\%%Startup'
$terminal = '{E12CFF52-A866-4C77-9A90-F570A7AA2C6B}'
$console = '{2EACA947-7F5F-4CFA-BA87-8F7FBEEFBE69}'

function Get-ServiceTaskXml { (& "$env:SystemRoot\System32\schtasks.exe" /query /tn $name /xml 2>$null) -join "`n" }

# ---------------------------------------------------------------------------------------------------------------------------------
# The elevated half: prepares, waits, puts back. It takes no orders but "enough".
if ($Elevated) {
    $report = [ordered]@{}
    try {
        if (Test-Path -LiteralPath $copy) { throw "'$copy' is already there." }
        if (Get-ServiceTaskXml) { throw "There is already a task '$name'." }

        Copy-Item -LiteralPath $Build -Destination $copy -Recurse
        foreach ($left in 'run', 'Logs', 'Configuration', 'Captures') { Remove-Item -LiteralPath "$copy\$left" -Recurse -Force -ErrorAction SilentlyContinue }
        '{}' | Set-Content -LiteralPath "$copy\portable.json" -Encoding ascii
        New-Item -ItemType Directory -Path "$copy\Configuration" | Out-Null
        '{ "capture": { "hotkey": "", "resetHistoryHotkey": "" } }' | Set-Content -LiteralPath "$copy\Configuration\ServiceSettings.json" -Encoding ascii

        foreach ($switches in @('--register-task', '--autostart=on'), @('--register-task'), @('--register-task', '--autostart=off')) {
            $said = & "$copy\$program" @switches 2>&1 | Out-String
            $report["$switches"] = [ordered]@{ exit = $LASTEXITCODE; says = $said.Trim(); atLogon = (Get-ServiceTaskXml) -match '<LogonTrigger>' }
        }
        $report.xml = Get-ServiceTaskXml
        $report.ready = $true
    }
    catch { $report.error = "$_" }
    $report | ConvertTo-Json -Depth 5 | Set-Content -LiteralPath "$Elevated\prepared.tmp" -Encoding utf8
    Rename-Item -LiteralPath "$Elevated\prepared.tmp" 'prepared.json'

    $until = (Get-Date).AddMinutes(20)
    while (-not (Test-Path -LiteralPath "$Elevated\enough") -and (Get-Process -Id $Caller -ErrorAction SilentlyContinue) -and (Get-Date) -lt $until) { Start-Sleep -Milliseconds 200 }

    $end = [ordered]@{}
    if (Test-Path -LiteralPath "$Elevated\terminal.json") {
        $before = Get-Content -LiteralPath "$Elevated\terminal.json" -Raw | ConvertFrom-Json
        foreach ($value in 'DelegationConsole', 'DelegationTerminal') { if ($before.$value) { Set-ItemProperty -LiteralPath $startup -Name $value -Value $before.$value } else { Remove-ItemProperty -LiteralPath $startup -Name $value -ErrorAction SilentlyContinue } }
    }
    if ($report.ready -or -not $report.error -or (Test-Path -LiteralPath "$copy\$program")) {
        # Only processes that run from the copy.
        Get-CimInstance Win32_Process | Where-Object { $_.ExecutablePath -and $_.ExecutablePath.StartsWith("$copy\", 'OrdinalIgnoreCase') } | ForEach-Object { $end.killed += @($_.Name); Stop-Process -Id $_.ProcessId -Force }
        Start-Sleep -Milliseconds 500
        $end.removed = (& "$copy\$program" --remove-task 2>&1 | Out-String).Trim()
        if ((Get-ServiceTaskXml) -like "*$copy*") { & "$env:SystemRoot\System32\schtasks.exe" /delete /tn $name /f | Out-Null }
        Remove-Item -LiteralPath $copy -Recurse -Force -ErrorAction Continue
    }
    $end.taskLeft = [bool](Get-ServiceTaskXml); $end.copyLeft = Test-Path -LiteralPath $copy
    $end | ConvertTo-Json | Set-Content -LiteralPath "$Elevated\ended.tmp" -Encoding utf8
    Rename-Item -LiteralPath "$Elevated\ended.tmp" 'ended.json'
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
    // Every window that becomes visible, however shortly: all of them are looked at about a thousand times a second.
    public static void Watch() { var known = Visible(null, null); seen.Clear(); rounds = 0; on = true;
        thread = new Thread(() => { while (on) { Visible(seen, known); rounds++; Thread.Sleep(1); } }) { IsBackground = true, Priority = ThreadPriority.AboveNormal }; thread.Start(); }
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
function Test-Port { $c = New-Object Net.Sockets.TcpClient; try { $c.Connect('127.0.0.1', 17337); $true } catch { $false } finally { $c.Dispose() } }
function Get-Service2 { @(Get-Process -Name 'CapFrameX.Service.Windows', $(if ($Rehearsal) { 'dotnet' } else { 'CapFrameX.Service.Windows' }) -ErrorAction SilentlyContinue | Where-Object { [CfxDesktop]::WindowOf($_.Id) -ne [IntPtr]::Zero }) }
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
        $said = & "$env:SystemRoot\System32\schtasks.exe" /run /tn $name 2>&1 | Out-String
        Check "$how`: a program without administrator rights may run the task" ($LASTEXITCODE -eq 0) $said.Trim()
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
    while ((Get-Date) -lt $until) { if (-not (Test-Port) -and (Get-Service2).Count -eq 0) { return $true }; Start-Sleep -Milliseconds 100 }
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
$terminalSet = $false

try {
    if (-not $Rehearsal) {
        Step '1  A copy only administrators can change, and its task (this asks once)'
        $helper = Start-Process powershell.exe -Verb RunAs -WindowStyle Hidden -PassThru -ArgumentList "-NoProfile -ExecutionPolicy Bypass -File `"$PSCommandPath`" -Build `"$Build`" -Elevated `"$notes`" -Caller $PID"
        $until = (Get-Date).AddMinutes(2)
        while (-not (Test-Path -LiteralPath "$notes\prepared.json")) { if ((Get-Date) -gt $until) { throw 'The elevated half does not answer.' }; Start-Sleep -Milliseconds 200 }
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
    $service = (Get-Service2)[0]
    Check 'health' ((Invoke-Api 'health').status -eq 'Healthy')
    Start-Sleep -Seconds 5
    $service.Refresh()
    Write-Host ('         processor time so far {0:0.0} s, memory {1:0} MB, of it private {2:0} MB, priority {3}' -f $service.TotalProcessorTime.TotalSeconds, ($service.WorkingSet64 / 1MB), ($service.PrivateMemorySize64 / 1MB), $service.BasePriority)
    Check 'normal priority, which PresentMon inherits' ($service.BasePriority -eq 8)
    if (-not $Rehearsal) {
        & "$env:SystemRoot\System32\schtasks.exe" /run /tn $name | Out-Null
        Start-Sleep -Seconds 2
        Check 'the task run again starts no second one' ((Get-Service2).Count -eq 1)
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
    $build11 = [Environment]::OSVersion.Version.Build
    if (-not (Get-Command wt.exe -ErrorAction SilentlyContinue)) { Write-Host '         Windows Terminal is not installed; nothing to test.' }
    elseif ($before.DelegationTerminal -eq $terminal) { Write-Host '         It is the default already: step 2 was with it.' }
    else {
        Write-Host "         The default is '$($before.DelegationTerminal)' (nothing or zeros: Windows decides; build $build11). Set for one start."
        if (-not $before) { New-Item -Path $startup -Force | Out-Null }
        [ordered]@{ DelegationConsole = $before.DelegationConsole; DelegationTerminal = $before.DelegationTerminal } | ConvertTo-Json | Set-Content -LiteralPath "$notes\terminal.json" -Encoding utf8
        $terminalSet = $true
        Set-ItemProperty -LiteralPath $startup -Name DelegationConsole -Value $console
        Set-ItemProperty -LiteralPath $startup -Name DelegationTerminal -Value $terminal
        Start-Watched 'with Windows Terminal'
        Invoke-Api 'app/shutdown' 'Post' | Out-Null
        Check 'the shutdown ended it' (Wait-Gone 10)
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
        Write-Host "         $debug lines of level Debug: $(if ($debug) { 'yes. So any program of the user can set DOTNET_STARTUP_HOOKS and run in the service.' } else { 'no.' })" -ForegroundColor Yellow
    }
}
catch { Write-Host "`n$_" -ForegroundColor Red; $failures.Add("$_") }
finally {
    Step 'Putting everything back'
    if ($environmentSet) { [Environment]::SetEnvironmentVariable('Logging__LogLevel__Default', $null, 'User') }
    if ($terminalSet) {
        foreach ($value in 'DelegationConsole', 'DelegationTerminal') { if ($before.$value) { Set-ItemProperty -LiteralPath $startup -Name $value -Value $before.$value } else { Remove-ItemProperty -LiteralPath $startup -Name $value -ErrorAction SilentlyContinue } }
        if (-not $before) { Remove-Item -LiteralPath $startup -ErrorAction SilentlyContinue }
        Remove-Item -LiteralPath "$notes\terminal.json"
    }
    if ($helper) {
        if (Test-Path -LiteralPath "$folder\Logs\CapFrameX.Service.log") { Copy-Item -LiteralPath "$folder\Logs\CapFrameX.Service.log" "$notes\service.log" }
        New-Item -ItemType File -Path "$notes\enough" | Out-Null
        $until = (Get-Date).AddSeconds(60)
        while (-not (Test-Path -LiteralPath "$notes\ended.json") -and (Get-Date) -lt $until) { Start-Sleep -Milliseconds 200 }
        $ended = if (Test-Path -LiteralPath "$notes\ended.json") { Get-Content -LiteralPath "$notes\ended.json" -Raw | ConvertFrom-Json }
        Check 'the task is gone' ($ended -and -not $ended.taskLeft) $ended.removed
        Check 'the copy is gone' ($ended -and -not $ended.copyLeft)
    }
    elseif ($Rehearsal -and (Test-Port)) { Invoke-Api 'app/shutdown' 'Post' | Out-Null; Wait-Gone 10 | Out-Null }
    Check 'nothing answers on the port' (-not (Test-Port))
    Write-Host "`nNotes and the service's log: $notes"
    if ($failures.Count) { Write-Host "$($failures.Count) FAILED:`n  $($failures -join "`n  ")" -ForegroundColor Red } else { Write-Host 'Everything as expected.' -ForegroundColor Green }
}
