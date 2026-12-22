---
paths:
  - "source/CapFrameX.ApiInterface/**"
  - "source/CapFrameX.Test/ApiInterface/**"
  - "source/**/*RemoteOverlayDemand*.cs"
  - "source/**/OverlayService.cs"
---

# Remote API and web server

## Remote API and the overlay hotkey

`/api/osd` and `/ws/osd` serve `IOverlayService.CurrentOverlayEntries`, and they keep working with
the overlay switched off (ALT+O). `IRemoteOverlayDemand` tracks the API clients: an HTTP read
holds a 30 s lease, a `/ws/osd` connection holds the demand until it disconnects. While it is
active, `OverlayService` runs the entry feed in `EntryFeedMode.RemoteOnly`: RTSS is released
and never fed, and the hook-free bridge and the hook metrics publisher ignore the updates. The
sensor poller treats it like an active overlay, so the hardware values in the API stay current.
The renderers follow `IsOverlayActive` alone. "Hide OSD on RTSS" (`HideOverlay`) is unrelated:
it keeps the overlay *on* and only suppresses the RTSS output.

## Embedded web server lifetime

`EmbeddedWebServerHost` (`CapFrameX.ApiInterface`) runs the server that `WebserverFactory` creates
from `App.OnStartup` to `ApplicationExit`: on the configured port, else on a free one
(`HttpListenerException`), and `Dispose` cancels its `RunAsync` before it disposes it. Its task never
faults. Before, `App` ran the server in a task nobody awaited, and disposing it while it waited for a
request ended that task with an `ObjectDisposedException` from `HttpListener.EndGetContext`; the
finalizer reported it minutes later through `TaskScheduler.UnobservedTaskException` as a fatal
"Unhandled exception" (crash reports of 1.7.1.6). Tests: `EmbeddedWebServerHostTest` (the
`HttpListenerMode.Microsoft` case is inconclusive unless http.sys lets the test listen on localhost).
