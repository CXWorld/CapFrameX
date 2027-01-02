# CapFrameX on Linux: Vulkan layer, daemon and telemetry helper

The frame times of CapFrameX on Linux come from here (Windows keeps PresentMon), and so do the few
sensor values the kernel keeps from an ordinary user (see "The telemetry helper" below).

```
game process                       user session
+--------------------------+       +------------------+       +---------------------------+
| VK_LAYER_capframex_      | ----> | capframex-daemon | ----> | CapFrameX.Service.Linux   |
| capture (this layer)     | <---- |                  | <---- | (DaemonLayerLink)         |
+--------------------------+       +------------------+       +---------------------------+
   capframex-layer.sock (datagrams)     capframex-client.sock (stream)
```

- **`layer/`** - `libcapframex_layer.so`, an implicit Vulkan layer: every Vulkan program of the user
  loads it. It takes two clock readings around `vkQueuePresentKHR` and, while somebody asks for
  them, sends its frames to the daemon in batches. It starts no thread, prints nothing, adds no
  extension and never waits for the daemon. For the service's hotkeys it also reads the keyboard
  ("Hotkeys" below).
- **`daemon/`** - `capframex-daemon`, a small single-threaded server that runs in the user's
  session. It tells its clients which processes have the layer (name, executable, GPU, swap chain,
  what launched them) and passes on the frames of the processes a client subscribed to. It tells a
  layer to send frames only while a client wants them.
- **`protocol/capframex_protocol.h`** - what the three say to each other, version 2. The one
  definition; `tests/protocol-layout.txt` is its layout as compiled, and the service's C# code is
  tested against that file. `protocol/capframex_overlay_protocol.h` is the same for the overlay
  (below).

The daemon also takes the in-game overlay from the service to the layer that draws it, which is
another layer and lives in another repository: see "The overlay".

Both sockets are in `~/.config/capframex` (`CAPFRAMEX_SOCKET_DIR` names another directory, for
tests). The home directory, because Steam's container shares it with the host and nothing else.

## Build and test

```sh
sudo apt install build-essential cmake libvulkan-dev    # Debian, Ubuntu, Pop!_OS
cmake -S . -B build
cmake --build build -j
ctest --test-dir build --output-on-failure
```

The tests need no GPU: `protocol_layout` compares the compiled layout with the file,
`process_info` checks how process names and Wine programs are recognised, and `daemon`
(`tests/daemon_test.py`) plays layers and clients against the built daemon;
`overlay_protocol_layout` and `overlay` (`tests/overlay_test.py`) are the same for the overlay;
`install` (`tests/install_test.py`) runs the two user scripts in home directories of its own, with a
`systemctl` that only writes down what it was asked, and lets the Vulkan loader read the result. The helper's tests
need no capability either: `helper_protocol_layout` and `helper_values` (its arithmetic), and
`helper` (`tests/helper_test.py`), which plays clients against `cfx-helper-test`, the helper built
with sysfs and counters from files.

## Try it without installing

```sh
dir=$(mktemp -d)
CAPFRAMEX_SOCKET_DIR=$dir build/bin/capframex-daemon --debug &
CAPFRAMEX_SOCKET_DIR=$dir VK_LAYER_PATH=$PWD/build/layer \
    VK_INSTANCE_LAYERS=VK_LAYER_capframex_capture vkcube &
CAPFRAMEX_SOCKET_DIR=$dir tools/cfx-frames.py --seconds 10
```

`tools/cfx-frames.py` reads the daemon as the service does and prints, per process and swap
chain, how many frames arrived, how many are missing and the frame times. `CAPFRAMEX_LAYER_DEBUG=1`
makes the layer say on stderr what it does; `CAPFRAMEX_LAYER_DEBUG=/a/file` appends it to that
file, for a game started by Steam, whose stderr nobody reads.

**An installed layer wins.** Once the layer is installed (below), a program loads the installed
library whatever `VK_LAYER_PATH` says: the loader finds the layer by its name, and the installed
manifest comes first. A test of the build tree then tests the installed build without saying so.
Put the installed manifest aside for such a run (or uninstall), and check `/proc/<pid>/maps` of
the program when in doubt.

## Install

For one user, without root - what a development machine and an AppImage use:

```sh
packaging/install-user.sh build      # undo: packaging/uninstall-user.sh
```

It puts the libraries into `~/.local/lib/capframex`, the manifest into
`~/.local/share/vulkan/implicit_layer.d`, the daemon into `~/.local/bin` and enables it as the
systemd user service `capframex-daemon`. Steam's container picks the layers up from there. Run it
again to update: every file is replaced in one step, programs that run keep what they loaded, and a
daemon that changed is restarted.

**With the in-game overlay.** The layer that draws it is built in the repository CapFrameX.OSD
(`CapFrameX.OSD.Linux/native`, see its README). Name the directory with the built layer, and the build
here stages it, lists both layers in one manifest and installs both (needs CMake 3.19):

```sh
cmake -S . -B build -DCFX_OVERLAY_LAYER_DIR=<CapFrameX.OSD build>/layer
cmake --build build -j
```

Without it the capture layer is installed alone, as the public repository builds it.

A distribution package installs below `/usr` (`cmake --install build --prefix /usr`): the manifest
then names the libraries by their file names alone, so the 64-bit and a 32-bit build can share it. The
notices of the third-party parts in the overlay go to `share/doc`.

`DISABLE_CAPFRAMEX_LAYER=1` in a program's environment keeps the capture layer out of it,
`DISABLE_CAPFRAMEX_VULKAN_LAYER=1` the overlay layer.

**One manifest for both layers.** The loader takes manifests in the order of the directory, which is
another one on every file system, but keeps the order within a file: the capture layer comes first, so
the overlay's work counts as time in the present call and not as the game's. Steam's container is the
exception. It writes a manifest of its own for every layer, and their order is the directory's again;
both orders work, and what differs is where about 0.1 ms per frame on an integrated GPU are counted while the
overlay is shown. A meta-layer would fix the order there too. It was measured and not taken: a
program with `VK_LAYER_PATH` set then loads neither layer and says nothing, a library that is missing takes the
other one with it, and the overlay's own switch has no effect.

**Why in one step.** A library that is cut off, by a full disk or a crash in the middle of a copy, keeps
Steam's container from starting, and with it every Proton game. A missing library does no harm.

## What a frame is

One present of one swap chain, with the times the layer took inside the game on
`CLOCK_MONOTONIC`:

| value | from |
|---|---|
| time between presents | start of this present - start of the previous one |
| time in the present call | end - start of this present |
| CPU time of the frame | start of this present - end of the previous one |

The first present of a swap chain has no predecessor and is not sent. Frames carry a running
number per swap chain, so a reader sees a gap; and when the layer had to throw frames away because
the daemon did not read, its next message says how many.

## Hotkeys

The capture layer reads the service's hotkeys inside the game, so they need nothing of the desktop;
in return they work while the game has the focus and not otherwise. A client of the daemon names up to eight
combinations; the daemon tells them to the layers of the processes the client subscribed to, and a
layer reports a press. A process nobody subscribed to is told none and does nothing for them.

- **X11 window** (Proton games, under XWayland too), `layer/keys_x11.c`: over a connection of the
  layer's own. The server is asked for keys (XInput 2 raw events) only while a window of the program
  has the focus.
- **Wayland window**, `layer/keys_wayland.c`: the compositor sends keys only to the connection whose
  surface has the focus, so the layer creates a keyboard of its own on the game's, with its own event queue.
- **`layer/hotkeys.c`** knows the keyboard: which key a combination means on the active layout, and which
  modifiers are held. `layer/keys.c` decides when to read and for which window.

Nothing is grabbed: the game gets every key as before. `libxcb`, `libwayland-client` and
`libxkbcommon` are loaded when they are needed, not linked; building needs none of their headers.

To see it without the service:

```sh
CAPFRAMEX_SOCKET_DIR=$dir tools/cfx-hotkeys.py f11 alt+r
```

prints what each layer says about its keys (`reads keys, X11`) and every press. The tests `hotkeys`,
`keys`, `keys_x11` and `keys_wayland` play the X server and the compositor themselves.

## Display times (an experiment behind a switch)

`CAPFRAMEX_LAYER_PRESENT_TIMING=1` in a program's environment makes the layer ask the driver when
each frame reached the display, through `VK_EXT_present_timing`. It is the one place where the
layer changes what the application asked for (`layer/present_timing.h` says how), which is why it
is a switch per program and off by default. The frame then carries `displayed_ns` and
`render_complete_ns`, and the service derives the time until displayed and the interval between
display changes from them.

It needs Vulkan headers that know the extension, 1.4.335 or later. Built against older ones -
Ubuntu 24.04 ships 1.3.280 - that part compiles to nothing and the switch does nothing:

```sh
git clone --depth 1 --branch v1.4.371 https://github.com/KhronosGroup/Vulkan-Headers
cmake -S . -B build -DCFX_VULKAN_INCLUDE_DIR=$PWD/Vulkan-Headers/include
```

What the test machine showed (2026-12-16; UHD 770 with Mesa 26.1.6, RTX A2000 with driver
595.104.02, COSMIC on Wayland, 60 Hz):

| Surface | Driver says | Result |
|---|---|---|
| Wayland, either GPU | supported, stages "queue operations end" and "first pixel out" | with vsync every frame has a display time and the intervals lie on the refresh grid (16.699 to 16.714 ms). Without vsync only the frames that reached the display have one: on the RTX A2000 at 2,450 FPS all of them, about 59 per second; on the UHD 770 at 7,800 FPS about two thirds, because that driver answers slower than the game presents and the layer stops asking while 96 answers are outstanding |
| X11 (XWayland), UHD 770 | not supported | none |
| X11 (XWayland), RTX A2000 | supported, "queue operations end" only | none: no stage that says when the image left for the display |

A Proton game runs through XWayland here (also with `PROTON_ENABLE_WAYLAND=1`, which left Wine's
X11 driver loaded), so it gets no display times. vkd3d-proton enables the extension on its device
itself; the layer then uses the device as it is, and leaves alone any swap chain the application
created for timing of its own.

No "first pixel visible" stage is offered anywhere: the time is when the image left for the
display, not when the panel showed it. Nothing on the machine measures display times
independently, so what was checked is that they are plausible and on the refresh grid, not that
they are right.

## The overlay

```
service                          daemon                              overlay layer, in the game
DaemonOverlayBackend  -- scene, target, options, values -->          VK_LAYER_CAPFRAMEX_overlay
                      <-- which processes have the layer,            (CapFrameX.OSD repository,
                          what became of the overlay there --         CapFrameX.OSD.Linux)
```

It uses the two sockets above; the first message of a connection says whether it is about frames or
about the overlay, so the capture side of the daemon is as it was (`daemon/overlay.c`,
`protocol/capframex_overlay_protocol.h`, version 1).

- **The service is the one publisher.** It says which scene is shown (a design with its pictures as
  pixels), in which process, whether it is visible, size and place, and once per second the values.
  The daemon keeps the latest of each, so a game that starts later gets it, and tells the service
  which processes have the overlay layer and what it does there: drawing, hidden, rejected, failed.
- **Shared memory for the layers.** One block for all of them, which they can only read: the state,
  the values and one slot per layer. A scene is a sealed memory file that a layer asks for when the
  state names it. Nothing a layer or the service sends is used before its size and its bounds are
  checked.
- **A program that is not the target pays one comparison per present.** The layer compares the eight
  bytes of its slot with those of the welcome and does nothing else while they are the same. They
  change when the service selects the process, and also when the daemon ends, however it ends:
  half of them is a futex on the daemon's robust list, which the kernel marks.
- **Old and new together.** A daemon from before the overlay closes a connection that begins with an
  overlay hello; the service then says that the daemon is too old, and the layer stays dormant. A
  capture layer or a service from before it works with the new daemon as before.

There is no tool here that shows an overlay without the service; `tests/overlay_test.py` holds the
smallest publisher.

## The telemetry helper

The kernel keeps a few sensor values from ordinary users: the RAPL energy counters (CPU package
power) since PLATYPUS, and the Intel GPU's engine counters. The CapFrameX service runs as the
user, so `helper/` - `capframex-telemetry-helper` - reads them for it, as averages, never as
counters (Linux service plan, section 5.1):

- **perf, not files.** The counters are events of perf's `power` PMU (`energy-pkg`, `-cores`,
  `-gpu`, `-ram`, `-psys`) and of the `i915` PMU (`<engine>-busy`, `actual-frequency`,
  `rc6-residency`; `xe` where its PMU has engine ticks). A process with `CAP_PERFMON` and nothing
  else may open them. So the helper is no root process: systemd starts it as a dynamic user with
  that one capability, through its socket, on the first connection, and it leaves 10 s after the
  last client. With no sensor of it in use there is no helper process.
- **Slowly.** It samples on its own timer, on a grid of `CLOCK_MONOTONIC`, at the interval asked
  for but never under 100 ms, and hands out the average over a whole interval: power to 0.01 W,
  shares to 0.1 %, frequencies to 1 MHz.
- **Narrow.** One C program on libc alone. It opens a counter when a client subscribes to it and
  closes it with the subscription, takes at most four clients, only of its user (socket mode
  0600, checked once more with `SO_PEERCRED`), and ends any connection that breaks the protocol
  (`protocol/capframex_helper_protocol.h`, version 1). Its own seccomp filter refuses every open
  for writing, `ioctl` and positional writes, beside the unit's `SystemCallFilter`.

The same program with `--lowlevel` is the second unit, `capframex-telemetry-helper-lowlevel`
(stage 2): a fixed table of registers - on Intel the core voltage and each core's VID (0x198), the
base clock's ratio (0xCE) and the performance limit reasons (0x64F), on AMD from Zen to Zen 5 each
core's VID (0xC0010293) - read through `/dev/cpu/N/msr` opened read-only, and the kernel's ring
clock file, which only root may read; at most once a second, because a register read wakes its core. It needs `CAP_SYS_RAWIO` and `CAP_DAC_READ_SEARCH`
and is installed only with `--lowlevel`.

Install it for the calling user (root; undo with `uninstall-helper.sh`):

```sh
sudo packaging/install-helper.sh build [--lowlevel]    # /usr/local/libexec, /etc/systemd/system
tools/cfx-helper.py list                  # what it offers here
tools/cfx-helper.py watch --filter energy-pkg --interval 250
tools/cfx-helper.py --socket /run/capframex-telemetry-helper/$(id -u)/lowlevel.sock watch --filter core
```

`install-helper.sh` also sets up the **driver of the mainboard's monitoring chip** (Super I/O), unless
it is told `--no-mainboard`: fan speeds, voltages and the temperatures of the board are in the
kernel's `nct6775`, `nct6683` and `it87`, and nothing loads them by itself.
`packaging/mainboard-driver.sh install` asks each once, on a desktop only, and writes the one that
finds a chip into `/etc/modules-load.d/capframex-mainboard.conf`; `remove` and `status` do what they say. It
downloads nothing, sets no option and forces no driver. The service then lists the sensors under
the names of the Windows service.

The service finds the socket at `/run/capframex-telemetry-helper/<uid>/helper.sock`. Without it,
the service says why CPU package power is missing and takes the Intel GPU's load from the DRM
clients' `fdinfo` as before.

## Power measurement devices

The service reads a Powenetics v2 and a BENCHLAB at their serial port, which Linux keeps for a group
(`dialout`, on Arch `uucp`). For the **BENCHLAB** there is a rule of udev that opens it to whoever
sits at the PC; nobody has to join a group or sign in again:

```sh
sudo packaging/pmd-access.sh install      # /etc/udev/rules.d/70-capframex-pmd.rules; also: remove, status
```

Its number on USB is the one ST gives to everybody, so other devices with such a chip are opened as
well. A package installs the rule itself (`cmake --install build --component pmd`).

A **Powenetics v2** has no rule, because it is a plain USB serial adapter and shares its numbers with
3D printers, controllers and modems. Join the group, then sign out and in again:

```sh
sudo usermod -aG dialout $USER
```

## Not done

- **Display times by default**, and for X11 windows, which is what Proton games are today. The
  build in this repository has no newer Vulkan headers to compile the switch with; whether they
  are vendored or fetched by the build is undecided.
- **32-bit games.** The layer builds as a 32-bit library (`cmake -DCMAKE_C_FLAGS=-m32
  -DCFX_BUILD_DAEMON=OFF`, needs `gcc-multilib`) and the protocol has the same layout there, but it
  has not run inside a 32-bit game, and `install-user.sh` installs the 64-bit library only.
- **Packages** (.deb, Arch, AppImage, Flatpak). A Flatpak Steam does not see a layer of the host.
- **OpenGL.** A layer sees Vulkan only; Proton games present through DXVK or vkd3d and are covered.
