# CapFrameX desktop host

The program that shows the CapFrameX 2.0 page in a window of its own: a page from `app://capframex/`, a browser engine (CEF) that is
allowed nothing else, and the way to the CapFrameX service. How it is designed and why is in `dev-plans/CapFrameX_2.0_UI_Implementation_Plan.md`, 6.2a.

**State:** the prototype of work package WP-H1, on Windows. It shows the application, finds or starts the service, and says in words what is wrong
where that fails. Whether CapFrameX 2.0 gets this shell is decided by its measurements (6.2b). Not in it yet: the dialogs, "reveal in Explorer", the
remembered window sizes, the repair actions, and Linux.

## Build and test

CMake 3.21 or newer; on Windows Visual Studio 2026. Without the CEF package only the parts that need no browser are built, and all tests.

```bash
node CapFrameX.UI/host/cef/fetch.mjs                 # once: 152 MB, the one file of cef/pin.json, checked by its hashes
npm --prefix CapFrameX.UI run build                  # the page
cmake -S CapFrameX.UI/host -B CapFrameX.UI/host/build
cmake --build CapFrameX.UI/host/build --config Release
ctest --test-dir CapFrameX.UI/host/build -C Release --output-on-failure
node --test CapFrameX.UI/host/cef/fetch.test.mjs
```

`build/stage/Release/` then has the program as it is installed. It looks for the service in a folder `service` beside it; without one it says so.

The tests register nothing, start nothing and change nothing. They read one of Windows' own scheduled tasks, talk to servers of their own on
127.0.0.1, and compare names and exit codes with the sources of the service.

## What is where

| | |
|---|---|
| `service/` | finding and starting the service: `service_link` is the order of things, without an operating system in it; `endpoint` reads port and token, and what the service is at before it answers; `loopback_health` asks `GET /api/health` and whatever else the host has to know; `windows/` has the scheduled task, the folders and the repairs |
| `app/rules` | what the page may load and ask for, **the list of links that are opened**, the policy of its headers, the sizes of the window. No browser in it, so all of it is tested |
| `app/placement` | where the window of each mode was on each display: `CapFrameX.Window.txt` beside the logs. No browser in it either |
| `app/page_scheme` | answers `app://capframex/` from the page's build, and hands it address and token of the service as its first script |
| `app/host` | the window without a frame, and everything the page is refused |
| `app/cef_app` | CEF's switches, the wall around its network, the one permission |
| `app/bridge` | `window.cxHost` in the page: **no call takes a path, a program or an address** |
| `app/start_page.h` | the page for the time before the service answers, and for when it does not |
| `app/windows/` | the entry point that CEF's bootstrap calls; `file_manager` shows files and folders and has the user choose one |
| `cef/` | the pinned CEF package and how to get it. The package itself (`cef/package/`) is never committed |
| `tools/brand` | gives CEF's `bootstrap.exe` our icon and version: that is `CapFrameX.exe` |
| `tools/service_status` | says how the service of a PC stands, as the host sees it. Not shipped |
| `measure/` | answers the questions of the plan, 6.2b. `page.mjs` looks into the page with Playwright, `bare.mjs` without: attached, Playwright takes over what the page saves |

## A new CEF

1. Change `cef/pin.json`: version, file and SHA-1 from CEF's index. Leave `size` and `sha256` out for the first time; `fetch.mjs` prints them. Put them in.
2. Raise `CEF_API_VERSION` in `app/CMakeLists.txt` with a new branch only.
3. Build, and run the measurements again. What Chromium does by itself changes with every version: Q11 and Q12 before all others. The log says where a setting is not known any more.

## Measuring

Needs a host that lets itself be looked into, which no user ever gets:

```bash
cmake -S CapFrameX.UI/host -B CapFrameX.UI/host/build -DCX_HOST_MEASURE=ON
cmake --build CapFrameX.UI/host/build --config Release
python CapFrameX.UI/host/measure/measure.py service       # the service from the committed sources, without the need for administrator rights
python CapFrameX.UI/host/measure/measure.py hidden        # about 35 minutes on a quiet PC, nothing to be seen
python CapFrameX.UI/host/measure/measure.py visible       # about thirteen minutes, with somebody at the PC
```

Edge runs beside it. It signs in with the Windows account in every new profile, as a guest as well, unless it is told not to (`msImplicitSignin`): the tool does that and counts. **Never start an Edge for a test without it.**
This build opens no links: it writes them into its log.

`icon.py` is for the icon of the service: the real one, with administrator rights, and the build for users. It needs somebody who agrees to one prompt of Windows and clicks seven times;
what comes of each it finds out by itself. `icon.py front` is only for whether the window comes to the front, and writes down which program is there instead: its name, no title.

`visible`, step by step. Nothing is installed or registered, and everything it starts ends with it, also by Ctrl+C.

| | Who | What happens | Expected |
|---|---|---|---|
| 1 | nobody touches the PC, about 9 minutes. Nothing else keeps it busy; the script looks and says so | host and Edge open and close ten times each | the host's first chart within 2 s, and not half a second after Edge's |
| 2 | | the two chart gates of the browser tests run in the host, in Edge, and in the host without a GPU | 2 of 2 passed in host and Edge: first paint under 150 ms, 50 fps and more |
| 3 | | Edge and then the host stand still for two minutes each, of which the second counts, then the host minimised for 35 s | the host needs about 1 % of one core or less |
| 4 | | the host is started a second time | the second one ends, the first one comes to the front |
| 5 | you, 3 minutes | the host stays open; the script asks eleven questions about its window | yes to each. Alt + Space is tried by `hidden Q13` as well |
| 6 | you, 1 minute | the host is started as administrator: **one prompt of Windows** | a message that it needs no such rights, and no window |
