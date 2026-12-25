---
paths:
  - "source/CapFrameX.ViewModel/OverlayRows/**"
  - "source/CapFrameX.ViewModel/OverlayViewModel.cs"
  - "source/CapFrameX.ViewModel/OverlayEntryReorder.cs"
  - "source/CapFrameX.View/OverlayView.xaml"
  - "source/CapFrameX.View/Controls/OverlayRowEditorControl.xaml*"
  - "source/CapFrameX.View/Controls/OverlayProfileBar.xaml*"
  - "source/CapFrameX.View/Styles/CxOverlayRows.xaml"
  - "source/CapFrameX.MVVM/Converter/ReadableColorConverter.cs"
  - "source/CapFrameX.Test/ViewModel/OverlayRows/**"
  - "source/CapFrameX.Test/ViewModel/OverlayViewModelSaveButtonTest.cs"
---

# Row overlay page

Since 2026-12-25 the page shows the rows of the overlay instead of all entries of the profile: on the left
"In overlay", on the right the selected row or the catalog "Add values". Profiles, renderers and MCP know
nothing of it. A row exists only as entries with one `GroupName` in the order of the list, an empty line
only as `GroupSeparators` of the row below.

## Parts

- `OverlayRow` reads the rows from the entries, `OverlayRowOperations` edits them (pure functions: they
  change properties and return the new order), `OverlayProfileHistory` holds undo and redo.
- `OverlayRowEditor` (`OverlayViewModel.RowEditor`) is what the page binds to. It watches the entries and
  the collection, so an edit from MCP, a template or a profile switch appears without a call. Entries
  report from any thread; many reports lead to one refresh on the dispatcher. Every edit of its own runs
  through `Edit`, which makes it one undo step.
- `OverlayValueCatalog` lists every value by category, shown or not. Its families ("Add all", "Remove
  all") are the ten groups of the former "Group control".
- `OverlayProfileBar` stands beside the tabs (`TabHeaderPanel.Trailing`), also on the OSD options, since
  "Small units" changes the profile, too. It is hidden while a tile overlay is active.

## Rules of the rows

- Rows merge as in the CapFrameX renderers: by the exact group name, an empty one never, one of spaces
  does. A row without a label that gets a second value therefore gets a free name of spaces.
- RTSS merges by the formatted name, color and size included. A value that joins a row takes over
  `GroupColor` and `GroupFontSize`, and the page sets both for the whole row; otherwise RTSS draws two rows.
- The number of empty lines belongs to the group name: loading a profile gives every entry of a group the
  largest one, hidden entries included. `SetEmptyLines` writes all of them.
- Empty lines separate blocks and stay at their place. When the row below moves away or is removed, the
  next row takes them over; where two gaps meet, the larger one counts. No edit leaves empty lines above
  the first row (the CapFrameX renderers ignore them there, RTSS draws them), and the arrow that adds one
  is disabled there. Stored ones are shown and can be removed.
- An entry is in the overlay with `ShowOnOverlay` or with a graph alone (classic-rows.md). Removing it
  switches both off.
- Hidden entries keep their place in the list, so a value added again appears near its neighbours. It
  joins the row of its stored group name, or becomes a row without empty lines.
- The run history draws one row per run with labels of its own. It never shares a row and has no format.
- An entry the current renderer does not provide (`IsEntryEnabled` false) stays in the list, dimmed.

## Pitfalls

- The setters of `OverlayEntryWrapper` clear a pending `FormatChanged` when the value stays the same, so
  the operations write differing values only.
- `MoveEntry` of the provider tells nobody. A client other than the page calls `PublishEntryOrder`
  afterwards (`cfx_set_overlay_entry` does); until 2026-12-25 an entry moved through MCP kept its old
  place on the page.
- gong-wpf-dragdrop 4 reports `RelativeInsertPosition.TargetItemCenter` for tree view items only. The drop
  handler reads the zone from the position of the mouse: a quarter of the height at both edges drops
  between rows, the middle joins the row. Tests with a mocked `InsertPosition` do not notice.
- The entries do not report new readings. The control reads them once a second while it is visible.
- Overlay colors are made for a dark panel. `ReadableColorConverter` moves names and values towards black
  or white until they reach 3:1 on the page; the swatches show the real color.

## Profile switch

`SelectProfileCommand` (the buttons 1, 2, 3) asks before it drops unsaved changes: save, discard or
cancel. `ConfigSwitchCommand`, which the hotkey "Switch config" uses, never asks, because nobody could
answer in a game; unsaved changes are lost there as before. Loading a profile clears undo and redo.

## Checking the page

It renders without the app: a temporary `[STATestClass]` test creates an `Application` with the
dictionaries of `App.xaml`, calls `ColorbarView.ModifyTheme` by reflection, registers the view model with
`ViewModelLocationProvider`, sets a `DispatcherSynchronizationContext` (Prism's commands capture it) and
shows `OverlayView` in a window outside the screen. 875x561 is the data region of a 1080p display at
150 %, 800x549 that of the smallest window. The list shows 16 lines in the first.

Tests: `OverlayRowOperationsTest`, `OverlayProfileHistoryTest`, `OverlayRowEditorTest`,
`OverlayViewModelSaveButtonTest` (profile switch, saving and loading, order from another client),
`ReadableColorConverterTest`.
