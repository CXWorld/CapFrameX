# CapFrameX.OSD on Windows and Linux - Development Plan

Last updated: 2026-12-18

> **Requirement (2026-09-20):** the code of `CapFrameX.OSD` is carried over into 2.0 as far as
> possible. In particular the **Vulkan layer** work (composite pipeline, swap-chain/queue handling,
> HDR formats, the compatibility and activation fixes) must be **reused for the Linux version**.
>
> **Decision (the owner, 2026-12-18):** the repository `CXWorld/CapFrameX.OSD` (local:
> `..\CapFrameX.OSD`) is split on its branch `release/2.0.0` into three top-level folders,
> `CapFrameX.OSD.Shared`, `CapFrameX.OSD.Windows` and `CapFrameX.OSD.Linux`, as the service is
> split in this repository. Section 2 describes the split as it was made that day.
>
> **Frame source (requirement 2026-12-16):** on Linux the frame times come from the capture layer
> and the daemon in `CapFrameX.Service.Linux/native/`. This plan no longer moves the capture into
> the OSD layer (section 5).
>
> This plan replaces the Linux approach of the overlay plan (its section 9 once assumed an ImGui
> renderer inside the old capture layer). What was measured is in section 1.2; everything else is
> a plan.

## 1. What can be reused

### 1.1 Three layers, three answers

Surveyed again on `main` of 2026-12-18 (`b3587b1`). The first survey (2026-09-20, `4e362b1`) is
104 commits old: the core grew by 7,861 lines since, `Widget.cpp` from 626 to 1,907 lines.

| Layer | Files (lines) | Platform coupling | Verdict |
|---|---|---|---|
| **Compositor and loader chaining** | `vk_compositor.cpp` (1,757), `layer.cpp` (481), `vk_layer_priv.h`, five shaders, `cpu_chart_store` (222), `present_result_log.h` | Vulkan only. Win32 came in through eight calls (`GetTickCount64`, `GetCurrentThreadId`, the window for the HDR white level, the debug switches) | **shared as it is.** Runs on Linux, measured (1.2) |
| **Feed** | `osd_feed.cpp` (655) and what it uses from `hook_poc`: metrics, design, placement and frame time blocks, frame ring, arbiter, present statistics (about 2,000 lines) | the logic is neutral; the transport is named Windows mappings, QPC and a mutex shared with the DXGI hook | **logic reusable, transport not.** Linux has a socket and a daemon already (4.2) |
| **Scene renderer (core)** | `Widget` (2,604), `OsdInstance` (3,356), `Config` (811), `Scene`, `ClassicRows`, `ScrollChart`, `Renderer` (641), `CpuTextRaster` (182), `TextRendering.h` | layout and scene model are neutral, every draw is Direct2D, DirectWrite or WIC | **the work that remains** (4.1) |
| Pure logic of the core | `ChartGeometry.h` (the chart line raster), `ReplayBuffer.h`, `RenderPacing.h`, `CountedFramerate.h`, `StutterThreshold.h`, `DirtyRects.h`, `Diagnostics.h`, `LayoutScale.h`, `TileSignature.h`, `Animator` | none | **shared as it is**; their tests pass under GCC |
| Windows renderers and hosts | `GraphicsDevice`, `OverlayWindow`, `ChartLayer` (D3D11), `MpoDiag`, `PreviewInstance`, `ColorManagement`; `hook_poc` (DXGI hook, MinHook, frame generation routing); the frame generation observers of the layer (`fg_telemetry_host`); `CapFrameX.OSD.Interop`, `.Controls`, `.Editor.Demo` | D3D11, DXGI, DirectComposition, HWND, Windows libraries, WPF | **Windows only** |

Where the first survey was too optimistic:
- It called the core portable "through the `Renderer` class". Today `Widget.cpp` holds 62 lines with
  Direct2D or DirectWrite names; 14 of them call the render target directly (clips, a transform),
  past `Renderer`. `Renderer`'s own interface carries `DWRITE_FONT_WEIGHT` and hands out the
  `ID2D1RenderTarget`.
- `Config.cpp` does more than convert strings: it decodes a design's images through WIC and asks
  DirectWrite whether a font exists.
- The designs are bound to Windows fonts: of the 35 files in `overlay-templates`, 25 name
  Bahnschrift, 7 Segoe UI, 6 Segoe MDL2 Assets (icons), one each Yu Gothic UI and Microsoft YaHei
  UI. None of them exists on Linux, and none may be redistributed. 25 designs carry images.

Under **Proton** a game is a Windows program, but its Vulkan calls (DXVK, VKD3D-Proton, native)
leave Wine through `winevulkan` into the Linux loader. The layer that sees them is the Linux layer:
one Linux build serves native and Direct3D titles. Measured, see below.

### 1.2 Measured on Linux (2026-12-18)

The Windows layer's `vk_compositor.cpp`, `layer.cpp`, `cpu_chart_store.cpp` and shaders, built for
Linux with a stand-in feed: a test panel and one scrolling chart delivered through `osd_feed.h`, the
interface the real feed uses. Machine: ThinkPad P16, Pop!_OS 24.04, kernel 7.2, Intel UHD 770 (Mesa
26.1) and RTX A2000 (NVIDIA 595). First as a probe outside any repository, then again from the
split repository (section 2), with the same results.

| | Result |
|---|---|
| Source changes for the probe | `vk_compositor.cpp` none; `layer.cpp` 19 lines (the debug switches), `vk_layer_priv.h` 1, `osd_c_api.h` 3 |
| Build | GCC 13 against the distribution's Vulkan headers (1.3.280), no error; the library exports `vkNegotiateLoaderLayerInterfaceVersion` alone, needs libc and libm alone (C++ runtime linked in), 1.2 MB stripped |
| vkcube, 10 cases: both GPUs, Wayland (`R16G16B16A16_SFLOAT`) and X11 (`B8G8R8A8_UNORM`), graphics and compute route, soft hide and show, a clean exit | every present the feed asked for composited, none failed (301 to 954 presents per case); the panel read back from the presented image in six cases: position, the four opaque colours, 50 % white and the panel's 80 % background exact to the value |
| A Windows game through Proton (The Last Caretaker, Unreal, 3840x2400, NVIDIA, a device with 6 queue families, swap chain usage patched from 0x12 to 0x13) | 2,047 and 2,586 presents composited in two runs, none failed; panel visible in the read-back frame; resources released when the game closed |
| The capture layer in the same process | loaded in every run, nearer to the application than the overlay layer; in the game 194 of 194 and 190 of 190 frames reached the daemon |
| Cost, vkcube unthrottled, two rounds | NVIDIA: 1,235 FPS without the layer, 1,236 dormant, 1,186 to 1,201 compositing (25 to 35 us per frame), 1,169 on the compute route. Intel: 6,106 without, 6,082 dormant, 3,482 to 3,493 compositing (about 120 us per frame), 3,088 to 3,099 compute |
| Shared logic under GCC | `replay_buffer`, `chart_geometry`, `hook_free_pacing`, `cpu_chart_store`, `vulkan_present_result_log` pass |

Not measured: AMD (RADV), an HDR swap chain, gamescope, Flatpak, MangoHud drawing at the same
time, a 32-bit build (the machine has no `g++-multilib`), the CPU cost of the real scene renderer
(the stand-in's producer is not it).

## 2. The split (made 2026-12-18 on `release/2.0.0` of `CapFrameX.OSD`)

One repository, three folders. A fork into two repositories would duplicate exactly the files
whose fixes were expensive (`vk_compositor.cpp`, the loader chaining, the compatibility logic).

```
CapFrameX.OSD/                              the repository
|-- CapFrameX.OSD.Shared/native/            no operating system header; builds with MSVC and GCC
|   |-- include/cfx/osd/osd_c_api.h         the public C ABI
|   |-- core/                               CoreTypes.h (Color, PointF, SizeF, RectF), OutputColorSpace.h,
|   |                                       ChartGeometry.h, ReplayBuffer.h, RenderPacing.h, CountedFramerate.h,
|   |                                       StutterThreshold.h, DirtyRects.h, Diagnostics.h, LayoutScale.h,
|   |                                       TileSignature.h, Animator
|   |-- ingame/                             what the in-game hosts share: cpu_chart_store, and the interfaces
|   |                                       present_stats.h and renderer_arbiter.h
|   |-- vk_layer/                           layer.cpp, vk_compositor.cpp, vk_layer_priv.h, osd_feed.h,
|   |                                       vk_compatibility.h + vk_compatibility_policy.cpp, present_result_log.h,
|   |                                       platform.h and layer_log.h (the platform seam, 4.2), shaders/
|   |-- tests/                              replay_buffer, chart_geometry, hook_free_pacing
|   |-- templates/, third_party/nlohmann/
|   `-- CMakeLists.txt                      the tests of the shared code; both platform builds add it
|-- CapFrameX.OSD.Windows/
|   |-- native/                             the former CapFrameX.OSD folder: CMakeLists.txt (core DLL and its
|   |                                       test apps), src/core (the Direct2D core), apps/, hook_poc/, vk_layer/
|   |                                       (osd_feed.cpp, platform_win32.cpp, the channel to CapFrameX, the frame
|   |                                       generation observers, manifest, test host), third_party/minhook, cmake/
|   |-- src/                                CapFrameX.OSD.Interop, .Controls, .Editor.Demo (WPF)
|   `-- CapFrameX.OSD.Windows.sln
|-- CapFrameX.OSD.Linux/native/
|   |-- CMakeLists.txt                      libcfx_osd_vklayer.so, its manifest, the shared tests
|   |-- vk_layer/                           platform_linux.cpp, arbiter_linux.cpp, present_stats_linux.cpp,
|   |                                       compatibility_linux.cpp, test_pattern_feed.cpp, exports.map
|   `-- tools/                              check-exports.sh, check-panel.py
`-- Documentation/, dev plans/, CLAUDE.md, README.md
```

Rules:
- **`CapFrameX.OSD.Shared` includes no `<windows.h>`, no POSIX header and no Direct2D.** A file
  moves there only once it compiles on both platforms; until the core has a canvas (4.1) its
  drawing files stay in `CapFrameX.OSD.Windows`. On Windows the layer's translation units still
  see `windows.h`, through Vulkan's platform switch.
- The shared sources are compiled by the platform builds, which list them by path: a layer and a
  hook are one self-contained library each, with the C++ runtime linked in.
- **The Windows binaries must stay equivalent in behaviour.** They are production code of 1.9 and
  the most compatibility-sensitive code CapFrameX ships. The split moved files and replaced eight
  Win32 calls of the layer by the functions of `platform.h`, whose Windows side
  (`platform_win32.cpp`) holds the code that stood inline before.
- `main` and the 1.9 line keep the layout before the split. The build files of this repository
  (`source/Directory.Build.props`) find either one: with `CapFrameX.OSD.Windows\src` present the
  managed projects, the native tree and the shared sources are taken from the split folders.
  The scripts of `CapFrameX.Test` (19 of its `tools\*.ps1`) still name the paths before the split.
- The prebuilt folder (`external/CapFrameX.OSD-prebuilt/`) gains a `linux/` subtree (the layer for
  x86_64 and i386, manifests) once the Linux layer draws real scenes. `CapFrameX.Service.Linux`
  consumes it through `IOverlayBackend`, as the Windows service does.

State after the split (2026-12-18; details in the development log's entry of that day):
- Windows: core, hook and layer build from the new folders without a warning, hook and layer for
  x64 and x86. Tests: hook 38 of 38 and layer 12 of 12 on either architecture; core 18 of 19 under
  CTest, where `design` exceeds its limit of 30 s on the development laptop (34.7 s; the build of
  `main` takes 33.8 s there) and ends by itself with 707 checks and no failure. The rebuilt layer
  draws its demo overlay with the real core in `cfx_vk_host`. The managed projects build; the
  editor demo's `--verify` and `--verify-native` pass (1,823 and 1,244 checks).
- Linux: `cmake -S CapFrameX.OSD.Linux/native` builds the layer and runs six tests (the five of
  the shared code and `vulkan_layer_exports`); the ten vkcube cases of 1.2 pass with it.
- This repository builds `CapFrameX.OSD.Integration` against the split checkout and stages the
  binaries of the new build trees.
- Nothing of it is committed yet, and no game ran with the Windows binaries of the new folders.

## 3. What is reused, what is Windows-only, what is new

| | Windows | Linux |
|---|---|---|
| Vulkan layer: loader chaining, compositor, shaders, route policy | shared | shared (runs) |
| Pure logic of the core: chart raster, replay, pacing, dirty rectangles | shared | shared (tests pass) |
| Scene model, widgets, layout, JSON templates | Windows folder until the canvas exists, then shared | through the canvas (**new**, 4.1) |
| 2D rasteriser | Direct2D/DirectWrite/WIC (unchanged) | portable CPU rasteriser (**new**, 4.1) |
| Feed logic (entry set, sequence gate, graph source) | Windows folder until the transport is behind an interface | the same logic on a Linux transport (**new**, 4.2) |
| Transport and synchronisation | named file mappings (unchanged) | the daemon's socket (**new**, 4.2) |
| Present capture | PresentMon | the capture layer and the daemon of `CapFrameX.Service.Linux` (section 5) |
| Frame generation and upscaler observers | hook and layer (MinHook on the vendors' libraries) | none: under Proton those libraries run inside Wine (open, section 8) |
| Hook-free desktop overlay window | yes | no equivalent planned - Wayland offers no portable always-on-top overlay surface; gamescope is examined in X5 |
| DXGI hook (D3D11/D3D12) | yes | not needed - DXVK/VKD3D-Proton titles arrive as Vulkan |
| OpenGL titles | not covered | not covered in 2.0 |
| Editor preview | 2.0: off screen through the CPU frame producer | the same path once the canvas exists (section 6) |
| Managed interop / WPF controls | 1.9 editor | none - the Angular editor talks to the service |

## 4. The two porting seams

### 4.1 Canvas: a portable rasteriser behind `Renderer`

What a backend has to provide, read from `Renderer.cpp` and the places that go past it:
- filled and stroked rectangles and rounded rectangles, lines, an ellipse stroke, an arc as a path
  with round caps; axis-aligned clips (aliased and antialiased), one opacity layer, a transform
  (the preview, one widget);
- an A8 opacity mask filled with a colour: the chart lines, whose coverage the shared
  `RasterizeChartCoverage` already computes without any 2D library;
- bitmaps: created from BGRA, drawn scaled (linear) and copied (nearest), with opacity; an image
  decoder for the designs' PNGs (WIC today);
- text: family, size, weight; no wrapping; alignment in both directions; trimming with an
  ellipsis; measuring (width with trailing white space, height); the ink box of a glyph (icons are
  centred on it); grayscale antialiasing; DirectWrite's natural rendering mode and its font
  fallback (CJK labels).

`Renderer` becomes the explicit `Canvas` interface, with no DirectWrite type in it; the 14 direct
render-target calls of `Widget.cpp` move behind it; Direct2D becomes the Windows backend. Text is
the demanding part: widgets measure text for layout, the shipped designs were tuned against
DirectWrite's measures, so the measures must come from the backend that draws.

Backend candidates for Linux - all statically linked into the layer, which lives inside arbitrary
game processes and must not depend on (or clash with) system libraries:

| Candidate | Licence | Assessment (unverified, to be settled in X1) |
|---|---|---|
| **Blend2D** (+ its built-in OpenType text) | zlib | fast CPU rasteriser, path and stroke API, small; text shaping is basic (no HarfBuzz) - enough for Latin labels and digits, not for the CJK labels of the Chinese catalogue. **First choice for the spike.** |
| ThorVG (SW engine) | MIT | small, TTF loader included; less mature text metrics |
| Skia | BSD | complete, but huge for a library loaded into every Vulkan process |
| Cairo + FreeType + HarfBuzz | LGPL/MPL/MIT | proven quality, but larger, static-linking obligations, slower rasteriser |
| Dear ImGui (the old Linux plan) | MIT | would bypass scene model, widgets and compositor. Rejected. |

**Fonts** are a product question of their own, not a detail of the backend: the designs name
Bahnschrift and Segoe fonts. Linux needs bundled, redistributable fonts and a mapping from the
names the designs carry (a condensed sans for Bahnschrift, an icon font with the glyphs the designs
use from Segoe MDL2 Assets), and the layout of every shipped design has to be checked with them.
Decided in X1 together with the backend; until then no design is promised to look the same.

Spike **X1** (about a week): the `Canvas` interface with the Direct2D backend unchanged in
behaviour; one portable backend; the default template and two shipped designs (one with images,
one with icons) through the CPU frame producer on Linux and on Windows; a comparison report
(layout, glyph edges within a tolerance, raster time for a full panel at 4K); the font mapping.

Follow-up question, decided after X1 with numbers: should the Windows in-game paths later switch to
the portable rasteriser too? Default: **no change on Windows** until Linux has shipped.

Details for the shared core: `std::wstring` is UTF-16 on Windows and UTF-32 on Linux - the core
moves to UTF-8 `std::string` and converts at the Direct2D boundary; `HRESULT`-returning calls
become a neutral status; `Common.h` already takes its neutral types from `CoreTypes.h`.

### 4.2 Platform seam: services of the layer, then the feed

**Built (2026-12-18).** The layer's shared code asks the platform for four things through
`CapFrameX.OSD.Shared/native/vk_layer/platform.h`: a millisecond clock (`GetTickCount64` on
Windows, which the channel to CapFrameX compares), the thread id for log lines, the debug switches
(an environment variable or `OsdDebug.json`), and the SDR white level of the display (HDR swap
chains; 80 nits on Linux, no query yet). Beside it stand the interfaces the compositor already
called: `layer_log.h`, `renderer_arbiter.h`, `present_stats.h`, `vk_compatibility.h`,
`osd_feed.h`. Windows implements them as before. Linux implements them without a host: the lease
is always granted (no second renderer in the process), the statistics are off, no route is
requested (`CFX_VK_ROUTE` forces one for tests), the verdicts go to the log
(`CFX_VKLAYER_LOG=1` or a path; below the home directory, which Proton's container shares).

**To build: the feed.** `osd_feed.cpp` reads four mappings on Windows. On Linux the layer already
has a neighbour with a connection to the service: the capture layer talks to `capframex-daemon`
over a datagram socket below `$HOME/.config/capframex` (protocol version 2). Two ways, to be
decided before X4:
1. the overlay layer opens its own connection to the daemon (a second layer hello with a role),
   control messages over the socket (target, design JSON, show/hide, placement), the metrics block
   and the frame ring as memfd regions passed with `SCM_RIGHTS`;
2. the two layers become one (section 5), and the one connection carries both.

Either way: the socket stays below `$HOME` (Proton's container shares it, not `/tmp` or
`$XDG_RUNTIME_DIR`), file descriptors passed over it are valid inside the container, `SO_PEERCRED`
checks the user, the hello carries a version, messages are bounded. The data layouts of the feed
(metrics block, frame ring, placement) gain `static_assert`ed sizes when they move to
`CapFrameX.OSD.Shared`, and the service reads them through generated constants, as it does for the
capture protocol. On Linux the charts can come from the layer's own presents (the feed's local
graph source), so the first overlay needs no frame ring from the service.

## 5. Capture and overlay: two layers for now

The plan of 2026-09-20 made the OSD layer the base and ported the capture into it, retiring the
daemon. The requirement of 2026-12-16 keeps the capture layer and the daemon, and they are built,
measured and in use. So Linux has two implicit layers:

| | `VK_LAYER_capframex_capture` | `VK_LAYER_CAPFRAMEX_overlay` |
|---|---|---|
| Source | `CapFrameX.Service.Linux/native/layer` (C, 1,900 lines) | `CapFrameX.OSD.Shared` + `CapFrameX.OSD.Linux` (C++) |
| Does | times every present, display times through `VK_EXT_present_timing`, sends frames to the daemon | composites the overlay at the present |
| Runs | in every Vulkan process, cheap | dormant until the process is the overlay's target |

Measured together (1.2): both load, the capture layer sits nearer to the application, so the time
it measures between two presents is the application's; its "time in the present call" includes the
overlay's composite (20 us without, 69 us with it on the Intel GPU). No frame was lost.

Merging them into one layer stays possible and is a decision for after the overlay works: one
dispatch chain and one connection less in every game, against porting 1,900 lines of C into a
second code base and re-measuring the capture. Until then the order of the two is fixed by their
manifests and checked in X5.

Idle rules for the overlay layer (it loads into **every** Vulkan process): until the service
selects this process, a present does one atomic load and passes on; no thread, no allocation, no
socket traffic beyond a hello; compositor resources only with an overlay lease, the rasteriser
thread only while visible.

## 6. Editor preview on both platforms

The CPU frame producer turns a template and metrics into BGRA frames without a window or a GPU.
A small addition to the C API - render one frame of a given template into a caller's buffer - gives
the service the off-screen preview the overlay plan asks for, identically on both platforms once
the canvas exists, and is the test harness for the rasteriser (golden images without a GPU).

## 7. Phases

| Phase | Scope | State / acceptance |
|---|---|---|
| **X0** Restructure | the three folders, CMake of each, the main repository's build files | **done 2026-12-18** (section 2). Open: a smoke test of the Windows binaries in one D3D11, one D3D12 and one Vulkan title before anything of this branch ships; the paths in `CapFrameX.Test` |
| **X1** Canvas and rasteriser spike | 4.1 | comparison report, raster time, font mapping, decision recorded |
| **X2** Platform seam | layer services: **done**. Feed transport behind an interface, layouts with asserted sizes, POSIX transport (4.2) | Windows regression suite green; the transport unit-tested (fd passing, reconnect) |
| **X3** Linux layer bring-up | build, manifest, loader negotiation, compositor on the drivers | **done for Intel (ANV) and NVIDIA** with the test pattern feed, vkcube and one Proton title (1.2). Open: RADV, an HDR swap chain, the validation layer, a 32-bit build, a native Vulkan game |
| **X4** The real feed on Linux | the core with the portable rasteriser in the layer; target, design and metrics from the service through the daemon (4.2); `IOverlayBackend` of `CapFrameX.Service.Linux` | a shipped design drawn with live metrics in vkcube and in a Proton title; idle rules measured |
| **X5** Parity and robustness | swap-chain recreation, several swap chains, queue-family cases, minimise/resize, gamescope, Steam overlay and MangoHud drawing at once, order of the two CapFrameX layers, Flatpak | test matrix documented; known-incompatible list seeded |
| **X6** Overlay-plan widgets on both backends | G1-G14 of the overlay plan against `Canvas` | the five presets render on both platforms within the tolerance of X1 |

Dependencies: X1 decides how much of the core moves to `CapFrameX.OSD.Shared` and when. X4 needs
X1 and X2 and pairs with Linux service phase L5. X3's open points need hardware (an AMD card, an
HDR display).

## 8. Risks

| Risk | Mitigation |
|---|---|
| The split destabilises the production Windows paths | files moved without content changes; the eight replaced calls keep their code in `platform_win32.cpp`; the suites of core, hook and layer run from the new folders; `main` and the 1.9 line are untouched; smoke test in real titles before the branch ships |
| A checkout on `release/2.0.0` beside a 1.9 working tree of this repository | the build files accept both layouts; the old build trees stay on disk and ignored; the `CapFrameX.Test` scripts need the new paths before they run against the branch |
| Text looks or measures differently on Linux, designs shift | measures from the drawing backend; bundled fonts with a mapping; every shipped design checked in X1/X6; a tolerance agreed in X1 |
| No redistributable match for a font a design names | X1 decides the substitutes; a design may carry a Linux font of its own |
| Statically linked third-party code inside game processes (symbol clashes, size, anti-cheat heuristics) | hidden visibility and a version script, checked by the test `vulkan_layer_exports`; static libstdc++; staged loading (rasteriser only with an overlay lease) |
| Proton, pressure-vessel or Flatpak cannot reach the service | socket below `$HOME` and fd passing; a Flatpak Vulkan-layer extension (Linux service plan section 8) |
| HDR on Linux: no SDR white level, formats untested | X3's open point; until then an overlay on an HDR output is composited at 80 nits |
| Frame generation and upscaler entries stay empty on Linux | the observers patch Windows libraries; whether they can run inside Wine or read from outside is open and not part of X0-X6 |
| Two CapFrameX layers in every game | measured compatible (section 5); merge kept as an option |
| Cost of the composite on integrated GPUs (about 120 us per frame at 6,000 FPS on the UHD 770) | measure with the real feed in X4 at game frame rates; the compositor uploads only changed chart rows |
