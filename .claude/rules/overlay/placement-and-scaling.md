---
paths:
  - "source/**/*PixelOrbit*.cs"
  - "source/**/HookPlacementChannel*.cs"
  - "source/**/HookMetricsPublisher.cs"
  - "source/**/OsdOverlayBridge.cs"
  - "source/**/OverlayResolutionScalingTest.cs"
  - "source/**/OverlayRuntimeDesign.cs"
---

# Placement and scaling

## OLED pixel orbit

`OsdPixelOrbit` (`CapFrameX.Contracts/Configuration`) moves the CapFrameX renderers by one pixel per
interval along a serpentine walk over a (radius + 1)² square. Offsets are never negative, so the
configured margins stay the minimum distance to the screen edge. A design requests the orbit with a
top-level `pixelShift` object (`intervalSeconds` 10..3600, `radius` 1..32). The OSD editor
round-trips and edits it (Layout tab). `OverlayRuntimeDesign` reads it into `PixelShift` and removes
it from `TemplateJson`, so the renderers never see it. The global `OsdPixelOrbit*` options cover every
other design and the classic rows. The active design's request wins (`OverlayPixelOrbitResolver`).

Both placement paths add the offset on every OSD tick: `HookMetricsPublisher` for the hook and Vulkan
layer placement channel, `OsdOverlayBridge` for the hook-free window. Both publish only on change, so
a step is one move per interval, never an animation. Both read `Environment.TickCount64`, so they always
agree on the position. RTSS is not affected. The editor's import is a strict round trip: a Controls
build without this change rejects any design that contains `pixelShift`, so the prebuilt Controls DLL
must include it. Example design: `overlay-templates/OLED-Minimal.json`.

## Resolution-relative sizing

`IAppConfiguration.OsdScaleWithResolution` ("Scale with resolution", Overlay tab, default off) makes
the CapFrameX renderers keep a design's share of the screen: the native core builds the scene with
`OsdZoom` × target height / 1080 and scales the anchor margins by the same factor (whole percent,
0.5..3.0). Only the height counts; a wider aspect ratio just adds room beside the anchored panel. The
target is the game's back buffer for the in-game hook and the Vulkan layer, and the monitor for the
hook-free window. The hook and the layer receive the switch as metrics header bit5
(`HookMetricsChannel.FlagResolutionScale`, composed in `HookMetricsPublisher.BuildHeaderFlags`) and
measure the height themselves; `OsdOverlayBridge` passes `OsdHost.DesignReferenceHeight` through
`OsdHost.SetReferenceHeight`, which survives a renderer restart. The pixel orbit offset is part of
the margins, so its steps scale too. RTSS is not affected. Details: the OSD repo's CLAUDE.md.
