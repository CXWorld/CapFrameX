# CapFrameX Portable Mode

## Overview

CapFrameX now supports a portable mode that keeps the application and its data in a single folder. This is useful for running from USB drives, network shares, or keeping multiple isolated installations.

## How It Works

Portable mode is activated by placing a `portable.json` file in the same directory as the CapFrameX executable. When the application starts, it checks for this file and redirects all data storage to paths relative to the application directory.

### Key Features

- **Self-contained**: All configuration, captures, screenshots, and logs are stored relative to the application folder
- **Nothing in `%AppData%\CapFrameX` or `Documents` for your data**: settings, captures, screenshots and logs stay in the folder. [What is written elsewhere](#what-is-written-outside-the-folder) lists the exceptions
- **Configurable paths**: All storage paths can be customized via `portable.json`

## portable.json Configuration

Create a `portable.json` file in the CapFrameX application directory with the following structure:

```json
{
  "portable": true,
  "paths": {
    "config": "./Portable/Config",
    "captures": "./Portable/Captures",
    "screenshots": "./Portable/Screenshots",
    "logs": "./Portable/Logs",
    "cloud": "./Portable/Captures/Cloud"
  }
}
```

### Configuration Options

| Property | Description | Default |
|----------|-------------|---------|
| `portable` | Enables portable mode when `true` | `true` |
| `paths.config` | Configuration files (AppSettings.json, overlay configs, sensor config, UI state) | `./Portable/Config` |
| `paths.captures` | Capture recordings | `./Portable/Captures` |
| `paths.screenshots` | Screenshot storage | `./Portable/Screenshots` |
| `paths.logs` | Log files | `./Portable/Logs` |
| `paths.cloud` | Cloud download directory | `./Portable/Captures/Cloud` |

Paths are relative to the application directory, with or without the `./` prefix; full paths work too. In JSON, a backslash has to be doubled: write `D:\\Captures` or `D:/Captures`. A path that is missing or empty takes its default.

A folder inside the application directory that you select in CapFrameX (captures, screenshots, cloud downloads) is stored relative to it, so it still fits after you move the folder or copy `Portable` into a newer version. Up to 1.9.3 the full path was stored: select such a folder again if it still points to the old location.

## Requirements

When running in portable mode, the following dependencies must be installed on the system:

- **.NET 11.0 Desktop Runtime (x64)** - [Download](https://dotnet.microsoft.com/download/dotnet/11.0) (CapFrameX 1.9.0 to 1.9.2: [.NET 10.0](https://dotnet.microsoft.com/download/dotnet/10.0))
- **Visual C++ v14 Redistributable (x64)**, 14.52.37025 or newer recommended - [Download](https://aka.ms/vc14/vc_redist.x64.exe)

The native .NET application host checks the Desktop Runtime before managed startup. Once CapFrameX
starts, its dependency checker validates the expected .NET 11 Desktop Runtime and Visual C++ runtime.
Without a Visual C++ runtime it exits with a message; an older one only leaves a warning in the log.

## Vulkan layer registration

Vulkan games show the in-game overlay through the CapFrameX Vulkan layer, which the Vulkan loader only
finds through the registry. Extracting the portable package writes no registry values, so at startup
the portable version compares the registration with the layers in its own `vulkan` folder (`vulkan` for
x64, `vulkan\x86` for x86). When no CapFrameX layer is registered, when one bitness has none, or when
the registered layer uses other files than this folder, it asks whether to register the layers of this
folder. Layers of an installed CapFrameX with identical files count as a match.

**Yes** copies the `vulkan` folder to `%ProgramData%\CapFrameX\VulkanLayer`, which only administrators can
change, and runs `Register-CapFrameXVulkanLayer.ps1` of that copy with the rights of CapFrameX (it always
runs elevated). The script:

- registers the x64 manifest in the 64-bit view and the x86 manifest in the 32-bit view (`WOW6432Node`)
  of `HKLM\SOFTWARE\Khronos\Vulkan\ImplicitLayers`,
- disables every other CapFrameX layer registration there (value `1`, not deleted), because the loader
  identifies the layer by its name and would otherwise pick one of them,
- removes CapFrameX layer registrations from HKCU, which elevated games ignore and which break the
  layer for the other bitness.

An installed CapFrameX then uses the portable layers too, until you repair its installation. Restart
Vulkan games that were running. **No** is remembered: CapFrameX asks again only when the layers of the
folder or their registration change, for example after extracting a newer version. Moving the folder
changes neither.
The Info tab shows the current registration.

### Removing the registration

The registration and the copy stay on the PC when you delete the portable folder, and Vulkan games keep
loading the layer. Remove them first: the Info tab shows a delete button in the "Vulkan layer" tile while
layers of the portable version are registered. CapFrameX does not offer the registration again until the
layers or their registration change. If CapFrameX is also installed, repair the installation afterwards to
enable its own registration again.

If the portable folder is already gone, run the script of the copy from an elevated PowerShell, then delete
`%ProgramData%\CapFrameX\VulkanLayer`:

```powershell
Get-ChildItem "$env:ProgramData\CapFrameX\VulkanLayer\*\Register-CapFrameXVulkanLayer.ps1" | Select-Object -First 1 |
    ForEach-Object { powershell -NoProfile -ExecutionPolicy Bypass -File $_.FullName -Unregister }
```

`-ValidateOnly` only shows the planned changes. Without `-Unregister`, the script registers the layers of the
folder it lies in.

## 1.9.3

Installer and portable builds of **1.9.3.2** include the in-game overlay: keep the `hook` and `vulkan` folders, including their x86 subfolders, alongside the application. The `benchlab-service` folder contains the bundled service, which CapFrameX starts when needed; compatible separately installed services are also supported.

The installer defaults to `C:\Program Files\CapFrameX`, with the x64 Vulkan layer and its manifest in `vulkan` and the x86 pair in `vulkan\x86` beneath that folder. It registers them in their respective HKLM registry views. Earlier installers used `C:\Program Files (x86)\CapFrameX`. Portable extraction does not register the layers; the portable version offers this at startup, see [Vulkan layer registration](#vulkan-layer-registration).

The release bundles **CX-PresentMon 2.6.1**, the CapFrameX-maintained PresentMon build, with fixes for accumulating stale timing data, stalled output after frame-generation changes and display times under frame generation. All shipped Windows binaries must pass the [release signature checks](scripts/RELEASE_SIGNING.md).

**PC Latency correction:** Disabling PC Latency in the settings does not fix the PresentMon tracking problem, contrary to our [earlier post on X](https://x.com/CapFrameX/status/2105998858019078230). Application-timing tracking remains active independently of this setting; the fix is included in the bundled CX-PresentMon 2.6.1.

## Updating to the revised v1.9.0 package

The revised package contains application version **1.9.0.8**. Extract it into a new folder, then copy your existing `Portable` data folder and any customized `portable.json` into that folder. Overwriting an older application folder can leave removed in-game overlay and BENCHLAB service binaries behind.

In the stable v1.9.0 package, the in-game overlay is unavailable until our code-signing certificate is available. Hook-free and RTSS rendering remain supported. BENCHLAB monitoring requires a separately installed compatible service; v1.9.0 does not include or launch a bundled service executable.

## Creating a Portable Distribution

1. Copy the CapFrameX application files to a folder
2. Create a `portable.json` file with the configuration above
3. (Optional) Pre-create the `Portable` subdirectory with: `Config`, `Captures`, `Screenshots`, `Logs`
4. The application is now portable and can be moved to any location

## Behavior Differences

| Feature | Installed Mode | Portable Mode |
|---------|---------------|---------------|
| Config storage | `%AppData%\CapFrameX\Configuration` | `./Portable/Config` |
| Captures storage | `Documents\CapFrameX\Captures` | `./Portable/Captures` |
| Screenshots | `Documents\CapFrameX\Screenshots` | `./Portable/Screenshots` |
| Application logs | `%AppData%\CapFrameX\Logs` | `./Portable/Logs` |
| Native OSD logs | `%TEMP%\cfx-osd-logs` | `%TEMP%\cfx-osd-logs` |
| UI state (window size, column widths) | `%LocalAppData%\Jot` | `./Portable/Config` |
| Window title | "CapFrameX" | "CapFrameX Portable" |
| Config migration | Migrates old settings | Skipped |
| Start with Windows | Available | Disabled |

## What is written outside the folder

- `%LocalAppData%\CapFrameX\hook`: the copy of the DirectX hook that the in-game overlay injects
- `%AppData%\CapFrameX\Configuration\OsdDebug.json` and user environment variables: only for the extended OSD logging, which the modules inside a game read from there
- `%TEMP%\cfx-osd-logs`: native OSD logs
- `%ProgramData%\CapFrameX\VulkanLayer` and `HKLM`: the Vulkan layers, only if you agree to their registration
- The PawnIO driver for the hardware sensors, if it is not installed yet

## Notes

- Settings configured in portable mode are stored in the portable config folder and won't affect or be affected by an installed version
- The `portable.json` file must be valid JSON. If it cannot be read, CapFrameX shows the reason and closes instead of using the settings of an installed version. `"portable": false` switches to installed mode
- If the log folder cannot be created, for example on a read-only or missing drive, CapFrameX shows the reason and closes
- Directories are automatically created if they don't exist
