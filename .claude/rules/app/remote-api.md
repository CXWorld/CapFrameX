---
paths:
  - "source/CapFrameX.ApiInterface/**"
  - "source/CapFrameX.Test/ApiInterface/**"
  - "source/**/*RemoteOverlayDemand*.cs"
  - "source/**/OverlayService.cs"
  - "source/**/McpRecordPath.cs"
  - "source/**/McpModule.cs"
  - "source/**/ConfigWriteTools.cs"
  - "source/**/TileProfileMcpEndpointTest.cs"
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

The host stops a timer of the library first (`SwanConsoleTimer`). Swan.Lite, below EmbedIO, starts it in the
static constructor of `Swan.Terminal` with the first logged message: every 15 ms it looks for console output,
which an app without a console never has. On the development PC (2026-12-27, no game) it cost about 1 % of a
CPU core: the idle app used 2.1 to 2.5 % of a core with it and 1.2 % without. Swan has no switch, so the
private field `DequeueOutputTimer` is read by reflection. After an update of EmbedIO, `SwanConsoleTimerTest`
says whether the field is still there. With a console the timer stays: only it empties Swan's output queue.

## Who may use the embedded web server

The server listens on `http://*` and every request passes `RemoteAccessGuardModule` first
(`RemoteAccessPolicy`, pure):

- **Caller:** a loopback address (also IPv4-mapped), unless "Allow access from the network"
  (`WebserviceAllowRemoteAccess`, default off) is on; then also private, link-local, ULA and
  100.64/10 (Tailscale) addresses, never a public one. The policy reads the setting at every request,
  so the switch needs no restart.
- **Host header:** an IP address, `localhost` or this machine's name (NetBIOS and DNS host name, also
  with `.local`, the domain or a trailing dot). This stops DNS rebinding.
- **Origin:** a page on this machine, with network access one at a private address, or `http://absolute`,
  the origin OBS gives a browser source's local file. A request without Origin that a browser marks
  `Sec-Fetch-Site: cross-site` (a website's image or script tag) counts only with a Referer of such a
  page: `<img src="http://localhost:1337/api/osd">` on a website would otherwise hold the remote overlay
  demand and switch RTSS off. Tools send neither header.

An allowed origin gets CORS headers naming it; there is no `WithCors()` any more. A refusal is logged as
`Web server: refused …` once per minute and key (`RefusalLog`), with the count held back meanwhile: an OBS
source retries its WebSocket every few seconds. Until 2026-12-16 the server answered any caller with CORS
`*`: a website could read the sensors and the overlay through the WebSockets and drive `/mcp`.

`/mcp` also needs `Authorization: Bearer <McpAccessToken>` (generated when MCP is switched on, shown
under the switch; README "MCP Server") and an `application/json` body of at most 32 MiB, which a browser
cannot send without a preflight. MCP record ids take paths on a drive only (`McpRecordPath`: `C:\…`;
`\??\UNC\host\share` passed `Path.IsPathFullyQualified` and Windows opened it over SMB), and
`POST /api/capture`'s `RecordDirectory` has to lie below the capture root
(`CaptureController.IsAllowedRecordDirectory`): a UNC path made the elevated app authenticate to that
host. `cfx_set_config` cannot change the settings that decide access, paths the app opens or writes, or
the autostart. It finds the settings of the interfaces `IAppConfiguration` inherits too, which reflection
on the interface alone leaves out. `ConfigLimits` refuses values the app cannot handle, for the settings
listed there. `scripts\Measure-CpuLoad.ps1` writes its own token into the sandbox and sends it. Tests:
`RemoteAccessTest`, `TileProfileMcpEndpointTest` (`RequestsWithoutTheTokenOrWithoutAJsonBodyAreRefused`).
