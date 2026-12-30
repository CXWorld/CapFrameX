---
paths:
  - "source/CapFrameX.Configuration/Etw*.cs"
  - "source/CapFrameX.Data/FrameDeliveryMonitor.cs"
  - "source/CapFrameX.Mcp/Tools/EtwStatusTools.cs"
  - "source/CapFrameX.Test/Data/FrameDeliveryMonitorTest.cs"
  - "source/CapFrameX.Test/Configuration/EtwServiceCheckerTest.cs"
  - "CapFrameX.Service.Windows/src/CapFrameX.Service.Windows.Capture/FrameSource/*TraceSession.cs"
---

# Frames blocked by an orphaned trace session

Intel's service `ESRV_SVC_QUEENCREEK` ("Energy Server Service queencreek", part of the Intel System Usage Report) reads
a real-time ETW session `DCA_PMON` with the providers PresentMon uses. On 2026-12-29 it crashed twice on the
development PC (event 7034) without a restart by Windows and left the session without a consumer. Seconds later its
buffers were full, and Windows dropped the events of every other session with these providers: PresentMon got no
frames, elevated or not, whatever its version, and the Capture page only said that the process list is empty. While the
service runs, the session is harmless.

`FrameDeliveryMonitor` finds this state, `CaptureViewModel` shows it with a button that ends the session
(`EtwServiceChecker.EndOrphanedIntelSession`; nothing is ended without the click), and a capture does not start
meanwhile. `cfx_get_etw_status` answers `stream-blocked`.

- **The sign is the count of lost events** of the session "PresentMon" (`EtwSession.GetLostEvents`), which stands at 0
  otherwise and grows by thousands per second, together with the service stopped and the session there. Missing frames
  are no sign: about ten every few seconds still get through, and on an idle desktop there are none anyway. The session
  alone is none either: it blocks nothing before its buffers are full. Two checks, 5 s apart, decide.
- **PresentMon needs no restart.** The frames come within a second after the end of the session, also to a PresentMon
  and of a game that started during the blockade.
- `EtwSession` calls `ControlTrace` instead of starting logman, since the check never stops. FrameViewService is still
  looked up with logman, once at the start: its session is known by a part of its name only.

In 2.0 `PresentMonFrameSource` makes the same check while PresentMon runs and is unavailable with the reason
(`IntelTraceSession.Reason`), which the Capture page shows; it has no button and names the command instead.

To try it without the Intel service, make an orphan with the settings of `DCA_PMON` and present something; it blocks
within 10 s. Members of Performance Log Users need no elevation. Keep the presenting window in front: a covered vkcube
hardly presents, which looks like a blockade.

```powershell
logman create trace CfxOrphan -p "{802EC45A-1E99-4B83-9920-87C98277BA9D}" 0x8000001 4 -rt -bs 64 -ets
logman update trace CfxOrphan -p "{9E9BBA3C-2E38-40CB-99F4-9E8281425164}" 0x81 5 -ets
logman update trace CfxOrphan -p "{8C9DD1AD-E6E5-4B07-B455-684A9D879900}" 0x0 5 -ets
logman stop CfxOrphan -ets
```
