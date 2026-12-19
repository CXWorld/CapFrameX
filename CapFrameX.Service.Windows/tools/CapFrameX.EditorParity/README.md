# EditorParity

Compares the overlay editor of the 2.0 service with the window of CapFrameX 1.x's designer.

Both have the same model (`CapFrameX.OSD.Design`, whose own comparison with 1.x is `CapFrameX.OSD.DesignParity` in the OSD
repository). But 1.x decides a good deal in the code of its window: where a dragged tile lands, how a design grows, what a
new tile looks like. The service has that a second time (`EditingSession.Gestures.cs`, `.Content.cs`, `.Adding.cs`), and
this program is what keeps the two alike.

It opens every design of a folder in the real window (`OsdEditorControl`, never shown) and in an editing session, does the
same in both, at random but alike in every run, and compares after each step:

| Part | What it does |
|---|---|
| `gestures` | moves, copies, resizes, nudges, duplicates and removes tiles at every level; compares the landing place and the guides too |
| `fields` | changes the fields of the inspector, also to values that are refused |
| `adding` | adds everything the palette has, by a double click or dragged into the picture |

The saved designs have to be the same byte for byte, and what one refuses the other has to refuse. One exception: the
renderer draws no gauge below 16 pixels; the window shows its refusal and leaves the gauge in its document, the service
takes the step back. The program asks the renderer whether it was right to.

What depends on the system it cannot see, because it runs on Windows only. The line ends of a saved design are such a thing:
`OverlayEditorTests` covers them, and means something about them only when it runs on Linux.

## Running it

It needs Windows and the private sources of CapFrameX.OSD on their 2.0 line, so it is in no solution. In this folder:

```powershell
$env:CfxOsdSourceDir = 'C:\path\to\CapFrameX.OSD\'
```

```powershell
dotnet build -c Release -p:Platform=x64
```

```powershell
.\bin\x64\Release\net11.0-windows\CapFrameX.EditorParity.exe ..\..\..\overlay-templates
```

`gestures`, `fields` or `adding` behind the folder runs one part, and a number behind that sets the steps for each design.
Started three times, once for each part, it takes about a minute. Exit code 0 means no difference; otherwise the first one
is shown with what is around it in both designs.

The renderer (`cfx_osd_core.dll`) has to be built in the OSD checkout: the program asks it about every gauge that is refused.

## Extending it

A new operation of the service belongs here when 1.x's window has it. Add it to one of the comparisons in
`Comparisons.cs`, and what the window calls for it to `DesignerWindow.cs`. Then put a fault into the service and see that it
is found: a comparison that never does the thing passes as well.
