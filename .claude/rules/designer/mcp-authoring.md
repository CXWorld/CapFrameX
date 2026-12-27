---
paths:
  - "source/CapFrameX.View/OverlayDesignAuthoring/**"
  - "source/CapFrameX.Mcp/**"
  - "source/CapFrameX.Test/Mcp/**"
  - "source/**/IOverlayDesignAuthoringService.cs"
  - "source/**/OverlayDesignAuthoringServiceTest.cs"
  - "source/**/OverlayTileDocumentTest.cs"
---

# Tile profile authoring over MCP

`TileProfileTools` (`CapFrameX.Mcp`, the `cfx_*_tile_*` tools) lets MCP clients create, edit, render
and activate tile overlay profiles. The tools only shape arguments and results; the work happens in
`IOverlayDesignAuthoringService` (`CapFrameX.Contracts/Overlay`), implemented by
`OverlayDesignAuthoringService` in `CapFrameX.View/OverlayDesignAuthoring` because it needs the OSD
Controls assembly. Clients exchange the **tile document** of `OverlayTileDocument`: the editor's
document settings plus its tile model exactly as `OsdDesignDocument` stores it in each widget's
`editor` metadata. Building one runs `OsdDesignDocument.Validate`, and the store canonicalizes with
`OsdDesignDocument.FromJson(json).ToJson()` like the editor, so every profile written over MCP opens in
the editor unchanged. `OverlayTileDocumentTest` round-trips every starter profile and gallery template
through the tile document; keep it passing. Defaults for omitted fields may only touch fields the
editor always serializes; defaulting an optional (`WhenWritingNull`) field would change designs on
unrelated edits.

- **UI thread**: every operation runs on the app dispatcher, which owns the designer window and the
  native bitmap preview (`OverlayDesignPreviewRenderer`, the editor's renderer).
- **Design files** (`cfx_import_tile_profile`, `ImportProfileAsync`): the other format, the file the
  designer's Export writes. It goes through `OverlayDesignProfileTransfer.ImportJson`, the editor's
  Import (`OsdDesignDocument.FromJson`, which accepts only exactly what the editor exports, then
  `OverlayDesignImportMapper` unless `adaptToThisMachine` is false), into a new profile (the file's
  name unless one is given) or a saved one (`replaceProfile`, which keeps id and name). The result
  carries `OverlayDesignImportSummary`: generic or mapped, the devices and the unresolved readings,
  which the designer's dialog lists. Without the telemetry catalog the design is kept as it came, as
  in the designer. The file is compared exactly, so the MCP module reads requests and JSON sent as text
  with `DateParseHandling.None` (`McpModule.RequestSettings`, `McpToolRegistry.ParseVerbatim`): until
  2026-12-15 a string that looked like a date became a `DateTime` and came back in another format, in
  every tool argument. Tests: `OverlayDesignAuthoringServiceTest` (`DesignFiles…`, `OnlyWhole…`,
  `SensorsOfAnotherMachine…`), `TileProfileToolsTest`, `TileProfileMcpEndpointTest`.
- **Editor guard**: unsaved changes or a pending prompt in the open designer refuse every library
  write (the store's stale-writer check would otherwise fail the user's next save). After a write the
  designer reloads on the changed profile (`OverlayDesignerControl.ReloadLibraryAsync`, a no-op while
  it has edits), and `IOverlayDesignService.RefreshProfiles` lets an active design update on screen.
  It parses the library (13 MB with every starter) only when the hash of the file changed: the Overlay
  page calls it on every visit, which took about 0.8 s until 2026-12-24.
- **Binding**: semantic keys and template roles bind to this machine's sources through
  `BindPresetSources`, as when the editor applies a template; `groupKey` set to an
  `OsdSourceGroup` key fills a group's members, and a key that ends in a CPU core type
  (`device|family|unit|P`, as the editor's reading picker stores it) takes the members of that type
  alone. The source catalog names a reading's `coreType` and a family's `coreTypes` (only when it has
  several, as the picker). Omitted canvas frames are laid out by column. A column's width is rounded
  down to a thousandth (`NaturalWidth`): rounded up, three columns of 154.667 and their gaps were
  0.001 wider than a canvas of 480 with a gap of 8, and nothing was placed in the last column (until
  2026-12-12; `EveryColumnIsUsedWhenAColumnIsNoRoundNumberOfUnitsWide`).
- **Edit operations** (`OverlayTileDocument.ApplyOperations`, names in `OperationNames`): `setDocument`,
  `addTile`, `updateTile`, `removeTile`, `moveTile`, `duplicateTile` and `resetColors` change the tile
  document's JSON. The editor's commands run on its model (`ModelOperations`, since 2026-12-12): the
  document as it stands becomes an `OsdDesignDocument` (`FromJson`: laid out, bound, validated, so the
  design has to be valid at that point), the model method runs, and `ToJson` makes it the document
  again. They are `placeIntoContainer` (`GroupIntoContainer`), `trimContainer`, `resizeContainer` (one
  side given takes the other along, as a typed size in the editor), `mergeProfile` (`Merge`; the other
  profile comes from `OverlayTileEditContext.LoadProfile`, bound and measured as `MergeDesign` does),
  `addPreset` (`stutterCharts`, `cfxBanner`, `cfxLogo`; the Ryzen badges are internal to the Controls),
  `copyStyle`, `setGroupReadings` (`ReplaceGroupReadings`), `numberGroupMembers`,
  `resetGroupMemberLabels`, `fitGroupToContent`, `setBarOrientation` and `enableCanvas`
  (`EnableMeasuredCanvas`, the editor's measured conversion, which creating from a template uses too).
  Two deliberate differences from the editor: a locked tile is no obstacle, as for every MCP edit, and
  `setBarOrientation` lets a top-level canvas grow first, because a canvas fitted to its tiles would
  cut the turned bar short. A new operation needs its name in `OperationNames`, in the schema and the
  description of `cfx_edit_tile_profile` and a `- name:` entry in the guide; `TileProfileToolsTest` and
  `OverlayTileDocumentTest` compare all four. Not covered: import and export of design files, images
  from a file path or an SVG, undo, and aligning or distributing tiles.
- **Guide**: `cfx_get_tile_design_guide` returns `OverlayTileDesignGuide`. Update it when the
  Controls assembly adds widget kinds, fields or ranges; the field list at its end is generated.
- **Live previews** (`CaptureMetricsAsync`) take the second snapshot from after the request, up to about 2 s
  at the default refresh period. The stream repeats its last snapshot, which has no value for a reading
  nobody needed until then, and the first poll reports load and power since the one before.
  The PmcReader plugin polls for itself, so with it both snapshots can hold the same sensor poll.
- **MCP infrastructure**: a tool may return `McpToolResult` for several content blocks (the render
  tool sends an image plus text); `McpParameterSchemaAttribute` replaces a parameter's generated
  schema; `JObject`/`JArray` parameters also accept their JSON as a string.
- **`ReadOnly`** of `McpServerTool` becomes `readOnlyHint` in the tool list. A client may call such a tool
  without asking the user, so set it only on tools that change nothing the user could notice. Reading a
  setting for the first time stores its default, and opening the tile library adds the shipped designs if
  they are missing; both count as reading. Without the mark a tool counts as writing.
  `TheToolListSaysWhichToolsOnlyRead` holds the list of the writing ones: add a new one there.
- **`cfx_start_capture`** with a delay answers while the countdown runs (`countdownRunning`). It used to
  wait for the end of it, so a client that sends one request at a time could not cancel, and `started` was
  true even after a cancelled countdown.
