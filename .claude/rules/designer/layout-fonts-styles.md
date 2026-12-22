---
paths:
  - "source/**/OverlayRuntimeDesign.cs"
  - "source/**/OverlayFontFamilyTest.cs"
  - "source/**/OverlayDesignerFontTest.cs"
  - "source/**/OverlayTileStyleTest.cs"
  - "overlay-templates/Performance-Strip.json"
---

# Tile designs: layout, fonts and styles

## Full-width designs

A design with the top-level `"fullWidth": true` (`OsdDesignDocument.FullWidth`, the editor's Layout tab
"Span the full screen width", the MCP tile document's `fullWidth`) spans the target between the left
and right margin in every CapFrameX renderer: the native core arranges the scene at target width − 2 ×
margin and its canvases scale the x and the width of every tile by that over the design width, heights
and everything inside a tile keep their size (a chart gets longer, a right-aligned value moves with its
tile edge, a grid spreads its columns). Full width only stretches: a target narrower than the design at
the current zoom builds the whole design smaller, in whole percent, until it fits (at least 0.25 of its
own size), and stretches it by the rest. Until 2026-11-04 the tiles narrowed instead and cut off the
values that filled them: the Performance Strip at zoom 1.5 in a 1968 px wide window showed its current
frame rate without the first digit. Every anchor then places the panel at the left margin, so the
anchor only chooses the top or the bottom edge, unless the design names its own: `"edge": "top"` or
`"bottom"` (`OsdDesignDocument.Edge`, "Edge" below the full-width switch, MCP `edge`; "anchor", the
default, is not exported) wins over the anchored corner in every placement path (`Scene::placementAnchor`).
The orbit offsets stay distances from the edge the panel sits at. The target is the same as for
resolution-relative sizing, which still sets the zoom first; a new target width or margin (also a pixel
orbit step) rebuilds the scene. The renderers read both fields themselves, so CapFrameX passes them
through `TemplateJson` and needs no channel. The editor, its preview and the MCP render show the design
at its own width. RTSS is not affected. The prebuilt core, hooks, Vulkan layers and Controls must
contain this change: a Controls build without it rejects such designs, older renderers draw them at
their own width and the anchored corner. Example: the "Performance Strip" starter
(`overlay-templates/Performance-Strip.json`, catalog version 30, edge bottom), a frame time chart at the
left, average, 1% low and current FPS at the right and, across the whole width below them, the counted
frame rate (`framespersecond`), both charts with grid lines; authored at 1280 × scale 1.5 = 1920 px.
Catalog version 34 (2026-11-20) darkened both plots (`#000000CC` instead of `#00000059`) and drew their
outlines and grid lines in opaque white at 1.5 design units, two pixels at 1080p and 100 % (see "Counted
frame rates and grid lines" in `.claude/rules/designer/charts.md`): the one-pixel lines were hard to see over bright scenes. It replaces
unmodified version-30 copies. Catalog version 35 (2026-11-21) took over the maintainer's own setup: both
charts draw their lines in green (`#00FF40FF`) and with a graph line width of their own, the frame times
1 and the counted frame rate 2 design units (1.5 and 3 px at 1080p). Copied from the saved profile, whose
values the editor had bound to this PC (`metric/OnlineAverage`, unit "FPS"), so they were mapped back to
the semantic keys `fps`, `fps1pctLow` and `fpsCurrent` with an empty unit. It replaces unmodified
version-30 and version-34 copies.
Its values carry the unit the binder adds ("FPS"), and a menu shows four-digit frame rates: more than
a tile may hold. Since 2026-11-06 a value wider than its tile shrinks with its unit until it fits, in
every design and every CapFrameX renderer, instead of being clipped (OSD repo CLAUDE.md, "Values wider
than their tile"); before, the strip read "|49.2 FPS" in Crysis Remastered.
Tests: OSD `design_test` (`fullWidthTests`, `countedFramerateTests`, `metricFitTests`), `PerformanceStripSpansTheScreenWidth`,
`FullWidthIsADocumentFieldTheRendererReads`.

## Overlay fonts

Two sources, RTSS untouched. A tile design carries one font: the design font
(`OsdDesignDocument.FontFamily`, the editor's Style tab, `fontFamily` in the MCP tile document).
Text tiles have no font of their own; `Validate` rejects a `family` on them (`Editor_TileFontRemoved`),
only an icon names its glyph font. `FromJson` reads designs whose tiles drew fonts of their own as
saved and then gives the design the font most text tiles drew (a tie keeps the design font,
`UnifyTileFonts`); the GREENLINE, ICELINE and Turquoise Reference starters were regenerated so
(catalog version 22).
The classic layout takes `IAppConfiguration.OsdFontFamily` ("Overlay font", Overlay tab, default
Segoe UI, MCP `fontFamily` option); it never overrides a design. `OsdOverlayBridge` forwards it
through `OsdHost.SetFontFamily` (retained across renderer restarts); `HookMetricsPublisher` hands it
to `HookMetricsChannel.Publish`, which sets header bit6 (`FlagFontFamily`) and writes the name as
UTF-8 into the 128-byte field at `OffFontFamily` (0x18000), behind the records, so the version stays
5 and older hooks ignore it. `TruncateUtf8` keeps the name on a character boundary. The prebuilt
Controls must contain this change: a Controls build without it rejects designs whose theme font is
not Segoe UI. Details: the OSD repo's CLAUDE.md.

Every CapFrameX renderer and preview draws text with DirectWrite's natural rendering mode (the
native core's `TextRendering.h`, set in `Renderer::begin()`): outlines stay on the pixel grid
vertically. DirectWrite's own choice for grayscale text antialiased in both directions, which blurred
the horizontal strokes of small text (REDLINE's 7 px captions at design scale 0.65 and zoom 110 %);
edges are about 25 % sharper and text widths are unchanged. OsdDebug.json `"textRendering":
"symmetric"` restores the former look for A/B runs. The prebuilt core, hooks and Vulkan layers must
contain this change (2026-11-13); older ones draw as before. Details: the OSD repo's CLAUDE.md,
"Text rendering".

## Tile styles

Every tile owns its colors; the design shares only `TileOpacity` and the font (the editor's Style
tab). `OsdTileStyle` (OSD Controls) is the one catalog: `PartsOf(tile)` lists the colors a tile
draws as it is set up (a bar: fill, label, value, track; a chart without its badge: line, captions,
area, outline; ...), `Resolve` the color the renderer draws for an unset one (the document's
`Accent`/`TileColor`/`TextColor` are only these defaults and no longer editable), `Set` changes one
color (a group's title keeps its color when the bars change), `CopyToSameKind` and `Reset` back
the Tile style buttons. The inspector's rows (`OsdTileStyleRow`, `TileStyle[field]`) are fixed XAML
rows bound to the catalog, so `DesignTextBindings` sees their text boxes.

Unset colors stay off the scene, so every saved design exports byte for byte as before; the native
widgets gained the keys they need (bar/gauge `labelColor`, `valueColor`, gauge `trackColor`, chart
`labelColor`, `valueColor`, `backgroundColor`, `borderColor`, heatmap `labelColor`), which older
hooks ignore. Designs saved before tile styles may hold label, value and unit colors on kinds that
never drew them (the hardware templates carry them on charts and groups): `MarkUndrawnColors`
reads per tile from the saved scene which colors were drawn, the others stay in the metadata and
off the scene until set (`OsdTileStyle.DrawnColor`), and the MCP tile document leaves them out.
`TileOpacity` (0..1, `editor.tileOpacity`, omitted at 1) scales the alpha of every tile background
at export (`DrawnBackground`); transparent tiles stay transparent. Tests: `OverlayTileStyleTest`.
