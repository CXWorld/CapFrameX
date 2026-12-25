# Test build: new row overlay page

Branch `test/overlay-row-editor`, based on `release/1.9.4`. Not merged; for testing only. Delete this file
before the branch is merged.

## Get and build it

```powershell
git fetch origin
git switch test/overlay-row-editor
nuget restore CapFrameX.sln
msbuild source\CapFrameX.Hwinfo\CapFrameX.Hwinfo.vcxproj /p:Configuration=Release /p:Platform=x64 /p:VisualStudioVersion=18.0
msbuild source\CapFrameX.IGCL\CapFrameX.IGCL.vcxproj /p:Configuration=Release /p:Platform=x64 /p:VisualStudioVersion=18.0
msbuild source\CapFrameX.ADLX\CapFrameX.ADLX.vcxproj /p:Configuration=Release /p:Platform=x64 /p:VisualStudioVersion=18.0
msbuild source\CapFrameX\CapFrameX.csproj /restore /p:Configuration=Release /p:Platform=x64 /p:VisualStudioVersion=18.0
```

You need Visual Studio 2026 with the C++ MFC tools and the .NET 11 SDK, but no private OSD sources. Close a
running CapFrameX, then start `source\CapFrameX\bin\x64\Release\net11.0-windows\CapFrameX.exe`.

**Back up first:** the build uses your normal settings. Copy
`%appdata%\CapFrameX\Configuration\OverlayEntryConfiguration_0.json` (also `_1`, `_2`). The file format is
unchanged, so 1.9.4 still reads profiles saved by this build.

## What to try (Overlay tab, Row overlay)

1. Is the list on the left the same as the overlay in a game: rows, order, empty lines?
2. Drag a row, or a single value, between two rows (new place) and onto a row (joins it). In a long
   profile, hold it at the upper or lower edge: the list scrolls. Esc cancels.
3. Select several rows with Ctrl+click and Shift+click, also ones that are apart. Drag them, remove them
   (x or Delete), change their colors and sizes on the right.
4. Point at a row: a bar appears at the left edge of its block, the rows between two empty lines. Click it
   to select the block, drag it to swap it with another block.
5. Use the two arrows of a row: they add and remove an empty line above it. Then move and remove rows:
   every empty line should stay, and none should be added. (Only below the last row none can remain.)
6. "+ Add value": search, "+", "Add all", and drag a value from there into the list.
7. "Selected row": name, colors, limits, "More options", "Copy style to".
8. Undo and redo; Ctrl+Z and Ctrl+Y work while no text field has the focus.
   Back at the saved state, "Save" is grey and a profile switch does not ask.
9. Change something, then switch the profile: CapFrameX asks. The hotkey "Switch config" does not ask.
10. Save, restart CapFrameX: is everything as you left it?
11. The same with RTSS, in-game and hook-free, in a small window, in the light theme and in your language.

## Please report

What you did, what you expected, what happened, the renderer, the window size, a screenshot, and the
profile JSON if a row looks wrong.
