---
paths:
  - "source/CapFrameX.Contracts/Localization/**"
  - "source/CapFrameX.MVVM/Localization/**"
  - "source/CapFrameX.Test/Localization/**"
  - "external/CapFrameX.OSD-prebuilt/Localization/**"
  - "source/**/RtssTextFormatter*.cs"
  - "source/CapFrameX.ViewModel/DataContext/ChartTexts.cs"
  - "source/CapFrameX.Statistics.PlotBuilder/**"
---

# Languages

`CxLang` (`CapFrameX.Contracts/Localization`) loads every embedded `Localization\<code>.json` and
lists it in the settings: en, de, es, ko, ru, zh (Simplified Chinese, culture `zh-CN`, since pull
request 484, 2026-11-21, 1.9.3) and pt (Brazilian Portuguese, culture `pt-BR`; the loader accepts no
hyphen in the code). The interface and the overlay language are separate settings, both `en` by default;
only the message about a start from a temporary folder, shown before any setting exists, takes the
language of Windows by its two-letter code, so every Chinese Windows reads it in Simplified Chinese and
a Portuguese one in Brazilian Portuguese. A new catalog needs no code (README "Adding a new language"),
and `LocalizationCatalogTest` checks every catalog it finds. What does not follow by itself:

- **The tile designer.** `OsdLocalization` (OSD Controls) reads `Editor.<code>.json` and
  `Templates.<code>.json`, embedded in `CapFrameX.OSD.Controls.dll`, for a fixed list of languages
  (`LoadCatalogs`); any other language shows English. A new language needs both catalogs in the OSD
  repo (`CapFrameX.OSD.Controls\Localization`), its code in that list and a prebuilt Controls that
  contains them. The catalogs are plain JSON read into a dictionary in the type's static initializer: a
  comment or a trailing comma would take the whole designer down, and only
  `OverlayDesignerLocalizationTest` checks them (the keys and placeholders of the English catalogs,
  no key twice).
  `external/CapFrameX.OSD-prebuilt/Localization` holds copies of the en, ko and zh catalogs for
  translators; they change only together with the Controls DLL. A contributor cannot add designer
  catalogs through a pull request here: the Chinese ones came as a .zip attached to the pull request.
- **Tests that name the languages.** `OverlayDesignerLocalizationTest` (`Languages`, the loops over
  the translated languages, the rows of `TranslatedSidebarTabsFitAtTheMinimumEditorWidth`) and
  `OverlayTileStyleTest` list the designer's languages.
- **RTSS.** RTSS takes its text in the Windows ANSI code page. `RtssTextFormatter` shows a label the
  code page cannot represent in English, label by label, so Chinese reaches RTSS only on a Windows
  with code page 936 or UTF-8. `EveryOverlayTextFitsTheCodePageOfAWindowsInItsLanguage`
  keeps the overlay labels and phrase replacements of `zh.json` inside GBK and those of `pt.json` inside 1252;
  `RtssOutput_ChineseNeedsTheSimplifiedChineseCodePage` covers the fallback.

Metric names (`EMetric_*` and the matching `DataView_*` and `ReportView_*` entries) have to stay
short in every language: the metric selections of the Aggregation and Comparison pages are 120 and
125 px wide, those of the Capture page are narrow too, and a closed box shows about seven Chinese
characters. `zh.json` shows technical terms as "中文 (English)" elsewhere, but not in these names, and
its GPU and CPU Active metrics start with "GPU 活动" and "CPU 活动" so they differ within the visible
part.

`pt.json` uses the words of Brazilian hardware reviews: "captura" for a record (not "registro", which is
the log and the registry), "quadros", "clock", "placa-mãe", "tensão", "ventoinha", "sem hook", "no jogo",
"bloco" for a tile, and "1% low" stays as it is. "Carga" is a load, "uso" is memory. "Méd." is the average, so
the median has no short form.

## Chinese font

Roboto has no Chinese characters, and Windows filled in a Japanese and a Traditional Chinese font within one
word. `Shell.xaml` names Microsoft YaHei UI after Roboto (`ChineseFontTest`). The charts have fonts of their
own (Calibri, Segoe UI) and still mix.

## Wording

The same thing has the same text on every page of a language. In English:

- Labels have a capital only in the first word. Exceptions are acronyms, product names and terms such
  as GPU-Busy, Resizable BAR or Windows Game Mode, the present modes, which PresentMon names, and the
  sensor names of the `overlay` section, whose keys are the names in the files of the users.
- It is "frametime" and "display time". Headings that stand alone on a page are in capitals.
- A colon has no space before it. Units of chart axes are in brackets, `[ms]`, those of table columns
  and reports in parentheses, `(ms)`.
- How busy the CPU, a thread or the GPU is, is its "load", as the sensors name it. "Usage" stays for
  memory and for what CapFrameX itself takes. A percentile is "1% percentile"; the help of the metrics
  explains it with P1.

`FrametimePlotBuilder`, `FpsGraphPlotBuilder` and `FrametimeDistributionPlotBuilder` name their texts
in English, because the web service uses them as well; `ChartTexts` (`CapFrameX.ViewModel`)
translates them for the Analysis page. A new text of a builder goes through `Translate` and needs an
entry there; `ChartTextsTest` checks it.
