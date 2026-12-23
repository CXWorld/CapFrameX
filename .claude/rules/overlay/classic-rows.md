---
paths:
  - "source/**/ClassicTextStyle*.cs"
  - "source/**/OverlayTextStyleTest.cs"
  - "source/**/OverlayUnitSuperscriptTest.cs"
  - "source/**/OverlayViewModelTextStyleTest.cs"
  - "source/**/OverlayEntryAdapter*.cs"
  - "source/**/OverlayClassicPreviewFeed*.cs"
  - "source/**/OsdOverlayBridge*.cs"
  - "source/**/HookMetricsChannel*.cs"
  - "source/**/OsdOptionsTools*.cs"
  - "source/**/OverlayConfigTools.cs"
  - "source/**/IOverlayEntry.cs"
  - "source/**/OverlayEntryWrapper.cs"
  - "source/**/RtssEntrySelectionTest.cs"
---

# Classic rows: RTSS parity

Issues 501 and 478 (2026-12): a row profile made for RTSS looks the same in the CapFrameX renderers.
The drawing is native (OSD repo CLAUDE.md, "Classic rows: RTSS parity (2026-12)"); CapFrameX adds the
settings and passes them on.

- **An empty group name shows no label**, as in RTSS, nor does one of spaces, which still merges its
  entries into one row while entries with an empty name keep rows of their own. Before, the core put the entry's description
  there. A panel whose rows all lack a label starts the values at its inner edge; mixed rows keep the
  shared value column. Nothing changes in CapFrameX: the group reaches the core empty. This also holds
  for the classic-row blocks of designs (the Hybrid starters) and the designer preview, because it is
  what the row profile means, not its style.
- **A graph without its row**: "OSD" unchecked and "Graph" checked, as RTSS shows it
  (`OverlayService.SelectRtssEntries`: `ShowOnOverlay || ShowGraph`). `OverlayEntryAdapter.IsGraphOnly`
  (enabled, `ShowGraph` and `ShowGraphIsEnabled`, so a graph saved for an entry that cannot draw one
  leaves nothing) passes it as `OsdEntry.GraphOnly`, the native `show_graph` 2; the hook channel writes
  `RShowGraph` 2. `OsdOverlayBridge.GetFrameFeedRequirements` subscribes to frames for it. Like the
  empty group, it reaches design blocks and the designer preview (`OverlayClassicPreviewFeed`).
- **Small unit, per entry** (`IOverlayEntry.UnitSuperscript`, "Small unit" in the Format options card
  of Overlay items; MCP `cfx_set_overlay_entry` `unitSuperscript`): checked, the CapFrameX renderers
  draw the unit at half the value size and raised; unchecked, at the value size on the baseline. New
  entries and profiles saved without the field read unchecked, so each renderer keeps the look it had:
  RTSS always draws the unit at half the value size (its size tag, as before), the CapFrameX renderers
  at the value size unless it is checked. The hook-free window takes it through `OsdEntry.UnitRaised`,
  the hook and the layer through the unit-style array below. It belongs
  to the value's format, so "Apply to multiple entries" → Format copies it (`CopyValueFormat`,
  `CopyFormatting`); the group-only `SetFormatForAllGroups` does not. In the CapFrameX renderers the
  top of a raised unit's capitals meets the top of the digits, and every unit of a column starts after
  the same gap: a whole space while the column has a baseline unit, as in 1.9.3, half of one when all
  its units are raised (OSD repo CLAUDE.md).
  "Small units" in the OSD options (`OverlayViewModel.SmallUnits`) shows and sets the choice of every
  entry of the profile at once: indeterminate while they differ, and a click then checks all. It stores
  nothing of its own; the profile is saved as after any other edit.
- **Weights**: group names are regular and all values semi-bold, text values such as the upscaler version
  included (issue 517; up to 1.9.3 those had the weight of the names). "Bold text" makes everything bold.
- **Graphs without a frame** (OSD options, `OsdFramelessGraphs`, default off; MCP `framelessGraphs`): the
  classic graphs lose background, border and inner margin, so they start and end where the rows do; the
  captions stay. It travels as bit3 (8) of the text style's flags, which cores and hooks from before ignore.
- **Bold text and the text outline** (Overlay tab, OSD options, below "Overlay font"; MCP
  `cfx_set_osd_options` `boldText`, `textOutline`, `textOutlineColor`, `textOutlineWidth`):
  `OsdBoldText` (default off; every text bold, the columns measured with it), `OsdTextOutline` (default
  off), `OsdTextOutlineColor` (`AARRGGBB` without '#', default `FF000000`; the UI picker shows only 8
  digits, so MCP stores 6 as `FF` + `RRGGBB`) and `OsdTextOutlineWidth` (physical pixels, default 1,
  limited to 1..2 where it is used, never zoomed). `ClassicTextStyle.From` turns them into the native
  `OsdTextStyle`; an invalid color is opaque black. The outline is always opaque, whatever alpha the
  setting holds: a translucent outline costs the core one Direct2D layer per text and frame, in the
  game too, and RTSS's outline is opaque. The text's own alpha still fades it. Without the outline
  nothing extra is drawn. At width 2 a raised unit is outlined 1 px wide: 2 px on half-size text blurs
  it into a blob (the core does it; the setting is unchanged). Bold and the outline apply to the
  classic layout of the CapFrameX renderers only; a design keeps its own style, as with the overlay
  font, and RTSS uses its own settings.

The hook-free window takes the style through `OsdHost.SetTextStyle` at start and whenever one of the
four settings changes (`ClassicTextStyle.SettingKeys`; retained across renderer restarts), and the entries
through `cfx_osd_update_entries_v3`, falling back to v2 (units on the baseline) on a core without it. The
hook and the Vulkan layer take both with every publication: `HookMetricsChannel.Publish` sets header bit7
(`FlagTextStyle`, 128) and writes 16 bytes at `OffTextStyle` (0x18080, behind the font field): `u32 flags`
(bit0 bold, bit1 outline, bit2 `TextStyleUnitStyles`: the array follows, bit3 graphs without a frame), `u32 outlineRgba`,
`i32 outlinePx`, `u32 0`, then 256 bytes at `OffUnitStyles` (0x18090), one per record index with bit0 =
raised, inside the same sequence window. The version stays 5.

Compatibility: a hook, layer or core from before this change ignores bit7 and reads `show_graph` 2 as
1, so a graph-only entry shows its row again, units stay on the baseline at the value size without
outline or bold, and an empty group still shows the description. A CapFrameX from before with a new
core never sends 2, bit7 or v3 entries, so its units stay on the baseline, but an empty group has no
label. In an installation both ship together; the mix occurs with hooks still resident in a running
game. The Vulkan layer changed in the release whose layer is version 3 (see "Vulkan titles" in `.claude/rules/overlay/vulkan-layer.md`), so
shipped in 1.9.4 it needs no further raise of `implementation_version`; a later release raises it. The
installed layers must be replaced before a Vulkan game shows the style.

The pull request carries the prebuilt DLLs of `external/CapFrameX.OSD-prebuilt` built from the OSD
branch by its README's process (unsigned development binaries, recorded there with the OSD commit and
hashes), so CapFrameX builds without the private repo; Dev signs them at the release. Tests:
`ClassicTextStyleTest`, `OverlayTextStyleTest`, `OverlayUnitSuperscriptTest`, `OverlayEntryAdapterTest`
(`ToOsdEntries_Graph*`, `ToOsdEntries_PassesTheUnitStyleOfTheEntry`), `OsdOverlayBridgeGraphFeedTest`,
`OverlayClassicPreviewFeedTest` (`PreviewKeepsAGraphOnlyEntryGraphOnly`), `HookMetricsChannelTest`
(`Publish_TextStyle_*`, `Publish_UnitStyles_*`, `Publish_GraphOnlyEntry_*`), `HookMetricsPublisherTest`
(`EveryTickPublishesTheClassicTextStyleOfTheSettings`), `OverlayViewModelTextStyleTest`,
`OsdOptionsToolsTest` (`SetOsdOptions_*TextOutline*`, `*TextStyle*`, `SetOverlayEntry_UnitSuperscript*`).
