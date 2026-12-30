<#
.SYNOPSIS
Builds the setup of CapFrameX 2.0 for Windows: the desktop program, the page, the service and what installs them.

.DESCRIPTION
Two halves, so that a release can sign in between:

  Payload   build\payload: every file as it lies on a user's PC, and nothing else
  Setup     build\setup\bin\Bundle\CapFrameXSetup-<version>.exe, out of build\payload as it is

Nothing is downloaded: the NuGet packages, node_modules and the CEF package have to be there (dotnet restore, npm ci, node host/cef/fetch.mjs).
Nothing is installed or registered either.

.PARAMETER Stage
Payload, Setup, or both.

.PARAMETER Trial
A setup of another name, folder and identity that registers no Vulkan layer and leaves 1.x alone: to try it beside an installed CapFrameX. It
registers the task "CapFrameX Service" as the real one does. Never for users.

.PARAMETER TrialVersion
With Trial: a version of its own, to try an update from one trial to the next.

.PARAMETER Out
Where everything is built. By default the folder build beside this script, which Git does not see.
#>
[CmdletBinding()]
param(
    [ValidateSet('All', 'Payload', 'Setup')][string]$Stage = 'All',
    [switch]$Trial,
    [ValidatePattern('^\d+\.\d+\.\d+\.\d+$')][string]$TrialVersion,
    [string]$Out
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
# Not as the default above: Windows PowerShell 5.1 does not know $PSScriptRoot there yet, and would build into the root of the drive.
if (-not $Out) { $Out = "$PSScriptRoot\build" }
if (-not [IO.Path]::IsPathRooted($Out)) { throw 'Out has to be a full path.' }
$repository = (Resolve-Path -LiteralPath "$PSScriptRoot\..\..").Path
$payload = "$Out\payload"
$version = (Get-Content -LiteralPath "$repository\version\Version-2.0.txt" -Raw).Trim()
if ($version -notmatch '^\d+\.\d+\.\d+\.\d+$') { throw "version\Version-2.0.txt has to say four numbers, such as 2.0.0.0, and says '$version'." }

$studio = & "${env:ProgramFiles(x86)}\Microsoft Visual Studio\Installer\vswhere.exe" -latest -products * -version '[18.0,19.0)' -property installationPath
if (-not $studio) { throw 'Visual Studio 2026 is needed.' }
$msbuild = "$studio\MSBuild\Current\Bin\MSBuild.exe"

# A program that fails ends the script. Windows PowerShell makes errors of what it writes to stderr otherwise.
function Invoke-Tool([string]$what, [string]$program, [string[]]$arguments) {
    Write-Host "== $what" -ForegroundColor Cyan
    $before = $ErrorActionPreference
    $ErrorActionPreference = 'Continue'
    try { & $program @arguments | Out-Host } finally { $ErrorActionPreference = $before }
    if ($LASTEXITCODE -ne 0) { throw "$what failed with $LASTEXITCODE." }
}

function Build-Payload {
    $service = "$payload\service"
    $native = @(
        'CapFrameX.Service.Windows\native\CapFrameX.Service.Start\CapFrameX.Service.Start.vcxproj'
        'source\CapFrameX.Hwinfo\CapFrameX.Hwinfo.vcxproj'
        'source\CapFrameX.IGCL\CapFrameX.IGCL.vcxproj'
        'source\CapFrameX.ADLX\CapFrameX.ADLX.vcxproj')
    foreach ($project in $native) {
        Invoke-Tool (Split-Path $project -Leaf) $msbuild @("$repository\$project", '/p:Configuration=Release', '/p:Platform=x64', '/m', '/v:m', '/nologo')
    }

    # From nothing, so that no file of an earlier build comes along. Only what this script made: it marks its folder.
    if (Test-Path -LiteralPath $payload) {
        if (-not (Test-Path -LiteralPath "$Out\.cfx-setup")) { throw "'$payload' was not made by this script. Please move it away." }
        Remove-Item -LiteralPath $payload -Recurse -Force
    }
    New-Item -ItemType Directory -Path $service -Force | Out-Null
    Set-Content -LiteralPath "$Out\.cfx-setup" -Value 'Made by Build-Setup.ps1, which removes the folder payload beside this file.'

    # With .NET inside: 1.x' users have the runtime for desktop programs, not the one for a web server, and what the service runs on is
    # then ours to update.
    Invoke-Tool 'The service' 'dotnet' @('publish', "$repository\CapFrameX.Service.Windows\src\CapFrameX.Service.Windows", '-c', 'Release', '-r', 'win-x64',
        '--self-contained', 'true', "-p:Version=$version", '-p:IncludeSourceRevisionInInformationalVersion=false', '-o', $service, '-v', 'q', '-nologo', '-clp:ErrorsOnly')

    Invoke-Tool 'The page' 'npm.cmd' @('--prefix', "$repository\CapFrameX.UI", 'run', 'build')

    # In a build folder of its own: one that was configured for measuring must never get to users.
    $cmake = "$studio\Common7\IDE\CommonExtensions\Microsoft\CMake\CMake\bin\cmake.exe"
    if (-not (Test-Path -LiteralPath $cmake)) { $cmake = 'cmake' }
    Invoke-Tool 'The desktop program, configured' $cmake @('-S', "$repository\CapFrameX.UI\host", '-B', "$Out\host", '-A', 'x64', '-DCX_HOST_MEASURE=OFF')
    Invoke-Tool 'The desktop program' $cmake @('--build', "$Out\host", '--config', 'Release', '--parallel')
    if (-not (Test-Path -LiteralPath "$Out\host\stage\Release\CapFrameX.exe")) { throw 'There is no desktop program: without the CEF package only its tests are built. See CapFrameX.UI\host\README.md.' }
    Copy-Item -Path "$Out\host\stage\Release\*" -Destination $payload -Recurse

    # The C++ runtime of the wrappers of the vendors' libraries, beside them. Then the setup needs nobody else's.
    $runtime = Get-ChildItem -Path "$studio\VC\Redist\MSVC\*\x64\Microsoft.VC145.CRT" -Directory | Sort-Object { [version]$_.Parent.Parent.Name } | Select-Object -Last 1
    if (-not $runtime) { throw 'Visual Studio has no C++ redistributables of the toolset v145.' }
    foreach ($file in 'msvcp140.dll', 'vcruntime140.dll', 'vcruntime140_1.dll') { Copy-Item -LiteralPath "$($runtime.FullName)\$file" -Destination $service }

    # For developers and web servers.
    foreach ($file in 'web.config', 'appsettings.Development.json') { Remove-Item -LiteralPath "$service\$file" -ErrorAction SilentlyContinue }
    Get-ChildItem -LiteralPath $service -Filter '*.xml' -File | Where-Object { Test-Path -LiteralPath ([IO.Path]::ChangeExtension($_.FullName, '.dll')) } | Remove-Item

    # What installed it (architecture plan 3.4). Without it the service takes itself for a build, and lets a developer's page in.
    [IO.File]::WriteAllText("$service\installation.json", "{ `"kind`": `"system`", `"packaging`": `"msi`" }`n")

    $licenses = New-Item -ItemType Directory -Path "$payload\licenses" -Force
    Copy-Item -LiteralPath "$repository\LICENSE" -Destination "$licenses\CapFrameX.txt"
    # CapFrameX.ADLX.dll contains code of AMD's ADLX SDK.
    Copy-Item -LiteralPath "$repository\source\CapFrameX.ADLX\SDK\LICENSE" -Destination "$licenses\ADLX.txt"
    # The program of BENCHLAB's maker that speaks to the device.
    Copy-Item -LiteralPath "$repository\benchlab-service\LICENSE-BENCHLAB-Service.txt" -Destination "$licenses\BENCHLAB Service.txt"
    $cef = "$repository\CapFrameX.UI\host\cef\package\$((Get-Content -LiteralPath "$repository\CapFrameX.UI\host\cef\pin.json" -Raw | ConvertFrom-Json).version)"
    Copy-Item -LiteralPath "$cef\LICENSE.txt" -Destination "$licenses\CEF.txt"
    Copy-Item -LiteralPath "$cef\CREDITS.html" -Destination "$licenses\Chromium.html"
    $dotnet = Split-Path (Get-Command dotnet.exe).Source
    Copy-Item -LiteralPath "$dotnet\LICENSE.txt" -Destination "$licenses\.NET.txt"
    Copy-Item -LiteralPath "$dotnet\ThirdPartyNotices.txt" -Destination "$licenses\.NET third parties.txt"
}

# What must be in it and what must not. A native part that was not built leaves no trace elsewhere: the service just goes without it.
function Test-Payload {
    $needed = @(
        'CapFrameX.exe', 'CapFrameX.dll', 'libcef.dll', 'chrome_elf.dll', 'icudtl.dat', 'v8_context_snapshot.bin', 'resources.pak', 'locales\en-US.pak', 'ui\index.html'
        'service\CapFrameX.Service.Windows.exe', 'service\CapFrameX.Service.Start.exe', 'service\installation.json', 'service\coreclr.dll', 'service\hostfxr.dll'
        'service\CapFrameX.IGCL.dll', 'service\CapFrameX.ADLX.dll', 'service\CapFrameX.Hwinfo.dll', 'service\vcruntime140.dll', 'service\vcruntime140_1.dll', 'service\msvcp140.dll'
        'service\cfx_osd_core.dll', 'service\hook\cfx_osd_hook.dll', 'service\hook\x86\cfx_osd_hook.dll'
        'service\vulkan\cfx_osd_vklayer.dll', 'service\vulkan\cfx_osd_vklayer.json', 'service\vulkan\x86\cfx_osd_vklayer.dll', 'service\vulkan\x86\cfx_osd_vklayer.json'
        'service\PawnIo\PawnIO.sys', 'service\e_sqlite3.dll', 'licenses\CapFrameX.txt', 'licenses\ADLX.txt', 'licenses\CEF.txt'
        'service\benchlab-service\BL_Service.exe', 'service\benchlab-service\appsettings.json', 'licenses\BENCHLAB Service.txt')
    $wrong = @($needed | Where-Object { -not (Test-Path -LiteralPath "$payload\$_" -PathType Leaf) } | ForEach-Object { "$_ is missing" })
    if (-not (Get-ChildItem -Path "$payload\service\PresentMon\*.exe" -ErrorAction SilentlyContinue)) { $wrong += 'PresentMon is missing' }

    # Its web server would answer everybody on this PC, without a token.
    $benchlab = "$payload\service\benchlab-service\appsettings.json"
    if ((Test-Path -LiteralPath $benchlab) -and (Get-Content -LiteralPath $benchlab -Raw | ConvertFrom-Json).ApiSettings.Enabled -ne $false) { $wrong += "BENCHLAB's service has its web server on" }

    $files = @(Get-ChildItem -LiteralPath $payload -Recurse -File -Force)
    $wrong += @($files | Where-Object { $_.Name -in 'portable.json', 'capframex.db', 'service.token', 'service.port', 'web.config', 'appsettings.Development.json' -or $_.Extension -in '.lib', '.exp', '.ilk', '.obj' } |
        ForEach-Object { "$($_.FullName.Substring($payload.Length + 1)) must not be in it" })

    foreach ($program in 'CapFrameX.exe', 'CapFrameX.dll', 'service\CapFrameX.Service.Windows.exe') {
        $says = [Diagnostics.FileVersionInfo]::GetVersionInfo("$payload\$program").FileVersion
        if ($says -ne $version) { $wrong += "$program says that it is version $says, not $version" }
    }

    # What only a build for measuring writes into its log (main_win.cpp).
    if ([Text.Encoding]::ASCII.GetString([IO.File]::ReadAllBytes("$payload\CapFrameX.dll")).Contains("to the system's browser: ")) { $wrong += 'CapFrameX.dll is a build for measuring' }

    if ($wrong.Count) { throw "The payload is not right:`n  $($wrong -join "`n  ")" }
    Write-Host ('The payload: {0} files, {1:N0} MB' -f $files.Count, (($files | Measure-Object Length -Sum).Sum / 1MB)) -ForegroundColor Green
}

# What a finished package says of itself. The names are those of Windows Installer's table "Property".
function Read-Package([string]$package, [string[]]$names) {
    $installer = New-Object -ComObject WindowsInstaller.Installer
    $call = { param($on, $what, $kind, $with) $on.GetType().InvokeMember($what, $kind, $null, $on, $with) }
    $database = & $call $installer 'OpenDatabase' 'InvokeMethod' @($package, 0)
    $found = @{}
    try {
        foreach ($name in $names) {
            $view = & $call $database 'OpenView' 'InvokeMethod' @("SELECT ``Value`` FROM ``Property`` WHERE ``Property`` = '$name'")
            & $call $view 'Execute' 'InvokeMethod' $null | Out-Null
            $record = & $call $view 'Fetch' 'InvokeMethod' $null
            $found[$name] = if ($record) { & $call $record 'StringData' 'GetProperty' @([int]1) } else { '' }
            & $call $view 'Close' 'InvokeMethod' $null | Out-Null

            # Each of them keeps the package open, and the next build in the same window could not replace it.
            foreach ($one in $record, $view) { if ($one) { [Runtime.InteropServices.Marshal]::FinalReleaseComObject($one) | Out-Null } }
        }
    }
    finally { foreach ($one in $database, $installer) { [Runtime.InteropServices.Marshal]::FinalReleaseComObject($one) | Out-Null } }
    $found
}

function Build-Setup {
    $build = if ($Trial) { "$Out\trial" } else { "$Out\setup" }
    Invoke-Tool $(if ($Trial) { 'The setup, for a trial' } else { 'The setup' }) $msbuild @("$PSScriptRoot\Bundle\CapFrameX.Setup.wixproj", '/restore', '/t:Rebuild', '/p:Configuration=Release', '/p:Platform=x64',
        "/p:CfxWork=$Out\", "/p:CfxTrial=$("$Trial".ToLowerInvariant())", "/p:CfxVersion=$version", '/v:m', '/nologo')

    # 1.x is replaced by whatever has its identity. So it is looked up in the package itself which of the two this one is.
    $says = Read-Package "$build\bin\Package\CapFrameX.msi" 'UpgradeCode', 'ProductName', 'CFXTRIAL'
    $successor = $says.UpgradeCode -eq '{05DC3AB5-BC82-4FEB-8624-61C39D0AC204}'
    if ($successor -eq [bool]$Trial -or ($says.CFXTRIAL -eq '1') -ne [bool]$Trial -or $says.ProductName -ne $(if ($Trial) { "CapFrameX Setup Trial $version" } else { "CapFrameX $version" })) {
        throw "The package is not the one that was asked for: '$($says.ProductName)', $($says.UpgradeCode)."
    }

    $setup = Get-ChildItem -LiteralPath "$build\bin\Bundle" -Filter $(if ($Trial) { "CapFrameXSetupTrial-$version.exe" } else { "CapFrameXSetup-$version.exe" })
    Write-Host ('{0}: {1:N0} MB' -f $setup.FullName, ($setup.Length / 1MB)) -ForegroundColor Green
}

if ($Stage -ne 'Setup') { Build-Payload }
Test-Payload

# After the payload was looked at, whose programs have the real one.
if ($Trial -and $TrialVersion) { $version = $TrialVersion }
if ($Stage -ne 'Payload') { Build-Setup }
