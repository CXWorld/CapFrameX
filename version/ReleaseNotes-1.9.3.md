<p align="center">
  <img src="https://raw.githubusercontent.com/CXWorld/CapFrameX/v1.9.3/images/CX_Header_Logo_Wide.jpg" alt="CapFrameX" width="100%">
</p>

<h3 align="center">Frame generation readings, a run history tile and .NET 11</h3>

<p align="center">
  CapFrameX 1.9.3 shows which <b>upscaler and frame generation</b> a game runs, extends the <b>tile overlay</b> with a run history tile, new editor tools and seven designs, and moves to <b>.NET 11</b>.<br>
  It also keeps the in-game overlay steady under FSR frame generation, imports FrameView sensor data and adds Simplified Chinese.
</p>

<table align="center">
  <tr>
    <td align="center" width="170"><h2>52</h2><sub>STARTER DESIGNS</sub></td>
    <td align="center" width="170"><h2>11</h2><sub>TILE KINDS</sub></td>
    <td align="center" width="170"><h2>6</h2><sub>LANGUAGES</sub></td>
    <td align="center" width="170"><h2>120</h2><sub>COMMITS SINCE 1.9.2</sub></td>
  </tr>
</table>

## Download

| Package | Use |
| --- | --- |
| **[Installer](https://github.com/CXWorld/CapFrameX/releases/download/v1.9.3/release_1.9.3_installer.zip)** | Extract the ZIP and run `CapFrameXBootstrapper.exe`. |
| **[Portable](https://github.com/CXWorld/CapFrameX/releases/download/v1.9.3/release_1.9.3_portable.zip)** | Extract into a **new** folder and run `CapFrameX.exe`. Copy your old `Portable` folder and `portable.json` over. |
| [SHA-256 checksums](https://github.com/CXWorld/CapFrameX/releases/download/v1.9.3/SHA256SUMS.txt) | Verify both ZIPs. |

> [!IMPORTANT]
> **Install the [.NET 11 Desktop Runtime (x64)](https://dotnet.microsoft.com/download/dotnet/11.0) first.** CapFrameX 1.9.2 ran on .NET 10. Version 1.9.3 does not start without .NET 11, and setup stops when it is missing. Install it before the in-app update too.

Application version **1.9.3.2**, every binary Authenticode-signed. Close CapFrameX and your games before updating.

## Highlights

<table>
  <tr>
    <td width="33%" valign="top" align="center"><h3>What the game runs</h3><sub>New overlay entries name the upscaler and the frame generation in use with their versions, and the measured frame generation factor.</sub></td>
    <td width="33%" valign="top" align="center"><h3>More tile overlay</h3><sub>A run history tile, multi-selection, snapping, profile merging and seven new starter designs.</sub></td>
    <td width="33%" valign="top" align="center"><h3>Steadier in-game overlay</h3><sub>Stays visible when a game switches FSR frame generation, and takes less from every frame.</sub></td>
  </tr>
</table>

<p align="center"><sub>Expand a section for the details.</sub></p>

<details open>
<summary><b>Upscaler and frame generation</b> &nbsp;·&nbsp; <sub>versions, measured factor, Vulkan games</sub></summary>

<br>

- **Upscaler version** and **Frame generation version** name what the game runs, for example "FSR 3.1.5", "DLSS 310.7.130", "DLSS RR 310.7.130" or "XeSS 2.0.2". Only what is proven to run is named, not what a game merely ships or loads.
- **Frame generation factor** shows how many frames reach the display per rendered one: "2x", "3x", "4x", or "2.5x" for a dynamic factor. It is measured, so an override in the driver's app counts.
- All three are available as rows, in tile designs and through the remote API. They need the **in-game renderer**.
- **Vulkan games** get them through the Vulkan layer, together with the frame generation technology and status entries, which stayed empty there before.
- A design's **display-time chart** now draws in the in-game overlay too.

</details>

<details open>
<summary><b>Tile overlay</b> &nbsp;·&nbsp; <sub>run history tile, editor tools, seven new designs</sub></summary>

<br>

- **Run history tile:** the runs of a benchmark session as a table, with each run's deviation from the median, outliers in red and the aggregated result. The new **Capture Session** design is built around it.
- **Select and arrange:** Ctrl+click selects several tiles, "Place into container" groups them, and "Merge…" adds the tiles of another profile. Dragged tiles snap to their neighbors with alignment guides; the arrow keys move them by one unit.
- **Groups:** pick the readings of your PC for a group tile, for example the P-cores of your CPU, and rename its members.
- **More control:** vertical bars, a line width for a chart's graph and for its outline and grid lines, a value size for gauges, value sizes up to 128, and containers that scale their contents evenly.
- **Seven new designs, 52 in total:** Capture Session, AQUALINE - GeForce RTX, and six BLUELINE designs around the Core Ultra X9, X7, X5 and Core 9, 7, 5 Series 4 badges, which replace BLUELINE - Nova Lake.
- **Sharper text** at small sizes in every CapFrameX renderer.
- **AI authoring:** MCP clients can run the editor's commands (containers, merging, presets, group readings) and import design files.

</details>

<details>
<summary><b>In-game overlay</b> &nbsp;·&nbsp; <sub>FSR frame generation, charts after a capture, less work per frame</sub></summary>

<br>

- **FSR frame generation:** in games where FidelityFX takes over presentation (seen in The Last Caretaker) the overlay flickered, asked for a game restart or stayed off after a switch. It now moves to a route that draws on the presented frames, without a restart.
- **After a capture** with auto-hide the charts no longer start empty and stand still for about 3 s.
- A game that presents through **two runtimes** (seen in Counter-Strike 2) no longer makes the overlay re-evaluate its target many times per second.
- **Less work per frame:** the FPS metrics come from one sorted window, the renderer does less on the game's present thread and ships precompiled shaders, and the checks of the target moved off the PresentMon thread.

</details>

<details>
<summary><b>Capture and analysis</b> &nbsp;·&nbsp; <sub>CX-PresentMon on Intel's main, FrameView sensors, process list</sub></summary>

<br>

- **CX-PresentMon 2.6.1**, our PresentMon build (not an Intel release), now builds on Intel's `main` of December 4, 2026: generated frames of FSR FG, XeSS-FG and AFMF get an animation error, FSR frame generation reads `AMD FSR-FG`, and the capture session starts with 2 MB instead of 16 MB of buffers. Our own fix restores the animation error with frame generation that PresentMon does not name.
- **FrameView logs** are imported with their sensor columns: load, temperature and power of GPU and CPU (PCAT included) and the battery values appear in the analysis, the sensor tab and FPS per watt.
- **Process list:** 99 new entries. Roblox, VRChat, Aimlabs and six other games are no longer ignored by default.
- **Fixed:** a crash at every capture start with RTSS frame times enabled.
- The X axis labels of the analysis charts stay inside the chart.

</details>

<details>
<summary><b>Sensors</b> &nbsp;·&nbsp; <sub>Intel performance limit reasons, DIMM temperatures over PawnIO</sub></summary>

<br>

- **Intel performance limit reasons** as eleven CPU sensors (PROCHOT, thermal, PL1, PL2, VR current and others) on Core processors from Skylake on. A sensor reads 1 while its reason holds the cores below the requested frequency.
- **DIMM temperatures** are read through PawnIO with BlackSharp.Hardware.Memory, the successor of RAMSPDToolkit. No second kernel driver is installed.
- PawnIO modules 0.2.12.

</details>

<details>
<summary><b>App and reliability</b> &nbsp;·&nbsp; <sub>.NET 11, Simplified Chinese, small displays, crash fixes</sub></summary>

<br>

- **.NET 11** replaces .NET 10.
- **Simplified Chinese** in the interface, the overlay and the tile designer, contributed by jiadaoqing-dot ([#484](https://github.com/CXWorld/CapFrameX/pull/484)).
- **Small displays:** every page fits a 1920x1080 display at 150 % scaling, and the window no longer opens larger than the screen.
- **Fixed:** a crash a few seconds after every start when the observed folder was not below the capture root ([#485](https://github.com/CXWorld/CapFrameX/issues/485)), sounds that failed to load when CapFrameX was started from another folder, and a "Fatal Error" caused by the embedded web server shutting down.
- **Autostart** runs CapFrameX at normal priority and without the 72-hour limit of scheduled tasks. At the lower priority the hook-free charts could stall.
- **Silent crashes leave a trace:** the next start logs how the previous session ended and what the Windows event log recorded, and the hardware detection logs each step ([#489](https://github.com/CXWorld/CapFrameX/issues/489)).
- Bundles BENCHLAB Service 2.4.0, unchanged.

</details>

## Good to know

- The version and factor entries read "N/A" with RTSS and the hook-free overlay. Driver-side frame generation (AFMF, Smooth Motion) is not detected.
- In Vulkan games these entries are new in this release and come from the Vulkan layer, which setup updates with the application.
- Going back to 1.9.2 needs the .NET 10 Desktop Runtime.

**Full changelog:** [`v1.9.2...v1.9.3`](https://github.com/CXWorld/CapFrameX/compare/v1.9.2...v1.9.3)
