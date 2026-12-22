---
paths:
  - "source/**/FrameGeneration*.cs"
  - "source/**/*Upscal*.cs"
  - "source/**/HookFidelityFxVersionProbe*.cs"
  - "source/**/HookFrameCountsProbe*.cs"
  - "source/**/HookSideChannel.cs"
  - "source/**/HookModuleScanner.cs"
---

# Upscaler and frame generation versions, frame generation factor

`UpscalerVersion` ("Upscaler version") and `FrameGenerationVersion` ("Frame generation version",
issue 481) name what the target runs, as "FSR 3.1.5", "DLSS 310.7.130", "DLSS RR 310.7.130" or
"XeSS 2.0.2", and `FrameGenerationFactor` ("Frame generation factor") how many frames reach the
display per rendered one ("2x", "3x", "4x"), in the classic rows, tile designs (semantic keys
`upscalerVersion`, `frameGenerationVersion`, `frameGenerationFactor`) and the remote API. Only what
is proven to run is named, never what is merely loaded or set: games load the libraries of
every technique they ship. The proof comes from the in-game renderer, the hook in a Direct3D game
and the Vulkan layer in a Vulkan game (see "Vulkan games" below), so the entries are renderer-gated
like `FrameGenerationTechnology` and `FrameGenerationStatus` and read "N/A" with RTSS and the
hook-free window. Unlike those two, which the hook's and the layer's OSD substitute in their classic rows,
CapFrameX fills in these values: `OverlayEntryProvider` asks `IUpscalingTechnologyVersionService`
(`UpscalingTechnologyVersionService`, `CapFrameX.OSD.Integration`) for the target PID, for a shown
row and for `GetTelemetryValues`; the texts come from `UpscalingVersionText` (pure).

- **FSR** is a property of the context a game dispatches, not of its library: the
  `amd_fidelityfx_upscaler_dx12.dll` of S.T.A.L.K.E.R. 2 has file version 4.0.2 and creates an
  FSR 3.1.5 context on an RTX 5090 (2026-11-21), and a driver may put a newer provider behind an
  older library. The hook observes `ffxDispatch` and asks the library for the provider of that
  context (OSD repo CLAUDE.md, "FidelityFX provider versions"); `HookFidelityFxVersionProbe` reads
  the result from `Local\CfxOsdHookFidelityFxV1_<pid>` (136 bytes, a publication counter that is odd
  while written; the name is taken as printable ASCII only). A version counts while its last dispatch
  is at most 3 s old on the hook's clock (`HookStatusProbe.CurrentTickCount`, see "Tick counts since
  .NET 11" in `CLAUDE.md`). A library from before the provider query (`amd_fidelityfx_dx12.dll` 1.0.x) only names
  its default version, shown as "FSR 3.1.2 (DLL)": an override by the game or a provider of the
  driver is not visible there.
- **The DLSS and XeSS upscalers** are their library, so the version is the file version; the proof
  is the evaluation the game asks for with every frame. The hook observes the evaluation exports of
  `nvngx_dlss.dll` (Super Resolution and DLAA, "DLSS"), `nvngx_dlssd.dll` (Ray Reconstruction, which
  upscales in its place, "DLSS RR") and `libxess.dll` / `libxess_dx11.dll`, also of a DLSS library
  the NGX updater downloaded (OSD repo CLAUDE.md, "DLSS and XeSS upscaler use"), and publishes the
  time of the last evaluation with the file version of the library that ran it.
  `HookUpscalerUseProbe` reads `Local\CfxOsdHookUpscalerUseV1_<pid>` (72 bytes, same header and
  publication counter; both probes copy their block through `HookSideChannel`). Three components
  are shown, and a library without a version resource names nothing. NGX loads Ray Reconstruction
  beside Super Resolution, so only the evaluated one counts.
- **Which upscaler** (`UpscalingVersionText.Upscaler`): the one that ran last among those inside
  the 3 s window, so the text follows a switch in the game's settings. Upscalers whose last
  evaluations lie within 1 s of each other run at the same time, which only something that answers
  one upscaler's interface with another one produces; then a fixed order decides (DLSS RR, DLSS,
  XeSS, FSR), so the text does not alternate with every refresh.
- **Frame generation** needs the hook's telemetry to report the technique as on (`FgActivity` 2,
  heartbeat at most 3 s old). FSR then takes the version of its frame generation context from the
  same mapping. DLSS and XeSS are their library: `FrameGenerationRuntimeModuleVersions` finds
  `libxess_fg.dll` and `nvngx_dlssg.dll` among the target's modules (`HookModuleScanner`) and reads
  the file version, three components. NGX loads a downloaded or overridden DLSS-G as `<id>.bin`
  from `…\NVIDIA\NGX\models\dlssg…`, so that path counts too, and either one must carry
  "NVIDIA DLSS-G" in its file description: a replacement that maps DLSS-G onto another technique
  has the name but not the version. XeSS-FG may run in the Intel driver instead: the SDK asks the
  driver's `igxess_fg.dll` (in the driver store) whether it runs the context and then hands every
  call to it, and that copy stays loaded; when the SDK keeps the context, it unloads the driver's
  copy in the same millisecond (OSD repo CLAUDE.md, "XeSS-FG in the driver's runtime"). So a loaded
  `igxess_fg.dll` names the version, before every library of the game whatever their versions:
  driver 32.0.101.9175 runs the 1.3.1.78 SDK's context with its 1.3.3.93 (Dying Light: The Beast,
  CapFrameX.Test's `cfx_d3d12`, 2026-11-22), so the entry reads "XeSS 1.3.3", not "XeSS 1.3.1" as
  before; 32.0.101.8724 leaves the context to the SDK. The file descriptions are the same, so only
  the module name tells them apart, and the log line `Frame generation runtimes of pid …` names the
  module of each version. The scan runs in the background, only while that technique is on, again
  after 2 s while its library is missing and after 30 s otherwise; the caller gets the last finished
  scan.
- **The frame generation factor** is measured, because nothing says it for every technique: the
  NVIDIA app overrides the factor a game asks for, a dynamic factor changes by itself, and
  PresentMon names generated frames only where the runtime or the driver reports them. Its
  `FrameType` reads "Intel XeSS-FG" for XeSS-FG on any card, "AMD AFMF" for AFMF and, on a Radeon,
  "AMD FSR-FG" for FSR frame generation: 2602 of the 5203 frames of The Last Caretaker with FSR 4
  on an RX 9070 XT (2026-12-12). CX-PresentMon builds before named those frames "AMD FSR FG" or
  "Unknown" (Mafia: The Old Country and Resident Evil Requiem on 2026-10-31), which
  `PresentMonProcessList.IsGeneratedFrame` still counts as generated. DLSS frame generation and,
  on a GeForce, FSR frame generation stay `Application`: all 2.9 million frames of the 130 capture
  files of the RTX 5090 PC (2026-11-21). The hook counts the frames that reach the display (native
  Presents) and the frames the game renders, and publishes both about four times per second
  (`Local\CfxOsdHookFrameCountsV1_<pid>`, 80 bytes, `HookFrameCountsProbe`; OSD repo CLAUDE.md,
  "Frame generation factor"). `FrameGenerationFactorTracker` (pure) divides the differences of two
  publications about 2 s apart (at least 900 ms; publications are kept 10 s for a slow refresh).
  A rendered frame is the game's own Present to the runtime's swapchain where the hook counts it,
  else the call the game makes once per frame for its frame generation: a Streamline frame token
  for DLSS, the prepare dispatch for FSR, the frame constants for XeSS. A counter only counts for
  a span it ran through: one that started or stopped inside covers a part of the span and would
  yield too high a factor (hooks that arm, a context that is destroyed). The measurement ends
  when the telemetry reports frame generation as off and starts over after it; fewer than 8
  rendered frames, no publication for 1.5 s (the game presents nothing) and a factor below 0.75 or
  above 8.5 name nothing. The telemetry may not know the state: it learns it from a control call,
  and a game that switched XeSS-FG on before the hook attached never made one again. The hook then
  recognizes XeSS-FG and FSR frame generation from the same counters within about two seconds and
  reports them like a control call would, so the technology, status and version entries follow
  (OSD repo CLAUDE.md, "Frame generation recognized from the frame counts"). Until it does, and
  with a hook that does not, the measurement itself has to show generated frames (at least 1.5),
  and only the game's Present to the runtime or the FSR and XeSS calls count rendered frames,
  never Streamline frame tokens: a game asks for those without any frame generation, and a
  loading screen presents without asking. `UpscalingVersionText.FrameGenerationFactor` shows a whole
  factor within 6 % ("2x"), "1x" while frame generation is on but generates nothing (a visible
  cursor in Control Resonant), and one decimal in between ("2.5x": a dynamic factor, the seconds
  after a switch). The value needs regular calls: the measurement spans them, so the first value
  comes with the third refresh.
- **Vulkan games** never get the hook (`DXGI injection … suppressed (recent Vulkan presents)`), so
  until 2026-12-12 all five entries were empty or "N/A" there, also with frame generation on (Doom:
  The Dark Ages on an RX 9070 XT). The Vulkan layer now hosts the same observers (OSD repo
  CLAUDE.md, "Frame generation telemetry in the Vulkan layer"): once it activated for the target
  PID it patches the same exports of the FidelityFX Vulkan libraries (`amd_fidelityfx_loader_vk.dll`,
  which Doom imports, `amd_fidelityfx_vk.dll`, `amd_fidelityfx_framegeneration_vk.dll`,
  `amd_fidelityfx_upscaler_vk.dll`), of `sl.interposer.dll` and the Vulkan evaluation exports of the
  DLSS and XeSS upscaler libraries (`NVSDK_NGX_VULKAN_EvaluateFeature`, `xessVKExecute`), and counts
  every `vkQueuePresentKHR` as a displayed frame: the presenter of a frame generation presents the
  generated frames through the same call. It publishes the hook's three blocks under names of its
  own (`Local\CfxOsdVkFrameCountsV1_<pid>`, `…VkFidelityFxV1…`, `…VkUpscalerUseV1…`; a process may
  hold the hook too, and each host counts for itself) and, having no status block, the state in
  `Local\CfxOsdVkFrameGenerationV1_<pid>` (`FrameGenerationStateProbe`, 48 bytes: the side channels'
  header, the GetTickCount64 of the publication as heartbeat, technology, activity, the armed
  providers, the revision). `FrameGenerationTelemetryReader` picks the telemetry of a process: the
  layer's while its state is at most 3 s old, else the hook's while its heartbeat is. The layer
  comes first because it only publishes in a game that presents through Vulkan, where it sees every
  displayed frame and the game's Vulkan libraries. `UpscalingTechnologyVersionService` reads the
  frame counts and versions of the host that reported the state (`ETelemetryHost`; the factor
  starts over when the host changes), `OverlayTelemetryService` the tile values of the technology
  and the status, and the layer's OSD substitutes those two in its classic rows as the hook's does.
  The layer must contain this change: games load the registered copies under
  `C:\Program Files\CapFrameX\vulkan` (and `vulkan\x86`), which have to be replaced and the game
  restarted; an older layer publishes none of the blocks and the entries stay "N/A". OsdDebug.json
  `"vkNoFgTelemetry"` (or `CFX_VK_NO_FG_TELEMETRY=1`) keeps the observers out of a game.
  PresentMon is not used: the Doom captures of the RX 9070 XT hold only `Application` frames, and
  nobody recorded whether frame generation was on.
- **Not covered:** FSR 1, 2 and 3.0 linked into the game, DirectSR, the DLSS
  preset, driver-side frame generation (AFMF, Smooth Motion: nothing is presented in the game's
  process) and the factor of Streamline 1.x titles on the generic route (no frame tokens). A hook
  from before this change has none of the three mappings, so the prebuilt hooks must contain them.

No game ran with it yet. Checked on the RTX 5090 of the development PC (2026-11-21): a probe ran DLSS
Super Resolution (2.2.10 to 310.9.16), Ray Reconstruction and XeSS 2.0.2 through their SDKs with the
hook's unit armed; each was seen with the right version, and a library that was loaded but not
evaluated was not. The real frame generation of CapFrameX.Test counted 241, 360 and 480 displayed
frames per 120 rendered ones for DLSS 2x, 3x and 4x, 207 per 103 for FSR and 186 per 93 for XeSS,
and on the generic route, read from another process as CapFrameX reads it, 240 per 60 in every
second for DLSS 4x.
**DLSS frame generation must not be hooked at its own library**: with `nvngx_dlssg.dll` patched every
evaluation failed (OSD repo CLAUDE.md, "Never patch `nvngx_dlssg.dll`"), which is why its version
still comes from the module scan. The PC has no Radeon: whether a context behind the driver's FSR 4
upgrade reports 4.x is unverified.

The Vulkan path was first checked without a game (2026-12-12, RX 9070 XT): the built layers (x64 and
x86) in the Vulkan test host, which loads a stand-in FidelityFX library while it presents and
prepares one frame per three presents: the layer armed its hooks at the load, reported FSR frame
generation as on, counted 3.00 displayed frames per prepared one and named the provider of the
dispatched context, and the host exited cleanly (OSD CTest `vulkan_frame_generation_telemetry`).
The hooks arm with MinHook on the three FidelityFX libraries of Doom: The Dark Ages, calls through
the armed exports reach them, and they list FSR 3.1.6 for the upscaler and the frame generation
(file versions 4.1.2 and 4.0.2).
CapFrameX.Test's `tools\verify-osd-vulkan-frame-generation.ps1` runs the whole chain with the classes
of this repository: its Vulkan application calls stand-ins for FidelityFX, Streamline and the DLSS
and XeSS upscalers the way a game does, the staged layer observes them, and a harness that
references `CapFrameX.OSD.Integration` (`InternalsVisibleTo` `CapFrameX.VulkanFrameGenerationHarness`)
reads `FrameGenerationTelemetryReader` and `UpscalingTechnologyVersionService` every half second, as
the overlay refresh does. 21 cases per architecture passed on x64 and x86 (2026-12-13): FSR at 2x,
3x and 4x, recognized from the frame counters after a switch the layer could not see, a library
that loads late, one that is loaded and never called, the game switching on and off, DLSS through
Streamline, every upscaler, and the kill switch.

One game ran with it: Doom: The Dark Ages on the RX 9070 XT (2026-12-13, the installed layers
replaced with the build of OSD `c22c900`). `cfx_vklayer.log` of the run: the layer activated for
the game and logged `frame generation telemetry armed (vulkan layer)` 0.2 s later, with its hooks
on Streamline, FidelityFX and XeSS, whose libraries the game loads on a Radeon too. When the game
switched FSR frame generation on, `FSR-FG control ON accepted` followed, and the dispatched
contexts named provider 4.1.2 for the upscaler and 4.0.2 for the frame generation: the file
versions of the two libraries, not the 3.1.6 both list, which the entries had been expected to
read. The layer followed three more switches (off and on within 30 ms, off and on across a new
swapchain, off), every Vulkan verdict of CapFrameX was `Success`, and the maintainer saw the
frame generation recognized in the overlay. The run ended after seven minutes when the PC went
down hard (Kernel-Power 41 without a bugcheck code, no dump): every log stops mid-stream, the
game presented 180 frames per second up to the last line, and nothing in the logs names a cause,
so the layer is neither implicated nor cleared and the run has to be repeated. The maintainer
tested the layer's telemetry again before the 1.9.3 release and reported no errors (2026-12-15; the
runs are not recorded here). Unverified: the
factor in a game, that is whether every present of a frame generation passes the layer (the
stand-in application presents every frame itself, from one thread; in Doom the layer saw 120 to
136 presents per second with the frame generation on, and the rendered frames are in no log); a
real DLSS frame generation in a Vulkan game (a GeForce was not at hand) and its version; the
Vulkan evaluation exports of the real DLSS and XeSS libraries under an evaluation (the Direct3D
exports of the same libraries tolerate the patch, and the XeSS hooks armed in Doom, where FSR
upscaled); PresentMon's `FrameType` in a Vulkan game.

Tests: `HookFidelityFxVersionProbeTest`, `HookUpscalerUseProbeTest`,
`HookFrameCountsProbeTest`, `FrameGenerationFactorTrackerTest`, `UpscalingVersionTextTest`,
`FrameGenerationRuntimeModulesTest`, `UpscalingVersionEntryTest`, `FrameGenerationTelemetryTest`,
`UpscalingTechnologyVersionServiceTest`; native: `fidelityfx_provider_version`,
`upscaler_runtime_use`, `frame_generation_counts`, `frame_generation_telemetry`,
`vulkan_frame_generation_telemetry` (vk_layer); CapFrameX.Test:
`verify-osd-vulkan-frame-generation.ps1`.
