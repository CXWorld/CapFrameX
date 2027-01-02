# CLAUDE.md

This file provides guidance to Claude Code (claude.ai/code) when working with code in this repository.

## Project Overview

CapFrameX is a Windows desktop application for frametime capture and analysis, built on Intel's PresentMon. It provides an overlay via Rivatuner Statistics Server (RTSS) and is used for gaming performance benchmarking.

## How this documentation is organized

This file holds what every session needs. Everything else lives in one file per topic under
`.claude/rules/` (see "Topic index"), with the files it applies to in its `paths` frontmatter.

- **Reading.** A rule loads by itself when Claude reads, writes or edits a file that matches its
  `paths`, not on a search (Grep, Glob) and not on `sed`. Before you plan, answer a question or work
  on a topic without opening its files, read its rule. The same goes for work in the sibling repository
  CapFrameX.OSD, whose files match no pattern here.
- **Writing.** A new finding goes into the rule of its topic, not into this file. A new topic gets a
  file of its own with `paths` and a line in the index. `paths` name real files: when a class moves or
  is renamed, change the pattern with it. Without valid `paths`, a rule loads in every session.
- **Size.** Keep this file under 200 lines and a rule well under 40,000 characters: Claude receives
  only the start of a longer one.
- **Section titles.** Commits, `dev-plans/` and `external/CapFrameX.OSD-prebuilt/README.md` refer to
  sections of this file by title. The titles are unchanged; search `.claude/rules/` for them.
- **Scope.** The rules describe the desktop application under `source/`. CapFrameX 2.0
  (`CapFrameX.Service.*`, `CapFrameX.UI`) exists from `release/2.0.0` on and is documented in the
  `dev-plans/` there; the few patterns for it match nothing on a 1.9 branch.

## Build Commands

Prerequisites: Visual Studio 2026 (toolset v145; the native projects pin it) with the C++ MFC build
tools. WiX v6 comes from NuGet, nothing to install.

### Build the Main Application
```bash
nuget restore CapFrameX.sln
msbuild source\CapFrameX\CapFrameX.csproj /p:Configuration=Release /p:Platform=x64 /p:VisualStudioVersion=18.0
```

### Build Native C++ Components (required for full functionality)
```bash
msbuild source\CapFrameX.Hwinfo\CapFrameX.Hwinfo.vcxproj /p:Configuration=Release /p:Platform=x64 /p:VisualStudioVersion=18.0
msbuild source\CapFrameX.IGCL\CapFrameX.IGCL.vcxproj /p:Configuration=Release /p:Platform=x64 /p:VisualStudioVersion=18.0
msbuild source\CapFrameX.ADLX\CapFrameX.ADLX.vcxproj /p:Configuration=Release /p:Platform=x64 /p:VisualStudioVersion=18.0
```
Build them before the application. They are reached through P/Invoke only, so they are solution
build dependencies, not project references, and they build into their own
`source\<project>\x64\<Configuration>\`. The `StageCapFrameXNativeRuntime` target in
`CapFrameX.csproj` copies the three DLLs from there next to `CapFrameX.exe` and logs every DLL it
cannot find; a missing one does not fail the build, the sensor groups just fall back silently.
`CapFrameX.RTSSInterface` (C++/CLI) is an ordinary project reference and needs no staging.

### Output layout
Every project builds into its own `bin\x64\<Configuration>\<tfm>\` (`obj\` beside it); the native
projects into `x64\<Configuration>\`. There is no shared output folder: `source\bin` and the flat
`source\CapFrameX\bin\x64\<Configuration>\` were the former LibreHardwareMonitorLib and .NET
Framework layouts. Folders for other target frameworks (`net10.0-windows`, `net9.0`, `netstandard2.0`, `net472`, ...)
are leftovers of earlier builds and can be deleted.

### Run Tests
MSTest. Unit tests only; the filter is what excludes the `Integration` category:
```bash
vstest.console source\CapFrameX.Test\bin\x64\Release\net11.0-windows\CapFrameX.Test.dll /Platform:x64 /TestCaseFilter:TestCategory!=Integration
```
The `Integration` tests need an elevated shell and a Vulkan-capable GPU, and report missing
prerequisites as *skipped*: `.claude/rules/build/testing.md`.

### Build Output
- Platform: x64
- Target framework: `net11.0-windows` from 1.9.3 on (1.9.0 to 1.9.2: `net10.0-windows`; SDK-style projects; legacy 1.8.x was .NET Framework 4.7.2)
- Main output: `source\CapFrameX\bin\x64\Release\net11.0-windows\`
- Installer output: `source\CapFrameXBootstrapper\bin\x64\Release\CapFrameXBootstrapper.exe`

## Architecture

`CapFrameX.sln` holds about 40 projects in C# (`net11.0` / `net11.0-windows`) and native C++: a WPF
application with MVVM on Prism 9 and DryIoc. `source/CapFrameX` is the shell and entry point
(`Bootstrapper` sets up the container), `CapFrameX.View` and `CapFrameX.ViewModel` the pages,
`CapFrameX.Contracts` the interfaces. PresentMon delivers the frames
(`CapFrameX.PresentMonInterface`), `CaptureManager` (`CapFrameX.Data`) turns them into capture files.
The overlay has several renderers (`IAppConfiguration.OverlayRenderer`): RTSS, the in-game hook with
the Vulkan layer, and the hook-free window. The last two come from the private repository
CapFrameX.OSD, as prebuilt binaries in `external/` or from a sibling checkout;
`CapFrameX.OSD.Integration` connects them.

## Tick counts since .NET 11

On Windows, .NET 11 takes `Environment.TickCount` and `Environment.TickCount64` from
`QueryUnbiasedInterruptTime`, which leaves out the time the system was asleep; kernel32's
`GetTickCount`/`GetTickCount64` still count it. Under .NET 10 both were the same; on the development
PC on 2026-11-15 they were 16.8 days apart. `Environment.TickCount*` is fine for intervals measured
only in managed code. A value compared with a native tick needs the native clock: the hook's and the
Vulkan layer's shared-memory stamps (heartbeats, `LastVulkanPresentTickMs`) through
`HookStatusProbe.CurrentTickCount`, `KBDLLHOOKSTRUCT.time` and `GetMessageTime` through
`HotkeyLatency.NowTick`. With `Environment.TickCount*` there, the frame-generation tile values stay
empty after a standby (the hook heartbeat looks days old) and every hotkey latency is wrong.

## Configuration Files
- User settings: `%appdata%/CapFrameX/Configuration/AppSettings.json`
- Overlay config: `%appdata%/CapFrameX/Configuration/OverlayEntryConfiguration_(0/1/2).json`
- Record index: `%appdata%/CapFrameX/Configuration/RecordInfoIndex.json` — the metadata of the
  record files read so far, keyed by path, size and write time (`RecordInfoIndex`), so a record
  folder is listed without reading its files again. Deleting it costs one full read of the folder.
- Staged update packages: `%appdata%/CapFrameX/Updates` (portable mode: `<appdir>/Updates`)
- Build version: `version/Version.txt`
- Release channel (`release` or `beta`): `version/Channel.txt`

`version/Version.props` validates both values and generates the executable's version and
release-channel assembly metadata. The update UI uses only the catalog configured through
`UpdateCatalogUri`; the former GitHub `Version.txt` web check has been removed.

Versions have four significant components (`major.minor.patch.build`). The update catalog v2
groups every package into the Release or Beta channel and preserves the fourth component during
comparison, rollback and display. The MSI project maps patch/build monotonically into MSI's
three-component ProductVersion while the app and bootstrapper retain the full version.

## NuGet Package Issues
Pinned versions in `source/Directory.Packages.props`; leave them out of package updates:
- WiX `6.0.2` (see `.claude/rules/build/installer.md`).
- MaterialDesignThemes and MaterialDesignColors `5.2.1`: 5.4.0 caused rendering errors in the UI
  and was rolled back on 2026-11-03. Keep both packages on the same version.

If package conflicts occur, run in Package Manager Console:
```
Update-Package -reinstall
```

## Topic index

Files under `.claude/rules/`:

**Build and tests**
- `build/solution-structure.md`: Projects by layer, webservice, charting, key dependencies
- `build/installer.md`: WiX toolset, MSI and bundle build, file harvest, downgrades
- `build/testing.md`: Unit and `Integration` tests, prerequisites, names a test must never create

**Scripts and tools**
- `tools/cpu-load.md`: `scripts/Measure-CpuLoad.ps1` and what it has to stay in step with
- `tools/frame-generation-trace.md`: `scripts/FrameGenTrace`, the WPR trace for GPU vendors
- `tools/capture-helper-windows7.md`: `tools/CapFrameX.CaptureHelper`, the .NET Framework app for Windows 7

**Overlay: renderers, hook, Vulkan layer**
- `overlay/osd-source-and-prebuilt.md`: Private OSD repo, prebuilt binaries, source or prebuilt mode
- `overlay/hook-free-window.md`: Visibility, tile values and root repaints, stall diagnostics and their logs
- `overlay/mpo.md`: MPO warning in the Overlay tab, `scripts/MpoCheck` for users
- `overlay/renderer-selection.md`: `OverlayRenderer`, RTSS feed, hiding and showing in every renderer
- `overlay/hook-injection-policy.md`: Injected copy, Direct3D 9, anti-cheat, blacklist, hook-free stand-in
- `overlay/hook-compatibility-probing.md`: Stage ladder, verdicts, learned profiles, live escalation
- `overlay/vulkan-layer.md`: Implicit layer, registration per bitness, portable version
- `overlay/online-metrics.md`: `<APP>` label, target runtime, present mode, late rows, online FPS metrics, Reflex Frame Warp
- `overlay/upscaler-and-frame-generation.md`: Version and factor entries, telemetry of hook and Vulkan layer
- `overlay/frametime-graphs.md`: In-game chart source, frame generation pairs in graphs and captures
- `overlay/classic-rows.md`: Row profiles as RTSS draws them: empty groups, lone graphs, small units, bold, outline
- `overlay/row-editor.md`: Row overlay page: rows, empty lines, catalog, drag and drop, undo, profile switch
- `overlay/placement-and-scaling.md`: OLED pixel orbit, resolution-relative sizing

**Tile designs and designer**
- `designer/layout-fonts-styles.md`: Full-width designs, overlay fonts, tile colors
- `designer/charts.md`: Counted frame rates, grid lines, line widths, stutter thresholds
- `designer/editing.md`: Bars, containers, selection, merge, snapping, group readings, inspector theme
- `designer/heatmap-and-run-history.md`: Moving averages, core groups, run history table
- `designer/import-mapping.md`: Export and import of designs between PCs, mapping of sensors
- `designer/mcp-authoring.md`: `cfx_*_tile_*` tools, tile document, edit operations, guide
- `designer/starters.md`: Capture Session, generic hardware, anime, DUOLINE, hybrid, logo tiles
- `designer/starter-aqualine.md`: Layout, art and text frames of AQUALINE
- `designer/starter-blackwell-thermals.md`: Boards, memory module names and sensors of the RTX 50 thermals designs
- `designer/starter-blueline.md`: Six Nova Lake designs, badges, colors, profile takeover

**Capture and records**
- `capture/process-list-and-target.md`: Listed processes, automatic target rules
- `capture/capture-start.md`: Frames from before the start, handover from the archive to the capture, wait for the last frames
- `capture/pmd-time-axis.md`: Powenetics and BENCHLAB samples on the QPC clock
- `capture/blocked-frames.md`: No frames because the trace session of a crashed Intel service blocks PresentMon
- `capture/rtss-interface.md`: RTSS frame times in captures, bounds of its shared memory
- `capture/frameview-import.md`: Sensor columns of FrameView logs
- `capture/record-list-folders.md`: Capture root, observed folder, folder tree
- `capture/record-list-grouping.md`: Groups by game, selection in collapsed groups, edits

**Application**
- `app/startup-and-exit.md`: Main window reveal, unsaved settings, session marker, autostart
- `app/update-service.md`: Catalog, unreachable server, signature and version checks, staged install, rollback
- `app/remote-api.md`: `/api/osd`, `/ws/osd`, server lifetime, who may call the server and MCP
- `app/hotkeys.md`: Keyboard hook, stalls, raw input witness
- `app/localization.md`: Catalogs, tile designer languages, RTSS code page, metric name lengths
- `app/charts.md`: Number format, colors, legend, L-shape labels, distribution and variances of the chart pages
- `app/ui-layout.md`: Text field and tab styles, smallest display 1920x1080 at 150 %
- `app/links-and-folders.md`: Links and folders open without the administrator rights of the app
- `app/screenshots.md`: Path length of screenshot files

**Hardware sensors**
- `hardware/pawnio-modules.md`: Signed driver and modules, how to update them, failed reads
- `hardware/mainboard-sensors.md`: Super I/O and embedded controller: read only when chosen, names, estimates, import of the tables
- `hardware/memory-modules.md`: SPD and temperatures through BlackSharp, SPD pages, vendor names
- `hardware/cpu-load-sensors.md`: Where "CPU Total" and the thread loads come from, false zeros in old records
- `hardware/amd-core-vid.md`: "Core #n VID" of Ryzen: SVI2 or SVI3 by model, sources, what nobody compared
- `hardware/intel-core-clocks.md`: When the core clocks are read, one wait for all cores, why every second reading was missed
- `hardware/intel-performance-limits.md`: MSR 0x64F as limit sensors
- `hardware/intel-memory-controller-voltages.md`: System Agent and VDDQ TX of 12th to 14th generation, why there is no VDD2
- `hardware/intel-gpu-temperature.md`: Temperature of integrated Intel graphics from the PMT telemetry
- `hardware/resizable-bar.md`: One status for the selected adapter from PCI, Direct3D and Vulkan
