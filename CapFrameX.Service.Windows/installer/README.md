# The setup of CapFrameX 2.0 for Windows

One file, `CapFrameXSetup-<version>.exe`, that installs the desktop program, the page and the service, and takes CapFrameX 1.x away. Nothing is downloaded while it runs.

## Build

```powershell
.\Build-Setup.ps1                     # everything; about six minutes, three of them for packing
.\Build-Setup.ps1 -Stage Payload      # only build\payload: the files as they lie on a user's PC
.\Build-Setup.ps1 -Stage Setup        # only the setup, out of build\payload as it is
```

It needs Visual Studio 2026 with C++, the .NET 11 SDK, `npm ci` in `CapFrameX.UI` and the CEF package (`node CapFrameX.UI/host/cef/fetch.mjs`). The result is in `build\setup\bin\Bundle`.
The version is in `version\Version-2.0.txt`; `CapFrameX.UI/host/app/windows/host.rc` has it a second time, and the script says so where the two differ.

## What is where

| | |
|---|---|
| `Build-Setup.ps1` | puts the payload together, looks whether anything is missing in it or too much, and builds the rest |
| `Package/` | the MSI: files, shortcuts, the Vulkan layer, and when each step runs |
| `Actions/` | the steps Windows Installer has no table for. Tests: `tests/CapFrameX.Setup.Actions.Tests` |
| `Bundle/` | the setup around it with its window. WiX' own (Burn), with the look of 1.9 |
| `Test-Setup.ps1` | installs, updates and removes trials on a real PC |

## What it does

| Step | When | As | |
|---|---|---|---|
| `LookAround` | first | user | where 1.x is, and whether it starts with Windows |
| `CheckFolder` | then | user | refuses a folder that somebody else could replace: the service in it runs as administrator |
| `EndCapFrameX` | before anything is changed | user | asks the service by its API, and 1.x by its window. Where 1.x has a question of its own (an overlay that is not saved), the setup asks to close it. Only a silent setup ends it |
| removal of the version before | in one transaction with the installation | system | if the installation fails, 1.x is there again |
| `OwnFolder` | before the files | system | in a folder outside Program Files: only administrators may change it |
| `RemoveLayers` | before the registry is written | system | every registration of our Vulkan layer. A second one can hide the right one |
| `RemoveEarlierAutostart` | only when all went well | system | the task of 1.x. It would start 2.0's desktop program, which has the same name, as administrator. And the sign-in of 1.x, `OAuthToken.dat` beside its program: 2.0 has no account |
| `RemoveEarlierOfUser` | after the end | user | our layers in the user's registry, and the four logging variables of 1.x |
| `RegisterServiceTask` | last | user | `--register-task`, and `--autostart=on` where 1.x started with Windows. If it fails, the installation stands: the desktop program says so at its start and offers to repair it |
| `RemoveServiceTask` | with the files | system | on removal, also for an update: the next version registers its own |
| `RemoveUpdates` | with the files | system | on removal, not for an update: the folder in which the service keeps the next version's setup |

**The user's files are not touched**, neither at the installation nor at the removal: an administrator that deletes in a user's folder can be led elsewhere by a link in it. Captures, settings and the database stay.
What 1.x leaves in them and nobody needs any more, the packages of its updates and the index of its records, the service tidies up with the user's rights, once Windows Installer knows of no package with our `UpgradeCode` and a version before 2.0
(UI plan 4b). So the package's version has to go on beginning with the version's first number. The setup sets up no folder of the user's either; the service makes its own.

The first start relies on two of them. `%APPDATA%\CapFrameX\Configuration\AppSettings.json` of 1.x has to stay: it alone says which folders 1.x kept its captures in. The removal of 1.x does not touch it either (1.8.6 to 1.9.4 delete `*.json` directly in `%APPDATA%\CapFrameX`,
and since 1.9.2 not on an update). And `ServiceSettings.json` in the same folder must not be made here: a user without one is a new one, who is asked.

## Decisions

- **It replaces 1.x** (the owner, 2026-12-25): package and setup have the identity of 1.9's (`UpgradeCode`), so Windows removes package and entry of 1.x. A PC may have the setup of one version and the package of a later one; both go.
  The way back is the setup of 1.9, which removes 2.0 in the same way. 1.9 does not read 2.0's database, where its captures are: whoever goes back exports them first (Settings, Paths and storage).
  The way back to an earlier 2.x: an update that changes the form of the database leaves a copy from before beside it for at least 14 days (`capframex-copy-<version>-<date>.db`). The earlier version does not start with the changed database, and says so and how to use the copy. What was captured since is not in it.
- **Everything in one folder, `C:\Program Files\CapFrameX`** (the owner, 2026-12-25). `%LOCALAPPDATA%\Programs` was considered and dropped: the task starts the service as administrator without a prompt, and in a folder of the user's any program
  could put itself in its place. The service alone in Program Files would have been safe as well, but would have spread one program over two places.
- **.NET is inside** (the service is published self-contained, 178 MB): users of 1.x have the runtime for desktop programs, but not the one with the web server. The Visual C++ runtime lies beside the wrappers of the vendors' libraries.
- **BENCHLAB's own program is inside** (`service\benchlab-service`, 51 MB, signed by its maker), as in 1.9: it speaks to the power measurement device and is started only while one measures. Its settings are ours and keep its web server off; the payload is refused with it on.
- **A folder of his own is not remembered**, as in 1.9: whoever chose one and runs the next setup himself has to name it again, or CapFrameX moves to Program Files. An update from within CapFrameX names it (`InstallFolder`).
- **Files with captures** (`.capframex`, the page Share) open with CapFrameX, for all users of the PC. `.json` and `.zip` belong to others and are left alone. A trial has an ending of its own.
- **No choice of a service or a task**: `installation.json` beside the service says who installed it, `CapFrameX.Service.Start.exe` is what the task runs.
- **Not in it**: BENCHLAB's service and the provider for RTSS' overlay editor, which the former package had. 2.0 has no PMD yet. RTSS is a way of its overlay, and the user's to install.

## Trials

`Build-Setup.ps1 -Stage Setup -Trial` builds a setup of another name, folder and identity. It leaves 1.x and its Vulkan layer alone, and the script looks into the finished package whether it is the right one:
the first trial had the real package in it, since MSBuild does not notice other constants, and would have replaced the installed CapFrameX. `Test-Setup.ps1` looks again before it starts anything.

```powershell
.\Build-Setup.ps1 -Stage Setup -Trial                          # copy it away before the next one
.\Build-Setup.ps1 -Stage Setup -Trial -TrialVersion 2.0.0.1
.\Test-Setup.ps1 -First <first.exe> -Second <second.exe>       # one prompt, about three minutes; -Rehearsal looks only
```

## Before a release

- **Signing** (`scripts/RELEASE_SIGNING.md`). After `-Stage Payload`: everything in `build\payload` that is not signed. `CapFrameX.exe` is CEF's bootstrap with our icon and needs our signature in any case, the same as `CapFrameX.dll`.
  *Open:* CEF's libraries (`libcef.dll`, `chrome_elf.dll`, `vk_swiftshader.dll`, `vulkan-1.dll`) are not signed in the package we use: sign them as well, or take those of CEF's `_signed` package. Then the steps' own DLL before it is packed into the
  `.CA.dll`, the `.CA.dll`, the MSI, Burn's engine and the setup. The script has no switch for these yet.
- **A stable CEF** instead of the beta (UI plan 6.2a).
- **Updates by CapFrameX itself** (Windows service plan 2.5): the service runs the setup of the next version with `/passive /norestart CFXSTART=1 InstallFolder="<where it is>"`. Whoever changes these has to think of the versions that are out: it is the old one that calls the new setup. Without `CFXSTART=1` a silent setup starts nothing at the end.
  The version in the update server's list has to be the setup's file version, and the setup has to be signed.
