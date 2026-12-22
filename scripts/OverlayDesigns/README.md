# Overlay designs of CapFrameX 2.0

Builds 35 of the 41 designs CapFrameX 2.0 ships: 28 revised ones of 1.9, four new ones and three that only the Linux
service has.

| Output | Shipped with |
|---|---|
| `CapFrameX.Service.Shared/overlay-designs` | every service |
| `CapFrameX.Service.Linux/overlay-designs` (`Linux-*.json`) | the Linux service |

`overlay-templates` belongs to 1.9 and stays as it is. Six of its files are shipped with 2.0 unchanged: GREENLINE and
the four Slick Overlays, which follow the work of others, and OLED Minimal, which is dim on purpose.

## Use

Windows, Python 3 with Pillow and numpy, the .NET SDK, and CapFrameX 1.9 built with its tests
(`source\CapFrameX.Test`, Release), whose classes check and write the designs.

```
dotnet build Converter -c Release
python build.py [--keep-files] [id ...]
```

The work folder is `temp/overlay-designs` (`OVERLAY_DESIGN_WORK` names another). Beside every design it has pictures at
100 and 200 %, drawn by the Windows renderer. `--keep-files` leaves the shipped files alone: to look at a design first.
The tests of `CapFrameX.Service.Shared.Tests` judge the result (`OverlayDesignTests`, `OverlayPreviewRendererTests`).

| File | Content |
|---|---|
| `kit.py` | tiles, plates with gradients, pictures |
| `general.py` | SPECTRUM, DAYLIGHT, SCOREBOARD, SHORTS |
| `linux.py` | FETCH, TILING, ADWAITA |
| `revisions.py` | the designs of 1.9; a revised one keeps the id and the name |
| `Converter` | tile documents to design files and back, with 1.9's `OverlayTileDocument` and `OsdDesignDocument` |

## What the designs follow

- They are made to be seen in a video of a game, also at 360p: the colour is in the plate, the text on it is black or
  white, 18 px or more, the frame rate 80 to 130 px, and there are few readings.
- A reading the PC does not have is a dash in the design's text colour, whatever colour its tile sets. So that colour
  (`missing` in `design()`) has to be seen on every plate.
- 1.9 imports every design: at most 64 tiles and 1 MB, values up to 128 px. A picture inside a container is stored three
  times, therefore large ones are tiles of their own.
- The Performance Strip has no plates behind its values but an outline: each value is drawn eight times, dark and a
  little aside, and then once in its colour. It spans the screen, which stretches the places and widths of its tiles but
  not their padding. The sideways part of the outline is in the padding for that reason.
- Its names are tiles of their own, so the three values stand on one line and their names on another. The room below them
  is what keeps them apart from the chart. The frames hold `8888.8 FPS`: a wider value shrinks, and the copies of its
  outline by other shares than the value.

## Where the pictures come from

The plates and the penguin with the headset are drawn by these scripts. The boards, the vendors' badges and the anime
figures are those of 1.9's designs (`source/CapFrameX/Resources/OverlayGraphics/SOURCES.md`), the boards in new colours.
The terminal designs name Cascadia Mono, which Linux draws with Fira Mono.
