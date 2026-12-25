---
paths:
  - "source/CapFrameX.ViewModel/OverlayRows/**"
  - "source/CapFrameX.ViewModel/OverlayViewModel.cs"
  - "source/CapFrameX.ViewModel/OverlayEntryReorder.cs"
  - "source/CapFrameX.View/OverlayView.xaml"
  - "source/CapFrameX.View/Controls/OverlayRowEditorControl.xaml*"
  - "source/CapFrameX.View/Controls/OverlayProfileBar.xaml*"
  - "source/CapFrameX.View/Controls/NameWithUnitPanel.cs"
  - "source/CapFrameX.View/Styles/CxOverlayRows.xaml"
  - "source/CapFrameX.MVVM/Converter/ReadableColorConverter.cs"
  - "source/CapFrameX.Test/ViewModel/OverlayRows/**"
  - "source/CapFrameX.Test/View/OverlayRowListTest.cs"
  - "source/CapFrameX.Test/ViewModel/OverlayViewModelSaveButtonTest.cs"
---

# Row overlay page

Since 2026-12-25 the page shows the rows of the overlay instead of all entries of the profile: on the left
"In overlay", on the right the selected row or the catalog "Add values". Profiles, renderers and MCP know
nothing of it. A row exists only as entries with one `GroupName` in the order of the list, an empty line
only as `GroupSeparators` of the row below.

## Parts

- `OverlayRow` reads the rows from the entries, `OverlayRowOperations` edits them (pure functions: they
  change properties and return the new order), `OverlayProfileHistory` holds undo and redo. An edit works
  on the lines as the page shows them, rows and empty lines (`GetLines`): it takes some out, puts them in
  elsewhere and stores the result (`SetLines`, `Place`).
- `OverlayRowSelection` holds the selected rows. The `ListBox` selects nothing itself: with its own
  multiple selection, gong handles the mouse press on a selected row, and a value in it could no longer be
  dragged.
- `OverlayRowEditor` (`OverlayViewModel.RowEditor`) is what the page binds to. It watches the entries and
  the collection, so an edit from MCP, a template or a profile switch appears without a call. Entries
  report from any thread; many reports lead to one refresh on the dispatcher. Every edit of its own runs
  through `Edit`, which makes it one undo step.
- `OverlayValueCatalog` lists every value by category, shown or not. Its families ("Add all", "Remove
  all") are the ten groups of the former "Group control". The search takes every word on its own and in any
  order. It also looks at the unit, the category and the sensor type, which is the second to last part of the
  identifier, in English and in the languages of the interface and the overlay ("cpu temp", "gpu takt").
  A search without a result says so in a live region, which needs its event raised (code-behind).
- `OverlayProfileBar` stands beside the tabs (`TabHeaderPanel.Trailing`), also on the OSD options, since
  "Small units" changes the profile, too. It is hidden while a tile overlay is active.

## Rules of the rows

- Rows merge as in the CapFrameX renderers: by the exact group name, an empty one never, one of spaces
  does. A row without a label therefore gets a free name of spaces, also with a single value: RTSS draws
  all entries with an empty name in one line.
- RTSS merges by the formatted name, color and size included. A value that joins a row takes over
  `GroupColor` and `GroupFontSize`, and the page sets both for the whole row; otherwise RTSS draws two rows.
- The number of empty lines belongs to the group name: loading a profile gives every entry of a group the
  largest one, hidden entries included. `SetEmptyLines` writes all of them. Entries with an empty name, as
  in older profiles, keep a number each.
- Empty lines are fixed lines (owner, 2026-12-25: "bleiben alle Leerzeilen erhalten", none is added).
  Only the user adds or removes them: with the arrows, on the clicked row, or with the x of the empty line.
  An empty line cannot be selected; a click on it clears the selection, so that Delete never goes on with a
  row selected before. A row that moves away or is removed leaves its
  empty lines to the next row, which adds them to its own; it arrives without any, and the place of the
  drop decides which ones are above it there. The number changes in one case: no row is left to store the
  ones below the last row.
- Empty lines above the first row stay, too, when a row moves away from there. The CapFrameX renderers do
  not draw them, RTSS does. The arrow that adds one is disabled on the first row.
- A block is the rows between two empty lines. Dragged by its handle between two blocks, the blocks change
  places and the gaps keep their order (`MoveBlock`); as single rows it would stick to its new neighbour.
  Inside another block its rows join that one, by the rule of the rows. Dragging selected rows, even all
  of a block, always follows the rule of the rows: the handle that is grabbed decides.
- A value or a single row joins the row it is dropped on. Several rows and blocks only go between rows.
- "Move up" and "Move down" (menu of a row, Alt and the arrow keys) pass one line of the list at a time, an
  empty line like a row; they are `MoveRows`, with the rules of a drop at that place. "Join with row above"
  is the drop onto the next row above, behind its last value.
- An entry is in the overlay with `ShowOnOverlay` or with a graph alone (classic-rows.md). Removing it
  switches both off.
- Hidden entries keep their place in the list, so a value added again appears near its neighbours. It
  joins the row of its stored group name, or becomes a row without empty lines.
- Delete removes what is blue in the list. The right side needs a value as soon as one row is selected
  (`IsSelected`), but in the list a value is blue only after the user clicked, dropped or added that value
  itself (`IsPicked`): Delete then removes it alone and picks its neighbour. After a click on the name, with
  the keys or with several rows, no value is blue and Delete removes the rows.
- The run history draws one row per run with labels of its own. It never shares a row and has no format.
- An entry the current renderer does not provide (`IsEntryEnabled` false) stays in the list, dimmed.

## Pitfalls

- The setters of `OverlayEntryWrapper` clear a pending `FormatChanged` when the value stays the same, so
  the operations write differing values only.
- A profile file can hold the same identifier twice, so neither the catalog nor a snapshot may use it alone
  as the key: the catalog takes the entry, `OverlayProfileSnapshot` numbers the occurrences.
- `MoveEntry` of the provider tells nobody. A client other than the page calls `PublishEntryOrder`
  afterwards (`cfx_set_overlay_entry` does); until 2026-12-25 an entry moved through MCP kept its old
  place on the page.
- gong-wpf-dragdrop 4 reports `RelativeInsertPosition.TargetItemCenter` for tree view items only. The drop
  handler reads the zone from the position of the mouse: a quarter of the height at both edges drops
  between rows, the middle joins the row. Tests with a mocked `InsertPosition` do not notice.
- The profile bar stands beside the tabs (`TabHeaderPanel.Trailing`), where WPF reports nothing to screen
  readers. `TrailingTabControl` does; it needs its style by name, as an implicit one is for `TabControl` only.
  List items get their name for screen readers from `ToString`.
- The entries do not report new readings. The control reads them once a second while it is visible. The
  reading in a value of the list stands to the right in a room for its usual digits (`ReservedText`: three,
  four for MHz, RPM, MB and MT/s, two for V, and those behind the point), which only grows. Otherwise every
  change from 99 to 100 would move the values behind it.
- A list that is too narrow shortens the names of its values, but keeps the units (`NameWithUnitPanel`): "CPU
  Package (W)" and "CPU Package (°C)" both read "CPU Package…" in the smallest window until 2026-12-25. Only when
  less than a letter would be left of the name, the unit goes instead. The tool tip has the full text.
- What the page shows comes from the drawn entries (`IOverlayService.CurrentOverlayEntries`), not from those
  of the profile. For the CapFrameX renderers `PresentMonOverlayMetrics` writes frame rate, frame time,
  display time and the name behind `<APP>` into copies only; the entries of the profile hold the values of
  RTSS, which are 0 without it. The field "Name" keeps `<APP>` and a hint below it says what it becomes.
  The drawn entries have the order of the profile; that tells two entries with the same identifier apart.
- Of the texts only the system infos (CPU, GPU, RAM, mainboard, OS, driver) stand behind their name. The
  others, such as the capture status, are sentences that change and would move the values behind them.
- Overlay colors are made for a dark panel. `ReadableColorConverter` moves names and values towards black
  or white until they reach 3:1 on the page; the swatches show the real color.
- Undo merges only the reports of a color picker into one step. Two clicks on an arrow are two steps.
- Undo and redo back to what the profile file holds leave nothing to save (`OnUndoOrRedo`): the page
  remembers the state at a load and at its own saves. After a save by another client
  (`IOverlayEntryProvider.StorageRevision` moved on) the changes stay marked, as the page does not know
  that file. A setting of an entry that is added to the profile file belongs into `OverlayEntryState`, or
  undo and this comparison miss it.

- The names of values wrap on the right side instead of ending in an ellipsis: those of drives and of the GPU
  memory differ at the end only. The rows on the left keep their height and show the full name as tool tip.
- `CXColorPicker` is unknown to screen readers. Its button takes the name from the tool tip of the picker
  (`OverlayRowSwatch`), so a swatch needs a tool tip that says what it colors.

## Several selected rows

Ctrl and Shift select as in the file lists of Windows, rows that are apart included; empty lines do not
count. A press on a selected row takes effect when the button comes up, so the selection can be dragged.
The x of a selected row and Delete remove all of them. On the right they share name color, value color,
both sizes and "Small unit"; a setting that differs shows as "mixed", and an edit writes only the touched
one. Name and limits need a single row, as limits depend on the reading.

## Saving and switching profiles

One dialog (`EProfileDialog`) asks before a switch and before "Save copy to" replaces another profile, and
says when a profile was not saved; the changes then stay on the page. The fields write when they lose the
focus, so "Save" is enabled while one is being changed (`IsEditingField`): the click writes the field first.

`SelectProfileCommand` (the buttons 1, 2, 3) asks before it drops unsaved changes: save, discard or
cancel. `ConfigSwitchCommand`, which the hotkey "Switch config" uses, never asks, because nobody could
answer in a game; unsaved changes are lost there as before, and an open question closes. Loading a
profile clears undo and redo.

## Menus and popups

They use `CxContextMenu` and `CxFloatingSurface` (`Styles/CxMenus.xaml`) with the colors `Cx.Brush.Floating.*`
(`ColorbarView.BrandPalette`). MDIX draws a menu in the color of the cards and without a line, so in the dark
theme it cannot be told from the page. The two menus of the profile bar end with their button
(`OverlayProfileBar.PlaceMenu`), since they would leave the window otherwise. An opened submenu needs
`OnSubmenuItemLoaded`: MDIX moves it up by a fixed 16 px. Photos of the window alone do not show it.

## Checking the page

It renders without the app: a temporary `[STATestClass]` test creates an `Application` with the
dictionaries of `App.xaml`, calls `ColorbarView.ModifyTheme` by reflection, registers the view model with
`ViewModelLocationProvider`, sets a `DispatcherSynchronizationContext` (Prism's commands capture it) and
shows `OverlayView` in a window outside the screen. 875x561 is the data region of a 1080p display at
150 %, 800x549 that of the smallest window. The list shows 16 lines in the first.
Dragging can be tested there with the handlers of the library: raise `Mouse.PreviewMouseDownEvent` and
`Mouse.MouseDownEvent` on an element, take the `IDragInfo` from the static field of gong's `DragDrop`, call
the drag handler, and raise the drag events with a `DragEventArgs` made by reflection. Only the modal loop
of Windows is missing.

What the mouse does with a row stands beside "Add value", in two lines. All of it in one line, or in the
header beside the summary, does not fit the smallest window; `OverlayRowListTest` lays it out there in every
language.

Tests: `OverlayRowOperationsTest`, `OverlayProfileHistoryTest`, `OverlayRowEditorTest`, `OverlayValueCatalogTest`,
`OverlayRowListTest` (mouse and keys on the control, in a window that is never shown),
`OverlayViewModelSaveButtonTest` (profile switch, saving and loading, order from another client),
`ReadableColorConverterTest`, `OverlayRowEditorControlTest` (the control itself, right side).
