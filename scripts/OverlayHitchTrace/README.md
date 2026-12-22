# CapFrameX overlay hitch trace

Records what the threads of a game do and says what its single long frames waited for. Written for the
hitches of 4 to 6 ms in Overwatch (2026-12-21) that pull down the 0.2 % and 0.1 % low averages while the
in-game overlay is active: in the overlay's own capture trace neither the hook nor its producer thread
runs during them, so the cause has to be looked for in the whole system.

## How to run

1. Set the diagnostic switches in `%APPDATA%\CapFrameX\Configuration\OsdDebug.json` to `false`
   (`freezePanel`, `captureTrace`, `noProducer`, `noComposite`) and restart the game. The script says when
   one is on.
2. End the C# compiler server or wait ten minutes after the last build (see "First result"), then start
   CapFrameX and the game, and show the overlay.
3. Run the script, allow the administrator prompt, press Enter and switch to the game within 10 seconds.
   One beep marks the start, two beeps the end.

```
Run-HitchTrace.cmd -Label visible -ProcessName Overwatch -Seconds 180
Run-HitchTrace.cmd -Label hidden -ProcessName Overwatch -Seconds 180
```

The second run is the comparison: the same scene with the overlay hidden (ALT+O). A hitch came about once
per 35 s, so shorter recordings may catch none.

`hitches.txt` and the trace land in `temp\overlay-hitch-traces\HitchTrace_<date>_<label>`. An existing
trace is analyzed again without administrator rights: `-EtlFile <path>`, for example with another
`-HitchMs` (2 ms above the median by default). `-Gpu` also records the DxgKrnl GPU scheduling for WPA.

Needs `xperf.exe` (Windows Performance Toolkit of the Windows ADK) and a Direct3D 11 or 12 game.

## How to read the report

Every hitch is followed back from its Present. While the presenting thread ran, the time is its own; while
it waited, the walk goes on in the thread that readied it. The parts cover the whole frame, and the report
lists what took longer than in normal frames of the same recording:

| Line | Meaning |
| --- | --- |
| `Overwatch.exe [...] runs` | A game thread computed longer. The modules behind `in` come from 1 ms samples. |
| `... preempted by X` / `core held by X` | The thread could have run, but process X had the core. |
| `... waits for a timer or device` | Nothing on the PC was busy for the frame: a sleep, the GPU, a disk, the network. |
| `X.exe [...]` of another process in the path | The game waited for that process. |
| `CapFrameX OSD producer` | The overlay's producer thread in the game. |
| `... unknown (path lost)` | The trace does not say. |

`More CPU time than usual` names processes that worked more than in normal frames. That alone is no cause.

## What it records

Context switches, readied threads, interrupts, DPCs, 1 ms CPU samples with stacks, hard page faults,
process, thread and module names, and the DXGI presents (`HitchTrace.wprp` in the result folder). No screen
content, files or keystrokes. Expect 5 to 15 MB per second. The recording itself costs the game some CPU
time, so compare a trace with a trace, never with a run without one.

## First result

Overwatch at its 600 FPS limit on a Ryzen 7 9800X3D, 2026-12-21, 180 s each with the overlay visible and
hidden. `VBCSCompiler.exe`, the C# compiler server Visual Studio had started for a build minutes before,
collected its garbage every 30.05 s (server GC, one thread per core at once). 11 of the 12 frames above
4.5 ms fell into these bursts, in both recordings; the twelfth waited 3.9 ms for a page of the voice chat
library (`vivoxsdk.dll`) from the disk. The overlay's threads were on no path, and the lows were no worse
with the overlay visible.

## Test

A Direct3D 11 host with hitches of four known causes (a slower worker, a wait for a sleeping helper thread,
all cores taken by another process, a slower presenting thread) was recorded for 16 s on 2026-12-21: all
11 hitches were found and named by their cause, and every path covered its whole frame.
