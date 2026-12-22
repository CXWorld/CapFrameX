---
paths:
  - "source/CapFrameX.RTSSInterface/**"
  - "source/CapFrameX.RTSSIntegration/**"
  - "source/**/RtssFrameTimesTest.cs"
  - "source/**/RtssSharedMemory*.cs"
  - "source/**/CaptureManager.cs"
---

# RTSS interface

## RTSS frame times in captures

`CaptureRTSSFrameTimes` (no UI, default off, set in `AppSettings.json`) makes `CaptureManager` read the
frames of the last second from RTSS once per second of a capture (`IRTSSService.GetFrameTimesInterval`)
into the session's `RTSSFrameTimes`. RTSS keeps 1024 frame times per application entry
(`dwStatFrameTimeBuf`, µs); `dwStatFrameTimeBufPos` is the slot it writes next. `RTSSFrameTimeRing::Collect`
walks back from the newest frame at most once around the ring and stops at a slot RTSS has not
written. Until 2026-11-18 the walk started at the oldest slot, took every frame twice above about
1024 FPS and never ended on a ring of zeros, and the wrapper threw `IndexOutOfRangeException` for a
process RTSS has no frames of (RTSS not running, the game not hooked). The heartbeat runs on the
thread pool, so every capture start ended the app (crash reports of 1.8.6.2, Quake Live). The wrapper
now returns an empty array, and the heartbeat logs a failed read once per capture and goes on. Tests:
`RtssFrameTimesTest` (the ring through `RTSSCSharpWrapper.CollectRingFrameTimes`, internal to
CapFrameX.Test), `CaptureManagerTest` (`CaptureWithRTSSFrameTimes_SurvivesAFailingRead`).

## RTSS shared memory bounds

`RTSSSharedMemoryV2` is a session-local name: while RTSS is not running, any process of the session
can create it. Every function in `RTSSCoreControl.cpp` that opens it reads the header only when the
committed view (`RTSSSharedMemoryView::Size`, `VirtualQuery`) holds the header fields up to `dwBusy`
(`RTSSHeaderSize`; not `sizeof(RTSS_SHARED_MEMORY)`, which includes this SDK's OSD and application arrays
and so the size of the whole section, which an RTSS built against another SDK need not match). Every
walk reads the array offset, count and entry size once (`RTSSSharedMemoryView::Array`) and uses an entry
only when its whole stride lies inside the view and holds the fields it reads; owner names are read
bounded, and every path unmaps the view and closes the handle. Until 2026-12-16 the walks trusted the
header and wrote the OSD text and the owner wherever it pointed, inside the elevated process. Tests:
`RtssSharedMemoryViewTest` (the bounds, through `RTSSCSharpWrapper.IsSharedMemoryEntryInView`) and
`RtssSharedMemoryTest`, which creates its own `RTSSSharedMemoryV2` (reserved only; committed with an OSD
slot inside the view; committed with offsets outside it) and is inconclusive while RTSS runs.

The hook's and the Vulkan layer's mappings have session-local names too (`Local\Cfx…_<pid>`), and a section
created with `SEC_RESERVE` maps without an error while a read of its pages faults. The probes that map them
through P/Invoke (`HookStatusProbe`, `VulkanActivityProbe`, `HookSideChannel`) read only after
`CommittedMemory.Holds` found the bytes they read committed; `MemoryMappedFile` commits a reserved view
itself. Test: `HookSharedMemoryBoundsTest`.
