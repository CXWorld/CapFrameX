# CapFrameX desktop host

The program that shows the CapFrameX 2.0 page in a window of its own. How it is designed and what its prototype has to answer
is in `dev-plans/CapFrameX_2.0_UI_Implementation_Plan.md`, 6.2a and 6.2b.

**State:** only `service/` exists: finding the CapFrameX service, starting it by its scheduled task, waiting for it, and naming
what went wrong. It needs neither CEF nor a window. The window comes with work package WP-H1.

## Build and test

CMake 3.21 or newer and a C++20 compiler; on Windows Visual Studio 2026. Nothing is downloaded.

```bash
cmake -S CapFrameX.UI/host -B CapFrameX.UI/host/build
cmake --build CapFrameX.UI/host/build --config Release
ctest --test-dir CapFrameX.UI/host/build -C Release --output-on-failure
```

The tests register nothing, start nothing and change nothing. They read one of Windows' own scheduled tasks, talk to servers of their own on
127.0.0.1, and compare names and exit codes with the sources of the service.

## What is in `service/`

| File | |
|---|---|
| `service_link` | the order of things: ask, look at the task, run it, wait, judge. No operating system in it |
| `endpoint` | port and token out of the runtime folder. The token's type cannot be printed |
| `loopback_health` | `GET /api/health` on 127.0.0.1 over a socket, with one deadline for all of it |
| `windows/task_starter` | the scheduled task `CapFrameX Service`, through Task Scheduler 2.0 |
| `windows/installation` | where the service of this installation lies and writes |

`cx-service-status <service folder> [--start]` says how the service of a PC stands, as the host sees it. It is a tool for looking and is not shipped.

Linux has the first three; what starts the service there is the Linux plan's section 5 and not written yet.
