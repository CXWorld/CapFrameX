# CapFrameX on Linux: Vulkan layer and daemon

The frame times of CapFrameX on Linux come from here. Windows keeps PresentMon.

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
  extension and never waits for the daemon.
- **`daemon/`** - `capframex-daemon`, a small single-threaded server that runs in the user's
  session. It tells its clients which processes have the layer (name, executable, GPU, swap chain,
  what launched them) and passes on the frames of the processes a client subscribed to. It tells a
  layer to send frames only while a client wants them.
- **`protocol/capframex_protocol.h`** - what the three say to each other, version 2. The one
  definition; `tests/protocol-layout.txt` is its layout as compiled, and the service's C# code is
  tested against that file.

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
(`tests/daemon_test.py`) plays layers and clients against the built daemon.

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

It puts the library into `~/.local/lib/capframex`, the manifest into
`~/.local/share/vulkan/implicit_layer.d`, the daemon into `~/.local/bin` and enables it as the
systemd user service `capframex-daemon`. Steam's container picks the layer up from there.

A distribution package installs below `/usr` (`cmake --install build --prefix /usr`): the manifest
then names the library by its file name alone, so the 64-bit and a 32-bit build can share it.

`DISABLE_CAPFRAMEX_LAYER=1` in a program's environment keeps the layer out of it.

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

## Not done

- **Display times by default**, and for X11 windows, which is what Proton games are today. The
  build in this repository has no newer Vulkan headers to compile the switch with; whether they
  are vendored or fetched by the build is undecided.
- **32-bit games.** The layer builds as a 32-bit library (`cmake -DCMAKE_C_FLAGS=-m32
  -DCFX_BUILD_DAEMON=OFF`, needs `gcc-multilib`) and the protocol has the same layout there, but it
  has not run inside a 32-bit game, and `install-user.sh` installs the 64-bit library only.
- **Packages** (.deb, Arch, AppImage, Flatpak). A Flatpak Steam does not see a layer of the host.
- **OpenGL.** A layer sees Vulkan only; Proton games present through DXVK or vkd3d and are covered.
