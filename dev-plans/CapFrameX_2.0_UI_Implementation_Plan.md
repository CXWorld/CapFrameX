# CapFrameX 2.0 UI - Implementation Plan

Last updated: 2026-12-23

> **Scope:** the concrete, startable work plan for the CapFrameX 2.0 frontend and the backend slices
> it needs. It refines `CEF_Angular_CapFrameX_Next_DevPlan.md` (architecture, still authoritative
> for the CEF decision, bridge rules, security and performance rules; its CefSharp preference is
> replaced by section 6.1) and is driven by one visual
> reference:
>
> **Central UI mockup:** `dev-plans/mockups/capframex_redesign_mockup.html`
>
> Every view in 2.0 follows the layout, density, typography and component vocabulary of that
> mockup. Where a legacy feature has no counterpart in the mockup, section 4 defines how it is
> fitted into the mockup's pattern instead of inventing a second pattern.
>
> **Successor (2026-12-07, reviewed and well received; not signed off point by point):**
> `dev-plans/mockups/capframex_2.0_ui_mockups.html` - Analysis, Capture, Overlay, Comparison,
> Sensors, Settings and the compact Capture mode, each in a dark and a light theme and for
> Windows 11, GNOME and KDE Plasma. It keeps the rail -> context list -> workspace pattern and is
> generated from `dev-plans/mockups/src/` by `dev-plans/mockups/generate.mjs`. Where it departs from
> sections 2.2-2.4 is listed in the development log entry of 2026-12-07; sections 2.2-2.4 are
> rewritten from it when the first view is built to it.
>
> **Look (decided 2026-12-07, D11): the frontend adapts to the desktop** instead of looking
> identical everywhere, which is what the platform requirement below still says. One code base, one
> layout and one set of views remain; what follows the desktop is the shell's header, the surfaces,
> the shapes of controls, the accent colour and the font (section 6.3). The mockup page shows the
> adapted look per platform and, for comparison, the uniform one.
>
> The overlay (in-game OSD) has its own plan: `CapFrameX_2.0_Overlay_DevPlan.md`.
>
> **Platform requirement (2026-09-20): the frontend runs on Windows and on Linux.** One Angular
> code base, one desktop shell code base, identical look on both. Platform differences live in the
> service's capability providers and in a narrow host bridge - never in feature code. Section 6
> holds the consequences; it replaces the "CefSharp first" preference of the architecture plan,
> because CefSharp is Windows-only.
>
> **Further decisions of 2026-09-20** - each has its own plan; where this document still says
> `CapFrameX.Service/...`, read the new location:
> - **Folders:** `CapFrameX.UI` (Angular app + CEF host under `host/`), `CapFrameX.Service.Windows`,
>   `CapFrameX.Service.Linux`, plus the platform-neutral `CapFrameX.Service.Shared` that both
>   services build on (D9). All backend packages of section 5 (B1-B4, Records, Analysis, Api, Data)
>   land in `CapFrameX.Service.Shared`. See `CapFrameX_2.0_Service_Architecture_DevPlan.md`.
> - **Two separately implemented services**, the Windows one always elevated:
>   `CapFrameX_2.0_Windows_Service_DevPlan.md`, `CapFrameX_2.0_Linux_Service_DevPlan.md`,
>   `CapFrameX_2.0_Linux_Telemetry_Validation_Plan.md`.
> - **`CapFrameX.OSD` is reused on Linux:** `CapFrameX_2.0_OSD_CrossPlatform_DevPlan.md`.
> - **Lightweight modes** (issue #396): section 4a.

## 0. Pre-flight - before the first feature commit

| # | Task | Why |
|---|------|-----|
| P1 | Merge `release/1.9.1` into `release/2.0.0` | 2.0.0 branched at `d7059daa` (2026-05-21) and is **364 commits behind** 1.9.1 (19 ahead). The .NET 10 migration, the hook-free OSD, the DXGI hook / Vulkan layer integration, the updater and the current `CLAUDE.md` exist only on 1.9.1. The 19 commits on 2.0.0 touch `CapFrameX.Service/`, `CapFrameX.UI/` and `dev-plans/` almost exclusively, so conflicts should be small. The overlay plan depends on this merge. |
| P2 | Fix the `CapFrameX.UI` build (see 2.1) | The workspace cannot currently run `ng build`/`ng test` cleanly: `src/assets`, `src/favicon.ico`, `tsconfig.spec.json` and all karma dependencies are missing. |
| P3 | Decide D2-D4 in section 9; D1 is decided (2026-12-24) | They change the shape of M1. Recommendations are given; none of them blocks M0. |

## 1. Where we are (verified 2026-09-20)

### Frontend - `CapFrameX.UI`
- Angular 18, standalone, zone.js, legacy `browser` (webpack) builder, plain CSS. 12 source files.
- One component (`app.component.ts`, inline template/styles) showing health, version, capabilities.
  Dark-only, hard-coded hex colours, no tokens, no icons, no sidebar.
- `app.routes.ts` is empty and there is no `<router-outlet>`.
- `ApiService`: `getHealth/getVersion/getCapabilities/getCaptureStatus/getRecords`, base URL
  hard-coded to `http://localhost:1337/api`. No interceptor, no error surface.
- `BridgeEventService`: `EventSource` on `/api/events`, no reconnect/backoff.
- `NamedPipeService`: stub, unused. `power-measurement.model.ts`: unused.
- `echarts`, `ngx-echarts`, `uplot` are declared but never imported.
- `src-tauri/`: default Tauri 2 scaffold from the December 2025 commit with two stub commands,
  missing icons/capabilities, and a `frontendDist` that does not match the builder output.
  Superseded by the CEF decision (D1, 6.1). It stays untouched until WP-H3.
- No tests, no lint.

### Backend - `CapFrameX.Service` (own `CapFrameX.Service.sln`, `net10.0`, not in the root solution)
- `Service.Api`: Kestrel on `localhost:1337`, Windows-service capable, CORS allowlist, **no
  authentication**. Endpoints: `/api/health`, `/api/app/version`, `/api/capabilities`,
  `/api/capture/status` (placeholder), `/api/records` (always empty), `/api/events` (SSE, heartbeat
  only). Two `TODO`s in `Program.cs`: nothing from Data, Infrastructure, Capture or Monitoring is
  registered in the host.
- `Service.Contracts`: 10 DTO records. No TypeScript generation - the Angular DTOs are hand-copied.
- `Service.Data`: EF Core 9 + SQLite (`%LOCALAPPDATA%\CapFrameX\capframex.db`), entities
  `Suite -> Session -> SessionRun`, one migration, repositories, seed data. Frame data is modelled
  as JSON text columns (`CaptureDataJson`, `SensorDataJson`, ...). **No importer for legacy capture
  files.** No mapping between entities and contract DTOs.
- `Service.Application`: empty. `Service.Infrastructure`: `InMemoryEventBus` (not thread-safe) and
  pipe servers, unregistered. The Core `IEventBus` and the Api `BridgeEventStream` are unconnected.
- **No statistics code exists in the service.**
- `Service.Capture`: real PresentMon 2.4.0 port (`PresentMonCaptureService`, Rx `FrameDataStream`),
  27 tests, not referenced by the Api.
- `Service.Monitoring`: full LibreHardwareMonitor port, not consumed by the Api.
- `Service.Input`: complete hotkey manager with 37 tests.
- Tests: xunit for Capture/Data/Input/Monitoring. None for Api/Contracts.

### Linux - `capframex-linux/` (separate code base, .NET 8)
- C daemon (game detection, process monitor, IPC server on a Unix socket under
  `~/.config/capframex/`), Vulkan capture layer `VK_LAYER_capframex_capture` (C, supports
  `VK_EXT_present_timing`), and an **Avalonia** GUI (`CapFrameX.App` / `.Core` / `.Shared`) with its
  own statistics, sysfs/hwmon hardware readers and a global hotkey service.
- Binary IPC protocol, 19+ message types (`CapFrameX.Shared/IPC/Messages.cs`, `daemon/common.h`).
- `OVERLAY_DEV_PLAN.md`: planned in-game overlay inside the Vulkan layer (ImGui, MangoHud-style).
- Consequence of the platform requirement: the Angular frontend **replaces the Avalonia GUI**, which
  is removed. The daemon is absorbed by `CapFrameX.Service.Linux`, and the capture layer is replaced
  by the Linux build of the `CapFrameX.OSD` Vulkan layer (Linux service plan, OSD plan).

### Reusable legacy code (no rewrite needed)
- `source/CapFrameX.Statistics.NetStandard` - `netstandard2.0`; `FrametimeStatisticProvider`
  (percentiles, x% low average/integral, adaptive STDEV, stuttering count/time percentage, low-FPS
  time percentage), `FrametimeAnalyzer`, `SessionExtensions` (time windows, L-shape quantiles,
  distribution points, PC latency points, animation error), filters. Depends only on
  `CapFrameX.Data.Session`, `CapFrameX.Extensions.NetStandard`, MathNet.
- `source/CapFrameX.Data.Session` - `netstandard2.0`; the capture-file object model
  (`Session`, `SessionRun`, `SessionCaptureData`, `SessionSensorData(2)`, `SessionInfo`),
  Newtonsoft-serialisable.
- Fixtures: `source/CapFrameX.Test/TestRecordFiles`.

`CapFrameX.Data` (RecordManager, directory observer) is .NET Framework 4.7.2 on this branch and
WPF-entangled; it is a reference for behaviour, not a dependency.

## 2. Mockup anatomy -> design system

### 2.1 What the mockup file is
An HTML fragment (styles + markup, no `<html>`), authored against a host design system: it uses
`--color-*` / `--border-radius-*` custom properties that are **not defined in the file**, and
Tabler icon classes (`ti ti-camera`, ...). Opened standalone it therefore renders unstyled. WP-F1
turns it into a self-contained reference page by adding the token layer below; that page is the
visual-regression baseline.

### 2.2 Layout skeleton
```
grid-template-columns: 52px | 188px | minmax(0, 1fr)      min-height 560px, base font 13px

+------+------------------+--------------------------------------------------+
| rail | context list     | workspace                                        |
| 52px | 188px            |                                                  |
|      |                  |  header: title 17px/500 + subtitle 12px  [Export]|
| CX   | [search 30px]    |  chips: hardware / feature pills (11px, 999px)   |
| (36) | RECENT (11px)    |  tabs: underline 2px, 12px                       |
| ...  | card (act)       |  chart: 150px                                    |
|      |   title 12px/500 |  stats: 4 tiles, gap 8                           |
|      |   meta  11px     |  bottom: 1.3fr | 1fr cards                       |
|      |   sparkline 20px |                                                  |
| [set]| card ...         |                                                  |
+------+------------------+--------------------------------------------------+
```
- **Rail**: logo tile 32px, nav buttons 36px with 18px icons, 2px gap, settings pinned to the
  bottom. Active = info background + info text. Order in the mockup: Capture, Analysis, Overlay,
  Comparison, Aggregation, Sensor, Report, Cloud | Settings. Cloud is gone since 2026-12-27.
- **Context list**: search field, section label (upper-case look, 11px, letter-spacing .06em),
  cards with 0.5px border, radius md, padding 9x10. Active card = info border + info background +
  a 20px frametime sparkline.
- **Workspace**: 18px padding, 14px vertical rhythm.
- Hairlines are `0.5px`; keep them (they render as 1 device pixel at 200 % and as a thin line at
  100 % in Chromium - verify in CEF at 100/125/150 %, fall back to `1px` with a lighter colour if
  they disappear).

Deliberate extensions of the mockup (documented so they are not mistaken for drift):
1. The context list is **resizable, 220-420px**, the skin's width (272px) until dragged, one width
   for every view, kept by the page (built 2026-12-08, `core/shell/list-{width,splitter}.ts`). The
   first mockup's 188-360px was for its narrower card; below 220 a record's name is narrower than
   its average and sparkline, above 420 the smallest full window keeps less than 800 for the
   workspace. A double click or Enter on the edge resets it.
2. A **status bar** (26px) below the grid: service connection, capture state, active process,
   elevation state, update indicator, and the app mode (4a). The mockup has no place for global
   state.
3. **Dark theme.** The mockup shows light; CapFrameX is used next to games. Both themes ship, the
   default follows the system.

### 2.3 Token layer
The mockup's variable names map 1:1 onto `--cx-*` tokens. Values below are the proposal for
WP-F1; they are derived from the mockup's hard-coded colours (`#185FA5`, `#D85A30`, `#FAECE7`,
`#993C1D`, `#1D9E75`).

| Mockup variable | Token | Light | Dark |
|---|---|---|---|
| `--color-background-primary` | `--cx-bg` | `#FFFFFF` | `#1A1A19` |
| `--color-background-secondary` | `--cx-bg-subtle` | `#F5F5F2` | `#242422` |
| `--color-background-info` | `--cx-bg-accent` | `#E6F1FB` | `#0F2C47` |
| `--color-text-primary` | `--cx-text` | `#1A1A19` | `#ECEBE6` |
| `--color-text-secondary` | `--cx-text-muted` | `#5F5E5A` | `#A8A79F` |
| `--color-text-tertiary` | `--cx-text-faint` | `#8E8D87` | `#77766F` |
| `--color-text-info` | `--cx-text-accent` | `#185FA5` | `#85B7EB` |
| `--color-border-tertiary` | `--cx-line` | `rgb(0 0 0 / .10)` | `rgb(255 255 255 / .10)` |
| `--color-border-secondary` | `--cx-line-strong` | `rgb(0 0 0 / .22)` | `rgb(255 255 255 / .22)` |
| `--color-border-info` | `--cx-line-accent` | `#85B7EB` | `#2F6FB0` |
| `--border-radius-md` / `-lg` | `--cx-radius` / `--cx-radius-lg` | `8px` / `12px` | same |
| (hard-coded) series | `--cx-series-1` | `#185FA5` | `#4C9BE8` |
| (hard-coded) spike | `--cx-alert`, `--cx-alert-bg`, `--cx-alert-text` | `#D85A30`, `#FAECE7`, `#993C1D` | `#F0997B`, `#4A1F12`, `#F5C4B3` |
| (hard-coded) good | `--cx-good` | `#1D9E75` | `#5DCAA5` |

**Font:** the mockup inherits the host font, which would become Segoe UI on Windows and whatever
the distribution ships on Linux - different metrics, different line breaks, screenshot tests that
can never pass on both. Bundle one UI face (Inter, OFL, variable, `woff2`, tabular figures enabled
for all numeric values) and use it on both platforms; `--cx-font: "Inter", system-ui, sans-serif`.

Additional tokens the mockup implies: type scale `11 / 12 / 13 / 17 / 19 / 20px`, weights 400/500
only, spacing `2 / 6 / 8 / 10 / 12 / 14 / 18px`, control height `30px`, rail button `36px`.
Comparison needs a categorical series palette (`--cx-series-1..8`); define it in WP-F1 and check it
for colour-vision deficiency in both themes. Tokens live in `src/styles/tokens.css`; charts read
them through a `ThemeService` so canvas renderers follow theme switches.

### 2.4 Component inventory (from the mockup)
| Component | Mockup class | Notes |
|---|---|---|
| `cx-shell` | `.cx-mock` | grid, rail, resizable list slot, workspace slot, status bar |
| `cx-rail`, `cx-rail-button` | `.cx-side` | router links, tooltip + `aria-label`, keyboard `Ctrl+1..9`; one tab stop, arrow keys inside; an entry whose capability is not available stays, disabled, with the service's reason (built 2026-12-08) |
| `cx-search-field` | `.cx-search` | debounced, `/` focuses |
| `cx-list-section` | `.cx-lbl` | Recent / by game / by date grouping |
| `cx-record-card` | `.cx-cap` | title, meta, optional sparkline, selected/multi-selected states |
| `cx-sparkline` | inline `<svg>` | SVG path from <= 64 precomputed points (see 5.2) |
| `cx-page-header` | `.cx-head` | title, subtitle, action slot |
| `cx-button` | `.cx-btn` | 30px, icon + label; variants default / primary / danger |
| `cx-chip` | `.cx-chip` | hardware + feature pills (ReBAR, HAGS, FG, ...) |
| `cx-tabs` | `.cx-tabs` | underline tabs, roving tabindex |
| `cx-tab-row` | `.tabs` with `.tools` | tabs with the tools of the open tab at their end, over the line under the tabs; the tools take a line of their own where the row is too narrow for both (2026-12-16) |
| `cx-stat-tile` | `.cx-stat` | label, value, unit; configurable metric |
| `cx-card` | `.cx-bcard` | titled secondary-background card |
| `cx-setting-row` | `.set` | a setting's name and hint beside its control (settings view, 2026-12-08) |
| `cx-ring` | inline `<svg>` | percentage ring (frame pacing) |
| `cx-chart` | inline `<svg>` | canvas chart host, see 2.5 |
| `cx-chart-annotation` | spike marker | point + dashed drop line + label pill |

**UI kit decision:** own components on the token layer + **Angular CDK only** (overlay, menu,
dialog, a11y, virtual scroll, drag-drop). Angular Material's visual language does not match the
mockup and theming it down to this look costs more than the ~15 components above. This narrows the
"Angular Material / CDK" line of the architecture plan to CDK.

**Icons:** Tabler Icons (MIT), as in the mockup. Ship an SVG sprite with only the used glyphs - no
webfont, no CDN (offline rule, CSP).

### 2.5 Charts
- **uPlot** for every time/line series: frame times, FPS, L-shape, sensor overlays, live graphs.
  Canvas, ~45 kB, handles 10^5-10^6 points, which is the CapFrameX range (10 min at 500 fps =
  300k points per series).
- **ECharts** (lazy chunk) only where its layout engine pays off: Comparison bar charts, Report
  exports, distribution histogram if uPlot bars prove insufficient.
- Charts are created outside Angular's change detection; data arrives as typed arrays.
- Gate (M1): open the largest real capture available plus an 8-run comparison; pan/zoom must stay
  >= 50 fps, first paint < 150 ms after data arrival. Record the numbers in the dev log. If uPlot
  fails the gate, evaluate a WebGL renderer before building more chart features.

  **Measured 2026-09-20, passed** (`CapFrameX.UI/e2e/chart-gate.spec.ts`, Playwright/Chromium
  against the running service and the real database):

  | | measured | budget |
  |---|---|---|
  | First paint after the series arrived | 69-75 ms | < 150 ms |
  | Frame rate during a drag-zoom | 59.9 fps median | >= 50 fps |
  | Worst single frame | 16.8 ms (59.5 fps) | - |

  Subject: a 107,442-point frame-time series, one run; 2.8-3.2 ms of that is building the uPlot
  instance, the rest is layout and the browser's own paint. The median sits on the 60 Hz refresh
  cap and the worst frame is one vsync interval, so the zoom of 107k points never cost a frame -
  the number is the display's limit, not uPlot's. **D5 (uPlot as the primary renderer) is
  confirmed**; no WebGL renderer needs evaluating.

  Two limits of this measurement, both of them real:
  - **The 8-run comparison half of the gate** was measured on 2026-12-08, against stubbed captures
    (`CapFrameX.UI/e2e/comparison-gate.spec.ts`: eight runs of 100,000 frames in one chart, headless
    Edge on an Intel Arc B390): first paint 58-74 ms after the last series arrived (budget 150),
    drag-zoom and pan with the overview 59.9 fps median, at most one frame over 20 ms. **Passed** -
    but only after the comparison chart (`visualization/multi-chart.ts`) drew a curve with more points
    than pixels as filled pixel columns: stroked as uPlot draws lines, two or more such curves missed
    every other frame of a pan while the median still read 59.5 fps, so the test counts the frames
    over 20 ms as well. Not re-run with real captures; the service was not available to this track.
  - **The largest capture in the database (126,896 frames) is not what was measured**, because the
    record list loads one page of 200 newest-first and has no sort control, so a user cannot open
    it either. The gate measures the largest capture the UI can actually reach (107,442) and prints
    both numbers. *Since 2026-12-08* every record is reachable and the list sorts: the gate orders
    it by frames and opens the largest capture in the database. Not re-run yet - it needs the
    service.

  Writing the gate found two genuine product bugs, neither visible from the application: a partial
  `cursor.drag` option replaced uPlot's defaults (losing `dist: 0`, which makes `rawDX >= drag.dist`
  false for every drag), and the hand-inlined uPlot stylesheet omitted `pointer-events: none` on the
  crosshair, so the crosshair became the event target and uPlot discarded the moves. Drag-to-zoom
  had never worked. The gate only caught them because it counts uPlot's draws and fails when the
  drag redraws nothing - without that check it reported a comfortable 59.9 fps for an idle page.

## 3. Frontend architecture

- **Upgrade first** (WP-F0): Angular to the current stable major, `application` builder (esbuild),
  **zoneless + signals**, SCSS off - plain CSS with custom properties is enough. Doing the upgrade
  while the app has 12 files costs an hour; later it costs a week.
- Structure:
```
src/app/
  core/            shell, routing, theme, hotkeys, error surface, host bridge (CEF actions)
  data-access/     generated DTOs + API clients, SSE/WS clients, signal stores per feature
  ui/              the cx-* component kit from 2.4 (no feature knowledge)
  visualization/   cx-chart (uPlot host), adapters, annotation layer, theme bridge
  library/         the record library: the context list of Analysis, Comparison, Aggregation and Report
  features/        capture/ analysis/ overlay/ comparison/ aggregation/ sensor/ report/ settings/
  dev/             the kit's showcase (`/dev/kit`), development builds only
src/styles/        tokens.css, skins/, base.css, controls.css (buttons, fields, menus, tables)
```
- Every feature is a lazy route; rail order = route order. `features/*` may import `ui`,
  `visualization`, `data-access`, `library`; never each other. (`library/` since 2026-12-08: the
  record list had lived in `features/analysis/`, where the settings feature already reached for
  its store.)
- State: signal stores per feature (`RecordLibraryStore`, `AnalysisStore`, ...). No global state
  library (architecture plan, section 6).
- Environment: `API_BASE_URL` and the session token are injected at start-up (`window.__CX__` set
  by the host, or `environment.ts` under `ng serve`) - remove the hard-coded URL.
- HTTP interceptor: adds the token header, maps problem-details errors onto one toast/error surface.
- `BridgeEventService`: exponential backoff reconnect, `Last-Event-ID` resume, connection state in
  the status bar.
- Delete `NamedPipeService`, `power-measurement.model.ts`; PMD data comes through the service.

## 4. Views - how every feature fits the mockup pattern

The pattern is always **rail -> context list -> workspace**. The middle column changes meaning per
view; the workspace always starts with `cx-page-header` + chips + tabs.

| Rail item | Context list | Workspace (tabs) | Legacy source | Milestone |
|---|---|---|---|---|
| **Analysis** | record library: search, Recent / Game / Date grouping, virtual scroll | **exactly the mockup**: Frame times, FPS, L-shape, Distribution; 4 stat tiles; Frame pacing + PC latency cards; Export | `DataView`, `DataViewModel` | **M1** |
| **Capture** | running processes (filtered, ignore list), selected target on top | capture settings (duration, delay, hotkey, run history/aggregation), live frametime graph, live stat tiles, logger | `CaptureView` | M2 |
| **Sensor** | hardware with sensor and logged counts and a log switch, All / Logged filter, external sources (PMD, HWiNFO) with the service's reason; the record library while Capture statistics is open | Live (tiles, temperature and power charts over 30 s / 2 min / 10 min, thread loads by core type, table per device with now, min, avg, max and the log switch; everything changes together once a second, whatever the polling interval, and the axes stay while the curves fit - 2026-12-30), Capture statistics of a record, Selection - built 2026-12-08; in the capture statistics what a power measurement device measured beside what the sensors said - built 2026-12-30 | `SensorView` | M2 |
| **Power (PMD)** | none | device, port, start and stop, the three powers with their chart, the lines of the power supply - built 2026-12-30 | `PmdView` | M5 |
| **Overlay** | "My overlays" and the shipped designs with a picture of each, search, import | state of the overlay in the game with show, hide and switch off, live preview, size and position with a small screen, copy / rename / delete / export - built 2026-12-19; no editing of a design yet - see overlay plan 6.1 | `OverlayView` | M3 |
| **Comparison** | record library with multi-select + "Saved sets" section | bars against a baseline, frame times / FPS with the range of every capture, L-shape, distribution, table; Save / Save As (persistent comparison sets, `/api/comparisons`) - built 2026-12-08; Export (the chart on screen as PNG with its legend, the table as CSV or on the clipboard) and the last open set opened again after a restart (`comparison.lastSetId` of the settings) - built 2026-12-16; Variances - built 2026-12-27; the choice between presents and display changes (`samples`), for captures that all have display times, the average frame rate stays with the presents as in 1.x - built 2026-12-30 | `ComparisonView` | M4 |
| **Aggregation** | record library, multi-select | run table with outlier flags, aggregate result, save as new record | `AggregationView` | M4 |
| **Report** | record library, multi-select | metric table, column picker, copy / CSV / clipboard export | `ReportView` | M4 |
| **Settings** (bottom) | categories | forms (General, Capture, Analysis, Hotkeys, Paths, Updates, Appearance). Built: Appearance, Analysis, Paths and storage, About (2026-12-08); Capture, Aggregation, Report, Sensors (2026-12-16); Updates (2026-12-25), and the status bar names a newer version. Aggregation and Report are not in the mockup's list: each view keeps a section of settings, and its page is named as the view is. The capture's two hotkeys are on the Capture page until Hotkeys has more than those. | `ColorbarView` options | grows from M1 |

Legacy views **not** on the mockup rail:
- **Cloud** (`CloudView`: account, upload and download of captures, the shared process list) -> **no view and no account in 2.0** (the owner, 2026-12-27: accounts and uploads are switched off with 2.0, their sign-in is outdated). Captures are
  shared as a file, from the list, the Export menus and a comparison (4c); the list of ignored programs has its switches in Settings, Capture. The mockups show the tab still.
- **Synchronization** (`SynchronizationView`: display times, input lag approximation) -> tabs inside
  Analysis ("Display times", "Input lag"), not a rail item.
- **PMD** (`PmdView`) -> a rail item of its own below Sensor, "PMD" (the owner, 2026-12-30: "Ja, eigener Eintrag"; it was a tab inside Sensor before, where he did not find it). It stays with the service's reason while
  the `pmd` capability is not available; both services have it since 2027-01-02. It says whether the service can speak to such a device; whether one is connected shows when it is started.
  Its analysis of a capture is in Sensor, under Capture statistics. The mockups show the tab still.
- **StateView** -> the status bar. **ControlView** (record tree, record info editing) -> the context
  list + a record detail drawer (comment, custom CPU/GPU/RAM strings, game name).

Analysis details the mockup implies but does not draw:
- **Range selection**: drag on the chart = zoom; a "Set as analysis range" action recomputes all
  tiles and cards for `[start, end]` (legacy cut/range slider). Range is part of the URL state.
- **Stat tiles are configurable** (context menu -> metric picker over `EMetric`). Mockup defaults:
  `Average`, `P95`, `OnePercentLowAverage` ("1% low"), `ZerodotOnePercentLowAverage` ("0.1% low").
  The P1/P0.1 *percentile* variants stay selectable - they are different numbers and users compare
  against both.
- **Frame pacing card**: `smooth % = 100 - stuttering time % - low-FPS time %` from
  `GetStutteringTimePercentage` / `GetLowFPSTimePercentage` (stuttering factor and low-FPS threshold
  from settings, legacy defaults). "n spikes" = stutter event count; the chart annotation marks the
  largest one.
- **PC latency card**: mean of `MsPCLatency`. Shown as "n/a" with a reason when the column is
  missing (old captures, unsupported swap chains). The mockup's caption "Click-to-photon,
  end-to-end" overstates what PresentMon measures - no peripheral latency is included. Ship it as
  "PresentMon PC latency (input to display)".
- **Chips**: CPU, GPU, RAM, then feature flags from `SessionInfo` (ReBAR, HAGS, Game Mode,
  presentation mode, resolution, API, driver) - overflow collapses into "+n".
- **Export**: menu - PNG of the current chart, CSV of the run, JSON record, copy stats.
- Multi-run records: run selector next to the tabs; aggregated view is the default.

## 4a. App modes - "lightweight" is UI configuration

Source: [issue #396](https://github.com/CXWorld/CapFrameX/issues/396). 2.0 ships lightweight modes;
they are **a reduced UI over the same application**, not a second build and not a second code path.
CPU and memory savings come from the service's on-demand policy (architecture plan, section 8):
what a mode does not show, nothing subscribes to, and what nothing subscribes to is neither
evaluated nor loaded.

| Mode | Rail | Window | Purpose |
|---|---|---|---|
| **Full** | all items | 1280x800 default, three-column layout of the mockup; laid out down to **1024x640**, the smallest size the host gives the window (below) | benchmarking and analysis |
| **Capture** | Capture, Settings | compact single-column window (420x640, `capture-compact.html`): target process, hotkey, duration/delay, state + countdown, live FPS/frametime sparkline, last runs with average / 1 % low, "open in Analysis" (switches to Full) | FrameView/FRAPS-style capturing |
| **Overlay** | Overlay, Sensor, Settings | compact window (~480x640): profile list, on/off, accent/scale quick controls, module toggles, preview | in-game overlay only |
| **No UI** | - | host not running; tray icon + hotkeys of the service | the lightest state: capture and overlay keep working |

Rules:
- A mode is a **persisted UI profile**: `{ railItems, windowLayout, startRoute }`. Switching is a
  menu entry in the rail footer and takes effect immediately - routes of hidden items are simply not
  navigable; nothing is uninstalled or disabled in the service. Built 2026-12-08
  (`core/shell/app-mode{,s}.ts`): the switch is also in the settings (Appearance) and in the main menu
  of a compact window's header, which has a button back to Full. A switch is saved in the service's
  settings (`window.mode`) and in the page for the first paint; a switch to a compact mode opens its
  start view, a switch to Full keeps the open one.
- Start parameter `--mode=full|capture|overlay` for the host (shortcuts, autostart), handed to the
  page as `window.__CX__.mode` (`?cx-mode=` in a browser tab); last used mode is the default. A start
  parameter is not saved as the last used mode, so a shortcut does not change what a plain start
  opens. Service autostart at logon never opens a window.
- The compact frame is the header, the view and a status bar with the service's state and the mode
  (none on GNOME), no rail and no context list; the root element carries `data-cx-layout="compact"`.
  The page asks the host for the window size through `cxHost.window.setLayout` (6.2).
- The compact layouts reuse the `ui/` kit and the feature components of the full views (the Capture
  mode window is the Capture view's control column without the context list); no mode-specific
  feature code. Each compact layout gets a static mockup in `dev-plans/mockups/` first.
- Lazy routes already keep unused feature bundles from loading. Additionally, every view takes its
  live-data subscriptions in `ngOnInit`/route activation and drops them on deactivation, so an open
  Overlay-mode window never causes record indexing or analysis work.
- **The smallest Full window is 1024x640** (2026-12-16): what a 1366x768 display leaves at 125 %
  scaling. The views are drawn for 1280x800; in a narrower workspace their cards go under each other
  and the workspace scrolls, and nothing lies over something else or is cut off without a way to
  reach it. A view asks how wide the *workspace* is, not the window - `cx-workspace` is a query
  container of that name - because the list beside it is as wide as the user dragged it. Tabs with
  tools at their end are a `cx-tab-row`, which measures whether both fit and puts the tools under
  the tabs where they do not. Each view's spec checks it at that size (`e2e/narrow.ts`). The host
  enforces the size as the window's minimum (6.2); a browser tab can be made smaller and is then on
  its own.
- Status bar shows the active mode; capability reasons still apply (6.3).
- Work packages: **F9** mode profiles + switcher + start parameter (M2, with the Capture view),
  **F10** compact Capture layout (M2), **F11** compact Overlay layout (M3). Acceptance includes the
  service-side budgets of the architecture plan 8.3 measured with each mode open.

## 4b. The first start

2.0 replaces 1.9 (the owner, 2026-12-25). Whoever starts it for the first time is asked two things, once, in whichever window that is:
how CapFrameX should open, and whether the captures of 1.x come into the database. A dialog over the view (`features/welcome`), a chunk
of its own.

- **Who is asked.** The service knows (`settings.welcome.answered`), not the page. New is who has no `ServiceSettings.json`. A file from before
  the page counts as answered, also one that cannot be read: whoever has one has used 2.0. Every file written since says it, so that a
  setting changed before the answer does not make an old user of a new one. "Start" and "Skip" (and Escape) are an answer; closing the
  window is none, and the next start asks again. An answer in one window closes the page in the others.
- **The mode.** The three of `APP_MODES`, Full chosen beforehand, saved as `window.mode`; the window follows what the service then says.
  A window that was started with `--mode` keeps its mode, and the page says that the choice counts from the next start.
- **The captures.** Each folder with how many captures and how much they take, "yes" chosen beforehand, the "no" always in sight beside it.
  A capture that lies there twice counts once, as in the list; which files are copies the service knows when it has read the folder, and the page
  asks again then.
  "Yes" shows how far it is; the import can be left to itself or stopped, and says in the end how many came, how many were there already,
  and which failed and why. "Not now" copies nothing. Later it is in Settings, Paths and storage. Where nothing is found, which is
  the rule on Linux, there is one question. Where the drive has no room, there is no "yes".
- **No folder is named by the page**: it asks for everything the service suggests (5.4).
- **Only captures.** Overlay profiles and settings of 1.x are not taken over (the owner, 2026-12-18).
- **For the setup:** no parameter for the first start. But `%APPDATA%\CapFrameX\Configuration\AppSettings.json` of 1.x has to be there still when the
  question is asked: it names the folders 1.x was told to use. Without it only 1.x's usual folder is found, which is the one 2.0 watches.

- **What 1.x leaves in the user's folders** is tidied up by the service and not by the setup, with the user's rights: the packages of its updates (`%APPDATA%\CapFrameX\Updates`) and the index of its records (`Configuration\RecordInfoIndex.json`),
  by their names. Without a question, since both are of no use to anybody without a 1.x and come back with one. Only where a setup has installed 2.0 (`installation.json`), and only once Windows Installer knows of no package of ours with a version before 2.0.
  1.x's settings, overlay designs and sensor settings stay, for the way back to 1.9. *For later:* the packages of 2.0's own updates must not go into that folder, and the package's version has to go on beginning with the version's first number.

Whoever was not asked - a user of 2.0 from before the page, or one whose import ended with the service - gets the offer in the
record list, as before.

## 4c. Captures for somebody else

1.x uploads captures to a server of CapFrameX and hands out a number for them. The owner, 2026-12-27, asked whether captures can be exchanged without a web server, and decided for a file ("Ja, als Datei"). The same day: the accounts and the upload are switched off with 2.0, and there is no tab for them.

- **Where it is.** "Share…" in the menu of the list (with several chosen, all of them), in the Export menu of an open capture and in that of a comparison. It opens a dialog for the title and the note; a comparison has its name and goes without. The folder button above the list opens a file.

- **The file** ends with `.capframex` and is a ZIP archive: a file of 1.x for each capture, and `about.capframexinfo`, a JSON text with a title, a note, the version that made it, and a comparison. It has a number for its form (1); a file with a higher one asks for an update of CapFrameX. Real captures are 4 to 645 KB packed.
  Whoever has 1.9 unpacks it.
- **A comparison** names its captures by their files, since ids are those of one library. It arrives as a saved one, under a name that is free, about those of its captures that are there.
- **Opening** never imports by itself: a dialog shows what is in the file, which captures are there already and which are damaged. What is new is chosen. Also files of 1.x and archives of an export open, by the button, by dragging one into the window, or by "Open with".
- **The service takes no path** (route review): it gets the content and gives the content out. It reads what a stranger has made, as an administrator, so nothing is unpacked into a folder, sizes are counted and not believed, and names lead nowhere.
- **A double click**: the setup registers the ending. The desktop program gets the path, reads the file with the user's rights, and gives the page its content once, at `/host/opened`; the page hears the name and no path. A second start hands its file to the window that is there.
- **What is gone with the server**: the numbers 1.x has handed out cannot be opened with 2.0, and there is no list of one's uploads.
- *Not built:* a folder both sides can see (OneDrive, a NAS) that CapFrameX watches for such files.

## 5. Backend work the UI needs

**Where this code lives:** everything in this section is platform-neutral and goes into
`CapFrameX.Service.Shared/src/` - `Service.Contracts`, `Service.Core`, `Service.Application`,
`Service.Records`, `Service.Analysis`, `Service.Data`, and `Service.Api` as a class library that both
hosts map. Tests go to `CapFrameX.Service.Shared/tests/`. "`Program.cs`" below means the two
composition roots, `CapFrameX.Service.Windows` and `CapFrameX.Service.Linux`; what is wired there is
identical apart from the platform modules. Nothing in this section may use an OS-specific API.

### 5.1 Host wiring (WP-B1)
- Register Data (DbContext, repositories, `DatabaseInitializer` without seed in Release),
  Infrastructure and the new Application services in `Program.cs`; delete template `Worker.cs`.
- One event path: Application publishes domain events -> an adapter forwards them to
  `BridgeEventStream`. Replace `InMemoryEventBus` with a thread-safe implementation or drop the
  Core bus in favour of `BridgeEventStream` + channels. Do not keep two unconnected buses.
- **Authentication:** random 256-bit token generated per service start. The service writes it to a file only
  the user can read (Windows: `%LOCALAPPDATA%\CapFrameX\run\service.token`, with an ACL; Linux:
  `$XDG_RUNTIME_DIR/capframex/service.token`, mode `0600`), with its port beside it, and the desktop host
  hands both to the page as `__CX__`. **On Windows the token always comes from the service** (2026-12-23): the
  host runs a scheduled task, has no child process it could give one to, and the task's starter takes none
  (Windows plan 2.2, 2.4). On Linux the host may pass one in the environment of the service it starts
  (Linux plan, section 5). Never on a command line. Every request
  needs `X-CapFrameX-Token`; requests without it or with a foreign `Origin` get 401/403. A custom
  header also forces a CORS preflight, which closes the CSRF hole where any web page can `POST` to
  `localhost:1337` (start capture, delete record). SSE/WebSocket take the token as a query
  parameter (they cannot set headers).
- Problem-details (`application/problem+json`) for every error.
- Add `CapFrameX.Service.Api.Tests` (in `CapFrameX.Service.Shared/tests/`, part of the conformance
  suite that runs against both hosts) with `WebApplicationFactory`: every endpoint, the token rule,
  the SSE framing.

### 5.2 Record library (WP-B2)
**D3 was reversed on 2026-09-20: an imported record carries its capture.** The original decision
had the legacy files stay the source of truth with SQLite as an index over them. Imported records
now hold their frames in `SessionRuns` (then `CaptureDataJson`, now `CaptureData`), so a record opens whether or not the file it came from
still exists, has been moved, or sits on a drive nobody plugged in. The cost is storage - the
running user's 306 captures are 483 MB of JSON - and it was taken knowingly.

**A capture of 2.0 is in the database only (decided 2026-12-25 by the owner: "Nur Datenbank").** It makes no file. What was put to him: "Es entstehen keine Dateien mehr. Wer eine braucht, exportiert sie." It holds for Windows and Linux, and for the aggregate of
saved captures too. What follows from it:

- **What is stored is what the file would have had** (`CaptureRecorder`): id, runs, sensors, machine and hash, as the text 1.x would write, letter by letter. So it is the same as an imported capture to everything that reads one. How a held capture lies in the
  database only `StoredRecordFactory` and `RecordFileParts` know.
- **Its measurements are packed (the owner, 2026-12-25: "Ja, packen").** What `SessionRuns` holds of a run - frames, sensors, RTSS and PMD - is Zstandard, which .NET 11 has built in, with a checksum (`PackedText`). His condition before that: "Die Metadaten müssen schnell geladen werden
  können." So nothing of `Sessions` is packed, the sparkline and `InfoJson` included, and a test sees to it that the list, its search and its filters ask nothing of `SessionRuns`. The exported file is the same, letter by letter. A database from before has the text itself in some rows; it is read as it
  is and stays so, since 2.0 is not out and only developers and testers have one. A part that cannot be unpacked is a damaged capture: the list goes on showing it, and opening or exporting it says which part it is.
- **It is in the list at once.** Before, the list waited for the folder to be quiet for two seconds, and read the file.
- **No capture is lost to the database.** Where it does not take one - the drive is full, another program holds it for more than two seconds, it is damaged - the capture is written as a file into the capture folder, and the message of the capture view says so and why. The next scan
  that can finds it there, and the import offers to take it in.
- **Files come out by an export** (5.4): one capture, several, or all of them as an archive. The file is the one 1.x would have written, with the user's corrections, under 1.x's name for it.
- **Whoever goes back to 1.9 has to export his captures of 2.0 first**: 1.9 reads files and knows nothing of the database. The settings say it where the export is.
- **The database is the only copy.** It is never replaced or deleted by the service. One that is damaged, or that cannot be opened, ends the start, and so does one of a later version; the desktop program says which it is (Windows service plan 2.3).
- **An update that changes its form copies it before (the owner, 2026-12-25: "Ja, sichern").** What was put to him: "2.0 legt vor so einer Änderung eine Kopie der Datenbank an. Das kostet kurz Zeit und vorübergehend so viel Platz, wie die Datenbank groß ist". In the shared code
  (`DatabaseMigrationService`, `DatabaseCopies`), so for Linux too.
  - *When.* Something is in the database and migrations are pending. Not at a first start, not without a change.
  - *What.* `capframex-copy-<version that worked with it>-<date>.db` beside the database, page by page through SQLite, so what is still in the WAL is in it. It has the name with `.tmp` behind it until it has the same tables and as many rows as the original. What broke off is cleared away at the next start.
  - *Without a copy no change.* Then the service ends with 8 and says how much room it takes (its size and 32 MB).
  - *Whose a file is* says a number in its head (SQLite's `application_id`), not only its name: only a file that has it is ever replaced or deleted. The version is in the head too (`user_version`), of every database, so it needs no table.
  - *If a step fails*, those before it are through and stay: each is a transaction of its own. The service ends with 9, puts nothing back, and tries the rest at every start. The copy from before the first step stays the one, and the log says what to do with it. Where not even one step is through, the next start
    makes a new one, since the version from before can have worked with the database meanwhile.
  - *It goes* at a start 14 days or more after the change is through, a minute after that start, and only if SQLite finds the database whole (`quick_check`). There is one at most: that of the next change takes its place once it is whole.

The folder scan stays for the capture directory, so both shapes exist side by side:
a record either carries its capture (captured by 2.0, or imported) or points at one
(a file found by the scan). Both produce the same model, which is why the statistics, the detail view and
the chart need to know nothing about where a record came from.

**A record can change from the second kind to the first (2026-12-25).** 1.x's usual folder is the one 2.0 watches, so on the first start
the scan has made records of the old captures, or is about to. An import has such a record *take its capture in*:

- It stays the same record, with its id: comparisons go on naming it. Its row keeps what the capture says about itself as text (`InfoJson`), its runs
  the rest. What comes back is the same as from the file in everything the model knows: sensors and power readings too, which an imported
  record lacked before.
- **The folder has no say in it any more.** Its file stays where it is and is never written. The scan knows it (`CaptureFiles`: path, size, time, and the record that
  has the capture) and reads it again only when it has changed. Changed in its description: nothing happens, the record has the user's own corrections. Moved: the
  record goes by the new name. Deleted: the record stays. Turned into another capture: that is a record of its own.
- Copies and files that are no capture are in that table too. Before, every scan read them again.
- **The user can do with it what he could before.** Corrections go into the row (before: refused). Deleting moves the file to the trash if it is still the one in the capture
  folder; else the capture is written as a file for the trash, so that it can always be had back. A file outside the capture folder is left alone.
- Scan, import, corrections and deletions take turns, one record at a time (`RecordGate`): a capture that is deleted while it is imported does not come back.

- Reference `CapFrameX.Data.Session` from a new `CapFrameX.Service.Records` project
  (`CapFrameX.Service.Shared/src/`). Reader for
  legacy JSON; CSV (PresentMon/OCAT) import as a second step, ported from `RecordManager`.
- Migration `AddRecordSource`: `Session` gains `SourceFilePath`, `SourceFileSize`,
  `SourceModifiedUtc`, `ContentHash`, `IndexVersion`; `SessionRun.CaptureDataJson` and friends
  become nullable and stay empty for file-backed records. Per `Session` also store
  `SparklineJson` - <= 64 min/max-decimated frametime points for `cx-sparkline` - and the duration.
- `RecordIndexer` (hosted service): initial scan of the capture directory (the service's own
  setting, default `Documents\CapFrameX\Captures`, portable mode respected), then
  `FileSystemWatcher` with debounce; publishes `records.changed`. Index metrics with the statistics
  adapter from 5.3 so list metrics and analysis metrics cannot disagree.
- `DatabaseInitializer.SeedSampleDataAsync` becomes Development-only.
- All paths go through one `IAppPaths` service: Windows keeps today's locations
  (`%appdata%\CapFrameX\Configuration`, `%LOCALAPPDATA%\CapFrameX\capframex.db`,
  `Documents\CapFrameX\Captures`); Linux follows XDG (`$XDG_CONFIG_HOME/capframex`,
  `$XDG_DATA_HOME/capframex`, captures where the Avalonia app writes them today - verify and keep).
  No path concatenation with `\`, no case-insensitive path comparison outside `IAppPaths`.
- `DELETE /api/records/{id}` uses the platform trash (Windows recycle bin; freedesktop trash spec on
  Linux), never a hard delete. **Done**: `IFileTrash` in `Service.Core`, `WindowsFileTrash` over
  `SHFileOperation` and `XdgFileTrash` over the freedesktop layout.
- `FileSystemWatcher` on Linux is inotify-backed: watch directories, not files, handle
  `IN_Q_OVERFLOW` by falling back to a rescan, and document the `max_user_watches` limit.
- Records written by the Linux Avalonia app must load: add fixtures from `capframex-linux` to the
  reader tests and confirm the format equals the Windows JSON format (or add a second reader).
- Replace `EntityFrameworkCore.InMemory` in `Service.Data.Tests` with SQLite in-memory - the
  in-memory provider ignores relational constraints and the indexes this schema relies on.

**As implemented (2026-09-20)** - two deliberate departures from the list above:

- **No `ContentHash`.** Change detection is size plus last write time. Hashing every file means
  reading every byte of a folder that runs to hundreds of megabytes, on every scan, to answer a
  question the file system already answers; the version column covers the only case a hash would
  add, which is the projection changing rather than the file.
- **The index stored no metrics at first.** `AverageFps`, `P1Fps` and `P99Fps` stayed null until
  B3, whose adapter over `CapFrameX.Statistics.NetStandard` owns their definitions and the parity
  tests that pin them. B3 fills them through that adapter; computing them separately here is
  exactly how the list and the analysis would come to disagree.

Still open from this section: CSV import, the Linux fixtures, and the `Service.Data.Tests` provider
swap.

### 5.3 Analysis (WP-B3)
- New `CapFrameX.Service.Analysis` (`CapFrameX.Service.Shared/src/`) referencing
  `CapFrameX.Statistics.NetStandard`. No statistics
  are reimplemented; a thin adapter maps `Session` + options onto DTOs.
- **Parity tests**: for each fixture record, the adapter's numbers equal the legacy
  `FrametimeStatisticProvider` results bit-for-bit (same code path, so this guards the option
  mapping - outlier removal, range, stuttering factor - rather than the math).
- LRU cache of parsed sessions (size-bounded) so tab switches and range changes do not re-read files.

**As implemented (2026-09-20)** - `CapFrameX.Service.Analysis`, with three decisions worth keeping:

- **Three GPU metrics need the GPU-active column**, not the frame times: inside the provider they
  share a branch with `Average`, `P1` and the 1% low average, so feeding them frame times returns
  the plain metric under a GPU label.
- **Only `None` and `DeciPercentile` are offered** as outlier methods. The provider declares three
  more and implements none of them, and a setting that does nothing is worse than one that is not
  there.
- **Latency is read from the capture data** rather than through `GetPcLatencyPointTimeWindow`,
  whose sensor-data guard hides the latency of every capture recorded without hardware monitoring.

The cache is bounded by **frame count**, not entry count, and keyed by the file's size and
modification time so a rewritten capture cannot be served from an old parse.

The record list metrics from 5.2 are filled by `RecordIndex` **through this adapter**
(`AddRecordMetrics`, index version 2), which is what keeps the list and the open record from
disagreeing.

### 5.4 API surface for M1
```
GET    /api/records?search=&game=&from=&to=&sort=&skip=&take=   -> RecordsPage { items[], total }
GET    /api/records/{id}                                        -> RecordDetailDto (SessionInfo, runs[], chips)
PATCH  /api/records/{id}                                        -> comment, custom hardware strings, game name
DELETE /api/records/{id}                                        -> moves the file to the recycle bin
GET    /api/records/{id}/series?run=&kinds=frametimes,fps,...   -> SeriesResponse (columnar)
GET    /api/records/{id}/analysis?run=&start=&end=&outliers=&metrics=
                                                                -> AnalysisDto
GET    /api/settings            PATCH /api/settings             -> AppSettingsDto (analysis subset first)
```
- `RecordSummaryDto` gains `durationSeconds`, `sparkline: number[]`, `hasPcLatency`.
- `AnalysisDto`: `metrics: { key, label, value, unit }[]`, `framePacing { smoothPct, stutterPct,
  lowFpsPct, spikeCount, worstSpike { time, ms } }`, `pcLatency { averageMs, p99Ms } | null`,
  `lShape: Point[]`, `distribution: Point[]`, `thresholds`.
- `SeriesResponse` is **columnar**: `{ time: number[], frametimes: number[], ... }`. If the M1 chart
  gate shows JSON parsing on the hot path, add `Accept: application/octet-stream` returning
  little-endian `Float32` columns behind the same client method - do not build it speculatively.
- New SSE events: `records.changed { added[], removed[], updated[] }`, `settings.changed`.

**As implemented (2026-09-20)** - `GET /api/records`, `GET /api/records/{id}`, `PATCH`, `DELETE`,
`/series` and `/analysis` are in place. Four decisions behind them:

- **The detail reads the capture file**, because the runs and the full machine description are only
  in it. It carries the summary as well, so a deep link needs no list request first. A record whose
  file has gone answers 409, not an empty view.
- **A patch is a patch**: a field left out is left alone, an empty string clears it, and a patch
  that changes nothing does not rewrite the file - which would wake the watcher and re-index a
  record for no reason.
- **An edit is written into the capture file**, and the index re-reads that one record immediately
  rather than waiting for the watcher, so the next request answers with the edit. (Of a record that carries its capture, into its row: 5.2.)
- **`records.changed` carries counts**, not the identities the sketch above shows. The frontend
  reloads the list on it either way, and counts are what the indexer already knows.

The list takes `search`, `game`, `from`, `to`, `sort`, `skip` and `take`; `GET /api/records/games`
returns the games the index holds, which is what the filter chips are built from. `sort` is one
parameter with a leading `-` for descending, defaulting to `-created`.

`GET`/`PATCH /api/settings` carry the analysis options, the capture folder and the theme. A patch
is checked as a whole before any of it is kept, and a change takes effect at once - the analysis
reads the options per request and the indexer follows the folder - rather than on the next start.
`settings.changed` carries the settings as they now are, so a second window does not have to ask.

**The capture directory is the service's own setting, not one imported from CapFrameX 1.x**
(decided 2026-09-20). The earlier sketch had the indexer read 1.x's `ObservedDirectory` out of
`AppSettings.json`; the index now holds what the service knows about records, and a second place to
configure the same thing is one that can disagree with it. A user who keeps captures somewhere else
says so once, in the settings.

**Records from anywhere else arrive by import**, not by watching a second folder:

```
GET    /api/records/import/sources               -> ImportSourcesResponse { sources[], offered, freeBytes }
GET    /api/records/import/run                   -> ImportRunDto { state, total, done, imported, alreadyKnown, failed, failures[], ... }
POST   /api/records/import/run  { path? }        -> starts it in the background; without a path: everything `sources` names
POST   /api/records/import/run/cancel            -> stops it after the file it is at
DELETE /api/records/import/run                   -> forgets what came of it
POST   /api/records/import  { path, recursive }  -> ImportResultDto { imported, alreadyKnown, failed, total, errors[] }
```

`sources` reads CapFrameX 1.x's `AppSettings.json`, to suggest where to look - the whole of
the legacy relationship, and only a suggestion - and names the watched folder as well. It counts the captures that are not in the database
yet, a capture that is there under two names once. In a folder the service does not watch it cannot know before the import, and counts files. `settings.import.offered` remembers that the
import was offered, so somebody who declined is not asked again at every start.

The import in the background (2026-12-25) is the service's and not the window's: `import.changed` says how far it is. It stores one file at a time, waits while a
capture runs, and does not begin where the drive has no room. One that ends with the service is offered again, not taken up by itself.

**Records get out by an export (2026-12-25)**, as files of 1.x, which 1.9 opens and an import reads:

```
GET    /api/records/{id}/file                    -> the capture as its file, with its name
POST   /api/records/export      { ids? }         -> a ZIP archive of those records, or of all of them
```

The page never names a folder: a browser saves a download, and the desktop program asks with its own dialog. An archive rather than a folder, because writing into a folder would have been a second route that takes a path (route review). It is made while it is sent, one capture
in memory at a time, so nobody knows its size before the end; the page shows how much has come. It ends with a comment that says how many captures are in it, and without that it is not saved: the service broke off. What cannot be read is named in a list in the archive, and counted
by the page. In the page: the menu of a card (one, or those that are chosen), the line below the list, the Export menu of the analysis, and Settings, Paths and storage. "Open folder" below the list is gone, since the captures are not there any more; the settings have it beside the folder.

Section 5.4 is complete.

### 5.5 Contract generation (WP-B4)
- Emit the OpenAPI document at build time from `CapFrameX.Service.Shared/src/CapFrameX.Service.Api`
  - one document for both platforms (B4 adds `Microsoft.AspNetCore.OpenApi`; the unused reference was
    removed on 2026-12-07)
  and generate `CapFrameX.UI/src/app/data-access/generated/` with `openapi-typescript`
  (`npm run gen:api`). CI fails when the generated output differs from what is committed.
- SSE/WebSocket payload types are part of the same document (listed as schemas) so events are
  typed too. Delete the hand-written `bridge.models.ts` afterwards.

### 5.6 Later milestones (outline)
- **M2 capture/sensors**: reference `Service.Capture` and `Service.Monitoring` from the host through
  capability providers (unavailable -> capability state + reason, never a start-up failure);
  `CaptureOrchestrator` state machine (idle -> armed -> delay -> capturing -> processing), hotkeys
  via `Service.Input`, record writing in the **legacy JSON format** so 1.9.x and 2.0 stay
  interchangeable. Live data over a **WebSocket** `/api/stream`: binary batches, 10-20 Hz, frame
  metrics + sensor snapshot; SSE stays for low-frequency events. The port of `OnlineMetricService`
  supplies live averages/lows/stuttering.
- **M4 comparison sets**: `ComparisonSet` / `ComparisonSetItem` exactly as specified in the
  architecture plan, section 6.

## 6. Desktop shell and platform support (Windows + Linux)

The UI is developed and tested in a normal browser against the service (`ng serve` + service in
Development) on both operating systems. Nothing in M0-M1 depends on the shell, so the shell runs as
a parallel track.

### 6.1 Shell choice
CefSharp, the architecture plan's first preference, is Windows-only and therefore out. Candidates:

| Option | Windows | Linux | Assessment |
|---|---|---|---|
| **Native CEF host (C++, CEF Views, CMake)** | CEF | CEF (X11; Wayland through Ozone) | **Chosen by the owner on 2026-12-24 (D1).** One engine and one version on both platforms, so the mockup's hairlines, 11px type and the canvas charts render identically and one set of screenshot tests is valid for both. CEF Views supplies cross-platform windowing, so the host is a `cefsimple`-sized program plus the bridge of 6.2. It matches the NVIDIA-App pattern the architecture plan is modelled on, and C++/CMake is already in-house (OSD core, Linux daemon, Vulkan layers). |
| CefGlue (.NET binding) | CEF | CEF | Same engine benefits with a C# host, but a community binding that trails CEF releases, and its maintained variant is tied to Avalonia/WPF hosting. Fallback if a C++ host is not wanted. |
| Tauri 2 (scaffold exists in `src-tauri/`) | WebView2 (Chromium) | **WebKitGTK** | Two different engines: every layout, font and canvas-performance question is answered twice, and WebKitGTK has a history of rendering problems on NVIDIA + Wayland - exactly the hardware of this audience. Small installers are the only real advantage. Second fallback, only if CEF packaging on Linux fails WP-H1. |
| Electron | Chromium | Chromium | Rejected in the architecture plan (bundled Node.js, attack surface); the requirement does not change that reasoning. |

### 6.2 Host work packages
- **WP-H1 (CEF spike, ~1 week, both platforms):** `CapFrameX.UI/host/` (C++/CMake, CEF binary
  distribution pinned by version + hash), custom scheme `app://capframex/` serving the Angular
  production bundle from disk, remote navigation blocked, external links to the system browser,
  `__CX__` (base URL + token) injected before page scripts. How it is built is in 6.2a; what it has
  to answer, and how that is measured, in 6.2b. Windows has answered (6.2c) and D1 is decided; Linux has still to. On Windows the host runs the
  service's scheduled task and reads port and token from the runtime folder; it starts no child process
  and ends no service when its window closes. Linux: one Mesa/AMD machine, one NVIDIA machine, X11 and
  Wayland sessions. The numbers answer section 15 of the architecture plan as well.
- **WP-H2 (host bridge):** one interface, two implementations, exposed to the page as
  `window.cxHost` (`app/bridge`; messages of the host's own instead of CEF's router, since a dozen fixed calls need none). Without a host, in a browser tab,
  the page offers none of it (`core/host/`); the browser tests play one. **Windows: built 2026-12-24**, tried by Q17; Linux is open.

  | Bridge call | Windows | Linux |
  |---|---|---|
  | window minimise / maximise / close, title-bar drag region | CEF Views | CEF Views; under Wayland not before CEF's issue 4273 is closed (6.2a) |
  | window layout of an app mode (`cxHost.window.setLayout({ mode, layout, width, height })`, 4a): resize, or restore the place the user left that mode's window at on this display (`remember`, the setting `window.rememberPlacement`); the Full window never smaller than 1024x640, which is what the views are laid out down to (4a) | CEF Views | CEF Views |
  | save file | the page's download, which the host answers with `IFileSaveDialog`; `files.saved` tells the page what came of it - the name it has now, cancelled, or failed - so no view says "Saved" by itself. Only `.csv`, `.json` and `.png`. **Not CEF's**: it never came (seen with 160), so nothing could have been saved | the same (GTK / portal) |
  | choose a folder, for the captures or to import from (`files.chooseFolder`) | `IFileOpenDialog`; the page gets what the user chose. Not CEF's own dialog: its button says "Upload", and no answer came after a choice | the same (GTK / portal) |
  | show a folder of CapFrameX by its **name** - captures, configuration, data, logs (`files.openFolder`) | the host asks the service for its path -> the Explorer | the same -> `xdg-open` |
  | reveal a record in the file manager, by the record's **id** (`files.revealRecord`) | the host asks the service for its path -> `SHOpenFolderAndSelectItems` | the same -> `org.freedesktop.FileManager1.ShowItems` over D-Bus, fallback `xdg-open` on the folder |
  | open external URL, `https` only | `ShellExecute` | `xdg-open` |
  | single instance + activate | CEF's own, by its cache folder (`OnAlreadyRunningAppRelaunch`) | the same |
  | the service: its state, its failure and the repair of it (`service.retry`, `service.repair`; the page never says which repair) | 6.2a, "The service" | as the Linux plan has it |

  Tray icon and start at logon are the **service's** on both platforms (Windows plan 2.3, Linux plan 5) and no calls of
  the bridge.

  Anything else - records, settings, capture, sensors - goes through the service API, not the bridge.
- **WP-H3:** remove `src-tauri/`, `@tauri-apps/*`, the `tauri` script and the `tauri://` CORS origin
  once WP-H1 is accepted on both platforms. Until then leave them untouched; they do not affect the
  web build and remain the documented fallback.

### 6.2a The host, designed (2026-12-23)

Read for it: CEF's documents and headers as of this day ([sandbox](https://chromiumembedded.github.io/cef/sandbox_setup),
[branches](https://chromiumembedded.github.io/cef/branches_and_building), [API versions](https://chromiumembedded.github.io/cef/api_versioning),
[runtime styles](https://chromiumembedded.github.io/cef/architecture), [redistributables](https://raw.githubusercontent.com/chromiumembedded/cef/master/tools/distrib/win/README.redistrib.txt)).
What only the prototype can say is marked with the number of its question in 6.2b.

**What changed in CEF since the shell was chosen**
- *The sandbox makes the program a DLL.* Since CEF 138 the library that switched the sandbox on in one's own program is only for builds
  inside Chromium's tree. Instead CEF ships `bootstrap.exe`, which loads the DLL of its own name from its own folder and calls its `RunWinMain`. So
  the installed `CapFrameX.exe` is CEF's program, renamed and with our icon and version, and ours is `CapFrameX.dll`. If one of the two
  is signed, the bootstrap wants both signed with the same certificate; that is said in CEF's issue 3824 and not in its documents (Q10).
- *Chromium asks before a page may reach this PC* ([since 142](https://developer.chrome.com/blog/local-network-access)): a page from a public address needs the permission `loopback-network` for
  `127.0.0.1`, for `fetch` and WebSocket alike. What a page of a scheme of one's own counts as, the specification does not say. **It counts as one of the
  web** (seen with 160): Chromium asks with every request, and holds the question back while the window is minimised, so a handler that says yes is not
  enough. The host allows it as the default of its browser, which only ever has our page in it (Q11).
- *Chromium talks to Google by itself*, also with everything switched off that has a name: the time, a connection to its search, whether its assistant may be
  offered. So the host's browser looks up no name and asks no proxy but for `127.0.0.1` (`host-resolver-rules`), whatever the next version thinks of (Q12). WebRTC needs no
  name to send somewhere, and no policy of a page is asked about it: the page does not have it ("Security").
- *The bootstrap can fetch and share a CEF by itself*, if a configuration is built into it or given to it. Ours has none, `cx-brand` refuses one that has, and the
  host does not start with a CEF from elsewhere. Neither `--module` nor a file `installer.json` beside the renamed program changed anything (Q10).
- *Alloy style stays, the Alloy runtime is gone* (128). The host uses Alloy style: no address bar, no extensions, no Chrome window.
- *Versions live shorter.* 156, the first one looked at, is refreshed until 2027-01-04; 150 (LTS) until 2027-04-13; 160, in beta, until
  2027-09-01, and becomes the LTS branch: every twelfth milestone from 160 on is one, with about nine months of fixes. **Proposal: only LTS branches are
  shipped.** CEF's versioned API (`CEF_API_VERSION`) keeps the host's code still in between.
- *The version for the prototype* is 160 (branch 8195), of which there is only a beta build so far. The pin, once the owner has agreed to the download:

  | | |
  |---|---|
  | File, from `cef-builds.spotifycdn.com` | `cef_binary_160.1.0+g2ac1e63+chromium-160.0.8195.19_windows64_beta_minimal.tar.xz` |
  | Size, date | 144.8 MB, 2026-12-17 |
  | SHA-1 in CEF's index | `681f69681fad3e6d2705ed8237dca51420e1028b` |

  **Before a release the pin is raised to the stable build of the same branch**, and every release of CapFrameX looks at it anew: is there a newer build of the
  branch, and is the branch still refreshed? A browser engine without fixes is a hole of its own. No release goes out with a beta, nor with a branch whose last refresh is over.
- *Wayland:* frameless windows of CEF Views ask for the desktop's frame there (issue 4273, open). X11 through XWayland stays the default.

**Folder** `CapFrameX.UI/host/`, CMake, C++20, warnings as errors, the runtime inside.

| | |
|---|---|
| `service/` | finding and starting the service. **Built 2026-12-23**, without CEF, with tests |
| `cef/pin.json` | version, file name, size and hashes of the one CEF package per platform. The packages themselves are never committed |
| `cef/fetch.mjs` | fetches exactly that file from `cef-builds.spotifycdn.com` by HTTPS into a git-ignored folder. No parameter for another address, version or file, no redirect; stops at the size of the pin; compares the SHA-1 of CEF's index and a SHA-256 of our own; unpacks only then. Node, because whoever builds the page has it on both platforms |
| `app/` | the host itself: start, window, scheme, permissions, bridge |
| `app/placement`, `app/rules` | where the windows were, and what the page may ask for: no browser in either, so all of it is tested |
| `app/windows/`, `app/linux/` | what differs: entry point, dialogs, file manager, desktop report |
| `tests/` | everything that needs no browser, by CTest |

CMake builds `service/` without a CEF package, so CI and the tests need none, and `app/` where the package of the pin is there.

**Installed**

```
CapFrameX.exe      CEF's bootstrap, renamed, our icon and version, signed
CapFrameX.dll      the host, signed with the same certificate
libcef.dll, chrome_elf.dll, icudtl.dat, v8_context_snapshot.bin, *.pak, locales\...   CEF, beside them
ui\                the production build of the page
service\           CapFrameX.Service.Start.exe, CapFrameX.Service.Windows.exe, ...
```

Left out are `dxcompiler.dll` (WebGPU only) and every locale but `en-US`, which the page does not use. The software renderer
(`vk_swiftshader.dll`, `vulkan-1.dll`) stays if Q8 says that it is needed without a GPU.

**The start**
1. `RunWinMain` -> `CefExecuteProcess` (returns in every subprocess) -> `CefInitialize` with the sandbox information of the bootstrap.
   A second start ends here and has the first one come to the front. If that one's window is just closing, it opens another as soon as the old one is gone. Chromium itself needs
   half a second to end and many on a busy PC (Q7). A second start in that time mostly waits for it by itself. In some moments its call is taken and forgotten (exit code 24, and the first one does not answer it), in others
   nobody takes it and the browser's files are still held (21): then it is started once more after a pause, for a minute in all, and after that the user is told. Every end without a browser leaves a line with its code in the log.
2. Beside it, on a thread of its own, the service is looked for and started (below).
3. The window opens at the size of the mode at once, with a small page of the host's own (`app://capframex/host/start.html`): the logo,
   "starting" after a second, "takes longer" after five, or what is wrong with its repair action. It needs no service.
4. With the service's answer the application is loaded: `app://capframex/`.

**The service** (`service/`; Windows plan 2.3 has the exit codes)
- *First ask, then start.* Port and token are read from the runtime folder and `GET /api/health` is asked with them. Files without an answer
  are those of a service that was killed. Only then the task is looked at: does it exist, is it switched on, does it run **this** installation's
  starter (a portable copy beside an installed one has another service with another runtime folder)? Then it is run, unless it runs already.
- *Waiting.* The first start after an installation takes longer than the 5 s this was planned with: 5.6 and 5.7 s were measured,
  2.7 s after that. So after 5 s the user is told that it takes longer, and only after 30 s it is a failure. A task that has ended is a failure at once.
- *One name per failure*, with one repair action. The names go to the page and do not change.

  | Failure | From | Repair |
  |---|---|---|
  | `taskMissing`, `taskOfAnother`, `taskDisabled`, `taskRefused` | the Task Scheduler | `registerTask`: `CapFrameX.Service.Windows.exe --register-task`, one prompt |
  | `notElevated` | exit codes 2, 102 | `registerTask` |
  | `starterNotRun`, `serviceMissing`, `serviceNotStartable` | 0x8007...., 100, 101 | `repairInstallation` |
  | `portTaken` | 3 | `chooseAnotherPort`: a free one as the user's `CAPFRAMEX_SERVICE_PORT`, which the starter lets through |
  | `crashed`, `noAnswer` | 1 and whatever a crash ends with; nothing in 30 s | `showLog` |
  | `endedAtOnce`, `schedulerUnavailable` | 0; the Task Scheduler does not answer | `retry` |

  4 (another service of this user runs) and 0x41306 (somebody ended the task) are no failures by themselves: that service may answer, so it is waited for.
- *The window's end is not the service's*, though "Exit" is the end of both (below). Closing it leaves the service running, for the hotkeys and the overlay. "Exit" in the
  application's menu asks it to end (`POST /api/app/shutdown`) and closes the window. Built 2026-12-24, in the menu of the app modes.
- *"Exit" of the service is the window's end too*, by its icon as well (the owner, 2026-12-24: an "Exit" that leaves the window is none). The service leaves `service.exit` in the runtime folder then,
  the host looks for it every second and closes. After an error, a logoff or where the system starts the service anew there is no such file, and the window stays. The next service removes it before it says where it answers;
  where it cannot, the file is older than its port and counts for nothing.
  The API's shutdown is the same "Exit", so it takes the token. An update that ends the service that way ends the window too, which it has to, since it replaces its files. Any program of the user can put the file there, as it can close the window.
- *A repair is one click of the user*, on the button of the failure that stands: the host does what belongs to that and nothing else. `registerTask` ends with 5 where the service refuses its folder; the page says so. `chooseAnotherPort` takes the first free one after 17337.
  `showLog` shows the last lines in the page, as text, and with a second click the file in the Explorer. `repairInstallation` and `retry` have words and no button of their own: until there is an installer (W2) the user is told to install CapFrameX again over this one. From the application a lost service is started by "Start" beside "Service offline": the host's own page comes, and then the view the user was in.
- *The service goes away or comes back* while the window is open: the page notices by its streams and says "Service offline". The host looks into the runtime folder every second; where another
  port or token answers, it loads the page again with them, in the view it was in. Edits that were not saved are in the service, not in the page. By itself the host does not start a service that was there and has ended: somebody may have ended it.
- *"Open CapFrameX" in the tray* is a program with administrator rights starting one without. It goes through the desktop's Explorer (`DesktopExplorer`), as 1.9 opens
  its links, or the browser would run as administrator (Q15). **Built 2026-12-24.** To the service, starting it and bringing it to the front are the same: a second start
  does the latter. The host has what lies over its window take the keyboard then (a dialog, a question of that), and ends its window's menu, behind which CEF goes on since.
  Which program that is, only the service's own folder says: `CapFrameX.exe` in the folder above, with `libcef.dll` beside it, since 1.9 has one of the same name.
- *Open:* a portable copy in a folder anybody can write to gets no task (Windows plan 2.2), so `registerTask` is refused there. Proposal: the host
  then offers to start the starter with a prompt, each time. Not decided and not built.

**The page**
- `app` is registered as standard, secure, CORS- and fetch-enabled, in every process. Standard gives the page the origin `app://capframex`, with
  `localStorage` and the router's paths; the service's guard knows exactly that origin (`LocalApiGuard`, tested). The service was asked as a browser asks and lets
  exactly that one through, by request, preflight, event stream and WebSocket; `null`, which a scheme not registered as standard sends, is
  refused. Q11 looks at what CEF really sends.
- The scheme's handler serves `ui\` as `tools/dev-host.mjs` does: the path is resolved and has to lie in that folder; a path without a file is
  the application's. It adds the headers below. Host other than `capframex`: nothing.
- `window.__CX__` (address, token, desktop, mode) is the page's first script, `/host/config.js`, which the scheme's handler writes anew for every load and
  puts into `index.html` before all others. First planned was the renderer's own code (`OnContextCreated`); but a renderer is replaced after a crash and may be
  for a new page, and would not have it. `window.cxHost` comes that way, since there is no secret in it.
- The page's styles are not inlined any more (`inlineCritical` in `angular.json`): what Angular writes for that is a script in the page, which the policy below forbids.
- The window has no frame; the drag region of the page's title bar reaches it through `OnDraggableRegionsChanged` -> `SetDraggableRegions`.
  Snap layouts and edges come with CEF's window, the system menu does not: `ShowMenu` in `main_win.cpp` (Q13).

**Security.** The window talks to a service with administrator rights: who runs script in the page can do whatever the API can.

| Rule | How |
|---|---|
| The sandbox is on | the bootstrap's information goes into `CefExecuteProcess` and `CefInitialize`; where there is none a Release build ends instead of going on without (Q9) |
| Only our page is loaded | `OnBeforeBrowse` lets `app://capframex/` through and cancels everything else, in frames as well; `OnBeforePopup` and `OnOpenURLFromTab` never open a window |
| Links leave by one door | a click by the user on one of the addresses in a list of the host (`rules.cpp`), compared as a whole -> the system browser. **Not any `https` address**, as first planned: a script has only to wait for a click, and could put the token behind any address, and into the path of our own as well. A new link of the page needs a line there |
| Nothing foreign in the page | `Content-Security-Policy`: `default-src 'self'; connect-src 'self' blob: http://127.0.0.1:<port> ws://127.0.0.1:<port>; img-src 'self' blob: data:; style-src 'self' 'unsafe-inline'; object-src 'none'; frame-src 'none'; base-uri 'self'; form-action 'none'`, with `nosniff`. Scripts only from files |
| One permission | the service's address, allowed before the page is loaded. Everything else a page can ask for is refused without a question |
| No door for debugging | `remote_debugging_port` 0, `command_line_args_disabled` on, no developer tools in the menu or by key. Only a build with `CX_HOST_MEASURE` has them, and that says so in its title and is never signed |
| The command line | only `--mode=full\|capture\|overlay` is read, from a second start as well. The bootstrap's own `--module` is Q10 |
| The token | from the file to the main frame and into the header of a request. Its type in C++ cannot be printed. Never on a command line, in a log or in a message of an error; no crash dumps, which would have it: whether CEF writes any without a `crash_reporter.cfg`, its documents do not say (Q14) |
| The bridge takes no path and no program | the calls of 6.2 and no others, by name. Only from the main frame of `app://capframex/`; each with its own check: a mode, a folder or a purpose from a list, sizes within limits, a record by its id, a repair only while its failure stands. One question at a time, the file manager once a second at most. What the service names is shown only if it is a file or folder by a full path, and never run |
| Nothing to the outside | no name but `127.0.0.1` is looked up and no proxy asked; beside that no component updates, spelling dictionaries, sign-in, safe browsing or field trials (Q12). `RTCPeerConnection` is taken from every frame before its first script, and `webrtc.ip_handling_policy` is `disable_non_proxied_udp` |
| Not as administrator | the host runs with the user's rights; started with more it says so (Q16) |

**What a page that was taken over gets from the bridge** (WP-H2). It can use the service's whole API anyway; this is what the window adds. Each is tried by `misuse` in Q17.

| Call | The worst of it | What stops more |
|---|---|---|
| `window.minimize`, `toggleMaximize`, `close`, `setLayout` | a window that moves, or closes | sizes from the smallest to the screen, a mode of three; numbers that are none are dropped |
| `files.openFolder`, `files.revealRecord` | a window of the Explorer the user did not ask for, one a second at most | four words and an id as the service writes one; the service names the path, and it has to be a file or folder there by a full path. Shown, never opened or run. **`captures` is any folder there is**: the page can set it by the service's API and have it shown |
| `files.chooseFolder` | a dialog the user did not ask for, one at a time; the path of what he chooses in it | the dialog is Windows' own, and its title is the host's |
| a download, and `files.saved` for what came of it | a dialog to save a file whose content the page made up, and the name the user gave it | the user names the place; four endings (`csv`, `json`, `png`, `zip`) that Windows runs nothing by; its mark as a file from the web stays |
| `service.retry` | the page is loaded anew, and a service that has ended is started | it is the user's own service, by the task that is there |
| `service.repair` | nothing while the service runs. Where it does not: Windows' question for administrator rights, which the user can refuse | only while a failure stands, and only its own repair; the host knows program and parameter, the page names neither |

`LocalApiGuard` and the CORS list also let `capframex://app` in, which nothing uses. It goes with WP-H3.

### 6.2b What the prototype has to answer

D1 was decided on 2026-12-24 with the answers of Windows (6.2c). The questions stay: Linux has still to answer them, and every new CEF. Every number is taken beside **the same page in Edge** on the same PC, in the same minute
(`msedge --app=...` on `tools/dev-host.mjs`): nearly the same engine, so what differs is the shell. **Never without `--disable-features=msImplicitSignin`**: every new profile of Edge signs in with
the Windows account by itself, that of a guest and those of the browser tests as well, and may begin to synchronise. `CapFrameX.UI/host/measure/` takes the numbers. Where 1.9 has the same thing, it is measured too.
Marks are proposals until the owner agrees; without a mark the number is written down and looked at.

*Window* says what needs a visible one on the owner's PC. The rest runs on a desktop of Windows that is never shown, where a program behaves
as usual but its frames are not displayed.

| # | Question | How | Window | Mark |
|---|---|---|---|---|
| Q1 | How long from the start of the program to the first drawn view, with the service running and with it started | process creation to the page's own mark for its first chart. Ten starts, median and worst; once right after a restart of the PC | **yes** (script times without) | <= Edge + 0.5 s; <= 2 s |
| Q2 | Memory at rest, all processes together, for Full, Capture and Overlay, and minimised | private working set of the process tree, 60 s after the last input; beside Edge and 1.9 with the same capture open | no | <= Edge, for each mode |
| Q3 | Processor time at rest | the tree's time over 60 s, visible and minimised | **yes** | <= 1 % of one core |
| Q4 | Size on disk and packed | the installed files of 6.2a; packed as the installer does it | no | - |
| Q5 | Hairlines and 11 px text at 100, 125, 150 and 200 % | pictures of the kit page, Analysis and Capture in both themes at each factor, against Edge's, pixel by pixel; every line of one pixel is there. Dragging the window between two displays is looked at | only the dragging | no line missing |
| Q6 | Charts at the rates the browser tests ask for | `chart-gate.spec.ts` and `comparison-gate.spec.ts` against the host, which Playwright attaches to over the debugging port of a measuring build | **yes**: what is not visible is slowed down | those of 2.5: first paint < 150 ms, >= 50 fps |
| Q7 | Does every process end? | closed by its button, by "Exit", by the end of the session (`WM_ENDSESSION`), the main process killed, a renderer killed: what is left after 2 s, and the exit code. Fifty times the first | no | nothing left; 0 |
| Q8 | What without a GPU process? | killed once; killed until Chromium gives up; `--disable-gpu`. Does the page stay, and at which rate do the charts of Q6 run | for the rate | the page stays |
| Q9 | Is the sandbox really on? | the token of each child process: integrity level and restrictions, as Windows says | no | yes |
| Q10 | Does the bootstrap do as a product's program? | is `bootstrap.exe` in the minimal package (CEF's `make_distrib.py` for this branch names it, its list of redistributables does not); name, icon and version of our own; the DLL found by its name; an unsigned DLL beside a signed program refused, and another one by `--module` | no; needs a signature | yes |
| Q11 | Does the page reach the service? | `fetch` with the token's header, `EventSource` and WebSocket from `app://capframex` to the service: which `Origin` arrives, what the guard says, whether anything asks for a permission | no | yes, and nothing asks |
| Q12 | Does it talk to anybody else? | ten minutes open and at rest, connections and name lookups of the tree | no | nobody |
| Q13 | Is the window without a frame a good window? | drag, double click, edges, snap layouts over the maximise button, Win + arrows, Alt + Space, maximised beside the taskbar on both displays | **yes**, and the owner's eyes | yes to each |
| Q14 | Does the token leave a trace? | searched for in the command lines of all processes, the cache folder, the logs, and after a renderer was made to crash | no | no |
| Q15 | A second start, and one by the service | brings the first window to the front; the one from the service has the user's rights only | **yes** | yes |
| Q16 | Started as administrator | goes on with the user's rights, or says so and ends | yes, one prompt | one of the two |
| Q17 | Does the bridge do what the page asks, and only that (WP-H2)? | the window's place per mode, after a new start, maximised, and with the setting off; the folders, a record, unknown and foreign names; the dialog agreed to, cancelled, twice, and open while the window closes; each repair up to where Windows would be asked; the service gone and back | what the Explorer and Windows' question do | yes |

**The rule for the decision**, for Windows applied in 6.2c. Q7, Q9, Q11, Q12 and Q14 have to be answered as marked: without them the shell is not safe or not clean, whatever the numbers say. Q6 has to
meet its mark, since D5 rests on it. Q1 and Q2 are weighed: a shell that costs more than Edge itself does something wrong that can be found.
If Q9 or Q11 fails and cannot be helped, the fallback of 6.1 is next. Q11 has a way of its own before that: the host passes the requests of the page on, by the
scheme's handler and the message router, and the token never enters the page.

*What the owner's PC is needed for:* Q1, Q3, Q5, Q6, Q8, Q13, Q15 and Q16 in one sitting; Q10 needs the signature. Everything else is done before that.

### 6.2c What the prototype answered (2026-12-23, Windows)

CEF 160.1.0 on the development laptop (Core Ultra X7 358H, Arc B390, 125 %), with the application's production build and the real service without administrator rights. **On a desktop that is
never shown** and with the PC in use, except where it says "with a window": that is the run on the owner's display (1920 x 1200, 60 Hz) late on the same day. Edge is 159.

| # | Answer | Taken |
|---|---|---|
| Q1 | **Host 0.42 s, Edge 0.52 s** to the first chart (median; worst 0.85 and 0.88). To the page 0.19 and 0.23 s, to the first picture 0.32 and 0.47 s. On the busy PC, without a display, it was 1.0 and 1.2 s. Both marks are met with the service running; a restart of the PC and the start of the service with it are open. **One start took 11 s until the program wrote its first line**: the first after a night, with the PC at 100 % load. Why was not looked into | **with a window, the PC at 7 % load:** ten starts each, in turn, by the page's clock; before that 14 each at 88 % |
| Q2 | **Host 159 MB (154 to 165), Edge 207 (197 to 228)** for Full; Capture 132 (127 to 133) against 190 (178 to 231); Overlay 122 (120 to 127) against 198 (178 to 209): median, least and most of the private working set. No host needs as much as any Edge. Private bytes about 218, 192 and 181 against 270, 250 and 260. Minimised for 15 s: 148, 122 and 116. **The first answer was too good**, above all for the small windows (150, 88, 100): there the windows lay on top of each other, and a covered one gives back 25 to 80 MB. 1.9 was not measured: it needs administrator rights and a window | 2026-12-24, the PC at 5 to 15 % load: eight starts each, host and Edge at the same time, a minute after the start, every window counted as seen |
| Q3 | **About the mark: 1.3 % of one core by Windows' account, 0.8 by the threads' cycles**, with a window that is really shown, in the second minute, in Analysis, where nothing on the page changes. Edge the same way 7.6 and 5.5. Minimised 0.5. The same host beside it on the desktop that is never shown: 1.2 and 0.5, so showing it costs little; six other values from there lie between 0.4 and 1.2. The 1.7 % of the first run with a window were taken from 15 to 45 s after the start, when Chromium works for itself as well, and with a profiler on that it runs for a statistic of Google's; that is off now, and the same span takes 1.0. **Capture takes 1.9 to 3.2 %**, without a capture as well (Edge 4.7 to 5.9): it asks for the processes and draws their numbers and a line once a second | with a window, nothing on top of it, 2026-12-24, the PC at 19 to 32 % load: once, a minute each. Capture without a display, the PC at 5 to 17 % |
| Q4 | **368 MB installed** in 67 files, 310 of it `libcef.dll`; **146 MB packed** as WiX packs (LZX), 133 with xz. The whole installer of 1.9.3 has 68 MB | - |
| Q5 | **Equal to the pixel** where the page stands still (Settings, both themes, all four scalings). Analysis is equal in the dark theme; in the light one 0.3 % differ, in the line of the small overview chart, which was not looked into. Capture has a list of processes that changes while it is looked at | 24 pairs of pictures |
| Q6 | **Yes, both gates, in the host as in Edge.** The largest capture 89 ms to the first paint (Edge 134, 150 are allowed), eight runs in one chart 37 (36); drag, zoom and pan at 60 fps, no frame over 20 ms. On the busy PC neither passed every time: 70 to 277 ms in the host, 199 and 214 in Edge, once 71 slow frames in the host | **with a window, the PC at 7 % load:** once each; before that host five times, Edge twice, at 90 % and more |
| Q7 | **Every process ends, in every way, with exit code 0**; how soon depends on the PC. 0.4 s (median, worst 1.2) fifty times of fifty in the afternoon. In the evening, with thirteen programs of low priority computing beside it, 4 s to more than 15, and for some processes half a minute more. **Edge took 8 and more than 12 s in the same minutes**: Chromium gives some threads a priority of 1 to 5, and they have to get a processor once more to end; killing them does not help. The window is gone at once in any case. Closed at the first start as soon as it is there: the same, 10 s to more than 40. Started again meanwhile there is a window at once where the old one is still closing, else when the first has ended (2 to 15 s there). **The first version of this answer was wrong**: a start that found the browser's files held gave up without a word, 5 times in 46. Since then 72 starts around the moment of the close: 38 with a new window, 8 of them only by starting once more; 34 came before the close and had the first one come forward. With the files held on purpose for good, or a first one that never answers, the message comes after a good minute | 100 times by its window, 12 first starts, 72 second starts; once each other way |
| Q8 | The page stays when the GPU process is killed, five times in a row; **at the sixth or seventh time Chromium ends the program** (0x80000003). Without a GPU from the start (`--disable-gpu`) all of it works in software, **and both chart gates pass there as well**: 88 and 37 ms, 60 fps | three times; the gates once, with a window |
| Q9 | **Yes.** Renderers and the storage service: untrusted and restricted; GPU: low and restricted. The main process and the one for the network run with the user's rights, the latter by Chromium's own choice on Windows | by their tokens |
| Q10 | Name, icon and version are ours, the DLL is found by its name, and neither `--module` nor a configuration for CEF's installer beside it changes what is loaded. `bootstrap.exe` is in the minimal package, unsigned like all of CEF's own files. **Open: that a foreign DLL is refused**, for which the files have to be signed | five attempts |
| Q11 | **Yes, once it is allowed.** The origin is `app://capframex`; request, events and socket come through, also from a minimised window. A request takes 5 to 8 ms on the busy PC. Without the default of 6.2a: a question per request, 0.6 to 1.4 ms more each, and nothing at all while minimised. A service that is started again has its page back 1.1 s after it answers. **27 ways a script could try to get out of the page are refused, and nine more by the system's browser.** The first version of this test counted two of those as refused which the host had handed over; it reads now what the host gives away, and finds all nine when the old rule is put back | 200 requests; each way once |
| Q12 | **Nobody**, since the wall: no connection but those to the service. One thing Chromium still tries, whether Google's assistant may be offered, and gets no address for it. Before the wall: `www.google.com`, `clients2.google.com` and a connection to Google within 35 s | ten minutes at rest, by Chromium's own record and by the connections of its processes |
| Q14 | **No trace** in command lines, 175 files of the browser, and logs, also after a renderer had crashed. No dump is written. The page comes back by itself | once |
| Q15 | A second start ends (24) and brings the first window to the front: seen with a window once, and by the icon in the owner's run below. **Without a display** only that the first one hears it, whatever it is doing - minimised, maximised, in a compact mode, with its menu or a dialog open, eight starts at once -, that it is no longer minimised then, keeps its mode, and lies over a window that covered it, which it sees to itself where Windows does not let it come forward. Not at its first start: that takes a while, and where the user has gone on elsewhere it stays behind and blinks in the taskbar. Who has the keyboard then only a click shows: with one the dialog has it, by the owner's run; started again without one, the dialog may have to be clicked. The desktop's Explorer starts a program from eight kinds of folders, with the Explorer as its parent. **By the icon, with the owner on 2026-12-24** (`measure/icon.py`): the service has high rights, the window's program medium and its children less, started by the Explorer; it came to the front each time, from minimised, from behind another window by a double click and by the menu, and a dialog over it before the window itself. Two more runs that day, as it is now: in front 1.4 s after the click that starts it, after 0.2 s from behind another window, and a dialog over it after 0.1 s; "Exit" of the icon closes the window too, 0.7 and 0.5 s after it. Open: closed and opened at once by the icon itself | once each, "Exit" twice; `measure.py hidden Q15`; `ServiceStarterTests` |
| Q13 | **Yes to ten of eleven, by the owner:** dragging, double click, maximised beside the taskbar, all edges and corners with the smallest size, snap layouts, Win + arrows, shadow and corners, sharpness, taskbar. **Alt + Space only at the second look**: CEF makes a window without a frame without a system menu. The host gives it one now, and it opens for the owner as well. In its first form it opened beside the window where Windows opens menus to the left, as here, and a window closed from outside while it was open left the program running; both are corrected. That Maximise, Restore, Minimise and Close work from it was tried without a display. A right click on the title bar and one from the taskbar open it as well since 2026-12-24. **The first two forms of the right click did not work for the owner**, while the check found them to: it had sent press and release to the program's window, and with a real mouse the press goes to a window of Chromium's that lies over it. The third opens it for the owner as well. Move and Size begin and work, tried without a display. **Not tried: a second display** with another scaling | the owner's eyes, 2026-12-24; the menu by `measure.py hidden Q13` |
| Q16 | **It says so and ends**: "The window of CapFrameX needs no administrator rights. Please start it without them." No window, no process of the browser, no file of its own | once, by the owner, one prompt |
| Q17 | **Yes.** The owner on 2026-12-24, with the build for users in a window: folders and a file in the Explorer, saving with "Cancel" and over another file, the dialog for a folder over the window, and the place of each mode. Without a window: each mode comes back where it was, after a new start as well, maximised with its place under that; with the setting off it does not. A display that is gone and a damaged or half written file open the usual window, a place outside or a tiny one is brought in and to the smallest size, two starts at once give one window. Folders and a record by its id are given to the Explorer. A folder is chosen and a file saved in Windows' dialogs, and the page hears what came of it, also of one that another program holds. Closed, or the session ended, while one is open, the program ends after 0.5 to 1.1 s, beside a compiler once after 3.9, also at the question whether to replace a file; at one that will not go after 11 s. Each of the 13 failures has its page, and no button is dead. A lost service is started from the page, and the user is in the same view again. A page that was taken over got one window of the Explorer out of three hundred calls, and no path of its own. **Not tried:** Windows' question for the task, the variable for another port | the owner's eyes; `measure.py hidden Q17`, 2026-12-24 |

**What speaks for CEF.** Where the page stands still it is the same to the pixel. It starts faster than Edge with the same page, passes the same chart gates, also without a GPU, and needs less memory, by a quarter to two fifths. What a script in the page tried to get out is refused, the sandbox
is on, and the token is nowhere to be found. It ends in every way it can end. The same code is meant for Linux.

**What speaks against it.**
- *Size.* 368 MB installed and 146 MB more in the installer, which has 68 today.
- *Care.* A browser engine has to be kept up to date by us: a new branch every nine months at the latest, its newest build with every release. Two of the seven things found today are new behaviour of
  Chromium (the permission, the calls to Google), and the next version may bring others. Each one costs a run of the measurements.
- *Memory.* Less than Edge is not little: some 120 to 160 MB, and the window alone needs more than the budget of the whole idle service (architecture plan 8.3).
- *A minimised window may stand still.* Chromium gives its page the lowest priority of Windows. Beside thirteen programs that computed, twelve requests of the page were not through in 14 s, in Edge neither; without that priority each
  took 10 ms. It stays so: CapFrameX must not take from a game what it measures, and hotkeys and captures are the service's.
- *WebRTC is out of reach for a script, not for a taken over renderer.* The process of the page has no network of its own, but may ask Chromium's for one by its own means. That no UDP goes out then is what the setting promises; it was
  not tried, since open ports may bring up the firewall's question.
- *A driver that keeps failing ends the program.* Chromium gives up after the sixth or seventh end of its GPU process. Without a GPU from the start it works.
- *Two processes are not in the sandbox*: the main one, and the one for the network, which Chromium leaves outside on Windows.
- *The program file is not ours* but CEF's, renamed. Virus scanners may look at it twice until it is signed; not tried.
- *Linux is not measured*, and frameless windows under Wayland are an open issue of CEF.

**Decided: CEF (D1).** The owner on 2026-12-24, asked whether to take CEF for the desktop program or to have Linux measured first, with what speaks for and against it: "Ja, CEF". By the rule of 6.2b: Q9, Q11, Q12 and Q14 are answered as marked, Q6 passes, Q1 and Q2
are met. Q7 is met but for the time: every process ends, on a busy PC later than after 2 s, as Edge's do. Q3 is about at its mark, measured with a window only after he had decided. What else was open then is still open: Q10's foreign DLL, a second display (Q13), a restart of the PC (Q1), and all of Linux. Not part of the decision: removing `src-tauri/`
(WP-H3), the CEF package for Linux, whose download is not approved, and the start of WP-H2.

The fallback of 6.1 for Windows alone would have been WebView2: nothing to ship and nothing to keep up to date, since Windows does both. It has no counterpart on Linux, which is why it was not chosen; nothing found today changes that.

### 6.3 Frontend rules that keep one code base
- **Capability-driven UI.** `GET /api/capabilities` decides what is shown. A rail item or tab whose
  capability is `unavailable` stays visible but disabled with the reason from the service (no
  silent gaps between platforms); purely platform-bound surfaces - RTSS, the in-game hook settings -
  are hidden where the capability can never exist. The sensor sources PMD and HWiNFO are not: the
  sensor view lists them with the reason on every platform, as its mockup does (2026-12-08). The frontend contains **no**
  platform checks outside `core/host/`.
- Bundled font (2.3), bundled icons, no system-font or system-colour dependence; theme detection
  through `prefers-color-scheme`, which CEF maps from both platforms.
- Paths are opaque strings from the service; the UI never parses, joins or normalises them.
- Hotkey display names come from the service (key names and available modifiers differ).
- Title bar: custom-drawn in the page on both platforms (drag region + window buttons from the
  bridge), so the shell looks the same under Windows, GNOME and KDE. Keep the native frame as a
  setting for Linux tiling window managers. **Superseded by D11 for the default:** see the next
  point; the uniform look with this title bar stays available as a setting.
- **Skins (D11, 2026-12-07; implemented the same day).** The host describes the desktop before
  any page script, beside the base URL and the token: `window.__CX__.desktop = { desktop, titleBar,
  accentColor, windowButtons, windowButtonsSide }` - on Linux from `XDG_CURRENT_DESKTOP` and the
  settings portal (`org.freedesktop.appearance`: `accent-color`); light or dark reaches the page as
  `prefers-color-scheme`, the font as `system-ui`. `core/host/desktop.ts` reads the report and
  distrusts it (an unknown desktop, a malformed colour and an unknown button are ignored);
  `core/host/skin.ts` turns it into one attribute on the root element
  (`data-cx-skin="windows | gnome | kde | cx"`) and, for GNOME and Plasma, the accent as
  `--cx-accent`. A skin is a block of tokens in `src/styles/skins/` - colours and the control
  tokens (`--cx-card-*`, `--cx-button-*`, `--cx-field-*`, `--cx-select-*`, ...) the kit draws
  from. Where a token cannot say it - how the selected tab is marked, what a switch that is off
  looks like, a joined button row - the variant lives with the component under
  `:host-context([data-cx-skin=...])`: tabs, switch and segmented control, nothing else. Three
  things differ in structure, all of them in `core/shell/`, none in a view: the header
  (`shell-header.ts` - Windows and the uniform look: a title bar across the window; GNOME: a
  header over the workspace pane, the logo on the rail, the list's heading as its pane's header;
  KDE Plasma: a toolbar under the frame KWin draws), the place of the global state (status bar; on
  GNOME a pill in the header, failures as a toast), and the window buttons, drawn only where the
  page draws the frame (`titleBar: 'custom'`), in the desktop's order and on its side
  (`windowButtonsSide`; on GNOME at the start of the workspace pane's header, since the list's
  header is the view's). A view says through its route data whether it
  brings a context list, which is all the shell needs to place a pane's header. Without a host -
  a browser tab during development - Windows is recognised from the user agent and a Linux desktop
  is not guessed; `?cx-desktop=gnome&cx-titlebar=custom` names one, which is also how
  `e2e/looks.spec.ts` would ask if it did not report it the host's way. Open: a desktop without a skin - Xfce,
  Cinnamon, sway, Hyprland, COSMIC - is proposed to get the uniform look with the system's frame;
  and whether the KDE skin reads the user's colour scheme or ships Breeze's two. The KDE reference
  system (6.5) runs stock Breeze Dark and so does not settle it; a Plasma user who changed the
  colours does. `features/*`, `ui/`
  components' markup and `visualization/` stay free of platform checks, as before.

### 6.4 Services per platform
Superseded on 2026-09-20 by the decision to implement **two services separately** over a shared
core: see `CapFrameX_2.0_Service_Architecture_DevPlan.md` (ports, contract conformance, folder
layout), `CapFrameX_2.0_Windows_Service_DevPlan.md` (always elevated, PresentMon, PawnIO) and
`CapFrameX_2.0_Linux_Service_DevPlan.md` (presents from the Vulkan layer, kernel-based telemetry
pending validation). For the frontend only this matters: both services expose the **same API**, and
differences surface exclusively as capabilities with reasons (6.3).

M1 (records + analysis) lives entirely in `CapFrameX.Service.Shared` and is accepted on both
platforms before any capture work starts.

### 6.5 Build, test and packaging on both platforms
- CI matrix `windows-latest` + `ubuntu-latest` from M0: `ng build`, unit tests, service tests,
  Playwright suite (the screenshot baseline is shared - same engine, same bundled font). With D11
  the shared baseline is the uniform look's; each skin gets its own, driven by a faked
  `cxHost.desktop`, and the GNOME and KDE skins need their fonts on the runner (Inter is bundled,
  Noto Sans is a package on Ubuntu).
- Line endings and case: `.gitattributes` with `eol=lf` for `CapFrameX.UI/`; imports must match
  file-name case exactly (a wrong case builds on Windows and fails on Linux).
- One solution per service (`CapFrameX.Service.Windows.sln`, `CapFrameX.Service.Linux.sln`), each
  including `CapFrameX.Service.Shared`; the Ubuntu runner never sees a Windows-only project.
- Packaging: Windows - the WiX installer gains host + service + CEF runtime. Linux - **AppImage**,
  an **Arch package** and **.deb** first (self-contained .NET service, CEF runtime, host); the
  daemon and the Vulkan layer keep their existing install script because an implicit layer needs a
  manifest in a system or user Vulkan layer directory. Flatpak is deferred: sandboxing conflicts
  with the layer manifest, the daemon socket and sensor access. The Arch package (a PKGBUILD that
  pacman installs on CachyOS and Arch) joined the first group on 2026-12-07 with the reference
  system below.
- Manual matrix per milestone: Windows 11; Ubuntu LTS (GNOME/Wayland), Fedora (GNOME/Wayland),
  **CachyOS (KDE Plasma/Wayland) as the KDE reference system**; AMD/Mesa and NVIDIA proprietary.
  CachyOS replaced the unnamed "one KDE/X11 system" on 2026-12-07: among Steam's Linux users it
  trades the first place with SteamOS (16.4 % in the October 2026 survey) and it runs Plasma under
  Wayland by default. Its Plasma is stock Breeze Dark (`cachyos-kde-settings`:
  `ColorScheme=BreezeDark`, Breeze widget style and window decoration) with a panel layout and a
  wallpaper of its own, so the dark side of the KDE skin is what its users see first. X11 is
  covered on the same machine where a session still exists: Plasma's own if the installed Plasma
  offers one, else another X11 desktop.

## 7. Milestones and work packages

### M0 - Foundation (UI shell looks like the mockup, with fake data)
| WP | Deliverable | Acceptance |
|---|---|---|
| F0 | Angular upgrade, `application` builder, zoneless, ESLint, test runner, missing files fixed, `environment` injection | `npm run build`, `npm test`, `npm run lint` green; bundle initial < 300 kB gz |
| F1 | `tokens.css` (light/dark), self-contained mockup reference page, Tabler SVG sprite | reference page renders the mockup standalone in both themes |
| F2 | `ui/` kit from 2.4 with a kit showcase route (`/dev/kit`, dev builds only) | every component has a spec; axe check passes |
| F3 | `cx-shell`: rail, resizable list slot, workspace, status bar, lazy routes for all nine views (placeholders) | keyboard navigation through rail and list; route per rail item |
| F4 | Analysis view assembled from the kit with **fixture data**, static chart | Playwright screenshot diff against the mockup reference page <= agreed threshold at 1280x800, light theme |
| B1 | In `CapFrameX.Service.Shared`: `Service.Api` as library, host wiring in both composition roots, token auth, problem-details, `Service.Api.Tests` | all endpoints covered; unauthenticated request -> 401 |
| B4 | OpenAPI -> TypeScript generation + CI drift check | hand-written DTOs deleted |
| X1 | CI matrix Windows + Ubuntu for UI and service, `.gitattributes`, service solution builds on Linux (6.5), `IAppPaths` | every M0 acceptance above holds on **both** runners |
| H1 | CEF host spike on both platforms (6.2) - parallel track, not on the M0 critical path. **Windows: prototype built and measured 2026-12-23 (6.2c)**; the owner's look at the window is done but for a second display (Q13); that and Linux are open. **Go on Windows (D1, 2026-12-24)** | measurements logged; go/no-go for the native CEF host: Windows go, Linux still to be measured |

### M1 - Analysis on real data (read-only vertical slice)
| WP | Deliverable | Acceptance |
|---|---|---|
| B2 | `Service.Records` in `CapFrameX.Service.Shared`: legacy JSON reader, indexer, migration, `/api/records*` | a folder of real captures appears in the list within seconds; add/remove a file -> list updates through SSE |
| B3 | `Service.Analysis` in `CapFrameX.Service.Shared`: parity tests, `/analysis`, `/series` | parity tests green on all fixtures |
| F5 | `RecordLibraryStore`, virtual-scrolled list, search, grouping, sparkline | 5k records scroll at 60 fps |
| F6 | `cx-chart` on uPlot: frame times, FPS, L-shape, distribution; zoom, range, spike annotation, theme bridge | chart gate from 2.5 met and logged |
| F7 | Stat tiles (configurable), frame pacing card, PC latency card, chips, run selector, export menu | numbers equal the WPF app for the fixture set |
| F8 | Settings: appearance, observed directory, analysis options | changes persist and recompute the open analysis |

M1 is the point where the architecture plan's "read-only CapFrameX shell" (Phase 1) is reached.
It is accepted on Windows **and** Linux - it needs no platform provider (6.4); on Linux the fixture
set includes records written by the `capframex-linux` app.

### M2 - Capture + Sensor (live), app modes F9/F10 - Windows service W6-W8, Linux service L1-L2   ·   M3 - Overlay, compact Overlay layout F11 (overlay plan, OSD plan)
### M4 - Comparison (persistent sets), Aggregation, Report, Synchronization tabs
### M5 - PMD tabs, updater surface, installer/packaging with the CEF host, accessibility and localisation pass

Each of M2-M5 gets its own work-package table when the preceding milestone is accepted; the view
contracts in section 4 and the backend outline in 5.6 fix their scope.

## 8. First ten tasks (in order)

1. P1 - merge `release/1.9.1`; then A1 of the architecture plan - create `CapFrameX.Service.Shared`,
   `CapFrameX.Service.Windows`, `CapFrameX.Service.Linux` and move today's `CapFrameX.Service/`
   projects with `git mv`, before any new backend code is written.
2. F0 - Angular upgrade + builder + zoneless + lint/test scaffolding; fix the missing files.
3. F1 - tokens + standalone mockup reference page + icon sprite.
4. B1 - register Data/Infrastructure/Application in `Program.cs`, token auth, `Service.Api.Tests`;
   X1 - CI on Windows + Ubuntu, so nothing Windows-only slips in from the first commit.
5. F2 - UI kit (start with rail button, record card, stat tile, tabs, chip, button, card).
6. F3 - shell + routes + status bar wired to `/api/health` and the SSE state.
7. F4 - Analysis view on fixture data + screenshot test.
8. B4 - OpenAPI/TypeScript generation.
9. B2 - Records project + indexer + `/api/records`.
10. B3 + F6 - analysis endpoint with parity tests, uPlot chart, chart gate measurement.

Tasks 2-3 and 4 are independent (frontend/backend) and can run in parallel; so can 5-7 and 8-9.
The CEF host spike (H1) runs beside all of them.

## 9. Decisions

| # | Decision | Recommendation | Status |
|---|---|---|---|
| D1 | Shell for Windows + Linux | **Native C++ CEF host (CEF Views)** - same engine on both platforms; CefSharp is out (Windows-only); CefGlue, then Tauri (WebView2 / WebKitGTK) as fallbacks. See 6.1. It rests on the answers of the Windows prototype (6.2c) by the rule of 6.2b. Linux is not measured yet and stays open in H1; the fallbacks remain for it. | **decided 2026-12-24 by the owner: CEF** |
| D2 | UI kit: Angular Material vs. own kit + CDK | Own kit + CDK (2.4) | open - confirm |
| D3 | Record storage: frame data in SQLite vs. files + index | Files + SQLite index (5.2) | open - confirm |
| D4 | Default theme | follow system; both themes ship | open - confirm |
| D5 | Chart library | uPlot primary, ECharts lazy for bar/report charts; M1 gate decides | decided by measurement |
| D6 | Service hosting | **Decided 2026-09-20:** the Windows service always runs with administrator rights and is a **console application started headless** in the user's session - not an SCM Windows service. It is launched through a highest-run-level scheduled task, which runs a small native starter beside it, so there is no UAC prompt per start, no console window and no variable of the user in it (Windows plan 2.1-2.2). The host runs that task, and learns port and token from the runtime folder and the reason of a failure from the task's last result (6.2a). The CEF host stays unelevated. Linux: console application as unprivileged user process, optional `systemd --user` unit. | decided |
| D7 | 2.0 ships next to the WPF app as a preview or replaces it | **It replaces it**: the setup removes 1.x and tidies up. At its first start 2.0 asks whether to take the captures over from files into the database, and in which mode it is to start (Full, Capture, Overlay). The record format stays shared. The recommendation here was a parallel preview until M4 parity. | **decided 2026-12-25 by the owner** |
| D8 | Avalonia GUI in `capframex-linux` | **Decided 2026-09-20:** removed completely, after salvaging protocol, hardware and record-import knowledge (Linux plan section 2). The daemon is absorbed by the Linux service; the old capture layer is replaced by the Linux build of the `CapFrameX.OSD` Vulkan layer. | decided |
| D9 | Home of the platform-neutral service core | **Decided 2026-09-20:** fourth top-level folder `CapFrameX.Service.Shared` next to `CapFrameX.UI`, `CapFrameX.Service.Windows`, `CapFrameX.Service.Linux` (architecture plan section 2) | decided |
| D10 | Portable 2D rasteriser for the Linux OSD | Blend2D first, decided by spike X1 of the OSD plan | decided by measurement |
| D11 | One look everywhere, or adapted to the desktop | **Decided 2026-12-07: adapted.** Windows 11 keeps the CapFrameX palette with Fluent control shapes and Segoe UI Variable; GNOME gets header bars, Adwaita surfaces and controls and no status bar; KDE Plasma gets KWin's title bar, a toolbar and Breeze surfaces and controls. Accent and font follow the desktop. Layout, views and charts are the same everywhere (6.3). "Adapt to the desktop" is a setting; off is the uniform look. Costs taken knowingly: three skins to keep, screenshot baselines per skin instead of one (6.5), text widths that differ per font. | decided |

## 10. Risks specific to this plan

| Risk | Mitigation |
|---|---|
| The 1.9.1 merge drags on | Do it first, before any 2.0 feature work widens the diff |
| Mockup covers one view; the other eight get designed ad hoc | Section 4 fixes the pattern; each new view gets a static mockup in `dev-plans/mockups/` *before* implementation, reviewed against 2.2-2.4 |
| Hairline borders / 11px text at 100 % DPI in CEF | Q5 of WP-H1 (6.2b); token-level fallback |
| CEF goes out of maintenance under a shipped version | proposal: only LTS branches are shipped, nine months each; every release looks at the pin and raises it to the newest stable build of the branch, and Q1 to Q14 are what a new version is checked with (6.2a) |
| Chromium tightens what a page may do on this PC | Q11; the way without the page's own requests is described with the decision (6.2b) |
| Linux becomes a second-class target that breaks silently | CI on both runners from M0 (X1); every milestone is accepted on both platforms; capability reasons instead of hidden features |
| CEF on Linux: Wayland/fractional scaling/NVIDIA GPU-process problems, large packages | WP-H1 measures exactly these (6.2b) before any shell code of Linux is built on it; X11 (XWayland) as the safe default, Wayland via Ozone opt-in until verified |
| Two statistics implementations (service vs. `capframex-linux` `CapFrameX.Core`) disagree | the service adapter (5.3) is the only one the new UI uses; add the Linux app's fixtures to the parity tests to surface differences early |
| Statistics drift between list, analysis and legacy app | single adapter (5.3) + parity tests + indexer uses the same adapter |
| Unauthenticated localhost API shipped as a SYSTEM service | token + origin check in B1, before any mutating endpoint exists |
| uPlot insufficient for large multi-run comparisons | M1 gate with real files; WebGL fallback evaluated only if the gate fails |
