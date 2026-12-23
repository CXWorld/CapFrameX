---
paths:
  - "source/Directory.Packages.props"
  - "source/CapFrameXInstaller/**"
  - "source/CapFrameXBootstrapper/**"
  - "source/CapFrameXBootstrapper.BAFunctions/**"
  - "source/CapFrameX.CustomInstallerActions/**"
  - "scripts/Test-InstallerMigration.ps1"
  - "/.github/workflows/*.yml"
---

# Installer and setup bundle

## Prerequisites

- Visual Studio 2026 (toolset v145; the native projects pin it)
- WiX Toolset v6.0.2 — nothing to install. `CapFrameXInstaller` and `CapFrameXBootstrapper` are SDK-style projects (`<Project Sdk="WixToolset.Sdk/6.0.2">`); MSBuild restores the SDK and the `WixToolset.*.wixext` extensions from NuGet, so build them with `/restore`. The extension versions live in `source/Directory.Packages.props` and must match the SDK version. Stay on v6: WiX v7 requires accepting the Open Source Maintenance Fee EULA before it builds, which is the owner's decision. The HeatWave Visual Studio extension only adds IDE integration.
- C++ MFC build tools

## Build Installer

```bash
msbuild source\CapFrameXInstaller\CapFrameXInstaller.wixproj /restore /p:SolutionDir=%CD%\ /p:Configuration=Release /p:Platform=x64
msbuild source\CapFrameXBootstrapper\CapFrameXBootstrapper.wixproj /restore /p:SolutionDir=%CD%\ /p:Configuration=Release /p:Platform=x64
```
Build the application (and the native DLLs) first: the MSI's file list is harvested at build time
from `source\CapFrameX\bin\x64\<Configuration>\net11.0-windows` by the `<Files>` element in
`Product.wxs`, whose `<Exclude>` entries replace the former `heat.exe` step and `filter.xslt`.
The bundle stays a 32-bit Burn bundle (`InstallerPlatform=x86`), as WiX v3 bundles were; the chained
MSI is x64. Its VC++ redistributables are remote payloads verified by their Authenticode signer.
They must be at least as new as the toolset (v145) that builds the native DLLs. Setup compares the
installed version and updates an older runtime; the app only logs a warning for one
(`AppDependencyChecker.MinimumVCRedistVersion`, which goes up together with `Bundle.wxs`). For a new
version, `wix burn remotepayload -packagetype exe -usecertificate <file>` prints the payload attributes.
The bundle also builds `CapFrameXBootstrapper.BAFunctions` (native, always Win32, packages restored by
`/restore` or `nuget restore`): a BAFunctions DLL for WixStdBA that plans a newer installed CapFrameX
bundle as an upgrade instead of a downgrade. Without it Burn refuses to run an older setup
(`0x80070666`) although the MSI allows downgrades, which also blocks the in-app rollback. Only setups
that contain the DLL can downgrade; releases built before it still refuse.
