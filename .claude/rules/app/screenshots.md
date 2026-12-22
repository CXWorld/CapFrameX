---
paths:
  - "source/**/ScreenshotFile*.cs"
  - "source/**/ColorbarView.xaml.cs"
---

# Screenshot file names

The colour bar's screenshot button names a screenshot `CX_<time>_<page>.png`, on the Analysis page
`CX_<time>_<game>_<comment>.png`. A long comment made the path longer than MAX_PATH, and GDI+'s
`Image.Save(string)` refused it ("A generic error occurred in GDI+"): the Analysis page saved nothing
while the other pages kept working (a user's log of 1.9.3.2: 40 failures, every path 260 to 299
characters long). `ScreenshotFile` (`CapFrameX.View`) cuts the description so that the path fits 259
characters and the name 255, keeping at least `CX_<time>`, and writes the PNG through a `FileStream`,
which also takes a folder that alone is longer. Tests: `ScreenshotFileTest`.
