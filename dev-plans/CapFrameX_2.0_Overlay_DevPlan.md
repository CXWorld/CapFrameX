# CapFrameX 2.0 Overlay - Development Plan

Last updated: 2026-09-20

> **Goal:** give CapFrameX 2.0 a modular, tile-based benchmark overlay and an editor for it in the
> new Angular UI (rail item "Overlay", milestone M3 of `CapFrameX_2.0_UI_Implementation_Plan.md`).
>
> **Design basis:** [TroyMetrics/Benchmark-Overlays](https://github.com/TroyMetrics/Benchmark-Overlays)
> (RTSS OverlayEditor layouts, v1.15 at the time of writing). Its module structure, information
> hierarchy and state signalling are the reference for the CapFrameX overlay design.
>
> **Render target:** the CapFrameX OSD core (`cfx_osd_core`, repo `CXWorld/CapFrameX.OSD`), which
> already drives all three delivery paths - hook-free DirectComposition window, DXGI hook
> (D3D11/D3D12), Vulkan implicit layer - from one JSON widget tree. **Not** RTSS OverlayEditor:
> CapFrameX does not ship `.ovl` layouts. RTSS is a fourth way since 2026-12-25 (the owner): it gets a design as rows of text (Windows service plan, W9.7).
>
> **Platforms:** design, template schema, presets, editor **and the renderer code base**
> (`CapFrameX.OSD/shared`: scene model, widgets, Vulkan compositor) are shared between Windows and
> Linux - see `CapFrameX_2.0_OSD_CrossPlatform_DevPlan.md` and section 9.

## 0. Licensing - read before copying anything

The TroyMetrics repository has **no license file** (GitHub reports `license: none`); the README
states "All original overlay design (c) TroyMetrics". Without a license, default copyright applies:
the layouts, sprites, icons and screenshots may not be copied, modified or redistributed.

Consequences for this plan:
- We take **design principles** (modular tiles, two-tone colouring, information hierarchy, the state
  indicators listed in 1.3) - ideas are not protected. We do **not** copy `.ovl` files, sprite
  sheets, the GPU/fan artwork, icon bitmaps or pixel-exact layouts, and we do not trace them.
- All icons, gauges and art are drawn new (vector, in our own icon font / geometry widgets).
- **Action O0.1:** contact TroyMetrics before the first public build. Ask for (a) permission to
  ship a preset explicitly modelled on his overlay, credited by name, and (b) whether he wants to
  author an official CapFrameX preset. A CapFrameX-native version removes his biggest setup pain
  (MSI Afterburner beta + HWiNFO shared memory + RTSS on `C:\` + manual font install), so there is
  a real case for collaboration. Until there is a written answer, presets carry CapFrameX names
  and are visually distinguishable.
- The font **Adderley Bold** is SIL OFL according to the README. OFL permits bundling and embedding
  but requires shipping the license text and forbids selling the font on its own. **Action O0.2:**
  verify the OFL claim at the font's original source before bundling; otherwise pick another OFL
  condensed bold face (e.g. Barlow Condensed, Oswald, Saira Condensed).

## 1. Design analysis of the reference

Analysed from `Benchmark_Overlays_v1.7_Preview.jpg`, `Color_Mod_2-Tone_Preview.png` and the README.

### 1.1 Visual language
- **Tile grid**: two columns of rectangular tiles on a near-black, slightly translucent background
  (~`#0A0A0A` at ~85-90 % alpha), separated by a gap through which the game shows. No rounded
  corners, no borders, no shadows. One full-width banner tile at the bottom.
- **Two-tone colour**: one saturated accent + off-white (`~#E0E0E0`). Everything that is not
  off-white is the accent: hero number, labels, icons, bar fills, rules. Tracks/unfilled parts are
  the accent at ~20 % alpha. The whole preset is recoloured by changing **one** value.
- **Typography**: one condensed bold face, upper-case labels, generous letter-spacing on labels,
  units set smaller than values and baseline-aligned. Three sizes carry the hierarchy: hero (FPS),
  value, label.
- **Alternating emphasis** within icon rows: accent / white / white / accent - keeps a dense column
  scannable.

### 1.2 Modules
| Module | Content | Composition |
|---|---|---|
| Device header | GPU name / CPU name | centred text + 2px accent rule under the tile; flashes "GPU THROTTLE" / "CPU THROTTLE" instead of the name while throttling |
| Art tile | stylised GPU with fans | decoration only |
| Framerate | current FPS (hero, accent), unit "FPS", frame-gen indicator; below: `LOW` \| `AVG` | two sub-columns split by a vertical accent divider |
| GPU stats | usage %, power W, temperature, core clock | icon rows: ring gauge, bolt, thermometer (fire icon >= 83 C), needle speed gauge |
| Frametime | scrolling graph 0-50 ms, current value in a pill centred on the graph, label below | graph flashes red when frametime > 2x sliding average; white spike bar for frames >= 66.66 ms; with frame generation on, the graph switches to display-side times |
| VRAM / RAM | absolute value above, horizontal bar, `LABEL nn%` below | bar with dim track |
| Latency | `LAT a \| b MS` - GPU render latency and frame pipeline latency | Reflex markers preferred, PresentMon fallback |
| Timer | elapsed `h:mm:ss` | single centred value |
| CPU cores | per-core usage bar chart, adapts to 4-24 cores | bars with dim full-height tracks |
| CPU stats | usage %, power, temperature, clock, (second clock: e.g. RAM/effective) | same icon rows as GPU |
| Banner | free text ("ULTRA SETTINGS") | full width, off-white or accent |
| Power detector | 12VHPWR per-pin current, total, balance, status Normal/Warning/Danger/NA | optional module, supported GPUs only |

### 1.3 State signalling (the part worth adopting most)
Thermal throttle text swap, high-temperature icon swap, stutter flash, spike marker, frame-gen
indicator, FG-aware frametime source, power status colours, "sensor not available" states. The
overlay communicates *events*, not only numbers.

### 1.4 Presets in the reference
26 presets = 1 layout x { 4K, 1080p } x colour variants + 2 "Color Mod 2-Tone" (hue 0-100 from a
sensor value) + 2 animated rainbow + 2 power-detector-only. In CapFrameX this collapses to
**layout presets x one accent parameter x a scale factor** - colour variants are not separate files.

## 2. What CapFrameX can do better than the reference

| Reference limitation | CapFrameX |
|---|---|
| Needs MSI Afterburner beta, HWiNFO shared memory, RTSS on `C:\`, manual font install | zero setup: own sensor stack (`Service.Monitoring`), own PresentMon capture, fonts loaded from the app folder |
| Designed at 4K/300 % zoom, separate 1080p presets | resolution-independent units + user scale + automatic scale from the swap chain / monitor height |
| Core-count variants picked via an override sensor | bar count from the real topology; P/E-core and CCD grouping possible |
| Frametime with FG "may lag ~3 s due to PresentMon limitations" | own feed with `displaytimes` series already in the OSD core; FG state known from hook evidence / PresentMon frame type |
| Latency via RTSS functions | `MsPCLatency` + GPU latency from the capture service, animation error and stutter % already computed by `OnlineMetricService` |
| Colours via sensor-value hack | accent is a first-class theme parameter, editable live |
| Capture state not represented | run timer, capture countdown, run history and aggregation state are CapFrameX-native modules |

## 3. Preconditions

1. **Merge `release/1.9.1` into `release/2.0.0`** (UI plan, P1). On 2.0.0,
   `source/CapFrameX.OSD.Integration` contains only `bin/obj`; the OSD submodule, the prebuilt
   binaries, the hook and the Vulkan layer staging exist only on 1.9.1.
2. The OSD core work (section 5) happens in the **`CapFrameX.OSD` repo** and reaches this repo as
   submodule bump + prebuilt binaries, following the existing procedure in `CLAUDE.md`.
3. Live sensor and frame data in the service (UI plan, M2). The design work (O1) and the core work
   (O2) do not depend on it - the OSD demo host and the preview run on synthetic metrics.

## 4. CapFrameX overlay design

### 4.1 Principles
- Tiles, two-tone, one condensed face, no chrome - as in 1.1.
- Same module vocabulary as 1.2, plus CapFrameX modules: **Capture** (state, countdown, run n/m,
  last-run result), **Stutter / animation error**, **Run history**, **Display** (monitor refresh rate /
  VRR - an existing CapFrameX overlay entry users named as a reason to use it, issue #396).
- Accent defaults to the CapFrameX brand colour; the analysis UI's tokens are *not* reused - an
  overlay sits on arbitrary game imagery and needs far higher contrast than an app surface.
- Every module has a defined "not available" rendering (dim dash, never an empty tile or `0`).
- Legibility budget: smallest text >= 14 px at 1080p scale 1.0; contrast of off-white on tile
  >= 12:1; the accent must pass 4.5:1 on the tile - the editor warns when a chosen accent does not.

### 4.2 Presets shipped with 2.0
| Preset | Layout | Purpose |
|---|---|---|
| **CX Benchmark** | two columns, all modules of 1.2 (without art tile and power detector) | the reference-class full overlay |
| **CX Compact** | one column: FPS/LOW/AVG, frametime, GPU row, CPU row | 1080p / small screens / streaming |
| **CX Minimal** | single tile: FPS + frametime graph | always-on |
| **CX Capture** | FPS, frametime, capture module, run history | benchmarking workflow |
| **CX Classic** | today's row list | migration path for existing `OverlayEntryConfiguration_*.json` users |

**Shipped since 2026-12-19, the owner's decision:** whole designs instead of these five, and not 1.9's as they were. They are
brighter and more colourful, close to 2.0's look, and made to be read in a video of a game.

- 28 revised designs of 1.9 under their old ids and names, so a design somebody had active is found again.
- SPECTRUM, DAYLIGHT, SCOREBOARD and SHORTS are new.
- FETCH, TILING and ADWAITA come with the Linux service only and look like its desktops: a terminal, a tiling window manager, GNOME.
- Six of 1.9's are unchanged: GREENLINE and the four Slick Overlays follow the work of others, OLED Minimal is dim on purpose.
- The Performance Strip has an outlined font and no plates behind its values. Since 2026-12-22 its values name their unit
  and stand on one line, with room to the chart below them.

1.9 keeps its own files (`overlay-templates`). `scripts/OverlayDesigns` builds the new ones and says what they follow.

Deliverable of O1: static mockups of all five in `dev-plans/mockups/overlay/` (HTML/SVG, accent as a
CSS variable so variants are one-line changes), reviewed before any core work starts.

### 4.3 Data mapping
All keys are fed by CapFrameX itself; no HWiNFO/RTSS dependency.

| Module value | Source |
|---|---|
| FPS, average, 1 % low, stutter %, animation error, PC latency | `OnlineMetricService` (port, UI plan 5.6) |
| Frametime / display-time series | PresentMon feed -> the core's batched frame push (`frametimes` / `displaytimes` series) |
| GPU render latency, pipeline latency | PresentMon 2.x latency columns (GPU latency, PC latency, render/display latency - confirm the exact column set against the pinned PresentMon build); Reflex markers only if the capture path gains them - not planned for 2.0 |
| Frame generation on/off | hook evidence (`HookTargetEvidenceProbe`) + PresentMon frame type |
| GPU/CPU usage, power, temperature, clocks, VRAM, RAM, per-core load | `Service.Monitoring` |
| Thermal throttle flags | Monitoring: Intel package/ring throttle bits, AMD PROCHOT, NVIDIA perf-cap reason (thermal), AMD/Intel GPU equivalents - **gap, verify per vendor in O2** |
| Device names | `SystemInfo`; user-overridable short names ("R9 9950X3D") |
| Timer, capture state, run n/m | `CaptureOrchestrator` |
| 12VHPWR per-pin current | only via vendor-specific sensors on a few cards, or PMD/Benchlab totals - **out of scope for 2.0**, module slot reserved |

## 5. OSD core gap analysis

Current core (`CapFrameX.OSD/src/core`, verified 2026-09-20): widgets `panel` (vertical stack,
rounded background), `row`, `text`, `metric` (thresholds good/warn/bad), `chart` (raw-D3D11
polyline, series `frametimes`/`displaytimes`), `gauge` (arc), `icon` (glyph from an **installed**
icon font), `spacer`; theme with panel/text/accent/good/warn/bad colours, one font family, pad, gap,
radius; anchor + margins + scale; per-frame `Animator`; preview into a child HWND
(`cfx_osd_preview_*`); two scene sources - JSON template with keyed metrics, and the entry list
used by CapFrameX today.

| # | Needed for the tile design | Gap | Work |
|---|---|---|---|
| G1 | two-column tile grid, tiles spanning columns, fixed gaps, square corners | `panel` is a vertical stack only | new `grid` container: columns, per-child `colSpan`, `gap`, equal-height rows; `panel` gets `radius`, `padding`, `background` overrides (radius 0) |
| G2 | horizontal composition inside a tile (LOW \| AVG, icon + value + unit) | `row` exists but is tied to the label/value column model | new `hstack` with alignment + `divider` widget (vertical/horizontal rule, accent) |
| G3 | hero number with small baseline-aligned unit and an indicator slot | `metric` renders label + value in one style | `metric` options: `valueSize`, `unitSize`, `labelPosition: none/below/left`, `indicatorKey` |
| G4 | VRAM/RAM bars | none | `bar` widget: value key, max key or constant, track alpha, height |
| G5 | per-core bar chart with dynamic bar count | none | `barchart` widget: indexed key family (`cpuCoreLoad[i]`), count from a metric, optional grouping gaps |
| G6 | ring gauge and needle speed gauge | `gauge` draws one arc style | `gauge.style: ring / needle`, `min`/`max` (user thresholds for clock gauges), stroke width |
| G7 | pill with the current value on the frametime graph; spike bar; stutter flash | `chart` has title/unit only | `chart` options: `valuePill`, `spikeThresholdMs` (default 66.66), `stutterFactor` (default 2.0, sliding average) -> flash colour via `Animator`; fixed `min`/`max` already exist |
| G8 | FG-aware series switch | series is static per widget | `series: auto` - `displaytimes` while metric `frameGenActive` = 1, else `frametimes` |
| G9 | state-driven text/icon/colour (throttle text, fire icon, blinking FG icon, n/a rendering) | only numeric thresholds on `metric` | small declarative `states` list on any widget: `{ when: { key, op, value }, set: { text, glyph, color, blink } }`; first match wins. No expression language |
| G10 | bundled fonts (text + icon font) that also work inside an injected game process | fonts must be installed system-wide | DirectWrite custom font collection from files/memory next to the DLL; the CPU text raster path (`CpuTextRaster`) must use the same collection. Icon set: own vector glyphs compiled into `cfx-osd-icons.ttf` |
| G11 | one-value recolouring, optional hue animation | accent exists; tracks/dim variants and hue cycling do not | theme: `accent`, `onTile`, `tile`, `trackAlpha`; derived colours computed in the core; `accentCycleSeconds` (0 = off) through the `Animator` |
| G12 | text with placeholders (`{gpuName}`, banner text) | `text` is static; `set_metric_text` exists | `text.key` binding to a text metric |
| G13 | timer formatting | none | `metric.format: "time"` |
| G14 | template versioning | `"version": 1` | templates of this plan are `"version": 2`; v1 and the entry-list scene keep working unchanged |
| G15 | preview inside the Angular/CEF UI | preview needs a parent HWND (built for WPF `HwndHost`) | **done 2026-12-18**: the core's windowless preview, on both platforms, through the service (6.2, OSD plan section 6) |

Rules for the core work: no per-frame allocations in the new widgets, bars/gauges are Direct2D
geometry (not sprites), the dense line chart stays on the raw-D3D11 layer, and every new widget
works in all three delivery paths - the in-game hook has no guaranteed Direct2D path in every
route, so each widget needs the same fallback treatment the existing ones have (check
`hook_poc/README.md` before designing G4-G6).

### 5.1 Template sketch (version 2)
```json
{
  "version": 2,
  "anchor": "top_left", "marginX": 24, "marginY": 24, "scale": "auto",
  "theme": { "tile": "#0A0A0AE0", "onTile": "#E2E2E2FF", "accent": "#3DA9FCFF",
             "trackAlpha": 0.2, "fontFamily": "CX Condensed", "iconFont": "cfx-osd-icons",
             "gap": 8, "pad": 14, "radius": 0 },
  "root": { "type": "grid", "columns": 2, "children": [
    { "type": "panel", "underline": "accent", "children": [
      { "type": "text", "key": "gpuName", "size": 34,
        "states": [ { "when": { "key": "gpuThrottle", "op": "==", "value": 1 },
                      "set": { "text": "GPU THROTTLE", "color": "bad", "blink": true } } ] } ] },
    { "type": "panel", "children": [
      { "type": "metric", "key": "fps", "valueSize": 96, "unit": "FPS", "unitSize": 28,
        "color": "accent", "labelPosition": "none", "indicatorKey": "frameGenActive" },
      { "type": "hstack", "children": [
        { "type": "metric", "key": "fps1pctLow", "label": "LOW", "labelPosition": "below" },
        { "type": "divider" },
        { "type": "metric", "key": "fpsAvg", "label": "AVG", "labelPosition": "below" } ] } ] },
    { "type": "panel", "children": [
      { "type": "chart", "series": "auto", "min": 0, "max": 50, "valuePill": true,
        "spikeThresholdMs": 66.66, "stutterFactor": 2.0 },
      { "type": "text", "text": "FRAMETIME", "color": "accent" } ] },
    { "type": "panel", "children": [
      { "type": "bar", "key": "vramUsed", "maxKey": "vramTotal" } ] },
    { "type": "panel", "children": [
      { "type": "barchart", "keyFamily": "cpuCoreLoad", "countKey": "cpuCoreCount" } ] },
    { "type": "panel", "colSpan": 2, "children": [ { "type": "text", "key": "bannerText", "size": 44 } ] }
  ] }
}
```

## 6. Editor in the Angular UI (rail item "Overlay")

### 6.1 Layout - follows the central UI mockup

**First slice, built on 2026-12-19** (`CapFrameX.UI/src/app/features/overlay`). It manages designs and does not edit them:

- **Context list**: "My overlays" and "Shipped designs", each with a picture of its upper part, drawn by the service when the
  row comes into sight; search, import of a design file, a menu per design (show, copy, rename, export, delete). The picture is the
  head of the design and not the whole: shrunk to the height of a row, the 34 shipped designs look alike.
- **Workspace**: what became of the overlay (state, game, delivery path, the size of its picture, the service's reason), "Show in
  game" / "Hide in game" / "Switch off", and the live preview: sample readings that move, ten pictures a second at most, with the
  stress readings, a pause and three backdrops. The design that is looked at and the one that is active need not be the same.
- **Size and position** (below), with a small screen that shows the design at its place and in its size for 1080p, 1440p, 4K or
  the game's own resolution; "Hide while capturing"; and the active design's keys nothing on this PC reads.
- A machine without an overlay opens the view all the same: designs, preview and options do not need one, and it says why there is none.
- The compact window of the Overlay mode has the list and the switches, without the preview (the layout F11 is still to be drawn).

- **Where it is drawn** (W9.6, W9.7): in the game, in a window above it, by RTSS, or not at all, with the display for the window. The service says what there is on this PC
  (`GET /api/overlay/ways`), so Linux offers no window, and RTSS is offered where it is installed. By RTSS a design is rows of text, and so are the preview and the small screen; the list goes on showing the designs.

**Left out, and open:** classic rows, hotkeys, the overlay's language.

**The owner's decision on 2026-12-19: "Voller Kachel-Editor wie in 1.9"**, a full tile editor like 1.9's. Section 6.4 plans it. The
text that follows here was written for five presets with a few switches each and no longer says what is built.

**Size and position are settings, not part of a design** (`overlay` in `/api/settings`: `zoomPercent` 50 to 200,
`scaleWithResolution`, `anchor`, `marginX`, `marginY` 0 to 2000). 1.9 does the same, and its import refuses a design that names
another corner or other margins than its editor writes. The service read them from the design until then, so every design sat at
24, 24; now they start at 1.9's 30, 30. A change reaches the overlay in the game at once.

The plan as it was written before:

- **Context list**: presets ("Shipped") and the user's profiles ("My overlays"); card = name +
  small static thumbnail. Profile slots 0/1/2 of the legacy app map onto three pinned profiles so
  the existing profile hotkeys keep working.
- **Workspace**: `cx-page-header` (profile name, Duplicate / Export / Import), chips (active
  delivery path: hook-free / in-game hook / Vulkan layer, target process), tabs:
  **Design** (preview + accent picker + scale + position/anchor + banner text + short device
  names), **Modules** (toggle, reorder via CDK drag-drop, per-module options such as chart range,
  gauge min/max, temperature threshold), **Behaviour** (hotkeys, show only while capturing, refresh
  rate, delivery-path preferences), **Classic** (the legacy entry list for `CX Classic`).
- Edits apply live to a running overlay (debounced) and are saved explicitly (Save / Revert) -
  same dirty-state model as comparison sets.

### 6.2 Preview
The existing preview renders into a child HWND. Options:

| Option | Assessment |
|---|---|
| **A. Offscreen render in the core -> PNG/BGRA over the service** (new C API next to `cfx_osd_preview_*`) | **Recommended.** Pixel-identical to the real overlay, works in a browser under `ng serve`, no window-embedding problems in CEF. 10-15 Hz is enough for an editor. |
| B. Native child HWND placed over a placeholder rectangle in the CEF host | pixel-identical and 60 Hz, but fragile (z-order, scrolling, DPI, popups over it) and unavailable in browser development |
| C. HTML/CSS twin renderer | fast to build, but a second renderer drifts from the real one - rejected as the editor preview; it is fine for the O1 *design mockups* |

API: `POST /api/overlay/preview` (template JSON, size, background: checkerboard / dark / light /
sample screenshot) -> `image/png`; synthetic metrics with a "stress" toggle (throttle, stutter, FG
on) so every state of 1.3 can be seen without provoking it in a game.

**Built on 2026-12-18** (OSD plan, section 6):

```
POST /api/overlay/preview          { profileId | design, zoomPercent?, width?, height?, margin?,
                                     background?, stress?, time?, live?, values? } -> image/png
POST /api/overlay/preview/layout   the same body   -> { width, height, scale, panel, tiles[], problem? }
```

- The picture is transparent, so the page puts it on whatever it likes, dark, light or a screenshot;
  `background: "checkerboard"` is 1.9's.
- Without a size it is as large as the design; a width alone makes a thumbnail of the context list.
- `time` in seconds moves the sample readings: an editor that passes growing ones has a preview that moves. `values` replaces
  readings by key.
- `live` shows what this PC reads now in their place (section 6.4).
- `fullWidth` and `edge` of the layout say whether the design spans the game's picture and at which edge. The picture itself is drawn at
  the width the design was made at.
- `tiles` are the entries of `root.children`, so the page finds the tile under the pointer. The layout
  changes with the design and the size, not with the readings: one request per edit is enough.
- It needs no overlay on the machine, only the capability `overlay.preview`.

### 6.3 Service API
```
GET            /api/overlay/profiles            the user's profiles, without their designs
GET            /api/overlay/profiles/{id}       one with its design
POST           /api/overlay/profiles            { name?, design, fit? } or { name?, copyOf }
POST           /api/overlay/import              { design }: what fitting it to this PC comes to; saves nothing
PATCH/DELETE   /api/overlay/profiles/{id}       { name?, design?, expectedRevision? }
GET            /api/overlay/presets             shipped templates (read-only)
POST           /api/overlay/preview[/layout]    see 6.2
GET            /api/overlay/state               delivery path, target pid, hook status, last error
POST           /api/overlay/active              { profileId, visible }   a profile or a preset
SSE            overlay.stateChanged, overlay.profilesChanged
```
**Built on 2026-12-18** (OSD plan 4.3): `presets`, `state`, `active` and the event, over the shipped
designs of 1.9 (`overlay-templates`), with the Linux implementation of the port; an empty `profileId`
ends the overlay. The same day **the profiles** (`OverlayProfiles`), and the active design with its visibility
outlives the service (`OverlaySelection.json`), and **the preview** (6.2).

Endpoints, profile model (`OverlayProfiles` in `Service.Application`) and the preview endpoint live
in `CapFrameX.Service.Shared`; applying a profile goes through the `IOverlayBackend` port, implemented
in `CapFrameX.Service.Windows` and `CapFrameX.Service.Linux`.

Profiles are stored as files next to the legacy overlay configuration
(`%appdata%\CapFrameX\Configuration\`, portable mode respected), not in SQLite - users share and
back them up as files: `OverlayProfiles/<id>.json`, one for each. A file copied into the folder is a profile.

**A file is a whole design in 1.9's format and nothing else.** This plan wanted overrides against a preset,
so that preset updates reach existing profiles. 1.9 has saved whole designs since, its importer refuses a file with any
member it would not write itself, and the owner wants both versions to understand each other's designs. What
it costs: an improved preset does not reach a profile that was copied from it.

**Compatibility with 1.9 (the owner, 2026-12-18):** 1.9's profiles are not taken over for now, but a design in 1.9's
format works in 2.0 as it is, and 2.0 keeps 1.9's names for the readings (OSD plan 4.3).

### 6.4 The tile editor

1.9's designer is the reference. "Like 1.9" is measured by the table at the end of this section.

**Where the editing model lives: in one place, for both programs.** 1.9's rules are about 3,500 lines in the OSD repository's
`CapFrameX.OSD.Controls`: the document with its validation, layout, binding and exact export (`OsdDesignDocument`), the snapping rules
(`OsdTileSnapping`), and the state of the editor (`OsdEditorState`), which holds what an edit sets off: a bar that gets thicker grows its
tile, a run history moves the tiles below it, a tile of another kind drops what only the old kind had. The assembly is WPF, these files
are not: they use `Rect`, `Point`, `Size` and a picture's size from it. So the same files are compiled a second time:

- **`CapFrameX.OSD.Design`** (OSD repository, `CapFrameX.OSD.Shared/src`, `net11.0`) links them and brings the few WPF types itself. The
  Controls project and 1.9's binaries do not change. Tried on 2026-12-19 before this was written: it compiles without a change to
  a rule.
- **`CapFrameX.Service.OverlayEditor`** (`CapFrameX.Service.Shared/src`) is new code around it: editing sessions, operations, undo. It
  implements a port of `Service.Application`, so nothing else knows the library.

| Alternative | Why not |
|---|---|
| The rules again in TypeScript, the browser writes the design | two editors that drift; 1.9's import compares every number, and its rules change with every release |
| The rules again in this repository | the same drift, and the source is private: publishing it is another decision |
| 1.9's MCP contract as it is: a tile document and a list of operations, no state between two calls | made for a program that sends a few edits. It knows no selection, no undo and no gesture, works on the document below the editor's state, and a design with pictures is up to 1 MB in both directions at every edit. Its **names** for fields and operations are taken over, and 2.0's MCP server can use the same sessions later |

**What the browser does and what the service does.** The browser is the window, the service is the editor.

| Browser | Service |
|---|---|
| draws the picture, outlines, handles, grid and guides; knows the pointer, the keyboard, the selection and the level being edited | holds the document and applies edits with 1.9's rules; undo and redo; whether there is something to save |
| asks while dragging where the tile would land, and shows the answer | answers with the frame and the guides (`OsdTileSnapping`); the drop sends back that frame, so a tile lands where its outline was |
| shows fields by what the service says about a tile | says which fields a kind has, its limits, its colours and their defaults |
| | saves the profile, which an active overlay then shows |

Asking the service at every move of the pointer is a local request of a few milliseconds, one at a time, the newest position next. The
alternative is a second copy of the snapping rules in TypeScript.

**An editing session** belongs to one profile of the user's. It lives in the service, so it survives a reload of the page and a look at
another view; opening the profile again joins it. It ends with "Save and close" or "Discard". A shipped design is copied first.

```
GET    /api/overlay/editor                                                       -> which designs are being edited, and which have unsaved edits
POST   /api/overlay/editor                  { profileId }                        -> the session as it stands
GET    /api/overlay/editor/{id}                                                  -> the same
POST   /api/overlay/editor/{id}/edit        { revision, operations[], continues? } -> the session after it, or why not (nothing changed)
POST   /api/overlay/editor/{id}/undo, /redo { revision }
POST   /api/overlay/editor/{id}/snap        { path or paths, gesture, frame, tolerance, free, copy, parent? } -> { frame, guides[] }
POST   /api/overlay/editor/{id}/save        { revision }                         -> the session, with nothing left to save
DELETE /api/overlay/editor/{id}                                                  discards what was not saved
POST   /api/overlay/preview[/layout]        { editorId, ... }                    the picture of the session's design
SSE    overlay.editorChanged                { id, revision }
GET    /api/overlay/sources                                                      -> what a tile can read, which of it this PC has, and its groups of cores
GET    /api/overlay/fonts                                                        -> the fonts a design can name on this PC
GET    /api/overlay/editor/templates                                             -> what a new design can begin with
GET    /api/overlay/editor/contents/{overlayId}                                  -> the tiles of a saved design, which an edit can add to another one
POST   /api/overlay/profiles                { name, template }                   a profile that begins with one; its preview: { templateId }
```

- A tile is named by its path (`2`, `2/0`), as in 1.9's tile document, and carries the fields of 1.9's tile metadata under their names.
  Pictures stay in the service; the page gets their size.
- Every edit names the revision it was made on. An edit on an older one is refused with the session as it is now: two windows may have
  the same design open.
- An edit is one undo step, whatever it consists of. `continues` adds to the last one (an arrow key held down). 50 steps, as in 1.9.
- A refused edit changes nothing, and says why in 1.9's words. Only the limits in them are rounded: 1.9 names them with what its check
  allows for the noise of sums ("between 0 and 290.0000001"). Where nothing is between them it says that there is no room.

**Compatibility.** What is saved is `OsdDesignDocument.ToJson()`, the same method 1.9's designer saves with. `DesignParity` in the OSD
repository (`CapFrameX.OSD.Windows/tests`) makes the same edits with both assemblies, the new one and 1.9's own, and compares the files byte
for byte after each. `FromJson` is its own check: it refuses a file that it would not write the same way.

The model writes the line ends of the platform and counts them towards its limit of 1 MB. 1.9 knows only those of Windows, so the service writes
them everywhere (`EditingSession.AsOnWindows`) and counts again: a design is the same file on both systems, and none is saved on Linux that 1.9
or a service on Windows finds too large.

**The library in the public repository** (the owner, 2026-12-19). The OSD sources are private, so the built `CapFrameX.OSD.Design.dll` lies in
`external/CapFrameX.OSD-prebuilt` and is taken where there is no checkout of them; nothing of 1.9 uses it. It has to be rebuilt after a
change of the model. With neither, the service has no editor and says so (`overlay.editor` in its capabilities).

**Nothing has to be downloaded.** 1.9 draws SVG files with SharpVectors, which needs WPF; the browser draws them itself and sends a PNG.

**The rules of the window.** About 300 lines of 1.9's rules are in the code of its window and not in its model: how far a design
grows with a tile that is moved past its edge, how small a tile gets, where a copy goes, what a nudge does at the edge. They are written again in
`EditingSession.Gestures.cs`, and what adding a line to a chart or fitting a design to its tiles does in `.Charts.cs` and `.Design.cs`.
`CapFrameX.EditorParity` (`CapFrameX.Service.Windows/tools`) does the same in 1.9's own window and in an editing
session and compares the designs after every step. Every slice extends it.

**What a tile shows.** The service says for every tile which fields it has as it is set up (`editable`), which colours it draws and what they
are without one of their own (`colors`), and what its reading is called. The page has a table of captions and controls, and no
rule of its own. A field that can be empty shows the renderer's default in grey.

**Readings.** `/api/overlay/sources` lists first the readings by their meaning ("GPU temperature", key `gpuTemp`), which fit any PC, then the
sensors of this PC one by one. What this PC has nothing for stays in the list, greyed. A tile is bound by the meaning where there is
one, so a design stays one for every PC; a single sensor is written the way 1.9 writes it (`sensor:` and the names, the runtime ID only for
twins), so 1.9 finds it again. **A sensor of this PC that such a meaning reads is written by the meaning when it is chosen (the owner, 2026-12-20)**: whoever
looks for "CPU Total", the name it has in 1.9, gets the CPU load that every PC has and not a design for this one. It is the import's rule, in the service, so it holds
for the list of a tile, its second reading, the palette, a reading dropped on a tile and the API alike; the list and the palette say it ("CPU Total - as CPU load, %").
With two graphics cards here a sensor of one stays that one's, since the meaning is of the card the game runs on.

**New tiles.** `addTile` and the gesture `add` of `/snap` take a tile that is not there yet: a kind, what it reads, a picture. What a new one
looks like is in the code of 1.9's window; it is written again in `EditingSession.Adding.cs` and compared with that window. A group of CPU
cores is written by its role (`role:cpu-loads|E`), as the shipped designs do, where 1.9's palette writes this PC's sensors.

**Several tiles** are edited as one step: an operation takes their paths, the one whose fields are shown last, and the session says in the same
order what is selected afterwards. 1.9 drags only the one under the pointer; here the pointer takes all that are selected, and the box around them
is what other tiles catch.

**Containers.** `moveTile` with a `parent` puts tiles into a container or out of theirs. While one is dragged over a container, `/snap` answers in
that container's units, so a tile is caught by the tiles in there, which 1.9 does not do. Whether a container scales what it holds is a choice of
the editor, as in 1.9, and goes with the edit (`keepContents`).

**Groups of readings.** How the bars of a group lie follows from several fields and the width of the tile, so the service says it as it is drawn
(`group.bars`). A group written by 1.9 names the sensors of one PC; it is shown as such, and gets the readings every PC has by choosing them.

**Tiles of another design** are copies of what was saved there last. `OsdDesignDocument.Merge` gives them the colours and the spacing they had there.
2.0 leaves their readings to their meaning, where 1.9 binds them to the PC.

**Charts.** A chart with several lines has its series and colours in them. The service says for every line what it can be beside the others (one
axis: all in milliseconds or all in FPS, and a threshold only beside a line of values), so the page offers nothing that is refused. The name of a line
nobody wrote follows the line. 1.9 does that too, but not for a counted frame rate, whose name it takes for a written one; its window also has no field for
the name, and this one has.

**The design itself** has a side of its own in the inspector: "Tile" and "Design". Choosing a tile brings its fields back. A design that is made smaller
than its tiles is refused with how far they reach, where 1.9 names the limits of a tile nobody touched.

**Fonts.** `/api/overlay/fonts` names what the overlay draws on this PC, which is a question to the renderer (`IOverlayFonts`): on Windows the families
DirectWrite finds, on Linux the five CapFrameX.OSD brings along. A list of the fonts installed on Linux would be wrong, since the renderer draws
its stand-in for Segoe UI for every other name. Four look alike on both and come first. Any other name can be typed.

**The pixel orbit** is a wish of the design, which the service follows since W9.6 (Windows service plan, 5.1) on the way 1.9 takes.

**Pictures** are made in the browser: a PNG or JPEG of at most 128 KB and 1024 pixels, 1.9's limits, from a PNG, JPEG or SVG file. The service only
takes the result.

**A design of another PC.** 1.9 saves the sensors of the PC a design was made on, by their names. `OverlayTransfer` finds what stands for them here, by
the rules of 1.9's import: a device for one of the same model, else a graphics card for one of the same maker and a processor for one of the same
maker, of several the one that reports most of what the design reads; a sensor for the one of the same name or, failing that, of the same meaning;
cores for cores of the same type. What is written then is 2.0's way: a reading that has a meaning by it, the others as a sensor of this PC, a
group of cores by its role, with the cores, names and hidden ones it came with. Three things follow that 1.9 does not have:

- A reading with a meaning is found on a card of another maker too: a design made beside a GeForce shows the load of a Radeon. 1.9 leaves it empty,
  since it would have to name a sensor there. What has no meaning stays empty, as in 1.9.
- With two graphics cards here such a reading is of the one the game runs on. Only a design that reads two cards of its PC keeps them apart, by name.
- A group of every core shows every core, also where the types of the two processors differ.

`POST /api/overlay/import` says before anything is saved what stands for what, and what stays empty and why; `fit` with the
new profile does it. The page asks only where there is something to say. "Import as it is" keeps the file, which then works again on the
PC it came from. A design without sensors of a PC is imported as the same text, whatever this PC is.

**Groups of cores are laid out where a design is shown (the owner, 2026-12-20).** "Es muss generisch bleiben, wenn das Profile allgemein funktioniert oder
zumindest Gruppen abbildet": a design says "the E-cores" (`role:cpu-loads|E`), and no file says how many this processor has. `OverlayShownDesigns` lays such
groups out with the model of 1.9's designer whenever a design is shown: in the game, in every preview and in the editor. So a shipped design fits any processor,
and one saved here shows right on the next PC without an import. Showing writes nothing; a profile that was opened and not edited keeps its text, also when it is saved.

- The cores a group has are those of 1.9 (`OverlayRuntimeSourceBinder`), and so is the picture: the group grows, and what lies below it moves down.
- **A group on a card stays in it.** 2.0's own designs draw their cards as pictures, which do not grow, and 1.9's rule has the bars hang out of them and the
  tiles below fall out of theirs. So where another tile lies behind a group of bars it keeps its frame: the bars get narrower, down to 3 units, then stand in more
  rows. No design 1.9 ships has such a group. A group of numbers and a heatmap on a card still grow as in 1.9.
- A core keeps its label and whether it is shown where there is one of the same name, as after an import in 1.9; numbered ones stay numbered; a type of core that is
  hidden as a whole stays hidden.
- Only a design with such groups waits for the sensors, and only the first time. In the game it is shown as it was saved until they are found.

**Unsaved edits outlive the service.** Every edit is written to `OverlayDrafts/<profile>.json` beside the profiles' folder, and the file goes
once they are saved or given up. The next service opens them under the session's id and revision before it answers the first question about the editor, so
a page that was open goes on where it was. The steps back are not kept. A profile that was changed while the service was away is not written over: saving
asks, as it does for a change in another window. A file in that folder that holds no edits, or none the editor opens, is renamed to `.damaged` and said once.

**The readings of this PC in the preview.** The preview has three kinds of readings: a sample, one of a PC under stress, and this PC. For the third
`OverlayLiveReadings` does what an overlay that is shown does - it leases the sensors of the design and no others, watches the processes and takes the frames
of the capture target - while pictures are asked for, and lets go a few seconds after the last one. The values change once per second, as in the
game; the charts take every frame. Nothing is made up: without a game everything that comes from frames is empty, and the page says so. It names the
game whose frames it shows, which comes in a header of the picture (`CapFrameX-Preview-Game`).

**Languages.** 2.0's interface is in English alone; its languages are planned for milestone M5 (UI plan). The editor's texts are in the same place
as the others, so it gets them there and not before. 1.9's catalogues have the designer's texts in six languages to begin with.

**Templates** are 1.9's gallery without the three that show its classic rows. 2.0 arranges one as 1.9 does and leaves its readings to their
meaning. Their groups of cores are laid out when the template is shown and when its design is opened, not in the new file.

#### Slices

| | Slice | The owner can |
|---|---|---|
| **E1**, done 2026-12-19 | **Arrange.** Sessions, undo, save; the list of tiles; select, move, resize, with grid, magnet and guides; arrow keys; typed position and size; order, duplicate, remove, lock, label; entering a container | rearrange any design: move, enlarge, remove tiles, and see it in the game after saving |
| **E2**, done 2026-12-19 | **Content and look.** The inspector of every single tile: reading, text, unit, decimals, range, number format, second reading, typography, colours with their defaults, copying a style; font and opacity of the design | show other readings, in other colours |
| **E3**, done 2026-12-19 | **Add.** The palette: widgets, the readings of this PC with search and filters, ready-made tiles, pictures and icons, dragged onto the design or appended; a new design, empty or from a template | build a design from nothing |
| **E4**, done 2026-12-19 | **Containers and groups.** Several selected tiles, making containers, trimming and scaling them; group tiles with their readings, members, labels, bars and heatmap; merging designs | change every design there is, down to the last tile |
| **E5**, done 2026-12-19 | **Charts, run history, the design itself.** Chart lines, thresholds, widths and grid lines; run history; size, scale, spacing, full width and edge, fit to content, flow designs, pixel orbit | everything 1.9's designer does |
| **E6**, done 2026-12-20 | **Fit to this PC, and what 1.9 has around it.** Mapping an imported design to this PC's hardware, the preview with the readings of this PC, unsaved edits that outlive the service. The editor's languages come with those of the interface | hand designs over between PCs |

Each slice ends with: its functions in the table below marked, the byte comparison with 1.9 extended to its operations, and a run against the
Linux service with the edited design in vkcube.

#### The functions of 1.9's designer

| Function | Slice |
|---|---|
| Open a profile, save it, discard edits, warning about unsaved ones | E1 |
| Undo and redo, 50 steps; a refused edit leaves the design as it was and says why | E1 |
| List of tiles in drawing order; forward, backward, drag within the list; duplicate; remove (also the Delete key); lock | E1 |
| Select in the preview and in the list; move with the pointer; handles for width and height; Escape cancels | E1 |
| Grid: cell size, snap to it, show it | E1 |
| Snap to other tiles, to the canvas, to equal distances and sizes, with guides; Alt places freely; "Snap to tiles" | E1 |
| Ctrl and drag duplicates | E1 |
| Containers: entering one and leaving it. In E1 and not with the others in E4, because most shipped designs are one container | E1 |
| Arrow keys by one unit, with Shift by one cell; a series is one undo step | E1 |
| Typed position and size | E1 |
| The canvas grows with a tile that is moved past its edge | E1 |
| Label of a tile; design name (with "Rename" in the overlay view) | E1 |
| Flow designs: moving a tile turns them into a canvas with the places the renderer measured | E1 |
| Kind of a tile, and what a change of kind keeps | E2 |
| Reading of a tile, with search; what is not available on this PC | E2 |
| Text, unit, decimals, range, label position, lines of a text reading, size of the value | E2 |
| Typography: label and unit size, alignment; padding and border | E2 |
| Multiplier, number format, second reading with separator, multiplier, decimals and unit | E2 |
| Gauge: arc, thickness, value; bar: direction, thickness, value | E2 |
| Icon and its size; fit and opacity of a picture | E2 |
| Tile style: the colours a kind draws, with the default as a hint; picker, reset, copy to tiles of the same kind | E2 |
| Font and tile opacity of the design | E2 |
| The fonts of this PC as a list; any other name can be typed | E5 |
| Palette of widgets; readings by category and device; groups of readings; drag or double click | E3 |
| A reading dropped on a tile binds it | E3 |
| Ready-made tiles: stutter charts, CapFrameX banner and logo, Ryzen badges | E3 |
| Import of a picture (PNG, JPEG, SVG), also by dropping a file | E3 |
| Template gallery; a new design | E3 |
| Several selected tiles: Ctrl and click; moving, removing, placing into a container. Beyond 1.9 they are also dragged together | E4 |
| Containers: make one of a selection, drop into and out of one, trim, resize without scaling the contents | E4 |
| Group tiles: display, columns, bar size, rows, core types, heatmap window, fit to content | E4 |
| Readings of a group: those of this PC, members on and off, refresh, labels, numbering, defaults | E4 |
| Merge another design, or a container of it | E4 |
| Chart: series, background, outline, labels, badge, grid lines, both line widths; lines and stutter thresholds, up to four | E5 |
| Run history: runs, result, deviation; the tiles below follow | E5 |
| Design: width and height, fit to content, scale, gap, padding, corner radius, columns of a flow design | E5 |
| Full width and its edge | E5 |
| Pixel orbit: the design's wish for it. Moving the overlay in the game is the service's work | E5, the wish; W9.6, the move |
| Import that maps the design to this PC's hardware, with what could not be mapped | E6 |
| Live telemetry in the preview | E6 |
| The designer's languages | M5, with the languages of 2.0's interface |
| The block of classic rows: 2.0 has no row profiles | kept as it is in a design that has one; editing it comes with the rows, not planned here |
| Help, the split panels' widths, window placement | the interface has its own |

## 7. Phases

| Phase | Scope | Acceptance |
|---|---|---|
| **O0** Legal + font | O0.1 contact TroyMetrics; O0.2 verify font license or pick replacement; icon glyph list | written answer filed in `dev-plans/`; font + license text in the repo |
| **O1** Design | static mockups of the five presets (4K and 1080p scale, three accents, all states of 1.3, n/a states); module spec sheet (sizes in design units, type scale, icon set) | review sign-off; contrast checks pass; mockups in `dev-plans/mockups/overlay/` |
| **O2** Core widgets (= OSD plan X6, written once against `Canvas` for both platforms) | G1-G14 in `CapFrameX.OSD/shared/core`; demo host shows `CX Benchmark` on synthetic metrics; v1 templates and entry-list scenes render unchanged | golden-image tests per widget; frame cost of `CX Benchmark` in the hook-free path within the current budget (measure before/after, log in the OSD repo); all three delivery paths verified in one D3D11, one D3D12 (FG on/off) and one Vulkan title |
| **O3** Data + service | metric keys of 4.3 published by the service; throttle flags per vendor; profile storage + API (6.3); offscreen preview (G15, option A) | `CX Benchmark` live in a game with real data; unavailable sensors show the n/a state |
| **O4** Editor | Overlay view per 6.1 (**done 2026-12-19**: designs, preview, what is shown in the game, size and position) and the tile editor of 6.4 in the slices E1 to E6 | every function of 1.9's designer in the table of 6.4 is there or named as left out; every design saved is one 1.9 imports and exports unchanged; keyboard-only operable; an edit shows in the preview within 200 ms |
| **O5** Migration + polish | legacy `OverlayEntryConfiguration_*.json` -> `CX Classic` profiles; auto-scale by resolution; docs; optional hue cycle | existing users see their overlay unchanged after upgrade; round-trip without data loss |

O1 can start immediately and in parallel with UI milestones M0/M1. O2 can start after the 1.9.1
merge and O1 sign-off; it is independent of the Angular work. O3/O4 land with UI milestone M3.

## 8. Risks

| Risk | Mitigation |
|---|---|
| Design too close to an unlicensed work | O0.1 first; own artwork; CapFrameX names; keep the correspondence |
| New widgets behave differently in the in-game routes (D3D12 generic route, Vulkan layer) than in the hook-free window | every widget verified in all three paths in O2, not at the end |
| Richer overlay costs frame time inside the game | geometry cached per layout, redraw only on value change at sensor cadence, chart stays on the raw-D3D11 layer; measure in O2 |
| Custom font loading inside foreign processes (sandboxed/anti-cheat titles) | load from memory, no system font installation, fall back to Segoe UI + built-in glyph geometry |
| Throttle/FG detection differs per vendor | capability per signal; module shows n/a instead of guessing |
| Preview drifts from reality | single renderer (6.2 option A) |

## 9. Linux

Superseded approach: an earlier revision of this section planned a separate ImGui renderer inside
the old `capframex-linux` capture layer. **Requirement 2026-09-20:** the `CapFrameX.OSD` code,
above all its Vulkan layer, is reused for Linux. Details in
`CapFrameX_2.0_OSD_CrossPlatform_DevPlan.md`; what it means for this plan:

- **One renderer code base.** Scene model, widgets, layout, JSON templates, animation and the
  Vulkan compositor are shared between Windows and Linux (`CapFrameX.OSD.Shared` of the OSD
  repository). As of 2026-12-18 that holds for all of it, the feed's logic included. Linux differs in
  two places: the 2D rasteriser behind `Canvas` (a CPU canvas on FreeType instead of Direct2D) and
  the transport of the feed (the daemon instead of named mappings).
- **The gap list of section 5 is implemented once**, against `Canvas`, in the shared core - phase O2
  of this plan is phase X6 of the OSD plan and delivers the widgets to both platforms at the same
  time. There is no O2-L.
- **Same templates, presets, metric keys, profiles** on both platforms. The shipped designs name
  Bahnschrift and Segoe fonts, which Linux lacks and which cannot be shipped with it; the layer
  embeds substitutes that keep their layout (OSD plan 4.1). Profiles are file-compatible and live
  under `$XDG_CONFIG_HOME/capframex/` on Linux.
- **Same preview.** The offscreen preview of 6.2 (option A) is built on the core's CPU frame
  producer and therefore works identically on Linux; no platform-specific preview capability.
- **Delivery paths on Linux:** the Vulkan layer only - which, through Proton, also covers D3D9-12
  titles (their Vulkan calls reach the Linux loader). No hook-free desktop window and no OpenGL
  path in 2.0.
- Modules whose data source does not exist on a platform render their n/a state or are removed by
  the editor based on capabilities (no PC-latency module on Linux; throttle text only where the
  telemetry validation finds a signal).
- `capframex-linux/OVERLAY_DEV_PLAN.md` is obsolete and is archived with the Avalonia removal.

Remaining platform risk: text metrics differ slightly between Direct2D and the portable rasteriser.
Layout always uses the metrics of the active backend and only bundled fonts, and the golden-image
tolerance is fixed in OSD phase X1.
