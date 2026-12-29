---
paths:
  - "source/**/OverlayDesignerControl*"
  - "source/**/OverlayDesignerWindow*"
  - "source/**/OverlayDesignMergeDialog*"
  - "source/**/OverlayDesigner*Test.cs"
  - "source/**/OverlayBarAndContainerEditingTest.cs"
  - "source/**/OverlaySelectionAndMergeTest.cs"
  - "source/**/OverlayTileSnappingTest.cs"
  - "source/**/OverlayGroup*Test.cs"
  - "source/**/OverlayInspectorSliderTest.cs"
---

# Tile designer: editing

## The sensor of a tile

Until 2026-12-29 the inspector had a search field, a list that stayed closed while the user typed, and the key of
the source in small print; a second sensor was hidden under "Number formatting". The owner: "nicht sehr intuitiv".
Now one field (`OsdReadingPicker`, OSD Controls) says what the tile shows, with the live value, and opens a list
with search, categories and all sensors. The search has the focus; arrow keys, Enter and Escape work. A
double-click on a tile opens it (`OsdEditorControl.OpenSensorPicker`), with the release of the button: opened while it was
down, the list did not notice clicks beside it, stayed open, and Escape no longer closed it. The second sensor is a field of the same
kind right below. The word is "sensor" everywhere, for FPS and names too: "source", "reading" and "telemetry"
stood side by side for the same thing.

- **What follows the sensor** (`OsdReadingDefaults`): a sensor of the same unit keeps unit, factor, decimals and
  range, so a clock in GHz stays in GHz. Any other brings its own: the factor 0.001 of a clock showed 0.05 °C, and a
  voltage without decimals "1 V". A range nobody changed follows the voltage (+12 V, a 3 V supply, a core voltage), and
  a tile that becomes a bar or a gauge gets the range of its sensor. A sensor dropped onto a tile or added as one brings everything, label included.
- **General keys** ("gpuLoad", `OverlaySemanticKeys`) are what most tiles of the shipped designs have: 544 of 591 in
  the owner's library. The overlay looks the sensor up when it draws (`OverlayRuntimeSourceBinder`, the aliases of the
  publisher), and the editor does the same with `OsdEditorState.SourceOf`, without changing the design: the field
  shows the sensor with "Automatic", the live preview gets its value. Anything in the editor that looks for the
  source of a tile goes through `SourceOf`; comparing keys told the owner that his laptop had no GPU load.
- **The label** follows as long as nobody wrote one (empty, "Metric" or the name of the former sensor). An own label
  stays and may name the former sensor, so a link below it offers the new name until the label or the tile changes.
- **Names and search words** come from the app (`OverlayDesignSources`): `NameTranslator` translates the names in the
  lists, `SearchTerms` adds the kind of sensor in the interface language ("Lüfter") and "Motherboard", `ShortName`
  is the label of a mainboard sensor ("VRM"). A tile keeps the English name: the language of the editor is not that
  of the overlay.
- **Live values** come from the snapshot the preview gets (`SetMetricsJson`), only while "Live telemetry" is on.
  That leases every sensor, so the list does not switch it on by itself.
- The Sensors tab groups by device in one level (category, device and kind were three to open) and has a search of
  its own. A search or a filter shows its groups open.

A popup of a window outside the screen is moved onto it: tests set the opacity of `Surface` to 0. The prebuilt
Controls must contain this change, `CapFrameX.View` sets the new properties. Tests: `OverlayDesignerSensorPickerTest`;
OSD: the editor demo's `--verify` (`SourceCatalogVerification`, `GroupVerification`).

## Bar tiles and container resizing

A bar tile is horizontal unless `OsdDesignTile.Orientation` is `"vertical"` (the inspector's Bar
section, MCP `orientation`). A horizontal bar draws its caption line over a track of `Thickness` px
(null: 8; the field a gauge uses for its arc, so a change of kind drops it, and `Orientation` too);
a thicker track makes the tile grow until both fit (`EnsureBarFits`). A vertical bar exports the
renderer's `orientation: vertical`, which spans the tile's width less a 2 px inset; its `height`
is the track, which fills the frame between the value above and the label below, one caption line
each (`VerticalBarCaption`, 12 × 1.3 + 4), and is `Height` in a grid. Unlike other top-level
tiles (64 px) it may be 8 px plus padding wide. Switching the direction turns a canvas frame
(`SetBarOrientation`). The renderer drew vertical bars for groups before, so only the Controls
changed: unchanged bars export byte for byte as before, older renderers draw the new fields, and a
Controls build without them rejects designs that use them, so the prebuilt Controls must contain them.

Resizing a container scales its contents by default, and then evenly: the canvas inside its padding
keeps its proportions, so a handle or a typed width or height takes the other side along (the
gesture in `UpdateResize`, a typed side in `OsdEditorState.ResizeContainerTile`). Before 2026-11-13 a
handle scaled one axis and the text by the smaller factor (`ScaleChild`, `min(sx, sy)`): a narrower
container shrank a metric's text, a wider one did not grow it, and narrower-then-wider left it small.
With "Scale contents when resizing" off (`OsdEditorState.ScaleContainerContents`, not saved) only the
frame changes
(`ResizeContainer(…, scaleChildren: false)`): a drag stops at the far edges of the contents, a typed
size that would cut off a child is refused (`Editor_186`). "Trim to contents" (`TrimContainer`)
shrinks the frame to the children's bounding box plus the padding on every side and moves it, so the
children keep their place on the screen. Tests: `OverlayBarAndContainerEditingTest`, which also
checks the renderer's pixels of both bar directions.

## Several selected tiles, containers from a selection, merged profiles

Ctrl+click in the preview or the layer list adds a tile of the level being edited to the selection or
takes it out (`OsdEditorState.ToggleSelection`; `SelectedTiles` in layer order, the public
`OsdEditorControl.SelectedElements`). `SelectedTile` stays the one tile the inspector edits, the tile
added last: every other selected tile shows a dashed outline in the preview and a mark in the layer
list, the resize handles hide, and a card over the inspector names the count. Selecting a tile the
plain way, Escape, another level and every edit that selects its result leave one tile selected. A
press with Ctrl still arms the drag, so Ctrl + drag duplicates as before; a copy dropped onto its
original's frame is refused, as a move always was (a Ctrl+click that moved the pointer a few pixels
would leave one behind). What works on all selected tiles: "Place into container" and Remove (the
Delete key), which keeps one tile in the design. Duplicate, the layer order and a drag take the one
tile.

"Place into container" (the Tiles tab and the selection card; `PlaceSelectionIntoContainer`,
`OsdDesignDocument.GroupIntoContainer`) puts the selected tiles, one is enough, into a new container
that is exactly their bounding box, transparent and without padding, so nothing moves or looks
different (the renderer's pixels are compared). The container takes the layer of the topmost tile, a
flow design becomes a canvas first, locked tiles and a row block that follows its rows stay out, and
a refused placement (four nested levels) restores the design and the selection.

"Merge…" in the profile toolbar (`OverlayDesignerControl.MergeProfileAsync`,
`OverlayDesignMergeDialog`) adds top-level tiles of another saved profile to the design being edited:
all of them merges two profiles, a container alone takes that container. `OsdEditorControl.MergeDesign`
runs it as one undoable edit that nothing saves, and selects the added tiles, ready for "Place into
container". `OsdDesignDocument.Merge` places copies below the design's tiles (after the gap, from the
left edge, in their arrangement) and grows the canvas. Sizes stay in design units, so the target's
scale applies, as do its font, corner radius and tile opacity: none of them has a per-tile value, and
scaling tiles would clip the texts whose size the theme sets. What a tile left to its design's
defaults becomes its own where the target's default differs (`AdoptDefaults`: every color the tile
draws, a value line's accent, the padding; the column span is clamped), so a merged tile is drawn pixel
for pixel as in its profile. A row block of the target that follows its rows moves below the added
tiles, because it has to stay the lowest tile of its columns. Roles and semantic keys of a starter
nobody opened bind to this PC's sources first, a flow design is laid out with the renderer's
measurements, and a merge the design cannot hold (64 tiles, 4096 px) is refused with its reason.

"Fit canvas to content" sits below both sizes of the canvas, the height and the width, not between
them, and fits both as one edit (`OnFitCanvas`): the height to the lowest tile plus two grid cells, as
before, and the width to the rightmost tile. The width lands on the next grid line, is at least 220
and never grows (a 523 px canvas whose tiles end there stays 523); tiles keep their places, so empty
space left of or above them stays. A full-width design then stretches by the screen width over the
fitted width. The prebuilt Controls must contain these changes: `CapFrameX.View`
calls `MergeDesign`, `SelectedElements` and `OsdLocalization.ValueLabel`. Tests:
`OverlaySelectionAndMergeTest`, `OverlayDesignerProfileHostTest` (`TheMergeDialog…`, `MergingAProfile…`,
`AMergeTheDesignCannotHold…`).

## Snapping and alignment guides

Until 2026-12-05 a dragged tile snapped to the grid only, so tiles whose edges are on no grid line had
to be aligned by typing coordinates (a user's report on X the same day). A moved tile now snaps to the
other tiles of its level before the grid rounds it (`OsdTileSnapping`, OSD Controls, pure): with its
edges to their edges, with its centre to their centres, to the edges and the centre of the canvas, at
the design's gap beside a neighbour of its row or column, and at the distance two neighbours already
keep (continued behind them or centred between them). A resized tile snaps with the moved edge and to
the width or height of another tile. The nearest match within 6 preview pixels wins, at any zoom of
the preview; an axis the pointer did not move on keeps its coordinate, and a match that would leave
the canvas does not count. Lines over the preview show what the tile aligns with (`OsdSnapGuideLayer`,
`Guides`): a dashed line from the first to the last tile on it, and a mark with end ticks for every
distance or size that equals another. The drop lands where the outline was, because the outline and
the drop ask the same method (`SnappedCanvasCandidate`).

"Snap to tiles" on the Layout tab (on by default) switches it off for the editor session; it is not
saved in the design, unlike "Snap to grid", so no design changes and the MCP tile document does not
know it. Alt held during a drag or resize places freely by the grid. The original of a copy
(Ctrl + drag) is a target, so a copy lines up with it; a moved tile is not its own. The arrow keys
move the selected tiles of a canvas by one design unit, with Shift by one grid cell, while the preview
has the keyboard focus, and a series of presses is one undo step. The prebuilt Controls must contain
this change. Tests: `OverlayTileSnappingTest`; OSD: the editor demo's `--verify`
(`SnappingVerification`), whose older gesture checks pass with the magnet on.

## Group readings and member labels

A group tile keeps the readings it was bound to. The group of a design made for another CPU (the
P-cores of the Panther Lake starter on a Raptor Lake PC, the same report) showed its members as
unavailable, Refresh found nothing to add, and only the design file or MCP could change it; the
members' labels ("P C1 T1") could not be renamed in the editor either. The inspector's "Choose
members" now has both:

- **Readings of this PC.** A picker of every source group of this PC and of each core type of a group
  that has several ("… · P cores"). Choosing one replaces the members
  (`OsdDesignDocument.ReplaceGroupReadings`): the key takes the core type (`device|family|unit|P`), so
  a later Refresh adds that type only; display, colors and width stay. Numbered members stay numbered
  (1 … n), others get the labels of a new group. A bar group with a bar width keeps its rows while its
  cells stay wide enough for their captions and wraps into more rows otherwise (sixteen P-core threads
  in the 120 px tile of four: four rows of four), and the tile grows and moves the tiles below it. A
  refused change leaves the design as it was. Refresh on such a group says where the picker is.
- **Member labels.** The pencil beside a member selects it for the one label field below the list,
  which names the reading it renames; "Number 1, 2, 3 …" labels the shown members in the order the
  group shows them, "Default labels" gives every member the short name of its reading again. The label
  field is a draft like every text of the inspector and follows its member through an undo.

The Panther Lake starter itself stays bound to its CPU; the FUSION and BLUELINE starters bind any CPU
of their family through roles. The prebuilt Controls must contain this change. Tests:
`OverlayGroupReadingsTest`; OSD: the editor demo's `--verify` (`SnappingVerification`).

## Overlay editor section headers

MDIX indents every expander header by 24 px (`ExpanderAssist.HorizontalHeaderPadding`, default
`24,12,24,12`). The property is inherited, so `OverlayDesignerControl.xaml` sets `0,12,0,12` once
on the `OsdEditorControl`: every section header of the editor starts where its fields start and
keeps its chevron at the right edge, like the combo boxes. The OSD Controls stay free of MDIX; do
not align these headers with margins. Test: `InspectorSectionHeadersStartWhereTheFieldsStart`.

## Overlay editor slider halos

MDIX draws a halo around a slider's thumb while the pointer is over it or it has the focus: 48 px
around the 18 px thumb, so 15 px past either end of the slider. A scroll area cuts off what leaves it,
and the inspector's ended 6 px right of its fields and at their left edge: at 100 % tile opacity the
halo had a flat right side, at a minimum a flat left one. Every inspector tab's `ScrollViewer` now
reaches the card's edges (margin -12 against the card's padding of 12) and its content keeps 15 px
beside the fields (`OsdEditorControl.xaml`). The fields keep their width and move 3 px to the right;
the scroll bar sits at the card's edge. Do not inset the sliders instead: their tracks end where the
fields end. Keep the three numbers in step when the card's padding or the theme's halo changes. Test:
`OverlayInspectorSliderTest`, which moves every slider of the inspector to both ends in the app's theme.
