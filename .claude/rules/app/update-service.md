---
paths:
  - "source/CapFrameX.Updater/**"
  - "source/CapFrameX.Test/Updater/**"
  - "source/CapFrameX.Contracts/Update/**"
  - "source/**/UpdateViewModel*.cs"
  - "source/**/UpdateDialog.xaml*"
  - "source/CapFrameX/App.config"
  - "source/CapFrameX/App.xaml.cs"
  - "source/CapFrameX/Shell.xaml.cs"
  - "version/**"
  - "scripts/RELEASE_SIGNING.md"
---

# Update service

`IUpdateService` (`CapFrameX.Updater/UpdateService.cs`) fetches a JSON manifest from the CapFrameX
update server, compares it against the running assembly version and, once the user confirms,
downloads the installer package into the updates folder. The catalog URI comes from the
`UpdateCatalogUri` key in `App.config`; **while it is empty the whole feature stays inert** and no
update UI appears. The wire format is documented by `CapFrameX.Updater/update-manifest.sample.json`.

A server that does not answer is no cancel. Only a cancel by the caller or `CancelDownload()` reads
"cancelled"; the timeouts of the catalog (15 s) and the download (30 min) end in `Failed` with the text of
an unreachable server or a failed download, and `CapFrameX.log` names the URI and the timeout. Until 1.9.4
both timeouts read as cancelled and the check logged nothing (issue 547). Tests: `UpdateServiceTimeoutTest`,
whose requests end in a message handler of the test (internal constructor of `UpdateService`), never in the
network.

The installer replaces the files of the running app, so the instance that downloaded the package
never starts it. `UpdateInstaller.TryStartPendingUpdate` runs in `App.OnStartup`
**before the bootstrapper builds the container** — it reads the `pending-update.json` marker,
re-verifies the package against its SHA-256, starts it and returns true, at which point `App` sets
`_skipShutdownSequence` (nothing has been started yet, so the shutdown sequence in `ApplicationExit`
would only throw) and exits. The marker is deleted *before* the installer is launched so a failing
or cancelled install cannot loop forever; with no marker present, leftover packages are deleted.

That start happens right after the download: a finished download, which the user always asked for,
makes `UpdateViewModel` ask the shell to close (`Shell.CloseApplication`). The window asks about unsaved
overlay and designer changes as at its X, and only when nothing holds the exit back any more does it call
`IUpdateService.StartInstallAfterExit`; after a cancel the package stays staged for the next start. Until
1.9.4 `Application.Shutdown` went over that question, and the changes were lost. The call starts
a new instance with `--install-update-after <pid>` (`UpdateRestart`), which waits for the old
process at the very top of `OnStartup` — before the single-instance mutex, which `ApplicationExit`
disposes first — ends it after 30 s because the ADLX teardown can deadlock, and then takes the path
above. Only a process running the same executable is awaited or ended. A capture that is running or
still being written (`CaptureManager.IsCapturing`, `LockCaptureService`, `DelayCountdownRunning`)
defers the restart; if the new instance cannot be started, the package stays staged for the next start.
A package is only ever executed when it is an `.exe`/`.msi` and its name resolves inside the updates
folder — the manifest is remote input.

The catalog's SHA-256 comes from the same server as the package, so it cannot tell a genuine release
from one a compromised server announces. `PackageSignature` (Authenticode via `WinVerifyTrust`, no
revocation check) closes that gap twice: on the `.part` download before it is staged, and again in
`TryStartPendingUpdate`, where checksum, signature and `Process.Start` share one read handle that
denies writers — the updates folder is user-writable while the installer runs elevated. Accepted are
the maintainer's Certum code signing certificate through a trusted chain, pinned by subject CN and
the Certum issuer organization rather than by thumbprint so a renewal keeps working, and the pinned
self-signed release certificate (`DAA75711…`, the 1.9.1.0 beta). **A signing certificate with a
different subject name must first be added to `PackageSignature.PublisherNames` in a release signed
with the old certificate**; otherwise installed clients reject every later update.

The signature covers the package, not the command line it is started with. Installer arguments come
from the catalog and wait in the user-writable marker, so the catalog parser and
`TryStartPendingUpdate` both accept only `PackageIntegrity.AllowedInstallerArguments` (`/passive`,
`/quiet`, `/qn`, `/qb`, `/norestart`, `LAUNCHAPP=0|1`); with `TRANSFORMS=` or `/l*v` a signed MSI
would still run foreign code or write files elevated. One package outside the list rejects the whole
catalog, so **a new argument has to ship in the allowlist before any release uses it**.

The marker lies in a folder any process of the user can write, so it proves no rollback the user chose:
any program could stage a genuine older release with `AllowDowngrade`, or name it as a newer version, and
have the elevated start install it silently. So the version that counts is the package's: the file version
of the `.exe`'s version resource, which its signature covers, read while the handle denies writers. A
package whose version differs from the marker's, or that has none, is discarded, as is every package while
the running version is unknown. `TryStartPendingUpdate` asks before it starts an older version, also right
after a rollback the update dialog started, and before every `.msi`, whose version it cannot read this way
(`PendingInstallQuestion`; `App.ConfirmPendingInstall`, a topmost Win32 message box, because no window exists
yet and a start by the autostart task may not own the foreground). Tests: `UpdateInstallerTest`, whose signed
package is `benchlab-service\BL_Service.exe` (version 2.4.0.0); the installer start is a recorder there.
The download checks the same (`PackageIntegrity.CheckVersion`) right after the signature and reports a
mismatch in the update dialog (`UpdateService_PackageVersionMismatch`), instead of a restart that discards
the package. **A release's catalog version must equal the setup's file version**: Burn writes the bundle
version into it (the 1.9.3.2 setup reads 1.9.3.2), and a catalog entry that differs is never installed.

Version comparison is normalized to `Major.Minor.Build`: assembly versions carry a fourth component
that manifests do not, and `Version` sorts an unset component below zero, so `1.9.1` would otherwise
look older than `1.9.1.0`.

Strato, where the update server runs, filters whole networks abroad and does not lift that (its support, December
2026). On 2026-12-31, 29 of 64 networks measured could not reach it, mostly home providers in Latin America and Asia,
over IPv6 neither; GitHub and the server of capframex.com answered all 64. So the UPDATE page says beside the update status
whether the server answered the last check (`IUpdateService.IsServerReachable`), and while it did not, it names the
download pages on GitHub and capframex.com (`UpdateViewModel.GitHubDownloadUrl`, `WebsiteDownloadUrl`). There is no ping
of its own: the state is the answer to the catalog request, and opening the page asks again unless the last check had an answer
(`CheckServerUnlessReachable`), also with "Check on start" off. **Neither page may move to the Strato server**, or
those who need it cannot open it. Tests: `UpdatePageTest`, `UpdateViewModelTest`, `UpdateServiceTimeoutTest`.

One shared `UpdateViewModel` singleton backs all three surfaces: the indicator on the right of the
status bar (`StateView`), the UPDATE tab in the options popup (`ColorbarView`), and the embedded
dialog. The dialog's `DialogHost` sits in `Shell.xaml`, not in the options popup — a `DialogHost`
nested inside a WPF `Popup` does not reliably render its overlay (same caveat as `ControlView.xaml`).
