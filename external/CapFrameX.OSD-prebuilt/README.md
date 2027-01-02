# CapFrameX.OSD prebuilt binaries

Fallback binaries for the CapFrameX in-game OSD, built from the private
[CXWorld/CapFrameX.OSD](https://github.com/CXWorld/CapFrameX.OSD) repository.

Development builds prefer a sibling `CapFrameX.OSD` checkout, for example
`E:\Code\CapFrameX.OSD` beside `E:\Code\CapFrameX`.
Without that source checkout, builds use these prebuilt managed and native binaries.
Set `CfxOsdSourceDir` to use a different source location; the existing
`CfxOsdSubmoduleDir` override remains supported. Set `CfxOsdFromSource=false` to use
only prebuilts even when OSD sources are available.

## Build provenance

The entries of the 2.0 line come first: its builds are the files of this folder on `release/2.0.0` and its branches. Those of 1.9.4 since
the lines parted follow under a heading of their own, and below them the history both share.

### Images of designs that are gone (2027-01-02, unsigned)

All five native DLLs are new, built from OSD commit `5092555` (`release/2.0.0`) with VS 2026/v145 in `RelWithDebInfo`, x64 and
Win32, in new build folders from clean clones of that commit. The managed DLLs stay as they are. **They are not signed**; a release has to sign
them. The exports and imports and the layer's manifests are the same.

- The renderer kept the images of every design it had drawn until 64 MB were full, as pixels, as a bitmap and as a copy in place. Every frame now
  begins by dropping those that no design holds any more.
- After a repaint that dropped some, the window above the game asks the graphics driver for the buffers it keeps for them, on its own device only.
  Six designs by turns in a program of their own (Arc B390): 191 MB before, 134 now, twice each. The 2.0 service after seven designs: 366 and 320.

Verification: 135 of 135 native tests (core 27, hook 41 and layer 13 per bitness); `design` and `d3d12_host` needed a second run, without other work on
the PC. Three faults planted in the new code each fail `design`. The core for Linux passes its 85 tests on both test PCs. With the 2.0 service every
shipped design and template, at three sizes and twice in a row, is the same picture byte for byte as with the former core (420). Of the 249 overlay
tests of the service 243 pass, among them those that bring the hook into a program: 237 on a desktop nobody sees, the six that need the screen on it.
Four of vkcube and two of RTSS were left out. Not run in a game.

| Updated component | SHA-256 |
| --- | --- |
| native\cfx_osd_core.dll | `B18B286A7A97343EF253BDC0180667E6D8DF5E4A6709A0E2CE200F02E51C7F7D` |
| native\cfx_osd_hook.dll | `502BB93E1301D552E63F009E1202EBC5AED96250FF8E3C24084DFA9CBC20D73A` |
| native\x86\cfx_osd_hook.dll | `B7D26C79193A82643FB97A7687F1B3FC8B174566098AAA675AFED7E25DCAC281` |
| native\vk\cfx_osd_vklayer.dll | `49E8BE3EC0B6BAF10514CDA8A7296527DA2E1323FFA70CE3CF1DD096710C3916` |
| native\vk\x86\cfx_osd_vklayer.dll | `BEBACA9654559815D4A215C4FBFD1FB87086C6C3016CF719B10484CB3DBF4D9E` |

### One field with a search for the sensor of a tile (2026-12-30, unsigned)

Controls and the design model are new, built from a clean clone of OSD commit `7334276041d4d2bb7f16d972032b983800d6c09c`, which merges `main`
(`3da6f60`) into `release/2.0.0`, with .NET SDK 11.0.101: Controls with `dotnet build CapFrameX.OSD.Windows\CapFrameX.OSD.Windows.sln -c Release
--no-incremental` (the `x64` output), the model with the command of its first entry below. **They are not signed**; a release has to sign them.
They are the two changes of 1.9.4 of December 29: the designer has one field with a search for the sensor of a tile, finds the sensor behind the
general keys of templates ("gpuLoad"), and a tile takes unit, decimals and range from a sensor of another kind. The model of the 2.0 service follows
the same rules when a tile gets another sensor. Interop and the native DLLs stay as they are; the copies of the English, Korean and Chinese texts
are updated.

The editor demo passes `--verify` (1,835 checks). `DesignParity` edited the 34 shipped designs with both files: 2,040 edits, no difference.

| Updated component | SHA-256 |
| --- | --- |
| net11.0-windows\CapFrameX.OSD.Controls.dll | `D386F2D3749C7CEFF145E7D95B40DA112D27A1B5C28EA707030BE699A6E1A8B0` |
| net11.0\CapFrameX.OSD.Design.dll | `71283D22E89CCD73543BEEE2AC3D9B436ED60D90A7A3C4DBC756460811C73098` |

### Brazilian Portuguese in the tile designer (2026-12-28, unsigned)

Controls and the design model are new, built from a clean clone of OSD commit `0f771783bac52bd9053bb74faad028459850c975`, which merges `main`
(`73e81df`) into `release/2.0.0`, with .NET SDK 11.0.101: Controls with `dotnet build CapFrameX.OSD.Windows\CapFrameX.OSD.Windows.sln -c Release
--no-incremental` (the `x64` output), the model with the command of its first entry below. **They are not signed**; a release has to sign them.
The only change since `86f092c`: the catalogs `Editor.pt.json` and `Templates.pt.json`, and `pt` in the language list of `OsdLocalization`. It is
the change of 1.9.4. Interop, the native DLLs and `Localization/` stay as they are.

The editor demo passes `--verify` (1,835 checks). `DesignParity` edited the 34 shipped designs with both files: 2,040 edits, no difference. The
designer and language tests of `source/CapFrameX.Test` pass, which list `pt` now. The 2.0 service is English and shows nothing of it.

| Updated component | SHA-256 |
| --- | --- |
| net11.0-windows\CapFrameX.OSD.Controls.dll | `FAEDF84B26B6390EF074337ED80C94D23ED33A9A166E43F670D759AB523B5FE1` |
| net11.0\CapFrameX.OSD.Design.dll | `6B9EEA9A6287628140DE8950D69FDB81C76F59430B32BEA50F20147EDE3E65C6` |

### Text values with the weight of the numbers (2026-12-24, unsigned)

All five native DLLs are new, built from OSD commit `613c944` (`release/2.0.0`) with VS 2026/v145 in `RelWithDebInfo`, x64 and Win32, in new build
folders from a clean checkout of that commit. The managed DLLs stay as they are. **They are not signed**; a release has to sign them. The exports
and imports and the layer's manifests are the same.

- Text values of the classic rows (upscaler version, CPU and GPU name, "N/A") had the regular weight of the group names, while the numbers are
  semi-bold (issue 517). They are measured and drawn with the weight of the numbers now, so a long text is a little wider. It is the change of
  1.9.4 (`83a2116` on `main`).
- The hooks also have the fix of the entry below, and the core and the layers the sources of `95967d9`.

Verification: 135 of 135 native tests (core 27, hook 41 and layer 13 per bitness). The new checks in `row_alignment` fail with the former code. Pictures of
the former and the new core: the 34 shipped designs are the same to the pixel (1,428 results), and of the classic rows (1,344 results) the 480 with text
values and without bold text differ, as meant. In CapFrameX.Test `verify-osd-host-restart` passes all six cases.
Of the service, 120 of 124 overlay tests (the four of vkcube were left out) and the 54 of its previews and rendering pass with these files. The
Vulkan layers were not run in a program beyond the native tests.
**Not built and run on Linux**, which compiles the same source, and not run in a game.

| Updated component | SHA-256 |
| --- | --- |
| native\cfx_osd_core.dll | `6A4C76D9C2CE11E23BD55EE38824BCD17912FB0628CAEFE20A9479AF392F14E3` |
| native\cfx_osd_hook.dll | `20278F12F56CA9CD7DA30683A743896F3583B9F28B0D3D189753C8BBFC47722D` |
| native\x86\cfx_osd_hook.dll | `9DB57C79F109E97067FA56DB3D7B7FF28E93C2C3885130584EB18A3E74B9A3D8` |
| native\vk\cfx_osd_vklayer.dll | `6EE38D4A05DF25A00DCED141B38CEF320FCFD01D554FD0AE1ECC763E565FC9F3` |
| native\vk\x86\cfx_osd_vklayer.dll | `27C0BFD6BB5573EB0111F1BDF41376BBA53FCDCB00C1A19EE0F2944F72C4E090` |

### No reference to the game's queue in its threads (2026-12-24, unsigned)

The two hook DLLs are new, built from OSD commit `95967d9` (`release/2.0.0`) with VS 2026/v145 in `RelWithDebInfo`, x64 and Win32, in new
build folders from an archive of that commit. **They are not signed**; a release has to sign them. The exports and imports are the same.

- With Direct3D 12 the hook remembered the queue each thread of the game last submitted to, and only the end of that thread released it. After
  CapFrameX was closed, or after the game replaced its device, such a thread could hold the last reference to the device and destroy it while it
  ended. With an NVIDIA driver that call never returned, and the thread hung. The references are in one table now: the hook empties it when
  CapFrameX closes, and while it draws it drops the queues the game has released. It is the fix of 1.9.4 (`8c27a23` on `main`).
- Of the commits between `170290d` and this one only `d921fcd` touches the hook's sources, and it changes nothing in a game (see the next entry).
- The core and the Vulkan layers share none of the sources of the fix and stay as they are, and so do the managed DLLs.

Verification: 82 of 82 hook tests (41 per bitness). In CapFrameX.Test `verify-osd-host-restart` passes all six cases on x64 and x86; hooks
built without the fix (`b371fc2`) fail the four that close the game without CapFrameX. Another build of `95967d9` passed the three x64 cases
with a host named like the 2.0 service as well.
`-d3d12-native`, `-late-attach`, `-fsr-routing` and `-xess-routing` pass (x64, Arc B390). Of the 124 overlay tests of the service 120 pass with these
hooks, among them all that bring the hook into a program; the four of vkcube were left out. One test of the hook-free window took no picture
in the full run, because another program's window lay over it, and passed in 3 of 3 repeats. **Not run in a game**, and not with DLSS.

| Updated component | SHA-256 |
| --- | --- |
| native\cfx_osd_hook.dll | `B1540DC0DAE56C4B7E2DD86FFD24B5DD76B1F0E6A6C0B552323D85420F8899F4` |
| native\x86\cfx_osd_hook.dll | `8BF16A2DF7B3A84B596C1C341A94B0F7554C195014C4A8D1D689D0ADD0341B9D` |

### Core and Interop with the corrections of 1.9.4 (2026-12-23, unsigned)

The core (`RelWithDebInfo`, VS 2026/v145, a fresh clone whose tree was that commit) and Interop (`dotnet build -c Release`) are builds of OSD commit
`d921fcd` (`claude/osd-canvas`), which merges `main` (`5f87270`) into the 2.0 line. **They are not signed**; a release has to sign them.

- The core links the C++ runtime statically, as hook and layer do. The former one, built with toolset 14.52, crashes at its first lock on a PC with an
  `msvcp140.dll` from before 14.40. It imports eleven DLLs of the runtime less and is 3.5 instead of 2.2 MB large.
- A new place of the window above the game is applied by the thread that draws, at its next tick, which Interop wakes. Before, the caller moved
  the window and collected the charts itself, beside a scene that was just being rebuilt. The 2.0 service places the window right after every new
  scene, so it could meet that more easily than 1.9.
- The hooks and the Vulkan layers stay those of `170290d`. The commit changes nothing they do: `setPosition` moves no window in a game, and they had the
  static runtime already. Controls and the design model stay those of `86f092c`.

Verification: 131 of 131 native tests of that clone (core 27, hook 39 and layer 13 per bitness). `placement_thread` fails with the behaviour a plain merge would have left. Two threads that do what the service does, a new scene
and its place right after it, ended under AddressSanitizer in `SteppedChartLayer::render` in 3 of 3 runs of 12 s with that behaviour, and ran
through with this one (16,032 ticks, 142 scenes). The 75 exports are the same; so are the pictures of the 35 shipped designs, calm and under stress, and 60
pictures of the Performance Strip in a row, to the pixel. All 20 window tests of the service passed, and a new one in which the window above a test program is moved,
moved while hidden, and given sixty designs with a place each in a few seconds. Not seen above a real game.

| Updated component | SHA-256 |
| --- | --- |
| native\cfx_osd_core.dll | `BE9F608A53A084CB13C100829033F51C72E71810199366D37F23B0212FDC18F8` |
| net11.0-windows\CapFrameX.OSD.Interop.dll | `9ED7D110D1C18FA3E57150205F5F31FD6C6C4488FFC09085AA867AA645B8051C` |

### The counted frame rate reaches the edge of its chart (2026-12-23, unsigned)

All five native DLLs are new, built from OSD commit `170290d` (`claude/osd-canvas`, one commit after `b28b50f`) with VS 2026/v145 in
`RelWithDebInfo`, x64 and Win32, in a fresh clone whose tree was that commit. The managed DLLs stay those of `86f092c`. **They are not
signed**; a release has to sign them. The exports and the layer's manifests are the same as before.

- The curve of the counted frame rate (`framespersecond`, the wide chart of the Performance Strip) flickered at its right end in the
  game's own graph: it ended at its last 50 ms sample, up to 18 px before the edge of that chart, and its end jumped with every sample. It is
  drawn a constant 0.18 s later now (0.23 s in a chart of 320 px), so that all of it is final: every picture reaches the edge, and a
  column keeps the height it was first drawn with. PresentMon's replay reached the edge before as well.
- Between `460C97DA…` and this core lie four more commits (`50633ce`, `43e20bb`, `ad513d1`, `b28b50f`), none of which changes a source of the core.

Verification: 129 of 129 native tests (core 25, hook 39 per bitness, layer 13 per bitness). `scene_core` draws every picture of eight streams of frames on
two chart widths, in the game's own graph and in the replay; with the former code 22 of its 32 runs fail, among them all 16 of the
game's own graph. Pictures of the former and the new core through the preview: in 60 pictures of the strip in a row the end of the curve jumped 58
times before and never now; the other 34 shipped designs, calm and under stress, are the same to the pixel. In our programs with Direct3D 11 and 12, x64 and x86, the curve
ended 4 to 13 px before the grid lines on all 28 pictures of the strip with the hooks from before, and reaches the edge on 8 of 8 with these; in
vkcube it was 4 px open with the former layer and is not with this one (one picture each). 19 of the service's 20 window tests passed. The one that failed,
`A_hook_that_knows_no_such_capframex_is_named`, needs a PC on which no CapFrameX runs, and a 2.0 service did. In The Last Caretaker (Direct3D 12, XeSS frame generation, hook
`336F2AD9…`) the flicker is gone, the owner confirmed on 2026-12-23.

| Updated component | SHA-256 |
| --- | --- |
| native\cfx_osd_core.dll | `A0F11CF2D513FD1804A78320F125547CF2B1F696D76EDB35EB8F6E98F884C645` |
| native\cfx_osd_hook.dll | `336F2AD962833BA901927A05B051A4CC516DDD15E759B05291C56DBD63419E61` |
| native\x86\cfx_osd_hook.dll | `3B363AD91D716A6335714C53DCB08E6355327B6C20F761BCAF6477550C35B7B1` |
| native\vk\cfx_osd_vklayer.dll | `4160983BB08F0D2EAB1D10519FF9BE000D25EC99221C61CF4E700E8AC5CDC8FD` |
| native\vk\x86\cfx_osd_vklayer.dll | `A372490234EF7003EDA15874FB36ECB6E2AB189F69A46BFB2452802689DA8E39` |

### Grid lines that were missing with Direct3D 12 (2026-12-22, unsigned)

The two hook DLLs and the two Vulkan layers are new, built from OSD commit `b28b50f` (`claude/osd-canvas`) with VS 2026/v145 in
`RelWithDebInfo`, x64 and Win32, in a fresh clone whose tree was that commit. The core stays that of `86f092c`: none of the commits since
changes it. **They are not signed**; a release has to sign them. The exports and the layer's manifests are the same as before.

- A chart kept the background of an older panel: grid lines that came or moved with a new one were missing until a text changed. The
  producer hands over the panel first and the chart's copies over it about 3 ms later, and a picture in between laid the old copies over the
  new panel. Seen in 3 of 8 pictures of the Performance Strip in a program with Direct3D 12. The Vulkan layers have the same store of copies
  and so had the same gap; it was not seen there. Direct3D 11 draws its charts another way.
- Also new in all four: the ring of frame times has a name of its own for tests (`43e20bb`). Nothing else changed since `50633ce` in the hooks
  and since `86f092c` in the layers.

Verification: 129 of 129 native tests (core 25, hook 39 per bitness, layer 13 per bitness). `cpu_chart_store` plays the order of the fault, charts
that move, shrink or go, and 60,000 random steps of producer and host; it fails with the former store. With the core of this folder and
the strip at 1920 pixels, without a window: at 60, 144 and 360 FPS 106 of 1,171, 87 of 2,727 and 695 of 6,331 pictures showed something
of an older panel before, none does now. In our program with Direct3D 12, x64 and x86, the grid was on 38 of 38 pictures of the strip; with the hooks
from before it was missing on 7 of 21. `HookHostTests` count its lines from now on. **Not run in a game.**

| Updated component | SHA-256 |
| --- | --- |
| native\cfx_osd_hook.dll | `6941F9B17BCD54B3BBF208C358B446D524AA3EF7BB97468B49F22C354F65115D` |
| native\x86\cfx_osd_hook.dll | `9461445C4675010E1A595A90108CA8F9DDB29102DF85F28DF8F7EB8470D1098A` |
| native\vk\cfx_osd_vklayer.dll | `9B5C5486C2E8EFDC33F182CDE0F5863B2724E239CD4EF06D1B98CB3BDDD32327` |
| native\vk\x86\cfx_osd_vklayer.dll | `23D0045C63A430BC0DA54E3ED20B68A3ECF23CE7F835AB9138A934F73A6B6F7F` |

### The hook wakes up for the 2.0 service (2026-12-22, unsigned)

Only the two hook DLLs are new, built from OSD commit `50633ce` (`claude/osd-canvas`, one commit after `86f092c`) with VS 2026/v145 in
`RelWithDebInfo`, x64 and Win32, in a clone whose tree was that commit. The other DLLs stay those of `86f092c`: the commit changes one
source of the hook (`overlay.cpp`, the name of the program whose life the hook follows), a test and a test program. **They are not signed**;
a release has to sign them.

- The hook draws only while the program it belongs to runs. It knew `CapFrameX.exe`; it knows `CapFrameX.Service.Windows.exe` as well now.
  With the hooks from before, the overlay of the 2.0 service never appears in a game with Direct3D. For CapFrameX 1.9 nothing changes.

Verification: 39 of 39 native tests of the hook per bitness (`design_shm` fails while the x64 and x86 suites run at the same time, since both use the
same test names; alone it passed). In a plain Direct3D 11 and 12 program, x64 and x86, without the shortcut of the test names: asleep without such a
program and beside a `CapFrameX.Service.exe`, awake beside a `CapFrameX.Service.Windows.exe`. The service's `HookHostTests` passed with these hooks. Not
tested in a game.

| Updated component | SHA-256 |
| --- | --- |
| native\cfx_osd_hook.dll | `15207ABE1C1245E2714B695B8AAC9D98ACDE217AD83ABB67B13B7D55805E47CE` |
| native\x86\cfx_osd_hook.dll | `25652B50BB919D38C669CA6432FFAB48D8CD6C5298959E05B48C86324238A5AC` |

### The 2.0 line with the classic rows of 1.9.4 (2026-12-22, unsigned)

All five native DLLs, Interop, Controls and the design model were built from a clean clone of OSD commit
`86f092c96d69ecd683749e0883c1e6b2ed52a60a` (`claude/osd-canvas`, on the 2.0 line), which merges `main` (`46405cf`, with
`c61e7da`, the source of the 1.9.4 binaries) into `release/2.0.0` (`b562732`): the native trees in fresh CMake output directories
(VS 2026/v145, MSVC 19.52.37032, `RelWithDebInfo`, x64 and Win32, Vulkan SDK 1.4.357.0), the managed projects with
.NET SDK 11.0.101 in `Release`. The clone needs a short path: test trees of the layer pass 260 characters. **None of them is signed**; a release has to sign them.

- From `main`, as in 1.9.4: the RTSS parity of the classic rows (raised units per entry, bold text, a text outline, a graph
  without its row, graphs without a frame, no label for a blank group name), one entry feed for the hook and the Vulkan
  layer, the capture trace, and the shorter D3D11 Present path with the visibility from
  `Global\CfxOsdOverlayVisible_State`. Interop has `OsdHost.SetTextStyle`, `OsdEntry.UnitRaised` and `OsdEntry.GraphOnly`.
- From the 2.0 line: the functions the service needs (`cfx_osd_submit_design`, `cfx_osd_preview_set_view`,
  `cfx_osd_preview_get_panel_size`, `cfx_osd_preview_load_design`), and in the layer the main window rule and the overlay on
  `A2R10G10B10` swapchains on the compute route.
- The core exports both sets, 75 functions. The Vulkan layer's version is 3 as in 1.9.4; both manifests and the
  catalogs are byte for byte those of 1.9.4.

Verification: the native CTest suites passed 129 of 129 (core 25, hook 39 per bitness, layer 13 per bitness), `design` with 6,705
checks, the number of `main`. The editor demo passed `--verify` (1,835 checks) and `--verify-native` (1,244 checks for 68
templates). Pictures against a core built from `46405cf`: with this core 52 design files at several zooms and with several
readings (2,192 results) and the classic layout in every text and unit style, four fonts and four zooms (1,344 results), with an
earlier build of the same core sources 184 design files (7,694 results): the same. Against `b562732` only the classic rows
differ, the linked ones of the hybrid designs included: their units stand about a pixel further left. Not tested in a game.

| Updated component | SHA-256 |
| --- | --- |
| native\cfx_osd_core.dll | `460C97DA3B8C513E200243B304507145B0A3EEF0B872BAF161FA94C4E8ECE6E4` |
| native\cfx_osd_hook.dll | `446365FF5A6E5EC8708B5A05AB523FA075973F398BA14BE4C4E2F56E6B9DFF65` |
| native\x86\cfx_osd_hook.dll | `B04CDCBA8A2B0613B1183EEF5B1CFEDF51247DC01B9B39AA5EEBB5FDD45D34EF` |
| native\vk\cfx_osd_vklayer.dll | `25EB413C9C35A8E3F7F079C8AEC8EFC54E34A4F9AC2739E95326F02DC88D20F1` |
| native\vk\x86\cfx_osd_vklayer.dll | `B1D392221C4FB0D37911818C0735E35521D5FB7AE38203B98E184FC20227E6BC` |
| net11.0-windows\CapFrameX.OSD.Interop.dll | `B87B0B5A4DBDEA8DD042CEAC2D961ADCC3C438B62C23B0451578E99A88E84A5E` |
| net11.0-windows\CapFrameX.OSD.Controls.dll | `30C8FC89BAA329D8DE6B99C9101A62E281C3E245030E3F0DE11DDEE4E51DCB02` |
| net11.0\CapFrameX.OSD.Design.dll | `C488613648F7AE2615377C83406906E1A9BD524935741CAC701A1D69A91C5B24` |

Learned compatibility profiles are bound to the hook build hash, so CapFrameX re-verifies learned routes once with these hooks.

### Entries of the 1.9 line since then: not the files of this folder

These are the binaries of `release/1.9.4`. Its hooks do not know the 2.0 service and would sleep beside it for ever, and its core lacks the functions
the service needs. What they mend is in the 2.0 builds above.

#### Images of designs that are gone (2027-01-02)

All five native DLLs (unsigned `RelWithDebInfo`, VS 2026/v145, a fresh clone with new build folders, x64 and Win32) are builds of OSD
commit `015a19e` (`claude/image-cache-1.9`, on top of `main` `3da6f60`). The renderer kept the images of every design it had drawn
until 64 MB were full, as pixels, as a bitmap and as a copy in place. Every frame now begins by dropping those that no design holds any
more, and after a repaint that dropped some the window above the game asks the graphics driver for its buffers, on its own device only.
Six designs by turns in a program of their own (Arc B390), twice each: 173 MB before, 135 now. It is the change `5092555` of the 2.0 line.

Exports and imports are the same; Interop and Controls are unchanged. All 125 native tests pass (core 19, hook 41 and layer 12 per
bitness), among them the new ones of `design`. The 52 templates and starter designs of 1.9.4 are, at two sizes and twice in a row,
the same picture byte for byte as with the former core, and all unit tests of CapFrameX.Test pass with these files. Not measured in the app, and not run in a game.

| Updated component | SHA-256 |
| --- | --- |
| native\cfx_osd_core.dll | `401F3E472E134B2C519693E658F2E6A16FCF2CA64C0CFC09B9959A22CA65DF19` |
| native\cfx_osd_hook.dll | `22928EC1ECD430103BACF077E1C9E1A8764E4D399914C8BEFA38F8D6EFAE5160` |
| native\x86\cfx_osd_hook.dll | `EBA6B1CFD280900FB2E797F0F6889F4E0A89B3332052F1F11F9F79966B7AC5BE` |
| native\vk\cfx_osd_vklayer.dll | `E1C2B4514719AF547C1F4ACDBC84D36B7F3FA9965B517B2E1658C1C230CEF8E8` |
| native\vk\x86\cfx_osd_vklayer.dll | `398A24244172998EE3D2302B068162F3DA7D9F690423A2CD1AE7D4466FD52AAD` |

#### Sensor list that closes, bars with the range of their sensor (2026-12-29)

Controls was rebuilt from OSD commit `379feb15a2d336758a5e64844919c630f272f77a`
(`fix/sensor-list`, a fresh clone) with .NET SDK 11.0.101
(`dotnet build CapFrameX.OSD.sln -c Release --no-incremental`, the `x64` output), which names it as its product version.
A double-click opens the sensor list with the release of the button, so a click beside it closes it again, and a tile
that becomes a bar or a gauge takes unit, decimals and range from its sensor. Interop and the native DLLs are unchanged;
the copies of the English, Korean and Chinese texts are updated. The editor demo's `--verify` passes all 1835 checks.

| Updated component | SHA-256 |
| --- | --- |
| net11.0-windows\CapFrameX.OSD.Controls.dll | `2B2C868AAB1DF34545D90958B8223F23DDBAF2F327EBE0C26E732B163BBDA8A7` |

#### One field for the sensor of a tile (2026-12-29)

Controls was rebuilt from OSD commit `b8c5afc2c59e5b7b3986f5b0a958a1d586685b77` (`feature/sensor-picker`, a fresh
clone) with .NET SDK 11.0.101 (`dotnet build CapFrameX.OSD.sln -c Release --no-incremental`, the `x64` output), which
names `b8c5afc` as its product version. The designer has one field with a search for the sensor of a tile, resolves
the general keys of templates ("gpuLoad") to the sensor of this PC, and takes unit, decimals and range from a sensor
of another kind (`.claude/rules/designer/editing.md`, "The sensor of a tile"). `OsdTelemetrySource` has three new
properties the app sets (`NameTranslator`, `SearchTerms`, `ShortName`), so CapFrameX no longer builds with an older
Controls. Interop and the native DLLs are unchanged; the copies of the English, Korean and Chinese texts are updated.

The editor demo's `--verify` passes all 1835 checks. A build with `/p:CfxOsdFromSource=false` staged exactly this
Controls into the test output and passed the 409 tests of the designer, the tile documents and the mainboard sensors.
No native speaker has read the new texts yet.

| Updated component | SHA-256 |
| --- | --- |
| net11.0-windows\CapFrameX.OSD.Controls.dll | `2D34BE617D33B450EDD91AF76C435F0E6CE3AFE97E59F5FBB709070DE9FACCDD` |

#### Brazilian Portuguese in the tile designer (2026-12-27)

Controls was rebuilt from OSD commit `73e81df1011efeea55f94c76a1fc3be3c805ccf2` (`main`, the merge of
`feature/brazilian-portuguese`, working tree clean) with .NET SDK 11.0.101 (`dotnet build CapFrameX.OSD.sln
-c Release --no-incremental`, the `x64` output), which names `73e81df` as its product version. The only change in
Controls since `917f744`, the build before it: the catalogs `Editor.pt.json` and `Templates.pt.json`, and `pt` in the
language list of `OsdLocalization`. Interop and the native DLLs are unchanged.

The editor demo's `--verify` passes all 1835 checks. In CapFrameX the designer tests, which list `pt` now, pass with
this build and fail with the former one. The editor was seen in Portuguese in the app, the template gallery was not.
No native speaker has read the texts yet.

| Updated component | SHA-256 |
| --- | --- |
| net11.0-windows\CapFrameX.OSD.Controls.dll | `F2F39A7E8DEB7BE02E4FC6914F920634EA13B3F1FE8A8015676FA74955AA486C` |

#### Grid lines that were missing and the end of the counted frame rate (2026-12-23)

The five native DLLs (unsigned `RelWithDebInfo`, VS 2026/v145, a fresh clone) are builds of OSD commit `615d279`
(`claude/chart-ends-and-grid`, on `d03dce5`). Two faults of charts in the game, found in the 2.0 line and mended
there first:

- Grid lines were missing at times with Direct3D 12 until a text changed: a picture between a new panel and the
  chart's copies over it brought the background of the old panel back (`9c44af1`; in the hook since 1.9.3). The
  Vulkan layers share the code. Direct3D 11 draws its charts another way.
- The curve of the counted frame rate, as in the Performance Strip, ended up to 18 px before the right edge of its
  chart and flickered there (`615d279`; since 1.9.2). It is drawn 0.18 to 0.23 s later now and reaches the edge.

Exports and layer manifests are the same; Interop and Controls are unchanged. All 121 native tests pass (core 19,
hook 39 and layer 12 per bitness); the ones for the two faults fail with the former code. The same changes were seen
in a game with the 2.0 service (The Last Caretaker, Direct3D 12); these builds were not run in a game yet.

| Updated component | SHA-256 |
| --- | --- |
| native\cfx_osd_core.dll | `2DA64075A796915F4E33441790B834B29F496C856723702952AD753DA4245160` |
| native\cfx_osd_hook.dll | `1A6882236BF869DF8E716BD1741762E401A2375C7672BAC2B0B5CFAC31C2457A` |
| native\x86\cfx_osd_hook.dll | `75B7417A6E6BB39EE423F28AD6A829809F202C6FB8BD7C10323F40D780B593E0` |
| native\vk\cfx_osd_vklayer.dll | `19EFBF4DCF5FF7B0A95447F4101CCBD0F191090E571B4C1A7888829E0F17F7AB` |
| native\vk\x86\cfx_osd_vklayer.dll | `D771213FF4976456F94626E68B96DFE676B2E95FFAE84CCDC2C8F2AAB3537E83` |

#### Overlay position applied on the render thread (2026-12-23)

The core (unsigned `RelWithDebInfo`, clean rebuild) and Interop (`dotnet build -c Release`) are builds of OSD
commit `82c8fb8` (`fix/set-position-race`, merged to `main` as `d03dce5`, working tree clean). A new position of
the hook-free overlay is stored by the calling thread and applied by the render thread at its next tick, which
Interop wakes. Before, the caller moved the window and rebuilt the chart list itself and could collide with the
render thread (a memory error under AddressSanitizer with two threads in a loop; rare in normal use). The core's
exports are the same. The hooks and the Vulkan layers never had this path and are unchanged, as is Controls. Not
tested in a game.

| Updated component | SHA-256 |
| --- | --- |
| native\cfx_osd_core.dll | `04C9077675636210AFB17CEA11051E14112EC4AB66E06EC518A5838B4A18643B` |
| net11.0-windows\CapFrameX.OSD.Interop.dll | `33691B5BD0A956D0A4C58D69D8F26CBEAFC98939A02CE5098DD174A24EC19C89` |

#### Core with a static C++ runtime (2026-12-23)

The core (unsigned `RelWithDebInfo`, clean rebuild) is a build of OSD commit `0ed0705`
(`fix/core-static-runtime`, on `46405cf`, working tree clean). It links the C++ runtime statically, as the hooks
and the Vulkan layers do. The former core, built with toolset 14.52, crashed at its first mutex lock with an
`msvcp140.dll` from before 14.40 (reproduced with 14.28 and 14.30, in CapFrameX with 14.28). The exports and the
rendered previews are the same. The other binaries are unchanged. Tested in CapFrameX with the hook-free overlay
over a D3D11 test application, not in a game.

| Updated component | SHA-256 |
| --- | --- |
| native\cfx_osd_core.dll | `FD2F7E1BB7F3FA93CEA606E68A7A1610D9774FBC3ECAF3ABD3D607485B27EA4C` |

### The history of both lines, with the first builds for 2.0 in it

### Classic graphs without a frame (2026-12-22)

The five native DLLs (unsigned `RelWithDebInfo`, clean rebuilds) and Interop (`dotnet build -c Release`) are
builds of OSD commit `c61e7da` (`feature/501-graph-frame`, on `5b32a68`, working tree clean). Bit 3 of the text
style flags draws the classic graphs without background, border and inner margin; older binaries ignore it. A
group name of spaces no longer indents its row. The Vulkan layer stays version 3. Controls is unchanged. Not
tested in a game.

| Updated component | SHA-256 |
| --- | --- |
| native\cfx_osd_core.dll | `DD295F3F24F0BED458825936044D94D901A3FC3F7AF655BC3E089EACE71FD258` |
| native\cfx_osd_hook.dll | `795EB712B7ED1E431F7C9367C983F6F33038D8A3ACBE0302F42FCF9E528E4E5B` |
| native\x86\cfx_osd_hook.dll | `18CBCFD0E6F23C3E06785BB7A45C3031891BD63960387C0CEC2BDD101165AC1F` |
| native\vk\cfx_osd_vklayer.dll | `2E90401F5CD0CE601C2A0FAB722BE426F3D35B8C7DE723E2B4052B00E514284A` |
| native\vk\x86\cfx_osd_vklayer.dll | `AEAB2072D4CFD77569A1DEE776BDDACAE2B38E3997FDF98645A1748F9E56A378` |
| net11.0-windows\CapFrameX.OSD.Interop.dll | `DF1ECA0614511C6EB7652BF62006242186F4EAC2C59D882A7DD4FAF2BB20A08F` |

### Cheaper D3D11 Present path (2026-12-21)

The five native DLLs are unsigned `RelWithDebInfo` builds of the sources of OSD commit
`5b32a68e6f43997a1ab809106f6a1923df06ae4d` (`main`, built right before it was committed), which follows
the feed optimizations below. The D3D11 hook uploads its constants only when
they change, saves no scissor, vertex or index state it never touches, asks for the back buffer four times
per second instead of in every Present and reads the overlay's visibility from shared memory
(`Global\CfxOsdOverlayVisible_State`, written by this CapFrameX; with an older one it polls the event as
before). Status and arbiter reads are plain reads; the Vulkan layers share those. The panel's pixels equal
those of the former core in SDR, scRGB and HDR10. Measured with the capture trace in a test application
whose frames empty the CPU caches, on a Ryzen 7 9800X3D and an RX 9070 XT, five alternating runs each: the
hook took 11.1 instead of 13.3 us per Present, and 2.1 instead of 2.9 us (median) while hidden.

| Updated component | SHA-256 |
| --- | --- |
| native\cfx_osd_core.dll | `CC98DE6A01B764240DA804439211AF2D4C9520F1C9BB8AFB6DDA58402403E58D` |
| native\cfx_osd_hook.dll | `E40F6C122096D3677EDA21463FA4BE9139D9FB7D9B9F13E0D547577B0AC5A9B9` |
| native\x86\cfx_osd_hook.dll | `5170D6EEA93AAD159D9E3A2587661555F491169CD6B01318AC9EB9B475CE19FB` |
| native\vk\cfx_osd_vklayer.dll | `C57F3D4528B91CCFD2A53C2BE0E03D52237EBE68B41E3F10AFA43C0C09EFA094` |
| native\vk\x86\cfx_osd_vklayer.dll | `D84FD552FD12D073889B0CE30BDD33087A68C580E7AA9728A6FA5DB2361DC7BC` |

### Shared DX11, DX12 and Vulkan feed optimizations (2026-12-21)

The five native DLLs are unsigned `RelWithDebInfo` builds of the sources later committed as
OSD `752003ebb370a9c841ad5554cfe9ce77b51f0957`. They include direct row layout comparisons,
reuse of value maps, batched ring reads and background retries for a missing design
channel. Both DXGI hooks also reuse the D3D11 device probe within a Present and
poll the host process at most once per 250 ms. The existing diagnostic switches
remain available. The managed prebuilts are unchanged.

| Updated component | SHA-256 |
| --- | --- |
| native\cfx_osd_core.dll | `81D5FD8B8B8031172925BC82B1E83256043D6B8B766B7D72C8E98F8656CCE320` |
| native\cfx_osd_hook.dll | `3235406795A0E820F9B092BC51FF4B311F7826E96D2EC6193A7EE5B2E00C2A9A` |
| native\x86\cfx_osd_hook.dll | `114F7AF59048012F8B388F0AB350F6EBD7C6BA397F6BFB0BF2868EA3AC1F0623` |
| native\vk\cfx_osd_vklayer.dll | `F830709F5F6058F55CF61D4828AE21FF7030FA0DDC3B5273B7729CA0EAF7CC4C` |
| native\vk\x86\cfx_osd_vklayer.dll | `A54A2DA600E6C0143968A969EA0FC9CD33C5653C6A079F4ED41BCDFA6F410871` |

### Opt-in DXGI capture trace, panel freeze and producer tests (2026-12-21)

Both hooks are unsigned development builds from the local OSD checkout at `917f744` with
the uncommitted render trace, seven pre-backup timings, separate D3D11 state timings, panel freeze
and noProducer changes, built with VS 2026 in `RelWithDebInfo`. The core DLL,
Vulkan layers and managed prebuilts are unchanged. See [OSD capture trace](../../OSD_CAPTURE_TRACE.md)
for activation, event definitions and limitations.

| Updated component | SHA-256 |
| --- | --- |
| native\cfx_osd_hook.dll | `7173D51424AAA155F9C4E5B142ED87A995B2AF748264649303B8E8851E4786FB` |
| native\x86\cfx_osd_hook.dll | `AAE35DE223B04E7732AC721D0FB4491779447263917EA42419C9AE9F15FFCD9B` |

### Dropping a group of bars into the designer preview (2026-12-21)

Controls was rebuilt from OSD commit `917f744925d834d34d4a70e229bc773813e8be5b` (`main`, the merge of
`feature/501-rtss-parity` plus one commit, working tree clean) with .NET SDK 11.0.101 (`dotnet build
CapFrameX.OSD.sln -c Release --no-incremental`, the `x64` output), which names `917f744` as its product
version. Until now the prebuilt Controls was the signed 1.9.3 build of `b3587b1`.

- **A group of bars dragged from the palette into the preview** (the core loads) was refused with "Every
  canvas tile needs a position and size."; a double click worked. `PlaceCanvasItem` now gives a new group
  of bars its place and natural size before its bars are laid out (OSD repo CLAUDE.md).

No native source and no Interop source changed since `495a142`, so the five native DLLs and Interop of the
entry below stay current. The Vulkan manifests, the catalogs and the MinHook license are unchanged.

Verification: the editor demo's `--verify` passed 1835 checks with this build, among them the dropped group
(`PointerPlacementVerification`). CapFrameX `release/1.9.4`, Release, built with `/restore
/p:CfxOsdFromSource=false`, staged exactly this Controls into the test output and passed 2143 of 2143 tests
whose name contains `Overlay` (without the `Integration` category); the rest of the suite was not run.

The installed Vulkan layers (`C:\Program Files\CapFrameX\vulkan` and `vulkan\x86`) were replaced on the same
day with the layers of the entry below (`495a142`) and their manifests (`implementation_version` 3); before,
they were the signed 1.9.3 layers with version 2.

| Updated component | SHA-256 |
| --- | --- |
| net11.0-windows\CapFrameX.OSD.Controls.dll | `7AD422A0FF9BE04E7F52367EB403083BDA0D1479D294858DCF3B472CB64AB428` |

This is an unsigned development binary; Dev signs it at the release.

### Classic rows with RTSS parity (2026-12-20)

All five native DLLs were rebuilt from OSD commit `495a142080007e9efd2d1dd3482607cc290286e2` (branch
`feature/501-rtss-parity`: `main` at `2616472` plus 20 commits, working tree clean): the core
(`build`), both hooks (`hook_poc\build`, `hook_poc\build-x86`) and both layers (`vk_layer\build`,
`vk_layer\build-x86`), `RelWithDebInfo`, `--clean-first`, VS 2026/v145 with MSVC 14.52 and Vulkan SDK
1.4.370.0. Interop is the build of `4d1516c` on the same branch, with .NET SDK 11.0.101 (`dotnet build
CapFrameX.OSD.sln -c Release --no-incremental`), which names `4d1516c` as its product version; no Interop
source changed after it. Controls is unchanged, the signed 1.9.3 build: no source it compiles changed
since `b3587b1`. Both Vulkan manifests stay at `implementation_version` 3, byte for byte: the layer
changed in the release that raised it (1.9.4). The catalogs and the MinHook license are unchanged.

What changed, for the classic rows of the CapFrameX renderers (CapFrameX issues 501 and 478; details,
API names and the channel layout: OSD repo CLAUDE.md, "Classic rows: RTSS parity (2026-12)"):

- **An empty group name shows no label**, as in RTSS, also in the row blocks of designs.
- **A graph without its row**: `show_graph` 2 draws the chart and no value cell.
- **Raised units per entry** (v3 entries), their capitals on the digits' first inked row as rasterized;
  the ink of every unit of a column starts after one gap.
- **Bold text and a text outline** of 1 or 2 px; a raised unit keeps a 1 px outline at 2 px.
- **Metrics channel**: the hooks and the layers read the style block (bit7) and the unit-style array.

Verification: 16 of the 17 core CTests pass, `design` and `row_alignment` among them; `chart_gpu_raster`
fails ("retracing a line must not accumulate opacity"), identically on an untouched checkout of `b3587b1`
on this PC, while `chart_gpu_raster_warp` passes. The 38 hook CTests pass on x64 and x86 and the 12 Vulkan
CTests on x64 and x86, all without compiler warnings; the link step of both layers reports LNK4199 for
the same three delay-load options as before. CapFrameX `feature/501-rtss-parity`, Release,
built with `/restore /p:CfxOsdFromSource=false` staged exactly these binaries into the app and test output
and passed 4182 of 4182 tests without the `Integration` category. No game ran with these binaries; the
installed layers and the registry were not touched.

| Updated component | SHA-256 |
| --- | --- |
| native\cfx_osd_core.dll | `A904C88E058F20DDB77E40C93F25456D5061308F5EB888A8BEA87B570593EFF6` |
| native\cfx_osd_hook.dll | `C6623444D985380DFB127D7E4D25EAE6A8937AF1F4A4DD5A0B9C513CCE2ACA5D` |
| native\x86\cfx_osd_hook.dll | `70A4A965AB65DF0338C2050BB340C2B7E66883F73F9DEF2594093A2105FC2C20` |
| native\vk\cfx_osd_vklayer.dll | `27885C3F8CA89A4091A2A2B94A037F77632D7B9E11FFF54C8E1C643DBC6E1B32` |
| native\vk\x86\cfx_osd_vklayer.dll | `0D4D5D63CFCCDD556F978A277AE5F83C9046195489D5DA8D6F5E2F2D52E5630D` |
| net11.0-windows\CapFrameX.OSD.Interop.dll | `147E68DC115936E381A7D2C3B7F8DAEF767EBD6CA1CF4943D7F0E9DD5BBF17EE` |

Learned compatibility profiles are bound to the hook build hash, so CapFrameX re-verifies learned routes
once with these hooks. These are unsigned development binaries; Dev signs them at the release.

### The designer's editing model for the 2.0 service (2026-12-19, new, unsigned)

`net11.0\CapFrameX.OSD.Design.dll` is new; nothing else here changed, and nothing of 1.9 uses it. It was built from a clean clone of OSD
commit `a390df63855745e98e76e99dd065bfeaabc1beee` (`claude/osd-canvas`, on the 2.0 line) with .NET SDK 11.0.101 and is **not signed**; a release
has to sign it.

```powershell
dotnet build CapFrameX.OSD.Shared\src\CapFrameX.OSD.Design -c Release -p:DebugType=none -p:ContinuousIntegrationBuild=true
```

- It is the model of the designer in `CapFrameX.OSD.Controls` without its window, compiled from the same files for any platform:
  the document with its validation, layout and exact export, the snapping rules and the editor's state. The 2.0 service edits overlay designs
  with it on Windows and Linux (`CapFrameX.Service.OverlayEditor`).
- The service takes it when there is no OSD checkout with that project beside this one, or with `CfxOsdFromSource=false`.
- After a change of the model, of the designer's texts or of its logos (`CapFrameX.OSD.Controls`) it has to be rebuilt with Controls.

Verification: two builds gave the same file. `DesignParity` of the OSD repository edited the 69 design files with this DLL and with the signed
Controls of 1.9.3 from this folder: 2,760 edits, no file differs in a byte. With the library in place of the sources all tests
of both service solutions passed (Linux 1,808, Windows 1,510 and 6 skipped), and the Linux service opened, edited and saved a design with it.

| New component | SHA-256 |
| --- | --- |
| net11.0\CapFrameX.OSD.Design.dll | `B440938FE2D747F37AC9DB67EE66326331CFE3D44F394E37C7636B7F6B1AE405` |

### The core for the 2.0 service's previews (2026-12-18, unsigned)

The core alone was rebuilt, from a clean clone of OSD commit `17c71e9b7eeca5c4ae3ef201880b3c22edcd5464`
(`claude/osd-canvas`, on the 2.0 line) in a fresh CMake output directory: VS 2026/v145, MSVC 19.52.37032,
`RelWithDebInfo`, x64. **It is not signed**; the other six files are those of the signed 1.9.3 build below. A release has to sign it.

- The 2.0 service draws previews of overlay designs with it (`CapFrameX.Service.Rendering`) and needs
  `cfx_osd_preview_set_view`, `cfx_osd_preview_get_panel_size` and `cfx_osd_preview_load_design`. The core
  before has none of them, and the service said so in place of a preview. `cfx_osd_submit_design`, which the Vulkan
  layer uses, is exported as well. Nothing is gone: 67 exports before, 71 now; the imports are the same.
- For 1.9 nothing changes. The commit has everything of `b3587b1`, the source of the build below; what OSD's
  `main` has beyond that (up to `2616472`) is in the Vulkan layer only.

The hooks, the layers, Interop and Controls were left as they are. They carry the core sources of `b3587b1`,
which draw the same.

Verification: all 25 core CTests pass, `design` among them with 707 checks (run on its own, see the OSD repo's CLAUDE.md). The same program beside the signed core and
beside this one drew the 34 shipped designs and the 68 gallery templates through the CPU producer and both previews, at
several zooms and with several readings: 4,300 pictures, none differs in a byte. With this folder staged, the
CapFrameX suite passed 4128 of 4128 tests without the `Integration` category, and the Windows service solution 1,439 (6 skipped),
its preview tests with this DLL among them. Neither the app nor the Windows service was started with it.

| Updated component | SHA-256 |
| --- | --- |
| native\cfx_osd_core.dll | `5181C008B922E54BA82080DDAF75F000D6314763928F535B59804250E4B2D7EB` |

### Vulkan layer version 3: _SRGB swapchains, several swapchains (2026-12-18)

Both Vulkan layers were rebuilt from OSD commit `c8d13ab0c4e51987cebb1d8dbc0656f6e52413b2` (`main`, four
commits on `b3587b1`), `RelWithDebInfo`, VS 2026/v145 with MSVC 14.52 and Vulkan SDK 1.4.357.0 (the
signed 1.9.3 build used 1.4.335.0), in the build trees of a fresh worktree (`vk_layer\build`,
`vk_layer\build-x86`). Both manifests carry `implementation_version` 3, from the commit after it,
`2616472`, since the layer differs from the one of 1.9.3. Core, hooks, Interop and Controls are those of
the signed 1.9.3 build: no source they compile changed.

The corrections come from the 2.0 line (OSD `946ebac`, `b5bfd83`), ported by hand, one commit each:

- **`_SRGB` swapchains** (`dd20b33`). The attachment encodes what the shader writes, so the panel was
  encoded twice and looked washed out, in every release up to 1.9.3. The shader decodes first now.
- **Several swapchains in one process** (`59129e1`). The last one to register its staging ring took the
  panel from the others, whose text stood still, also after that window was closed. Every swapchain has
  a ring of its own.
- **Views at the first composite** (`9abb8ff`). The views of all swapchain images were made at the first
  present; with deferred memory allocation (`VK_EXT_swapchain_maintenance1`) that lost the device on
  NVIDIA under Linux.
- **The compute route's first barrier** (`c8d13ab`) left out the stage its submit waits at, so the
  layout transition could run while the game's graphics queue still wrote the frame.

Left out: the 2.0 line's rule which window a panel follows, and its present outside of the device lock
(Linux only).

Verification on an Intel Arc B390 (driver 32.0.101.9175), the layer loaded under a manifest name of its
own beside the installed one (`VK_LOADER_DEBUG=layer` names the DLL the loader took):

- The 12 layer CTests pass on x64 and x86. The core and hook suites were not run.
- `cfx_vk_host --frames 500 --fifo --bright --screenshot`, the panel on an `_SRGB` swapchain against the
  same panel on a UNORM one: 99.16 % of its pixels differed by more than 24 of 255 with the layer of
  `b3587b1`, 0.64 % do with this one (x86: 0.63 %). On UNORM old and new differ in 0.50 %, all of them
  in the frame rate and frame time values and the chart.
- Two windows of one device: with the layer of `b3587b1` the first window kept "55 FPS" while the second
  read 120 and then 30, and still did after the second was closed (no pixel of its text changed); now
  both panels are equal to the pixel at both times, and the first one goes on alone.
- The calls below the layer (`VK_LAYER_LUNARG_api_dump`): 2 of 3 views were made before their image was
  acquired, now none. The deferred allocation itself was not run: this driver has no
  `VK_EXT_swapchain_maintenance1`.
- A frame drawn on the graphics queue and presented from the compute family, with synchronization
  validation: 3 errors `SYNC-HAZARD-WRITE-AFTER-WRITE` in each of three runs before, none in three runs
  now. `cfx_vk_host --validation` reports 0 errors on UNORM, `_SRGB` and through 12 resizes.

One game ran with it: Doom: The Dark Ages on the same PC, 2026-12-18, x64, with CapFrameX 1.9.2.3 and the
DLL below (`layer module` in `cfx_vklayer.log`), the overlay active from 19:39 to 19:44 with six hides (about
four minutes drawn). The
layer drew on the compute route, where the corrected barrier is, for some seconds on the graphics
route, through nine swapchains (window sizes from 1338x859 to 1630x969, formats 44 and 37) and 68 s of FSR
frame generation (provider 3.1.6). All seven verdicts of CapFrameX were `Success`, the log holds no failure,
Windows recorded no crash and no display driver event, and the maintainer reported no problem. At about
100 presents per second the layer took 90 to 96 us of a present (median) and 0.3 ms (p99). The game uses
UNORM formats, one swapchain at a time and no deferred allocation: the faults behind the first three
corrections cannot show in it.

Not checked: an `_SRGB` swapchain in a game, an NVIDIA or AMD GPU, the x86 layer in a game, HDR10 and scRGB
swapchains (the display offers neither).
The installed layers were not touched: a game started with `VK_ADD_IMPLICIT_LAYER_PATH` naming a folder with
the DLL and its manifest takes them before the registered ones (loader 1.4.357, game not elevated), so a Steam
launch option `<script that sets it> %command%` tests a layer without a registration.

| Updated component | SHA-256 |
| --- | --- |
| native\vk\cfx_osd_vklayer.dll | `1B50C5AD80FDE5328EE2A591A84722EF94A9E694D4315A1F102A096849EDE4C0` |
| native\vk\x86\cfx_osd_vklayer.dll | `5F7C488716CCFEF2CEB6238FCBEE77499A0BC526197C041FB760BA6FB18D0BD4` |
| native\vk\cfx_osd_vklayer.json | `6E68D7199966CA4F29673D47B392D5CA90F01F65B30DCF254EF55B5ECC61CEEC` |
| native\vk\x86\cfx_osd_vklayer.json | `6E68D7199966CA4F29673D47B392D5CA90F01F65B30DCF254EF55B5ECC61CEEC` |

These are unsigned development binaries.

### Signed 1.9.3 release build (2026-12-15)

For the CapFrameX 1.9.3 release (build 1.9.3.2) all five native DLLs, Interop and Controls were
rebuilt from a clean checkout of OSD commit `b3587b1bfbb1730548ed56af39a8fe6407e7d9e8` (`main`): the
native trees in fresh CMake output directories (VS 2026/v145, `RelWithDebInfo`, x64 and Win32, Vulkan
SDK 1.4.335.0), Interop in `Release|x64` for `net11.0-windows`, Controls by the CapFrameX Release
build from the sibling checkout. The sources are those of the entries below; the Vulkan layers, which
the entry of 2026-12-15 could not rebuild, are from the same commit now. Every file carries the
CapFrameX publisher's Certum signature (`C0D5481E2ACBB9DD104A825A81EECF55557BA783`) with an RFC 3161
timestamp. Both Vulkan manifests, the catalogs and the MinHook license are unchanged.

Verification, with these binaries (before signing) staged into the test output: the native CTest
suites passed 117 of 117 tests (17 core, 38 per hook bitness, 12 per layer bitness) in the complete
run; in a first run one of the 707 checks of the core's `design` test failed (two full repaints of
the run history tile differed in 2 pixels by up to 8 levels), and six repetitions of that test
passed. The CapFrameX suite passed 4052 of 4052 tests without the `Integration` category.

| Updated component | SHA-256 |
| --- | --- |
| native\cfx_osd_core.dll | `4F825EA992163CE9BAF2154306764022FFC93F9DC24BDF3B68CFD64169719ABF` |
| native\cfx_osd_hook.dll | `552CE069D5142AE31CC945756FFB064E4B92BFC3536724F26BC5FF5A312381B8` |
| native\x86\cfx_osd_hook.dll | `FB4B99133F8908CD289DBB12722B1FA636D4D00534508633736290749B97AE99` |
| native\vk\cfx_osd_vklayer.dll | `EFC1777BB26EB759909D76AFA5AEDE38BD3A873FF86D33B1616C65C44D0F9F82` |
| native\vk\x86\cfx_osd_vklayer.dll | `463AB76CF4A5B154EB65FA3BE7C17D1BCBD418E9C2D73FA72D7501D2B1672DCA` |
| net11.0-windows\CapFrameX.OSD.Interop.dll | `92C99CF60C87576BA5219DA930B662F91688D8CD1711F2B05FFA5406A94A794F` |
| net11.0-windows\CapFrameX.OSD.Controls.dll | `190E453426F29D791EF030AD7FDB8CA63F99EF35064626B0F6F4F294066275F5` |

### Value sizes up to 128, gauge value sizes and larger gauges (2026-12-15)

The core, both hooks and Controls were rebuilt from OSD commit `b3587b1bfbb1730548ed56af39a8fe6407e7d9e8`
(`main`, one commit on `549ac93`; built from the working tree that was committed unchanged right after):
the core (`build`) and both hooks (`hook_poc\build`, `hook_poc\build-x86`), `RelWithDebInfo`,
incremental, VS 2026/v145 with MSVC 14.52, and Controls with .NET SDK 11.0.101 (`dotnet build
CapFrameX.OSD.sln -c Release --no-incremental`), which names `b3587b1` as its product version. The
three native trees had to be configured anew: their caches still named MSVC 14.51, which Visual Studio
no longer has.

- **Value / text size up to 128** (Controls): a metric's, text's, icon's and run history's size is
  10..128 design units instead of 10..72 (`OsdDesignDocument.MinimumValueSize`/`MaximumValueSize`);
  × the largest design scale of 2 that is the renderer's 256. Asked for by a user whose own tool
  creates designs and who scaled whole designs up to get larger values.
- **A gauge's value size** (core and Controls): a gauge drew its value in the theme font size (14 ×
  scale) whatever its size. Its optional `"valueSize"` (`GaugeWidget::valueSize`; the editor's
  `OsdDesignTile.GaugeValueSize`, "Value size" under "Gauge arc", 10..128, MCP `gaugeValueSize`) draws
  it in that size, its line grown around the ring's centre, and shrinks it to the tile's width and the
  diameter. Without it the scene carries no `valueSize` and the gauge draws as before.
- **Larger gauges in a grid** (Controls): a gauge's height, its diameter, goes up to 512
  (`MaximumGaugeHeight`, the renderer's 1024 at scale 2); every other kind but a row block stays at 240.

A Controls build without this change rejects designs with `gaugeValueSize`, a value size above 72 or a
grid gauge above 240; older renderers draw a gauge's value in the theme size.

**The Vulkan layers were not rebuilt.** `vk_layer` needs the LunarG Vulkan SDK, which this PC does not
have. The layers compile the core sources, so the two here (those of 2026-12-13, `553F850B…`,
`45A4BCC6…`) lack the gauge value size: Vulkan games draw a gauge's value in the theme size until they
are rebuilt from `b3587b1` or later on a PC with the SDK. Value sizes up to 128 and larger gauges need
no new layer (its limits are 256 and 1024). The installed layers were not touched. Interop (its
sources are unchanged since `d85a23d`), both Vulkan manifests and the catalogs are unchanged: the new
field takes the existing "Value size" text (`Editor_102`).

Verification: all 17 core CTests pass, among them `design` with 707 checks (the new
`gaugeValueSizeTests`: parsing, export, zoom, range, and in raster pictures a larger, centred value
that shrinks to fit its tile). Of the 38 hook CTests 37 pass on x64 and x86, without compiler warnings;
`hook_log_thread_exit` fails on both because its child process takes longer than 5 s to exit from this
PC's drive D:. The same test built from `549ac93` fails there as well, and both pass in 0.3 s from C:.
The editor demo's `--verify` (1823 checks) and `--verify-native` (1244 checks for 68 templates) passed
with these builds. A CapFrameX Release build of `release/1.9.3` with `CfxOsdFromSource=false` staged
exactly this core and Controls and the unchanged Interop into the test output and ran the tests outside
the `Integration` category: 4051 of 4052 passed, among them the gauge value size and grid height through
the MCP tile document and a whole design file imported over MCP. The failure,
`GenericStarterBindsOnEveryMachineAsTheDesignerBindsIt` for one simulated PC, is the test's export
replacing the `design.json` it had just read (`File.Move` denied, most likely a scanner holding the
file); of two reruns of `OverlayDesignTransferTest` (571 tests) one passed whole, one failed the same
case. Neither the test nor the export changed here.

| Updated component | SHA-256 |
| --- | --- |
| native\cfx_osd_core.dll | `95FDE2514C2B94F4EDC4BE0859C0B4DD79847BCF9530832104786D0794CDF242` |
| native\cfx_osd_hook.dll | `AE85E0D3BEF13FF684340E7B281E2DEF343010BCE49701C110CB81F0CC855491` |
| native\x86\cfx_osd_hook.dll | `883BA891A81CA41314DEBDF8103CA97E6DBA5773FEC45916A60DDAB8806816E2` |
| net11.0-windows\CapFrameX.OSD.Controls.dll | `8C3BFD1BF0CBC070729114FA55FD6ED030CF8704811D672A6362484A7F663C6F` |

Learned compatibility profiles are bound to the hook build hash, so CapFrameX re-verifies learned
routes once with these hooks. These are unsigned development binaries.

### Frame generation telemetry in the Vulkan layer (2026-12-13)

The five native binaries were rebuilt from OSD commit `549ac93e6e06ab5c4223132b7aeea9bf42473a1d`
(`main`, working tree clean) on the RTX 5090 PC: the core (`build`), both hooks (`hook_poc\build`,
`hook_poc\build-x86`) and both layers (`vk_layer\build`, `vk_layer\build-x86`), `RelWithDebInfo`,
incremental, VS 2026/v145 with MSVC 14.52. Against `d85a23d`, the source of the binaries of the fresh
rebuild below, three commits changed native sources:

- **Frame generation telemetry in the Vulkan layer** (`c22c900`). Once the layer activated for the
  target PID it observes FidelityFX, Streamline and the Vulkan evaluation exports of the DLSS and XeSS
  upscalers, counts every `vkQueuePresentKHR` and publishes `Local\CfxOsdVk…V1_<pid>`. CapFrameX's frame
  generation and upscaler entries need it in Vulkan games (CapFrameX CLAUDE.md, "Upscaler and frame
  generation versions, frame generation factor"). The layer compiles the hook's telemetry units, which
  the commit changed so that either host can run them; the hook keeps its mapping names
  (`Local\CfxOsdHook…V1_<pid>`).
- **Present results logged only when they change** (`53cc25b`, layer only). With `CFX_VKLAYER_LOG=1`,
  Doom: The Dark Ages wrote one line per `VK_SUBOPTIMAL_KHR` present before, 36586 lines in 3.5 minutes.
- **The chart layer of a row block that leaves out its graphs** (`7728e0a`), in the core's `Scene.cpp`,
  which the hooks and the layers compile too. The in-game producers rastered the whole panel on every
  chart tick before: 974 instead of 40 rasters per 10 s for a Hybrid Benchmark with a 160 px row block.

Controls and Interop were not rebuilt: no managed source changed since `d85a23d`. The catalogs and both
Vulkan manifests are unchanged.

Verification: 16 of the 17 core CTests pass; `chart_gpu_raster` fails ("retracing a line must not
accumulate opacity"), as it does on this PC's RTX 5090 with unchanged sources (entry of 2026-11-22). The
38 hook CTests and the 12 Vulkan CTests pass on x64 and x86, `vulkan_frame_generation_telemetry` and
`vulkan_present_result_log` among them, all without compiler warnings. The link step of both layers
reports LNK4199 for the same three delay-load options as in the fresh rebuild below. The editor demo's
`--verify` (1811 checks) and `--verify-native` (1241 checks for 68 templates) passed with this core. No
game ran with these binaries. The Doom run of 2026-12-13 recorded in CapFrameX's CLAUDE.md used a build
of `c22c900` on the RX 9070 XT PC.

The installed layers in `C:\Program Files\CapFrameX\vulkan` and `vulkan\x86` of the RTX 5090 PC were
replaced by those of this entry. They hold the only CapFrameX registrations in both HKLM views. The
replaced DLLs (`B3299A4D…`, `CF3E6F09…`, those of the fresh rebuild of 2026-11-22) are in
`backup-pre-vk-fg-telemetry-20261213-104743` beside them. The manifests there were then switched to the
version-2 `cfx_osd_vklayer.json`, as on the RX 9070 XT PC: both registrations name it, and the `_v1`
registrations and files are gone. The `_v1` manifests and exports of both `ImplicitLayers` views are in
`backup-pre-manifest-v2-20261213-105723`. vkcube loaded the installed x64 layer and the x86
`cfx_vk_host` the installed x86 layer.

| Updated component | SHA-256 |
| --- | --- |
| native\cfx_osd_core.dll | `92DD59CD62E191E6BA2E4F252ED457B5470A18DF540A33008B9D4A8150B1C676` |
| native\cfx_osd_hook.dll | `AF969A86AA1F6FE0AEB09241A329CB80F7B0ABC371E8E5322D11171D1BF7EE73` |
| native\x86\cfx_osd_hook.dll | `E66833D52AA3001288CFC996BCC07638C03C60C2CAEE51FC9BB489635343BBE8` |
| native\vk\cfx_osd_vklayer.dll | `553F850BDC75FBEFCF5171789C947622CE63ADB9B7158157995E593A62CBBE50` |
| native\vk\x86\cfx_osd_vklayer.dll | `45A4BCC65ED928E20C4E2C8492305ECF695BE7570CF420227B0EE4AE9C1095FD` |

Learned compatibility profiles are bound to the hook build hash, so CapFrameX re-verifies learned
routes once with these hooks. These are unsigned development binaries.

### Vulkan layer version 2, manifests without `_v1` (2026-12-12)

Both Vulkan manifests carry `implementation_version` 2. They had 1 from the layer's first manifest (OSD
`d64502f`, 2026-07-10) through every release up to 1.9.2, although the layer changed in nearly all of
them. The number is the layer's version: CapFrameX's Info tab reads "Version 2", `vulkaninfo` "version 2".
It rises by one for every release whose layer differs from the previous release's (OSD repo CLAUDE.md,
beside the registration rules). The change was made in the OSD repo's `vk_layer/cfx_osd_vklayer.json`
and copied into both manifests here. No binary changed; the DLLs are those of the entry below.

The manifests are named `cfx_osd_vklayer.json` now, as the OSD build emits them, instead of
`cfx_osd_vklayer_v1.json`. The suffix came with the first installer integration (2026-07-12) as a
"versioned manifest" without a recorded reason, and nothing read it: the loader identifies the layer by
the name inside. The installer's registry components got new GUIDs, since the value names are their key
paths. Every release with the layer (1.9.0 on) purges all `cfx_osd_vklayer*.json` registrations before it
writes its own, so an update from 1.9.2 and a rollback to it both end with one registration per view.
An incremental build removes the `_v1` manifests from an output folder it built before (IncrementalClean;
Visual Studio's Debug build on the development PC did).

On the RX 9070 XT PC (Ryzen 7 9800X3D), the installed layers in `C:\Program Files\CapFrameX\vulkan` and
`vulkan\x86` (the only CapFrameX registrations in both HKLM views) were replaced by the DLLs of the entry
below and by these manifests, under their new name: both registrations name `cfx_osd_vklayer.json`, the
`_v1` registrations and files are gone. The replaced files (`6DC34EF3…`, `FB8E397D…`, those of the entry
of 2026-11-14, and both manifests with version 1) and exports of both `ImplicitLayers` views from before
the rename are in `backup-pre-fresh-1.9.3-rebuild-20261212-092703` beside them. Both loaders report
version 2; vkcube loaded the installed x64 layer and CapFrameX.Test's `cfx_vulkan_x86` the installed x86
layer.

| Updated component | SHA-256 |
| --- | --- |
| native\vk\cfx_osd_vklayer.json | `E74D7E4F4386AFFC2146858F0AEF0DBFC723A8B3CF6CFBBB4D0157783398F680` |
| native\vk\x86\cfx_osd_vklayer.json | `E74D7E4F4386AFFC2146858F0AEF0DBFC723A8B3CF6CFBBB4D0157783398F680` |

### Fresh rebuild for 1.9.3 (2026-12-11)

The whole folder was rebuilt fresh from OSD commit `d85a23d61dcae743a4e07919e14b38aba9f6ea54` (`main`,
working tree clean), the commit of the entry below, on the Panther Lake development PC (Core Ultra X7
358H, Arc B390): all five native trees clean (VS 2026/v145 with MSVC 14.52, `RelWithDebInfo`,
`--clean-first`, x64 and x86), then Controls and Interop (.NET SDK 11.0.100,
`dotnet build CapFrameX.OSD.sln -c Release --no-incremental`), and every file was copied. No source
changed: the native sources are those of `0084f72` (the fresh rebuild of 2026-11-22), the managed ones
those of the entry below. The binaries differ because these builds are not reproducible byte for byte;
Interop now names `d85a23d` as its product version instead of `0084f72`. The catalogs here and both
Vulkan manifests are unchanged.

Verification: all 17 core CTests pass, `chart_gpu_raster` included (on this PC's Arc B390). The 38 hook
CTests and the 10 Vulkan CTests pass on x64 and x86, all without compiler warnings; the link step of both
layers reports LNK4199 for three delay-load options without imports (`d3d12.dll`, `dxgi.dll`,
`windowscodecs.dll`). The editor demo's `--verify` (1811 checks) and `--verify-native` (1241 checks for 68
templates) passed with these builds. A CapFrameX Release rebuild of `release/1.9.3` (`b8ad960c`) with
`CfxOsdFromSource=false` staged exactly these seven binaries into the app output and ran the tests outside
the `Integration` category: 3984 of 3987 passed. The three failures are the `Verify_*` tests of
`PackageSignatureTest`, which fail since `b8ad960c` because its `CX-PresentMon-2.6.1-x64.exe` is not
signed yet.

The installed layers in `C:\Program Files\CapFrameX\vulkan` and `vulkan\x86` of this PC (the only
CapFrameX registrations in both HKLM views) were replaced by those of this entry; the replaced ones
(`392E8A68…`, `C652D122…`, those of the target size entry of 2026-11-22, without the run history
tables) are in `backup-pre-fresh-1.9.3-rebuild-20261211-154304` beside them. vkcube loaded the installed
x64 layer and the x86 `cfx_vk_host` the installed x86 layer; no game ran with these binaries yet.

| Updated component | SHA-256 |
| --- | --- |
| native\cfx_osd_core.dll | `B5E822B53429AEC99F1C4FF96589E4DB1FAC478E4A6F1DBFDF9C79AF0AE213DB` |
| native\cfx_osd_hook.dll | `071396F3E1008818D0E4877A82FC3494D2FD2C089E5E92AD48524D6378CDB17D` |
| native\x86\cfx_osd_hook.dll | `0AE8E619AD00419EF08AB4EE945642ACB45551F3D5B2FF4E5E965EF1B4C75540` |
| native\vk\cfx_osd_vklayer.dll | `8A4D8A38A0B88DBAB612B86C7ACE55C49D4C7A33FE484E377678A1D2C0ADB6B0` |
| native\vk\x86\cfx_osd_vklayer.dll | `CFD2AE2ADCE389CD8D48669DEA31A58543F340A58444626A1C08040D3C176AEA` |
| net11.0-windows\CapFrameX.OSD.Controls.dll | `7F11CF912CF94A0A41790618063E640E2F3D547EA188F154C36885A21B65C990` |
| net11.0-windows\CapFrameX.OSD.Interop.dll | `55994BFEB97EAB935C8408BB2361E56D09003B8503A8BB5CB20C5ECC52256D44` |

Learned compatibility profiles are bound to the hook build hash, so CapFrameX re-verifies learned
routes once with these hooks. These are unsigned development binaries.

### Snapping with alignment guides, group readings and member labels (2026-12-05)

Controls was rebuilt (.NET SDK 11.0.100, `dotnet build CapFrameX.OSD.sln -c Release --no-incremental`)
from OSD commit `d85a23d61dcae743a4e07919e14b38aba9f6ea54` (`main`, working tree clean), four commits
on `0084f72`, the commit of the entry below, and names it as its product version. The changes are
managed only: a moved or resized tile snaps to the other tiles of its level and shows alignment guides
(`OsdTileSnapping`, `OsdSnapGuideLayer`, "Snap to tiles" on the Layout tab, Alt to place freely), the
arrow keys move the selected tiles, a group tile takes the readings of this PC ("Readings of this PC",
`OsdDesignDocument.ReplaceGroupReadings`), and the members of a group can be renamed and numbered. No
native source changed, so the five native binaries stay those of the entry below. Interop stays as
well: its sources are unchanged, and a rebuild differs only in the commit its product version names.
The three editor catalogs for translators were copied along (17 new keys, `Editor_254` removed); the
template catalogs and both Vulkan manifests are unchanged. The installed Vulkan layers need no update.

Verification: the editor demo's `--verify` (1811 checks, 29 of them new in `SnappingVerification`) and
`--verify-native` (1241 checks for 68 templates) passed with this build. A CapFrameX Release build with
`CfxOsdFromSource=false` staged this Controls, the Interop and the native binaries of this folder into
the app and the test output; with them all 3953 tests outside the `Integration` category passed,
`OverlayTileSnappingTest` and `OverlayGroupReadingsTest` among them, as they did in a build from the
sibling sources. The editor was looked at in rendered pictures of a test host; no drag was made by hand
in the running app yet.

| Updated component | SHA-256 |
| --- | --- |
| net11.0-windows\CapFrameX.OSD.Controls.dll | `3EA0A2AAED6932EA9BC0767DCCC65D00FE338C6E77C20D446D657D00C3DC4C2C` |
| Localization\Editor.en.json | `F51940E71A798A91562899F2E76B23BEB03762E1E032DC0B5C9896D6E1792632` |
| Localization\Editor.ko.json | `472AEFEB56319697A22612EEB635DE782D1C577196A286960EDBE9F800EA24BB` |
| Localization\Editor.zh.json | `FC6489862D44EDB8EA685F002687BE647525DEF81C9373B0999156B6F0299A4E` |

These are unsigned development binaries.

### Fresh rebuild of the merge (2026-11-22)

The whole folder was rebuilt fresh from OSD commit `0084f7206c644d422f803f0e942d9726c049eacf` (`main`,
working tree clean), the commit of the entry below: all five native trees clean (VS 2026/v145 with MSVC
14.52, `RelWithDebInfo`, `--clean-first`, x64 and x86), then Controls and Interop (.NET SDK 11.0.100,
`dotnet build CapFrameX.OSD.sln -c Release --no-incremental`), and every file was copied. The sources are
those of the entry below. The native DLLs differ from its binaries because these builds are not
reproducible byte for byte; Controls and Interop now name `0084f72` as their product version instead of
`98d5429` and `b0243d6`. The catalogs here and both Vulkan manifests are unchanged.

Verification: the core CTests pass apart from `chart_gpu_raster`, which fails on this machine's RTX 5090
on unchanged sources as well, and `design_test` runs 689 checks without a failure. The 38 hook CTests and
the 10 Vulkan CTests pass on x64 and x86, all without compiler warnings; the link step of both layers
reports LNK4199 for three delay-load options without imports (`d3d12.dll`, `dxgi.dll`,
`windowscodecs.dll`). The editor demo's `--verify` (1782 checks) and `--verify-native` (1241 checks for 68
templates) passed with these builds. A CapFrameX Release build with `CfxOsdFromSource=false` staged
exactly these seven binaries into the app and the test output and ran the tests outside the `Integration`
category: all 3847 passed.

The installed layers in `C:\Program Files\CapFrameX\vulkan` and `vulkan\x86` of the RTX 5090 PC (the only
CapFrameX registrations in both HKLM views) were replaced by those of this entry; the replaced ones of the
entry below (`2062E51F…`, `C58C5ADF…`) are in `backup-pre-fresh-rebuild-20261122-114747` beside them.
vkcube loaded the installed x64 layer and the x86 `cfx_vk_host` the installed x86 layer; no game ran with
these binaries yet.

| Updated component | SHA-256 |
| --- | --- |
| native\cfx_osd_core.dll | `05493C8F35FC4F15932A17FA2039B1DF0647D9416E8C61F551760F018D38DCD1` |
| native\cfx_osd_hook.dll | `97EBF06F6E6D37A4B3FCAA1258C723D6CF45D553F212CD6C494365C79CC70113` |
| native\x86\cfx_osd_hook.dll | `3AF8C1D224B9BD6E32953C99A9F2102507004D05A8E77606B47CB5E38548D26E` |
| native\vk\cfx_osd_vklayer.dll | `B3299A4D0D266CBE35A1FD4A7D735D98A2C911F28B1FCAADA0EA4C8CA07BEA7E` |
| native\vk\x86\cfx_osd_vklayer.dll | `CF3E6F0936185514AD5192189CC64626B975225C485D82423F11C61AA51ED4EB` |
| net11.0-windows\CapFrameX.OSD.Controls.dll | `0CD7F8CE567A9A670FDE428ABD97C3CB43F747744D97C813FB537589BAA209C7` |
| net11.0-windows\CapFrameX.OSD.Interop.dll | `2F2AE122295532F7682127170321689AA49086AD1F601F71AD2B22CB57C55F87` |

Learned compatibility profiles are bound to the hook build hash, so CapFrameX re-verifies learned
routes once with these hooks. These are unsigned development binaries.

### Run history tables with the in-game target size fix and XeSS-FG in the driver's runtime (2026-11-22)

All five native trees were rebuilt clean (VS 2026/v145 with MSVC 14.52, `RelWithDebInfo`,
`--clean-first`, x64 and x86) from OSD commit `0084f7206c644d422f803f0e942d9726c049eacf` (`main`), the
merge of `98d5429` (run history tables, the first entry below) with `7d8e98d` (target size of in-game
CPU producers and XeSS-FG in the driver's runtime, the entry below that). Both were built on `55d0b6e`,
from different sources, on two PCs; the merge only joined the two new test calls in `design_test`'s
main. The binaries of each entry below lack the other's change; these carry both. Controls stays the
one of the run history entry: the other change touched no managed source, and a rebuild from the merge
differs only in the commit its product version names. Interop, both Vulkan manifests and the catalogs
are unchanged.

Verification: the core CTests pass apart from `chart_gpu_raster`, which fails on this machine's RTX 5090
on unchanged sources as well (it passed on the Arc B390 of the second entry below); `diagnostics_test`
with the `TargetSizeHistory` checks passes. `design_test` runs 689 checks without a failure,
`runHistoryTests` and `cpuProducerPlacementTests` among them. The 38 hook CTests and the 10 Vulkan
CTests pass on x64 and x86, all without compiler warnings; the link step of both layers reports LNK4199
for three delay-load options without imports (`d3d12.dll`, `dxgi.dll`, `windowscodecs.dll`). The
editor demo's `--verify` (1782 checks) and `--verify-native` (1241 checks for 68 templates) passed with
this core. A CapFrameX Release build with `CfxOsdFromSource=false` staged exactly these five binaries,
the Controls and the Interop of this folder into the app and the test output; with them the run history,
frame generation runtime module and upscaling version tests (55) passed, and so did all 3847 tests outside the `Integration` category.

The installed layers in `C:\Program Files\CapFrameX\vulkan` and `vulkan\x86` of the RTX 5090 PC (the only
CapFrameX registrations in both HKLM views) were replaced by those of this entry; the replaced ones of the
run history entry (`057CD2BD…`, `631A15B3…`) are in `backup-pre-target-size-merge-20261122-112904`
beside them. vkcube loaded the installed x64 layer and the x86 `cfx_vk_host` the installed x86 layer; no
game ran with these binaries yet.

| Updated component | SHA-256 |
| --- | --- |
| native\cfx_osd_core.dll | `62A8AC2BD5E5927DA3231178F4CB9665BCB20032E29B836C4E1D8BF13BAFE20F` |
| native\cfx_osd_hook.dll | `3D85B4011CC57858A47EBAD84D40C618F7EEAD5E491DA053CE82863AC8D4F828` |
| native\x86\cfx_osd_hook.dll | `60B8D2E16507E0A3F8F3D86B4118A295EBA95F54D85B4C6A24FDB70696CD1E9B` |
| native\vk\cfx_osd_vklayer.dll | `2062E51FBC40FB65679A6B373F21B115FF00BBB9395CE9457F3671770AC0BD0F` |
| native\vk\x86\cfx_osd_vklayer.dll | `C58C5ADFE23825627BFA7C55B5FEE8543155036E738598180776C5BBD134B3B7` |

Learned compatibility profiles are bound to the hook build hash, so CapFrameX re-verifies learned
routes once with these hooks. These are unsigned development binaries.

### Run history tables (2026-11-22)

All five native trees were rebuilt clean (VS 2026/v145 with MSVC 14.52, `RelWithDebInfo`,
`--clean-first`, x64 and x86) and Controls (.NET SDK 11.0.100, `dotnet build CapFrameX.OSD.sln -c Release
--no-incremental`) from commit `98d5429a329be9dc7ee6351a09c72531c2abe922` (`main`), on `55d0b6e`:
`81dd740` adds the core's `runHistory` widget (`src/core/RunHistory.h`, `Widget.*`, `Config.cpp`,
`Scene.cpp`, the `design_test` cases `run_history.h` and the widget in `partial_repaint.h`'s scene),
`2c31b94` the editor's run history tile (Controls and its editor catalogs), `98d5429` documents both (the
OSD repo's CLAUDE.md, "Run history tables").

- `runHistory` draws a benchmark session from one text reading (`key`, default `runHistoryTable`) in the
  line format of `RunHistory.h` (`RH1`): a title row with the title on the left and, right-aligned, one
  dot per run of the session (accent for a completed run, `bad` for an outlier, the caption color for a
  pending one) and the count "(3/5)"; the captions (Avg, the run history's two metrics, "Δ" and the
  reference metric); `runs` reserved rows (1..20) with dashes for pending runs; the aggregated result.
  Every height is a fixed share of `size`, so a session never changes the tile's height, and the
  overlay zoom scales it like the other widgets. Cores, hooks and layers before this entry reject a
  scene that contains it (unknown widget type).
- The editor's "Run history" tile reserves the room of its runs on the canvas and moves the tiles below
  it when the runs, the text size, the result row or the padding change. A Controls build before this
  entry rejects designs with such a tile. The catalogs here (en, ko, zh) are those of `2c31b94`; the
  other languages are in the DLL.

Interop was rebuilt along but not copied: its sources are unchanged since `b0243d6`. Both Vulkan
manifests and the template catalogs are unchanged.

Verification: the core CTests pass apart from `chart_gpu_raster`, which fails on this machine's RTX 5090
on unchanged sources as well. `design_test` runs 686 checks, among them `runHistoryTests` and the run
history widget in `partial_repaint`'s byte-exact chain of partial repaints. The 38 hook CTests and the
10 Vulkan CTests pass on x64 and x86, all without compiler warnings; the link step of both layers
reports LNK4199 for three delay-load options without imports (`d3d12.dll`, `dxgi.dll`,
`windowscodecs.dll`). The editor demo's `--verify` (1782 checks) and `--verify-native` (1241 checks for
68 templates) passed with these builds. A CapFrameX Release build with `CfxOsdFromSource=false` staged
exactly these five binaries, the Controls and the Interop of this folder into the app and the test
output and ran the tests outside the `Integration` category: all 3845 passed, among them the 21 run
history tests with the inspector's reserved runs moving the tiles below
(`TheRunsPickerOfTheInspectorMovesTheTilesBelowAlong`) and the renderer's pixels of a session.

The installed layers in `C:\Program Files\CapFrameX\vulkan` and `vulkan\x86` of the RTX 5090 PC (the only
CapFrameX registrations in both HKLM views) were replaced by those of this entry; the replaced ones of the entry
of 2026-11-21 (`29B59085…`, `FA2418EB…`) are in `backup-pre-run-history-20261122-111513` beside them.
vkcube loaded the installed x64 layer (`057CD2BD…`); no game ran with these binaries yet.

| Updated component | SHA-256 |
| --- | --- |
| native\cfx_osd_core.dll | `9E6CA6EFA5318DCD3AA2F622C00DC98D66C8F393F3EDE33959717DF8E1B95979` |
| native\cfx_osd_hook.dll | `35133859F2362ED0C4CD67B31DB5F0C5A5598FB8FED63B19084BE96F3106C6FC` |
| native\x86\cfx_osd_hook.dll | `473907B60A29D4B5312AF07D3E9C138E7891A2F8120D17DAE37481BCAB479761` |
| native\vk\cfx_osd_vklayer.dll | `057CD2BDC7B285F576526B6C8ABC2D93F0F45B87ADFDBF0E29D73B02D9ECF993` |
| native\vk\x86\cfx_osd_vklayer.dll | `631A15B392F567EEA0510610E032E59BF2283F9565A55AB7CC1A4DDB84460990` |
| net11.0-windows\CapFrameX.OSD.Controls.dll | `AFF81C058E0A69B87A4D1BC8C6FC3C26E445150AF9D9C773426484467B728089` |
| Localization\Editor.en.json | `FF3B9CCCA90DCCD060EEA63CD4F97A73113BC0C64F39C7E7D941172F0FE677F9` |
| Localization\Editor.ko.json | `6A858978DD50CA8FFF4BB233D5AC75711BE4130BAC23CE0148CCDC54EC96C0C0` |
| Localization\Editor.zh.json | `0E239DDD0E5A367D2302F0E2C8248D56B2EE3A4F21B91308BBD290779ADF2D42` |

Learned compatibility profiles are bound to the hook build hash, so CapFrameX re-verifies learned
routes once with these hooks. These are unsigned development binaries.

### Target size of in-game CPU producers, XeSS-FG in the driver's runtime (2026-11-22)

All five native trees were rebuilt clean (VS 2026/v145 with MSVC 14.52, `RelWithDebInfo`,
`--clean-first`, x64 and x86) from the OSD working tree on commit
`55d0b6e7181525be1a1eee5e42c46ffad2456d22` (`main`) with two changes that were committed after the
build, unchanged, as OSD commits `ea20c863a839740417eaade0ae4b8d587d2a65e0` and
`7d8e98d42084efe2a85b869249cba307e3509b69` (`main`); after the build only the OSD repo's CLAUDE.md
changed, where both are documented:

- **Target size of in-game CPU producers** (`ea20c86`: `src/core/OsdInstance.cpp`, `OsdInstance.h`,
  `Diagnostics.h`; "Resolution-relative sizing"): `setPosition` read the monitor in for the CPU
  producer of the D3D12 hook and the Vulkan layer as for the hook-free window, so every new
  placement (a show, an OLED pixel orbit step) replaced the back buffer with the monitor until the
  next present. In Dying Light: The Beast (D3D12 hook, 1600x900 on a 1920x1200 monitor, "Scale
  with resolution") the target height went 900 -> 1200 -> 900 within 13 ms of the show after
  ALT+O, and the scene was built at 1.11 instead of 0.83 and rebuilt twice (2026-11-21); a
  full-width scene also took the monitor's width. `setPosition` now only stores their placement.
  The extended OSD logging names the setter: the `resolution scale` line of `cfx_osd.log` adds
  the new and the previous size with their sources (`host`, `render target`, `monitor at create`,
  `monitor at placement`, `monitor at display change`) and the time between them, a new
  `full-width target width` line does the same for the relayout of a full-width scene, and the
  D3D12 hook writes `native D3D12 OSD target size A -> B from swapchain P` to `cfxhook.log` (each
  at most 8 lines per 10 s). The hooks and both layers compile the core sources and carry the fix.
- **XeSS-FG in the driver's runtime** (`7d8e98d`: `hook_poc/src/present_hook.cpp`; "XeSS-FG in the
  driver's runtime"): the SDK's `libxess_fg.dll` (1.3.1.78) asks the Intel driver's `igxess_fg.dll`
  whether to hand the frame-generation context over. Driver 32.0.101.9175 (`igxess_fg.dll`
  1.3.3.93) takes it, and the game then presents through the driver's `XefgInterpolationSwapChain`
  while the hook had patched only the unused class of the SDK library: on an Arc B390 the
  vendor-aware route declined every present and never published `EarlyInjectionRequired`
  (2026-11-21). The hook now keeps one set of proxy hooks per implementing module (the SDK library
  and the driver's copy), also hooks the class of the object `GetSwapChainPtr` returns, and drops a
  set when its module unloads. The generic route, on which CapFrameX starts a late attach with
  frame-generation evidence, hooks none of these classes. The ~20 s stalls of the same test runs
  were XeSS-FG compiling its kernels at the first start of an executable, not the hook.

Verification: all 17 core CTests pass, `chart_gpu_raster` included, with `design_test` at 642
checks (its new `cpuProducerPlacementTests` fails three of them without the fix) and the new
`TargetSizeHistory` checks of `diagnostics_test`. The 38 hook CTests and the 10 Vulkan CTests pass
on x64 and x86, all without compiler warnings; the link step of both layers reports LNK4199 for
three delay-load options without imports (`d3d12.dll`, `dxgi.dll`, `windowscodecs.dll`). The editor
demo's `--verify` (1778 checks) and `--verify-native` (1241 checks for 68 templates) passed with
this core. Controls and Interop were rebuilt along (`dotnet build CapFrameX.OSD.sln -c Release`,
.NET SDK 11.0.100) but not copied: no managed source changed since the Controls of the entry
below. Both Vulkan manifests and the catalogs are unchanged.

On this PC (Intel Arc B390 integrated graphics, driver 32.0.101.8724), CapFrameX.Test ran against
these trees, on commit `5bbe10a794afdc6123e9a6b77357ef0ce91fc5ea` (`main`), which adds for the
driver's runtime: a stand-in SDK library that hands every call to the driver's `igxess_fg.dll`
(`stubs/libxess_fg_driver.cpp`), the routing cases `driver-runtime-late-attach` and
`driver-runtime-early-attach`, and a first start of every app without the hook. These passed:
`verify-osd-xess-routing` (all five cases), `verify-osd-xess-application-native`,
`verify-osd-fsr-routing`, `verify-osd-late-attach`, `verify-osd-generic-d3d11`,
`verify-osd-frame-cadence`, `verify-osd-chart-motion`, `verify-osd-fonts` and
`verify-osd-vulkan-learning`. `verify-osd-tiles` passed for D3D11 and D3D12 on x64 and x86; its
Vulkan cases fail on `wrong-target: inactive design was not cleared` as they did before these
changes: the layer has kept its design through a retarget since 2026-10-31 ("Keep the in-game
renderer through a hide"), and the suite still expects it cleared. With the hook of the entry
below, `driver-runtime-late-attach` fails with "Late attach did not publish
EarlyInjectionRequired" and the early attach on the stand-in draws nothing. With the generic driver
32.0.101.9175 installed again over the OEM driver (`igxess_fg.dll` 1.3.3.93, same day), these
binaries passed `verify-osd-xess-routing` (all five cases), `verify-osd-xess-application-native`
and the `xess-real` case of `verify-osd-frame-cadence` (graph 1.00x, 120 FPS, factor 2) as well. In
the early attach `GetSwapChainPtr` returned an object of the driver's class, on which the hook drew,
so the real hand-over is covered, not only the stand-in. A CapFrameX Release build with
`CfxOsdFromSource=false` staged exactly these five binaries into the app and the test output and
ran the tests outside the `Integration` category: all 3824 passed.

The installed layers in `C:\Program Files\CapFrameX\vulkan` and `vulkan\x86` of this PC (the only
CapFrameX registrations in both HKLM views) were replaced by those of this entry; the replaced ones
of the entry below (`29B59085…`, `FA2418EB…`) are in `backup-pre-target-size-20261122-094332`
beside them. vkcube loaded the installed x64 layer and `cfx_vulkan_x86` the installed x86 layer; no
game ran with these binaries yet.

| Updated component | SHA-256 |
| --- | --- |
| native\cfx_osd_core.dll | `F643E5C3C11A81DCADF2D386A6A079BE073B6CD041A53A40537DE75A7B4E09CC` |
| native\cfx_osd_hook.dll | `329C9B5F45CC1C3D5AB9B7C47E9EA9A30A99CDDCC251BDC6483F512691716708` |
| native\x86\cfx_osd_hook.dll | `F1E019949EA4FEE383854D9C2C787468D0DB384A5FC03CD9EFC7736707BFB213` |
| native\vk\cfx_osd_vklayer.dll | `392E8A68B2E524E19BCC024544AC859B4E4CB0AC52DBFBFB4D968F7823E7E1CE` |
| native\vk\x86\cfx_osd_vklayer.dll | `C652D122C355FE46F3A9B837E13D301798EB5DBC9AE351C6847BCB9D9F864A33` |

Learned compatibility profiles are bound to the hook build hash, so CapFrameX re-verifies learned
routes once with these hooks. These are unsigned development binaries.

### Placeholders in empty chart width fields (2026-11-21)

Controls was rebuilt in `Release|x64` for `net11.0-windows` (.NET SDK 11.0.100, `dotnet build
CapFrameX.OSD.sln -c Release --no-incremental`) from commit `55d0b6e7181525be1a1eee5e42c46ffad2456d22`
(`main`, on `7bdafca`). Its sources changed since the Controls of the Simplified Chinese entry
(`0e23a00`) only by this commit: an empty "Graph line width" or "Outline and grid line width" field of a
chart shows the pixel the renderer then draws as a grey placeholder in the field's design units, "0.67
(1 px)" at scale 1.5 (`OsdOnePixelWidthConverter`, the color fields' `StyleDefaultHint`). The empty field
looked as if no width were in use. No text was added, so the localization files here are unchanged, as
are Interop, the native DLLs, both Vulkan manifests and the template catalogs.

Verification: the editor demo's `--verify` (1778 checks) and `--verify-native` (1241 checks for 68
templates) passed with this build. A CapFrameX Release build with `CfxOsdFromSource=false` staged exactly
this DLL, the Interop and the native core of this folder into the test output; the run of the tests
outside the `Integration` category with them had not finished when this entry was committed. Built from
the same sources, the 1993 overlay, starter and tile profile tests passed, among them
`EmptyChartWidthFieldsShowTheOnePixelTheRendererDraws` (the placeholders in the app's theme).

| Updated component | SHA-256 |
| --- | --- |
| net11.0-windows\CapFrameX.OSD.Controls.dll | `50A4BA587D123F97EE7B6C7951E3C0CD7FB908FC93F9967BC9BE3FD9F21DB2E0` |

### Text readings in their value color (2026-11-21)

All five native trees were rebuilt clean (VS 2026/v145 with MSVC 14.52, `RelWithDebInfo`,
`--clean-first`, x64 and x86) from the OSD working tree on commit
`7c236f803e4f209df8e0d5d79ab09ac387675c59` (`main`) with a core change that was committed after the
build, unchanged, as OSD commit `7bdafcae34c23b22b8c8f711d45a1e66bbf35ca0` (`main`):
`src/core/Widget.cpp` (`MetricWidget::shown`) and the new `design_test` case `metric_text_color.h`,
documented in the OSD repo's CLAUDE.md ("Widget colors").

- A metric's text reading (graphics API, process, GPU and CPU name) draws its tile's `valueColor`,
  else `color`, else `theme.subtext`; only the dash of a missing reading always draws
  `theme.subtext`. Before, every text reading drew `theme.subtext`, the design's text color in every
  design the editor saved, so the tile designer's Value color of such a tile changed nothing.
- None of the 48 designs in both repositories looks different: each one's text readings carry the
  design's text color as their value color. A tile whose value color is changed now draws it.

The hooks and both Vulkan layers compile the core sources and carry the change as well. Controls and
Interop were rebuilt along (`dotnet build CapFrameX.OSD.sln -c Release --no-incremental`) but not
copied: their sources are unchanged since `0e23a00` and `b0243d6`, and the rebuilt DLLs differ from
those here only in the commit their product version names. Both Vulkan manifests and the catalogs are
unchanged.

Verification: the core CTests pass apart from `chart_gpu_raster`, which fails on this machine's RTX 5090
on unchanged sources as well. `design_test` runs 639 checks, among them `metricTextColorTests`, two of
whose four checks fail with the previous `Widget.cpp`. The 38 hook CTests and the 10 Vulkan CTests
pass on x64 and x86, all without compiler warnings; the link step of both layers reports LNK4199 for
three delay-load options without imports (`d3d12.dll`, `dxgi.dll`, `windowscodecs.dll`). The editor
demo's `--verify` (1778 checks) and `--verify-native` (1241 checks for 68 templates) passed with these
builds. A CapFrameX Release build with `CfxOsdFromSource=false` staged exactly these five binaries,
the Controls and the Interop of this folder into the app and the test output and ran the tests
outside the `Integration` category: 3822 of 3823 passed. The one failure,
`PresentMonScalars_ReachHttpAndWebsocketBeforeRendererNotification`, timed out after 5 s in the full
run and passed three runs on its own; it reads no native binary.

The installed layers in `C:\Program Files\CapFrameX\vulkan` and `vulkan\x86` (the only CapFrameX
registrations in both HKLM views) were replaced by those of this entry; the replaced ones of the entry
of 2026-11-20 (`26D35F50…`, `F2BD47D8…`) are in `backup-pre-text-value-color-20261121-200324` beside
them. vkcube drew the classic rows through the installed x64 layer, the `<APP>` label in its group
color; no game ran with these binaries yet.

| Updated component | SHA-256 |
| --- | --- |
| native\cfx_osd_core.dll | `74500D2B344835828CEA117B82FB94BF6A982012924B207E4504FB134F0DF75C` |
| native\cfx_osd_hook.dll | `75CC085907D370B7D50D43C5CAC1E029D4F21901E1E84B91D557A16B16B4DC23` |
| native\x86\cfx_osd_hook.dll | `82C3BD3C8675BF979F5F5C6C3B6FF866B88A2BCD96BFDEFEC8372623874E986A` |
| native\vk\cfx_osd_vklayer.dll | `29B5908591612D43A079ACAA2A63D8A32E6F64656253E74785A6D78F514941CA` |
| native\vk\x86\cfx_osd_vklayer.dll | `FA2418EB2E214E9B1BC7F8D2C1DCA6C21A7BE6F051133AA225F2ADBDDCC9502C` |

Learned compatibility profiles are bound to the hook build hash, so CapFrameX re-verifies learned
routes once with these hooks. These are unsigned development binaries.

### Frame generation factor and frame generation recognized from the frame counts (2026-11-21)

All five native trees were rebuilt clean (VS 2026/v145 with MSVC 14.52, `RelWithDebInfo`,
`--clean-first`, x64 and x86) from the OSD working tree on commit
`d2c0b9f538d83aa23cb56abd36731ec40f92c478` (`main`) with the hook change of the entry below and a
second one on top of it: `hook_poc/src/frame_generation_counts.*` (new, part
of the telemetry library, with its test), `frame_generation_telemetry.*` and its test,
`fidelityfx_provider_version.cpp`, `upscaler_runtime_use.*` (comments and a test case),
`present_hook.cpp` and `hook_poc/CMakeLists.txt`, documented in `hook_poc/README.md` and the OSD
repo's CLAUDE.md. Both changes were committed after the build, unchanged, as OSD commit
`7c236f803e4f209df8e0d5d79ab09ac387675c59` (`main`), on top of `0e23a00`, which changed the Controls
only.

- The hook counts the frames that reach the display (native Presents), the application's Presents to
  the swapchain of a frame generation runtime where it hooks that swapchain, and the calls an
  application makes once per frame for its frame generation: `slGetNewFrameToken` of
  `sl.interposer.dll`, the FidelityFX frame generation prepare dispatch and
  `xefgSwapChainTagFrameConstants` of `libxess_fg.dll`. The counters go to
  `Local\CfxOsdHookFrameCountsV1_<pid>` (80 bytes), written by a displayed frame at most four times per
  second. CapFrameX divides them for its "Frame generation factor" entry.
- The control telemetry also takes XeSS-FG and FSR frame generation from these counters while it has
  not seen the application's switch: an application that switched its frame generation on before the
  hook attached may never call the switch again, and the status stayed at N/A for the session. From
  1.5 displayed frames per application frame the runtime is reported as generating, up to 1.25 as
  not; the first control call of the runtime takes over, and the counters never take the technology
  from another runtime.
- `nvngx_dlssg.dll` is never patched. With the evaluation export of DLSS-G 310.7.0 hooked, every
  evaluation failed with `NVSDK_NGX_Result_FAIL_PlatformError` on an RTX 5090 at 2x, 3x and 4x; the
  hooks of this entry and of the entry below leave that library alone.
- `CFX_HOOK_LOG`: `frame counts in 2.0 s: displayed …, proxy presents …, Streamline frames …` every
  2 s while a runtime is called, and `XeSS frame generation generates: seen in the frame counts, …`.

CapFrameX reads the counters with `HookFrameCountsProbe` and measures with
`FrameGenerationFactorTracker`; a hook from before this change has no such mapping, and its
telemetry does not recognize XeSS-FG after a late attach. Core and Vulkan layer sources are unchanged
since `d2c0b9f`. The layers differ from the previous ones in the build timestamps and in
`CFX_VK_COMPATIBILITY_BUILD`, which hashes every `hook_poc` header. Controls was rebuilt along
(`dotnet build CapFrameX.OSD.sln -c Release --no-incremental`) and is byte for byte the DLL of the
entry "Simplified Chinese in the tile designer"; Interop was rebuilt along but not copied (its
sources are unchanged since `b0243d6`). Both Vulkan manifests and the catalogs are unchanged.

Verification: the core CTests pass apart from `chart_gpu_raster`, which fails on this machine's RTX 5090
on unchanged sources as well ("retracing a line must not accumulate opacity"). The 38 hook CTests,
among them the new `frame_generation_counts`, and the 10 Vulkan CTests pass on x64 and x86, all
without compiler warnings; the link step of both layers reports LNK4199 for three delay-load options
without imports (`d3d12.dll`, `dxgi.dll`, `windowscodecs.dll`). The editor demo's `--verify` (1778
checks) and `--verify-native` (1241 checks for 68 templates) passed with these builds. Both hooks
contain the names of the three mappings. A CapFrameX Release build with `CfxOsdFromSource=false`
staged exactly these five binaries, the Controls and the Interop of this folder into the app and the
test output and ran the tests outside the `Integration` category: all 3823 passed, among them
`HookFrameCountsProbeTest` and `FrameGenerationFactorTrackerTest`.

Unlike the entry below, a hook wrote the mappings that were read here: the real frame generation of
CapFrameX.Test (`cfx_d3d12_x64.exe --fg-real …`, the x64 hook injected after the device was ready, the
counters read from another process once per second) ran with this x64 hook for XeSS-FG (the telemetry
unknown for two seconds, then XeSS on; 2.00 displayed frames per application frame) and FSR (FSR on
from the control telemetry; 2.00). With the incremental build of the same sources it also ran for
DLSS 2x, 3x and 4x (241, 360 and 480 displayed frames per 120 Streamline frames, no evaluation error
in the Streamline log), for DLSS 4x and XeSS-FG on the generic route (compatibility flags `0x4`), and
a probe evaluated DLSS Super Resolution 2.2.10 to 310.9.16, Ray Reconstruction and XeSS 2.0.2 through
their SDKs with the hook's upscaler unit armed. No game ran with these binaries yet, and the x86
hook ran in its CTests only.

The installed layers in `C:\Program Files\CapFrameX\vulkan` and `vulkan\x86` (the only CapFrameX
registrations in both HKLM views) were not replaced: they are those of the entry of 2026-11-20
(`26D35F50…`, `F2BD47D8…`), built from the same layer sources.

| Updated component | SHA-256 |
| --- | --- |
| native\cfx_osd_core.dll | `5CF54DC4C385EDDB05B35613412F89E41FCAF518D78588AA6E1517C85BB0A05D` |
| native\cfx_osd_hook.dll | `4DE08640E82C8993952D0013D242620A966F4575D1218F31AB0F65CB506B90E1` |
| native\x86\cfx_osd_hook.dll | `9DA0FED0C150206F11D495F1833C4B69B749A9933B3E618DD35D0E8506468F66` |
| native\vk\cfx_osd_vklayer.dll | `D5A78EB4A5B43317943ACDECF16C49DED12D1D8683CE6D4CB2BBDC05B74527E5` |
| native\vk\x86\cfx_osd_vklayer.dll | `06A217ED261CFF2A81D85CF6EEBA050ED85C00AD61FF1CA66F21FB6A4AD82AF2` |

Learned compatibility profiles are bound to the hook build hash, so CapFrameX re-verifies learned
routes once with these hooks. These are unsigned development binaries.

### Upscaler and frame generation versions from the hook (2026-11-21)

All five native trees were rebuilt clean (VS 2026/v145 with MSVC 14.52, `RelWithDebInfo`,
`--clean-first`, x64 and x86) from the OSD working tree on commit
`d2c0b9f538d83aa23cb56abd36731ec40f92c478` (`main`) with a hook change that was committed later,
together with that of the entry above, as OSD commit `7c236f803e4f209df8e0d5d79ab09ac387675c59`:
`hook_poc/src/fidelityfx_provider_version.*` and `upscaler_runtime_use.*` (new, part of the telemetry
library, each with its test), `frame_generation_telemetry.*`, `present_hook.cpp` and
`hook_poc/CMakeLists.txt`, documented in `hook_poc/README.md` and the OSD repo's CLAUDE.md. The
binaries of this entry were replaced by those of the entry above before they were committed here; its
table records the build this entry verified.

- FSR: the hook observes `ffxDispatch` of every FidelityFX API library and, after a successful upscale
  or frame generation dispatch, asks the library for the provider of that context (`ffxQuery`,
  `GET_PROVIDER_VERSION`). Version and time of the last dispatch go to
  `Local\CfxOsdHookFidelityFxV1_<pid>`.
- DLSS and XeSS: the hook observes the evaluation a game asks for with every frame
  (`NVSDK_NGX_D3D12_EvaluateFeature` and `NVSDK_NGX_D3D11_EvaluateFeature` of `nvngx_dlss.dll` and
  `nvngx_dlssd.dll`, also as the `<id>.bin` the NGX updater downloaded; `xessD3D12Execute` and
  `xessD3D11Execute` of `libxess.dll` and `libxess_dx11.dll`). The time of the last successful
  evaluation and the file version of the library that ran it go to
  `Local\CfxOsdHookUpscalerUseV1_<pid>`.
- A library that is loaded but neither dispatched nor evaluated reports nothing. `CFX_HOOK_LOG` names
  every change (`FidelityFX upscaler provider: …`, `upscaler in use: …`).

CapFrameX reads both mappings for its "Upscaler version" and "Frame generation version" entries
(`HookFidelityFxVersionProbe`, `HookUpscalerUseProbe`); a hook from before this change has neither
mapping. Core and Vulkan layer sources are unchanged since `d2c0b9f`. The layers differ from the
previous ones in the build timestamps and in `CFX_VK_COMPATIBILITY_BUILD`, which hashes every
`hook_poc` header. Controls was rebuilt along (`dotnet build CapFrameX.OSD.sln -c Release
--no-incremental`) and is byte for byte the DLL of the entry below; Interop was rebuilt along but not
copied (its sources are unchanged). Both Vulkan manifests and the catalogs are unchanged.

Verification: the core CTests pass apart from `chart_gpu_raster`, which fails on this machine's RTX 5090
on unchanged sources as well ("retracing a line must not accumulate opacity"). The 37 hook CTests,
among them the new `fidelityfx_provider_version` and `upscaler_runtime_use`, and the 10 Vulkan CTests
pass on x64 and x86, all without compiler warnings; the link step of both layers reports LNK4199 for
three delay-load options without imports (`d3d12.dll`, `dxgi.dll`, `windowscodecs.dll`). The editor
demo's `--verify` (1778 checks) and `--verify-native` (1241 checks for 68 templates) passed with these
builds. Both hooks contain the names of the two mappings. A CapFrameX Release build with
`CfxOsdFromSource=false` staged exactly these five binaries, the Controls and the Interop of this folder
into the test output and ran the tests outside the `Integration` category: all 3799 passed, among them
the readers of both mappings (`HookFidelityFxVersionProbeTest`, `HookUpscalerUseProbeTest`) and
`OverlayDesignerLocalizationTest` with the Chinese catalogs. Those readers are tested against mappings
the tests write themselves: no game ran with these binaries yet, and no test reads a mapping a hook
wrote.

The installed layers in `C:\Program Files\CapFrameX\vulkan` and `vulkan\x86` (the only CapFrameX
registrations in both HKLM views) were not replaced: they are those of the entry of 2026-11-20
(`26D35F50…`, `F2BD47D8…`), built from the same layer sources.

| Updated component | SHA-256 |
| --- | --- |
| native\cfx_osd_core.dll | `DB308F4E87E66A97FD226F225DE53805567B97B5E4D0DC9DCFBC051111400CCC` |
| native\cfx_osd_hook.dll | `D118E3201A3E1C0E57EA71CD39A84308E27BF50B73CAD35B7993A9FD9B5BD249` |
| native\x86\cfx_osd_hook.dll | `B87E259A2900CC91C67D25511A1EAAEA9A272E20B50EA379FC193268261F3053` |
| native\vk\cfx_osd_vklayer.dll | `A4F5908521C64AF2AB1B52E2A9A39B1F76C58B50FC2D521167A68273966A33DE` |
| native\vk\x86\cfx_osd_vklayer.dll | `AEACC19B2CE60AA31EBF8301F81AA066C5EDAEA0FCDD0CB10F6E391A8E2F8D77` |

Learned compatibility profiles are bound to the hook build hash, so CapFrameX re-verifies learned
routes once with these hooks. These are unsigned development binaries.

### Simplified Chinese in the tile designer (2026-11-21)

Controls was rebuilt in `Release|x64` for `net11.0-windows` (.NET SDK 11.0.100,
`dotnet build CapFrameX.OSD.sln -c Release --no-incremental`) from the OSD working tree that is now
commit `0e23a00e60e8239fb9e22f537c64c7e4e1d77abf` (`main`, on `d2c0b9f`, which the DLL's product
version still names): the catalogs `Editor.zh.json` (529 texts) and `Templates.zh.json` (148 texts),
and `zh` in the language list of `OsdLocalization.LoadCatalogs`.
Controls loads a fixed list of languages and shows every other one in English, so a CapFrameX set
to Simplified Chinese (pull request 484) showed the designer and its template gallery in English.

The author of that pull request translated both catalogs and attached them to it as
`CapFrameX-OSD-designer-zh.zip` (SHA-256
`F19270D15BE5554082D987C8DDB4D4A1FC648049170ACF4E5A7C02FF959AE904`); they keep the keys, the order
and the placeholders of the English catalogs. Four texts differ from the attachment:
`Editor_PixelShift` takes the term of `OverlayView_PixelOrbit` in CapFrameX's `zh.json`, and
`Editor_BarThickness`, `Editor_BarVerticalHint` and `Editor_BarOrientationInvalid` name a bar and
its directions with the words of the catalog's other bar texts. `Editor.zh.json` and
`Templates.zh.json` are copied here beside the English and Korean ones. Interop was rebuilt along
but not copied (its sources are unchanged); the native DLLs, both Vulkan manifests and the
catalogs of the other languages are unchanged by this entry.

Verification: a CapFrameX Release build with `CfxOsdFromSource=false` staged exactly this DLL, the
Interop and the native core of this folder into the test output and passed all 3755 tests outside
the `Integration` category, among them `OverlayDesignerLocalizationTest` with `zh` in its languages
(the keys and placeholders of the English catalogs, no key twice, the sidebar tabs at the minimum
editor width). Off-screen renderings of the editor in Chinese (the Tile, Sources, Layout and Style
tabs at 1280 × 900) showed no cut-off label. The running app, the template gallery and the profile
dialogs were not looked at in Chinese yet.

| Updated component | SHA-256 |
| --- | --- |
| net11.0-windows\CapFrameX.OSD.Controls.dll | `8EA440B108A57DE5840D3F20C05CB0692E2B973FEA5BF8F4BED28F9104E0864D` |

### Graph line width of charts (2026-11-20)

All five native trees were rebuilt clean (VS 2026/v145 with MSVC 14.52, `RelWithDebInfo`,
`--clean-first`, x64 and x86) and Controls in `Release|x64` for `net11.0-windows` (`dotnet build
CapFrameX.OSD.sln -c Release --no-incremental`) from commit `d2c0b9f538d83aa23cb56abd36731ec40f92c478`
(`main`, two commits on `96c30d2`): `57f5636` adds the width (`src/core` `ChartGeometry.h`, `Widget.*`,
`Config.cpp`, `Renderer.*`, `ChartLayer.*`, `ScrollChart.cpp`, `OsdInstance.cpp`, `PreviewInstance.cpp`;
`apps/design_test` `chartDataLineWidthTests`; the Controls sources `OsdDesignDocument.Composite`,
`OsdEditorState.Composite`, `OsdTileStyle`, `OsdEditorControl.xaml`; the five `Editor.*.json` catalogs;
the editor demo's `DesignVerification`; the OSD repo's CLAUDE.md), `d2c0b9f` adds `--line-widths` to
`cfx_osd_chart_perf_bench`.

- A chart's `"lineWidth"` (scene units, 0..32) sets the width of its lines, every series and stutter
  threshold alike; `borderWidth` keeps the outline and the grid lines. The width is drawn
  `lineWidth × uiScale`, antialiased and unrounded like the default line, from 0.5 to 8 physical pixels,
  in every raster path: hook-free window, in-game D3D11, the CPU producer of the D3D12 hook and the
  Vulkan layer, the stepped chart layer, the inline lines and the editor preview (× its fit). Without the
  field the line keeps the process-wide width (OsdDebug.json `"chartLineWidth"`, 1 px).
- The cap is the raster's cost: on the 1920 px strip 1.5× a one-pixel line at 2 px, 3× at 4 px, 7× at
  8 px and 24× at 16 px (`cfx_osd_chart_perf_bench --line-widths`).
- The editor edits it as "Graph line width" in a chart's options, above the outline width
  (`OsdDesignTile.ChartLineWidth`, 0.5..8 design units, exported × the design scale), scales it with a
  container, copies it with the tile style and drops it when a chart becomes another kind. The outline's
  validation message now reads "Chart outline width".

`Editor_ChartGraphLineWidth` and `Editor_ChartGraphLineWidthHint` were added in all five languages;
`Editor.en.json` and `Editor.ko.json` are copied here. Interop, both Vulkan manifests and the template
catalogs are unchanged. A Controls build without this change rejects designs that set the width; older
renderers draw such charts with one-pixel lines.

Verification: the core CTests pass apart from `chart_gpu_raster`, which fails on this machine's RTX 5090
on `96c30d2` as well ("retracing a line must not accumulate opacity"); `design` has 634 checks, among them
a flat line's rows in preview bitmaps (one pixel without the field, four at `lineWidth` 4). The 35 hook
and 10 Vulkan CTests pass on x64 and x86, all without compiler warnings. The editor demo's `--verify`
(1778 checks) and `--verify-native` (1241 checks for 68 templates) passed with these builds.
`cfx_vk_host` with the Performance Strip at `lineWidth` 4.5 (`CFX_TEST_DESIGN_FILE`) in a 1262 px window
(uiScale 0.63): the frame rate line covers two full and two partial rows, against one row without the
field, through the build tree's layer and, after the replacement below, through the installed one. A
CapFrameX Release build with `CfxOsdFromSource=false` staged exactly these binaries into the test output
and ran the tests outside the `Integration` category: all 3750 passed, among them
`AChartLineWidthIsATileFieldTheRendererDraws` (the field through the MCP tile document and the renderer's
pixels of a three-pixel line). No game ran with these binaries yet.

The installed layers in `C:\Program Files\CapFrameX\vulkan` and `vulkan\x86` (the only CapFrameX
registrations in both HKLM views) were replaced with these two layer DLLs; their hashes match the
table. They replaced those of the previous entry (`D7FC0133…`, `3A73C144…`), which are kept in the ignored
`temp\vulkan-layer-backup-2026-11-20-96c30d2` of the CapFrameX checkout.

| Updated component | SHA-256 |
| --- | --- |
| native\cfx_osd_core.dll | `499467C0F50C0921BA4C674FB2672761880ACAC26DC6CA7E463D8ACEED2658D7` |
| native\cfx_osd_hook.dll | `3ABABA8CC654A278312ED8B2403FFCFDE45EC7DDCDBAD7708F7EA0B0001C8EE0` |
| native\x86\cfx_osd_hook.dll | `DE9B5519533A41491AE1C938674BF51E7ABC6575EA95CB8888F60DC987C13C10` |
| native\vk\cfx_osd_vklayer.dll | `26D35F50353F3F60FB32A295FA3E9A4B98CAD7A6310647B0B0CBC6C50F2CC184` |
| native\vk\x86\cfx_osd_vklayer.dll | `F2BD47D85AB4B83FA188EAC687A5D00DC2873758E306812379C2BC590E7779FE` |
| net11.0-windows\CapFrameX.OSD.Controls.dll | `9CBEF7517F9A3E1E642E5377058ABAF49A66CF7A5A0272B4E30211993D36795B` |

### Chart outline and grid line width, whole-pixel chart frames (2026-11-20)

All five native trees were rebuilt clean (VS 2026/v145 with MSVC 14.52, `RelWithDebInfo`,
`--clean-first`, x64 and x86) and Controls in `Release|x64` for `net11.0-windows` (`dotnet build
CapFrameX.OSD.sln -c Release`) from the OSD working tree that was committed right after the build as
`96c30d292a3f705ed2bb4e5799d2f067ffa056a7` (`main`, on `ddd102c`): `src/core/Widget.*`, `Config.cpp`,
`apps/design_test` (`chartLineWidthTests` in `counted_framerate.h`), `hook_poc/src/design_test_publisher.h`,
the Controls sources (`OsdDesignDocument.Composite`, `OsdEditorState.Composite`, `OsdTileStyle`,
`OsdEditorControl.xaml`), the five `Editor.*.json` catalogs, the editor demo's `DesignVerification` and
the OSD repo's CLAUDE.md. The hook and Vulkan build trees had to be configured anew: their caches still
named MSVC 14.51, which Visual Studio no longer has. The native DLLs were built a second time the same
day for the frame and label fixes below; Controls is the first build's (the fixes are native only).

- A chart's `"borderWidth"` sets the width of its outline and grid lines, the parts its `borderColor`
  colors: `borderWidth × uiScale`, rounded to whole physical pixels, at least one. A grid line is
  centred on its value and stays inside the plot; the outline is drawn inside the tile, so a frame that
  clips the chart keeps all of it. Without the field both stay one pixel.
- With the field, the plot fill and the outline sit on whole pixels (snapped inward). A full-width scene
  shrunk to fit puts tiles on fractional coordinates: in a 1262 px Vulkan window (uiScale 0.63) the
  Performance Strip's right and bottom chart edges spread over two columns at 62 % and 15 % and looked
  missing in the game.
- Every chart with labelled grid lines: the labels end 8 units from the right edge, as far as the lines
  start from the left one (6 after the line ends for "000"; before, 4 from the edge and 10 after the
  lines, nearly touching a two-pixel outline). A wider label (a four-digit frame rate) takes the room up
  to the outline instead of being cut off. The lowest grid line sits on whole rows like the others; on a
  fractional plot bottom it read grey.
- The editor edits the width as "Outline and grid line width" in a chart's options
  (`OsdDesignTile.ChartBorderWidth`, 0.5..8 design units, exported × the design scale), scales it with a
  container, copies it with the tile style and drops it when a chart becomes another kind. The
  Performance Strip starter uses 1.5.
- The standalone hosts' test publisher (`cfx_vk_host --publish-design`, the D3D hosts) publishes the
  scene file named by `CFX_TEST_DESIGN_FILE` instead of its built-in scene.

`Editor_ChartLineWidth` and `Editor_ChartLineWidthHint` were added in all five languages; `Editor.en.json`
and `Editor.ko.json` are copied here. Interop, both Vulkan manifests and the template catalogs are
unchanged. A Controls build without this change rejects designs that set the width; older renderers draw
their lines one pixel wide and their frames unsnapped.

Verification: all 17 core CTests pass (`design` with 623 checks, among them pixel checks of preview
bitmaps: three-pixel outline and grid lines centred on the rows of the one-pixel ones, a chart at
fractional coordinates whose outline sits on whole pixels at full strength on every edge, the label
distances, a four-digit label drawn whole, every grid line on whole rows), as do the 35 hook and 10
Vulkan CTests on x64 and x86, all without compiler warnings. The editor demo's `--verify` (1772 checks)
and `--verify-native` (1241 checks for 68 templates) passed with the first build. `cfx_vk_host` with the
Performance Strip (`CFX_TEST_DESIGN_FILE`), the build tree's x64 layer (`VK_LOADER_LAYERS_DISABLE=~implicit~`,
`VK_LAYER_PATH`) and a 1262 px window: every edge of both charts at full white on whole pixels, against
135 to 179 on the right and bottom edges with the first build. A CapFrameX Release build with
`CfxOsdFromSource=false` staged exactly these binaries into the test output and ran the tests outside
the `Integration` category: all 3710 passed, among them `PerformanceStripSpansTheScreenWidth`. No game
ran with these binaries yet.

The installed layers in `C:\Program Files\CapFrameX\vulkan` and `vulkan\x86` (the only CapFrameX
registrations in both HKLM views) were replaced with these two layer DLLs; their hashes match the
table. They replaced the first build of this entry (`03C04087…`, `92639AA0…`), which in turn replaced
those of the 2026-11-04 entry (`EC62A1F5…`, `3C9457D1…`). The 2026-11-04 layers and an export of both
HKLM `ImplicitLayers` views are kept in the ignored `temp\vulkan-layer-backup-2026-11-20` of the
CapFrameX checkout.

| Updated component | SHA-256 |
| --- | --- |
| native\cfx_osd_core.dll | `697A32709B77E2469BB425F57F34576FCC36EFF3BA7685D38EA7226632CBFDA8` |
| native\cfx_osd_hook.dll | `1B50AF58DA4A541202A2CD58FD92A8B9184D5B1C1CB38A5DE97ED6BF18C8277F` |
| native\x86\cfx_osd_hook.dll | `39F6FF444DECF68713B42A3845FE0EAC846907BCC89A0ED487708D8E88AE1AFF` |
| native\vk\cfx_osd_vklayer.dll | `D7FC013337AA2F6364AC5BFD815F73337F638FF4C5FE49D9B5948DCF2E623D08` |
| native\vk\x86\cfx_osd_vklayer.dll | `3A73C144D70332C9C168EE661E320F6BB845E55A46E217A3E22634C03C4A957D` |
| net11.0-windows\CapFrameX.OSD.Controls.dll | `C605B2F39D6AEBCD778A38936BF2E37FBCD388799320B1A29F19892038D2FD7E` |

Learned compatibility profiles are bound to the hook build hash, so CapFrameX re-verifies learned
routes once with these hooks. These are unsigned development binaries.

### Several selected tiles, containers from a selection, merged designs (2026-11-15)

Controls was rebuilt in `Release|x64` for `net11.0-windows` (.NET SDK 11.0.100,
`dotnet build CapFrameX.OSD.sln -c Release --no-incremental`) from the OSD working tree that is now
commit `24f29f0021b9f4ba0273ebb835f50db49a2201c7` (`main`; four commits on `b0243d6`, from `5d72a22`
on: the canvas fit, the selection, the merge, the slider halos). Ctrl+click in the preview or the layer
list selects several tiles (`OsdEditorControl.SelectedElements`); "Place into container" puts them
into a new container of exactly their bounding box (`OsdDesignDocument.GroupIntoContainer`), and Remove
takes all of them. `OsdDesignDocument.Merge` and `OsdEditorControl.MergeDesign` add the top-level tiles
of another design below a design's own, with the look their design gave them. "Fit canvas to content"
sits below the canvas height and the width instead of between them and fits both: the width to the
rightmost tile, the height as before. The scroll areas of the inspector reach the card's edges and keep
15 px beside the fields, so the halo a host theme draws around a slider's thumb is whole at both ends
of every slider. `OsdLocalization.ValueLabel` names a widget kind for hosts.
Twelve editor texts were added in all five languages and `Editor_016` names Ctrl + click;
`Editor.en.json` and `Editor.ko.json` are copied here. Interop was rebuilt along but not
copied (its sources are unchanged); the native DLLs, both Vulkan manifests and the template catalogs
are unchanged. `CapFrameX.View` needs this Controls: it calls `MergeDesign`, `SelectedElements` and
`OsdLocalization.ValueLabel`.

Verification: a CapFrameX Release build with `CfxOsdFromSource=false` staged exactly this DLL, the
Interop and the native core of this folder into the test output and passed all 3683 tests outside the
`Integration` category, among them `OverlaySelectionAndMergeTest` (which compares the renderer's pixels
of tiles before and after they go into a container, and of merged tiles with those of their design,
and fits the canvas), the merge tests of `OverlayDesignerProfileHostTest` and
`OverlayInspectorSliderTest`. The maintainer went through the fit button, the selection, "Place into
container", Remove and the merge by mouse in a CapFrameX built from source and found them in order;
the slider halos were looked at in off-screen renderings.

| Updated component | SHA-256 |
| --- | --- |
| net11.0-windows\CapFrameX.OSD.Controls.dll | `C52557ED94AFF46F8A3B0582ACEAD1F05FBFC5ED31EB6691EC8B831ADBC6B170` |

### .NET 11 managed bridge and editor (2026-11-15)

Interop and Controls were rebuilt in `Release|x64` for `net11.0-windows` (.NET SDK 11.0.100,
`dotnet build CapFrameX.OSD.sln -c Release --no-incremental`) from the OSD working tree that is now
commit `b0243d6b760ce6eb466031665de85646a69a54bf` (branch `dotnet-11`, on `aae744d`), which retargets
Interop, Controls and Editor.Demo from `net10.0-windows` to `net11.0-windows`. The managed sources are those
of `095356f`, from which the previous Controls was built, so only the target framework changed. The
folder `net10.0-windows/` became `net11.0-windows/`, and every consuming project path follows it.
Both DLLs are unsigned: the signed .NET 10 Interop of 2026-09-19 is gone, and
`scripts\Sign-ReleasePayload.ps1` signs both in the release payload. The native DLLs, both Vulkan
manifests, the localization files and the template catalogs are unchanged. The SDK reports 16
warnings WFO2000 for getters in `OsdEditorState` that return a new collection; .NET 10 did not have
that analyzer.

Verification: a CapFrameX Release build on .NET 11 with `CfxOsdFromSource=false` staged exactly
these two DLLs and the native DLLs of this folder into the test output and passed all 3648 tests
outside the `Integration` category. The `Integration` category, CapFrameX.Test's D3D and Vulkan
suites and games did not run with these binaries yet.

| Updated component | SHA-256 |
| --- | --- |
| net11.0-windows\CapFrameX.OSD.Interop.dll | `7D41A960AECDEFABA354F17556277040DFCD0017F6DC3B449D927C2EE2F2E885` |
| net11.0-windows\CapFrameX.OSD.Controls.dll | `59F0901273B47CF34BA669D4095CA3969FDC545C749C038EC72A1C377A24A3AE` |

### Less present-thread and producer work, shaders compiled at build time (2026-11-14)

All five native trees were rebuilt clean (VS 2026/v145, `RelWithDebInfo`, `--clean-first`, x64 and
x86) from the clean OSD working tree on `aae744dc6a4cadf48036a4d6a41797642fc9b3f9` (`main`), which
holds four commits on `23e73ae`: `85b2f6a` (present-thread and producer work), `c37e48c` (shaders
compiled at build time), `393a61b` (hook-free window placement) and `aae744d` (documentation).
Interop (still the signed build), Controls, both Vulkan manifests and the template catalogs are
unchanged by this entry. Details and measurements: CapFrameX `dev-plans/Overlay_Game_Impact_DevPlan.md`,
section 18.

- The in-game producer re-rasters the panel only when a tile would draw something else
  (`OsdDebug.json` `"textRaster": "always"` restores the former raster on every text tick), is woken
  only when a rebuild is due and is named "CapFrameX OSD producer". The present thread pushes its
  frames into a lock-free ring, the D3D12 hook's panel frame rides on pooled slots, designs are parsed
  on the producer (`cfx_osd_submit_design_json`), classic rows go over in one call, the SDR white
  level is queried only for HDR, and a dormant hook takes its process snapshot only once CapFrameX's
  visibility event exists. The D3D12 hook and the Vulkan layer write only the line rows of a changed
  chart copy; the D3D12 queue capture locks only when the queue changes.
- `cfx_shader_bake` compiles the HLSL of the D3D11 composite and chart layer and of the D3D12
  composite at build time; hook, layer and core no longer import `d3dcompiler_47.dll`. The `baked_shaders`
  CTest pins the bytecode to a run-time compile of the same sources.
- `presentStats` times `colorInfo`, `designFeed` and `panelUpload` and counts presents above 50 us,
  200 us and 1 ms; verbose logging adds `[diag] producer 10s`.
- The hook-free window skips a placement equal to the last one (`positionFixed`).

Verification: 17 core, 35 hook and 10 Vulkan CTests on x64 and x86 pass, without compiler warnings;
the first commit alone was also built from scratch in a worktree and passed. A CapFrameX Release
build from source staged exactly these five DLLs and passed the 3639 tests outside the `Integration`
category, the `Integration` category elevated (8 of 8) and CapFrameX.Test's D3D11/D3D12 suites
(tiles, fonts, hide-cost, chart-motion, d3d12-native, frame-cadence, late-attach, generic-d3d11,
x64 and x86) and `verify-osd-hookfree-hide.ps1`. The HDR suite did not run (Windows HDR was off), nor
did the Vulkan suites: on this machine Vulkan processes fail their surface query at medium
integrity, and elevated ones ignore `VK_LAYER_PATH`. With the installed layers replaced (below), an
elevated `Measure-CpuLoad.ps1 -Renderer InGame -Scenario InGame-NoSensors,InGame-Design` over vkcube
loaded the x64 layer from Program Files; it activated, composited (`composited=1`, also across a
swapchain recreation) and logged no error, and CapFrameX planned "Vulkan graphics composite". The x86
layer ran in its CTests only. No game ran with these binaries yet.

The installed layers in `C:\Program Files\CapFrameX\vulkan` and `vulkan\x86` were replaced with these
two layer DLLs; their hashes match the table. The replaced ones (the 2026-11-13 entry's) and an export
of both HKLM `ImplicitLayers` views are kept in the ignored `temp\vulkan-layer-backup-2026-11-14` of
the CapFrameX checkout. Before that, the Program Files registrations were active again: a portable
CapFrameX that `scripts\Measure-CpuLoad.ps1` ran from `temp\cpu-load` had registered its own layer
and set both Program Files entries to 1; its entries were removed and the Program Files entries set
back to 0.

| Updated component | SHA-256 |
| --- | --- |
| native\cfx_osd_core.dll | `97879CF249F1E2F770D3A7A5DBC6E095BB9855D4B70653998D4DCDDEA48D2717` |
| native\cfx_osd_hook.dll | `D2493AFFD1FFA469B65A219AB65B7EF40AC427D1B9A23D428C7ADE742C62C56C` |
| native\x86\cfx_osd_hook.dll | `56A77441BA3448729D449BACA8F5169446E4BF71329A63EC186016D534EC0875` |
| native\vk\cfx_osd_vklayer.dll | `6DC34EF3BE52DBA2C45D861667DF6B190ABE643449D895CF7A7305F51F7A8E15` |
| native\vk\x86\cfx_osd_vklayer.dll | `FB8E397D531B5F592A1B692921C75877AC8BB979C17FA5521A9988AB012CACF5` |

Learned compatibility profiles are bound to the hook build hash, so CapFrameX re-verifies learned
routes once with these hooks. These are unsigned development binaries; the release build replaces
them with signed ones.

### Vertical bars and container scaling in the tile editor (2026-11-13)

Controls was rebuilt in `Release|x64` (MSBuild `-t:Rebuild`) from the OSD working tree on
`095356f012a5b631b773ebdbdc6cd94d60c500aa` (`main`), whose Controls and Interop sources are those of
the commit; the tree also held an uncommitted native change of other work, which is in no managed DLL.
A bar tile stands upright with `orientation` `vertical` (it spans its tile's width, the value above
and the label below the track) and a horizontal one takes a `thickness`. A container resizes without
scaling its contents ("Scale contents when resizing" off: the frame stops at the contents), trims to
its contents ("Trim to contents") and, while its contents scale, keeps its proportions so its text
grows and shrinks evenly. The layer list shows the lock boxes in one column. The new editor texts
exist in all five languages; `Editor.en.json` and `Editor.ko.json` are copied here. The native DLLs,
Interop (still the signed build), both Vulkan manifests and the template catalogs are unchanged. A
Controls build without this change rejects designs with a vertical bar or a bar thickness.

Verification: a CapFrameX Release build with `CfxOsdFromSource=false` staged exactly this DLL and the
signed Interop into the test output and passed all 3612 tests outside the `Integration` category,
among them `OverlayBarAndContainerEditingTest` (with the renderer's pixels of both bar directions) and
`OverlayTileListLayoutTest`; the native DLLs in that output were the uncommitted ones of this folder.
The editor changes were also driven by mouse and UI Automation in a CapFrameX built from source.

| Updated component | SHA-256 |
| --- | --- |
| net10.0-windows\CapFrameX.OSD.Controls.dll | `3C9A7B5B2A12E35D799356E97446125D7F3DBA1EE6D81AC845904DBB0C76DB45` |

### Sharper overlay text (2026-11-13)

All five native trees were rebuilt clean (VS 2026/v145, `RelWithDebInfo`, `--clean-first`, x64 and
x86) from the OSD working tree on `44e9468076c08d9a34c0ceb797884ad8b0acaa70` (`main`) with the
native change below, committed afterwards as `23e73aeff80b9918ff367d3b49d8c2f1e2241182`: the new
`src/core/TextRendering.h`, `Renderer.h`, `Renderer.cpp`, `OsdInstance.cpp` and `apps/design_test`
(`text_rendering.h`). The working tree also held the Controls changes committed in between as
`095356f`, which are in no native DLL. Controls (the entry above), Interop (still the signed
build), both Vulkan manifests and the template catalogs are unchanged by this entry.

- `Renderer::begin()` sets DirectWrite rendering params on its target: the system's gamma, contrast
  and ClearType settings with the natural rendering mode. Without params of its own Direct2D let
  DirectWrite choose, and for the grayscale text of every OSD target that was the symmetric mode,
  antialiased in both directions, which spread every horizontal stroke whose edge falls between two
  pixel rows over both. REDLINE's captions (10 design px at scale 0.65 and zoom 110 %, 7 px) read as
  blurred. Natural keeps the outlines on the pixel grid vertically: edge energy per ink 0.82 instead
  of 0.66 on REDLINE's captions, names and values, text widths unchanged. Gamma, contrast, grid fitting
  and whole-pixel layout origins made no measurable difference. `OsdDebug.json` `"textRendering":
  "symmetric"` restores the former look for A/B runs.

Verification: all 16 core CTests pass (`design` with 564 checks, the new `textRenderingTests` among
them: natural params on every target, also after a rebind, symmetric hands back the default, sharper
horizontal edges, same widths), as do the 33 hook and 10 Vulkan CTests on x64 and x86, all without
compiler warnings. A CapFrameX Release build from source staged exactly these five DLLs into the app
and the test output and passed all 3606 tests outside the `Integration` category. No game ran with
these binaries yet.

The installed layers in `C:\Program Files\CapFrameX\vulkan` and `vulkan\x86` (the only registrations
in both HKLM views) were replaced with these two layer DLLs; their hashes match the table. The
replaced ones, the signed 1.9.2 layers of the next entry, are kept in the ignored
`temp\vulkan-layer-backup-2026-11-13` of the CapFrameX checkout.

| Updated component | SHA-256 |
| --- | --- |
| native\cfx_osd_core.dll | `77E157FCC83EC4638B62E87417C84CB7D0A27831C587BC25B0029F4F31254FB7` |
| native\cfx_osd_hook.dll | `B80A1A034576067C58EFF3A0A2A118290BF68A650D63F551E2C15E3872487402` |
| native\x86\cfx_osd_hook.dll | `DAE6A70746ABAD95E5B22618C50EB46CC5CB66AB4E871743E01E6CFE4857E880` |
| native\vk\cfx_osd_vklayer.dll | `01A4D8A8935674C5249183E317701380303AB8BAAB516872B7662C24C2A8E3A5` |
| native\vk\x86\cfx_osd_vklayer.dll | `46BF250588C37CB8528B3C3D6094F9123A919F23BAE4984664BDD8CA4A55EB10` |

Learned compatibility profiles are bound to the hook build hash, so CapFrameX re-verifies learned
routes once with these hooks. These are unsigned development binaries; the release build replaces
them with signed ones.

### Signed 1.9.2 release build (2026-11-11)

For the CapFrameX 1.9.2 release (build 1.9.2.4) all five native DLLs, Interop and Controls were
rebuilt from a clean checkout of OSD commit `44e9468076c08d9a34c0ceb797884ad8b0acaa70` (`main`): the
native trees in fresh CMake output directories (VS 2026/v145, `RelWithDebInfo`, x64 and Win32, Vulkan
SDK 1.4.335.0), Interop in `Release|x64` for `net10.0-windows`, Controls by the CapFrameX Release
build from the sibling checkout. The sources are those of the entries below; only the build and the
signatures are new. Every file carries the CapFrameX publisher's Certum signature
(`C0D5481E2ACBB9DD104A825A81EECF55557BA783`) with an RFC 3161 timestamp. Both Vulkan manifests, the
catalogs and the MinHook license are unchanged.

Verification, with these binaries (before signing) staged into the test output: the native CTest
suites passed 102 of 102 tests (16 core, 33 per hook bitness, 10 per layer bitness), the CapFrameX
suite 3531 of 3537 (6 skipped without elevation), and the elevated PresentMon integration tests
6 of 6 in the two final runs.

| Updated component | SHA-256 |
| --- | --- |
| native\cfx_osd_core.dll | `CB5F183FB1ABBE6AA5BB4CF28929ECEDCAB0BCC3321870244CF395FE6BDB35C2` |
| native\cfx_osd_hook.dll | `60E168181EB2C8C678B4CDF8F8693CB3BCC08D8FF85F8B88BCD710EC8D22BA89` |
| native\x86\cfx_osd_hook.dll | `DA609F53CEEF5B5580B0ADDF9F81A1AE14B3B8FF7375190C6CF15480420B1F16` |
| native\vk\cfx_osd_vklayer.dll | `D53C15469E2B8A8DE2F8ECC86E84CCEBA00B9442982C0E4F20BD1E742672E863` |
| native\vk\x86\cfx_osd_vklayer.dll | `98B945BADCDEDFA080D381F0AB5879F8AD51849EC6F9638CBEDD747527F15BC3` |
| net10.0-windows\CapFrameX.OSD.Interop.dll | `AFED570D9C0723CEE147E2B89836D0F3105A1ABC6628B71078FC487F732A33F3` |
| net10.0-windows\CapFrameX.OSD.Controls.dll | `279F0DCA724201EA493A901D07D56E7CC67DD18F741AD9C62717FCD57C3A1026` |

### Ryzen badges for every tier (2026-11-10)

Controls was rebuilt in `Release|x64`, .NET 10 (`dotnet build CapFrameX.OSD.sln -c Release
--no-incremental`), from the OSD working tree on `08d249fffae87f76f2b0e427f15faba04c3d44f5` (`main`)
that was committed right after the build as `44e9468076c08d9a34c0ceb797884ad8b0acaa70`. The palette's single "Ryzen badge" (`ryzenBadge`, a
Ryzen 5 9600X: housing, model lettering and tier numeral) became three badges, `ryzen5Badge`,
`ryzen7Badge` and `ryzen9Badge` (`OsdHardwareBadgePresets`): a container with the housing and
wordmarks and the tier numeral as two image layers. They have no model layer, so a badge fits every
CPU of its tier. `Resources/HardwareBadges/Ryzen-9600X-Model.png` was removed; `Ryzen-7-Tier.png`
(taken from CapFrameX's former 9800X3D starter) and `Ryzen-9-Tier.png` (90 × 80, rendered with WPF
from the path of CapFrameX's `Resources/OverlayGraphics/AMD/Ryzen-Badge/Ryzen-9-Tier.svg`) were
added. `Editor_RyzenBadge` and `Editor_RyzenBadgeTier` take the tier as `{0}` in all five languages,
`Editor_RyzenBadgeModel` was removed; `Editor.en.json` and `Editor.ko.json` are copied here. A design
holds one badge: its JSON stores the 640 × 640 housing three times (about 574 KB per badge), so a
second one exceeds the 1 MB limit. The native DLLs, Interop (still the signed build), both Vulkan
manifests and the template catalogs are unchanged.

Verification: a CapFrameX Release build with `CfxOsdFromSource=false` staged exactly this DLL, the
signed Interop and the prebuilt core into the test output and passed 3511 of the 3514 tests outside
the `Integration` category, among them the 13 tests of `OverlayHardwareBadgeTest` (every tier in the
palette, its layers, frames and images, placement in grids, canvases and containers, undo); the three
`PackageSignatureTest` cases fail because the newest `CX-PresentMon-*.exe` in the repository
(`9855474a`) is not signed. A build from source passed the same tests.

| Updated component | SHA-256 |
| --- | --- |
| net10.0-windows\CapFrameX.OSD.Controls.dll | `43E5F23564ABBB2D0C0D441E9BAFC2470DAFB41DDA435AB9C54602F5C113EE9F` |

### Hook-free root repaints only changed tiles; the Vulkan layer keeps its chain through a hide (2026-11-10)

All five native trees were rebuilt clean (VS 2026/v145, `RelWithDebInfo`, `--clean-first`, x64 and
x86) from the sources of OSD commit `e80ab37ea62585c953958a45136c92e9a370da69` (`main`). They were
built from the working tree before it was committed; the sources were not changed in between. Since
the previous entry (`ece67a6`) the tree also holds the commits
`82eaeafa7120deae0ccbf270b512eccd70973f32` (Vulkan layer),
`25659fce592f526b509b3ec02688f56a3f40c89a` (hook-free diagnostics) and `c1ad7f8` (a probe program,
in no DLL). Controls, Interop (still the signed build), both Vulkan manifests (the build's copies
differ in line endings only) and the template catalogs are unchanged.

- **Hook-free window (`e80ab37`).** The root surface keeps what it drew, and a tick repaints and
  presents only the tiles that would draw something else: every widget that shows values has a
  signature of what it draws, the renderer records the rectangle a tile paints from its values, and
  those rectangles go to `Present1` on a root swap chain that is now `FLIP_SEQUENTIAL` (the back
  buffer is brought up to date from the front buffer first). Content that changes no tile repaints
  nothing. Every present of the window costs the game below GPU time, and a tile design repainted
  its whole root with every design snapshot. `OsdDebug.json` `"hookFreeRepaint"` (`"legacy"`,
  `"skip"`, `"partialPresent"`, default `"partial"`) keeps the former behavior for A/B runs and is
  read again at every show. The `tick 10s` line splits content marks by feed and repaints by reason,
  kind and cost. Details: the OSD repo's CLAUDE.md, "Hook-free root: retained surface, partial
  repaint"; CapFrameX's part (one update of the tile values per OSD refresh) needs no new core.
- **Hook-free diagnostics (`25659fc`).** `OsdDebug.json` `"hookFreeWarp"` creates the hook-free
  device as WARP, `"hookFreeGpuPriority"` sets the GPU thread priority of the hardware device, and
  the `tick 10s` line reports the GPU time of the overlay's own root repaints and chart updates
  (`rootGpu=`, `chartGpu=`).
- **Vulkan layer (`82eaeaf`).** A soft hide (ALT+O, "Auto hide while capture") stops the drawing and
  keeps the present's semaphore chain with an empty submit. Going straight to the game's semaphores
  changed how the frame reaches the driver at the frame the capture starts: in Doom: The Dark Ages
  (RTX 5090, frame generation) 4 of 5 auto-hidden captures lost the even spacing of 1 to 3 frame
  pairs. `"vkNoHideChain"` (or `CFX_VK_NO_HIDE_CHAIN`) restores the former hide. A hide no longer
  applies the zeroed flags of its snapshot, which reset zoom, font and graph source and cost two
  scene rebuilds at every show; the frametime ring is reopened when a target switch recreated it;
  the layer log keeps one file handle per process instead of opening the file for every line (150
  to 200 us each, inside the game's present).
- **Shared code** that hooks and layers compile too (`e80ab37`): a scaled image is drawn once into
  a bitmap of whole target pixels and copied from there, because a scaled draw came out one step
  lighter or darker under another clip; `measureText` caches its results; a chart that draws its
  lines with the panel builds them before its frame, which then shows their scale; widgets store
  the signature of what they drew. The in-game renderers repaint at their text cadence as before.

Verification: 15 of the 16 core CTests pass (`design` with 547 checks, among them chains of partial
repaints that match full repaints byte for byte on the CPU raster and on WARP; `diagnostics` and
`hook_free_pacing` with the new cases). `chart_gpu_raster` fails on this machine as in the entry of
2026-10-24. The 33 hook and 10 Vulkan CTests pass on x64 and x86, all without compiler warnings; the
Vulkan layer links with the LNK4199 notes as before. On the incremental build of the same sources the
chains also ran over the 29 starter templates the native loader accepts and a saved FUSION profile
(114 chains; on the hardware device single antialiased corner pixels differ by up to 5 of 255 in two
designs, which the test allows there only). A CapFrameX Debug build from source staged exactly these
five DLLs into the app and the test output. Its tests outside the `Integration` category passed 3505
of 3517 in a run during which Visual Studio rebuilt the same output: nine record file tests found
`TestRecordFiles` empty and pass on a rerun with the native render tests (51 of 51); the three
`PackageSignatureTest` cases fail because the newest `CX-PresentMon-*.exe` in the repository is not
signed. The evening before, on the incremental build of the same sources, 3514 of 3517 passed. A
build with `CfxOsdFromSource=false` was not run. One capture ran in Doom with the hook-free changes
(2026-11-10, `dev-plans/HookFree_Partial_Repaint_DevPlan.md`, section 16.8); the user confirmed the
Vulkan layer fix in Doom on 2026-11-09 with a build of the same layer sources.

The installed layers in `C:\Program Files\CapFrameX\vulkan` and `vulkan\x86` (the only registrations
in both HKLM views) were replaced with these two layer DLLs; their hashes match the table. The
replaced ones (`42730108…`, `4C5CEE1C…`, a build of 2026-11-09 from the working tree with the layer
fix, not one of this document's entries) are kept in the ignored `temp\vulkan-layer-backup-2026-11-10`
of the CapFrameX checkout.

| Updated component | SHA-256 |
| --- | --- |
| native\cfx_osd_core.dll | `B8F7838FBEE8AB347C828C432BB158B0533457FDCD84504D3D504CE4148CC32B` |
| native\cfx_osd_hook.dll | `24494CEF215BFF37156F0E27A633991213BF4E6F1B6D80A1D4881420E2131A2F` |
| native\x86\cfx_osd_hook.dll | `937762E545D6E1B71B890BA560C6598A4A5E0173D81710BB3A6964DB5A2373B5` |
| native\vk\cfx_osd_vklayer.dll | `CE9D05F7009A6EC091BBA1B7918689A19234FBC7FB2ED7E170F8C76FE14F01E1` |
| native\vk\x86\cfx_osd_vklayer.dll | `D1D83484EB008574D60D5E34ACDEA842D156EB346888291C4CA9C6F7EE005129` |

Learned compatibility profiles are bound to the hook build hash, so CapFrameX re-verifies learned
routes once with these hooks. These are unsigned development binaries.

### Values that fit their tile (2026-11-06)

All five native trees were rebuilt clean (VS 2026/v145, `RelWithDebInfo`, `--clean-first`, x64 and
x86) from the OSD working tree on `fee736af704d5ad333e2cdca80afeee7cc20b42f` that was committed
right after the build as `ece67a6a7d6e9a7717ae1033a6c00ab31c5ee46d`: `src/core/LayoutScale.h`,
`Widget.cpp`, `apps/design_test` and the OSD repo's CLAUDE.md. Controls, Interop, both Vulkan
manifests and the template catalogs are unchanged.

- A metric value that is wider than its tile shrinks with its unit until it fits, instead of losing
  its first digits to the tile's clip. In Crysis Remastered the Performance Strip read "|49.2 FPS" for
  149.2 (zoom 1.3, 1920 px window, a hook from before full-width scenes shrank); four-digit frame rates
  in a menu do it at any zoom. The size is rounded down to half pixels, so a value of one length keeps
  one size. A pair of values shrinks as a whole; multi-line values and the layout are unchanged.

Verification: all 16 core CTests pass (`design` with 507 checks; the new `metricFitTests` fail without
the change), as do the 33 hook and 10 Vulkan CTests on x64 and x86, all without compiler warnings. The
Vulkan layer links with the LNK4199 notes as before. A CapFrameX Release build from source staged
exactly this core and hook into its output and passed all 3507 tests outside the `Integration`
category. No game ran with these binaries yet.

The installed layers in `C:\Program Files\CapFrameX\vulkan` and `vulkan\x86` (the only registrations
in both HKLM views) were replaced with these two layer DLLs; their hashes match the table. Those of the
next entry (`EC62A1F5…`, `3C9457D1…`) are kept in the ignored `temp\vulkan-layer-backup-2026-11-06` of
the CapFrameX checkout.

| Updated component | SHA-256 |
| --- | --- |
| native\cfx_osd_core.dll | `C324F637FD269B23CA656A87FD7C86B2CBF5397BE98F257D1092962D6D0E975A` |
| native\cfx_osd_hook.dll | `75484DA539639416EF75449C36CC25644D09BB47BF2C89C4CBA32A05C9A614A3` |
| native\x86\cfx_osd_hook.dll | `5DF3CE62A6AD750B298503D0F666D2E51F7478ECC31F43232F95374F65E8C9B4` |
| native\vk\cfx_osd_vklayer.dll | `90F0450358C49AC0487D974D05AA46D4A433C923F663FEB4AF555549C6B33003` |
| native\vk\x86\cfx_osd_vklayer.dll | `AA8451E8B0F146AD497106209755967A64FC84A90C8CCC5F155540250997A4CA` |

Learned compatibility profiles are bound to the hook build hash, so CapFrameX re-verifies learned
routes once with these hooks. These are unsigned development binaries.

### Full-width scenes only stretch (2026-11-04)

All five native trees were rebuilt clean (VS 2026/v145, `RelWithDebInfo`, `--clean-first`, x64 and
x86) from the OSD working tree on `fd54f84959e9d5548d58c22c12e4316bbd7c5a35` that was committed
right after the build as `fee736af704d5ad333e2cdca80afeee7cc20b42f`: `src/core/LayoutScale.h`,
`OsdInstance.*`, `apps/design_test` and the OSD repo's CLAUDE.md. Controls, Interop, both Vulkan
manifests and the template catalogs are unchanged.

- A full-width design no longer narrows its tiles on a target narrower than the design at the current
  zoom. The core builds the whole scene smaller instead, in whole percent, until it fits (at least
  0.25 of its own size), and stretches it by the rest. Narrowed tiles cut off the values that filled
  them: the Performance Strip at zoom 1.5 in a 1968 px wide window drew its current frame rate in a
  228 px tile, but the value needed 280 px, so its first digit was cut off. It is now built at scale
  1.00. Wider targets stretch as before.
- Extended OSD logging writes `[diag] full width shrinks the scene to scale …`, and the `scene
  rebuild` lines log the scale the scene was built with instead of the zoom times the resolution factor.

Verification: all 16 core CTests pass (`design` with ten new full-width checks), as do the 33 hook and
10 Vulkan CTests on x64 and x86, all without compiler warnings. The Vulkan layer links with the
LNK4199 notes for delay loads it does not import; its imports are the same as the previous build's.
A CapFrameX Release build from source staged exactly this core into the test output and passed all
3507 tests outside the `Integration` category. No game ran with these binaries yet.

The installed layers in `C:\Program Files\CapFrameX\vulkan` and `vulkan\x86` (the only registrations
in both HKLM views) were replaced with these two layer DLLs; their hashes match the table. Those of the
next entry (`0FBD2CDD…`, `53DD763E…`) are kept in the ignored `temp\vulkan-layer-backup-2026-11-04` of
the CapFrameX checkout.

| Updated component | SHA-256 |
| --- | --- |
| native\cfx_osd_core.dll | `6DFB76F9C23291101F6E43BC071ECA0F68801EF03A347BEC456D2DB864D55078` |
| native\cfx_osd_hook.dll | `ACAD05DCABEEAC4046FD970B4F7B558FF977CFD5D40C8D04A64D2CBDA05CD904` |
| native\x86\cfx_osd_hook.dll | `58DE3D992B6E72B3DF8B13F7B06606A5B35DAB07D6DD29162DF7C6E4683A2B42` |
| native\vk\cfx_osd_vklayer.dll | `EC62A1F57067A5E28F09C3946ACE59CB98004E897C9D5E3F6C7450B0C0498414` |
| native\vk\x86\cfx_osd_vklayer.dll | `3C9457D1367300438E82B782D47E94CF186DE0813BE4CDFD2A7FB5B9AEA11BD5` |

Learned compatibility profiles are bound to the hook build hash, so CapFrameX re-verifies learned
routes once with these hooks. These are unsigned development binaries.

### Full-width scenes, counted frame rates and grid lines (2026-11-03)

All five native trees were rebuilt clean (VS 2026/v145, `RelWithDebInfo`, `--clean-first`, x64 and
x86) and Controls in `Release|x64`, .NET 10 (`dotnet build CapFrameX.OSD.sln -c Release
--no-incremental`), from the OSD working tree on `40e48b38b01062c1129bd6a900f6af52da7e728d` that was
committed right after the build as `fd54f84959e9d5548d58c22c12e4316bbd7c5a35`: `src/core/Scene.*`,
`Widget.*`, `Config.cpp`, `LayoutScale.h`,
`OsdInstance.*`, `PreviewInstance.cpp` and the new `CountedFramerate.h`, `apps/design_test` (with the
new `counted_framerate.h`), `apps/chart_perf_bench`, the Controls sources (`OsdDesignDocument*`,
`OsdChartLine`, `OsdDisplayLabels`, `OsdDesignPresets`, `OsdEditorControl.xaml`,
`OsdEditorControl.ChartLines`, `OsdEditorState*`, `OsdTileStyle`), the five `Editor.*.json` catalogs, the
editor demo's `DesignVerification` and the OSD repo's CLAUDE.md.

- A scene with the top-level `"fullWidth": true` (the editor's Layout tab, "Span the full screen
  width") spans the target between both horizontal margins: the core arranges it at target width − 2
  × margin, and its canvases scale the x and the width of every tile by that over the design width,
  while heights and everything inside a tile keep their size. Every anchor then places the panel at the
  left margin, and a new target width or margin rebuilds the scene. `"edge": "top"` or `"bottom"`
  ("Edge" below the switch) puts it at that edge whatever corner the host anchors it to. The hook-free
  window takes the width of its monitor, the hooks and the Vulkan layer that of the back buffer.
- The chart series `framespersecond` draws the frames presented in the second before every instant, as
  a frame counter counts them, as a smooth monotone cubic through counts every 50 ms; its scale puts
  the median at 70 % (60 FPS on 0..100). A 1920 px strip costs about 70 µs per rebuild with the coverage
  raster, whatever the frame rate (`chart_perf_bench`, "strip" rows).
- A chart's `"gridLines": true` draws horizontal lines at round values in the outline color, labelled
  right of the plot instead of the min/max corner labels.
- Chart captions follow a design's scale: at scale 1.5 the caption rows of 16 × uiScale clipped the
  titles; the rows and the plot insets now take whichever is larger, so designs up to scale 1 and the
  classic rows draw exactly as before. The bitmap preview builds its lines before it draws the panel,
  so a single bitmap shows the scale it draws (the first one showed 0.0).

`Editor_FullWidth*`, `Editor_Edge*`, `Editor_SeriesFramesPerSecond`, `Editor_ChartLineFramesPerSecond`,
`Editor_ChartGridLines` and `Editor_StylePlotLines` were added in all five languages; `Editor.en.json`
and `Editor.ko.json` are copied here. Interop (still the signed build), both Vulkan manifests (the
build's copies differ in line endings only) and the template catalogs are unchanged. Older hooks and
layers reject a design with `framespersecond` and draw other full-width designs at their own width and
the anchored corner; a Controls build without this change rejects all of them.

The installed layers in `C:\Program Files\CapFrameX\vulkan` and `vulkan\x86` (the only registrations
in both HKLM views) were replaced with these two layer DLLs; their hashes match the table. Those of the
next entry (`DAF1D03A…`, `4A6320CB…`) are kept in the ignored `temp\vulkan-layer-backup-2026-11-03` of
the CapFrameX checkout.

Verification: all 16 core CTests pass (`design` with the full-width, caption and counted frame rate
cases), as do the 33 hook and 10 Vulkan CTests on x64 and x86, all without compiler warnings. The editor
demo's `--verify` (1768 checks) and `--verify-native` (1241 checks for 68 templates) pass. A CapFrameX
Release build from source staged exactly these core and Controls DLLs into the test output and passed
all 3507 tests outside the `Integration` category. No game ran with these binaries yet.

| Updated component | SHA-256 |
| --- | --- |
| native\cfx_osd_core.dll | `1869FE2260375AD8523E2EDA971309CF664E0770B1A4612F86E935A4A07BC588` |
| native\cfx_osd_hook.dll | `30F628B2A9FFF827FF2997AB6B4B946F30D53DA3102F8E3FCBD8CFA0BBA0CC84` |
| native\x86\cfx_osd_hook.dll | `55F496E4F73CF7F0FF9BDDE9C5C8C87C47CD4223A01D0EA57FB6E71416EC5E7F` |
| native\vk\cfx_osd_vklayer.dll | `0FBD2CDDA1448ACB2E786C2AA569DE6E7BBA83F77DF78DEFA26D25431AE3A9CE` |
| native\vk\x86\cfx_osd_vklayer.dll | `53DD763E7BF3676C43AE93887A19DC11871E3B151A31E9F41E54FD2509AF004A` |
| net10.0-windows\CapFrameX.OSD.Controls.dll | `84B77F84B63E45F7F952D1B16E0E1B1541DF8D9A691CD3641A3515535F8EDCC4` |

Learned compatibility profiles are bound to the hook build hash, so CapFrameX re-verifies learned
routes once with these hooks. These are unsigned development binaries.

### A session log for every process (2026-11-02)

All five native trees were rebuilt clean (VS 2026/v145, `RelWithDebInfo`, `--clean-first`, x64 and
x86) from the OSD working tree committed as `40e48b38b01062c1129bd6a900f6af52da7e728d`
(`src/core/SessionLog.h`, `src/core/Common.cpp`, `apps/diagnostics_test`, `CMakeLists.txt`, the OSD
repo's CLAUDE.md). The core opens
`%TEMP%\cfx-osd-logs\cfx_osd.log` once per process and keeps it for that process's lifetime, readable
but not writable by others. A second process that loaded the core found it held and logged nothing:
on 2026-11-02 Doom: The Dark Ages ran the Vulkan layer for 23 s before the switch to the hook-free
renderer, and the hook-free core in CapFrameX wrote no line, its `[mpo]` header included, while
`cfx_osd.log` still looked like a hook-free log. Such a process now writes `cfx_osd_<pid>.log` beside
it, and every header names its file, the process and its PID, the fallback adding "cfx_osd.log is
held by another process". Hook and Vulkan layer compile `Common.cpp`, so they changed too; Controls,
Interop (still the signed build) and both Vulkan manifests are unchanged. The installed layers in
`C:\Program Files\CapFrameX\vulkan` and `vulkan\x86` (the only registrations in both HKLM views) were
replaced with these two layer DLLs; their hashes match the table.

Verification: all 16 core CTests pass, `diagnostics` with the new fallback and path cases, as do the
33 hook and 10 Vulkan CTests on x64 and x86. While Doom held `cfx_osd.log`, the new core's
`cfx_osd_extern_test.exe` left that file untouched and wrote `cfx_osd_25120.log`, headed
`# cfx_osd_25120.log 2026-11-02, local time, UTC+01:00, cfx_osd_extern_test.exe pid 25120; cfx_osd.log
is held by another process`, followed by its `[create]` line.

| Updated component | SHA-256 |
| --- | --- |
| native\cfx_osd_core.dll | `862938EDF035CF17F1E32DB41F2FB16DB0D5D8B6DECEDB0C293839AAEC729487` |
| native\cfx_osd_hook.dll | `4EAB231F0542497E7DB82BF99BA6505C35C1901F9F8AA15E61076D28084E878D` |
| native\x86\cfx_osd_hook.dll | `385CBE01659C29FC74D94F4B24265154FBE5370E6618D657FA1ABBC903022E15` |
| native\vk\cfx_osd_vklayer.dll | `DAF1D03A0E768D44A0F1142ABB8E0F3C43B4E8DEC88F96D3FF97C0185AF778B6` |
| native\vk\x86\cfx_osd_vklayer.dll | `4A6320CB5167862F465FF783F86BAD8D01D789CC0FD130361D6D0281639EA142` |

Learned compatibility profiles are bound to the hook build hash, so CapFrameX re-verifies learned
routes once with these hooks. These are unsigned development binaries.

### Charts after a show (2026-10-31)

Core, hook and Vulkan layer were rebuilt clean (VS 2026/v145, `RelWithDebInfo`, `--clean-first`, x64
and x86) from the OSD working tree committed as `1a5d9d26b405cd380d3aea580d707c33b3d995d9`. A shown overlay played the chart samples from before the hide and then jumped: the replay held
on the stale history, the first fresh PresentMon wave snapped it over the gap (or, after a shorter
hide, shed the lag at 100 ms per tick), and the chart came back empty and filled from the right. Since
the renderers survive a hide this happened after every auto-hidden capture. Every show now calls the
new export `cfx_osd_resume_charts` (the hook-free window through `cfx_osd_set_hidden`): the replay
re-anchors on the first sample newer than the ones it saw, and the Y scales start from that window.
The hook and the layer drain what the PresentMon ring kept of the hidden time in the first draw's one
Present (`FrametimeShmKeepNewest`, at most 3072 samples); CapFrameX keeps the hook-free frame feed
subscribed while hidden. Controls, Interop (still the signed build) and both Vulkan manifests are
unchanged. The installed layers in `C:\Program Files\CapFrameX\vulkan` and `vulkan\x86` (the only
registrations in both HKLM views) were replaced with these two layer DLLs; their hashes match the table.

Verification: all 16 core CTests (two new replay-clock cases), the 33 hook and 10 Vulkan CTests on
x64 and x86 pass. A hook-free window fed in one-second PresentMon waves (8 ms before the hide, 20 ms
while hidden 8 s, 12 ms after the show): the previous core logged `replay hold`, then `replay snap
+7600 ms`, and showed an empty chart 1.6 s after the show; this core logs `charts resume on the newest
samples` with the cursor at the replay delay behind the newest sample, and the chart shows the 20 ms
history at once. One push of 4096 samples costs 44 us (median, 0.3 ms max).

| Updated component | SHA-256 |
| --- | --- |
| native\cfx_osd_core.dll | `06C8563CCD487211636B3E41FCBC786E03F9EBCADA89F7E6F130615EB3117FB6` |
| native\cfx_osd_hook.dll | `730438717C5A9EBC8A03122D4D65D1447EAC1114D534AC2565A4DD3A5F632496` |
| native\x86\cfx_osd_hook.dll | `30C9A78C471D6FAF853337221B7D93F732FFA914B8741AD3A45DD382B9F5283A` |
| native\vk\cfx_osd_vklayer.dll | `E2E76AB9CFE9E31F2235EF4CC6BA2F05D8AB6AD178D335AD8BDCF97E891611E4` |
| native\vk\x86\cfx_osd_vklayer.dll | `22A49E17F7FF8649DABC4A32A131D44AA6D7399C0B84707429C42885238588C0` |

### Hook-free hide methods (2026-10-31)

The core was rebuilt clean (VS 2026/v145, `RelWithDebInfo`, `--clean-first`) from the OSD working tree
committed as `cdfa5d5bb3927dee8678fd99d825a2d68c4c80ab`. A soft hide of the hook-free window
now has three methods (`OsdHideMode`): the cloak, `ShowWindow(SW_HIDE)` as PresentMon's overlay
hides, and a transparent hide that presents one empty frame on the root surface and the stepped
chart layer and leaves the window composed. The new export `cfx_osd_set_hide_mode` lets the host
choose per hide; each hide keeps its method until its show; OsdDebug.json `"hideMode"` and
`CFX_OSD_HIDE_MODE` force one. CapFrameX hides transparently over a game on an MPO plane of its own
and cloaks anything else (`HookFreeHideMethods`): in Mafia: The Old Country (RX 9070 XT, VRR, FSR FG)
the cloak and `SW_HIDE` both cost 1-2 s of lost displays at every auto-hidden capture start, three
captures with the transparent hide began clean. A CapFrameX build against an older core keeps
cloaking (EntryPointNotFound). Hook and Vulkan layer compile the changed core files too, but only
windowed instances hide this way, so their builds stay those of the next section; Controls, Interop
(still the signed build) and both Vulkan manifests are unchanged.

Verification: all 16 core CTests pass. Screenshots of a hook-free window with the transparent hide
show the panel gone while hidden (mean RGB difference 1.0 to the screen without the window, 181
while visible) and back on the show (0.65 to before). CapFrameX passes the 1895 bridge, overlay and
hook-free tests outside the `Integration` category, among them the 14 of `HookFreeHideMethodTest`.

| Updated component | SHA-256 |
| --- | --- |
| native\cfx_osd_core.dll | `52CCDEFDD012046CC0BD46631EDC4EBE6967D190C008E9D9B01D08D33D7BC8EE` |

### Hide and show keep the in-game renderer (2026-10-31)

Hook and Vulkan layer were rebuilt clean (VS 2026/v145, `RelWithDebInfo`, `--clean-first`, x64 and
x86) from the OSD working tree committed as `e199c326491fadc84ce0e71e625fd3e4d283f1c4`. A
soft hide (ALT+O, "Auto hide while capture", another renderer selected) no longer releases the
renderer: the DXGI hook keeps its OSD instance and D3D resources and only stops drawing
(`hook_poc/src/overlay.cpp`), and the Vulkan layer suspends on target 0 instead of destroying its
instance (`vk_layer/src/osd_feed.cpp`). The release on the hide ran inside the game's Present and the
show rebuilt everything there: every auto-hidden capture began with a late frame (Mafia: The Old
Country, ~5 ms) and the overlay came back with a ~45 ms rebuild. Frame-generation stand-downs, a
lease lost to the Vulkan layer, host exit and the swapchain lifecycle boundaries still release.
`CFX_HOOK_HIDDEN_RELEASE_MS` releases after that many hidden milliseconds (0 = on every hide, as
before). The core sources are unchanged, so `cfx_osd_core.dll` stays the build below; Controls,
Interop (still the signed build) and both Vulkan manifests are unchanged. The installed layers in
`C:\Program Files\CapFrameX\vulkan` and `vulkan\x86` (the only registrations in both HKLM views) were
replaced with these two layer DLLs; their hashes match the table.

Verification: all 16 core CTests, the 33 hook and 10 Vulkan CTests on x64 and x86 pass, and the D3D12
design host reports device refcount 0 after a hide with a 100 ms release delay. CapFrameX.Test's new
`tools\verify-osd-hide-cost.ps1` (D3D11, D3D12, Vulkan; x64 and x86, four hide/show cycles each, the
app's own QPC stamps per Present) passes all six cases: no toggle delays a present beyond the
baseline's noise and the renderer is created once per process. The previous binaries, and these with
`CFX_HOOK_HIDDEN_RELEASE_MS=0`, measured 3-6 ms per hide and ~8 ms (D3D11), ~9 ms (D3D12) or ~2 ms
(Vulkan) per show.

| Updated component | SHA-256 |
| --- | --- |
| native\cfx_osd_hook.dll | `AC83C634500FD91853775CD199565EC0A888BC3AF006FAF71C5460381E1D49B6` |
| native\x86\cfx_osd_hook.dll | `A12B1E1E089F6C2D0EA075449DC46C24CB2706AD14EDF3828C25AC8F126AB8A8` |
| native\vk\cfx_osd_vklayer.dll | `9354212A2CD0BC53AA30B7ACD84376E18979B74A21B90F5313E3415F5AA79429` |
| native\vk\x86\cfx_osd_vklayer.dll | `E8B704A7C13CD8973F663DB8925BFC7A92F1C19B0B7F6B0B4D214B86A7950651` |

### Frame-generation pairs in frametime graphs (2026-10-31)

All five native trees were rebuilt clean (VS 2026/v145, `RelWithDebInfo`, `--clean-first`) from the
working tree committed as OSD `efcc9f8c6c3d60412ab06fa390b9e8e6e6678d67`. The only native change is in
`src/core/ChartGeometry.h`: `AppendColumnExtremes` keeps both extremes of a pixel column that share a
timestamp but not a value. PresentMon gives a frame-generation pair one CPU start time (the generated
frame ~10 ms after the previous pair, the real frame ~0.1 ms after it); the core kept only the
earlier extreme, so every frametime graph drew the 0.1 ms line with a regular row of false ~10 ms
spikes wherever a column held two pairs (RE Requiem with FSR FG: 10.4 ms pairs, 11.2 ms columns, a
spike every ~14 px, in the rows' graphs and in tile charts such as DUOLINE's). Such a stream now draws
the band it is. Hook and Vulkan layer compile the core sources, so they changed too; the Vulkan
manifests and Interop (still the signed build) are unchanged. The installed layers in
`C:\Program Files\CapFrameX\vulkan` and `vulkan\x86` were not updated with this build, but with the
next one above, which contains this change.

Verification: all 16 core CTests pass, among them `chart_geometry` with the new
`TestColumnExtremesKeepBothValuesOfOneTimestamp`, as do the 33 hook and 10 Vulkan CTests on x64 and
x86. A capture of the game (whose `NormalizeTimes` spreads equal start times by 0.1 ms) fed back with
its live timestamps reproduced the spikes with the previous core and draws the band with this one.

| Updated component | SHA-256 |
| --- | --- |
| native\cfx_osd_core.dll | `CD22CAFE0FD27D040956A1A5EEFFF7AD0D42B6AD01A7546E8D2EE423D2484909` |
| native\cfx_osd_hook.dll | `5C23CD2641EE5D303552181E7AB6621B6C3DAF39F8224F941A47F3FB2B2E2740` |
| native\x86\cfx_osd_hook.dll | `D887A56EC97E1EF5D16CB1FA9B3A8B4470B28B1D4C79BB04E476FACD72AB456C` |
| native\vk\cfx_osd_vklayer.dll | `1703ED01C75CC010C7172ABAAF15F68F5B05CB9F749BDCA6B4623143DBA7B3C3` |
| native\vk\x86\cfx_osd_vklayer.dll | `7CDB1849FE723310BB3C8822E59DBB4720A9C56F06BED7A5EE45824B547DBA7A` |

### Row blocks that follow their rows (2026-10-31)

Controls was rebuilt in `Release|x64` for .NET 10 (`--no-incremental`) from the OSD working tree
committed as `66ecd20` and `d6bcc79711c10ca4da621dd699985d72ade0601e`. A row block (`classicRows`) with
`classicRowsAutoHeight` ("Height follows the rows", `OsdDesignTile.FollowsRows`) exports height 0 and,
on a canvas, no panel `frameHeight`, so the renderer measures every row and graph of the linked
profile instead of clipping them; the native core has measured a row block without a height since
`5dde08e`. The tile's frame height only reserves room in the editor. `Validate` rejects such a block
in a container (`Editor_RowsAutoHeightNested`) and any tile at or below its top within its columns
(`Editor_RowsAutoHeightBelow`). The three hybrid templates end with such a block, and Hybrid Thread
Deck draws its thread loads in its cyan accent on the neutral panel instead of magenta on a dark red
one. `Editor_RowsAutoHeight`, `Editor_RowsAutoHeightHint` and the two errors were added in all five
languages and the Hybrid Benchmark description changed; `Editor.en.json`, `Editor.ko.json`,
`Templates.en.json` and `Templates.ko.json` are copied here. The native DLLs, Interop (still the
signed build) and both Vulkan manifests are unchanged.

Verification: the editor demo's `--verify` (1764 checks) and `--verify-native` (1241 checks, among them a
row block that grows from 2 to 24 rows without moving the tile above it) pass. A CapFrameX Release
build with `CfxOsdFromSource=false` stages exactly this DLL into the test output and passes the 799
tests of the overlay design classes, among them the 11 of `OverlayHybridStarterTest`. The full
`Debug` run from source passed 3447 of 3456 tests outside the `Integration` category; the 9 record
file tests failed only because that output lacked `TestRecordFiles`, and pass in the Release output.

| Updated component | SHA-256 |
| --- | --- |
| net10.0-windows\CapFrameX.OSD.Controls.dll | `1CD9A62BEA3D5F2C0232EDBF9F384C8D83C6E92ECDD91E87E74F0DEB84484760` |

### CapFrameX logo tiles (2026-10-27)

Controls was rebuilt in `Release|x64` for .NET 10 (`--no-incremental`) from OSD commit
`60dbc5b0e754d31d3de932c148f81fa60143ff64`, which follows `beeed24`. The palette offers a CapFrameX
banner and a square CapFrameX logo (`OsdLogoPresets`): image tiles in the brand blue `#0271F9` that
draw the white and lime mark with fit `contain`, so a frame that no longer matches the image's ratio
shows more blue instead of a distorted logo. The images are embedded as `Resources/Logos/CapFrameX-Banner.png`
(1280 × 256) and `CapFrameX-Logo.png` (512 × 512), rendered by CapFrameX's
`source/CapFrameX/Icons/New-OverlayLogoTiles.ps1`. In a grid the banner spans every column and is as
tall as the width the preview laid out ÷ 5, the logo takes one column; on a canvas the banner takes the
whole width and the logo 96 × 96. `Editor_CapFrameXBanner` and `Editor_CapFrameXLogo` were added in
all five languages; `Editor.en.json` and `Editor.ko.json` are copied here. The native DLLs, Interop
(still the signed build), both Vulkan manifests and the template catalogs are unchanged.

Verification: a CapFrameX Release build with `CfxOsdFromSource=false` stages exactly this DLL and the
prebuilt core into the test output and passes all 3434 unit tests outside the `Integration` category,
among them the 10 tests of `OverlayLogoTileTest` (grid, canvas and container placement, checked in
native renders).

| Updated component | SHA-256 |
| --- | --- |
| net10.0-windows\CapFrameX.OSD.Controls.dll | `50F077556C69DA462D3DAA0C0C3E4B0F3630CEB48C8093E7C46DD19BDBC3BD46` |

### Native D3D11 swapchains under the generic route (2026-10-25)

All five native trees were rebuilt clean (VS 2026/v145, `RelWithDebInfo`, `--clean-first`, on a
machine with an RX 9070 XT) from the OSD working tree on `dcf0bf99bff0a169cfd14fd9f7d7e341bbfa0638`
that was committed after the build as `beeed2462b1e260747417f6a1e8a34c6f3fd00cd`:
`hook_poc/src/frame_generation_state.h`, `frame_generation_state_test.cpp`, `overlay.cpp` and
`present_hook.cpp`, documented in `hook_poc/README.md` and the OSD repo's CLAUDE.md. The
device behind each swapchain now picks the renderer under the generic D3D12 route (bit 2) as well, as
with RTSS: a native swapchain that exposes an `ID3D11Device` keeps the D3D11 renderer
(`PresentTakesD3D12OnlyRoute`, log `generic D3D11 profile Present draw #1 submitted`). Metro 2033
Redux with FSR presents D3D11 with `d3d12.dll` resident; the previous hook skipped D3D11 under that
route and drew nothing. Core and Vulkan layer sources are unchanged since `dcf0bf9`. The layers differ
from the previous ones in the build timestamps and in `CFX_VK_COMPATIBILITY_BUILD`, which hashes every
`hook_poc` header. Controls, Interop (still the signed build), both Vulkan manifests and the template
catalogs are unchanged.

Verification: all 16 core CTests pass, as do the 33 hook and 10 Vulkan CTests on x64 and x86. A
CapFrameX build with `CfxOsdFromSource=false` was not run.

| Updated component | SHA-256 |
| --- | --- |
| native\cfx_osd_core.dll | `87191C4E21699D3160E11C93DFC324B03299C16DCA18272038F95FD1B964462D` |
| native\cfx_osd_hook.dll | `E5592624E6DFC81EA88B75B862651242C5768493681F23CC989F9A9B5D03EBB3` |
| native\x86\cfx_osd_hook.dll | `63193092CCEF7FD4F65575092323C2188C0483F71477374A2EEE09B2C3119719` |
| native\vk\cfx_osd_vklayer.dll | `979CE2C3D674A179BB64CEFCCB4C5E175508674510AB11650683A86C23A965F7` |
| native\vk\x86\cfx_osd_vklayer.dll | `B55E28590D94A83456F4B9CA2762A5E35F875BC3773CC3B10B34CF503405194B` |

Learned compatibility profiles are bound to the hook build hash, so CapFrameX re-verifies learned
routes once with these hooks. These are unsigned development binaries.

### Widget colors and tile styles (2026-10-24)

All five native trees were rebuilt clean (VS 2026/v145, `RelWithDebInfo`, `--clean-first`) and
Controls in `Release|x64`, .NET 10 (`dotnet build CapFrameX.OSD.sln -c Release --no-incremental`),
from the OSD working tree on `c84f7679bb8398da3ce1db40e018ab1a4787ab28` that was committed right
after the build as `7191f320ab9d803372fbe0e1eef22799477e509d` (native widget colors) and
`dcf0bf99bff0a169cfd14fd9f7d7e341bbfa0638` (editor tile styles): `src/core/Config.cpp`, `Widget.cpp`
and `Widget.h`, the Controls sources (`OsdDesignDocument*`, `OsdDesignPresets.Composite`,
`OsdEditorControl`, `OsdEditorState*` with the new `OsdEditorState.Styles.cs`, `OsdTileStyle`,
`OsdTemplateThumbnail`), the five `Editor.*.json` catalogs and the OSD repo's CLAUDE.md. Widgets
take per-element colors, each with a theme default: `bar` and `gauge` `labelColor`/`valueColor` (the gauge also `trackColor`), `chart` `labelColor`, `valueColor`,
`backgroundColor` and `borderColor`, `heatmap` `labelColor` (legend and core type labels). The editor
lists per tile kind which of them it draws (the Tile style rows), fades panel colors by the design's
tile opacity and writes the design font as `theme.fontFamily` (Style tab, one font per design;
designs saved with tile fonts are migrated by `FromJson`). `Editor.en.json` and `Editor.ko.json` are
copied here. Interop (still the signed build), both Vulkan manifests and the template catalogs are
unchanged. Older hooks and layers ignore the new keys and draw the theme color.

Verification: all 33 hook CTests pass on x64 and x86, and all 10 Vulkan CTests pass on x64 and x86.
15 of the 16 core CTests pass. `chart_gpu_raster` ("retracing a line must not accumulate opacity")
fails on this machine (RTX 5090, driver 32.0.16.2101) and fails the same way on a clean export of
`c84f767`, so it does not come from this change; `chart_gpu_raster_warp` passes.
CapFrameX built against these sources (`CfxOsdFromSource`, Release) passes all 3206 runnable unit
tests (6 skipped), among them `OverlayTileStyleTest` and `OverlayTileDocumentTest`; a build with
`CfxOsdFromSource=false` was not run.
A clean rebuild of the five trees from `dcf0bf9` (2026-10-25, on a machine with an RX 9070 XT)
differs from these DLLs only in the build timestamps, a few swapped incremental-link thunks and one
hash constant; its code sections match byte for byte for the core and the x64 hook. There all 16 core
CTests pass, `chart_gpu_raster` included, as do the 33 hook and 10 Vulkan CTests on x64 and x86.

| Updated component | SHA-256 |
| --- | --- |
| native\cfx_osd_core.dll | `2F7F182A7D29E7B979B6EF9ED82C99557933A6E05DB47F659572C62617F0A128` |
| native\cfx_osd_hook.dll | `3EB6B3637F7FFDB8CE3EA2AC0BEFD4AD8A09983AB44F961E64B1041E328B44AE` |
| native\x86\cfx_osd_hook.dll | `DF121CE631093C3758B191AA341F428A4F85BBB50B43CE20BBA1EE5482D9FC2B` |
| native\vk\cfx_osd_vklayer.dll | `EEFF5E853EBCDCE0DD82CC2543728F4C05867A09D7AFC69BB28A646651386C32` |
| native\vk\x86\cfx_osd_vklayer.dll | `2D9098552F2DA45F1B630AF86783E5A49AC09189B9C390AA71857BC82B11F411` |
| net10.0-windows\CapFrameX.OSD.Controls.dll | `C0CFAAFB704E3CE636667BF53D0C2CB7F6E609CAF68F3F2F10AF97561D820038` |

Learned compatibility profiles are bound to the hook build hash, so CapFrameX re-verifies learned
routes once with these hooks. These are unsigned development binaries.

### Multi-line charts and stutter thresholds (2026-10-22)

The five native DLLs (VS 2026/v145, `RelWithDebInfo`) and Controls (`Release|x64`, .NET 10) were built
from OSD commit `c84f7679bb8398da3ce1db40e018ab1a4787ab28`, which follows `d958d92`; the build tree
differed from it only in the OSD repo's CLAUDE.md. A chart may carry `lines` (1..4 on one Y axis): the values of a
frame series or its adaptive stutter threshold, factor x the moving average of the analysis chart
(`StutterThreshold.h`). A chart with a threshold gets its own scale that keeps the threshold in view,
the CPU producer composes one copy set per chart from all its lines, and the editor gains the line
list (`chartLines`), the "Stutter charts" palette entry and 20 strings per catalog (`Editor.en.json`
and `Editor.ko.json` copied here). Interop (still the signed build), both Vulkan manifests and the
template catalogs are unchanged. A Controls build without this change rejects designs with
`chartLines`; an older native renderer ignores `lines` and draws the chart's single series.

Verification: all 16 core CTests pass, with multi-mask composition and the moving average's parity
with the analysis chart in `chart_geometry` and the `lines` schema, shared range and one CPU copy set
per two-line chart in `design` (415 checks). All 33 hook CTests and all 10 Vulkan CTests pass on x64
and x86. CapFrameX built against these sources (`CfxOsdFromSource`) passes all 3177 runnable unit
tests (6 skipped), among them `OverlayChartLinesTest`, `OverlayTileDocumentTest` and
`OverlayDesignRuntimeTest`; a build with `CfxOsdFromSource=false` was not run.

| Updated component | SHA-256 |
| --- | --- |
| native\cfx_osd_core.dll | `1B2E72108A2B4808316F9F6B00367D43C2A2D0A25796F8956096932BD02428C8` |
| native\cfx_osd_hook.dll | `D7338D1C0F1FE76C3B6CDEDE45335D678EE66E93EC0391EED462440C622084DB` |
| native\x86\cfx_osd_hook.dll | `F9EAFD885C7539A291AC84848589D7B221853D9EE649395EBAD5555DB5909661` |
| native\vk\cfx_osd_vklayer.dll | `DFDAB9497B5D4F82B742C439BE91C0340A4F744C1E409A395E9140A6FB8E4992` |
| native\vk\x86\cfx_osd_vklayer.dll | `08D4EF36798F97FE1779F0DC55382C77784410191F724EE2CB7B0EB9209D6002` |
| net10.0-windows\CapFrameX.OSD.Controls.dll | `B63EC525A3EF73DC9CC2CA6673194C542715342214BB1F9963E7BF766B597FD9` |

Learned compatibility profiles are bound to the hook build hash, so CapFrameX re-verifies learned
routes once with these hooks. These are unsigned development binaries.

### Chart lines past the window end (2026-10-21)

The five native DLLs were built with VS 2026/v145 in `RelWithDebInfo` from OSD commit
`d958d92d15b6de6f2b70c40289dd914eb9c91b6a`, which follows `28c40f2`. The native sources did not change
between `6d963d5` and `28c40f2`. The chart-layer hosts (D3D11 external-v2, the
D3D12 hook's CPU producer, the Vulkan layer) scroll a cached chart by up to ~4 px between two rebuilds
(5 s on 300 px). The line stopped at the window end, so its last columns opened and closed at the
plot's right edge, in classic rows and tiles alike. The masks of `RasterizeChartLines` now continue
the line past the window end by the variant horizon (`RenderContext::chartLineEnd`): the PresentMon
replay draws the samples it trails, the local graph keeps its last height past the newest present,
and a line that ends inside the window stays open. Their clip ends at the window's last possible
column (`floor(plot.x) + ceil(plot.w)`) instead of the stroke's reach. Controls, Interop, both Vulkan
manifests, the localization files and the template catalogs are unchanged.

Verification: all 16 core CTests pass (`chart_geometry` checks that every pre-scrolled copy covers
every plot column for replayed and local charts and, as a negative control, that a line ending at
the window end leaves the scrolled columns open). All 33 hook CTests and all 10 Vulkan CTests pass on
x64 and x86. A CapFrameX Release build with `CfxOsdFromSource=false` stages exactly these DLLs into
the test output and passes all 3122 runnable unit tests (6 skipped).

| Updated component | SHA-256 |
| --- | --- |
| native\cfx_osd_core.dll | `9F6E5A61B993252B7715F3B01B7955D42A82656D4B9191FD1E0220DDCE1ECFFE` |
| native\cfx_osd_hook.dll | `3B29A8FBB38476EF97EADCE393F235E7C6B98D70E2E191A6F9D45FCAC47FFC85` |
| native\x86\cfx_osd_hook.dll | `9F51C9A54E5E296B2F7DFB5EF8F8B242570E804D450879D05EDB7A4C61A7EE78` |
| native\vk\cfx_osd_vklayer.dll | `37B16B440AC0077D7D3D0CF4489A656A8FD4D11935288B7264B9614451F304D5` |
| native\vk\x86\cfx_osd_vklayer.dll | `4847DBE42715174295EB14A16545A422A506C1921267780A48B1F46EF0128960` |

Learned compatibility profiles are bound to the hook build hash, so CapFrameX re-verifies learned
routes once with these hooks. These are unsigned development binaries.

### Core-type group roles (2026-10-20)

Controls was rebuilt in `Release|x64` for .NET 10 from OSD commit `28c40f25893fe924d357251dc43fa467e3d61b94`, which follows
`cf0901b`. A group role may name one CPU core type: `role:cpu-loads|P` binds only the P-cores of the
family (`OsdDesignDocument.BindPresetSources`, like CapFrameX's `OverlayRuntimeSourceBinder`) and keeps
the type in the bound key (`device|family|unit|P`), so refreshing the members adds that type only. The
FUSION ARL and RPL starters use it for their P-CORES and E-CORES tiles; a Controls build without this
change leaves those tiles unbound in the designer. The native DLLs, Interop, both Vulkan manifests, the
localization files and the template catalogs are unchanged.

Verification: a CapFrameX Release build with `CfxOsdFromSource=false` stages exactly this DLL into the
test output and passes all 2543 runnable unit tests (6 skipped), among them
`CoreTypeRolesBindOneCoreTypeOfTheFamilyLikeTheEditor` and `RefreshOfAGroupOfOneCoreTypeAddsOnlyReadingsOfThatType`.

| Updated component | SHA-256 |
| --- | --- |
| net10.0-windows\CapFrameX.OSD.Controls.dll | `ACD87991C11ED0C1639AE797C47A24867252D4544F97B83A57ECCA6CAA2761B1` |

### Inspector source search hint (2026-10-19)

Controls was rebuilt in `Release|x64` for .NET 10 from OSD commit `cf0901b94f823b8fb430c8163eb24f1bb41c19e4`, which follows
`6955d6c`. The search field under the inspector's "Telemetry source" label filters the source picker
below it and never shows the tile's own source. While it is empty it now says what it searches
(`Editor_078`, "Search hardware, sensor or source ID", the field's existing tool tip in all five
languages), so it no longer reads as a tile without a source. The native DLLs, Interop, both Vulkan
manifests, the localization files and the template catalogs are unchanged.

Verification: a CapFrameX Release build with `CfxOsdFromSource=false` stages exactly this DLL into the
test output and passes all 2488 unit tests, among them `InspectorSourceSearchNamesItsPurposeUntilSomethingIsTyped`.

| Updated component | SHA-256 |
| --- | --- |
| net10.0-windows\CapFrameX.OSD.Controls.dll | `EA17C6ADADC5CE87F28C27128F41416A9B75A828693D847726CFDBCBD3177963` |

### 10 s heatmap window default (2026-10-18)

Controls was rebuilt in `Release|x64` for .NET 10 from OSD commit `6955d6c10c649af4791d18d88db27bd4cd988a34`, which follows
`6d963d5`. A heatmap group without an explicit window now averages over 10 s instead of 60 s
(`DefaultHeatmapWindowSeconds`). Designs saved under the former default stored no window and exported
their cells as `avg:60`; `FromJson` gives those groups 60 s explicitly and then requires the round trip
to match the saved scene with the same change, as it already does for pre-font families. A Controls
build without this change rejects designs that rely on the 10 s default, among them the FUSION starter.
The native DLLs, Interop, both Vulkan manifests, the localization files and the template catalogs are
unchanged.

Verification: a CapFrameX Release build with `CfxOsdFromSource=false` stages exactly this DLL into the
test output and passes all 2442 runnable unit tests (6 skipped).

| Updated component | SHA-256 |
| --- | --- |
| net10.0-windows\CapFrameX.OSD.Controls.dll | `199AF0762F664E1A023A0ABE99A214D0417E474B469AA5725574B2AA8D0A774D` |

### Chart edges and 1 s heatmap window (2026-10-18)

The five native DLLs were clean-built with VS 2026/v145 in `RelWithDebInfo` and Controls was rebuilt
in `Release|x64` for .NET 10 from OSD commit `6d963d59a6709d4069be4df7f5a8a08f4baa941c`, which follows `6237256`. Every
chart line, classic rows included, now meets both edges of its window: `AppendChartLine` adds one
point at each edge, interpolated between the samples around it. Before, the line ended at the sample
nearest each edge, whose column moves by up to the frame spacing while the window scrolls, and its
outermost 1-3 px flickered. Controls lowers the heatmap window minimum from 10 s to 1 s and draws the
inspector's validation frame inside each field, so the inspector no longer clips its left edge.
`Editor_HeatmapWindowHint` changed in all five languages; the en/ko copies in `Localization/` are
updated. Interop, both Vulkan manifests and the template catalogs are unchanged.

Verification: 15 of 16 core CTests pass (`chart_geometry` checks that a scrolling line meets both
edges at every window position and, as a negative control, that the samples inside the window alone
start up to 2 px late); `chart_gpu_raster` fails on the hardware adapter as documented below. All 33
hook CTests and all 10 Vulkan CTests pass on x64 and x86. A CapFrameX Release build with
`CfxOsdFromSource=false` stages exactly these DLLs into the test output and passes all 2439 runnable
unit tests (6 skipped).

| Updated component | SHA-256 |
| --- | --- |
| native\cfx_osd_core.dll | `F4C776AE77DE9E913676C58FB42F8771B70D529B53072C4113BE054397C53BAF` |
| native\cfx_osd_hook.dll | `C15DFC2835A2B8B5FB9B9685F9CAA208AFEB39C28A1CCC8D33F4736AB7AD70F5` |
| native\x86\cfx_osd_hook.dll | `2B98C708EC5CE8D38ACF82F00935EEDCCB36E7B0DBBEA95DBE4E23789B961C22` |
| native\vk\cfx_osd_vklayer.dll | `1AE5774A993BF510190839D0AAF43759E1D6AD5DA1F74F86075054CDB0760ED5` |
| native\vk\x86\cfx_osd_vklayer.dll | `60E39D73F0070267336A48C0393C47D22695C508FDC0D9171498268694B458B7` |
| net10.0-windows\CapFrameX.OSD.Controls.dll | `FE7E1F011395E73ADEA669733C0474FE3D68AADDCB4CFF592F77BEC28FEC39DA` |

Learned compatibility profiles are bound to the hook build hash, so CapFrameX re-verifies learned
routes once with these hooks. These are unsigned development binaries.

### Core load heatmap (2026-10-18)

The five native DLLs were clean-built with VS 2026/v145 in `RelWithDebInfo` and Controls was rebuilt
in `Release|x64` for .NET 10 from OSD commit `62372562f310e27c54074c04a8bab0b4ddfdfaff`, which adds the heatmap to
`d102d9b`. The new `heatmap` widget draws one cell per key, shaded from idle to `color`, under a
header with the title and an idle-to-maximum legend. Every core class forms a labelled block of its
own (P-Cores, E-Cores, ...), the blocks side by side; up to 16 cells share one row, more take the
fewest rows at which the blocks
need at most 16 columns (8 P + 16 E: 4x2 beside 8x2). Controls adds the heatmap group display
(`GroupDisplay = "heatmap"`, `GroupWindowSeconds` 10..600, default 60), which exports each member as
`avg:{seconds}:{key}`; CapFrameX supplies those averages. A Controls build without this change
rejects designs with a heatmap group, among them the FUSION starter. `Editor_GroupHeatmap`,
`Editor_HeatmapWindow`, `Editor_HeatmapWindowHint`, `Editor_HeatmapColor` and `Editor_HeatmapHint`
were added in all five languages; the en/ko copies in `Localization/` are updated. Interop, both
Vulkan manifests and the template catalogs are unchanged.

Verification: 15 of 16 core CTests pass (`design`: 385 checks, including the heatmap block layout and labels,
round trip and raster checks); `chart_gpu_raster` fails on the hardware adapter as documented below.
All 33 hook CTests and all 10 Vulkan CTests pass on x64 and x86. A CapFrameX Release build with
`CfxOsdFromSource=false` stages exactly these DLLs into the test output and passes all 2437 runnable
unit tests (6 skipped).

| Updated component | SHA-256 |
| --- | --- |
| native\cfx_osd_core.dll | `27734C4C75C8E6A83B3054E3DD02DC54C2E005D80ECCC70D6B64530A6CFF90F2` |
| native\cfx_osd_hook.dll | `CBA0BF711265053962F8803D0F146AB9F4FD8A3FED77E1AE1F360623E5D74702` |
| native\x86\cfx_osd_hook.dll | `C81ABBE926C962E5EF9CD4B230F19205FED6057C46233510A02F97C8B7165778` |
| native\vk\cfx_osd_vklayer.dll | `766FEAE838963ED7506F8FC23A17BE34BC46C24AF95A0905C0AFB64C072264A5` |
| native\vk\x86\cfx_osd_vklayer.dll | `BCB091D33F2591F9A1D12333B063F0F401ABED9A38E2B8FA744BBB86034B57A5` |
| net10.0-windows\CapFrameX.OSD.Controls.dll | `D3512C84F5422FDBF80763EADEC2E39E8741A6DC47873B803F8A81C83356AB6E` |

Learned compatibility profiles are bound to the hook build hash, so CapFrameX re-verifies learned
routes once with these hooks. These are unsigned development binaries.

### Rebuild diagnostics only with extended logging (2026-10-17)

The five native DLLs were clean-built with VS 2026/v145 in `RelWithDebInfo` from OSD commit
`d102d9b4e2b985162ded31728ab97cbdc92db3f0`, which follows `38a42e1` with logging only. The in-game
producer (both hooks, both Vulkan layers) logs every scene rebuild as `[diag] scene rebuild #N
(producer)` with its duration, panel size and layout scale, and the hook-free line gains the
scale. Without extended logging neither path nor `PopulateClassicRows` formats a line, reads the
clock or counts a rebuild; the two `[scene] rebuild` / `[scene] built` lines that used to be written
on every classic rebuild now need the switch as well. Interop, Controls, both Vulkan manifests and
the localization files are unchanged.

Verification: 15 of 16 core CTests pass (`design`: 363 checks); `chart_gpu_raster` fails on the
hardware adapter as documented below. All 33 hook CTests and all 10 Vulkan CTests pass on x64 and
x86. A CapFrameX build with `CfxOsdFromSource=false` stages exactly these DLLs into the test output
and passes all 2405 runnable unit tests (6 skipped). In CapFrameX.Test's font suite the D3D11, D3D12 and Vulkan targets log one
producer rebuild per change with `CFX_OSD_VERBOSE_LOG=1`; without it the core log keeps only its
four start-up lines.

| Updated component | SHA-256 |
| --- | --- |
| native\cfx_osd_core.dll | `778F25196EB465E80886A2FAD04DAE57CD948CB0232D9D18686845EE8DF400DC` |
| native\cfx_osd_hook.dll | `F4E604DE00ECAE05F1CA04AEC7B4534F56DF6F7AF081060F24F42361FCCCF4FC` |
| native\x86\cfx_osd_hook.dll | `7F394AB6FF58C3BDDD512590781882A8CA959984288C319276EC1427DEC90A4E` |
| native\vk\cfx_osd_vklayer.dll | `0CC42D682B518F0180721606D0E068717F050FC2393C6C49D2C44EFBBE1707AC` |
| native\vk\x86\cfx_osd_vklayer.dll | `AAF339ABFE20C77D320CD54F87CC31449F09478B367BBB52EA026EF3B578C59A` |

Learned compatibility profiles are bound to the hook build hash, so CapFrameX re-verifies learned
routes once with these hooks. These are unsigned development binaries.

### Overlay fonts (2026-10-17)

All seven bundled DLLs were rebuilt from OSD commit `38a42e137baaeb25dc5275cf825f286c3fb81ab0`, which
adds fonts to `bf2e0bc`. The five native DLLs were clean-built with VS 2026/v145 in `RelWithDebInfo`;
Interop and Controls were rebuilt in `Release|x64` for .NET 10 (SDK 10.0.401). Bars, charts, gauges
and linked classic blocks take a `family`, every other text widget already did, and all of them fall
back to `theme.fontFamily`. The new `cfx_osd_set_font_family` sets the classic layout's font; both
hooks and both Vulkan layers read it from metrics header bit6 plus a 128-byte UTF-8 field at
`0x18000` and log `classic font -> ...`. Interop adds `OsdHost.SetFontFamily`. Controls writes the
design font (`OsdDesignDocument.FontFamily`) and a font per text tile; a Controls build without this
change rejects designs whose theme font is not Segoe UI. `Editor_099` changed and
`Editor_DesignFont`/`Editor_DesignFontHint` were added in all five languages; the en/ko copies in
`Localization/` are updated. Both Vulkan manifests and the template catalogs are unchanged.

Verification: 15 of 16 core CTests pass, including the font checks in `design` (363 checks);
`chart_gpu_raster` fails on the hardware adapter as documented below. All 33 hook CTests (including
the new `metrics_shm`) and all 10 Vulkan CTests pass on x64 and x86. A CapFrameX build with
`CfxOsdFromSource=false` stages exactly these DLLs (SHA-256 below) into the test output and
passes all 2405 runnable unit tests (6 skipped). With these native builds, CapFrameX.Test's
`verify-osd-fonts.ps1` passes on D3D11, D3D12 and Vulkan, x64 and x86.

| Updated component | SHA-256 |
| --- | --- |
| native\cfx_osd_core.dll | `B4A90985675576FC966C9A0ED37C115292BEB96B6C7EDCF8EE54425420194856` |
| native\cfx_osd_hook.dll | `097490EC33DE7ED0AD5AB24B1B387BDA2481A84AFF2513C463444434F4433572` |
| native\x86\cfx_osd_hook.dll | `EB709C1E0CC10A2A615C2C6CEFAC34248F093F733EB7DFE4578D6E7D3706B653` |
| native\vk\cfx_osd_vklayer.dll | `35E7A75795FF90D875005F99FA2EA929362EDF494068EF66494E51DC6E80DCB8` |
| native\vk\x86\cfx_osd_vklayer.dll | `4CC3FA5FF93354161AB367E2DD5F8F6DD11B9D99363691C5B5A0D0141DDF38D5` |
| net10.0-windows\CapFrameX.OSD.Interop.dll | `3028F70E51F40C8C3658F6DFC82C5E8A24FEBA952CC52CCC2BDE15E5A5668590` |
| net10.0-windows\CapFrameX.OSD.Controls.dll | `581BD860FA4C9E53489F96E9308F5959C66E2F25AB17BAB701140855BA8186AB` |

Learned compatibility profiles are bound to the hook build hash, so CapFrameX re-verifies learned
routes once with these hooks. These are unsigned development binaries.

### Resolution-relative sizing (2026-10-14)

The five native DLLs were clean-built with VS 2026/v145 in `RelWithDebInfo` and Interop in
`Release|x64` for .NET 10 (SDK 10.0.401) from OSD commit
`bf2e0bcf1be173cf7147942e98f32891de6c4c87`, which adds resolution-relative sizing to `4465d13`.
Once a host calls the new `cfx_osd_set_reference_height`, the core builds the scene with zoom x
target height / 1080 and scales the anchor margins by the same factor; `cfx_osd_set_target_size`
reports the swapchain height of CPU producers. Both hooks and both Vulkan layers turn it on from
metrics header bit5. Interop adds `OsdHost.SetReferenceHeight` and `OsdHost.DesignReferenceHeight`,
which CapFrameX's "Scale with resolution" option calls, so a build without OSD sources needs this
Interop. Controls, both Vulkan manifests and the localization files are unchanged.

Verification: 15 of 16 core CTests pass, including the new resolution checks in `design` (345
checks) and `overlay_position` (455 checks); `chart_gpu_raster` fails on the hardware adapter as
documented below. All 32 hook CTests and all 10 Vulkan CTests pass on x64 and x86. A CapFrameX
build with `CfxOsdFromSource=false` stages exactly these DLLs (SHA-256 below) into the app and test
outputs and passes 2067 of 2069 unit tests; the two failures were PresentMon/vkcube capture tests
that pass on a rerun, and that class fails a different subset on every run. The user confirmed the
scaling live in a game with the sibling build of the same sources.

| Updated component | SHA-256 |
| --- | --- |
| native\cfx_osd_core.dll | `6F396251B6D84E3EE1F32B3A722C7041BE4BF706A9D615CD4677C363EB0A8B83` |
| native\cfx_osd_hook.dll | `3D7068D357ACFB85C149C3731B48CFC959BB6405F38768EF46DEF42547424118` |
| native\x86\cfx_osd_hook.dll | `5678CA0F42A3C3C4F26D998E5C463FB218CF33C39B43DE47A4E1D192771C19EA` |
| native\vk\cfx_osd_vklayer.dll | `5A1AC8C1958A2F9570C08A0F5B1C78ED99C9CFA593BECA98DD9558E40FDB4DF1` |
| native\vk\x86\cfx_osd_vklayer.dll | `DD198F888B49695D6796804FEE63D6D2BE9E8D3629C8F8637B004D232919D474` |
| net10.0-windows\CapFrameX.OSD.Interop.dll | `E9B5C7CC1BE3D8942F9F2DF99AAF345B9FF3463A57F32CA5E4D3F381FDF3F8DF` |

These are unsigned development binaries.

### Scaled minimum tile width (2026-10-14)

The Controls DLL was rebuilt in `Release|x64` for .NET 10 (SDK 10.0.401) from OSD commit
`4465d13f0e65442fb2ae004953d1c1c44411ee8b`, which adds the tile-width change to `612161f`.
`OsdDesignDocument.Validate` required 64 rendered pixels of inner width for top-level tiles, while the
canvas bounds and the editor's resize clamp work in design units. Lowering the design scale could
therefore invalidate a tile that fitted at 100 %: the APEX, REDLINE, FUSION, Panther Lake and OLED
Minimal starters could not be exported at 50 %. Below 100 % the minimum now scales with the design
(`64 * Scale`); above 100 % it stays at 64 rendered pixels, so grid profiles saved under the old rule
remain valid. Interop, the native payloads and the localization files are unchanged.

Verification: a CapFrameX build with `CfxOsdFromSource=false` picks up this DLL (SHA-256 below) and
passes all 110 starter, binder, bar-balance and design-publisher tests, including
`EveryStarterBindsTheSameSourcesAndGeometryAsTheEditor` at 50 %, which fails under the previous rule.

| Updated component | SHA-256 |
| --- | --- |
| net10.0-windows\CapFrameX.OSD.Controls.dll | `4AF36891B3D6C58EC7D306A843D6AE1B73B6170B0D6111F4993AB9E623E8FAEC` |

### Frame-generation telemetry after runtime reload (2026-10-14)

All seven bundled DLLs were rebuilt from OSD commit
`612161fe4a7ba4d81a9d0eb36cc90c8d1c5664aa`, which adds the telemetry unload fix
(`hook_poc/src/frame_generation_telemetry.*`, `present_hook.cpp`, the telemetry test and the hook
README) to `fbf561f`. The five native DLLs were clean-built with VS 2026/v145 in `RelWithDebInfo`; Interop and
Controls were rebuilt in `Release|x64` for .NET 10 (SDK 10.0.401). Only the two hook DLLs contain
source changes. The core, both Vulkan layers, Interop and Controls come from unchanged sources;
their bytes still differ from the previous payloads.

The hook's provider telemetry (Streamline resolver and lifecycle, the DLSS-G SetOptions/GetState
feature functions, `ffxConfigure`, `xefgSwapChainSetEnabled`) used to be armed once per process.
When a game or test unloaded a runtime and loaded it again, the install guards still saw the old
originals, MinHook kept its entry for the old address, and the telemetry kept reporting the vanished
provider: in a real FSR -> DLSS -> FSR run the last phase showed DLSS-FG. A reloaded
`sl.interposer.dll` also made the hook call the Streamline resolver through a trampoline into the
unloaded image. The DLL unload notification now removes every telemetry hook in the unloading
image while it is still mapped and returns that provider to N/A, so the next load arms it afresh.
The FidelityFX creation and swapchain-instance hooks still arm once per process.

Verification: all 32 hook CTests pass on x64 and x86, including the extended
`frame_generation_telemetry` case (install, unload and re-arm for all three providers; it fails on
these defects with the fix stubbed out). All 10 Vulkan CTests pass per architecture. 15 of 16 core
CTests pass; `chart_gpu_raster` fails on the hardware adapter ("retracing a line must not accumulate
opacity", which expects a maximum alpha of exactly 128) while its WARP variant passes. The core
sources are unchanged since `465cccc`, so that failure does not come from this rebuild. With this
hook source and the real CapFrameX on an RTX 5090, the CapFrameX.Test FG switch suite logged the
drops and re-arms; `dlss-fsr-resident` and `fsr-dlss` passed all three phases, and `dlss-fsr-late`
stopped when Streamline's second initialization failed, which also happens without any hook. Both
Vulkan manifests are unchanged. The seven external DLLs match the tested build outputs by SHA-256.

| Component at this rebuild | SHA-256 |
| --- | --- |
| native\cfx_osd_core.dll | `06C9C932F52C2B53FF62ABD05FD4C68F9D4B398241610F13938294E68137D94A` |
| native\cfx_osd_hook.dll | `2886D763C2C9C962DD547AA724C32972CE7E1EE241B92EEFACDB169D83EE4350` |
| native\x86\cfx_osd_hook.dll | `E6D6B1FF244167C85A95FC731AD8D43E10BEC7889331F3EC58AA10E6B34292D3` |
| native\vk\cfx_osd_vklayer.dll | `D5FB129C6D232355F8280D7FAE379AE6FAD56C6199AC0108FC3921828CA5A7BE` |
| native\vk\x86\cfx_osd_vklayer.dll | `11F4A56E433020ED94610492F970475119972614A5C4F61E1E146486A5A70D27` |
| net10.0-windows\CapFrameX.OSD.Interop.dll | `8153F08BB906CBB14EFAD8530DBAE78D5913A83851D79D2BC044A437EC1B5A43` |
| net10.0-windows\CapFrameX.OSD.Controls.dll | `E128D12BFE8B3A3E2FABAE6A007E6B948A60F87F3E16D58CD649CD4C72A761FC` |

These are unsigned development binaries.

### OLED pixel orbit (2026-10-12)

The Controls DLL was rebuilt in `Release|x64` from OSD commit
`fbf561f419be8d8ded443c66b68fd5b381c64a82`, which follows the Ryzen badge PNG from the
entry below with the pixel orbit editor change. `OsdDesignDocument` round-trips an optional
top-level `pixelShift` object (`intervalSeconds` 10..3600, `radius` 1..32), validates it and exports it
only when enabled, so designs without an orbit keep their exact exports. The Layout tab edits it. Five
`Editor_PixelShift*` strings were added in all five languages; the en/ko copies in `Localization/` are
updated. Interop and native payloads are unchanged.

Verification: with this DLL, the generator reproduces `overlay-templates/OLED-Minimal.json` byte for
byte, reopens it through `OsdDesignDocument.FromJson` and renders it through the native preview.

| Updated component | SHA-256 |
| --- | --- |
| net10.0-windows\CapFrameX.OSD.Controls.dll | `CE1910C85157713B5B09185652DCBB0DECA06BE25949D742776906FDBF596F9A` |

### Ryzen badge highlight correction (2026-10-12)

The Controls DLL was rebuilt in `Release|x64` from the sibling OSD checkout at
`465ccccada514ed4450e05a52b52aee9f024bcb4` with its embedded
`Resources/HardwareBadges/Ryzen-Badge-Template.png` regenerated from the corrected
SVG. The three horizontal highlight paths above the Ryzen wordmark were removed
from the shared frame and complete badge SVGs. The palette badge, both portable
badge profiles and REDLINE now use the corrected graphic. REDLINE also aligns
AMD and PERFORMANCE at the same right edge.

Catalog version 5 updates the three affected saved starters only when their
name, ID and complete content fingerprint match the original version-4 export.
Edited, renamed and deleted profiles remain authoritative.

Verification: the Debug x64 application/test build succeeds in an isolated output
directory; all 125 focused profile, editor, badge and native-layout cases pass.
The three actual version-4 exports migrate to the corrected designs without
changing selection or profile count. The native-renderer preview is recorded in
`images/1.9.2/overlay-redline.png`.

| Updated component | SHA-256 |
| --- | --- |
| net10.0-windows\CapFrameX.OSD.Controls.dll | `BD01AF782642F14E08D810D96EE6E6812C0ECE231F1DF42B5D7CB933E498C051` |
| Embedded Ryzen-Badge-Template.png | `00123D9394D2EF3F401E5970D971F51927793D85C82700BF626207EE9AA5B2D1` |

### Committed hardware graphics snapshot (2026-10-12)

The managed and native payloads below correspond to OSD source commit
`465ccccada514ed4450e05a52b52aee9f024bcb4`. Their component hashes are recorded in
the feature entries below. The application now packages 28 graphics (26 SVGs and
two PNGs), including the additional Ryzen 7 9800X3D model, tier and complete badge.
Five portable examples in `overlay-templates` cover both Ryzen badges, REDLINE
(Ryzen 7 9800X3D/Radeon), APEX (RTX 5090/Ryzen 7 9800X3D), and FUSION
(RTX 5090/Core Ultra 9 285K). FUSION uses the original NVIDIA, GeForce RTX and Intel
Core Ultra 9 vector assets and aligns both right-hand header captions.

Final verification: the prebuilt-only Release application/test build succeeds,
all 138 selected editor, native-layout, localization and CPU-sensor regression
cases pass, all 28 graphics import through the editor, and all five example
profiles pass editor roundtrip and runtime validation. The normal source-project
restore graph was restored after checking the prebuilt build.

### Modular Ryzen hardware badge (2026-10-12)

The Controls DLL was rebuilt in `Release|x64` for .NET 10 from the sibling OSD
working tree at `265b991480f92fb4d18368d6540c70f54e896632` plus the pending editor
changes. The new Ryzen badge palette item inserts a standard container with three
independently replaceable image layers: the branded frame, vertical 9600X model
mark and orange Ryzen 5 tier mark. Its portable PNGs are embedded at twice the
default tile size (640x640, 80x310 and 90x80), with no external image dependencies.
The model and tier marks are graphic layers rather than live text fields.

Six SVG assets, including modular components and a complete badge, are available
through the existing graphics folder, bringing the bundled collection to 23 SVGs and
two PNGs. `overlay-templates/AMD-Ryzen-5-9600X-Badge.json` provides a ready-to-import
example. Provenance and the reference-inspired adaptations are documented beside
the graphics.

Verification: Release Controls and prebuilt application/test builds pass. All ten
badge integration cases pass, covering portable serialization/native loading,
Undo/Redo, the four-node tile budget, narrow and short canvases, nested containers,
independent copies, moving and resizing. The 49 existing selected editor/import/
localization regressions also pass. All 25 graphics import through the editor;
the composed badge was visually checked with the native renderer. Source, external,
Release app and test Controls DLLs match by SHA-256. No native or Interop refresh
is required for this palette preset.

| Updated component | SHA-256 |
| --- | --- |
| net10.0-windows\CapFrameX.OSD.Controls.dll | `B019052FB031703057BEF21D0950F2B846ED23A46A8C8CD1AC6837DB38F0E987` |

### Bundled hardware graphics and SVG import (2026-10-12)

The Controls DLL was rebuilt in `Release|x64` for .NET 10 from the sibling OSD
working tree at `265b991480f92fb4d18368d6540c70f54e896632` plus the pending editor
changes. Image import and file drop now accept self-contained static SVGs. The
import dialog starts in `Resources\OverlayGraphics` beside the application, with
the application directory as fallback. The main app packages 17 SVGs and two
original PNGs, including manufacturer/product logos and transparent variants;
their provenance and third-party notices travel with the files. Two additional
Radeon color variants use AMD red `#ED1C24`: red on transparent and white on red.
Their original path geometry is retained, and the adaptations are documented.

SVGs are rendered with SharpVectors.Wpf 1.8.6 and embedded as PNG using the existing
1024-pixel / 128-KiB budget. The SVG viewport preserves physical units, aspect ratio
and transparent margins. DTDs, scripts, external resources and recursive references
are rejected before rendering. Existing PNG/JPEG imports keep their behavior.
`CapFrameX.View` carries the managed package dependency for prebuilt-only builds;
central package management pins its version. No native or Interop refresh is needed.

Verification: the Release Controls build and prebuilt-only Release application/test
build pass, together with all 49 selected editor/import/localization regressions.
The 19 import cases cover portable embedding, transparency, physical units,
gradients, local references, Undo, rejected inputs and raster compatibility. All 19
bundled graphics import through the actual editor and were visually inspected on
light/dark backgrounds. The two physical-unit regressions fail before the viewport
fix. Runtime resources, the dialog start folder and managed dependency copies are
checked; source, external, app and test Controls DLLs match by SHA-256.

| Updated component | SHA-256 |
| --- | --- |
| net10.0-windows\CapFrameX.OSD.Controls.dll | `F2134F60228BB42672CF428ACF84F21AA6BF2A89309808E154B53B301C380EBC` |

### Native icon centering (2026-10-12)

All five native DLLs were rebuilt in `RelWithDebInfo` with VS 2026/v145 from the
sibling OSD working tree at `265b991480f92fb4d18368d6540c70f54e896632` plus the
pending icon-centering fix. A vertical panel containing one icon now gives it the
entire padded interior. Icons center their visible DirectWrite glyph bounds using
cached overhang offsets; the clipping rectangle stays fixed. Ordinary text keeps
its existing alignment. Existing profile JSON needs no migration.

Verification: all 35 selected managed icon-editor, icon-pixel and group-bar-pixel
tests pass against the staged core. The ten new icon-pixel cases cover two preset
glyphs, padding, rectangular frames, nested containers and scales 0.5/1/2,
including 72-pixel glyphs at scale 2. Eight cases fail with the previous core;
all ten pass with the new core, with at most 0.5 pixel of measured center error.
Fresh native `design`, `row_alignment` and the standalone CPU raster tests also
pass. Source build outputs, external payloads and Release app copies match by
SHA-256. The managed payload remains the preset-only editor below. Installed
Vulkan registration and installed layer files were not changed by this staging.

| Updated component | SHA-256 |
| --- | --- |
| native\cfx_osd_core.dll | `053F75691C6083FB5A29D2B07E1FC47AAA3F13708492383DC5C72CF27AA6CC5F` |
| native\cfx_osd_hook.dll | `89BCBE5E73AE886A24202A970D928B5201D7979525C386B172FD1AAF2E70C068` |
| native\x86\cfx_osd_hook.dll | `036F438C4CF13A90763E556BCC46D23542E08C78F4E651F233E548A3F432B371` |
| native\vk\cfx_osd_vklayer.dll | `248CB776107CFCCCD3781207CBDFE9BDABB3F71DD996FA091716A46D9DBF3AED` |
| native\vk\x86\cfx_osd_vklayer.dll | `5D82C539697E8A619804CE9C6FA7BEEBCAF36113ADE0881454D6C899159EEFF3` |

### Icon sizing and preset-only symbol selection (2026-10-12)

The Controls DLL was rebuilt in `Release|x64` for .NET 10 from the sibling
`CapFrameX.OSD` working tree at `265b991480f92fb4d18368d6540c70f54e896632`
plus the pending icon-editor fix. Icons now expose a size slider; canvas handles
and frame fields resize the glyph together with its frame. Slider changes respect
parent bounds and minimum dimensions, and each resize remains one undo operation.
Icons are selected exclusively from the existing symbol dropdown; the custom
glyph field and free icon-font picker are removed. All five embedded editor
catalogs and the English/Korean review copies include the size label and remove
the obsolete custom-symbol labels.

Verification: the Release Controls and prebuilt-only test builds pass, as do all
30 selected icon, localization and text-commit regression cases. The 11 icon cases
cover resizing at both canvas scales, padding, nested boundaries, undo, locking
and correct font/serialization when selecting a preset. An offscreen WPF rendering
confirms the simplified inspector and correct Network glyph (`U+E968`) in the
symbol dropdown and native preview. The external, app and test Controls DLLs
match by SHA-256.
Interop and all five native DLLs retain the previous payload below.

| Updated component | SHA-256 |
| --- | --- |
| net10.0-windows\CapFrameX.OSD.Controls.dll | `847F24980453E02C697A7F7AA25327A3180BFBE73AFAFA51B6ED5951A3EDE03D` |

### Full rebuild with Vulkan Auto SR lifetime fix (2026-10-12)

All seven bundled DLLs were refreshed from the sibling `CapFrameX.OSD` source tree
now committed as `265b991480f92fb4d18368d6540c70f54e896632`, including the Vulkan
Auto SR/ONNX lifetime fix and its native regression tests. The five native DLLs were
clean-built with VS 2026/v145 in `RelWithDebInfo`; Interop and Controls were rebuilt
in `Release|x64` for .NET 10. `CapFrameX.OSD.Integration` remains source-built in the
main repository and is not an external payload.

The Vulkan fix retains one ordinary reference to the already-loaded ONNX runtime
for the affected Intel Auto SR package, preventing its OpenVINO provider from
outliving that runtime. It checks the package path and loaded file versions and
does not preload ONNX. Real DOOM validation remains outstanding.

Verification: all 100 native CTests pass (16 core, 32 DXGI per architecture and
10 Vulkan per architecture). All 26 Vulkan ABI/lifetime integration cases pass
against these DLLs and again against the matching installed DLLs. The registered
x64/x86 layers are enabled in their matching HKLM registry views; each loader smoke
test completed 30 frames with three requested resizes and verified the loaded DLL
path. The seven external DLLs match the tested build outputs by SHA-256. Both
Vulkan manifests match the source manifest and each other; the English/Korean
review catalogs match their source files.

| Component at this rebuild | SHA-256 |
| --- | --- |
| native\cfx_osd_core.dll | `E051DD649C0669AB541341BA6B7E2084A6D15F2CEF24EB3C41BA24B4275117E2` |
| native\cfx_osd_hook.dll | `03E6EC5AA40A758C9BB6FAE30E9ABAB4D8596F195DAADC4C557454F9D773E077` |
| native\x86\cfx_osd_hook.dll | `FD5270CA2C9626163C8A3BCB758F40CA3FCA12384D7875A43248AC27C110248C` |
| native\vk\cfx_osd_vklayer.dll | `3B561A766B3A61E869A8E980868831F656523178D21FD9BE66D7F7DEF8522EB2` |
| native\vk\x86\cfx_osd_vklayer.dll | `AB4033F56290E3053E39D9A541A35B9ED53307DDA50CF4CC3DFA0EEC6686AF31` |
| net10.0-windows\CapFrameX.OSD.Interop.dll | `218867D9BE90E97B926F83AE1CB6528F67239DBBC06B60DB44363E36B550D3F3` |
| net10.0-windows\CapFrameX.OSD.Controls.dll | `C1D5ADF5789AFFF0BACAF806CFA21D685E476101AE700034785DA16A81ADAC53` |

These are unsigned development binaries. The entries below describe earlier payloads.

### Five-language overlay editor (2026-10-12)

The Controls DLL was rebuilt in `Release|x64` for .NET 10 from the sibling
`CapFrameX.OSD` sources committed as `89f86a02b4c97e83fac9e9515b778521dc05ee6c`.
Its embedded catalogs cover English,
German, Spanish, Russian and Korean: 447 editor strings and 148 gallery strings per
language, including the names and descriptions of all 68 templates. Language changes
refresh open controls and error messages without rewriting user profile names, overlay
text, source identities or pending text edits. The native and Interop DLLs are unchanged.

Verification: the Release source build and 304 selected CapFrameX regression tests pass,
including catalog/placeholder parity and preservation of profiles and pending edits during
language changes. Thirty WPF renderings cover the editor, sources, group inspector and
gallery in all five languages, including the 1080-pixel editor width. A prebuilt-only Release
application build with a fresh restore also passes; all seven bundled DLLs match that output
by SHA-256, and its restore graph contains no OSD source-project references. The normal
source-project restore graph was restored afterward.

| Updated component | SHA-256 |
| --- | --- |
| net10.0-windows\CapFrameX.OSD.Controls.dll | `1B33AAD249EB4A56B3497A4D081D25B9D34C001E51869DB67CBE2FCE2E70106D` |

This Controls DLL is an unsigned development build.

The English and Korean [editor and template catalogs](Localization/) are included beside
the prebuilt for public translation review. They match the resources embedded in the Controls
DLL. Update these copies when rebuilding that DLL; the editor loads its embedded resources.

### Composite tile editor development payload (2026-10-09)

The current binaries were built and verified from the sibling `E:\Code\CapFrameX.OSD`
working tree before committing. The corresponding source changes are now published on
`main` through `6faebc589e6fc57f836f54bcf101511c888d3afc`: native rich widgets in `542f107`,
composite editing and topology-aware bar layouts in `4d4debc`, and CPU architecture templates
in `6faebc5`. The only source edit after building was removal of a trailing blank line.
Builds use VS 2026/v145, native `RelWithDebInfo`, and managed `Release|x64`, .NET 10.

The payload adds editable nested containers, local grid drag/drop, layer order and locking;
independent metric typography, paired sources and duration/scaled-number formatting;
custom gauge arcs, minimal charts with value badges, and portable embedded PNG/JPEG images.
Chart overlap preserves foreground drawing order. CPU groups grow inside containers, and
three Turquoise presets bring the gallery to 62 templates. Existing row-overlay and RTSS
gating remain covered by the CapFrameX regression selection.

Verification: 1,600 editor checks and 1,159 native-preview checks pass; the CapFrameX selection
passes 763 tests plus 100 focused checks after final source-binding changes. Core passes 16
suites, DXGI 32 per architecture and Vulkan two per architecture. All five native backends
were rebuilt after the last renderer change, with six focused native suites rerun successfully
(331 design and 1,189 row-layout assertions). Actual production-designer mouse checks cover
container entry, local move/resize, locking, pulling a child out via Back, and Undo.
Reference/Compact/Wide previews were rendered with 8, 32 and 128 threads.
Before the caption correction below, Release source and prebuilt-only application builds
passed and all seven bundled files matched the prebuilt-only output by SHA-256; the
x64/x86 Vulkan manifests are identical.

The subsequent Turquoise Reference caption fix gives the frametime chart a separate,
editable `FRAME TIME` text element while keeping axis labels hidden. Native previews
still pass all 1,159 checks; the Controls payload and embedded starter scene were refreshed.
Already saved profiles remain snapshots and are not overwritten by template updates.

The subsequent inspector/gesture correction gives inherited and explicit fields stable
geometry, separates color inputs from the reset action, and accepts decimal points or
commas without thousands parsing. Empty optional colors restore inheritance. Root-canvas
move/resize can grow right/down within native size limits; legacy flow gestures convert
their measured geometry on commit, and layer-list drag uses the tile center. The editor
verification now passes 1,638 checks, including cancellation, undo and pixel-budget edges.
All 42 selected CapFrameX WPF tests pass, including ten new inspector layout/numeric-input
cases across light/dark themes and narrow/regular sizes. Actual mouse checks cover root
translation, horizontal resizing, layer-list positioning, Undo and the color section.
The refreshed prebuilt-only Release application builds successfully; all seven bundled DLLs
match its output by SHA-256. The native payload is unchanged by these editor corrections.
Debug/Release source builds also succeed. The ten new inspector tests additionally pass
against the exact Controls DLL recorded below.

The 2026-10-11 update defers design text bindings until Enter or focus loss; Shift+Enter
inserts a newline and source searches remain immediate. Pending text participates in save,
selection and close guards without changing the model while typing. Inspector text starts
at its label's left edge, removing duplicated padding and WPF's internal text inset.
All 57 selected WPF/host tests and 1,638 editor checks pass against this Controls payload.
Debug/Release source and prebuilt-only Release application builds pass; all seven bundled
DLLs match the latter by SHA-256. The normal Debug application output has been updated.

The subsequent bar-group update adds explicit member width/track height and a synchronized
Rows selector for either orientation. Exact member frames wrap without stretching; resizing,
caption changes and hardware source expansion use matching geometry. Invalid growth retains
the accepted preview and blocks saving until corrected. Existing profiles keep their legacy
packing until a dimension or Rows is edited. All 258 selected CapFrameX tests, 1,668 editor
checks and 1,159 native preview checks pass, including pixel measurements of all 32/128 bars
at 50%, 100% and 200% scale. The Controls DLL below contains this update; the native DLLs
and Interop are unchanged.
Debug/Release source and prebuilt-only Release application builds pass; all seven bundled
DLLs match the prebuilt-only output by SHA-256. The normal Debug output is updated.

These are unsigned development binaries. Real game compatibility and release signing remain
release checks; no installer or update-server release was made.

The manual height-fit follow-up hides the action for automatic bar groups and renames it
**Fit height to content** for other canvas groups. It uses unrounded content height,
retains real collision checks, and reports a successful fit only when geometry changes.
Nested fits tolerate floating-point boundary noise without allowing actual overflow.
All 119 selected regression tests and 1,668 editor / 1,159 native preview checks pass;
the 15 new fit-height cases also pass the final container-boundary assertion. Release
source and normal Debug builds pass. The Controls prebuilt below was refreshed from the
tested Release output; the normal Debug output contains the matching Debug build.

The width-resize follow-up makes horizontal tile resizing fit bar widths to the new inner
width while preserving the current columns and rows. Only shrinking below the minimum
one-pixel bar width plus gaps forces wrapping; direct **Bar width** edits still wrap normally.
Height-only resizing preserves the requested bar width. All 145 selected tests pass,
including actual resize-handle commits, nested groups, Undo and native pixel bounds after
stretching/shrinking. The 1,668 editor and 1,159 native-preview checks also pass. Release
source and normal Debug builds pass; Controls below is the tested Release binary and the
Debug output matches the sibling Debug build. Native and Interop DLLs are unchanged.

The initial template bar-layout follow-up balances sensor families after discovery, including
Vertical Thermal Panel's 16 effective clocks as 8 + 8. Gallery templates and built-in saved
profiles share editor/runtime geometry, prefer complete even rows, and retain explicit user
dimensions. Tests cover 8–128 sensors, odd sensor counts, nested tiles, scaling and the real
template/inspector path. All 154 selected cases pass (150 in the combined run and the four
inspector cases after correcting their assertion to use native text measurements), together
with 1,668 editor and 1,159 native-preview checks against the exact Controls payload below.
Release source and normal Debug builds pass. The Debug payload matches the sibling build;
native and Interop DLLs are unchanged.

The hybrid CPU follow-up preserves P/E/LP-E/D/LP topology through telemetry, editor members
and runtime binding. New hybrid bar groups separate core types into rows automatically;
8 P + 16 E clocks start as 8 / 8 / 8, while SMT loads retain every thread. **Separate core
types** controls the behavior explicitly; row selection, resize and Undo use the same
geometry as the native preview. Existing explicit layouts retain their settings.
All 266 selected tests pass, including four hybrid native pixel cases; the exact Controls
payload below also passes 1,668 editor and 1,159 native-preview checks. Release source and
normal Debug builds pass, and Debug Controls/Integration match their project outputs by
SHA-256. The prebuilt-only Release application also builds successfully, and all seven
bundled DLLs match its output by SHA-256. Native and Interop DLLs are unchanged.

The core-type template follow-up adds six **CPU architectures** templates and three saved
starter profiles: Core Types Overview, Core Types Compact and Core Types Thermal. Catalog
version 3 adds these profiles without overwriting edits, changing the active selection or
restoring deleted older profiles. The templates support the complete native core enum:
Standard, P, E, LP-E, D and LP; optional sensor families remain unbound when unavailable.
All 317 selected CapFrameX tests pass, including actual simulation sensor builders and
catalog migration. The exact Controls payload passes 1,752 editor and 1,219 native-preview
checks across 68 templates; thirty additional native renders cover five topologies.
Release source, prebuilt-only Release and normal Debug builds pass. All seven bundled DLLs
match the prebuilt-only application output by SHA-256; Debug Controls and Integration match
their project outputs. Only Controls is refreshed in this follow-up; the native and Interop
binaries retain their hashes.

| Component | SHA-256 |
| --- | --- |
| native\cfx_osd_core.dll | `C14AC5B90283EEA62BD2BF306C23DE93CA24334CAF5BA18056E6535A18A1BB0C` |
| native\cfx_osd_hook.dll | `DC236FA36F2B756D276CA09FAE02372D5E7D35028F4BD73894C64C901DE76D97` |
| native\x86\cfx_osd_hook.dll | `3503A72863D1F1AD1E6BE988C3A1EF1264ED2438D73D694D9AC44F57E97A0540` |
| native\vk\cfx_osd_vklayer.dll | `586727F9DDDB6C37582BC9F9E15FEB1CC6F101D235D00E6B25D880A9B60644A7` |
| native\vk\x86\cfx_osd_vklayer.dll | `8BE58112D93AB4EA4D754ABE360779D0E228A036F93D60B7BDADA0BEE758634E` |
| net10.0-windows\CapFrameX.OSD.Controls.dll | `27ACE6954C0994BA5270E4FDC2825162AC418C6918A81AE491A29E2238214CB3` |
| net10.0-windows\CapFrameX.OSD.Interop.dll | `F1A65ADA6720543CF1D01A04082EEA937B30B1E925D7BF0564F84F06FA302E07` |

Payload descriptions and hashes below are historical.

### Classic rows inside grid designs development payload (2026-10-09)

These earlier binaries were built from the source state now committed as
`c96c00296225a76b92ad6ab0c0fa3765558bc13d`, published on `main`.
Builds use VS 2026/v145,
native `RelWithDebInfo` and managed `Release|x64`, .NET 10.

The `classicRows` widget reuses the classic row builder in a fixed, movable tile. It preserves
the active profile's grouping, formatting, threshold colors, bars and graphs, with independent
classic value storage and a preview entry API. DXGI/Vulkan continue delivering classic entries
while a custom design is active. Empty/stale entry batches clear linked rows; classic mode
restores the latest batch immediately. Three hybrid presets bring the gallery to 59 templates.
CapFrameX deactivates design mode when RTSS is selected and prevents activation under RTSS.

Verification: 500 selected CapFrameX tests and 54 subsequent focused checks pass; 1,448 editor
checks, 1,129 native-preview checks, seven core suites (245 design assertions), 32 DXGI suites
per architecture and two Vulkan suites per architecture pass. The actual production designer
with isolated demo telemetry was checked by mouse for template selection, row-block resizing,
moving, Undo, saving and RTSS-disabled activation. Real game/RTSS validation remains a release
check. These are unsigned development binaries; release signing is still outstanding.

The subsequent saved-profile context-menu update passes all 552 selected CapFrameX
regressions and production WPF menu/dialog checks in light/dark themes at two window sizes.
Debug and Release source builds pass; that host update does not change these OSD payloads.

| Component | SHA-256 |
| --- | --- |
| native\cfx_osd_core.dll | `25682FA382E7B32B23EB90485B48A6BDE96E6915CE1D462C885B4E0C41EB8858` |
| native\cfx_osd_hook.dll | `E61F689AF9996618D577623C112DFC75C17F8481694DA3206F4F98EECDDC4D98` |
| native\vk\cfx_osd_vklayer.dll | `9C28EB395AEE3764B7945063B7A97BCBC30A2E0FD5557C386B0429642227D63E` |
| native\vk\x86\cfx_osd_vklayer.dll | `C14ECEF88FF256602381156B382187605D6827E9C3E2C8FB4B8700C993255485` |
| native\x86\cfx_osd_hook.dll | `239423E479AFEF5A61FA18259A1E1C63EDA6B4E9CC84736DA1642D87BACB627C` |
| net10.0-windows\CapFrameX.OSD.Controls.dll | `9DAD68813C22E749D8CCE7846F723BB1D3BF305DF72CB48AA29E1C3DD6AB1925` |
| net10.0-windows\CapFrameX.OSD.Interop.dll | `1CAC1CFC6ED8DE561A6A274E0785D74D961C19935B70465AF7AB3A92BFA0043C` |

Earlier payload descriptions below are historical.

### Vertical sensor groups development payload (2026-10-09)

The current submodule and managed binaries use OSD revision
`e490bdf250bb1eceb43f6d2d192df77a411b5acb`, published on
`codex/overlay-designer-1.9.2`. The five native DLLs were built at
`55ee5fa3206abe512c2aff68b5117bf1814fb5c0`; native sources are unchanged between these
revisions. Native builds use VS 2026/v145, `RelWithDebInfo`; Interop and Controls use
`Release|x64`, .NET 10.

Sensor groups support vertical bars, optional numeric values, 24–240 px track heights,
up to 32 responsive columns and collision-safe frame fitting with Undo. Four new vertical
hardware presets bring the gallery to 56 templates. Existing horizontal profiles retain
their serialized scene and appearance. Vertical captions scale with the document and runtime
zoom; hidden-value bars distinguish unavailable readings from measured zero.

Verification: 133 focused CapFrameX tests, 1,342 editor checks, 852 native-preview checks,
seven core suites (202 design assertions), 32 DXGI tests per architecture and two Vulkan
tests per architecture pass. Actual DX11/DX12/Vulkan test hosts render the vertical design
on x64/x86, including invalid updates, visibility, PID mismatch and expiry. Vulkan pixel
readback verifies missing/zero distinction. Mouse checks in the production designer with
isolated demo telemetry cover template selection, values, collision rejection, Undo and save.

This remains an **unsigned development payload**. The previously recorded Certum private-key
access issue is unresolved; release signing is still required. No installer or update-server
release was made. Payloads documented below are historical.

| Component | SHA-256 |
| --- | --- |
| native\cfx_osd_core.dll | `CD329E532A6664D7797D28F55D84B01573B56882C80251BC6023194745683DB6` |
| native\cfx_osd_hook.dll | `6A6E376967FC03E28DA754DE34F81EE9F5A57A4910331C4C6888689508C47B43` |
| native\x86\cfx_osd_hook.dll | `1C8B5F6F42E39EB0849B97BC52AB5E0115000020F2E6B52DB8C0BBDE4C423F4D` |
| native\vk\cfx_osd_vklayer.dll | `1C0DDE67D59F49D7D235E3C0BB2903790BCDD49C64822C9EC991A108C36F3A11` |
| native\vk\x86\cfx_osd_vklayer.dll | `2C1AA3D0EE5909516291B9FB25CCFC7DE0F09904E359EE08A69C967615C01B23` |
| net10.0-windows\CapFrameX.OSD.Interop.dll | `0BD90A444A7B047219FA00FDFECD53C721170C137A0FAA65825F12A26255D9AA` |
| net10.0-windows\CapFrameX.OSD.Controls.dll | `EC8D1C0F0F867FA465E618F86078879F5DF6983F25E3CC36F4F8D95AC1F06AEE` |

### Fine-grid designer and runtime designs development payload (2026-10-09)

All seven binaries below are built from OSD revision
`468d396ee724a94ea7119ac871e57e39379256b0`, published on the private repository's
`codex/overlay-designer-1.9.2` branch. Native builds use VS 2026/v145, `RelWithDebInfo`;
Interop and Controls use `Release|x64`, .NET 10.

The editor provides independent canvas tile placement/resizing, configurable 1–128 px grid
cells, snapping, resizable sidebars, a wider grouped source picker and 52 templates. Four
hardware-group presets bind complete CPU sensor families, including 32/64/128-member layouts.
CapFrameX exposes saved designs under Overlay → Designs and supplies the full telemetry catalog
to hook-free, DX11, DX12 and Vulkan output. Design and metrics are applied atomically through a
bounded, PID-specific, heartbeat-checked channel. Runtime placement and zoom remain effective;
classic entry rendering and the legacy template/entry API remain compatible.

Verification: 129 focused CapFrameX tests, 1,121 editor checks, 629 native-preview checks for
52 templates, seven focused core suites (134 design checks), 32 DXGI tests per architecture
and two Vulkan tests per architecture pass. Live DX11/DX12/Vulkan test hosts verify rendering,
invalid-update retention, visibility, PID mismatch and expiry. Vulkan GPU readback confirms
zero overlay pixels while hidden/retargeted/expired and correct 200% zoom. Actual mouse checks
cover grid conversion, cell size, independent tile/group drag/drop, edge resizing, sidebar
resizing, undo, saving and activation in the production designer with isolated demo telemetry.

This is an **unsigned development payload**. Certum signing was attempted, but SignTool could
not access the existing certificate's private key (`After Private Key filter, 0 certs were
left`). No replacement/self-signed certificate was used. Release signing remains required;
the previous signed payloads below are historical. No installer/update-server release was made.

| Component | SHA-256 |
| --- | --- |
| native\cfx_osd_core.dll | `92D2ECDBADA5A7657AEB10051EE60759C2037C2D6F40D4D662C0BC578AB6CF20` |
| native\cfx_osd_hook.dll | `F4CD128DA7D3D1A2597904DD58919BE83A6A64D4928C8663D3AFAA26CE0BF868` |
| native\x86\cfx_osd_hook.dll | `50FD0D7A7D8F87AADF28BE34E68D24E058AAAB6E161F48A7A080470127891450` |
| native\vk\cfx_osd_vklayer.dll | `A881493061ED3CA60C3938F5A30B0F2F3A94E675AB03EC1EFF769BC105BD0E46` |
| native\vk\x86\cfx_osd_vklayer.dll | `E260C7778665205E3B1DE4B5CFE25A9A744639D82C9A21462C585FFDC3771898` |
| net10.0-windows\CapFrameX.OSD.Interop.dll | `2D2838791825DBD9974A9190F7BD831F35B588E01CAA4F73F8F6D4CF02F991CC` |
| net10.0-windows\CapFrameX.OSD.Controls.dll | `C15849BFB51E26D096CECD90CD87D8CC9D6B11E4E1CA4AE6C8B9E26D6311D2B9` |

### Overlay designer templates and grouped sources development payload (2026-10-08)

The five native DLLs are built from OSD revision `08d648d12d6870de6ea0c174027c55848787790a`.
Interop and the newly included WPF Controls assembly are built from
OSD revision `532ce0a2cc3c032a3c22dde37d6602bc58405b06`, which adds grouped telemetry tiles,
profile-host integration and fixes expanded source headers under the CapFrameX MaterialDesign
theme. Native sources are unchanged. The local branch is
`codex/overlay-designer-1.9.2`; publishing that OSD revision is required before sharing a
source-based submodule checkout. The prebuilt path is independently usable.

This unsigned development payload supersedes the signed binaries listed below. It adds grid
and horizontal panel composition, styled tiles, hero metrics, bars, configurable gauges,
live native preview, validated custom templates and the reusable visual editor. The editor now
supports direct preview drag/drop, measured hit areas, resize handles, source binding and a
gallery of 48 original templates, including 24 Troy-inspired layouts. Source categories,
search, text telemetry and fixed multiline metrics complement stable resize previews which
commit once on release. CPU load/clock groups support up to 128 readings in one configurable
tile, with shared styling and individual member selection. The host now supplies saved-design
management; activation and template transport to games are deferred to the later Overlay-tab integration.

Builds: VS 2026/v145, `RelWithDebInfo` (embedded `/Z7` debug information for the local build
environment), and `Release|x64` .NET 10. The profile/group update passes 962
editor/template/gesture/gallery/source checks and 536 native-preview checks covering all 48
templates and 32/64/128-member groups. Native code is unchanged since its prior verification:
127 native design checks, four focused core suites, all 30 DXGI tests per architecture and both
Vulkan tests per architecture. The grouped native previews and actual WPF source hierarchy were
rendered offscreen and visually checked under light/dark application themes; stable
pointer/row-edge behavior is covered by gesture regression tests. All 84 focused CapFrameX
profile/telemetry/WPF tests pass. Details are recorded in
[`dev-plans/CapFrameX_1.9.2_Overlay_Designer.md`](../../dev-plans/CapFrameX_1.9.2_Overlay_Designer.md).
Staged hashes match the build outputs. Release signing and real-game design
activation have not been performed.

| Component | SHA-256 |
| --- | --- |
| native\cfx_osd_core.dll | `7058A745D9C300807B156C6A2CE1CE6925A5FA9A22EECED7CF781ABF4F6B6A89` |
| native\cfx_osd_hook.dll | `E4ED81F971B558416A3D6EFD3C50A7341A6E5AB8CF37CFD248542A1FF3A21BC3` |
| native\x86\cfx_osd_hook.dll | `FDC814542639B5D10E6F4B9A046170770F8B11C93F990DD580609EC5E7331E49` |
| native\vk\cfx_osd_vklayer.dll | `073A3D8A3A18C73E928114C0D4EE53CD0BC9813E42A73BB53B44E0DB7468974B` |
| native\vk\x86\cfx_osd_vklayer.dll | `0E9662EA7831E32532F55021894F4881B6E95768055D352E41113538F72CEB17` |
| net10.0-windows\CapFrameX.OSD.Interop.dll | `C20E6B2412E2D6BAB782554C81D91547B60A46A375E48C900085A3D4B36AC59D` |
| net10.0-windows\CapFrameX.OSD.Controls.dll | `01BD4CF934CFE95BB8315D5857C42D8CE65EB77A5A452C98F243D606461CAC10` |

### Signed 1.9.2.1 Beta payload (2026-10-07)

All five native DLLs and the managed bridge were rebuilt from OSD revision
`153cc1a8eea614151a001d0875381d084732a2bb` for the update-server build **1.9.2.1-beta**.
Fresh VS 2026/v145 `RelWithDebInfo` builds and a `Release|x64` .NET 10 bridge passed
all 79 native tests (15 core, 30 per DXGI architecture, 2 per Vulkan architecture).
PE architectures and identical Vulkan manifests with relative library paths were verified.
All six binaries carry valid Certum signatures from
`C0D5481E2ACBB9DD104A825A81EECF55557BA783` with RFC 3161 timestamps.
The signed app-output files were copied back here without rebuilding them.

| Component | Signed SHA-256 |
| --- | --- |
| native\cfx_osd_core.dll | `81f6aad2c34305f18f865279568a468fb41080248094da2a3c485b6167a87936` |
| native\cfx_osd_hook.dll | `3214ebd7cda740550405a41c98bcd2d0dffa9259526a33cd77865ba09466ba33` |
| native\x86\cfx_osd_hook.dll | `5818a666a3adfe627418040929572af97457329e66a5a6daf28e6923ff91868d` |
| native\vk\cfx_osd_vklayer.dll | `379c49defdf00215299747011bc8f22b200e8bdb0c152e8d5641883696e2715c` |
| native\vk\x86\cfx_osd_vklayer.dll | `64cf83dc4ced545f3d0b0572b5a04fdade95cf299a24e6bba73ecddd1d41273f` |
| net10.0-windows\CapFrameX.OSD.Interop.dll | `532861ff2d38e32018187c6cc7ab52166bd9c99b1a0b43582e5b3d59def630f0` |

### Percentage bar development payload (2026-10-06)

The five native DLLs and managed bridge were rebuilt from the source tree recorded by
OSD revision `153cc1a8eea614151a001d0875381d084732a2bb`, which adds percentage bars.
These were unsigned development binaries, superseded by the signed 1.9.2.1 payload above; the older signed beta payload below is
historical. Native builds use VS 2026/v145 and `RelWithDebInfo`; interop uses
`Release|x64`, .NET 10. The submodule is pinned to the same OSD revision.

Percentage entries support text, bar, or text followed by bar. Native entry API V2 is
additive and preserves the legacy struct/API; the in-game metrics channel accepts V5
(380-byte records, display mode at byte 376) plus V1-V4 as text. Bars clamp their fill
to 0..100, preserve the raw value, use the value's threshold color and smoothing, and
keep column widths across missing samples. DXGI and Vulkan x64/x86 share this renderer.

Validation: four focused core suites (including 1,193 row/raster checks and versioned
entry/missing-sample scene checks), all 30 DXGI tests per architecture, and both Vulkan
tests per architecture passed. All five native trees were rebuilt after the final layout
fix and the four core suites passed again. The percentage-bar CPU raster was inspected.
Staged files match build outputs by SHA-256 and PE architecture; Vulkan manifests remain
byte-identical. Real-game visual checks and release signing have not been performed.

| Component | SHA-256 |
| --- | --- |
| Core x64 | `bd8058bcd82657323b7f9b82b33fddf9107a60f4857415539c66e93e0c2ded86` |
| Hook x64 | `cc0c663e2ee16b1e28c76054ff2cba9cc0c9193c4061ae6440428f26bb3e1e82` |
| Hook x86 | `a9c139cd20da752d410ceb1932b063ffeaee5b610f3744d546b046055a36ebaa` |
| Vulkan x64 | `a20d07a404071337448efb0b079d1b43182e1ca6b65a11e18c6bc494c784d269` |
| Vulkan x86 | `e1d569b375f504aed7127abe827b0fdba933d5a42c2fa29d853650010f94aa93` |
| Managed interop | `b55ac7bfdc8022f75b5a5bd03d49fabbc66e3ca2b6303cdb832fe46159ce67e1` |

### Signed 1.9.2 Beta payload (2026-10-04)

All five native DLLs and the managed interop bridge were rebuilt from OSD revision
`9f82ac1fd6651a0c8dd0671045c54fa87cb91ca5` for CapFrameX **1.9.2.0-beta**.
Native builds use VS 2026/v145, Windows SDK 10.0.26100.0 and Vulkan SDK 1.4.335.0,
`RelWithDebInfo`; interop uses `Release|x64`, .NET 10. All **79 native tests passed**.
The six final binaries carry valid, timestamped Certum Authenticode signatures from
SimplySign certificate `C0D5481E2ACBB9DD104A825A81EECF55557BA783`.
The signed copies match the packaged MSI and portable payloads. PE architectures
and byte-identical Vulkan manifests were checked. Earlier hashes below describe
historical builds, not these signed beta files.

| Component | SHA-256 |
| --- | --- |
| Core x64 | `f2e2f6e9be14e7ef72a1f95845ec68befda89074d7a38b147fa6bb720f7146ef` |
| Hook x64 | `d65fc21685971486689514afed4a648ec07f7edfea50d359d899a4c188659aa8` |
| Hook x86 | `f28eed3fd512795ca4ee90f5ff3e03834a34df3c8f2a1fed49c65362d31dbe13` |
| Vulkan x64 | `4688d93bfd19e957f94530cdbb6110e6a8728405fec87d66ee67087ce98f57d2` |
| Vulkan x86 | `59a52fa26b6e270555413c522ed3b6dc1b9827ec38d5df47616abf6fc342aa21` |
| Managed interop | `e0f29cb46497c20db6bf2555ed99420573dbf7229880b797dba4b6d00364f9f9` |

### Previous build (2026-09-26)

All five native DLLs (core, hook x64/x86, Vulkan layer x64/x86) were rebuilt on **2026-09-26**
with VS 2026/v145 (MSVC 19.51.36260.0), Windows SDK 10.0.26100.0 and Vulkan SDK 1.4.335.0 in
`RelWithDebInfo`, from private OSD revision `9f82ac1fd6651a0c8dd0671045c54fa87cb91ca5`, which
contains the frame-cadence, early-attach install-race and chart-motion changes below.

### In-game chart motion (2026-09-26)

The in-game frametime chart now moves like RTSS draws it: the chart geometry is rebuilt at most
every 10 ms, always on a game present, and between two rebuilds the cached chart scrolls by whole
pixels at every present, so it stays sharp and meets the next rebuild pixel for pixel. D3D11
shifts the cached coverage mask in its chart shader. The D3D12 hook and the Vulkan layer, which
previously moved the chart only with a 30 Hz full-panel raster by one or two pixels at a time,
now receive pre-scrolled copies of each chart from the core (`cfx_osd_create_cpu_charts`) and
upload, per present, only the copy the chart clock selects; the panel text keeps its 5 Hz raster.

Two defects surfaced on the way and are fixed: the core's producer loop re-anchored its clock on
every timer wake without a present, so rebuilds drifted off the presents and each was handed
~10 ms too little wall time (the PresentMon replay would have run at ~0.86x on D3D12/Vulkan); and
the Vulkan layer rebuilt its textures for the whole intro fade whenever a panel frame raced the
staging ring's re-registration (27 rebuilds at 90 FPS, now one).

Verified with CapFrameX.Test's new `verify-osd-chart-motion.ps1` (D3D11 x64/x86, D3D12 x64/x86,
Vulkan x64/x86 at 60/90/144 FPS): the chart is placed at every present, keeps real time
(0.99–1.01x), never moves by two or more pixels at once (0 of ~9,500 presents) and is rebuilt at
`fps / ceil(fps / 100)` per second on presents. The frame-cadence, D3D12-native, late-attach,
FSR/XeSS routing, XeSS application-native, Vulkan learning and HDR suites pass unchanged. Cost at
144 FPS (presentStats, median of the per-10-s percentiles, test applications): about +8 µs per
present at p50 and +10 µs at p99 on D3D12 and Vulkan, split roughly evenly between writing the
chart copy and recording its upload; D3D11 about +2 µs.

All five staged DLLs match their build outputs by SHA-256 and PE architecture. The Vulkan
manifests remain byte-identical, and the signed managed bridge was retained (the new C API
functions are additive; the existing exports are unchanged).

| Native DLL | SHA-256 |
| --- | --- |
| Core x64 | `99A3F3D982B3427B763B6D1B7551A94DFBFCCEB2973744BF84CEE3283BD9B04C` |
| Hook x64 | `894035AB562CAC921DEDF1A7628AA6BF4EB49E15C06F0526A4792FD66A2325C5` |
| Hook x86 | `424267C4F809A40B1528C8717A5BE7F3747F4F75E08251300B88204FAC181F67` |
| Vulkan x64 | `1B5C422429A6E3EEA381700DF0C05D6A2A0B5EAC1681374FEB368F6D32D60A48` |
| Vulkan x86 | `09E790BD98995428ED9332954ACF6773FCD47D22D453CB62A4EB953F6FA1F5AC` |

### Early-attach install race (2026-09-25)

A vendor runtime loaded after injection is covered by two routes: the executable's
`GetProcAddress` IAT detour (delay imports included) hands out a detour synchronously, and the
loader-notification worker inline-patches the exports. When the worker was inside the API install
lock at the moment the game resolved an export, the route returned the untouched export; the call
then ran before its inline hook was enabled. For XeSS-FG's one-shot `InitFromSwapChain` the exact
queue was lost and the in-game overlay stood down for the whole session — about one
early-attached run in three. The route now waits for the worker (bounded to 2 s) and hands out
the inline-patched export; XeSS-FG resolves its exports before taking the lock, as FidelityFX
already did, so no loader-lock cycle is possible. Same change for FidelityFX `ffxCreateContext`.

The integration-test switch `CFX_HOOK_TEST_API_INSTALL_RACE_MS` forces that interleaving. With it,
a build with the former immediate fallback missed the initialization in 3 of 3 runs; the staged
hooks passed the new `early-attach-install-race` cases of `verify-osd-xess-routing.ps1` and
`verify-osd-fsr-routing.ps1`, and 10 of 10 unforced XeSS-FG early attachments (3 of them had to
wait for the worker, 15–78 ms).

All five staged DLLs match their build outputs by SHA-256 and PE architecture. The Vulkan
manifests remain byte-identical, and the signed managed bridge was retained.

| Native DLL | SHA-256 |
| --- | --- |
| Core x64 | `DD11B9A47D5E71278C79F2762FA628AEEC6A345FECC86F19D37ECCFB9A658DBC` |
| Hook x64 | `A0B9AD7B144AB1C44BD298F09E5A182304584229C3A06E503DAB645E3C4016A0` |
| Hook x86 | `B23D7203AE69B1B1287A6D7A23C21B04C8453812B60544D39859DA315A798122` |
| Vulkan x64 | `128E800A52E2D179EEC1BCFE6280981D64D24A46BAFBDB28364AC80F349DA8CF` |
| Vulkan x86 | `3A64FC25EA2A55F0744F7D674EBA0A81C6FEE2B321CDA5A263096AD044FD32D1` |

### Frame cadence under frame generation (2026-09-25)

The in-game overlay's local graph source (the hook's present ring, CapFrameX's default) mixed
two cadences whenever it drew on a frame-generation proxy. On Dying Light: The Beast with FSR 3,
the hook drew once per application frame on the FidelityFX proxy Present while the runtime
presented twice natively from its own thread, and every Present of either kind timed the ring:
Current FPS read ~300 for 200 displayed frames per second, and the graph advanced by only the
newest interval per draw, crawling at a fraction of real time (about 1/multiplier with MFG).

The ring is now timed by every native DXGI Present, nested in a proxy call or not (what
PresentMon counts); proxy Presents stand in only when no native Present arrived for 250 ms. Each
draw feeds the graph every frame recorded since the previous draw, and the ring is locked because
the runtime's presenter thread and the application thread tick concurrently. The Vulkan layer
only picked up the locked ring and a renamed accessor; its behaviour is unchanged.

All hook and Vulkan CTests passed in both architectures (29 + 2 each), including the new
`present_cadence` unit test (2x, 3x, 4x, 6x frame generation, passthrough, topology switches,
stalls, concurrency, and a negative control that reproduces the old behaviour). The staged hooks
passed the new `CapFrameX.Test` suite `verify-osd-frame-cadence.ps1` (12 cases: controls,
Streamline 2x/3x/4x/6x on x64 and x86, passthrough, real FSR 3 on the FidelityFX proxy with and
without toggling, real XeSS-FG): graph 1.00x of real time and the native framerate in every case.
The other OSD suites (D3D12 native, late attach, FSR/XeSS routing, XeSS application-native,
Vulkan queue families, Vulkan learning) passed with the same build. The staged hooks carry this
change together with the install-race change above; hashes there.

### Antialiased chart lines (2026-09-24, superseded)

The aliased one-pixel line turned every gentle slope into visible stairs. Charts now draw a
one-physical-pixel line with analytic antialiasing, identical on every path: the points are
rasterized on the CPU into an 8-bit coverage mask (x snapped to the centre of its column, y exact,
round-capped strokes with a one-pixel box filter across them, overlaps unioned with MAX). The
D3D11 paths (hook-free window, in-game D3D11) upload the mask into an R8 texture and composite it
once; D3D12/Vulkan composite the same mask through a Direct2D A8 opacity mask. Gamma-encoded SDR
targets use `coverage^(1/2.2)`, so the faint edge pixels keep their linear-light brightness and
the line stays continuous; linear (HDR) targets use the raw coverage. Snapping y to pixel centres
as before would keep the stairs even with antialiasing, so y is no longer snapped.

`OsdDebug.json` gains two optional knobs, read at every overlay activation (also inside the
game process): `chartLineWidth` (physical pixels, 0.5..4, default 1) and `chartLineGamma`
(1..3, default 2.2; 1 = raw coverage). Out-of-range values fall back to the defaults.

All **18 selected CTests** passed, the same selection as below. The raster tests now check
the coverage profile (one row on a pixel centre, an even split between two centres, one pixel
of coverage per column at every phase), smooth slopes without steps, no accumulation at joins
or retraced segments, and GPU/CPU composites against the shared mask.

Measured per chart against the previous build (same benchmark, three alternating runs,
medians; scrolling 5 s window, 60–500 FPS, 100–200 % zoom): a new chart generation costs the
present thread 1.0–4.0 µs CPU (previously 2.8–5.0 µs) and 5.0–5.9 µs GPU (5.5–6.8 µs); the
cached composite per game present is unchanged at 0.07–0.14 µs CPU and 0.05–0.17 µs GPU. The
producer thread spends 12–64 µs on points and mask (5–17 µs on points and vertices). The
Direct2D producer (D3D12/Vulkan) takes 97–213 µs per chart (146–371 µs).

All five staged DLLs match their build outputs by SHA-256 and PE architecture. The
Vulkan manifests remain byte-identical, and the signed managed bridge was retained.
In-game appearance still needs runtime verification after restarting CapFrameX and the game.

| Native DLL | SHA-256 |
| --- | --- |
| Core x64 | `DD11B9A47D5E71278C79F2762FA628AEEC6A345FECC86F19D37ECCFB9A658DBC` |
| Hook x64 | `53EE6B7750DBE9AB0832A2455A5A8C10C2A1919457D28B0A0D4FC0760F3673ED` |
| Hook x86 | `C6E88A8F51EDE3D636468358B23EBB6E6015A27BC3D586E5C5ACD5FA98EF1310` |
| Vulkan x64 | `A51B0AE5E124C3ED661E4412D7370FF3F35C9DDF3A4702070C40DF2DB2341EC9` |
| Vulkan x86 | `ABCE1172BBE5E8DB37A09C360CC47EBA275C49671D3CBB060DF1F059BB7E28EB` |

### One-pixel chart lines (2026-09-23, superseded)

Charts now use a hard, one-physical-pixel line at every UI scale. The hook-free/D3D11
renderer draws native LINELIST geometry with multisampling and line antialiasing disabled.
It retains the cached R8 MAX coverage mask and composites each chart once, avoiding
opacity accumulation where segments meet. D3D12/Vulkan use one aliased Direct2D path
with flat caps and bevel joins. Text antialiasing is unaffected.

Points snap to pixel centers. Time advances the chart in whole-pixel steps, and min/max
selection uses one physical pixel per column, preserving spikes. The compositor scroll
path explicitly uses nearest-neighbor sampling. Diagonals intentionally have pixel steps;
there is no soft fringe or round extension of the line.

All **18 selected CTests** passed: eight core tests on x64 (GPU and WARP raster,
CPU raster, geometry, row alignment, graph source, framerate graph and HDR composite),
four chart tests on x86, the D3D12 shader test on both architectures, and both Vulkan
tests on both architectures. Raster tests check one-pixel horizontal/vertical lines,
binary coverage, flat endpoints and constant opacity across fractional input positions.

All five staged DLLs match their build outputs by SHA-256 and PE architecture. The
Vulkan manifests remain byte-identical, and the signed managed bridge was retained.
In-game appearance still needs runtime verification after restarting CapFrameX and the game.

| Native DLL | SHA-256 |
| --- | --- |
| Core x64 | `71E0E8AC1B258415912C24D202F888EAAF1FCF41EB2E5704440334F706C02204` |
| Hook x64 | `45A25C58959A88ED8D587C79BEE5A7D918B9E083BF94368C8ACA6049CB921FBD` |
| Hook x86 | `69CE75A382FF18F80EEAF2D2F7ED93F506D1BFCC61A4ECE5A427865B8DE9A94D` |
| Vulkan x64 | `9BA80B9F60715ADC30DE389B37BCA01DA2540381DA037B9EA484B5396E13690B` |
| Vulkan x86 | `CBC2207409AEE0B52F12597C399D6A3454C0979F200F4B2C60509D9B145F33E5` |

### Chart coverage and joins (2026-09-23, superseded)

This earlier correction removed excess blending but retained soft, two-pixel lines.
Its coverage-mask approach remains in the current build; its rounded geometry does not.

The D3D12/Vulkan CPU renderer stroked each chart as one Direct2D path with round
joins. Separate segments previously accumulated opacity at spikes and changed edge
coverage when a straight line was subdivided.

The hook-free/D3D11 GPU renderer used round segment geometry, combined coverage in
one R8 mask per chart with MAX blending, then composited each chart once. This removed
the old triangle strip's overlapping, narrowed spikes. Masks are reused between geometry
uploads. Sample values, time mapping and column-extreme selection are retained.

All **18 selected CTests** passed: eight core tests on x64 (GPU and WARP raster,
CPU raster, geometry, row alignment, graph source, framerate graph and HDR composite),
four chart tests on x86, the D3D12 shader test on both architectures, and both Vulkan
tests on both architectures. All staged DLLs match their build outputs by SHA-256 and
PE architecture. Both Vulkan manifests match the build outputs and remain byte-identical.
The signed managed bridge was retained. No installed binaries or layer registrations
were changed; these payloads are picked up by the next CapFrameX build.

| Native DLL | SHA-256 |
| --- | --- |
| Core x64 | `6F4CCD94B8D5FD1D88923D12149303E9C596D94DCE171A8A72D460269DF6317C` |
| Hook x64 | `DB7DFFD2EEE8122760CB8952E529DD8BC450FDDE5A76DA632A6079A989964797` |
| Hook x86 | `C77695ECB4E3AB7A81A77400C8CDA6FAF65E200EED4EF1EC910C064617D43AE6` |
| Vulkan x64 | `10DF0A828439DABFEE1A4E798D59A258A51A55F026225A99F9B3FCA929235275` |
| Vulkan x86 | `6BE64FBD8BF56E41721AAEC5C5542379D03CC9D2A79B89883CF01BF0F1F9EFB9` |

### Previous combined rebuild (2026-09-22)

All five native DLLs were rebuilt on **2026-09-22** with VS 2026/v145 in `RelWithDebInfo`,
every tree with `--clean-first`, from the source state now committed as private OSD revision
`c8926eb549c66034ac72e62ff678eecd8c64bc20`: the compact value columns with their minimum
column gap, refresh-interval numerics, value-smoothing clock and antialiased chart lines
described in the next section, and in both hooks the render-progress changes described after
it.

These native payloads are **unsigned development builds**. The existing
`net10.0-windows` managed bridge retains its Certum signature from the rebuild below; its
only source change since then (`d801775`) is a documentation comment.

### Compact columns, refresh-interval numerics, value smoothing, chart lines (2026-09-22)

**Compact value columns.** A value column reserves only what its own values print. The
integer places follow the value at scene build and grow, never shrink, when a live value
needs another place; the grown widths survive scene rebuilds. Each column reserves only its
own widest unit instead of `MT/s` in every column. The label gap is 12 px (was 18 px) at
100 % zoom. Value columns stay at least three spaces of the value font apart (about 13 px at
the default 16 px font, formerly a fixed 8 px): where a column's widest unit meets the next
column's widest number (`5600 MT/s  2800 MHz`) the gap has to read clearly wider than the one
space between a number and its unit, and it now follows the value font scale. The test
renders are 17-27 % narrower than before. This replaces the uniform `MT/s` unit reserve and
the five-digit minimum of the 2026-09-20 section.

**Refresh-interval numerics.** The hook and the Vulkan layer no longer refresh
Framerate/Frametime at a fixed 10 Hz (Frametime used to be the newest single frame). Both
rows, and Displaytime in PresentMon mode, are the means over the interval between two
CapFrameX publishes and change together with every other metric
(`hook_poc/src/numeric_frame_means.h`). An interval without samples keeps the previous
means. The present frame ring holds 1024 samples. The hook-free overlay does the same in
`OsdOverlayBridge`.

**Value-smoothing clock.** Value smoothing advances by the time since the values were last
drawn instead of the render-loop tick. The hook-free panel is drawn once per refresh and the
in-game text layer every ~200 ms, so the values lagged their targets before: in-game with a
~1.4 s time constant, hook-free at 20 Hz and above by 40-90 % of each change per refresh.

**Antialiased chart lines.** Charts plot at most two points per column as wide as the line
(2 px x zoom): each column's minimum and maximum in the order they occurred. Columns are fixed
in stream time, so scrolling only moves the line instead of re-sampling several frames per
pixel, which flickered; spikes are kept. The D3D11 chart pipeline (hook-free window and the
in-game DXGI hook) draws one mitered triangle strip per chart (two vertices per point instead
of six per segment) and the pixel shader derives coverage from the distance to the centre
line, which antialiases the edges without MSAA. The CPU producer (D3D12 hooks, Vulkan layer)
keeps Direct2D's antialiased segments with the reduced points. `cfx_osd_chart_perf_bench`
measured, against the previous renderer on the same GPU: geometry CPU time 3.3-27.4 us ->
3.2-6.6 us per chart, GPU time per chart draw 0.31-2.19 us -> 0.35-0.49 us (only 60 FPS at
100 % zoom was not faster: 0.31 -> 0.35 us, a single measurement), CPU raster 282-1561 us ->
~230 us per chart at 60-500 FPS.

All twelve core CTests passed (`row_alignment`: 764 checks; `chart_geometry` rewritten for the
strip and the column reduction), as did the CPU raster test, 28/28 hook CTests per
architecture (including the new `numeric_frame_means`) and 2/2 Vulkan CTests per
architecture. The staged DLLs match their build outputs by SHA-256 and PE architecture; both
Vulkan manifests are byte-identical to the build output and unchanged. Not yet verified in a
game. Restart CapFrameX and the game to load them.

Input SHA-256 at build time:

- `src/core/ChartGeometry.h`: `C38C12478C5F60A8FD0DD40235FDC1029A5D2E683B3FBFA49722D94C7CA07D70`
- `src/core/ChartLayer.cpp`: `75E0E78D7F512C3C1E4DE297803C0D3B92D8FDC9B0FA4F192A1603BBCD1420E5`
- `src/core/ScrollChart.cpp`: `BA38EAC089C5CACE117B3E4B806C9861D2C4190DE41EF417A74A061380A1EA6A`
- `src/core/Widget.cpp`: `397E1473967F627B26DFA5CD7E4B8DA4B2049B144B523DCBC0C732966FF87E77`
- `src/core/Widget.h`: `E5C67EC72FCC2B2629F7C2B711AA11FFD7E50C1ED81F0ACC27C8D16C970042D3`
- `src/core/OsdInstance.cpp`: `1EB78FE41AE8BB7AC1B3F0639686D51A66C4416014D646E1C4AC4CF7A4C49B41`
- `src/core/OsdInstance.h`: `FF04282367D48A9FB6FC9BB262E0897A2DBB9BB7D60EF493E5CCDF9DAF67FC09`
- `hook_poc/src/frame_ring.cpp`: `7E8ABB90A1E990067D8AD54155F65C8F11BA1C1797E5544E7C515D9A9C9E9B07`
- `hook_poc/src/numeric_frame_means.h`: `6610D1337B43C1195BD4AF44A4BAEF240E6C1CDEBF75CD3F6E04C0C64892319B`
- `hook_poc/src/overlay_osd.cpp`: `80ED79A99D4C13D754EE622C41D3F86B0E27D18EC31D731DBED9C24B2A9FE96D`
- `hook_poc/src/hook_status.cpp`: `328FEE23204B7F982E13FFE7F3F7179E816C59DFD88B6A59E4D409DD9CDDD91A`
- `vk_layer/src/osd_feed.cpp`: `5FA9F049C98026B7EC53B36F3B3D961D9A197D2CF1B158A21E45EE8D60F8E0F3`

| Native DLL | SHA-256 |
| --- | --- |
| Core x64 | `55C312C7F283C22CC56B43115DA9C2227871B17A4D0A11A06A4F68EC7FB03305` |
| Hook x64 | `637742252FF157B2985FE7362EBAF2DC29C66E40B0C4780FC51AF87B5053D1B0` |
| Hook x86 | `7FFA74EB1746924F0B00FC07743E4E09165FC35753A991516BC5FBA7757C0425` |
| Vulkan x64 | `C89E597CD37B396E7CE8228FFABC03EE5195C14AF77AEAFF06E31A5537820403` |
| Vulkan x86 | `A554CFE91CD32E9467A58F8CCE254B612AE1BE2F278C166AE483AE12527289B0` |

### Render-progress diagnostics (2026-09-22)

The hooks publish a separate, coherent 64-byte progress channel with cumulative
Present/draw counts and the last successful draw's context. The host uses it to
verify ongoing rendering and to collect compact opt-in diagnostics. Existing
native status mappings remain byte compatible. See
[overlay diagnostics and rollout](https://github.com/CXWorld/CapFrameX.OSD/blob/main/Documentation/overlay-profile-diagnostics.md)
in the OSD repository.

Both hooks were built with VS 2026/v145 in `RelWithDebInfo` from an isolated copy
of `4e362b1aac895ea8681752ea1ea028f3559a08ac` plus the changes to
`hook_poc/src/hook_status.cpp`, `hook_status.h`, `hook_status_test.cpp` and
`overlay.cpp`. The `hook_status`, `renderer_arbiter` and `swapchain_lifetime` CTests
passed on both architectures. PE architecture and staged SHA-256 hashes were checked.

| Native DLL | SHA-256 |
| --- | --- |
| Hook x64 | `5AA5E4F03D65BF1E14A1201C60CE95D9CD2806DAC834775530596F0A8642F068` |
| Hook x86 | `429AC7BEB0F505BF7781CF39FD7B56728A55EE1E5D031F48723FFA2B6C2134D7` |

These two hooks are superseded by the combined rebuild above, which contains the same
render-progress changes.

### Fixed overlay value columns (2026-09-20)

Fixes [CapFrameX issue #441](https://github.com/CXWorld/CapFrameX/issues/441).
All metric rows share a column grid: short rows start in the first value column,
and complete numbers align at their right edge. Each unit follows its number with
one space at the cell's font size, including when other rows use more decimal places.
Spare unit space follows the unit instead of separating it from its number.

Every column reserves the same unit width. The standard is `MT/s`, the widest built-in
sensor/metric unit in the default font (46.416 px at a 20 px font size), measured at
the actual font scale. Wider units expand that reserve across the whole grid.
Numeric column widths account for the widest actual digit and each value's precision
and font scale. Live numeric updates retain the same positions. The additional gap
between value columns is 8 px at 100% zoom and scales with zoom.

Labels and ordinary text remain left-aligned. Text-only rows such as model names
span the available value area without widening the first numeric column. Mixed
text/numeric rows preserve entry order, and live text growth expands the shared
grid without overlapping the next column or shrinking again on shorter values.

All twelve core CTests passed on x64, along with `row_alignment` on x86.
The alignment test runs 597 checks per architecture for uneven row
lengths, all built-in units, standard unit reserves, custom units, precision, font
scales, zoom, text rows and live text growth. CPU raster reproductions of the issue
and the reported GPU/CPU sensor layout were visually checked. The existing CPU
raster and external D3D11 rendering tests also passed.

All five DLLs were rebuilt, checked for PE architecture, and staged in both this
folder and the Release app output with matching SHA-256 hashes. Restart CapFrameX
and the game to load them. These DLLs supersede the builds below.

Renderer input SHA-256 at build time:

- `src/core/Widget.cpp`: `286C6CF6046B747923664E05093516FE71EDBF27AD58030B9606F42E428B1ED4`
- `src/core/Widget.h`: `9E76627ABE4BF1DA936D76E83227775615530B05D5FFAE770503D210F961FE45`

| Native DLL | SHA-256 |
| --- | --- |
| Core x64 | `C1CF40AC660AF30388B192C66CF32741A18F84AE75DB45C4B652DA46D8E8EBAE` |
| Hook x64 | `CB0E57DB144CBBF91D3D7BEC4273A1B180252EDBC55CD8AD8B9D052391CFA4C6` |
| Hook x86 | `69709E607B54521F9E38CA035C9A0C09B9E80EDECB96B190B5FDF2021B8A72E4` |
| Vulkan x64 | `7A156E099DA456EEF8D9024EC2C905F1C38F2B1C220E4DFDE2FF6C5D4FF96AF6` |
| Vulkan x86 | `A4E17AFC98F5BFA5B18AAA17E8996F49979160CC9D1ACB454007EFE6F2A29515` |

### OSD log directory (2026-09-20)

All native log writers now use `%TEMP%\cfx-osd-logs`: `cfx_osd.log`, `cfxhook.log`,
`cfx_vklayer.log`, and `cfx_present_stats.log`. A shared native helper creates the
directory when needed, validates path capacity and handles directory creation failures.
The writers use Unicode paths. The Overlay tab's **Open OSD log folder** command creates
and opens the same directory, including when extended logging is disabled. This path
also applies in portable mode. Restart CapFrameX and the game to load the updated DLLs.

All 16 existing logging CTests passed (seven hook logger tests and the present-statistics
concurrency test per architecture). A temporary smoke host using the actual core, Vulkan
and statistics writer sources verified a new Unicode directory, reuse of the directory,
safe failure when a file occupies the directory name, and rejection of paths exceeding
the buffer capacity. All five staged DLLs match their build outputs by SHA-256 and PE
architecture. These DLLs supersede the builds below.

| Native DLL | SHA-256 |
| --- | --- |
| Core x64 | `78125B6722862469123614D0BBF7D7D161D2B9460DCECF14CB466BE17095015A` |
| Hook x64 | `2C86B0E7DA887E6F24E8FCD8677FF1EFE14E16EE0BB5D48E0100445A4E0EC3C8` |
| Hook x86 | `AFDD6D4F16EF506838A4E7E8DC43579F0796896E5C9F195A52B6D21168D90455` |
| Vulkan x64 | `7C3D307A63E0F0B65AC2BD98FFE82B8CA1C898305842299100BEDDB8824C7E6D` |
| Vulkan x86 | `785E9F6F8BBE1046843A076F669A8CB544D2EC4FE2C82FACD73532C6620FFC87` |

### Local Presents and live graph-source switching (2026-09-19)

Swapchain Presents now draw through the newest sample, independent of the PresentMon
replay-buffer setting. Both the DXGI hook and Vulkan layer explicitly select the graph
source through the additive `cfx_osd_set_graph_source` API. PresentMon remains the default
for existing hosts, preserving hook-free replay behavior.

Changing the source clears frametime/display-time history, synthetic timestamps and the
delivery-cadence estimate. The render thread resets its replay clock and graph scales
when it snapshots the source generation, including quick A -> B -> A switches between
render ticks. The entry values refresh on the switch, and each recreated renderer
receives its source again. This prevents old QPC timestamps and display samples from
keeping the local synthetic timeline outside the visible graph window.

All **70 native CTest invocations** passed: eleven core tests on x64, 27 DXGI tests per
architecture, two Vulkan tests per architecture, and the new `graph_source` test on x86.
The new test runs 70 checks per architecture against the real feed/snapshot/clock code,
covering local chart geometry without prebuffering, replay settings from 500 to 10000 ms,
PresentMon replay, both switch directions, rapid/repeated switches, history retention,
invalid input and concurrent feed/render snapshots. All five staged DLLs were checked
against their build outputs by SHA-256 and PE architecture; both Vulkan manifests match
the build manifests.

| Native DLL | SHA-256 |
| --- | --- |
| Core x64 | `D4261EF8467A6D1CDA7A0E8181A59496ACC66EBCB77485666C13A6607ED5639A` |
| Hook x64 | `D8C84435A5E4F544098B2780787354EC8A015753D8AB6C3915989EA9E585491C` |
| Hook x86 | `FBC73CD0D2F5FDC144A373D2EA360D55343BE4A650B354E23178CA025E250317` |
| Vulkan x64 | `48403F665AC4EC5F272B42F188EBAE27FD09794E5DB7604795F41B2FC011628B` |
| Vulkan x86 | `45FB4941B01023389BBFCE61E13B3157883E71BA601FEC0691F5D420B3F268B8` |

### Signed .NET 10 rebuild (2026-09-19)

The preceding binaries were rebuilt on **2026-09-19** from private CapFrameX.OSD
revision `0104ab98e694ff3eac37cd3bc5319402c93b8f3f`, with the migration of
Interop, Controls and Editor.Demo to `net10.0-windows` now committed as
`142ad1d5c46cbd5688068d03a48b893e4bb3a17c`. The managed bridge uses
.NET SDK 10.0.401 in `Release`; all five native DLLs use VS 2026/v145 in
`RelWithDebInfo`, from fresh x64/x86 build directories. All 68 native tests passed.

That bridge and those five native DLLs were Authenticode-signed with the Certum code-signing
certificate `C0D5481E2ACBB9DD104A825A81EECF55557BA783` and RFC 3161 SHA-256 timestamps.
The hashes in the monitor-bounds section below describe those signed files. The former `net9.0-windows` bridge
has been replaced by `net10.0-windows`; all consuming project paths were updated.
The following sections retain the history of the native fixes in this revision.

### Hook-free monitor bounds (2026-09-18)

All five native DLLs were rebuilt with Visual Studio 2026/v145 in `RelWithDebInfo` from
the source state now committed as private OSD revision
`0104ab98e694ff3eac37cd3bc5319402c93b8f3f`, fixing
[CapFrameX issue #440](https://github.com/CXWorld/CapFrameX/issues/440). These payloads
supersede the native builds below; the managed bridge and Vulkan manifests are unchanged.

`OverlayWindow::positionFixed` now anchors every placement to the selected monitor's
`rcMonitor`, including negative virtual-desktop coordinates. The primary-display fallback
also uses the full screen dimensions and no longer queries `SPI_GETWORKAREA`. Taskbar
position and size therefore cannot offset the overlay's anchors. Margins and the native
API remain unchanged.

The new `overlay_position` regression compiles the actual placement code with simulated
Win32 monitor queries. Its 439 checks cover all five anchors, taskbars on every edge,
nonzero margins, multiple monitors, negative origins, scaled overlay dimensions, relayout,
hidden panels and monitor-query failures. It failed 54 checks against the original source
and passes with the fix. `overlay_position_live` passed another 77 checks using a hidden
window on the current 3840x1600 display at 125% scaling. This live check does not change
the taskbar or display settings; additional monitor layouts are covered by simulation.

All 68 native CTests passed in both `RelWithDebInfo` and `Debug`: ten core tests, 27 hook
tests per architecture and two Vulkan tests per architecture. Each staged DLL was checked
against its build output using SHA-256 and PE architecture validation; both Vulkan
manifests still match the build output.

Renderer input SHA-256 at build time:

- `src/core/OverlayWindow.cpp`: `69480C5D60CA877C45F94A868E82EC4AE6F2CCAF490CA38DF5D3EE7165102B23`
- `src/core/OverlayWindow.h`: `CCD5FF65E9E3525C47C196C365DD070E3EFB7B7CBDFAB90B8D3441D77ADB82A7`

| Native DLL | SHA-256 |
| --- | --- |
| Core x64 | `A0ABAD043AA750E8D710F4375D9B42CB8D313FCCEB8ED7BB012561AA545BA4C8` |
| Hook x64 | `9EAD2288F5ECDC52B16137572734F8095AE7F0EAA2B916B3157809E6B1DD28EC` |
| Hook x86 | `6F716E0A273F4DBB67E9F0DC1F0514C6EB1ED1D6FFF60C0B4AE72E490DEE2593` |
| Vulkan x64 | `E23295F58837BF9DF7DF94B21FE206C17E746D5D53279D5D55DE606F14EDD2D6` |
| Vulkan x86 | `D55B25FCD8668507D156952F94F68496ED44077C17553482334217CE2A15AA26` |

### Complete native rebuild (2026-09-15)

All five native DLLs were rebuilt from clean private OSD `main` revision
`ad9ed5a4aa4b65f38849079d3020cdaf3fe773f8` using Visual Studio 2026/v145 and
`RelWithDebInfo`. Every CMake tree was freshly configured and built with `--clean-first`:
core x64, DXGI hook x64/x86, and Vulkan layer x64/x86.

All 66 native CTests passed: eight core tests, 27 hook tests per architecture, and two
Vulkan tests per architecture. Each staged DLL was checked against its build output using
SHA-256 and PE architecture validation. Both Vulkan manifests match the build manifests
byte for byte and retain their manifest-relative library paths.

These DLLs supersede the native payloads documented below.

| Native DLL | SHA-256 |
| --- | --- |
| Core x64 | `EF7B2D9D28F12FD6641DA366C18C43FEA86C4F609B3E79291A263CA75A733229` |
| Hook x64 | `7F8DE0379BF9943A70C5BD6E2045E68887EEB2353D7020F1424B0CBA0B4FF26B` |
| Hook x86 | `3DFBB81BB0D930CB33307A168A54B2ADEB69D938D47A3D8CAF86447E568A9254` |
| Vulkan x64 | `483C4C226C5CD39747B3B2BD44598A2E7D7EFAFE27683C59A6EC77CFA9BC420C` |
| Vulkan x86 | `2D4E8A5CBC16A280A34890E57EC47D05B535BA6D6F19E312B04211D602EF8891` |

### Asynchronous HookLog file output (2026-09-15)

The x64 and x86 DXGI hooks were built in `RelWithDebInfo` with Visual Studio
2026/v145 from the source state now committed as private OSD revision
`ad9ed5a4aa4b65f38849079d3020cdaf3fe773f8`. This revision includes FSR control log filtering
and asynchronous HookLog output. These hooks supersede the builds below.

With `CFX_HOOK_LOG=1`, HookLog captures the timestamp and formatted arguments in a fixed
2,048-entry buffer. A single writer on a private Windows threadpool performs all file opens,
batched writes and closes. Producers use interlocked lists and never wait for disk access or
queue space. Queue overflow and file failures are counted and reported on a successful write.
The writer preserves the existing PID/timestamp prefix and supports concurrent log readers.

Initialization runs on the hook's init worker, outside the loader lock. Enabled logging pins
the module so queued callbacks remain valid. The writer runs finite callbacks with no permanent
queue-wait loop; process detach only disables new log calls and never joins or flushes. Pending
diagnostics can therefore be lost at process termination.

All 54 native hook CTests passed (27 per architecture), with logging enabled for the real-hook
integration tests. Seven logger regressions cover a blocked writer, concurrent FIFO delivery
and original timestamps/arguments, overflow accounting, file-error recovery with a tail reader,
disabled logging, disabling during a write, ExitProcess with a blocked writer, and last-thread
exit after the writer is idle. The overflow test delivers 2,048 entries and reports all 14,337
losses from 16,385 calls while the producers finish before the writer is released.

| Hook | SHA-256 |
| --- | --- |
| x64 | `DE56205256B0BBCF2216683A5DA548711F8058F32139B14CF387475F3E32FDEA` |
| x86 | `601C6429F94C503EF7A00518F23B7B1838BC6A5126C5C9337ADC2ECBD638CDE2` |

### FSR control log filtering (2026-09-15)

The x64 and x86 DXGI hooks were rebuilt in `RelWithDebInfo` with Visual Studio 2026/v145
from private OSD revision `e6458355fe44f1ca6944a3ccff15ef3c090ef923` plus the local FSR
control log filter changes. These hook builds supersede the pair described below.

Accepted FSR control calls are grouped by their opaque context handle. The first state and
every ON/OFF transition are logged immediately; identical calls produce one summary per
context every ten seconds, including the suppressed-call count. A state transition includes
the pending count for the previous state. Successful context lifetime boundaries reset the
filter for reused handles. Filtering occurs before formatting/file I/O and does not gate
frame-generation telemetry or presentation work.

All 40 native hook CTests passed (20 per architecture). The new regression simulates the
AC Shadows pattern: 11,090 accepted ON calls at approximately 68 Hz produce 17 entries
(one initial state and 16 summaries). It also covers immediate transitions, interleaved
contexts, handle reuse, bounded context storage, and concurrent calls without lost counts.

| Hook | SHA-256 |
| --- | --- |
| x64 | `B42DF7B867243B4D71B919314B60407B63DDC65A2117D3DD1234AC83989AC12D` |
| x86 | `74C892361C1EDE4C13BF3A884A26D799FB4DE91FD61E45817775E9A51F7016D8` |

The core, managed bridge, and Vulkan payloads retain the provenance documented below.

### Framerate graph correction (2026-09-15)

All five native DLLs were rebuilt in `RelWithDebInfo` with Visual Studio 2026/v145 from the
source state now committed as private OSD revision `e6458355fe44f1ca6944a3ccff15ef3c090ef923`.
It contains the framerate graph correction in `OsdInstance`, `Widget`, and `ScrollChart`,
plus the `apps/framerate_graph_test` regression.

The renderer now honors `ShowGraph` for the `Framerate` entry, deriving per-frame FPS as
`1000 / frametime_ms` on the existing replay timeline. FPS has its own adaptive scale, while
Frametime and Displaytime retain their shared millisecond scale. Each enabled graph is drawn
even when several entries share a group. CapFrameX's `OsdOverlayBridge` also feeds timestamped
frametimes when only the FPS graph is enabled, with no duplicate samples when both are enabled.

All 50 native CTests passed: eight core tests, 19 DXGI hook tests per architecture, and two
Vulkan tests per architecture. The new regression checks timed and legacy samples, FPS values,
independent scaling, invalid samples, and graph visibility in separate/shared groups. A CPU
render of all three graphs was visually checked, and the existing raster/scale regression also
passed. All five payload copies were checked with SHA-256 and PE architecture validation.
The managed interop DLL and Vulkan manifests are unchanged.
The user subsequently confirmed the Vulkan in-game graph after the registered x64 and x86
layer DLLs in the installation folder were updated to these builds.

### Earlier native builds

The core, x64/x86 hook pair, and x64/x86 Vulkan layer pair were rebuilt on 2026-09-13 in
`RelWithDebInfo` from private OSD revision `573dbe28d0fc607d782ce5f2d3a1fea9575f65d7`.
Every native tree was configured with `-G "Visual Studio 18 2026"` (toolset v145) and built
with `--clean-first`. This revision adds native Vulkan compatibility probing and retains the
DXGI compatibility-channel snapshot fix and live routing updates from `ffd1609`.

The Vulkan builds used the locally installed Vulkan SDK `1.4.335.0` headers and its bundled
glslangValidator `16.0.0`. Both `hook_poc` and `vk_layer` compile the core sources into
themselves, so all five DLLs were rebuilt together. All 41 native CTest cases passed: seven
core tests, 15 hook tests per architecture, and two Vulkan tests per architecture. The copied
payloads were checked against their build outputs with SHA-256, and their PE architectures
and identical, manifest-relative Vulkan manifests were verified.

The hook pair was subsequently rebuilt on the same date from the source state now committed
as private OSD revision `f8fd7f7114d77df0282f07f3a6cfa4d5f04ecc9c`, containing the
Dying Light FG queue-capture corrections in `hook_poc`. Factory proxies are unwrapped, and
each factory/ResizeBuffers1 callback is classified before hooking: only a callback in the
Windows system DXGI image can establish a native presentation queue. Streamline can patch
the native factory's shared vtable directly, so COM identity alone does not establish this.
DXGI private data retains proven queues per swapchain and updates them after native
`ResizeBuffers1`. An interposed factory argument cannot overwrite an inner native binding;
without such a binding, native OSD drawing is suspended and observed-queue fallback is blocked.
The hook also intercepts the underlying native DXGI methods when Streamline has replaced
their shared-vtable entries before attachment. It resolves those methods from the matching
system DLL's PE data (validated headers, sections, pointer relocations and executable targets),
then hooks their live addresses with separate trampolines. The file is never executed, and
there are no version-specific offsets. The inner capture records the queue actually passed
to DXGI; the outer callback preserves that binding after its vendor work completes.
Device comparisons and captured application queues resolve Streamline's native interfaces.
Interposed factory calls suppress OSD work while releasing the lifecycle lock so that a
runtime waiting for another thread's Present can complete.
DXGI bootstrap now creates a WARP software device/swapchain to discover native method
addresses. It never opens a hardware D3D11 device or falls back to one: the startup crash
dump showed the early hook worker entering EOS's D3D11 wrapper and NVIDIA's hardware-device
initialization before an access violation. Hardware game swapchains still use the shared
native DXGI methods discovered through WARP.
All 38 hook CTests passed (19 per architecture), including WARP queue-binding regressions,
native factory/resize capture, and a real-hook integration test with a patched native factory
vtable that substitutes another same-device queue and waits for a presenter thread. The
queue-substitution regression now requires the substituted inner queue. It fails with the
preceding hook build `89761881` (exit 18) and passes with the current DLLs. PE validation also
covers mismatched/truncated images, foreign slots and non-executable/out-of-image targets;
both ASLR header adjustment and the x86 vtable's executable-section layout are exercised.
An additional test intercepts the real D3D11 export, rejects hardware bootstrap calls, and
requires software bootstrap to install the hooks. It fails against hook build `2e0d7b9d`
(one hardware call, no software call) and passes with the current DLLs.
Queue-state value 5 now distinguishes an unproven replacement binding from initial queue
discovery. The managed probe keeps a recoverable hook-free fallback instead of scheduling
early injection for this condition or for queue loss after confirmed rendering. While hidden,
the generic native route continues checking its current swapchain's proven binding, without
submitting GPU work. A fresh heartbeat and explicit queue allow a retry; new submissions
must confirm recovery. Dying Light in-game verification on 2026-09-13 (PID 3648,
15:14-15:17 local time) confirmed DLSS FG -> off -> FSR FG -> DLSS FG. The hook retained
the inner DXGI queue when it differed from the Streamline argument, resumed OSD submission
251-371 ms after queue capture, and logged 30,960/30,960 generic-route submissions with
zero misses. No restart or HookFree fallback was recorded; the hidden-fallback recovery
branch was not exercised by this game run. A separate late-host-attachment run timed out
and advanced the compatibility stage while host metrics were still empty; this needs a
separate probing review.

### Current SHA-256

As of the frame-generation telemetry rebuild (2026-10-14):

- managed bridge SHA-256: `8153F08BB906CBB14EFAD8530DBAE78D5913A83851D79D2BC044A437EC1B5A43`
- editor controls SHA-256: `E128D12BFE8B3A3E2FABAE6A007E6B948A60F87F3E16D58CD649CD4C72A761FC`
- core SHA-256: `06C9C932F52C2B53FF62ABD05FD4C68F9D4B398241610F13938294E68137D94A`
- hook x64 SHA-256: `2886D763C2C9C962DD547AA724C32972CE7E1EE241B92EEFACDB169D83EE4350`
- hook x86 SHA-256: `E6D6B1FF244167C85A95FC731AD8D43E10BEC7889331F3EC58AA10E6B34292D3`
- Vulkan x64 SHA-256: `D5FB129C6D232355F8280D7FAE379AE6FAD56C6199AC0108FC3921828CA5A7BE`
- Vulkan x86 SHA-256: `11F4A56E433020ED94610492F970475119972614A5C4F61E1E146486A5A70D27`

## Contents

- `net11.0/` — `CapFrameX.OSD.Design.dll` (the design editor's model without its window, for the 2.0 service)
- `net11.0-windows/` — `CapFrameX.OSD.Interop.dll` (managed P/Invoke bridge, x64) and
  `CapFrameX.OSD.Controls.dll` (reusable WPF design editor and native preview)
- `Localization/` — copies of the English, Korean and Simplified Chinese editor and template
  catalogs (`Editor.<code>.json`, `Templates.<code>.json`) for translators. The editor reads the
  catalogs embedded in the Controls DLL, so these copies change only together with that DLL
- `native/cfx_osd_core.dll` — native renderer (x64, RelWithDebInfo)
- `native/cfx_osd_hook.dll` — x64 DXGI hook, including exact swapchain capture through
  Streamline's factory methods, FidelityFX frame-generation creation APIs, and XeSS-FG's public
  `GetSwapChainPtr` API, with RTTI fallback. `IDXGISwapChain::Release` is never hooked. Instead,
  each concrete swapchain has a generation-qualified DXGI private-data sentinel that only queues
  destruction notifications; renderer cleanup runs later outside the COM destruction callstack.
  Every native/vendor `ResizeBuffers*`, FidelityFX replacement/destruction, and generic DXGI
  `CreateSwapChain*` boundary waits for submitted overlay work and releases all overlay backbuffer
  references. Native DXGI calls retain lifecycle exclusion across the original call. Vendor proxy
  resizes and interposed factory calls keep an external-mutation guard active while dropping the lifecycle
  lock: real Presents can satisfy a runtime rendezvous, but they skip OSD work until the mutation
  and lifetime-generation update complete.
  Proxy rendering is bound to the application queue supplied during initialization and rejects
  queues whose native D3D12 device does not own the swapchain. The generic D3D12 route uses the
  exact factory/resize queue when the captured callback belongs to system DXGI. An interposed
  callback's application queue does not prove which queue its native output swapchain uses;
  without an inner native binding, the generic route declines drawing until a native capture
  establishes one. DXGI owns this binding, so replacing the swapchain cannot carry a stale
  queue into the next object. Late attachment to
  an uncaptured swapchain may still use an observed DIRECT queue. The route retires resources
  when its selected queue changes and waits for a bounded, buffer-count-sized run of subsequent
  Presents before rebuilding and submitting on the replacement queue. It retains FidelityFX
  creation/destruction hooks as swapchain-lifecycle boundaries even while other vendor presentation
  and status hooks are disabled, unless a compatibility profile explicitly keeps the generic native
  route authoritative across FidelityFX transitions. FidelityFX module basenames and caller
  identities are activation-neutral, so a late attach that missed creation may use an eligible
  native DXGI Present with an observed, device-matched DIRECT queue. Once a captured FidelityFX
  replacement swapchain exists, its proxy Present and API-provided queue are exclusive;
  independently driven native output Presents are suppressed. Frame-generation telemetry is a
  separately compiled provider-control component with no DXGI, D3D, queue, or renderer
  dependency. It observes
  Streamline DLSS-FG, FidelityFX FSR-FG, and XeSS-FG through their explicit control/status APIs;
  Streamline late attach resolves the two documented DLSS-FG entry points and removes those hooks
  at the documented feature-unload boundary. Compatibility profiles can therefore disable every
  optional vendor factory, Present, Resize, or swapchain-lifecycle hook without suppressing
  telemetry. When the loader unloads an image that holds any telemetry target, the unload
  notification removes those hooks while the image is still mapped and returns that provider to
  N/A, so a runtime loaded again is armed afresh; the FidelityFX creation and swapchain-instance
  hooks still arm once per process. V1 compatibility bits 0 and 4 are reserved and ignored: avoiding the shared Release
  hook and intercepting generic DXGI factory lifecycle boundaries are now universal invariants,
  not per-title switches.
  The hook publishes status block **version 2** (`Local\CfxOsdHookStatusV1_<pid>`, 128 bytes; the
  first 64 bytes are the unchanged V1 layout): the InstallHooks phase plus a FidelityFX
  module/export detail, the compatibility flags it applied and the channel version they came
  from, present coverage of the profiled route, packed frame-generation telemetry, the D3D12
  queue state, the last decline reason and the route source of the most recent present.
  Compatibility flags arrive through channel **version 2** (`Local\CfxOsdHookCompatibilityV2_<pid>`,
  64 bytes, publication marker at byte 44 written first and sequence counter committed last;
  matching, stable counters protect the payload; older V2 hosts with a zero marker remain
  readable but require an upgrade for this guarantee; the 16-byte V1 mapping is still honoured
  when no V2 mapping exists). The hook keeps the V2 view mapped and polls it from the Present
  path every 250 ms: the XeSS-FG queue-route bit flips both ways, while the generic D3D12 route
  and the FidelityFX lifecycle switch only ever turn on. Turning the generic route on makes the
  Streamline/XeSS-FG proxy detours pass straight through; turning the FidelityFX lifecycle
  switch on revokes a captured replacement swapchain's presentation ownership and makes its
  proxy Present pass through as well, so a frame-generation change inside the running game no
  longer costs the overlay. Both rebuild the renderer on the native route. Neither can be taken
  back in process, because a hook that was never armed cannot be armed afterwards and a released
  ownership claim cannot be reconstructed; requesting that is reported as `pendingRestartFlags`.
  `liveReloadCapabilities` is therefore `0xE`. `CFX_HOOK_TEST_HANG_PHASE=<phase>` (test seam)
  stalls the install at that phase for 60 s so a host can be tested against a hung install.
- `native/x86/` — x86 DXGI hook. The hook DLL alone: `HookInjector` resolves the target's 32-bit
  `LoadLibraryW` from the x64 app, so no separate 32-bit injector is shipped
- `native/MinHook.LICENSE.txt` — BSD license for MinHook, statically linked into both DXGI hooks
- `native/vk/` — x64 Vulkan implicit layer + loader manifest (`cfx_osd_vklayer.json`; up to 1.9.2
  `cfx_osd_vklayer_v1.json`)
- `native/vk/x86/` — the same pair for 32-bit Vulkan games

Both manifests are byte-identical; only their folder decides which DLL the loader picks up,
because `library_path` inside them is relative. Keep each DLL next to its manifest.

The current installer defaults to `C:\Program Files\CapFrameX`. It installs
`cfx_osd_vklayer.dll` and `cfx_osd_vklayer.json` in
`C:\Program Files\CapFrameX\vulkan` for x64 and
`C:\Program Files\CapFrameX\vulkan\x86` for x86. Earlier installers used
`C:\Program Files (x86)\CapFrameX`.

The WiX installer registers each manifest in its **own** registry view under
`HKLM\SOFTWARE\Khronos\Vulkan\ImplicitLayers` — the x64 one in the 64-bit view, the x86 one in
WOW6432Node. That split is load-bearing, not cosmetic: the Vulkan loader identifies a layer by
the name inside the manifest, so a manifest reachable by processes that cannot load its DLL
shadows the correct registration and disables the layer for that bitness. Portable builds stage
the files but do not change the registry.

## Updating (requires access to the private repo)

```powershell
# From the private CapFrameX.OSD repository root
dotnet build .\CapFrameX.OSD.sln -c Release

Push-Location .\CapFrameX.OSD
cmake --preset vs2026
cmake --build build --config RelWithDebInfo

cmake -S .\hook_poc -B .\hook_poc\build -G "Visual Studio 18 2026" -A x64
cmake --build .\hook_poc\build --config RelWithDebInfo
ctest --test-dir .\hook_poc\build -C RelWithDebInfo --output-on-failure

cmake -S .\hook_poc -B .\hook_poc\build-x86 -G "Visual Studio 18 2026" -A Win32
cmake --build .\hook_poc\build-x86 --config RelWithDebInfo
ctest --test-dir .\hook_poc\build-x86 -C RelWithDebInfo --output-on-failure

cmake -S .\vk_layer -B .\vk_layer\build -G "Visual Studio 18 2026" -A x64
cmake --build .\vk_layer\build --config RelWithDebInfo
cmake -S .\vk_layer -B .\vk_layer\build-x86 -G "Visual Studio 18 2026" -A Win32
cmake --build .\vk_layer\build-x86 --config RelWithDebInfo
Pop-Location
```

Then copy the managed bridge, core, x64/x86 hooks, and both Vulkan layers/manifests from their
`RelWithDebInfo` outputs into the matching folders above, and record the matching OSD commit
and payload hashes in this document. The Vulkan manifests keep the name the build emits,
`cfx_osd_vklayer.json`.

Copy those files one by one, never a whole `RelWithDebInfo` folder: the build outputs also
hold the ctest executables and `cfx_inject.exe`. That injector was deliberately dropped when
`HookInjector` learned to resolve the target's 32-bit `LoadLibraryW` itself, and a bulk copy
is how it silently reappeared under `native/x86/` once already.

**When the Vulkan layer code changes, the installed layers have to be updated as well.** The layer
compiles `vk_layer/src` with its shaders, the core sources (`${CFX_OSD_CORE_SRC}`) and the `hook_poc`
feed sources listed in `HOOK_SHARED_SRC` (`vk_layer/CMakeLists.txt`). After a change to any of them,
the `vk` DLLs here carry new code, but Vulkan games keep loading the registered copies, normally
`C:\Program Files\CapFrameX\vulkan` and `vulkan\x86`. Copy both new `cfx_osd_vklayer.dll` there
(elevated), or register this checkout's payload as described below, and keep a backup of the replaced
DLLs. The manifests there only change with the layer's version: the first layer change after a release
raises `implementation_version` by one, in the OSD repo's `vk_layer/cfx_osd_vklayer.json` and in both
manifests here, and then both manifests go to Program Files too. A change to another `hook_poc`
header alone does not change the layer's behavior, only `CFX_VK_COMPATIBILITY_BUILD`, the build hash
CapFrameX binds learned Vulkan profiles to; updating the installed copies is optional then.

For Vulkan runtime tests, also check the manifest paths registered in both HKLM registry views.
The loader uses the DLL beside each registered manifest, even when CapFrameX runs from its
build output. The default installed paths are `C:\Program Files\CapFrameX\vulkan` (x64) and
`C:\Program Files\CapFrameX\vulkan\x86` (x86); older installations may still have registrations
under `C:\Program Files (x86)\CapFrameX`. Development registrations can point at build outputs.
Always use the registered paths to identify the active DLLs. Updating this prebuilt folder and
rebuilding the app does not update the installed copies. Use an updated installation
or run [`scripts/Register-DevelopmentVulkanLayer.ps1`](../../scripts/Register-DevelopmentVulkanLayer.ps1)
from an elevated PowerShell for this checkout. It validates both architectures, backs up the
CapFrameX registrations, disables older HKLM entries, and selects the matching development
payload in each registry view. `-ValidateOnly` previews the plan without changes; `-Restore`
reverts the recorded HKLM changes. Restart the Vulkan target to load the
updated layer; a process already running retains its loaded DLL.

Configure every native tree with the **same** toolset the core preset pins (`-G "Visual Studio 18
2026"`, toolset v145, matching the `.vcxproj` projects in this repo). `hook_poc` and `vk_layer`
take no preset, so passing `-G` explicitly is what keeps them in step: core, hook and layer all end
up loaded in the same game process, and a silent toolset split between them is hard to spot.

Rebuild **all** native trees, not just the core: `hook_poc` and `vk_layer` compile the core sources
into themselves (`${CFX_OSD_CORE_SRC}`), so a core change that is not followed by a rebuild of
those two leaves them silently behind.
