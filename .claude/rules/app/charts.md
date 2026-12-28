---
paths:
  - "source/CapFrameX.Statistics.PlotBuilder/**"
  - "source/CapFrameX.Statistics.NetStandard/FrametimeDistribution*.cs"
  - "source/CapFrameX.ViewModel/VarianceRanges.cs"
  - "source/CapFrameX.ViewModel/TopLegend.cs"
  - "source/CapFrameX.Charts/WpfView/LineSeries.cs"
  - "source/CapFrameX.Charts/Core40/SeriesAlgorithms/LineAlgorithm.cs"
  - "source/CapFrameX.View/DataView.xaml"
---

# Charts of the Analysis and Comparison pages

- **Numbers.** Charts write a decimal point on every Windows, as the tables and the copied values do.
  OxyPlot takes the region of Windows unless the model says otherwise, so every new `PlotModel` needs
  `Culture = CultureInfo.InvariantCulture`, and a LiveCharts `LabelFormatter` formats with it. A unit
  has a space before it, `%` has none.
- **Colors.** `Constants` holds the colors of the graphs that can lie over each other.
  `AnalysisChartLegibilityTest` builds the frametime chart and the FPS chart, in each filter mode,
  with every graph and requires a distance of 9 in OKLab between any two of them. The colors were
  chosen for the dark and the light theme.
- **Legend.** `BottomLegend` takes as many rows as it needs. It stays clear of the scale selection in
  the lower left corner, whose longest text is the German one. Every row takes height from the chart,
  which is about 120 pixels high in the smallest window at 150 %: keep the space between the entries small.
  `TopLegend` (Comparison) writes names of several lines on one line, and smaller, where the legend needs
  more than a third of the height. Measure it with the WPF render context: `SvgExporter` takes text for
  narrower than the app draws it. The widths of WPF differ by some pixels between PCs and scalings, and a line
  is higher at 150 % and more, so a test looks for the width at which a text no longer fits instead of naming
  it, in a chart that is high enough (`TopLegendTest`). OxyPlot asks for the size twice, the second time with
  less room, and cuts names off at the edge without a word: `TopLegend` measures them itself.
- **Colors of the Comparison lines** (`ComparisonLineGraphColors`) are stored at the first start, so a new
  default also needs a replacement of the stored former one (`ReplaceFormerLineGraphColors`), but not once the
  user has chosen colors.
- **Axes.** LiveCharts starts the axis of a line chart one step below the lowest value; our `LineAlgorithm`
  stops at 0 while no value is negative. An axis with a fixed `MajorStep` writes its values over each
  other in a low chart. The percentage axis has an `IntervalLength` instead.
- **Vertical axis titles** are longer than the chart is high in the smallest window. They go on two lines
  there: `VerticalTitleAxis` on Analysis (only while drawing, since the box of a clicked point shows the
  title too), `Axis.UpdateTitle` in our LiveCharts for the L-shape charts. `AxisTitleTest` checks every language.
- **GPU-Busy deviation** stands beside the tabs: over the chart it covered the lines, and a row of its
  own took a quarter of the chart height in the smallest window.
- **Distribution.** The distribution holds only bins with frames. `FrametimeDistributionLine` adds
  the empty ends of every gap, so the line falls to 0 % where no frame was, whatever the length of a
  stall. `RefreshRateLine` draws the "Hz" lines of both distribution charts and leaves out a label
  that would reach the next line or the edge.
- **L-shape.** Four of the 14 percentiles lie between 99.5 and 99.95 %. `LineSeries.LabelPriority`
  (our addition to LiveCharts) hides a label that would cover a more important one;
  `DataViewModel.GetLShapeLabelPriority` has the order. "Copy quantiles" gives all values.
- **Variances.** The groups are ranges (`VarianceRanges`), not "below x". The bars of the Comparison
  page start at 0 %; "Auto scale" in "Further settings" cuts them on request and is off after every start.
