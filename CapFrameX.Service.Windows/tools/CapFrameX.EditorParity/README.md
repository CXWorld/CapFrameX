# EditorParity

Compares the overlay editor of the 2.0 service with the window of CapFrameX 1.x's designer.

Both have the same model (`CapFrameX.OSD.Design`, whose own comparison with 1.x is `CapFrameX.OSD.DesignParity` in the OSD
repository). But 1.x decides a good deal in the code of its window: where a dragged tile lands, how a design grows, what a
new tile looks like. The service has that a second time (`EditingSession.Gestures.cs`, `.Content.cs`, `.Adding.cs`,
`.Containers.cs`, `.Groups.cs`, `.Charts.cs`, `.Design.cs`), and this program is what keeps the two alike.

It opens every design of a folder in the real window (`OsdEditorControl`, never shown) and in an editing session, does the
same in both, at random but alike in every run, and compares after each step:

| Part | What it does |
|---|---|
| `gestures` | moves, copies, resizes, nudges, duplicates and removes tiles at every level; compares the landing place and the guides too |
| `fields` | changes the fields of the inspector, also to values that are refused |
| `adding` | adds everything the palette has, by a double click or dragged into the picture |
| `containers` | nudges, removes and contains several tiles, trims containers, moves tiles into them and out, adds tiles of another design |
| `groups` | gives groups other readings, shows, labels and numbers them, changes how they are arranged |
| `charts` | adds lines and thresholds to charts, changes and removes them, changes the rows of run histories with the tiles below them |
| `design` | changes the size, the spacings and the columns of the design, fits it to its tiles, gives the tiles of a flow design places |
| `cores` | shows every design with groups of CPU cores on 13 made-up PCs, as 1.x does in the game and as the service does, and compares where each tile lies and which cores each group has |
| `import` | hands designs between 13 made-up PCs, through 1.x's import and the service's, and compares what each tile reads there |

`fields`, `charts` and `design` also take the designs of the gallery, which arrange their tiles themselves. The others need places, which the
window has from its picture.

The saved designs have to be the same byte for byte, and what one refuses the other has to refuse. One exception: the
renderer draws no gauge below 16 pixels; the window shows its refusal and leaves the gauge in its document, the service
takes the step back. The program asks the renderer whether it was right to.

Five things the service does differently on purpose, so they are not compared: several selected tiles are dragged
together, a tile that is dragged over a container is caught by the tiles in it, tiles of another design keep reading
by meaning, and the name of a counted frame rate follows its line when that becomes another one. The program drops with Alt
held, binds the other design before, and leaves such a line what it is. The fifth: a chosen sensor of this PC that a reading by its meaning stands
for is written as that reading ("CPU Total" as `cpuLoad`), where 1.x writes the sensor. The program gives the service its sources without
saying which those are; that they are the ones of the import is a test of the service (`OverlaySourcesTests`).

`import` compares sensors and not files: 1.x writes the sensors of the new PC into a design, the service the meaning of a reading where it has one. The PCs
are those of 1.x's own test (`OverlayDesignTransferHardware`), the designs read every sensor and every group of cores of each. 1.x's side is its own code,
linked from `source`. A group of cores is compared as it is shown on the new PC; in the file its cores, names and places have to be those it came with.
Where every group has the cores it has in 1.x, every tile has to have its frame and every bar its size as well.
Where 1.x finds nothing, the service may find a reading by its meaning on a card of another maker, the same types of
cores on another maker's processor, every core for every core, also but for the types that are hidden, and either of two cards alike; nothing else.

`cores` takes the designs of the folder and those of the gallery, in columns and as a canvas. 1.x's side is `OverlayRuntimeSourceBinder`, linked from `source`. Run it
with `CapFrameX.Service.Shared/overlay-designs` as well: the groups of 2.0's own designs lie on cards, where they stay in their frame while 1.x would let them grow.
Of those it compares the frames, which have to be the file's, and the cores, which have to be 1.x's, and looks whether the bars fit.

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

One of the parts behind the folder runs that part alone, and a number behind that sets the steps for each design.
Started once for each part, side by side, it takes about a minute. Exit code 0 means no difference; otherwise the first one
is shown with what is around it in both designs.

The renderer (`cfx_osd_core.dll`) has to be built in the OSD checkout: the program asks it about every gauge that is refused.

## Extending it

A new operation of the service belongs here when 1.x's window has it. Add it to one of the comparisons in
`Comparisons.cs`, and what the window calls for it to `DesignerWindow.cs`. Then put a fault into the service and see that it
is found: a comparison that never does the thing passes as well.
