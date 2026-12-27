<#
.SYNOPSIS
Installs, updates and removes CapFrameX 2.0 for real, with setups for a trial (Build-Setup.ps1 -Trial), beside an installed CapFrameX 1.x.

.DESCRIPTION
What cannot be tried without administrator rights:

  1. a folder below one of the user's: refused, and nothing is left
  2. a folder directly on the drive: it gets permissions of its own, also from an update, the service registers its task, and removal takes
     everything along
  3. Program Files, as users have it: files, permissions, task, shortcuts, and the entry among the installed apps
  4. the desktop program, started as somebody starts it who never had 2.0: it starts the service by its task, without a prompt, and asks its two
     questions. Nobody answers them. Its window is there for some seconds
  5. an update while both run, called as the service calls it: they are ended in order, the new version is there, "starts with Windows" is still
     on, and the window opens again by itself, with the user's rights. What the service does before that, fetching and checking a signed setup,
     is not in it
  6. the removal while both run: nothing is left but the user's files

One prompt of Windows and about three minutes. No CapFrameX may run, neither 1.x nor 2.0, and there must be no task "CapFrameX Service".
The installed CapFrameX 1.x is not touched, and its registration is compared before and after. While the service runs, it uses the user's own
folders as an installed one does. 2.0's settings and database are put aside before and put back afterwards, and so are the copies of the in-game
hook. The captures are only read, and whatever else is in CapFrameX' folders is compared before and after.

Whatever happens, both trials are removed at the end.

.PARAMETER First
The setup for a trial.

.PARAMETER Second
Another one with a higher version (-TrialVersion).

.PARAMETER Pictures
A folder for a picture of the window at the first start. None is taken without it.

.PARAMETER Rehearsal
Without the prompt: only looks whether the setups are the right ones and whether the PC is ready.
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)][string]$First,
    [Parameter(Mandatory = $true)][string]$Second,
    [string]$Pictures,
    [switch]$Rehearsal,
    [string]$Elevated,
    [int]$Caller
)

$ErrorActionPreference = 'Stop'
$name = 'CapFrameX Setup Trial'
$task = 'CapFrameX Service'
$programs = "$env:ProgramFiles\$name"
$ofItsOwn = "$env:SystemDrive\$name"
$key = "HKLM:\SOFTWARE\$name"
$layers = 'SOFTWARE\Khronos\Vulkan\ImplicitLayers'
$trialCode = '{51091DA1-C1BB-4D08-B65C-8C37144D09BA}'

function Get-Entries { @(Get-ItemProperty 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\*', 'HKLM:\SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall\*' -ErrorAction SilentlyContinue | Where-Object { $_.PSObject.Properties['DisplayName'] -and $_.DisplayName -like "$name*" }) }
function Get-Running([string]$folder) { @(Get-CimInstance Win32_Process | Where-Object { $_.ExecutablePath -and $_.ExecutablePath.StartsWith("$folder\", 'OrdinalIgnoreCase') }) }

# What of 1.x a trial must leave as it is.
function Get-Earlier {
    $found = [ordered]@{}
    foreach ($view in 'Registry64', 'Registry32') {
        $machine = [Microsoft.Win32.RegistryKey]::OpenBaseKey('LocalMachine', $view)
        $opened = $machine.OpenSubKey($layers)
        $found["layers $view"] = if ($opened) { ($opened.GetValueNames() | Sort-Object | ForEach-Object { "$_=$($opened.GetValue($_))" }) -join '; ' } else { '' }
        $opened = $machine.OpenSubKey('SOFTWARE\CapFrameX')
        $found["folder $view"] = if ($opened) { "$($opened.GetValue('InstallDir'))" } else { '' }
    }
    $found.program = if (Test-Path "$env:ProgramFiles\CapFrameX\CapFrameX.exe") { (Get-FileHash "$env:ProgramFiles\CapFrameX\CapFrameX.exe").Hash } else { '' }
    $found.files = @(Get-ChildItem "$env:ProgramFiles\CapFrameX" -Recurse -File -ErrorAction SilentlyContinue).Count
    $found.task = "$((Get-ScheduledTask -TaskName 'CapFrameX' -ErrorAction SilentlyContinue).State)"
    $found | ConvertTo-Json -Compress
}

# ---------------------------------------------------------------------------------------------------------------------------------
# The administrator's half: runs the setups and says what is there afterwards. It takes its orders from files of the other half.
if ($Elevated) {
    $ErrorActionPreference = 'Continue'

    function Publish([string]$file, $what) {
        $what | ConvertTo-Json -Depth 6 | Set-Content -LiteralPath "$Elevated\$file.tmp" -Encoding utf8
        Move-Item -LiteralPath "$Elevated\$file.tmp" -Destination "$Elevated\$file" -Force
    }

    function Invoke-Setup([string]$setup, [string[]]$arguments, [string]$log, [string]$shows = '/quiet') {
        $process = Start-Process -FilePath $setup -ArgumentList ($arguments + @($shows, '/norestart', '/log', "`"$Elevated\$log.log`"")) -PassThru -WindowStyle Hidden
        if (-not $process.WaitForExit(300000)) { $process.Kill(); return 'did not end within five minutes' }
        $process.ExitCode
    }

    function Get-Installed([string]$folder) {
        $registered = Get-ScheduledTask -TaskName $task -ErrorAction SilentlyContinue
        [ordered]@{
            files       = @(Get-ChildItem -LiteralPath $folder -Recurse -File -ErrorAction SilentlyContinue).Count
            folder      = Test-Path -LiteralPath $folder
            permissions = if (Test-Path -LiteralPath $folder) { (Get-Acl -LiteralPath $folder).Sddl } else { '' }
            version     = if (Test-Path -LiteralPath "$folder\service\CapFrameX.Service.Windows.exe") { (Get-Item -LiteralPath "$folder\service\CapFrameX.Service.Windows.exe").VersionInfo.FileVersion } else { '' }
            entries     = @(Get-Entries | ForEach-Object { "$($_.DisplayName) $($_.DisplayVersion)$(if ($_.PSObject.Properties['SystemComponent'] -and $_.SystemComponent) { ' (hidden)' })" })
            task        = if ($registered) { [ordered]@{ program = $registered.Actions[0].Execute; user = $registered.Principal.UserId; level = "$($registered.Principal.RunLevel)"; atLogon = [bool]@($registered.Triggers | Where-Object { $_.CimClass.CimClassName -eq 'MSFT_TaskLogonTrigger' }).Count } } else { $null }
            shortcuts   = @("$env:ProgramData\Microsoft\Windows\Start Menu\Programs\$name.lnk", "$env:PUBLIC\Desktop\$name.lnk" | Where-Object { Test-Path -LiteralPath $_ }).Count
            key         = Test-Path -LiteralPath $key
            opens       = "$((Get-ItemProperty -LiteralPath "HKLM:\SOFTWARE\Classes\CapFrameX.Captures.Trial\shell\open\command" -ErrorAction SilentlyContinue).'(default)')"
            ending      = "$((Get-ItemProperty -LiteralPath "HKLM:\SOFTWARE\Classes\.capframextrial" -ErrorAction SilentlyContinue).'(default)')"
            running     = @(Get-Running $folder | ForEach-Object { $_.Name })
        }
    }

    # Only administrators may remove the folder on the drive. An empty one is of an earlier trial: the script stops where something is in it.
    if (Test-Path -LiteralPath $ofItsOwn) { [IO.Directory]::Delete($ofItsOwn) }

    try {
        foreach ($step in 'refused', 'own', 'ownUpdate', 'ownGone', 'programs', 'update', 'gone') {
            $until = (Get-Date).AddMinutes(5)
            while (-not (Test-Path -LiteralPath "$Elevated\do-$step") -and -not (Test-Path -LiteralPath "$Elevated\enough") -and (Get-Process -Id $Caller -ErrorAction SilentlyContinue) -and (Get-Date) -lt $until) { Start-Sleep -Milliseconds 200 }
            if (-not (Test-Path -LiteralPath "$Elevated\do-$step")) { break }

            $began = Get-Date
            switch ($step) {
                'refused' { $exit = Invoke-Setup $First @('/install', "InstallFolder=`"$Elevated\In the user's folder`"") $step; $found = Get-Installed "$Elevated\In the user's folder" }
                'own' { $exit = Invoke-Setup $First @('/install', "InstallFolder=`"$ofItsOwn`"") $step; $found = Get-Installed $ofItsOwn }
                'ownUpdate' { $exit = Invoke-Setup $Second @('/install', "InstallFolder=`"$ofItsOwn`"") $step; $found = Get-Installed $ofItsOwn }
                'ownGone' { $exit = Invoke-Setup $Second @('/uninstall') $step; $found = Get-Installed $ofItsOwn }
                'programs' { $exit = Invoke-Setup $First @('/install') $step; $found = Get-Installed $programs }
                # As WindowsUpdateInstaller has it.
                'update' { $exit = Invoke-Setup $Second @('CFXSTART=1', "InstallFolder=`"$programs`"") $step '/passive'; $found = Get-Installed $programs }
                'gone' { $exit = Invoke-Setup $Second @('/uninstall') $step; $found = Get-Installed $programs }
            }
            $seconds = [math]::Round(((Get-Date) - $began).TotalSeconds)

            # For the update: as if the user had switched it on in the settings. Before the answer, since the other half starts the program then.
            if ($step -eq 'programs' -and $exit -eq 0) { & "$programs\service\CapFrameX.Service.Windows.exe" --register-task --autostart=on | Out-Null }
            Publish "$step.json" ([ordered]@{ exit = $exit; seconds = $seconds; found = $found })
        }
    }
    finally {
        # Only what has the trial's own name and identity.
        foreach ($entry in Get-Entries) {
            if ($entry.PSObject.Properties['BundleUpgradeCode']) { foreach ($setup in $Second, $First) { Invoke-Setup $setup @('/uninstall') 'cleanup' | Out-Null } }
        }
        foreach ($entry in Get-Entries) { if ($entry.PSChildName -match '^\{[0-9A-F-]{36}\}$') { Start-Process msiexec.exe -ArgumentList '/x', $entry.PSChildName, '/qn', '/norestart' -Wait } }
        Publish 'end.json' ([ordered]@{ left = @(Get-Entries | ForEach-Object DisplayName); folders = @($programs, $ofItsOwn | Where-Object { Test-Path -LiteralPath $_ }); task = [bool](Get-ScheduledTask -TaskName $task -ErrorAction SilentlyContinue) })
    }
    return
}

# ---------------------------------------------------------------------------------------------------------------------------------
$failures = New-Object Collections.Generic.List[string]
function Check([string]$what, [bool]$good, [string]$detail = '') {
    Write-Host ('  {0,-6} {1}{2}' -f $(if ($good) { 'ok' } else { 'FAILED' }), $what, $(if ($detail) { " - $detail" })) -ForegroundColor $(if ($good) { 'Green' } else { 'Red' })
    if (-not $good) { $failures.Add("$what $detail") }
}

$First = (Resolve-Path -LiteralPath $First).Path
$Second = (Resolve-Path -LiteralPath $Second).Path
$notes = Join-Path ([IO.Path]::GetTempPath()) "CfxSetup_$([Guid]::NewGuid().ToString('N'))"
New-Item -ItemType Directory -Path $notes | Out-Null
$settings = "$env:APPDATA\CapFrameX\Configuration\ServiceSettings.json"
$run = "$env:LOCALAPPDATA\CapFrameX\run"
$roaming = "$env:APPDATA\CapFrameX"
$local = "$env:LOCALAPPDATA\CapFrameX"

# What of the user's the service writes: 2.0's settings and database, and the copies of the hook, which 1.9 has in the same folder.
$aside = [ordered]@{ 'ServiceSettings.json' = $settings }
foreach ($file in 'capframex.db', 'capframex.db-wal', 'capframex.db-shm', 'hook') { $aside[$file] = "$local\$file" }

# What service and window make of their own there. It goes again where it was not there before; an installed CapFrameX leaves it.
$itsOwn = @("$local\Browser", "$local\Logs", "$local\CapFrameX.Window.txt", "$run\service.exit", "$run\service.lock", "$run", "$roaming\Configuration\OverlayHook" | Where-Object { -not (Test-Path -LiteralPath $_) })

# Their files as they are now: where each is, and its content.
function Get-Aside { foreach ($path in $aside.Values) { Get-ChildItem -LiteralPath $path -Recurse -File -ErrorAction SilentlyContinue | ForEach-Object { [pscustomobject]@{ Path = $_.FullName; Hash = (Get-FileHash -LiteralPath $_.FullName).Hash } } } }

# Copies of them into a folder, and what was copied.
function Copy-Aside([string]$to) {
    New-Item -ItemType Directory -Path $to | Out-Null
    $found = @(Get-Aside)
    foreach ($file in $found) { Copy-Item -LiteralPath $file.Path -Destination "$to\$($file.Hash)" }
    $found | Format-List | Out-File "$to\where.txt" -Encoding utf8
    foreach ($file in $found) { if ((Get-FileHash -LiteralPath "$to\$($file.Hash)").Hash -ne $file.Hash) { throw "'$($file.Path)' could not be copied." } }
    $found
}

# Back to how it was, also where there was no file. Says which files that did not work for.
function Restore-Aside([string]$from, $kept) {
    foreach ($file in @(Get-Aside)) { if (@($kept | ForEach-Object Path) -notcontains $file.Path) { Remove-Item -LiteralPath $file.Path -ErrorAction SilentlyContinue } }
    foreach ($file in $kept) {
        if ((Test-Path -LiteralPath $file.Path) -and (Get-FileHash -LiteralPath $file.Path).Hash -eq $file.Hash) { continue }
        New-Item -ItemType Directory -Path (Split-Path $file.Path) -Force | Out-Null
        Copy-Item -LiteralPath "$from\$($file.Hash)" -Destination $file.Path -Force -ErrorAction SilentlyContinue
    }
    $before = @($kept | ForEach-Object { "$($_.Path) $($_.Hash)" })
    $now = @(Get-Aside | ForEach-Object { "$($_.Path) $($_.Hash)" })
    @($before | Where-Object { $now -notcontains $_ }) + @($now | Where-Object { $before -notcontains $_ })
}

# Everything else of CapFrameX in the user's profile, and his captures by their size and time: thousands may be there.
function Get-Own {
    $found = @{}
    foreach ($file in Get-ChildItem -LiteralPath $roaming -Recurse -File -ErrorAction SilentlyContinue) {
        # But not the logs, and what the overlay notes about the display.
        if ($file.FullName -ne $settings -and $file.Name -ne 'OsdDiag.txt' -and -not $file.FullName.StartsWith("$roaming\Logs\", 'OrdinalIgnoreCase')) { $found[$file.FullName] = (Get-FileHash -LiteralPath $file.FullName).Hash }
    }
    foreach ($file in Get-ChildItem -LiteralPath "$([Environment]::GetFolderPath('MyDocuments'))\CapFrameX" -Recurse -File -ErrorAction SilentlyContinue) { $found[$file.FullName] = "$($file.Length) $($file.LastWriteTimeUtc.Ticks)" }
    $found
}

function Get-Answer([string]$route) {
    Invoke-RestMethod "http://127.0.0.1:$((Get-Content "$run\service.port" -Raw).Trim())/api/$route" -Headers @{ 'X-CapFrameX-Token' = (Get-Content "$run\service.token" -Raw).Trim() } -TimeoutSec 10
}

# The service's answer to who it is, once it has one, and after how many seconds.
function Wait-Service {
    for ($waited = 0; $waited -lt 60; $waited++) {
        Start-Sleep -Milliseconds 500
        if ((Test-Path "$run\service.port") -and (Test-Path "$run\service.token")) { try { return (Get-Answer 'app/version'), (($waited + 1) / 2) } catch { } }
    }
    $null, 30
}

# Only the window itself is asked to draw, so that nothing else on the screen gets into the picture.
function Save-Picture([string]$file) {
    Add-Type -AssemblyName System.Drawing
    Add-Type -Namespace Trial -Name Window -MemberDefinition @'
[DllImport("user32.dll")] public static extern IntPtr SetThreadDpiAwarenessContext(IntPtr context);
[DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr window, [In, Out] int[] sides);
[DllImport("user32.dll")] public static extern bool PrintWindow(IntPtr window, IntPtr on, uint flags);
'@
    [Trial.Window]::SetThreadDpiAwarenessContext([IntPtr]::new(-4)) | Out-Null
    $window = Get-Process CapFrameX -ErrorAction SilentlyContinue | Where-Object { $_.MainWindowHandle -ne [IntPtr]::Zero } | Select-Object -First 1
    if (-not $window) { return $false }
    $sides = New-Object 'int[]' 4
    [Trial.Window]::GetWindowRect($window.MainWindowHandle, $sides) | Out-Null
    $picture = New-Object Drawing.Bitmap ($sides[2] - $sides[0]), ($sides[3] - $sides[1])
    $graphics = [Drawing.Graphics]::FromImage($picture)
    $on = $graphics.GetHdc()
    $drawn = [Trial.Window]::PrintWindow($window.MainWindowHandle, $on, 2)
    $graphics.ReleaseHdc($on)
    $picture.Save($file)
    $graphics.Dispose(); $picture.Dispose()
    $drawn
}

try {
    Write-Host 'The setups'
    # A setup with the real package in it would replace the installed CapFrameX. Looked up in the setup itself, not taken from its name.
    $wix = @(Get-Item "$(if ($env:NUGET_PACKAGES) { $env:NUGET_PACKAGES } else { "$env:USERPROFILE\.nuget\packages" })\wixtoolset.sdk\6.0.2\tools\net472\x64\wix.exe")[0].FullName
    foreach ($setup in $First, $Second) {
        $inside = "$notes\inside"
        & $wix burn extract $setup -oba "$inside\ba" -o $inside | Out-Null
        [xml]$manifest = Get-Content -LiteralPath "$inside\ba\manifest.xml" -Raw
        $package = $manifest.BurnManifest.Chain.MsiPackage
        $codes = @($package.UpgradeCode) + @($manifest.GetElementsByTagName('RelatedPackage') | ForEach-Object { $_.GetAttribute('Id') }) + @($manifest.GetElementsByTagName('RelatedBundle') | ForEach-Object { $_.GetAttribute('Code') })
        $itsName = @($manifest.GetElementsByTagName('MsiProperty') | Where-Object { $_.Id -eq 'INSTALLFOLDER' }).Count
        if (@($package).Count -ne 1 -or $codes -notcontains $trialCode -or $codes -match '05DC3AB5|D124F3FF|8F5B4C2D' -or -not $itsName) { throw "'$setup' is not a setup for a trial. Its package belongs to $($codes -join ', ')." }
        Check "$(Split-Path $setup -Leaf) is one for a trial" $true "$($package.Version)"
        Remove-Item -LiteralPath $inside -Recurse -Force
    }

    if (Get-Process CapFrameX, CapFrameX.Service.Windows -ErrorAction SilentlyContinue) { throw 'CapFrameX runs. Please close it first.' }
    if (Get-ScheduledTask -TaskName $task -ErrorAction SilentlyContinue) { throw "There is a task '$task' already." }
    if (@(Get-Entries).Count -or (Test-Path -LiteralPath $programs) -or @(Get-ChildItem -LiteralPath $ofItsOwn -Force -ErrorAction SilentlyContinue).Count) { throw 'Something of an earlier trial is still there.' }
    Check 'the PC is ready' $true
    $before = Get-Earlier
    $own = Get-Own
    $kept = @(Copy-Aside "$notes\aside")
    Check 'copies of the user''s settings and database are made' $true "$($kept.Count) files; $($own.Count) others are watched"
    if ($Rehearsal) { Write-Host "`nReady." -ForegroundColor Green; return }

    $arguments = "-NoProfile -ExecutionPolicy Bypass -File `"$PSCommandPath`" -First `"$First`" -Second `"$Second`" -Elevated `"$notes`" -Caller $PID"
    $other = Start-Process powershell.exe -ArgumentList $arguments -Verb RunAs -WindowStyle Hidden -PassThru

    function Invoke-Step([string]$step, [string]$says) {
        Write-Host $says
        New-Item -ItemType File -Path "$notes\do-$step" | Out-Null
        $until = (Get-Date).AddMinutes(6)
        while (-not (Test-Path -LiteralPath "$notes\$step.json")) {
            if ($other.HasExited -or (Get-Date) -gt $until) { throw "The administrator's half did not answer about '$step'." }
            Start-Sleep -Milliseconds 200
        }
        Get-Content -LiteralPath "$notes\$step.json" -Raw | ConvertFrom-Json
    }

    function Test-Installed($answer, [string]$folder, [string]$version) {
        Check 'the setup ended well' ($answer.exit -eq 0) "$($answer.exit), $($answer.seconds) s"
        Check 'the files are there' ($answer.found.files -gt 500) "$($answer.found.files)"
        Check 'its service is of the version' ($answer.found.version -eq '2.0.0.0') $answer.found.version
        Check 'one entry among the installed apps' (@($answer.found.entries | Where-Object { $_ -notmatch 'hidden' }).Count -eq 1) ($answer.found.entries -join '; ')
        Check 'and of this version' ([bool]($answer.found.entries -match [regex]::Escape($version)))
        Check 'the task starts the service of this folder' ($answer.found.task -and $answer.found.task.program -eq "$folder\service\CapFrameX.Service.Start.exe") "$($answer.found.task.program)"
        Check 'as this user, with administrator rights' ($answer.found.task -and $answer.found.task.level -eq 'Highest' -and $answer.found.task.user -match [regex]::Escape($env:USERNAME)) "$($answer.found.task.user), $($answer.found.task.level)"
        Check 'two shortcuts' ($answer.found.shortcuts -eq 2) "$($answer.found.shortcuts)"
        Check 'a file with captures is opened by the program of this folder' ($answer.found.ending -eq 'CapFrameX.Captures.Trial' -and $answer.found.opens -eq "`"$folder\CapFrameX.exe`" `"%1`"") "$($answer.found.opens)"
    }

    function Test-Gone($answer) {
        Check 'the setup ended well' ($answer.exit -eq 0) "$($answer.exit), $($answer.seconds) s"
        Check 'nothing runs' (@($answer.found.running).Count -eq 0) ($answer.found.running -join ', ')
        Check 'nor does it open files any more' (-not $answer.found.ending -and -not $answer.found.opens) "$($answer.found.ending) $($answer.found.opens)"
        Check 'no folder, entry, task, shortcut or key' (-not $answer.found.folder -and -not @($answer.found.entries).Count -and -not $answer.found.task -and -not $answer.found.shortcuts -and -not $answer.found.key) ("files {0}, entries {1}, task {2}, shortcuts {3}, key {4}" -f $answer.found.files, @($answer.found.entries).Count, [bool]$answer.found.task, $answer.found.shortcuts, $answer.found.key)
    }

    $answer = Invoke-Step 'refused' "Below a folder of the user's"
    Check 'the setup refuses' ($answer.exit -ne 0) "$($answer.exit), $($answer.seconds) s"
    Check 'and leaves nothing' (-not $answer.found.folder -and -not $answer.found.task -and -not @($answer.found.entries).Count -and -not $answer.found.key)
    Check 'its log says why' ([bool](Get-ChildItem "$notes\refused*.log" | Select-String -SimpleMatch 'nobody else may be able to replace its folder' -List))

    # Exactly what Folders.Own sets: the system and administrators everything, users reading, and nothing from the folder above.
    function Test-Own($answer) { Check 'the folder has permissions of its own' ($answer.found.permissions -match '^O:BA(G:\w+)?D:P(AI)?\(A;OICI;FA;;;SY\)\(A;OICI;FA;;;BA\)\(A;OICI;0x1200a9;;;BU\)$') $answer.found.permissions }

    $answer = Invoke-Step 'own' "Directly on the drive: $ofItsOwn"
    Test-Installed $answer $ofItsOwn '2.0.0.0'
    Test-Own $answer
    Check 'it does not start with Windows, since nobody said so' ($answer.found.task -and -not $answer.found.task.atLogon)
    $answer = Invoke-Step 'ownUpdate' 'The next version, into the same folder'
    Test-Installed $answer $ofItsOwn '2.0.0.1'
    Test-Own $answer
    Check 'it still does not start with Windows' ($answer.found.task -and -not $answer.found.task.atLogon)
    Test-Gone (Invoke-Step 'ownGone' 'Removed again')

    $answer = Invoke-Step 'programs' "In Program Files: $programs"
    Test-Installed $answer $programs '2.0.0.0'

    Write-Host 'Started as by somebody who never had 2.0: a window comes'
    foreach ($file in $aside.Keys | Where-Object { $_ -ne 'hook' }) { Remove-Item -LiteralPath $aside[$file] -ErrorAction SilentlyContinue }
    Start-Process "$programs\CapFrameX.exe"
    $health, $after = Wait-Service
    Check 'the service answers' ([bool]$health) "$($health.informationalVersion), after $after s"
    Start-Sleep -Seconds 5
    $running = @(Get-Process CapFrameX, CapFrameX.Service.Windows, CapFrameX.Service.Start -ErrorAction SilentlyContinue | ForEach-Object ProcessName | Sort-Object -Unique)
    Check 'the window, the service and its starter run' ($running.Count -eq 3) ($running -join ', ')
    Check 'the first start asks its questions' ((Get-Answer 'settings').welcome.answered -eq $false)
    $sources = @((Get-Answer 'records/import/sources').sources)
    $stated = Get-Content -LiteralPath "$roaming\Configuration\AppSettings.json" -Raw -ErrorAction SilentlyContinue
    if ($stated -and @($own.Keys -like '*\Captures\*.json').Count) { Check 'and names the captures of 1.x' ($sources.Count -gt 0) (($sources | ForEach-Object { "$($_.path): $($_.captureCount), $([math]::Round($_.bytes / 1MB)) MB" }) -join '; ') }
    if ($Pictures) { New-Item -ItemType Directory -Path $Pictures -Force | Out-Null; Check 'a picture of it' (Save-Picture "$Pictures\first-start.png") "$Pictures\first-start.png" }

    $earlier = @(Get-Process CapFrameX, CapFrameX.Service.Windows, CapFrameX.Service.Start -ErrorAction SilentlyContinue | ForEach-Object Id)
    $answer = Invoke-Step 'update' 'The next version comes while they run, and opens the window again'
    Test-Installed $answer $programs '2.0.0.1'
    Check 'both were ended' (-not @(Get-Process -Id $earlier -ErrorAction SilentlyContinue).Count)
    Check 'in order: the setup did not have to end anything itself' (-not (Get-ChildItem "$notes\update*.log" | Select-String -SimpleMatch 'which did not end when it was asked' -List))
    Check 'it still starts with Windows' ($answer.found.task -and $answer.found.task.atLogon)

    $health, $after = Wait-Service
    Check 'the new version runs, and nobody started it' ([bool]$health) "after $after s"
    Start-Sleep -Seconds 5
    # Of a program with administrator rights this half does not get to know the path.
    $window = @(Get-Process CapFrameX -ErrorAction SilentlyContinue | Where-Object { $_.MainWindowHandle -ne [IntPtr]::Zero })
    Check 'its window has the rights of the user' ($window.Count -eq 1 -and $window[0].Path -eq "$programs\CapFrameX.exe") "$($window.Count) windows"
    Check 'and asks again, since nobody answered' ((Get-Answer 'settings').welcome.answered -eq $false)
    Check 'nothing was imported without an answer' ((Get-Answer 'records/import/run').state -eq 'none')
    Test-Gone (Invoke-Step 'gone' 'Removed while it runs')
    $ended = $true
}
catch { Check "ended early" $false "$_" }
finally {
    if ($other) {
        New-Item -ItemType File -Path "$notes\enough" -Force | Out-Null
        Write-Host 'Tidying up'
        if (-not $other.WaitForExit(600000)) { Check 'the administrator''s half ended' $false }
        if (Test-Path -LiteralPath "$notes\end.json") {
            $end = Get-Content -LiteralPath "$notes\end.json" -Raw | ConvertFrom-Json
            Check 'nothing of the trials is left' (-not @($end.left).Count -and -not @($end.folders).Count -and -not $end.task) "$($end.left) $($end.folders)"
        }
        if (Get-Process CapFrameX.Service.Windows -ErrorAction SilentlyContinue) { Check 'the user''s settings and database are put back' $false "a service runs still; they are in $notes\aside" }
        else {
            $wrong = @(Restore-Aside "$notes\aside" $kept)
            Check 'the user''s settings and database are put back' (-not $wrong.Count) ($wrong -join ', ')
            foreach ($path in $itsOwn) { if (Test-Path -LiteralPath $path) { Remove-Item -LiteralPath $path -Recurse -Force -ErrorAction SilentlyContinue } }
            Check 'and what they made there is gone' (-not @($itsOwn | Where-Object { Test-Path -LiteralPath $_ }).Count)
        }
        $now = Get-Own
        $changed = @($own.Keys | Where-Object { $now[$_] -ne $own[$_] })
        Check 'no other file of the user''s has changed or gone' (-not $changed.Count) ($changed -join ', ')
        $new = @($now.Keys | Where-Object { -not $own.ContainsKey($_) })
        if ($new.Count) { Write-Host "         new: $($new -join ', ')" }
        Check 'the installed CapFrameX 1.x is as it was' ((Get-Earlier) -eq $before)
    }

    if ($failures.Count -and $other) { Write-Host "The logs are in $notes" -ForegroundColor Yellow }
    else { Remove-Item -LiteralPath $notes -Recurse -Force -ErrorAction SilentlyContinue }
}

Write-Host ''
if ($failures.Count) { Write-Host "$($failures.Count) failed." -ForegroundColor Red; exit 1 }
Write-Host 'All fine.' -ForegroundColor Green
