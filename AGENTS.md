# Repository Guidelines

`CLAUDE.md` holds the build details and an index of the topics documented in `.claude/rules/`, one file per
topic. The `paths` at the top of a file name the sources it applies to. Tools other than Claude Code may not
load these files by themselves: read the one for your topic before you change its code.

## Project Structure & Module Organization

- `source/` holds the main C# and C++ projects; the WPF app lives in `source/CapFrameX` and native components live in folders like `source/CapFrameX.Hwinfo`, `source/CapFrameX.RTSSInterface`, `source/CapFrameX.IGCL`, and `source/CapFrameX.ADLX`.
- Tests are in `source/CapFrameX.Test` (MSTest), with fixture files under `source/CapFrameX.Test/TestRecordFiles`.
- Assets and documentation resources live in `images/` and project docs like `PORTABLE_MODE.md` and `README.md` live at the repo root.
- Build and version metadata are in `CapFrameX.sln`, `source/Directory.Packages.props` (central NuGet versions), and the files under `version/`.

## Build, Test, and Development Commands

- `nuget restore CapFrameX.sln` restores NuGet packages for the full solution.
- `msbuild CapFrameX.sln /p:Configuration=Release /p:Platform=x64` builds the full solution.
- `msbuild source\CapFrameX\CapFrameX.csproj /p:Configuration=Release /p:Platform=x64` builds the main app only.
- `msbuild source\CapFrameXInstaller\CapFrameXInstaller.wixproj /p:Configuration=Release /p:Platform=x64` builds the WiX installer. It uses WiX Toolset v6.0.2 as the `WixToolset.Sdk` MSBuild SDK restored from NuGet (add `/restore`), so nothing has to be installed. Its file list is harvested from the app output at build time by the `<Files>` element in `Product.wxs`; build the app first, and add exclusions there as `<Exclude>` entries.
- `vstest.console source\CapFrameX.Test\bin\x64\Release\net11.0-windows\CapFrameX.Test.dll /Platform:x64 /TestCaseFilter:TestCategory!=Integration` runs the unit tests after building the test project. Keep the filter: nothing else excludes the `Integration` tests, which start PresentMon and vkcube and send key presses to the foreground window (`.claude/rules/build/testing.md`). Mind the target-framework folder — a stale `bin\x64\Release\CapFrameX.Test.dll` from the .NET Framework era may still be lying around and would run silently.

See `.github/workflows/main.yml` for the CI build ordering and Visual Studio version settings.

## Coding Style & Naming Conventions

- C# uses spaces for indentation and favors Allman-style braces; `System.*` usings should appear before other namespaces.
- Follow existing naming: PascalCase for types and public members, camelCase for locals and parameters, and `I*` for interfaces.
- Add NuGet versions to `source/Directory.Packages.props` and reference packages without `Version=` in the project (central package management covers every project under `source/`, including the `net472` installer custom actions). Keep MaterialDesignThemes and MaterialDesignColors on 5.2.1 when updating packages: 5.4.0 caused rendering errors in the UI.

## Testing Guidelines

- Tests use MSTest in `source/CapFrameX.Test`; keep new tests near related feature folders (for example `Data` or `Statistics`).
- Name test files with the `*Test.cs` suffix and add new fixture CSVs to `TestRecordFiles` when needed.
- Prefer x64 test runs because several native components are x64-only.

## Commit & Pull Request Guidelines

- Write a short, imperative subject line (for example, "Fix capture session parsing"), optionally with the area in front ("Overlay: Shorter Present path of the in-game hook"), and add context in the body when needed.
- PRs should explain the change, include repro steps, and provide screenshots for UI/overlay changes. Link related issues if applicable.

## Configuration & Runtime Notes

- Portable mode settings are documented in `PORTABLE_MODE.md`; use `portable.json.sample` as a starting point for local overrides.
- Avoid committing local logs (`logs/`) or generated outputs.

## In-game overlay: Vulkan layer registration

The in-game OSD reaches Vulkan titles through an implicit loader layer
(`VK_LAYER_CAPFRAMEX_overlay`), staged as `vulkan\cfx_osd_vklayer.dll` (x64) and
`vulkan\x86\cfx_osd_vklayer.dll`, each next to an identical manifest — `library_path` inside is
relative, so only the folder decides which DLL is loaded.

The current installer defaults to `C:\Program Files\CapFrameX`. The installed layers are
`C:\Program Files\CapFrameX\vulkan\cfx_osd_vklayer.dll` (x64) and
`C:\Program Files\CapFrameX\vulkan\x86\cfx_osd_vklayer.dll` (x86), each beside
`cfx_osd_vklayer.json` (`cfx_osd_vklayer_v1.json` up to 1.9.2). `Program Files (x86)\CapFrameX` is
the legacy install location.
Before updating a runtime layer, inspect both HKLM registry views: development registrations
can point at build outputs instead. Updating those outputs does not update the installed DLLs.

Two rules are load-bearing and both fail silently when broken:

- **Register each bitness in its own registry view** — x64 in the 64-bit view, x86 in
  `WOW6432Node`. The loader identifies a layer by the NAME in its manifest, so a manifest
  reachable by processes that cannot load its DLL does not merely fail: it shadows the correct
  registration (`error 193`, then `wrong bit-type`) and disables the layer for that bitness.
  The installer does this with one component per bitness (`Bitness="always64"` / `Bitness="always32"`).
- **Never use HKCU.** It is user-controlled, so the loader ignores it entirely for targets
  started with elevated privileges, and it is not split by bitness, so it hits the shadowing
  problem above. Both look exactly like "this game does not use Vulkan": the layer never runs,
  and `HookOverlayManager` then correctly injects the DXGI hook into a Vulkan title, where it
  can never acquire the renderer lease and parks on `Initializing` until it turns `Unavailable`.

For development, `register_layer.cmd` / `unregister_layer.cmd` in the OSD repo handle both
bitnesses and purge stale HKCU entries; in production the WiX installer owns the registration, and in the
portable version `vulkan\Register-CapFrameXVulkanLayer.ps1` (`PORTABLE_MODE.md`).
