---
paths:
  - "source/CapFrameX.Data/CaptureManager.cs"
  - "source/CapFrameX.Data/FrameRowArchive.cs"
  - "source/CapFrameX.Test/Data/CaptureManagerTest.cs"
---

# Start of a capture

Between captures `CaptureManager` keeps the last 500 PresentMon rows of all processes (`FrameRowArchive`).
They hold the frame before the start and the frames that arrive until the capture is subscribed. The first
row of the capture ends the archive on PresentMon's reader thread, where the archive has that row already
(it subscribed earlier): the target's archived rows before it and the rows from it on are every frame once
(`TakeArchivedRows`). Nothing on that thread may wait for the UI: `AddLogEntry` does.

Instances of the game and the dominant swap chain are counted from the start to the stop only. The archive may
hold rows of a former instance or of a swap chain the game has just given up, and the rows that arrive in the
2.5 s after the stop may be those of the next one. Counted too, a swap chain that came after the end won over
the one of a short capture: the file held only frames from after it, or was not written.

Until 2026-12-26 the archive ended once its newest row was newer than the first row of the capture, both from any
process, and the two were joined by a frame of the target in both. With another program presenting there
could be none, and no file was written, mostly without a line in the log file; the other program's rows can
also push all of the game's out of the archive. In the real app 9 of 27 captures were lost beside a program at
1000 FPS, and 8 of 27 when the game also paused for 1.5 s at a time; now none of 15 each.

A game may show no frame for seconds around the start, for example while it loads. A capture ended by hand ends
at the time of the stop, and a capture time counts from the first frame after the start. Until then a capture
ended by hand was measured from the frame before the start, so the pause was missing at its end, and a pause
longer than the capture left no file in either case. Rows still arrive after the end; without a frame of the
target before it no file is written. Tests: `CaptureManagerTest` (`Capture_*`).
