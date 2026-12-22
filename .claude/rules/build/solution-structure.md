---
paths:
  - "/CapFrameX.sln"
  - "source/**/*.csproj"
  - "source/CapFrameX.Webservice.Host/**"
  - "source/CapFrameX.Webservice.Implementation/**"
  - "source/CapFrameX.Webservice.Data/**"
---

# Solution structure

## Solution Structure

The solution (`CapFrameX.sln`) contains ~40 projects mixing C# (`net11.0` / `net11.0-windows`,
plus one .NET Framework 4.7.2 installer-action project) and C++ native code.

## Layer Organization

**UI Layer (WPF + MVVM)**
- `CapFrameX` - Main shell application, entry point, DI container setup (DryIoc)
- `CapFrameX.View` - XAML views and UI controls
- `CapFrameX.ViewModel` - ViewModels for all views (30+ view models)
- `CapFrameX.MVVM` - MVVM infrastructure and base classes

**Core Services**
- `CapFrameX.PresentMonInterface` - Wrapper around Intel PresentMon for frametime capture
- `CapFrameX.Capture.Contracts` - Capture service interfaces
- `CapFrameX.Statistics.NetStandard` - Statistical calculations (percentiles, averages)
- `CapFrameX.Statistics.PlotBuilder` - Chart data generation
- `CapFrameX.Overlay` - Overlay management
- `CapFrameX.Sensor` / `CapFrameX.Sensor.Reporting` - Hardware sensor data collection

**Data Layer**
- `CapFrameX.Data` - File I/O, record management (JSON/CSV capture files)
- `CapFrameX.Data.Session` - Session state management
- `CapFrameX.Configuration` - AppSettings.json handling
- `CapFrameX.Contracts` - Interface definitions

**Native Interop (C++ DLLs)**
- `CapFrameX.RTSSInterface` - Rivatuner Statistics Server integration
- `CapFrameX.Hwinfo` - HWInfo64 sensor integration
- `CapFrameX.IGCL` - Intel Graphics Control Library
- `CapFrameX.ADLX` - AMD Display Library

**Webservice (ASP.NET Core, `net11.0`)**
- `CapFrameX.Webservice.Host` - API host
- `CapFrameX.Webservice.Implementation` - Business logic
- `CapFrameX.Webservice.Data` - DTOs, commands and queries; `net11.0`, and the only
  webservice project the desktop app references (through `CapFrameX.ViewModel`)

Data is served from Squidex (`SquidexService`), not from a database — the Entity Framework
persistence layer was dropped.

**Charting**
- `CapFrameX.Charts/Core40` - Vendored LiveCharts core
- `CapFrameX.Charts/WpfView` - Vendored LiveCharts WPF controls
- OxyPlot is consumed through NuGet packages rather than a repository project

## Key Dependencies

- Prism 9.x (MVVM framework)
- DryIoc (IoC container)
- MahApps.Metro + MaterialDesign (UI styling)
- System.Reactive (Rx)
- OxyPlot 2.2 NuGet packages (charting)
- Serilog (logging)
