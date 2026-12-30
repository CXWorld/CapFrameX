# Bundled PresentMon

CapFrameX bundles its own build of the x64 console executable, `CX-PresentMon-2.6.3-x64.exe`:
Intel's PresentMon `main` of December 4, 2026 (commit `9f01bdf5`, version 2.6.1) plus the
animation error fix of part 7 with the time bound of part 9, the PC latency changes of
part 10, the frame order of part 11, and the diagnostic log of part 1. Intel's `main` contains the fixes of parts 1 to 5
and 8 (without that log) and Intel's own changes since v2.6.0 (parts 6 and 9).
`CaptureServiceConfiguration.PresentMonAppName` names the file, and CapFrameX shows the
version taken from that name.

- Source: branch `cfx/bugfixes` of [CXPresentMon](https://github.com/DevTechProfile/CXPresentMon),
  revision `7dcd3990`.
  `--help` prints "PresentMon 2.6.3 (CapFrameX build, based on Intel
  PresentMon main 2026-12-04, includes 2.6.1)".
- SHA-256: `890de22eeb77e1adbbde5bfbf4f1e9cd997b5f6b4f91181d1322b409e2d55578` (build of
  December 29, 2026, signed; unsigned it was `73b25921…`).
- With PC latency tracking enabled, CapFrameX requests `--write_frame_warp`.
  `MsPCLatency` combines the mean of the last ten distinct PCL input samples
  with the current frame's simulation-to-display time. The appended
  `PCLFrameWarpDetected` is 1 for observed warp markers, 0 for a matched
  frame without warp markers and NA for an unmatched frame. Missing markers
  cannot establish whether the game setting was disabled.
- It replaces `CX-PresentMon-2.6.2-x64.exe` of December 25, 2026, revision `656796bd`, SHA-256
  `49f468113c5f23da62cba79a7d9dff37e93702287e0389723641e51b43100a12` (signed; unsigned it was
  `640a295e…`).
- That build replaced `CX-PresentMon-2.6.1-x64.exe` of December 21, 2026, SHA-256
  `77eff1b081df8b6452cf6f34075157c12e7b4feba73b6ace66a87c5554ca860d` (unsigned, based on `a23fce56`
  with the SMA10 and Frame Warp changes).
- The build before that was revision `02c46e05`, SHA-256 `bd067335bec8457f65d9ccdef89b57979b5fd2154524d57c9be29ffca2082acc` (build of
  December 7, 2026, signed on December 12; unsigned it was `090d7461…`).
- The December 7 build replaced the build of November 14, 2026 (SHA-256 `8b3de613…`, signed), which had part 7
  without the time bound. It was documented as revision `4300683b` of `cfx/main`, a commit
  that is no longer on GitHub: `cfx/main` was rebuilt on December 1, then merged into
  `cfx/bugfixes` and deleted.
- The build of November 14 replaced the build bundled with CapFrameX 1.9.2 (SHA-256
  `e00e22fc3c27…`). That build was documented as revision `a57a4a5f` of `cfx/bugfixes` plus
  part 5, but its output matches
  Intel's `main` of early November except where part 4 applies, and it had the `--help` text
  and diagnostic log of `cfx/bugfixes`: it was built from `cfx/bugfixes` merged with Intel's
  `main`. With Intel's change of part 6 it wrote no animation error at all when PC latency
  tracking was on and the game used frame generation that PresentMon does not type (part 7).
- The builds of December 7, 25 and 29 were signed by "Open Source Developer Mark Daniel Fangmeyer"
  (Certum, RFC 3161 timestamp). The
  unsigned build of October 31 (SHA-256 `ce7da452…`) was quarantined by Microsoft Defender as
  `Trojan:Win32/Bearfoos.B!ml`, a machine-learning detection; the signed builds were not.
- Upstream asset it replaces: [PresentMon-2.6.0-x64.exe](https://github.com/GameTechDev/PresentMon/releases/download/v2.6.0/PresentMon-2.6.0-x64.exe),
  SHA-256 `b2a706bc6ad475749e3b7e3409263aa1e6906d45bdcf993f6dbc0f660188f1af`.
- License: [MIT](license.txt), copied from the release's source tree.

## Changes, part 1 (test build cfx.1)

The CSV output is the same as upstream 2.6.0. The build fixes internal tracking that
grew without bound during long sessions. A user reported PresentMon reaching about
260 MB and a full CPU core while playing Bodycam on a Radeon RX 9060 XT, also with PC
latency tracking off.

The cause is the app timing data behind `--track_app_timing`, which CapFrameX always
passes. Bodycam sends about 250 Intel-PresentMon app timing events per second but
never `AppPresentStart`. Upstream 2.6.0 matches app timing entries to presents by
their present start time, so these entries are never assigned, and neither pruning
rule removes them before the process exits. Because every present scans the whole
map, CPU time per present grows along with memory until the event thread saturates
a core. Reported upstream as
[GameTechDev/PresentMon#695](https://github.com/GameTechDev/PresentMon/issues/695).

- App timing and PC latency entries of any process are now dropped once their newest
  timestamp is more than four deferral periods (8 s) old (`IsStaleAppTimingData`).
  This is the fix for the report above.
- GPU work tracking (HAGS hardware queues): packets were only removed on a matching
  `QueuePacket_Stop`, so missed matches would grow the queue for the whole session
  and every unmatched completion would scan it. Queues are now limited to 1024
  packets per node, completions are matched anywhere in the queue, and `HwQueue_Stop`
  releases destroyed queues, so their work no longer counts as running. This is
  hardening only; it never triggered on the reporting system.
- Presents waiting for DWM are no longer queued twice.
- Swap chains are pruned relative to the newest present of a batch, and process
  start/stop events no longer stall behind a reused process id.
- Optional diagnostic log: set the environment variable `PRESENTMON_DIAG_LOG` to `1`
  (writes `%TEMP%\PresentMonDiag_<pid>.log`) or to a file path. Off by default. Builds from
  `cfx/bugfixes` have it, including the build of December 7 (part 9); the build of
  November 14 (part 6) does not.

## Changes, part 2 (test build cfx.2)

Build cfx.2 added one fix to cfx.1. A frame-generation runtime that types its frames
through the PresentMon provider (XeSS-FG) marks every present as waiting for a frame
id, and only the runtime's next typed present releases it. When the runtime stops
typing frames (XeSS-FG switched off or replaced by FSR frame generation), the last
typed present stays deferred and holds back the output of every process until the
completed-present ring overflows. In AC Shadows with CapFrameX's ring of 4096 that
took about 60 s, during which CapFrameX received no frames, and the overflow dropped
103 presents. The stale-deferral check now also clears this wait, so the stall ends
after the 2 s deferral limit. Upstream 2.6.0 has the same gap.

## Changes, part 3 (frame generation display times)

The version stays 2.6.1. Two changes, both found with an ETL of Mafia: The Old Country
with FSR frame generation on a Radeon RX 9070 XT:

- Display times: about 30% of the frames had `MsUntilDisplayed` and
  `MsBetweenDisplayChange` set to NA, almost all of them generated frames, and the
  following Application frame got about 16 ms instead of 8 ms. The kernel events show
  that every flip was displayed. The driver uses the hardware flip queue, and frame
  generation presents the generated and the application frame about 0.1 ms apart, so
  the next present reaches the Win32k `InFrame` state before the previous one is
  scanned out. PresentMon then marked the previous present as discarded and stopped
  tracking its submit sequence, so its VSyncDPC no longer found it. A flip that
  `MMIOFlipMultiPlaneOverlay_Info` reports as waiting for VSync or HSync is now kept
  until its VSyncDPC arrives; if it is superseded after all, the next displayed present
  on the swap chain completes it as not displayed, as before. Upstream 2.6.0 has the
  same problem.
- Frame type 101 (AMD FSR frame generation) from upstream pull request
  [GameTechDev/PresentMon#680](https://github.com/GameTechDev/PresentMon/pull/680): the
  `FrameType` column now reads `AMD FSR FG` instead of `Unknown`. CapFrameX counts both
  as generated frames (`PresentMonProcessList.IsGeneratedFrame`).

## Changes, part 4 (animation error with PC latency and frame generation)

In CapFrameX captures of Mafia: The Old Country with FSR frame generation, the animation
error was missing for 0 to 100% of the application frames, varying between captures and
already with the earlier builds. The game sends PC latency markers. PresentMon matched
their timing data to every completing present and marked the entry as used. The FSR FG
frame is presented and completed before the application frame, and both follow the
application frame's PresentStart marker, so the generated frame took the entry and the
application frame got none. Live, ETW events are not delivered in timestamp order, so an
application frame occasionally got its data. The animation error source then switched to
PC latency for the swap chain, and from then on most application frames had no
simulation start and no animation error. Replaying an ETL never showed this, because
there the source stays with the CPU start. Upstream 2.6.0 has the same matching.

Generated frames of runtime frame generation (XeSS-FG, AFMF and FSR FG frame types from
the PresentMon provider) now read PC latency data without taking it, and only data newer
than any data an application frame already took. With XeSS-FG the application frame is
presented first, so older data is stale. Driver frame generation reported through
`FlipFrameType` events is not affected. A generated frame that is discarded loses its display
list, which held its frame type, so it counted as an application frame and could still take
the data; its frame type from the PresentFrameType event is now kept for this check. Both
changes are upstream pull request
[GameTechDev/PresentMon#725](https://github.com/GameTechDev/PresentMon/pull/725).

## Changes, part 5 (flip delay on NVIDIA)

NVIDIA `FlipRequest` events were stored per thread and an existing entry was kept. A flip that
waits for VSync, such as DWM's, never has its delay applied, so its entry stayed and the request
of the application's next flip on that thread was dropped. That flip then took DWM's delay,
which moved its screen time. The newest request now replaces the entry.

## Changes, part 6 (Intel's main)

The build of November 14, 2026 is based on Intel's `main` instead of the v2.6.0 release with
the fixes of `cfx/bugfixes`. Intel merged parts 1 to 3 in their final form (upstream pull
requests #702, #703, #706, #724 and #680) and added, among others:

- Animation error and animation time for generated frames (#669). The simulation interval
  between two application frames is spread over every frame displayed in between, so FSR FG,
  XeSS-FG and AFMF frames get an animation error, and the values of application frames
  change accordingly.
- A process stop from the end-of-trace rundown no longer counts as the process exiting
  (#729), so presents logged after the kernel session stopped keep their process.
- The `FrameType` of FSR frame generation reads `AMD FSR-FG`, Intel's spelling, instead of
  `AMD FSR FG`. CapFrameX counts both as generated frames.

The diagnostic log of part 1 is not part of this build. Parts 4 and 5 are added on top, as
their pull requests (#725, #730) are still open.

## Changes, part 7 (animation error with untyped frame generation)

Frame generation that does not type its frames, such as DLSS-G through Streamline or a
replacement behind the DLSS-G interface, presents its generated frames as application frames.
With PC latency tracking, which CapFrameX enables by default, only the real frames carry a PC
latency simulation start. Intel's change of part 6 resolves the simulation start per frame,
so the generated frames fell back to the CPU start, every frame switched the source, and
every switch started a new animation timeline without a value: `MsAnimationError` was NA and
`AnimationTime` 0 for every frame. CapFrameX 1.9.2 shipped this.

A frame whose simulation start comes from a lower source than the current timeline's (CPU
start below PC latency below the app provider) now waits like a generated frame until the
next frame of the timeline's source, which resolves both. More than eight such frames in a
row are a real change of source and start a new timeline, as before. Such a frame is
therefore written up to one real frame later; its values do not change. Part 9 limits the
wait to 250 ms.

## Changes, part 8 (time column with `--qpc_time_ms`)

With `--qpc_time_ms`, which CapFrameX passes, PresentMon named the time column
`TimeInSeconds` although its values are milliseconds since the recording began. It is now
`TimeInMs`, as without that argument. CapFrameX takes the time from `CPUStartQPCTimeInMs`
and reads either name, so captures do not change. Upstream pull request #737.

## Changes, part 9 (Intel's main of December 4, time bound for part 7)

The build of December 7, 2026 is based on Intel's `main` of December 4 (commit `9f01bdf5`).
Intel merged parts 4, 5 and 8 (#725, #730, #737), so apart from the diagnostic log of part 1
the build adds only part 7 and its time bound. Intel's other changes since November 13 that
reach the console:

- The real-time ETW session starts with 32 instead of 256 buffers of 64 KB (#746), 2 MB
  instead of 16 MB. It still grows to up to 1,024 buffers under load.
- Simulation FPS and simulation frame time (#741) are metrics of Intel's service and API; the
  console CSV does not change.

Part 7 held a frame of a lower source no matter how long ago the timeline's last frame of its
own source was displayed. A process that presents only now and then, such as Windows Terminal
in two of Intel's test traces, can show a frame without app provider or PC latency data after
seconds of idle. That frame was held, and the next frame of the timeline's source spread the
whole pause over both simulation steps: `MsAnimationError` of -6,026 and +6,115 ms in one
trace, -34,310 and +34,325 ms in the other, and every later `AnimationTime` of the swap chain
shifted. Such a frame is now held only if it is displayed within 250 ms of the timeline's last
frame; frame generation never spans more. Otherwise it starts a new timeline, as before part 7.
Frames held before a longer pause are written without animation error, and the timeline
restarts at the frame after the pause.

## Changes, part 10 (PC latency after DLSS frame generation is turned off)

With DLSS frame generation on, `MsPCLatency` was right. When it was turned off in the game, the
value counted up in real time until frame generation was turned on again or PresentMon was
restarted. Reported for Monster Hunter Wilds as
[CapFrameX#528](https://github.com/CXWorld/CapFrameX/issues/528).

DLSS frame generation marks its presents with `OutOfBandPresentStart`. The first of these markers
made PresentMon match the presents of the process only by them, for as long as the game ran.
Without frame generation the game no longer sends them, so no present found its PC latency data,
and `MsPCLatency` was calculated from the last known simulation start.

- An out-of-band marker now counts only for presents that start within 500 ms after one. Later
  presents are matched by the ordinary `PresentStart` again.
- A displayed frame without its own simulation start, such as a generated frame, uses the previous
  one only up to 250 ms before its display. After that `MsPCLatency` is NA.

For about half a second after the change `MsPCLatency` can still rise to about 250 ms plus the
input part, or be NA.

## Changes, part 11 (frame order when the display leaves composition)

When a program changed from `Composed: Flip` to `Independent Flip`, PresentMon wrote two of its
frames in the wrong order: the later one with the time of both (33.4 ms at 60 FPS), then the earlier
one with 0 ms. A capture keeps both rows, as a stutter that did not happen and a frame of 0 ms.
Found on December 29, 2026 with `FrameDataStream_EmitsRealFrameData`.

A present of the Windows compositor (DWM) carries the frames of the programs it shows, and
PresentMon completes them with it, from the newest to the oldest. A displayed frame completes the
earlier ones of its swap chain first, so the order was right. When the DWM present is never
displayed, as the last ones before the change, nothing did that. Now the displayed frames are
completed first as before, and the others in the order they were presented. The code is Intel's; its
[issue 627](https://github.com/GameTechDev/PresentMon/issues/627) reports frames out of order too,
whether for this reason was not checked.

## Capture compatibility

`PresentMonServiceConfiguration` starts PresentMon with frame-type tracking, app
timing, QPC timestamps in milliseconds, a configurable circular buffer and the
`--write_display_metadata` argument added in 2.6.0. The CSV has 32 columns with PC
latency tracking, or 31 without it: `VidPnSourceId` and `LayerIndex` follow
`PresentFlags`, `PresentId` is the last column. Since part 8 the twelfth column is named
`TimeInMs`; `COLUMN_HEADER_WITH_PC_LATENCY` and `COLUMN_HEADER_WITHOUT_PC_LATENCY` still call it
`TimeInSeconds`, which CapFrameX never looks up, so the column positions are what matters.

CapFrameX stores `LayerIndex` per frame and summarizes it as "Display Layer" in the
record details. PresentMon only fills the three columns for presents it sees in a
`MMIOFlipMultiPlaneOverlay3_Info` event (version 8 or later, requires
`--track_frame_type`) and writes 0 otherwise, so rows with `PresentId` 0 count as
frames without layer data. Windows builds without that event version report none,
and neither do the upstream `Tests/Gold` traces.

## Changes from 2.5.1

The upstream release adds tracking of newer OS DDI flip events, display metadata,
and D3D12 pipeline-state compilation metrics. ETL playback no longer prunes old
swap-chain data between batches, making replay more deterministic. The present
overflow counter is now atomic. The new PSO metrics are not exposed by CapFrameX's
current CSV configuration.

The release's telemetry-provider, Intel overlay UI, and Windows service changes
apply to the separate Intel PresentMon components; CapFrameX bundles only the
console executable. See the release notes linked above for the full change list.

## Update verification

- Intel Authenticode signature and GitHub release SHA-256 verified.
- Release x64 application, test project, and WiX 3.14.1 installer built
  successfully, including MSI validation.
- 72 existing capture-configuration, capture-manager, frame-filter, feed-diagnostic,
  and record-manager tests passed on .NET 10.
- All six upstream `Tests/Gold` ETL fixtures replayed with both 2.5.1 and 2.6.0,
  with PC latency enabled and disabled: 24 successful runs, identical CSV output
  for every old/new pair, and every row matched CapFrameX's expected column count.
- Circular buffer sizes 2048, 4096, and 8192 accepted by the new executable.

These checks cover recorded traces and application tests, not a live game session.

## Build cfx.1 verification

- All six upstream `Tests/Gold` ETL fixtures, with PC latency enabled and disabled:
  CSV output byte-identical to the Intel 2.6.0 executable.
- Live side-by-side runs against the Intel 2.6.0 executable (separate ETW sessions,
  CapFrameX arguments): Radeon RX 6800 XT without HAGS, and Arc B580 with HAGS in a
  D3D12 game with XeSS frame generation. Frame types matched on all 106,423 compared
  rows, and metric differences stayed within the timestamp jitter between sessions
  (99.9% below 0.04 ms).
- Synthetic GpuTrace tests: with completions that never match, the Intel 2.6.0 code
  grows by 16 bytes per packet and slows down with every completion. The fixed code
  stays at 1024 queued packets and processes 2 million packets in 2.3 s.
- The reporting user ran the test build with its diagnostic log for 86 minutes
  (RX 9060 XT with HAGS, Bodycam, six captures of up to 10 minutes, PC latency on).
  The app timing map held 650 to 1,160 entries from the game, none of them ever
  matched to a present. PresentMon stayed at 7.7 to 7.9 MB and 0.1% CPU after 40 and
  60 minutes, and the frame time spikes from the report were gone. The HAGS queues
  held at most 68 packets, so the 1024 limit never applied.
- Intel 2.6.0 from the GitHub release on a Radeon RX 9070 XT with HAGS, Stalker 2
  plus an OBS recording with the AMD hardware encoder: no growth, since that game
  sends no such app timing events.

## Build cfx.2 verification

- The stall was reproduced with cfx.1 and its diagnostic log in AC Shadows on a
  Radeon RX 9070 XT: switching XeSS-FG off left `completedWaitingFrameId=1` and
  `ready=0` while `completed` grew to the ring size, then `overflowed=103`.
- Build cfx.2, same game and system, XeSS-FG switched off (the game recreated its
  swap chain): the waiting present was released, `completed` stayed at 1 or 2,
  nothing overflowed and frames kept being dequeued. The in-game overlay's
  PresentMon chart never stood still: deliveries kept arriving at the usual ~1 s ETW
  cadence and the replay ran at 1.000x.

## Build 2.6.1 verification

The 2.6.1 source equals cfx.2 except for the version number and the `--help` text.

- PresentMonTests: all 25 tests passed, including the 18 `Tests/Gold` ETL comparisons
  (six cases, each with the default, v1 and v2 metrics).
- Run with CapFrameX's arguments, including PC latency, on a gold ETL: the CSV header
  matches `COLUMN_HEADER_WITH_PC_LATENCY` exactly.
- `signtool verify /pa` succeeded on the signed executable.

## Part 3 verification

- Mafia: The Old Country ETL (RX 9070 XT, FSR frame generation, hardware flip queue,
  no lost events), CapFrameX arguments: NA display times went from 987 of 3,295 frames
  to 0. Displayed FPS changed from 78.7 to 112.2 (1% low from 48.9 to 90.3, frame time
  standard deviation from 4.70 to 1.11 ms), which matches the VSyncDPC times of all
  flips in the trace. Header and column count match `COLUMN_HEADER_WITH_PC_LATENCY` and
  `COLUMN_HEADER_WITHOUT_PC_LATENCY`.
- AC Shadows ETL (XeSS-FG): CSV byte-identical to the previous 2.6.1 build.
- `Tests/Gold`: all 18 comparisons (six cases, default, v1 and v2 metrics) match, apart
  from floating-point rounding in the last digit.
- PresentMonUnitTests: all 299 tests passed, including a new AMD FSR FG metrics test.

These checks cover recorded traces and unit tests, not a live game session.

## Part 4 verification

- Live, Mafia: The Old Country running with FSR frame generation, two 10 s captures with
  CapFrameX's arguments in a separate ETW session: application frames now carry their own
  PC latency simulation start (the animation time restarts at 0 when the source switches
  to PC latency), and 99.5% of them have an animation error. With the previous build the
  application frames never got that data in fresh sessions.
- Mafia ETL, CapFrameX arguments: animation error for 1,646 of 1,649 application frames,
  PC latency 62.7 ms for application and 53.8 ms for FSR FG frames (previously 62.5 and
  53.7 ms). Header and column count match both column layouts.
- AC Shadows ETL (XeSS-FG): identical except 2 of 1,034 XeSS-FG PC latency values, the
  rows in which the previous build used stale timing data.
- `Tests/Gold`: CSV output identical to the part 3 build in all 18 comparisons.
- PresentMonUnitTests: all 302 tests passed, including three new PC latency frame
  generation tests; the first of them fails with the previous matching.

The live captures were short, fresh sessions; a long CapFrameX session, where the
problem appeared, was not part of these checks.

## Build of November 2, 2026

Adds the check for discarded generated frames (part 4) and the signature.

- PresentMonUnitTests: all 303 tests passed, including the new test for a discarded
  generated frame.
- PresentMonTests: all 25 tests passed, including the 18 `Tests/Gold` ETL comparisons.
- Replays of two Mafia: The Old Country ETLs (FSR FG) and the AC Shadows ETL (XeSS-FG) with
  CapFrameX's arguments: CSV byte-identical to the build of October 31. The traces contain no
  discarded generated frame.
- `signtool verify /pa` succeeded on the signed executable.

## Build of November 14, 2026

Intel's `main` of November 13 plus parts 4, 5, 7 and 8 (part 6). Release x64, MSVC 14.44.

- PresentMonUnitTests: all 314 tests passed, including two new tests for part 7. One existing
  PC latency test now closes the animation interval before it checks the waiting frame; its
  expected PC latency is unchanged. The test projects were built with the v145 toolset,
  because the vcpkg libraries on the build machine need it.
- PresentMonTests: the 18 `Tests/Gold` ETL comparisons and the new test for part 8 passed.
- Replays with CapFrameX's arguments, compared with the build of CapFrameX 1.9.2:
  - CONTROL Resonant (Radeon RX 9070 XT, frame generation through the DLSS-G interface, PC
    latency): animation error for 3,572 of 3,575 frames, the 1.9.2 build had none. All other
    columns are identical.
  - Mafia: The Old Country (FSR FG): identical except the frame type label of part 6.
  - AC Shadows (XeSS-FG): identical.
  - The time column has the same values in all three; only its name changed (part 8).
- `signtool verify /pa` succeeded on the signed executable (Certum timestamp).

These checks cover recorded traces and tests, not a live game session, and no trace from an
NVIDIA GPU with DLSS frame generation.

## Build of December 7, 2026

`cfx/bugfixes` at `02c46e05`: Intel's `main` of December 4 plus parts 7 and 9 and the
diagnostic log of part 1. Release x64, MSVC 14.44, CMake console build
(`PMON_BUILD_SCOPE=CONSOLE`).

- Unit tests of metrics, swap chains, frame type deferral and PC latency: all 223 passed,
  including two new tests for part 9 that fail without the time bound.
- PresentMonTests: all 46 `console.gold` tests passed.
- Replays of all twelve ETLs of Intel's test data with CapFrameX's arguments, with and
  without PC latency, compared with the build of November 14: 20 of 24 CSVs identical. The
  other four (two traces, each with and without PC latency) differ only in
  `MsAnimationError` and `AnimationTime` of Windows Terminal, 10 and 20 rows (part 9). Header
  and column count match both column layouts.
- Live, both builds side by side for 6 s in separate ETW sessions with CapFrameX's arguments
  and PC latency: 32 columns, the same animation error per process.
- The game ETLs of earlier checks (Mafia: The Old Country, AC Shadows, CONTROL Resonant) were
  not available for this build.

These checks cover recorded traces, tests and a short live run on the desktop, not a game
session.

## Build of December 25, 2026

Version 2.6.2: `cfx/bugfixes` at `656796bd`, which is `1b007cec` plus part 10. Release x64,
MSVC 14.44, CMake console build (`PMON_BUILD_SCOPE=CONSOLE`).

- Unit tests of metrics, swap chains, frame type deferral and PC latency: all 223 passed,
  including four new tests for part 10. Three of them fail without the fix, the fourth checks the
  matching while frame generation is on.
- PresentMonTests: 45 of 46 `console.gold` tests passed. `test_case_14` differs only in
  `MsPCLatency`, and it does so without part 10 as well: its reference dates from before the
  mean of the last ten input samples (`1b007cec`).
- Replays of 18 ETLs with CapFrameX's arguments and PC latency, compared with the 2.6.1 build it
  replaces: all CSVs identical. Only one of the traces has PC latency data, with XeSS-FG.
- Simulated markers, frame generation on and then off for 6 s: 25 ms at the end, 5,961 ms without
  the fix.
- `signtool verify /pa` succeeded on the signed executable (Certum timestamp).

Not checked: a game session, and a trace of a game with DLSS frame generation.

## Build of December 29, 2026

Version 2.6.3: `cfx/bugfixes` at `7dcd3990`, which is `656796bd` plus part 11. Release x64,
MSVC 14.44, CMake console build (`PMON_BUILD_SCOPE=CONSOLE`).

- Live, 26 starts of vkcube watched by the old and the new build at the same time: 25 of them had a
  misordered pair with 2.6.2, none with 2.6.3, with the same number of rows.
- Replays of 18 ETLs with CapFrameX's arguments and PC latency, compared with a build of `656796bd`:
  17 CSVs identical. `P02NomadDemoFS750` has the same frames, one of them in another place: it was
  the only misordered one.
- PresentMonTests: 45 of 46 `console.gold` tests passed. `test_case_14` fails as in the build before.
- Unit tests of metrics, swap chains, frame type deferral, PC latency, activity between presents,
  fixed vectors and frame order: all 257 passed, including three new tests for part 11. One of them fails without
  the fix.
- `signtool verify /pa` succeeded on the signed executable (Certum timestamp).

Not checked: a live game session.
