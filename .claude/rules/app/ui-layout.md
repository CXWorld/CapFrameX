---
paths:
  - "source/CapFrameX.View/**/*.xaml"
  - "source/CapFrameX.View/Controls/CustomRangeSlider.cs"
  - "source/CapFrameX/**/*.xaml"
  - "source/CapFrameX.MVVM/**/*.xaml"
  - "source/CapFrameX/Shell.xaml.cs"
  - "source/**/ToolBarOverflowPlacement*.cs"
  - "source/**/TrimmedTextToolTip.cs"
  - "source/**/WidthToColumnsConverter*.cs"
  - "source/**/TabHeaderPanel*.cs"
  - "source/**/OsdColumnsPanel*.cs"
  - "source/**/AddValueConverter.cs"
  - "source/**/InvalidText.cs"
  - "source/**/TopLegend*.cs"
  - "source/**/ComboBoxArrow*.cs"
  - "source/**/HelpTextFormatter.cs"
  - "source/CapFrameX/HelpTexts/*.rtf"
  - "source/CapFrameX.Test/View/*.cs"
---

# Page layout and styles

## Smallest supported display: 1920x1080 at 150 %

Every page has to work in the work area of a 1080p display at 150 % scaling: 1280x672 DIP. With
the record list at its default 400, the data region is about 875x570 in a maximized window and
860x560 in a restored one. Until 2026-11-14 the shell's minimum of 1488x768 laid every page out
wider and taller than that screen, cutting off the right edge (settings cog, columns) and the
status bar. The shell's minimum is now 1264x660 (record list 400 + splitter + data region 840 +
frame; at 1224 Capture, which needs 836, had a horizontal scroll bar; at the former height of 600
the Analysis charts had almost no room, and more than 672 does not fit that screen),
`FitRestoreBoundsToWorkArea` (`Shell.xaml.cs`) shrinks a saved or default window size to the work
area of its monitor, and the record list may grow until the data region reaches 840
(`AddValueConverter` offset -861). The pages follow these rules:

- Fixed widths only where their sum fits 840 (Capture: 232 + 232 + 320); otherwise star columns
  with the former width as `MaxWidth`, centred by the panel's `MaxWidth` (Sensor, Cloud).
- The analysis toolbar is a WPF `ToolBar` (`AnalysisToolBar`, one item per switch): it stays one
  line, and whatever does not fit moves from the end into its "⋮" overflow menu, which opens upwards
  (`ToolBarOverflowPlacement.OpensUpward`, `CapFrameX.View/Controls`), since below it would cover the
  status bar and the taskbar. The comparison toolbar and the PMD status bars are `WrapPanel`s in
  `Auto` rows: they take a second line instead of cutting off their last items, in every language.
- Pages made of centred cards (Info, Capture, Aggregation, Sensor, Cloud) begin 16 below the
  navigation bar (`PageTopTest`). On Aggregation the table gives way in a small window, so the
  settings below it stay in view (`TableHeightConverter`).
- A row of tiles wraps into an even layout through `WidthToColumnsConverter`
  (`CapFrameX.MVVM/Converter`), bound to the grid's own `ActualWidth` (Info: GPU tiles 4 → 2x2, the
  security tiles earlier, since label and state stand side by side).
- The row below the range slider of the Analysis page stays on one line: with SYSTEM INFO open (about
  520 left) the two cut buttons drop their labels, since a second line squeezes the chart flat. Check
  such a row with a record loaded; an empty page does not show what the chart loses.
- A line of fixed height that must not wrap (left part of the status bar, PMD hardware names) sits in
  a `Viewbox` with `StretchDirection="DownOnly"`. It shrinks only while it does not fit.
- Popup cards with a label column take `MinWidth` and an `Auto` or star column, not a fixed width.
- Pages taller than 560 scroll (Info, Capture, Cloud, Aggregation, PMD Analysis panel, the OSD options and
  the settings of a row on the Overlay page,
  settings popup pages including Help); the overlay designer window keeps its editor at 1104x760 inside a
  scroll viewer (`OverlayDesignerControl.xaml`), since the OSD editor's own minimum is 1080x560.
- The page buttons of the colour bar are as wide as their labels.
- The cards of the OSD options share the whole width (`OsdColumnsPanel`; `ColumnWidth` is the least width of a
  column). With cards of a fixed width the profile bar above ended far to the right of them.

Check a layout change at this size, maximized, restored and at the minimum of 1264x660, in all six
languages, before it ships: Spanish, German and Russian need the most room. Tests:
`WidthToColumnsConverterTest`, `ToolBarOverflowPlacementTest`, `TabHeaderPanelTest`,
`OsdColumnsPanelTest`.

## Alignment, and how it is tested

- A table header starts at `ColumnHeaderPadding.Left`, a cell at `CellPadding.Left`, or at the
  `Padding` of its own `CellStyle`. Keep the two equal, or the values stand beside their header.
- `CxComboBox` anchors the text to the underline. `ComboBoxArrow.FollowsText` moves the arrow with
  it; Material Design leaves it in the middle of the control, too high in every list taller than its
  text.
- `CxComboBox` also sets `HintAssist.FloatingOffset`: Material Design starts the title of a list 2 to 3
  left of its value and not on the line of the title of a text box beside it.
- The names of cores have two spaces on a CPU with one kind of core ("Core #1  Thread #1"). Saved
  profiles and sensor selections contain them, so `CxLang.TranslateUiText` only closes the gap on
  screen. The Overlay page does not show its names through it and still has the gap.
- `RenderedView` (tests) lays out the XAML of a page with the styles of the app, without its view
  model, so a test can compare positions and widths. Floating titles are animated: check those in
  the app.

## Text field styles

`CapFrameX.View/Styles/CxTextFields.xaml` (merged in `App.xaml`) replaces MDIX's implicit `TextBox`
and `ComboBox` styles with `CxTextBox` / `CxFloatingHintTextBox` / `CxComboBox`. They differ from
the MDIX originals by `VerticalContentAlignment="Bottom"` (`CxComboBox` also in its arrow and title,
see above), which anchors the text to the underline instead of centring it in the box — without it every field that is forced taller than its
natural height (the settings UI pins all of them to 40-45px) drifts off its baseline, TextBox and
ComboBox by different amounts. **Use the `Cx*` keys, not the `MaterialDesign*` ones**, whenever a
view sets a text field style explicitly or bases a local style on one; anything that just relies on
the implicit style is already covered.

**Number boxes** bound to a number take `InvalidText.RestoresValue="True"` (`CapFrameX.View/Controls`): a
box left empty shows the value in use again, and a pasted "1,5" is 1.5 instead of 15. Without it WPF
keeps the empty text and writes its message, in the language of Windows, over what is below. `NumberBoxTest` lists the boxes.

## States, switches and hints

- **Colors of the status bar.** What is only switched off is orange and does not look like a fault. "Capturing" is
  red on purpose, like a recording light. The view models name the color, `StatusValue` (`StateView.xaml`) maps it to
  a `Cx.Brush.Status.*` brush of `BrandPalette` (`ColorbarView.xaml.cs`) with a value per theme: LimeGreen and
  Orange cannot be read on the light bar. `ReadableStatesTest` checks the contrast.
- **What is chosen** (tab, page of the row editor, profile) is `Primary` with white text. The brand blue as text
  on a dark surface is hard to read (3.4:1); the chosen settings page keeps the text color and has a blue bar.
- **Disabled.** MDIX dims texts beyond reading: 0.38, and 0.52 on top for a tab that is not selected.
  `CxTabHeaderItem` and `ReadableOutlinedButton` dim less. A tab can be disabled while it is open (record
  without sensor data), then its name must not stay white.
- **On/off settings** are switches: `CxCompactSwitchToggleButton`, for a `CheckBox` in the settings
  `SettingsCheckBox`. `MaterialDesignSwitchToggleButton` ended the app with an animation exception (NaN) when the
  settings opened with it on 2026-12-27. A box without a text of its own needs
  `AutomationProperties.Name`.
- **Empty pages** say what to do. The hint on Analysis covers the charts instead of hiding them, since LiveCharts
  does not draw while it is invisible, and takes them out of the tab order. The tool bar stays, as on
  Comparison and Report.
- **Chart help.** `HelpTexts/ChartControls[.language].rtf` holds three paragraphs: title, list, closing sentence.
  `HelpTextFormatter` gives them the type of the settings, so fonts and sizes in the RTF have no effect.

## Chart legend of the Comparison page

`TopLegend` (`CapFrameX.ViewModel`) draws the legend above the chart. If it needs more than a third
of the height (many records, small window), it lies on the chart as before 1.9.4: an OxyPlot legend
outside the plot area otherwise takes the whole height and the chart disappears.

## Tab headers

Every view with tabs (Analysis, Comparison, Capture, Overlay, PMD, Synchronization) merges
`CapFrameX.View/Styles/CxTabHeaders.xaml` and sets two implicit styles from it: `CxTabControl` for
the `TabControl` and `CxTabHeaderItem` for its `TabItem`s. `CxTabControl`
replaces MDIX's template. That one puts the headers in a scroll viewer without a scroll bar, where
tabs beyond the right edge can neither be seen nor clicked. `TabHeaderPanel`
(`CapFrameX.View/Controls`) lines them up from the left instead, and while the strip is too narrow
the widest headers give way first. Text beside the tabs goes into the attached property
`TabHeaderPanel.Trailing` (Analysis: GPU-Busy deviation), so the headers leave room for it; placed
over the strip with a negative margin, it covers them. A header is as wide as its text, has no
`MinWidth` and stops at `MaxWidth` 200: a longer translation ends in an ellipsis, and
`TrimmedTextToolTip` (`CapFrameX.View/Controls`) shows the full text as the tool tip, but only while
it is cut off. **Do not give a `TabItem` a `Width` or `MinWidth` to make a translation fit.** Tab
content starts at the left edge of the headers.

## Range slider (MahApps 3)

`CustomRangeSlider` (Analysis, Comparison) is the only use of MahApps. Since 3.0:

- Single dictionaries such as `Styles/Controls.Slider.xaml` cannot be merged anymore. The build does
  not notice, the page fails when it opens. `Styles/Controls.xaml` holds everything, including implicit
  styles for the other controls of a page, so `CustomRangeSliderStyle.xaml` merges none of it.
- `MinRangeWidth` has no effect on the layout. A template that still binds it moves the thumb.
- A dragged value is written before it is limited to `MinRange`, and a two-way binding hands the
  unlimited one on. Bind `LowerValue` and `UpperValue` with `UpdateSourceTrigger=Explicit`; the
  control updates the sources itself (`CustomRangeSliderTest`).
