# CapFrameX.OSD on Windows and Linux - Development Plan

Last updated: 2026-12-19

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
> renderer inside the old capture layer). What was measured is in sections 1.2 and 4.1; everything
> else is a plan.
>
> **State (2026-12-18):** X0, X1, X2 and X4 are done, on branches: a shipped design from
> `overlay-templates` goes from the Linux service through the daemon into the overlay layer and is
> drawn with live values in vkcube on both GPUs and in a Proton game (sections 4.2 and 4.3). X5 is
> done as far as the test machine goes (section 5.1): the matrix, nine corrections, and what needs
> other hardware or packages. The layer is installed with the capture layer for one user (section 5.2);
> distribution packages do not exist. The service draws previews of designs on both platforms
> (section 6), and the frontend has a view that manages designs and shows what became of the overlay
> (overlay plan 6.1, 2026-12-19). Next: the questions of section 4.3, "Open", how far that view becomes an
> editor, and X6.

## 1. What can be reused

### 1.1 Three layers, three answers

Surveyed again on `main` of 2026-12-18 (`b3587b1`). The first survey (2026-09-20, `4e362b1`) is
104 commits old: the core grew by 7,861 lines since, `Widget.cpp` from 626 to 1,907 lines.

| Layer | Files (lines) | Platform coupling | Verdict |
|---|---|---|---|
| **Compositor and loader chaining** | `vk_compositor.cpp` (1,757), `layer.cpp` (481), `vk_layer_priv.h`, five shaders, `cpu_chart_store` (222), `present_result_log.h` | Vulkan only. Win32 came in through eight calls (`GetTickCount64`, `GetCurrentThreadId`, the window for the HDR white level, the debug switches) | **shared as it is.** Runs on Linux, measured (1.2) |
| **Feed** | `osd_feed.cpp` (655) and what it uses from `hook_poc`: metrics, design, placement and frame time blocks, frame ring, arbiter, present statistics (about 2,000 lines) | the logic is neutral; the transport is named Windows mappings, QPC and a mutex shared with the DXGI hook | **logic shared since X2**, behind four readers; the transport is each platform's own (4.2) |
| **Scene renderer (core)** | `Widget` (2,604), `OsdInstance` (3,356), `Config` (811), `Scene`, `ClassicRows`, `ScrollChart`, `Renderer` (641), `CpuTextRaster` (182), `TextRendering.h` | layout and scene model were neutral, every draw was Direct2D, DirectWrite or WIC | **shared since X1**, behind a canvas (4.1); `Renderer`, `ScrollChart` and the window half of `OsdInstance` stay on Windows |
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
time, a 32-bit build (the machine has no `g++-multilib`). The same cases with the real scene renderer
in place of the stand-in: section 4.1, "Measured".

## 2. The split (made 2026-12-18 on `release/2.0.0` of `CapFrameX.OSD`)

One repository, three folders. A fork into two repositories would duplicate exactly the files
whose fixes were expensive (`vk_compositor.cpp`, the loader chaining, the compatibility logic).

```
CapFrameX.OSD/                              the repository
|-- CapFrameX.OSD.Shared/native/            no operating system header; builds with MSVC and GCC
|   |-- include/cfx/osd/osd_c_api.h         the public C ABI
|   |-- core/                               the scene core (X1): Config, Scene, ClassicRows, Widget, OsdCore (feeds,
|   |                                       replay clock, CPU frame producer), osd_c_api.cpp; its two seams Canvas.h
|   |                                       and CorePlatform.h; the helpers without any drawing (ChartGeometry.h,
|   |                                       ReplayBuffer.h, CountedFramerate.h, TileSignature.h, Animator, ...)
|   |-- ingame/                             what the in-game hosts share: cpu_chart_store, frame_ring,
|   |                                       numeric_frame_means.h, overlay_design_feed, and the interfaces present_stats.h,
|   |                                       renderer_arbiter.h and the feed's readers overlay_{metrics,design,placement,frametime}_shm.h
|   |-- vk_layer/                           layer.cpp, vk_compositor.cpp, vk_layer_priv.h, osd_feed.h,
|   |                                       the feed: osd_feed_core, panel_frame_sink, demo_entries.h,
|   |                                       vk_compatibility.h + vk_compatibility_policy.cpp, present_result_log.h,
|   |                                       platform.h and layer_log.h (the platform seam, 4.2), shaders/
|   |-- tests/                              the pure CPU suites, scene_core and core_text among them
|   |-- tools/                              render_scene.cpp (a template as PNG on either platform), compare-scenes.py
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
|   |-- CMakeLists.txt                      libcfx_osd_vklayer.so, its manifest, the tests
|   |-- core/                               cpu_canvas, cpu_fonts (FreeType), image_decode.cpp (stb_image),
|   |                                       core_platform_linux.cpp, osd_instance_linux.cpp, fonts_embedded.S
|   |-- vk_layer/                           osd_feed_linux.cpp, overlay_link (the connection to the daemon),
|   |                                       overlay_readers_linux.cpp, test_pattern.cpp, present_frame_ring_linux.cpp,
|   |                                       platform_linux.cpp, arbiter_linux.cpp, present_stats_linux.cpp,
|   |                                       compatibility_linux.cpp, exports.map
|   |-- protocol/                           copies of the daemon's protocol headers and their layout (4.2)
|   |-- third_party/                        freetype, stb, fonts (README.md: versions, hashes, licences)
|   `-- tools/                              check-exports.sh, check-panel.py, build-symbol-font.py
`-- Documentation/, dev plans/, CLAUDE.md, README.md
```

Rules:
- **`CapFrameX.OSD.Shared` includes no `<windows.h>`, no POSIX header and no Direct2D.** A file
  moves there only once it compiles on both platforms. On Windows the layer's translation units
  still see `windows.h`, through Vulkan's platform switch.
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
- No game ran with the Windows binaries of the new folders.

## 3. What is reused, what is Windows-only, what is new

| | Windows | Linux |
|---|---|---|
| Vulkan layer: loader chaining, compositor, shaders, route policy | shared | shared (runs) |
| Pure logic of the core: chart raster, replay, pacing, dirty rectangles | shared | shared (tests pass) |
| Scene model, widgets, layout, JSON templates, CPU frame producer | shared (X1) | shared (X1) |
| 2D rasteriser, the canvas's backend | Direct2D/DirectWrite/WIC, as before | `CpuCanvas`: FreeType and blending of its own (X1) |
| Fonts | the system's | DINish, Selawik, Fira Mono and 13 icons in the library; CJK from the system (4.1) |
| Feed logic (entry set, design feed, sequence gate, graph source, hide and resume) | shared (X2) | shared (X2); no classic rows yet |
| Transport and synchronisation | named file mappings (unchanged) | the daemon's sockets, a shared memory block and sealed scene files (X2, 4.2) |
| The pictures of a design | WIC, in the game's process | decoded by the service, pixels for the layer (X4) |
| What drives the overlay: design, target, readings | CapFrameX 1.9; the 2.0 service has no backend yet | the service's shared core and `CapFrameX.Service.Linux.Overlay` (X4, 4.3) |
| Present capture | PresentMon | the capture layer and the daemon of `CapFrameX.Service.Linux` (section 5) |
| Frame generation and upscaler observers | hook and layer (MinHook on the vendors' libraries) | none: under Proton those libraries run inside Wine (open, section 8) |
| Hook-free desktop overlay window | yes | no equivalent planned - Wayland offers no portable always-on-top overlay surface; gamescope is examined in X5 |
| DXGI hook (D3D11/D3D12) | yes | not needed - DXVK/VKD3D-Proton titles arrive as Vulkan |
| OpenGL titles | not covered | not covered in 2.0 |
| Preview | 2.0: off screen, `cfx_osd_core.dll` in the service | the same functions, `libcfx_osd_core.so` (section 6) |
| Managed interop / WPF controls | 1.9 editor | none - the Angular editor talks to the service |

## 4. The two porting seams

### 4.1 Canvas: the scene core's drawing seam (X1, done 2026-12-18)

**The seam.** `Canvas` (`CapFrameX.OSD.Shared/native/core/Canvas.h`) holds everything the core draws
or measures: rectangles and rounded rectangles, lines, an ellipse stroke, an arc with round caps,
clips, a scale, the chart lines' A8 coverage, images, text with its measures and the ink box of an
icon. No DirectWrite type is left in it. `Renderer` is its Direct2D backend with the code it had; the
14 places of `Widget.cpp` that called the render target went behind it. `CorePlatform.h` is what the
core asks the operating system (log, UTF-8, number formats, clock, the producer's event). The core
itself, with the feeds, the replay clock and the CPU frame producer (`OsdCore`), is shared; on Windows
`OsdInstance` derives from it and adds the window and D3D11.

Text stays `std::wstring`, against this plan's first idea of UTF-8 throughout: UTF-16 on Windows,
where it goes to DirectWrite as it did, UTF-32 on Linux. The public ABI was UTF-8 already.

**Rasteriser: FreeType 2.15.0**, for glyphs and for shapes, with blending, clips and images of our
own (`CpuCanvas`, about 1,000 lines). Not Blend2D, this plan's first candidate:

| Candidate | Why, why not |
|---|---|
| **FreeType** (FTL) | its light auto-hinter aligns text to the pixel rows alone, which is what DirectWrite's natural mode does and what keeps 7 px captions readable; its outline rasteriser serves the few shapes the widgets need; plain C, no generated code |
| Blend2D (zlib) | documents no hinting; no releases; its build without a JIT compiler is called experimental, and generating code inside a game is out of the question for anti-cheat systems |
| ThorVG (MIT) | documents neither hinting nor text measuring |
| Cairo | needs FreeType besides |
| Skia | far too large for a library in every Vulkan process |

**It follows Direct2D, measured.** What Direct2D and DirectWrite do was measured on Windows 11 and
written into the test `cpu_canvas` as values: line boxes, pair kerning, unrounded advances, baselines
on whole pixels, glyphs at quarters of a pixel, rectangle edges on eighths, exact clip edges, the
contrast step and gamma correction of grayscale text, corner radii limited per axis, bilinear images.

**Fonts.** Windows' fonts may not be redistributed. Embedded instead, with the owner's approval of
the downloads: **DINish** 4.007 (OFL) for Bahnschrift, **Selawik** 1.01 (OFL, made by Microsoft with
Segoe UI's metrics) for Segoe UI and every unknown name, and a font of 13 icons built from **Fluent UI
System Icons** (MIT) at their Segoe MDL2 Assets code points. A family carries the line box of the font
it stands in for and, per weight, a width factor and the strokes it lacks, so the designs keep their
layout. Chinese, Japanese and Korean characters come from the system's fonts, which Proton's
container shows below `/run/host` (seen there, Steam Linux Runtime 4; not drawn from inside a game
yet). Only AQUALINE draws icon glyphs (two); the other designs embed PNG images (107 in 25
designs), which **stb_image** 2.34 decodes. Sources, commits, hashes and licences:
`CapFrameX.OSD.Linux/native/third_party/README.md`. All of it adds 1.8 MB to the stripped library
(1.2 to 3.0 MB), 0.5 MB of that fonts.

**Windows unchanged.** After each step 4,300 rendered results (102 templates, both previews and the
CPU producer, several zooms and font settings) were compared byte for byte with `release/2.0.0` before
X1: none differs. Test suites as before.

**Fira Mono** (OFL) followed on 2026-12-19, with the owner's approval and from the Linux PC's own package: it stands for Cascadia Mono
and Consolas, which the terminal designs for Linux name (overlay plan 4.2). Its files are CFF and need FreeType's module `psnames`. Without
it Noto Sans CJK could not be opened either, so a system that has no other font for Chinese, Japanese and Korean showed none of it.

**The comparison.** 34 shipped designs and the default template, the same metrics, rendered by
`cfx_osd_render_scene` on both platforms:

| | Result |
|---|---|
| Tile rectangles | 0.00 px apart, but for one design with 0.29 px |
| Width of 1,663 texts, Linux / Windows | median 1.000; 5 to 95 %: 0.965 to 1.072; the extremes are single short texts: a dash at 0.81, "12" in a semibold at 1.15, the two icons at 1.18 |
| A text wider than its tile | one: `@channel_name` of Anime-Neon-Night, 156.7 in 155.2 px |
| Pixels outside texts that differ by more than 8 of 255 | 0.23 %, mostly charts and dots whose place follows a measured text |
| Pixels inside text rectangles that differ by more than 64 | 1 to 10 %: the glyph edges of another font |

**Measured.** ThinkPad P16 (i5-12600HX, UHD 770, RTX A2000), governor `powersave`, one thread:

| | Result |
|---|---|
| Raster of one panel at 200 % (median; first frame) | Capture-Session 720x1360 1.25 ms (3.3), AQUALINE 480x1208 1.00 (2.3), FUSION-RPL 676x1451 1.72 (4.8), default template 544x709 0.37 (1.0) |
| A 3840x2160 frame full of panels | 7.8 to 10.5 ms (first 11 to 19) |
| vkcube, 10 cases as in 1.2, the demo overlay with text and a live chart | after the first 4 or 5 presents, which wait for the first panel, every present composited (264 to 955 per case), none failed; the static texts pixel-identical in the six read-back frames |
| The Last Caretaker through Proton, 3840x2400, NVIDIA | 2,503 presents composited, one waited, none failed; text and chart in the read-back frame; the capture layer beside it 188 of 188 frames in 5 s |
| Cost, vkcube unthrottled, two rounds | Intel: 6,080 FPS without the layer, 6,090 to 6,109 dormant, 4,442 to 4,455 compositing (61 us per frame), 3,734 compute. NVIDIA: 1,232 to 1,236 without, 1,237 to 1,239 dormant, 1,197 to 1,217 compositing (13 to 29 us), 1,182 to 1,184 compute. The demo panel is smaller than the test pattern of 1.2 (272x215 against 480x220), so the two costs do not compare |

Not measured: a shipped design inside a game, its cost on a game's CPU, text quality judged by
anyone but the pixel comparison, RADV, HDR.

**Direct2D on Windows stays.** Should the Windows in-game paths later switch to the portable
rasteriser too? Default as before: no change until Linux has shipped. On one laptop Direct2D took 4.8
to 16.5 ms for the panels above, but that is another machine than the Linux one; a decision needs
both on the same hardware.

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

**One feed (X2, done 2026-12-18).** `osd_feed_core.cpp` in `CapFrameX.OSD.Shared` holds what
`osd_feed.cpp` decided: entry set, design, zoom, placement, graph source, hide and resume, teardown.
It reads through four headers (`overlay_metrics_shm.h`, `overlay_design_shm.h`,
`overlay_placement_shm.h`, `overlay_frametime_shm.h`), which carry the data layouts with asserted
sizes. Windows implements them with the mappings it had, unchanged; three options
(`FeedCoreOptions`) hold what differs.

Found on the way: the Windows feed was written to release its renderer 5 s after CapFrameX fell
silent, and never did, because its clock frequency was only set in the demo mode. Left as it is; a
decision for 1.9 (section 8).

**The transport (X2, done 2026-12-18): the overlay layer has a connection of its own to the daemon**
(the first of the two ways once planned here; the other was to merge the two layers, section 5).
`CapFrameX.Service.Linux/native/protocol/capframex_overlay_protocol.h`, version 1, beside the capture
protocol and on its two sockets below `$HOME/.config/capframex`: the first message of a connection
decides which of the two it speaks, so a capture layer or a service from before it notices nothing.

| | |
|---|---|
| Service to daemon | the scene in bounded pieces, the target and whether it is visible, options (zoom 50 to 250 %, anchor, margins, scale with the resolution), the values once per refresh |
| Daemon to layers | one block of shared memory, read-only for them: the state, the values, one slot per layer; a scene as a sealed memory file, handed over when a layer asks for the one the state names |
| A scene | the template, and its pictures as premultiplied BGRA: at most 1 MiB of template, 64 pictures of 2048 x 2048, 65 MiB in all |
| Back to the service | which processes have the overlay layer, and what it does there: drawing, hidden, rejected, failed |
| Versions | an older daemon closes a connection that begins with an overlay hello; the layer then asks again after a minute, the service says that the daemon is too old |

A process that is not the target compares the eight bytes of its slot with those of the welcome, once
per present. Half of them is a futex on the daemon's robust list: the kernel changes it when the
daemon dies, so nothing has to be asked. The charts show the layer's own presents; there is no frame
ring from the service, so a chart of display times stays empty.

### 4.3 The service's side (X4, done 2026-12-18)

- **The port.** `IOverlayBackend` states what is wanted (scene, target, visible, options, values) and
  reports what became of it. `CapFrameX.Service.Linux.Overlay` implements it: one connection to the
  daemon while a scene is applied, everything told again to a daemon that was restarted, revisions
  that begin with the clock. Its PNG decoder is managed code of our own; no package was added.
- **The shared core** (`CapFrameX.Service.Application/Overlay`): the shipped designs, the binding of their
  keys to this machine's sources, and the coordinator. The target is the capture target. Only while a
  design is shown are the process list watched, the target's frames counted and the sensors the
  design shows leased (demand `overlay` and `sensor[...]`); the values go out once per second. Hidden,
  nothing is read and the target is kept. `HideOverlayWhileCapturing` hides it during a capture.
- **The API**: `GET /api/overlay/presets`, `GET /api/overlay/state`, `POST /api/overlay/active`
  (`profileId`, `visible`), the event `overlay.stateChanged`, the capability `overlay`. On Windows the
  same routes answer that there is no overlay yet.
- **Size and place** are the user's settings since 2026-12-19 (`overlay` in `/api/settings`, `IOverlaySettings`), as in 1.9, and no
  longer the design's. Compared in vkcube (1280x900, Intel) for seven combinations of corner, margins, zoom and scaling: the overlay lay
  where the view's small screen has it, within one pixel; for the Performance Strip its plots were measured, which begin
  3 pixels inside.
- **Keys.** The designs' semantic keys of 1.9 (`gpuLoad`, `fps1pctLow`, `role:cpu-loads|P/3`,
  `avg:10:...`) are read as they are; where a `WellKnownMetrics` key exists, its sensor answers. With
  several GPUs every reading is of the one the game presents on, which the capture layer names.

**Measured** (ThinkPad P16: i5-12600HX, UHD 770 with Mesa 26.1, RTX A2000 with NVIDIA 595; a private
daemon, the published service, the installed capture layer beside the overlay layer):

| | Result |
|---|---|
| vkcube, AQUALINE (icons, a picture) and Anime-Lunar (a banner, a character), both GPUs, Wayland and X11: 8 runs | 332 to 854 presents composited per run, 1 to 4 waited for the first panel, none failed; icons, pictures, text, charts and the right GPU's values in all eight read-back frames |
| The Last Caretaker through Proton, 3840x2400, NVIDIA | drawing 1.2 s after its first present; 5,433 presents composited, one waited, none failed; AQUALINE with live values in the read-back frame |
| Its frame time, three rounds of 6 s per case | AQUALINE 26.9 ms, hidden 26.9, Anime-Lunar 27.0, at rest 27.1: no difference |
| At rest (connected, not the target) | the threads and the allocations per present of a process without the layer (16.4 against 16.3 on Intel, 19.7 against 19.9 on NVIDIA); no system call on its socket in 4 s; the check itself 0.55 ns |
| Cost per frame, vkcube unthrottled | Intel: 6,052 to 6,087 FPS without the layer, 6,071 to 6,099 at rest, 3,559 to 3,591 with AQUALINE (113 to 117 us), 3,995 to 4,017 with Anime-Lunar (84 to 86), 5,856 to 5,911 hidden (5 to 6). NVIDIA: 1,231 to 1,254, 1,232 to 1,237, 1,196 and 1,197 (24 to 28 us), 1,197 and 1,201 (21 to 27), 1,222 and 1,223 (7 to 10) |
| At 144 FPS | no case changes the frame rate. Intel: busy share times clock 10 % above the cube alone, about 150,000 clocks per frame |
| CPU at 144 FPS, per second | game: present thread 25 to 31 ms more than at rest, producer thread 19 (AQUALINE), 31 (Anime-Lunar), 50 (Capture Session), 224 (Performance Strip); service 37 to 52 ms, 4 without a design, 5 hidden; daemon 2 to 3 |
| A hide of 14 s; the service killed; the daemon killed and started again; a capture with auto-hide | the renderer kept; released after 5 s and drawn again with the service; drawn again by itself; hidden for the capture and back |
| The capture layer beside it | no frame lost in any run |

**Open:**
- **Decided by the owner (2026-12-18): 2.0 is compatible with 1.9's designs and does not take its profiles
  over for now.** A design names its readings with 1.9's keys (`gpuLoad`, not `gpu.load`). The service also reads what 1.9's editor writes
  when a design is saved: sources (`metric/OnlineAverage`), sensors by name, with the id where a PC has two of
  them (`sensor:`, `sensor-id:`), the derived RAM total, and all seven groups of CPU cores
  (`SavedOverlayKeys`, `OverlayBinding`). The file is not rewritten. Nothing reads 1.9's
  `OverlayDesigns/profiles.json`, and a design that names hardware this PC does not have shows dashes there. Its import
  maps it to this PC since 2026-12-20 (overlay plan 6.4).
- **Profiles** are built since 2026-12-18 (overlay plan 6.3): whole designs as files, and the active one is
  shown again when the service starts. The preview an editor needs is there as well (section 6), and the view that
  manages them (overlay plan 6.1); the editor is not.
- **Values without a source.** Since the evening of 2026-12-18 the service also has the run history (the table
  and 1.9's single texts), the stutter share, the GPU busy deviation, the GPU driver, the resolution, the state of the
  overlay, the battery's charge, the time of day and the operating system. Since 2026-12-23 also the mainboard and the memory
  modules, and on Windows the GPU's driver, which the vendors' libraries name. On Linux the memory is its size alone (`32GB`): the
  modules stand where only root may read. What still shows a dash, and why:

  | Key | Where | Why |
  |---|---|---|
  | `gpuActiveTime`, `gpuActiveDeviation` | Linux | the capture layer does not measure the GPU: it would have to put timestamps of its own around the game's work |
  | `displayTime`, `animationError` | Linux | need the moment a frame reached the screen, which the layer has with `VK_EXT_present_timing` alone, an experiment that is off |
  | `pcLatency` | Linux | needs the input a frame answers; nothing here connects the two |
  | `upscalerVersion`, the four of the frame generation | Linux | need the renderer in the game to watch its upscaling libraries. Hook and layer of Windows do (`fg_telemetry_host`; read since W9.6), the Linux layer does not: they are Windows libraries inside Wine |
  | `batteryRemaining` | both | Linux has no such reading; Windows has one in seconds, the designs expect minutes |
  | `appCpuLoad`, `ping` | both | 2.0 is several processes and it is open which count; 1.9 asks a server on the internet |
  | the PMD values | Linux | no device of Linux yet; Windows has them since 2026-12-30 |
- **Classic rows** have no message in the protocol; a JPEG in a design
  is left out, with a note in the state.
- **A service that starts again while the overlay is hidden** names no target: to know one it would have to
  watch the processes, which an overlay nobody sees does not do. So the layer lets go of its renderer 5 s after the old service
  ended, and the next show builds it again.
- **The Performance Strip's producer thread**: two charts of 1,200 px, up to 12 pre-scrolled copies
  each, 100 times per second. Shared code, so Windows pays it as well; not measured there.
- **Packaging**: the user installation has the overlay layer (5.2); .deb, Arch and AppImage are the
  Linux service plan's (its section 8).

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
overlay's composite (20 us without, 58 to 71 us with a shipped design on the Intel GPU). No frame was
lost.

Merging them into one layer stays possible and is a decision for after the overlay works: one
dispatch chain and one connection less in every game, against porting 1,900 lines of C into a
second code base and re-measuring the capture.

**Their order is not fixed by two manifests**, as this plan assumed: the loader takes implicit layers in
the order of the directory, which is neither the alphabet's nor the one of writing, and another one
on every file system (measured with X5). Both orders work, in both the overlay is whole and no frame is
lost. With the overlay nearer to the application, its work (0.11 ms on the Intel GPU) counts as the frame's CPU
time instead of the time in the present call. One manifest that lists both keeps the order within the
file, but not inside Steam's container (5.2).

Idle rules for the overlay layer (it loads into **every** Vulkan process): until the service
selects this process, a present does one atomic load and passes on; no thread, no allocation, no
socket traffic beyond a hello; compositor resources only with an overlay lease, the rasteriser
thread only while visible. Measured with X4 (4.3). A hidden overlay keeps its resources and its
thread, which sleeps then.

### 5.1 Parity and robustness (X5, done 2026-12-18 as far as the machine goes)

`cfx_osd_wsi_cases` in the OSD repository's Linux tests is an application that does to its swapchains
what games do: 41 cases, without a window (CTest), on Wayland and on X11, every returned picture read back
and compared. The OSD's `CapFrameX.OSD.Linux/README.md` holds the matrix and the list of known
incompatibilities; in short:

| | Intel UHD 770 | NVIDIA RTX A2000 |
|---|---|---|
| Resize in five ways, `SUBOPTIMAL`, `OUT_OF_DATE`, present modes, formats, deferred images, synchronization, fullscreen, minimise | Wayland and X11 | Wayland and X11 |
| Several windows, devices, both GPUs at once; one that closes; a hidden one beside a visible one | Wayland and X11, the last one with Mesa's queue override | Wayland and X11 |
| Presents from a compute-only family, switches of the family | with the override, Wayland and X11 | X11; on Wayland no such family presents |
| Transfer-only family: passed through and reported | with the override | no surface accepts it |
| Every way to end, forks, 24 instances in a row, 600 swapchains | as without the layer | as without the layer |
| The capture layer, MangoHud and Mesa's overlay, each on either side | Wayland and X11 | Wayland and X11 |
| The Last Caretaker through Proton: window and fullscreen, 22 swapchains, drags, minimise, focus, MangoHud, service and daemon killed in a switch; the Steam overlay open over MangoHud and ours; the game killed | - | X11, 23,500 presents composited in the long run, none failed |

66,045 pictures read back in the corrected runs: none without the overlay once it was up, none with a
wrong color, no case that fails with the layer and passes without it.

**Found and corrected**, each with a case that failed before:

| | Seen | Windows too |
|---|---|---|
| sRGB swapchains encoded the panel twice | washed out: 98 % of its pixels off by more than 24 of 255 in the Windows test host, now 2 % | measured there, corrected |
| One staging ring for all swapchains | the text in every window but the last stood still, for good | the same code, corrected; not observed there |
| The panel's size and the frame time chart followed every window in turn | 36 rebuilds in 4 s for a full-width design in two windows, now 2 | the same code, corrected; not observed there |
| Image views of images without memory (deferred allocation) | `VK_ERROR_DEVICE_LOST` on NVIDIA: a game would crash | the same code, corrected; not observed there |
| The driver's present ran under the device's lock | a minimised Wayland window stopped the visible one for 6.4 s, even with the overlay at rest | the lock is as it was: decided with a test in games |
| The loader unloads the layer with every instance | a descriptor and about 3 MB left behind each time; a crash where the instance goes before the device | no, the Windows layer pins itself |
| The compute route's first barrier left out the stage its submit waits at | nothing to see; the validation layer: the image's transition could run while the game's other queue still wrote the frame. Only where a game presents from a compute-only queue | the same code, corrected; no such queue on the Windows machine |
| The maps of devices and instances were destroyed by `exit()` under a thread that presents on (found with the review, 2026-12-18) | its presents refused, out of freed memory | no, no other thread is left there when the statics go |
| The service said "hidden" right after a show | until the layer's next report; it says "waiting" now | - |

**Not tested, and what it takes:**

| | Needs |
|---|---|
| AMD (RADV) | an AMD card |
| HDR swap chains | an HDR output |
| gamescope | a build of it; the distribution has no package |
| Flatpak | a runtime with an application, and the layer as a Flatpak extension, which is packaging work |
| A 32-bit program | `g++-multilib` (apt) and a 32-bit build of layer and daemon protocol |
| A native Vulkan game | one to install |

None of them is indispensable for the next step.

**AMD, 32 bit and gamescope on the second test PC (2026-12-20,** Linux plan 6.2: RX 9070 XT with RADV, KWin): the
overlay drew on X11 and Wayland, beside MangoHud and in the Proton game; both layers ran as 32-bit libraries.
One fault: a compute-only queue that presents into `A2R10G10B10_UNORM_PACK32` (58), the first format RADV
offers on a Wayland surface, got no overlay (`present family 1 unsupported ... fmt=58; passthrough`). The compute
route knew the packed 10-bit format only with red in the low bits (`A2B10G10R10`). **Fixed** in the shared
`vk_compositor.cpp`: format 58 takes the same work image (`R32_UINT`) and shader, which swaps red and blue
(`pc.bgra`, which that shader had and did not use), and HDR10 is taken in either order. `wsi_cases.sh` on Wayland,
with `CFX_VK_ROUTE=compute` for `formats`: before, `formats` (format 58: nothing drawn), `queue-compute`,
`queue-compute-exclusive` and `queue-switch` failed on the RX 9070 XT; after, all passed, 0 wrong colours on
format 58. The first PC had the same fault on the compute route, on the UHD 770 and the RTX A2000 alike: `formats`
failed before and passed after. The whole set afterwards on the RX 9070 XT: Wayland 37 passed, 1 failed (`fork`,
which fails there without our layer too), 4 skipped; X11 36, 2 (`fork`, `exit-instance-only`, the same), 4.
HDR10 in format 58 was not run: the test reads SDR pictures only.

The Windows layer compiles the same file, so a Windows game that presents format 58 from a compute-only queue had
no overlay either; whether a Windows driver offers that format was not looked at, and the change was compiled for
Windows (`cfx_osd_vklayer`, Release) and not run there. The 1.9 line (`main`, `CapFrameX.OSD/vk_layer/src/vk_compositor.cpp`)
has the same code; nothing was ported, which is the owner's decision.

**With Vulkan's validation layer** (installed the same day with the owner's consent, 1.3.275, synchronization
checks on), between our layer and the driver: the standard route had no message of its own in any case;
the compute route had one real fault, its first barrier (in the table of corrections). One message comes with
our layer only and stays: a swapchain in a size X11 had just changed (07781). The size is the program's; our layer asks
for the surface's capabilities again, which tells the validation layer the new one. What else was reported comes
without our layer too. `VALIDATE=1` in `wsi_cases.sh` repeats it, and CTest does for 16 of the cases, on both routes. It does not
find everything: for the images without memory it names only what follows from the lost device.

### 5.2 Installing both layers (done 2026-12-18 for one user)

`CapFrameX.Service.Linux/native` takes the built overlay layer through `CFX_OVERLAY_LAYER_DIR`, stages it
beside the capture layer (3.0 MB without debug information, from 22), writes one manifest with both and
installs both, with `install-user.sh` or `cmake --install`. Without the option it builds and installs
the capture alone, so the public repository needs no private source.

**The form of the manifest, measured** (loader 1.3.280 on the host, Steam Linux Runtime 4):

| | One manifest with both layers (built) | A meta-layer that names the two |
|---|---|---|
| Order on the host | fixed | fixed |
| Order in Steam's container, where Proton games run | the directory's: the container writes a file per layer. On the test machine "capture, overlay" became overlay first | fixed |
| A program with `VK_LAYER_PATH` set | loads both | loads neither, without a word |
| One library missing, in the container | the other one loads | neither |
| `DISABLE_CAPFRAMEX_VULKAN_LAYER=1` | keeps the overlay out | no effect |
| A library or manifest missing or of the wrong bitness | the program gets its Vulkan instance | the same |

A capture that vanishes silently is worse than 0.1 ms counted in another place, so the first was
taken. Who needs the order in Proton merges the two layers (above).

**A library that is cut off keeps Steam's container from starting**, and so every Proton game: the installer
therefore replaces every file in one step. It also restarts a daemon that changed, which it did not
do before, and leaves systemd alone when the unit it wrote is not one that session reads.

**In use** (2026-12-18, run by the owner): installed into a new home directory, with the daemon from there
and the published service, a test program on X11 loads both layers by itself, the capture nearer to the
application, and draws AQUALINE: 829 presents composited on Intel and 847 on NVIDIA, none failed, every picture
read back after the first panel shows it. Inside Steam's container it draws as well, with the overlay nearer to the
application there: 729 presents on Intel, 732 on NVIDIA, none failed. A Proton game with exactly this installation
was not run; X5's had a manifest for each layer.

Not done: an installation on the owner's machine in place of the capture layer there, 32 bit, packages.

## 6. Preview on both platforms

**Built on 2026-12-18.** The service draws a design without a game, a window or a GPU, with the overlay's own
renderer: `POST /api/overlay/preview` answers a PNG, `POST /api/overlay/preview/layout` where the tiles lie.

**In the core.** The windowless preview of 1.9's designer (`cfx_osd_preview_create_bitmap`) had all
of it but a way to show the overlay itself: it centres a design on a checkerboard and fits the scale of
its charts to the samples. It moved from the Windows tree to the shared core (`PreviewCore`); Windows keeps
the one in a child window. New are `cfx_osd_preview_set_view` (zoom, margin, transparent or checkerboard),
`cfx_osd_preview_get_panel_size` and `cfx_osd_preview_load_design` (with decoded pictures). The transparent
picture lies on whole pixels, has the overlay's chart scales and does not depend on the picture before. On
Linux the functions are a library of their own, `libcfx_osd_core.so` (2.8 MB, exports nothing else).

**In the service.** One project for both platforms, `CapFrameX.Service.Rendering`: it calls the library, encodes the PNG and holds
the PNG decoder that was the Linux overlay's. Each host names the library's file and ships it beside itself
(`CfxOsdSourceDir`, `CfxOsdPreviewDir` in the two host projects). The port is `IOverlayPreviewRenderer`, no longer a method
of `IOverlayBackend`: a machine that cannot show an overlay can still draw one, the Windows service
for now. A service without the library, or with one that is older, says so as capability
`overlay.preview` and with 409. One thread draws, and ends with everything it holds 30 s after the last picture.

**Readings** are made up (`OverlaySampleData`): the same for the same moment, with a "stress" variant - hot, throttled,
stuttering, frame generation on. The frame rates and times are counted from the made-up frames by the code that
counts a game's. A caller can replace any of them by key. They do not say what this machine has a source for.

| Checked on 2026-12-18 | Result |
|---|---|
| The transparent picture against the panel of the CPU producer: the 34 shipped designs at 100, 150 and 200 %, with charts, byte for byte; the full-width one with `--target <its width + 48>`, which gives it its own width between the margins | Linux 102 of 102, Windows 102 of 102. Without the overlay's chart scales 42, without whole pixels either 15 |
| 1.9's preview and producer before and after the move: 4,300 pictures | 0 differ |
| Published service on the Linux machine, private directories: shipped and unsaved designs, stress, sizes, refusals | as specified |
| Cost there, ten pictures a second of Capture Session | 12 to 15 % of one core once .NET has compiled the code, 30 to 50 % in the first seconds, 23 % over the first 20 s; nothing when nobody asks |
| Memory of the service there | 119 MB before, 181 MB while it draws, 163 MB after. In a small program of the same classes 21 MB more stayed until the library gave them back (`malloc_trim`) |

**The Windows core that is shipped** (`external/CapFrameX.OSD-prebuilt`) is from this state since the same day, at
the owner's word: `17c71e9`, unsigned. Byte for byte the pictures of the signed one of 1.9.3.

**Open:** The Windows service itself was not started, only its tests ran with the library. A
full-width design is drawn at the width it was made at. Live readings of this machine in the preview, if
the editor wants them, have to be bound like an active design's; the caller can pass values until then. Classic rows have no place in a preview either.

`cfx_osd_render_scene` stays the tool that compares the two canvases; `--preview` takes the preview in
place of the producer.

## 7. Phases

| Phase | Scope | State / acceptance |
|---|---|---|
| **X0** Restructure | the three folders, CMake of each, the main repository's build files | **done 2026-12-18** (section 2). Open: a smoke test of the Windows binaries in one D3D11, one D3D12 and one Vulkan title before anything of this branch ships; the paths in `CapFrameX.Test` |
| **X1** Canvas and rasteriser | 4.1 | **done 2026-12-18**: the seam, the shared core, FreeType, the fonts, the report and the numbers; the layer draws the demo overlay with it |
| **X2** Platform seam | layer services, the feed behind readers, layouts with asserted sizes, the transport over the daemon (4.2) | **done 2026-12-18**: Windows suites green and 4,300 rendered results unchanged; daemon, layer side and service tested each against a played peer, the daemon and the layer also under the sanitizers |
| **X3** Linux layer bring-up | build, manifest, loader negotiation, compositor on the drivers | **done for Intel (ANV) and NVIDIA** with the test pattern feed, vkcube and one Proton title (1.2). Open: RADV, an HDR swap chain, the validation layer, a 32-bit build, a native Vulkan game |
| **X4** The real feed on Linux | target, design and values from the service through the daemon; `IOverlayBackend` of `CapFrameX.Service.Linux`; pictures decoded by the service (4.3) | **done 2026-12-18**: two shipped designs with live values in vkcube and in a Proton title, idle rules and cost measured. Open points in 4.3 |
| **Preview** for the editor | section 6 | **done 2026-12-18** |
| **X5** Parity and robustness | swap-chain recreation, several swap chains, queue-family cases, minimise/resize, gamescope, Steam overlay and MangoHud drawing at once, order of the two CapFrameX layers, Flatpak | **done 2026-12-18** but for what the machine lacks (5.1): matrix and known incompatibilities in the Linux README; gamescope, Flatpak, RADV, HDR and 32 bit are open |
| **X6** Overlay-plan widgets on both backends | G1-G14 of the overlay plan against `Canvas` | the five presets render on both platforms as close as the designs of X1 (4.1, the comparison) |

Dependencies: X4 paired with Linux service phase L5. X3's open points need hardware (an AMD card, an
HDR display).

What X1 left open and X4 did not settle:
- **CJK labels**: one regular weight from the system's font, thinner than on Windows; nothing is drawn
  where the system has no such font. Inside Proton's container the layer found and opened the font
  (a character of Anime-Lunar); what it draws there was not looked at.
- **A game's `exit()`** while the producer runs is covered by a test for the feed; The Last Caretaker
  ended cleanly with the overlay shown.

## 8. Risks

| Risk | Mitigation |
|---|---|
| The split destabilises the production Windows paths | files moved without content changes; the eight replaced calls keep their code in `platform_win32.cpp`; the suites of core, hook and layer run from the new folders; `main` and the 1.9 line are untouched; smoke test in real titles before the branch ships |
| A checkout on `release/2.0.0` beside a 1.9 working tree of this repository | the build files accept both layouts; the old build trees stay on disk and ignored; the `CapFrameX.Test` scripts need the new paths before they run against the branch |
| Text looks or measures differently on Linux, designs shift | measures from the drawing backend; substitute fonts fitted per weight; all 34 shipped designs compared (4.1). Open: the owner's eye on the result, and new designs, which `cfx_osd_render_scene` compares |
| A new design uses an icon the symbol font lacks | it is not drawn on Linux: `tools/build-symbol-font.py` holds the list, the designs' icons have to be checked when a starter is added |
| A foreign design attacks the decoder inside the game | settled with X4: the service decodes, in managed code; the layer links no decoder and checks the size and bounds of every picture |
| The Windows layer never releases its renderer after CapFrameX fell silent (found with X2) | behaviour of 1.9, kept; `FeedCoreOptions::releaseWhenSilent` would switch it on once somebody decides and tests it in games |
| Statically linked third-party code inside game processes (symbol clashes, size, anti-cheat heuristics) | hidden visibility and a version script, checked by the test `vulkan_layer_exports`; static libstdc++; staged loading (rasteriser only with an overlay lease) |
| Proton, pressure-vessel or Flatpak cannot reach the service | socket below `$HOME` and fd passing; a Flatpak Vulkan-layer extension (Linux service plan section 8) |
| HDR on Linux: no SDR white level, formats untested | X3's open point; until then an overlay on an HDR output is composited at 80 nits |
| Frame generation and upscaler entries stay empty on Linux | the observers patch Windows libraries; whether they can run inside Wine or read from outside is open and not part of X0-X6 |
| Two CapFrameX layers in every game | measured compatible in either order (section 5); one manifest for both fixes it except in Proton (5.2); merge kept as an option |
| X5 changed shared code that Windows ships: the sRGB output, a ring per swapchain, the main window, lazily made image views, the compute route's first barrier | Windows suites green, and the old and new layer draw the same in `cfx_vk_host` but for live values and the sRGB picture; no game ran with it. Part of the smoke test of X0 |
| Cost of the composite on integrated GPUs (84 to 117 us per frame for two shipped designs at 1280x720 on the UHD 770) | measured at 144 FPS too: 10 % more GPU clocks than a cube alone, no change of the frame rate. A game that fills the integrated GPU was not run; the compositor uploads only changed chart rows |
