---
paths:
  - "source/**/LinkLauncher*.cs"
  - "source/**/FolderLauncher*.cs"
---

# Opening links

The app runs elevated, and `Process.Start` with `UseShellExecute` hands that on to the browser, or to
whatever program a value under `HKCU\Software\Classes` names. So every link goes through `LinkLauncher.Open`
(`CapFrameX.ViewModel`), which has the desktop's Explorer open it, https only, and folders through
`FolderLauncher`. The login throws when no page opened, because it would wait for its redirect forever.
Test: `LinkLauncherTest`.
