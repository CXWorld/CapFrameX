---
paths:
  - "source/**/MpoSupport*.cs"
  - "scripts/MpoCheck/**"
---

# Multiplane overlay (MPO)

## MPO warning

The hook-free window is a topmost window, so a game below it keeps independent flip only on an MPO
plane of its own. `MpoSupportProbe` (`CapFrameX.Overlay/MpoSupport.cs`) asks the display driver for
the planes of the hook-free display (`D3DKMTGetMultiPlaneOverlayCaps`, as `scripts\MpoCheck` does;
the counts include the base plane, so a game needs `min(MaxPlanes, MaxRGBPlanes)` ≥ 2) and reads
`OverlayTestMode` under `HKLM\SOFTWARE\Microsoft\Windows\Dwm` (5 switches MPO off). Without a plane,
or with MPO switched off, the Overlay tab shows a red warning under both hook-free choices (OSD
options and the Designs tab's output) whether or not hook-free is selected, and `CapFrameX.log`
records `MPO check for the hook-free display …` whenever the result changes. Caps the driver does not
report (remote session, basic display driver) do not warn. The caps can only rule MPO out: with
planes reported, DWM may still compose for a while (see "MPO check for users"), which the Present
Mode entry shows in the game. Tests: `MpoSupportTest`.

## MPO check for users

`scripts\MpoCheck\` (`Run-MpoCheck.cmd` → `MpoCheck.ps1`, README for users) needs no build: it reads the
D3DKMT plane caps of every display and records a fullscreen D3D11 test scene with PresentMon, alone
and with an overlay window at 10 and 60 Hz, then zips a report onto the desktop. PresentMon comes
from the CapFrameX installation; the script elevates unless the user is in Performance Log Users.
The overlay window mirrors the hook-free one (`OverlayWindow.cpp`/`GraphicsDevice.cpp` in the OSD
repo: the same extended styles, a BGRA8 flip-discard composition swapchain with premultiplied
alpha); keep it in step when those change. It presents from the script's process, so PresentMon
records its frames too: the analysis keeps the test scene's swapchain (`SwapChainAddress`) and
takes frame gaps from present time + `MsUntilDisplayed`, because a late-written composed row
carries deltas to an older frame. The scene renders at half the refresh rate so `MsUntilDisplayed`
measures the display path, not a full present queue. After the overlay appears (its swapchain's
first present), DWM may compose the game for a while before it returns it to its plane: on an
RX 9070 XT between none and about 8 s, varying from run to run. So each overlay stays visible for
at least 15 s, and the verdict tells "keeps its plane", "composed for N s, then back" and "still
composed at the end" apart. A GDI window over the game behaves differently: on the same PC it was
composed throughout.
