# CapFrameX Service Installer

This WiX installer package installs the CapFrameX Service as a Windows service.

## Features

- **Service Installation**: Installs CapFrameX Service as a Windows service that starts automatically
- **.NET 11 Runtime Check**: Validates that .NET 11 runtime is installed before installation
- **Complete Deployment**: Includes all necessary binaries (service DLLs and native hardware monitoring DLLs)
- **Data Folders**: Creates application data folders for database and logs with proper permissions
- **Automatic Service Recovery**: Configures the service to automatically restart on failure

## Prerequisites

- WiX Toolset v6.0 or later
- .NET 11 SDK
- Visual Studio 2022 or MSBuild

## Building the Installer

1. Build the CapFrameX.Service.Api project in Release configuration:
   ```bash
   dotnet build src\CapFrameX.Service.Api\CapFrameX.Service.Api.csproj -c Release
   ```

2. Build the native C++ DLLs (ADLX, Hwinfo, IGCL) in Release|x64 configuration

3. Build the installer project:
   ```bash
   dotnet build src\CapFrameX.Service.Installer\CapFrameX.Service.Installer.wixproj -c Release
   ```

The installer MSI will be created in the `bin\Release\` directory.

## For the installer of 2.0 (work package W2)

This package is the former one, which installs a Windows service. The installer of 2.0 (`dev-plans/CapFrameX_2.0_Windows_Service_DevPlan.md`, 2.2)
has to bring these as well:

- **`CapFrameX.Service.Start.exe`**, the program the scheduled task runs. It lies beside `CapFrameX.Service.Windows.exe`, and
  `CapFrameX.Service.Windows.exe --register-task` refuses without it. Build it before the service:
  ```bash
  msbuild CapFrameX.Service.Windows\native\CapFrameX.Service.Start\CapFrameX.Service.Start.vcxproj /p:Configuration=Release /p:Platform=x64
  ```
- **To be signed** in a release: `CapFrameX.Service.Start.exe` and `CapFrameX.Service.Windows.exe` with the service's own libraries, `cfx_osd_core.dll`, the
  hooks (`hook\`), the Vulkan layers (`vulkan\`), `CapFrameX.IGCL.dll`, `CapFrameX.ADLX.dll`, `CapFrameX.Hwinfo.dll` and PresentMon.
- **The desktop program** (UI plan 6.2a): `CapFrameX.exe`, which is CEF's `bootstrap.exe` renamed and with our icon and version, and `CapFrameX.dll`, the host. Both
  are to be signed, with the same certificate. *Open:* whether that is done on the bootstrap of the ordinary package, or whether the one of CEF's `_signed` package carries a
  signature of CEF's own that could stay. It hardly can once icon and version are ours, since changing the file breaks a signature. Whether CEF's libraries are signed as well is part of the same question.
- **The end of a running service** before an update or the removal: `POST /api/app/shutdown`. Ending the task is not enough, the service goes on.
- **The folder's permissions**, where the user chooses one on a second drive: everybody may change files there, and the task is not registered then.
- **The Visual C++ runtime** for `CapFrameX.IGCL.dll`, `CapFrameX.ADLX.dll` and `MonoPosixHelper.dll`. The starter has its own inside it.

## Installation Locations

- **Service Binaries**: `C:\Program Files\CapFrameX Service\`
- **Database**: `C:\ProgramData\CapFrameX\Service\Database\`
- **Logs**: `C:\ProgramData\CapFrameX\Service\Logs\`

## Service Details

- **Service Name**: CapFrameXService
- **Display Name**: CapFrameX Service
- **Description**: CapFrameX background service for frame capture and hardware monitoring
- **Account**: LocalSystem
- **Startup Type**: Automatic

## Upgrading

The installer supports major upgrades. Installing a newer version will automatically uninstall the previous version while preserving data in ProgramData.

## Uninstallation

The service will be stopped and removed during uninstallation. The installer will also clean up the program files, but application data (database and logs) will be preserved.
