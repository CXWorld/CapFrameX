#requires -Version 5.1
<#
.SYNOPSIS
    Runs the Windows service with a design on vkcube, through the Vulkan layer that ships with the service, or on a plain
    Direct3D program, through the hook, and says what became of the overlay.

.DESCRIPTION
    The service has to run elevated, so Windows asks for one confirmation. vkcube runs as the user, as a game does; it gets
    the layer by an environment variable, which the Vulkan loader ignores in an elevated process.

    Nothing of the PC changes. The service is built into temp\overlay-vkcube and runs in portable mode there, so it reads and
    writes neither the settings nor the captures of an installation, and no layer is registered. The copy of the hook that goes into
    a program lies in a folder of the user's that an installed CapFrameX uses as well; it is put back as it was. While it runs it has its
    global hotkeys and PresentMon. At the end it is asked to stop by its API, and vkcube is closed.

.PARAMETER Design
    The shipped design to show, by its file name in CapFrameX.Service.Shared\overlay-designs.

.PARAMETER Direct3D
    d3d11 or d3d12: takes cfx_present_host of the CapFrameX.OSD checkout in -OsdSource instead of vkcube. The service injects
    the hook into it, as into a game, and into no other program: it is the pinned target. d3d9: the same program, in which nothing
    can draw, so a window above it stands in.

.PARAMETER OsdSource
    A checkout of CapFrameX.OSD with built hook and layer. The service is built with them instead of the prebuilt ones.

.PARAMETER X86
    With -Direct3D, the 32-bit program.

.PARAMETER DisplayTimes
    Shows a chart of display times instead of a shipped design, and looks whether PresentMon's frames reach the ring the
    game draws it from. The profile is made in the portable folder of this run.

.PARAMETER CheckOnly
    Everything up to the elevated part: builds, starts vkcube with the layer, looks whether it is loaded, ends.

.EXAMPLE
    powershell -ExecutionPolicy Bypass -File CapFrameX.Service.Windows\tools\Test-OverlayInVkcube.ps1
#>
[CmdletBinding()]
param(
    [string]$Design = 'AQUALINE-GeForce-RTX',
    [ValidateSet('', 'd3d9', 'd3d11', 'd3d12')][string]$Direct3D = '',
    [string]$OsdSource = '',
    [switch]$X86,
    [switch]$DisplayTimes,
    [switch]$CheckOnly,
    [switch]$NoBuild
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

$repository = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
$run = Join-Path $repository 'temp\overlay-vkcube'
$service = Join-Path $run 'service'
$program = Join-Path $service 'CapFrameX.Service.Windows.exe'
$vkcube = Join-Path $repository 'source\CapFrameX.Overlay\3d-test-app\vkcube.exe'
$name = if ($Direct3D) { 'cfx_present_host' } else { 'vkcube' }
if ($Direct3D) {
    if ($Direct3D -eq 'd3d9' -and $DisplayTimes) { throw 'A window above the game gets its frames in the service: there is no ring to look at.' }
    if (-not $OsdSource) { throw 'The Direct3D program is in a checkout of CapFrameX.OSD: name it with -OsdSource.' }
    $build = if ($X86) { 'build-x86' } else { 'build' }
    $vkcube = Join-Path $OsdSource "CapFrameX.OSD.Windows\native\hook_poc\$build\bin\RelWithDebInfo\cfx_present_host.exe"
    if (-not (Test-Path -LiteralPath $vkcube)) { throw "There is no '$vkcube'." }
}
Add-Type -Namespace CfxTest -Name Window -MemberDefinition @'
public struct Rect { public int Left, Top, Right, Bottom; }
public struct Point { public int X, Y; }
[System.Runtime.InteropServices.DllImport("user32.dll")] public static extern bool SetWindowPos(System.IntPtr window, System.IntPtr after, int x, int y, int width, int height, uint flags);
[System.Runtime.InteropServices.DllImport("user32.dll")] public static extern bool ShowWindow(System.IntPtr window, int command);
[System.Runtime.InteropServices.DllImport("user32.dll")] public static extern bool IsIconic(System.IntPtr window);
[System.Runtime.InteropServices.DllImport("user32.dll")] public static extern bool GetWindowRect(System.IntPtr window, out Rect area);
[System.Runtime.InteropServices.DllImport("user32.dll")] public static extern System.IntPtr WindowFromPoint(Point point);
[System.Runtime.InteropServices.DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(System.IntPtr window, out int owner);
[System.Runtime.InteropServices.DllImport("dwmapi.dll")] public static extern int DwmGetWindowAttribute(System.IntPtr window, int which, out int value, int size);
'@
$pictures = Join-Path $run 'pictures'
$log = Join-Path $run 'service.log'
$results = New-Object System.Collections.Generic.List[object]

function Add-Result([string]$Step, [bool]$Passed, [string]$Detail) {
    $results.Add([pscustomobject]@{ Step = $Step; Passed = $Passed; Detail = $Detail })
    $mark = if ($Passed) { 'ok    ' } else { 'FAILED' }
    Write-Host ("{0}  {1}  {2}" -f $mark, $Step, $Detail)
}

function Invoke-Service([string]$Method, [string]$Path, $Body = $null) {
    $request = @{
        Method = $Method; Uri = "http://127.0.0.1:$port/api/$Path"; Headers = @{ 'X-CapFrameX-Token' = $token }
        TimeoutSec = 15; UseBasicParsing = $true
    }
    if ($null -ne $Body) {
        $request.ContentType = 'application/json'
        $request.Body = ($Body | ConvertTo-Json -Compress -Depth 20)
    }
    Invoke-RestMethod @request
}

# Asks until the answer suits, and hands back the last one either way.
function Wait-For([scriptblock]$Ask, [scriptblock]$Suits, [int]$Seconds) {
    $answer = $null
    $until = (Get-Date).AddSeconds($Seconds)
    do {
        try { $answer = & $Ask } catch { $answer = $null }
        if ($null -ne $answer -and (& $Suits $answer)) { break }
        Start-Sleep -Milliseconds 500
    } while ((Get-Date) -lt $until)
    $answer
}

# How many frames the ring of PresentMon's frames got so far, and how many of the last ones have a display time
# (overlay_frametime_shm.cpp).
function Read-Ring([string]$Name = 'Global\CfxOsdFrametimesV1') {
    Add-Type -AssemblyName System.Core
    $file = [IO.MemoryMappedFiles.MemoryMappedFile]::OpenExisting($Name, [IO.MemoryMappedFiles.MemoryMappedFileRights]::Read)
    try {
        $view = $file.CreateViewAccessor(0, 0, [IO.MemoryMappedFiles.MemoryMappedFileAccess]::Read)
        try {
            $count = $view.ReadInt64(16)
            $slots = $view.ReadInt32(8)
            $last = [Math]::Min(100, $count)
            $displayed = 0
            for ($i = $count - $last; $i -lt $count; $i++) {
                if ($view.ReadDouble(32 + ($i % $slots) * 24 + 16) -gt 0) { $displayed++ }
            }
            [pscustomobject]@{ Count = $count; Last = $last; Displayed = $displayed }
        }
        finally { $view.Dispose() }
    }
    finally { $file.Dispose() }
}

# Windows shows no picture of a window that is minimized or that something lies over, and PresentMon has no display time for it then.
function Set-OnTop([bool]$OnTop) {
    $game.Refresh()
    if ($OnTop -and [CfxTest.Window]::IsIconic($game.MainWindowHandle)) { [void][CfxTest.Window]::ShowWindow($game.MainWindowHandle, 4) }
    $after = if ($OnTop) { [IntPtr](-1) } else { [IntPtr](-2) }
    [void][CfxTest.Window]::SetWindowPos($game.MainWindowHandle, $after, 0, 0, 0, 0, 0x13)
}

# How much of the program's window can be seen, and what is in its way: the programs whose windows the mouse would find there.
function Read-Window {
    $game.Refresh()
    $window = $game.MainWindowHandle
    if ($window -eq [IntPtr]::Zero) { return 'the program has no window' }
    if ([CfxTest.Window]::IsIconic($window)) { return 'minimized' }
    $cloaked = 0
    [void][CfxTest.Window]::DwmGetWindowAttribute($window, 14, [ref]$cloaked, 4)
    if ($cloaked) { return "on another desktop or cloaked ($cloaked)" }
    $area = New-Object CfxTest.Window+Rect
    [void][CfxTest.Window]::GetWindowRect($window, [ref]$area)
    $owners = foreach ($place in 0..99) {
        $point = New-Object CfxTest.Window+Point
        $point.X = $area.Left + ($area.Right - $area.Left) * ($place % 10 + 1) / 11
        $point.Y = $area.Top + ($area.Bottom - $area.Top) * ([Math]::Floor($place / 10) + 1) / 11
        $owner = 0
        [void][CfxTest.Window]::GetWindowThreadProcessId([CfxTest.Window]::WindowFromPoint($point), [ref]$owner)
        if ($owner -eq $game.Id) { 'seen' } else { try { (Get-Process -Id $owner).ProcessName } catch { 'nobody' } }
    }
    ($owners | Group-Object | ForEach-Object { "$($_.Name) $($_.Count) %" }) -join ', '
}

function Format-State($State) {
    if ($null -eq $State) { return 'no answer' }
    $text = '{0}, by {1}, {2}x{3} {4}' -f $State.state, $State.deliveryPath, $State.width, $State.height, $State.detail
    if ($State.warning) { $text += '; ' + $State.warning }
    if (@($State.unboundKeys).Count) { $text += '; nothing reads ' + (@($State.unboundKeys) -join ', ') }
    $text
}

# The values as the layer in the game reads them now, out of the shared memory of the design (overlay_design_channel.h).
function Read-Published([string]$Name = 'Global\CfxOsdDesignV1') {
    Add-Type -AssemblyName System.Core
    $file = [IO.MemoryMappedFiles.MemoryMappedFile]::OpenExisting($Name, [IO.MemoryMappedFiles.MemoryMappedFileRights]::Read)
    try {
        $view = $file.CreateViewAccessor(0, 0, [IO.MemoryMappedFiles.MemoryMappedFileAccess]::Read)
        try {
            for ($try = 0; $try -lt 50; $try++) {
                # Odd while the service writes, and another number once it has.
                $before = $view.ReadUInt32(8)
                $bytes = New-Object byte[] $view.ReadInt32(24)
                [void]$view.ReadArray(64 + 1MB, $bytes, 0, $bytes.Length)
                if ($before % 2 -eq 0 -and $view.ReadUInt32(8) -eq $before) { return [Text.Encoding]::UTF8.GetString($bytes) | ConvertFrom-Json }
            }
        }
        finally { $view.Dispose() }
    }
    finally { $file.Dispose() }
}

# The screenshot layer writes PPM; a picture is easier to look at as PNG.
function Convert-Pictures {
    Add-Type -AssemblyName System.Drawing
    foreach ($file in Get-ChildItem -Path $pictures -Filter *.ppm) {
        $bytes = [IO.File]::ReadAllBytes($file.FullName)
        $head = [Text.Encoding]::ASCII.GetString($bytes, 0, 64)
        if ($head -notmatch '^P6\s+(\d+)\s+(\d+)\s+255\s') { continue }
        $width = [int]$Matches[1]; $height = [int]$Matches[2]; $from = $Matches[0].Length
        $bitmap = New-Object System.Drawing.Bitmap $width, $height, ([System.Drawing.Imaging.PixelFormat]::Format24bppRgb)
        $area = New-Object System.Drawing.Rectangle 0, 0, $width, $height
        $data = $bitmap.LockBits($area, [System.Drawing.Imaging.ImageLockMode]::WriteOnly, $bitmap.PixelFormat)
        $row = New-Object byte[] ($width * 3)
        for ($y = 0; $y -lt $height; $y++) {
            for ($x = 0; $x -lt $width; $x++) {
                $at = $from + 3 * ($y * $width + $x)
                $row[3 * $x] = $bytes[$at + 2]; $row[3 * $x + 1] = $bytes[$at + 1]; $row[3 * $x + 2] = $bytes[$at]
            }
            [Runtime.InteropServices.Marshal]::Copy($row, 0, [IntPtr]($data.Scan0.ToInt64() + $y * $data.Stride), $row.Length)
        }
        $bitmap.UnlockBits($data)
        $bitmap.Save([IO.Path]::ChangeExtension($file.FullName, '.png'), [System.Drawing.Imaging.ImageFormat]::Png)
        $bitmap.Dispose()
        Remove-Item -LiteralPath $file.FullName
    }
}

# ---- What has to hold before anything starts ----

$identity = New-Object Security.Principal.WindowsPrincipal ([Security.Principal.WindowsIdentity]::GetCurrent())
if ($identity.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
    throw 'Start this without administrator rights: vkcube has to run as the user. The service asks for them itself.'
}

$mutex = $null
if ([Threading.Mutex]::TryOpenExisting('CapFrameX', [ref]$mutex)) {
    $mutex.Dispose()
    throw 'CapFrameX 1.x is running and uses the same way into the game. Close it first.'
}

if (-not (Test-Path (Join-Path $repository "CapFrameX.Service.Shared\overlay-designs\$Design.json"))) {
    throw "There is no shipped design '$Design'."
}

New-Item -ItemType Directory -Force -Path $run, $pictures | Out-Null
Get-ChildItem -Path $pictures -File | Remove-Item

if (-not $NoBuild) {
    Write-Host 'Building the service ...'
    $from = @(if ($OsdSource) { "-p:CfxOsdSourceDir=$((Resolve-Path -LiteralPath $OsdSource).Path.TrimEnd('\'))\" })
    & dotnet build (Join-Path $repository 'CapFrameX.Service.Windows\src\CapFrameX.Service.Windows') -c Release -v q -nologo -o $service @from | Out-Null
    if ($LASTEXITCODE -ne 0) { throw 'The service does not build.' }
}

Set-Content -LiteralPath (Join-Path $service 'portable.json') -Value '{}' -Encoding ascii

$copies = Join-Path $env:LOCALAPPDATA 'CapFrameX\hook'
$copiesBefore = @{}
foreach ($file in @(Get-ChildItem -Path $copies -Filter 'cfx_osd_hook_*.dll' -Recurse -File -ErrorAction SilentlyContinue)) {
    $copiesBefore[$file.FullName] = [IO.File]::ReadAllBytes($file.FullName)
}

$listener = New-Object Net.Sockets.TcpListener ([Net.IPAddress]::Loopback), 0
$listener.Start(); $port = $listener.LocalEndpoint.Port; $listener.Stop()
$token = [Guid]::NewGuid().ToString('N')

# ---- vkcube, as the user ----

$start = New-Object Diagnostics.ProcessStartInfo $vkcube
$start.UseShellExecute = $false
$start.EnvironmentVariables['VK_ADD_IMPLICIT_LAYER_PATH'] = Join-Path $service 'vulkan'
if ($Direct3D) { $start.Arguments = "--api $Direct3D --seconds 300" }
elseif ($env:VULKAN_SDK -and (Test-Path (Join-Path $env:VULKAN_SDK 'Bin\VkLayer_screenshot.json'))) {
    # Below our layer, so its pictures show what the game shows. One every 300 frames, 5 s at 60 Hz.
    $start.EnvironmentVariables['VK_INSTANCE_LAYERS'] = 'VK_LAYER_LUNARG_screenshot'
    $start.EnvironmentVariables['VK_SCREENSHOT_FRAMES'] = '300-0-300'
    $start.EnvironmentVariables['VK_SCREENSHOT_DIR'] = $pictures
}

# While Windows asks for the confirmation, Direct3D 9 takes the device away from a program, and ours ends with it. So the Direct3D
# program starts after that, and nobody has to put it aside to read what is asked. vkcube is looked at before.
$game = if (-not $Direct3D) { [Diagnostics.Process]::Start($start) } else { $null }
$elevated = $null

try {
    if (-not $Direct3D) {
        Start-Sleep -Seconds 2
        $game.Refresh()
        $layer = @($game.Modules | Where-Object { $_.ModuleName -eq 'cfx_osd_vklayer.dll' })
        $staged = Join-Path $service 'vulkan\cfx_osd_vklayer.dll'
        $loaded = if ($layer.Count) { $layer[0].FileName } else { 'not loaded' }
        Add-Result 'vkcube has the layer of this build' ($layer.Count -eq 1 -and [IO.Path]::GetFullPath($loaded) -eq $staged) $loaded
    }

    if ($CheckOnly) { return }

    # ---- The service, elevated ----

    $quote = { param($text) "'" + $text.Replace("'", "''") + "'" }
    $command = @"
`$env:CAPFRAMEX_SERVICE_PORT = '$port'
`$env:CAPFRAMEX_SERVICE_TOKEN = '$token'
Set-Location -LiteralPath $(& $quote $service)
& $(& $quote $program) *> $(& $quote $log)
"@
    $encoded = [Convert]::ToBase64String([Text.Encoding]::Unicode.GetBytes($command))
    Write-Host 'Windows now asks for administrator rights for the service.'
    try {
        $elevated = Start-Process -FilePath 'powershell.exe' -Verb RunAs -WindowStyle Hidden -PassThru `
            -ArgumentList '-NoProfile', '-ExecutionPolicy', 'Bypass', '-EncodedCommand', $encoded
    }
    catch {
        Add-Result 'The service starts' $false 'The confirmation was refused.'
        return
    }

    $health = Wait-For { Invoke-Service GET 'health' } { $true } 40
    Add-Result 'The service starts' ($null -ne $health) "port $port"
    if ($null -eq $health) { return }

    if ($null -eq $game) { $game = [Diagnostics.Process]::Start($start) }
    Start-Sleep -Seconds 2
    Add-Result "$name runs" (-not $game.HasExited) "pid $($game.Id)"
    if ($game.HasExited) { return }

    $capability = @((Invoke-Service GET 'capabilities').capabilities | Where-Object { $_.id -eq 'overlay' })
    Add-Result 'It offers an overlay' ($capability.Count -eq 1 -and $capability[0].state -eq 'available') (($capability | ConvertTo-Json -Compress))

    $list = Wait-For { Invoke-Service GET 'capture/processes' } { param($answer) @($answer.processes | Where-Object { $_.processId -eq $game.Id }).Count -eq 1 } 30
    Add-Result "PresentMon finds $name" ($null -ne $list -and @($list.processes | Where-Object { $_.processId -eq $game.Id }).Count -eq 1) "$(@($list.processes).Count) processes"

    # Before there is a design: other programs on the desktop present as well, and the hook goes into the target.
    if (@($list.processes | Where-Object { $_.processId -eq $game.Id }).Count -ne 1) { return }
    $pinned = Invoke-Service PUT 'capture/target' @{ processId = $game.Id }
    if ($pinned.target.processId -ne $game.Id) { Add-Result 'It is the target' $false ($pinned.target | ConvertTo-Json -Compress); return }

    if ($DisplayTimes) {
        $chart = @{
            version = 1; name = 'Display times'
            root = @{
                type = 'panel'; layout = 'canvas'; background = $false; padding = 0; width = 440; height = 330
                children = @(
                    @{ type = 'metric'; key = 'cpuNameShort'; x = 0; y = 250; width = 200; height = 40 }
                    @{ type = 'metric'; key = 'cpuLoad'; x = 0; y = 290; width = 200; height = 40 }
                    @{ type = 'metric'; key = 'fpsCurrent'; x = 220; y = 290; width = 200; height = 40 }
                    @{
                    type = 'chart'; title = 'DISPLAY TIMES'; series = 'frametimes'; x = 0; y = 0; width = 440; height = 240; unit = 'ms'
                    lines = @(
                        @{ kind = 'value'; series = 'frametimes'; color = '#00FF00FF' }
                        @{ kind = 'value'; series = 'displaytimes'; color = '#FF00FFFF' }
                    )
                })
            }
        }
        $Design = (Invoke-Service POST 'overlay/profiles' @{ name = "Display times $port"; design = $chart }).id
    }

    # What 1.9's manager sets up and takes down is part of these two answers; without administrator rights it takes 7 ms.
    $clock = [Diagnostics.Stopwatch]::StartNew()
    $state = Invoke-Service POST 'overlay/active' @{ profileId = $Design; visible = $true }
    Add-Result 'The design is accepted' $state.available "$($clock.ElapsedMilliseconds) ms"

    $way = if ($Direct3D -eq 'd3d9') { 'hookFree' } elseif ($Direct3D) { 'hook' } else { 'vulkanLayer' }
    $drawing = { param($answer) $answer.state -eq 'drawing' -and $answer.targetProcessId -eq $game.Id -and $answer.deliveryPath -eq $way }
    $state = Wait-For { Invoke-Service GET 'overlay/state' } $drawing 20
    Add-Result "$Design is drawn in $name" ($null -ne $state -and (& $drawing $state)) (Format-State $state)

    Start-Sleep -Seconds 12
    if ($DisplayTimes) {
        $before = Read-Ring
        $covered = "$($before.Displayed) of the last $($before.Last) (window: $(Read-Window))"
        Set-OnTop $true
        Start-Sleep -Seconds 4
        $first = Read-Ring
        Start-Sleep -Seconds 2
        $ring = Read-Ring
        $visible = Read-Window
        Set-OnTop $false
        Add-Result "PresentMon's display times are in the ring" ($ring.Count -gt $first.Count -and $ring.Displayed -gt $ring.Last / 2) `
            "$($ring.Count - $first.Count) frames in 2 s, $($ring.Displayed) of the last $($ring.Last) with a display time (window: $visible). As it was before, $covered"
    }
    $state = Invoke-Service GET 'overlay/state'
    Add-Result 'It is still drawn after 12 s' (& $drawing $state) (Format-State $state)

    $state = Invoke-Service POST 'overlay/active' @{ visible = $false }
    $hiddenAt = if ($DisplayTimes) { (Read-Ring).Count } else { 0 }
    Add-Result 'It can be hidden' ($state.state -eq 'hidden') (Format-State $state)
    Start-Sleep -Seconds 6

    $clock = [Diagnostics.Stopwatch]::StartNew()
    Invoke-Service POST 'overlay/active' @{ visible = $true } | Out-Null
    $answered = $clock.ElapsedMilliseconds
    $rate = $null
    # What the service publishes for the game; a window above it gets the same values inside the service.
    $published = $Direct3D -ne 'd3d9'
    $values = $null
    while ($published -and $null -eq $rate -and $clock.ElapsedMilliseconds -lt 8000) {
        $values = Read-Published
        $rate = $values.PSObject.Properties['fpsCurrent']
        if ($null -eq $rate) { Start-Sleep -Milliseconds 20 }
    }
    $took = $clock.ElapsedMilliseconds
    $shown = if ($null -eq $rate) { 'none within 8 s' } else { "$($rate.Value) FPS, $($took - $answered) ms after the service answered" }
    if ($published) {
        Add-Result 'It has a frame rate at once' ($null -ne $rate -and $took - $answered -lt 500) $shown
        $said = @('cpuNameShort', 'cpuLoad' | Where-Object { $null -ne $rate -and $null -ne $values.PSObject.Properties[$_] } | ForEach-Object { "$_ $($values.$_)" })
        Add-Result 'And with it names and sensors' ($said.Count -eq 2) "$($said -join ', '); the service answered after $answered ms"
    }

    if ($DisplayTimes) {
        $ring = Read-Ring
        Add-Result 'The ring went on while it was hidden' ($ring.Count -gt $hiddenAt) "$($ring.Count - $hiddenAt) frames"
    }

    $state = Wait-For { Invoke-Service GET 'overlay/state' } $drawing 10
    Add-Result 'And shown again' ($null -ne $state -and (& $drawing $state)) (Format-State $state)
    Start-Sleep -Seconds 6

    # The way is a setting that holds while the game runs. The service has the settings of this run alone.
    $ways = Invoke-Service GET 'overlay/ways'
    Add-Result 'It says which ways it has' ((@($ways.deliveries) -join ',') -eq 'inGame,hookFree,off' -and @($ways.displays).Count) ($ways | ConvertTo-Json -Compress)

    Invoke-Service PATCH 'settings' @{ overlay = @{ delivery = 'hookFree' } } | Out-Null
    $above = { param($answer) $answer.state -eq 'drawing' -and $answer.deliveryPath -eq 'hookFree' -and $answer.targetProcessId -eq $game.Id }
    $state = Wait-For { Invoke-Service GET 'overlay/state' } $above 10
    Add-Result 'It goes into a window above the game' ($null -ne $state -and (& $above $state)) (Format-State $state)
    Start-Sleep -Seconds 6

    Invoke-Service PATCH 'settings' @{ overlay = @{ delivery = 'off' } } | Out-Null
    $off = { param($answer) $answer.state -eq 'off' -and $answer.profileId -eq $Design }
    $state = Wait-For { Invoke-Service GET 'overlay/state' } $off 10
    Add-Result 'It can be switched off, and its design stays chosen' ($null -ne $state -and (& $off $state)) (Format-State $state)
    Start-Sleep -Seconds 4

    Invoke-Service PATCH 'settings' @{ overlay = @{ delivery = 'inGame' } } | Out-Null
    $state = Wait-For { Invoke-Service GET 'overlay/state' } $drawing 20
    Add-Result 'And is back in the game' ($null -ne $state -and (& $drawing $state)) (Format-State $state)
    Start-Sleep -Seconds 6

    $clock = [Diagnostics.Stopwatch]::StartNew()
    $state = Invoke-Service POST 'overlay/active' @{ profileId = '' }
    Add-Result 'It ends' ($state.state -eq 'off') "$(Format-State $state), $($clock.ElapsedMilliseconds) ms"
    Start-Sleep -Seconds 6
    $game.Refresh()
    Add-Result "$name still runs" (-not $game.HasExited) ''
}
finally {
    if ($null -ne $elevated) {
        try { Invoke-Service POST 'app/shutdown' | Out-Null } catch { Write-Host "The service did not take the request to stop: $($_.Exception.Message)" }
        $ended = $elevated.WaitForExit(20000)
        Add-Result 'The service stops when asked' $ended ''
    }

    if ($null -ne $game -and -not $game.HasExited) { $game.Kill(); $game.WaitForExit() }

    # After the program, which holds the copy.
    try {
        foreach ($file in @(Get-ChildItem -Path $copies -Filter 'cfx_osd_hook_*.dll' -Recurse -File -ErrorAction SilentlyContinue)) {
            if (-not $copiesBefore.ContainsKey($file.FullName)) { Remove-Item -LiteralPath $file.FullName }
        }
        foreach ($path in $copiesBefore.Keys) {
            if (-not (Test-Path -LiteralPath $path)) { [IO.File]::WriteAllBytes($path, $copiesBefore[$path]) }
        }
        $now = @(Get-ChildItem -Path $copies -Filter 'cfx_osd_hook_*.dll' -Recurse -File -ErrorAction SilentlyContinue)
        $same = $now.Count -eq $copiesBefore.Count -and -not @($now | Where-Object {
            -not $copiesBefore.ContainsKey($_.FullName) -or [Convert]::ToBase64String([IO.File]::ReadAllBytes($_.FullName)) -ne [Convert]::ToBase64String($copiesBefore[$_.FullName]) }).Count
        Add-Result 'The copies of the hook are as they were' $same "$($now.Count) files"
    }
    catch { Add-Result 'The copies of the hook are as they were' $false $_.Exception.Message }
    Convert-Pictures

    $results | ConvertTo-Json | Set-Content -LiteralPath (Join-Path $run 'result.json') -Encoding utf8
    Write-Host ''
    Write-Host "Result: $(Join-Path $run 'result.json'); pictures: $pictures; log of the service: $log"

    # Here, since a run that stops half-way does not come to the end of the script.
    if (@($results | Where-Object { -not $_.Passed }).Count) { exit 1 }
}
