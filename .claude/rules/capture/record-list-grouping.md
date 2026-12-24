---
paths:
  - "source/**/RecordGroups*.cs"
  - "source/**/RecordListCollectionView.cs"
  - "source/**/MultiSelectionDataGrid*.cs"
  - "source/**/ControlView.xaml*"
---

# Record list grouped by game

`RecordListGroupByGame` (off by default, column options of the record list) groups the list by game
name. `RecordGroups` is the converter of the group description and gives every game one `RecordGroup`,
so the headers bind to `Name.IsExpanded` and the state survives sorting, another folder and a restart
(`RecordListCollapsedGames`). A search starts with every group expanded; what is collapsed during it
is not saved.

- **Selection.** Deleting, moving and aggregating act on the selected records, so none may be selected
  in a collapsed group. Collapsing deselects them, select all and ranges leave them out. A single
  record selected from elsewhere, renamed or found by a search expands its group instead.
- **Edits.** A grouped `ListCollectionView` ends every edit by removing and adding the item, which
  deselects it and unloads the session. `RecordListCollectionView` reports a reset instead.
- **Regrouping.** The view neither moves a renamed record nor lifts the group of a new capture, so the
  code-behind refreshes it (`RequestRegrouping`, once per batch, after a running edit). Live grouping
  is no option: it removes and adds the record as well.
- **Cells.** `DataGrid` keeps selected cells, which copying reads, next to the selected items. A batch
  (`BeginUpdateSelectedItems`) does not update the cells of rows outside the viewport, so hidden
  records are deselected one by one. Only a grid in a shown window updates them at all; unit tests do
  not see this.

Tests: `RecordGroupsTest`, `MultiSelectionDataGridTest`, `ControlViewModelRecordListTest`,
`ControlViewModelRecordEditTest`.
