---
paths:
  - "source/**/InjectableHookCopy*.cs"
  - "source/**/HookInjector*.cs"
  - "source/**/HookTargetPolicy*.cs"
  - "source/**/RicochetDetectionTest.cs"
  - "source/**/HookOverlayManager*.cs"
  - "source/**/HookOverlayStatusEvaluator*.cs"
---

# Hook injection and target policy

## Injectable hook copy

The hook is injected from a copy, `%LOCALAPPDATA%\CapFrameX\hook\<arch>\cfx_osd_hook_<tag>.dll`, so a
running game does not lock the staged DLL. Any process of the user can write there, and the elevated
CapFrameX injects into games that may run elevated, so `InjectableHookCopy` uses the copy only while its
SHA-256 equals the staged DLL's (otherwise it replaces it) and holds it open without write or delete
sharing until `LoadLibraryW` returned; a junction or link between LocalAppData and the copy is refused.
Until 2026-12-16 an existing file of that name was injected as it was. Test: `InjectableHookCopyTest`.

## Hook-free stand-in: Direct3D 9, anti-cheat and blacklist

Only the selected renderer draws: an in-game overlay that cannot run leaves the game without an
overlay (`Unavailable`). The exceptions are the processes the in-game renderer can never draw in
(`HookOverlayManager.IsHookFreeFallback`): Direct3D 9 games and the games the target policy refuses
for good (`HookTargetPolicy.RequestsHookFreeFallback`): an anti-cheat module (`AntiCheatMarkers`:
EasyAntiCheat, BattlEye, VAC), Ricochet, another kernel anti-cheat that denies the module scan (below),
and the injection blacklist (CS2 Trusted Mode, VALORANT's Vanguard, AoE II DE and AoM Retold, which
crash). The hook-free window injects nothing, and the policy always left it available. The transient
startup failures (`IsTransientStartupFailure`: `process identity check failed`, `module scan failed`,
`module scan returned no modules`, `module enumeration failed`) do not qualify: they often pass within
seconds of a start, and every switch would create or remove the hook-free window. The reasons are
matched by `AntiCheatReasonPrefix`, `RicochetReasonPrefix`, `KernelAntiCheatReasonPrefix` and
`BlacklistReasonSuffix`; keep the texts built from them.

A kernel anti-cheat hides its user-mode modules behind a denied scan (`module scan failed (5)`), which
alone stays transient. Denuvo Anti-Cheat did so for The Finals (`Discovery-d.exe`, 2026-12-21): the
status read `Unavailable` and nothing drew. So a denied scan while the driver service of a known kernel
anti-cheat runs is final (`HookTargetPolicy.GetDeniedScanReason`, after Ricochet's services, from the
same SCM driver list; `KernelAntiCheatDriverServices`): `Denuvo Anti-Cheat` (seen here; start type
manual, so it runs while a protected game runs), `BEDaisy` (BattlEye), `EasyAntiCheat_EOSSys`,
`EasyAntiCheatSys` and `FACEIT` (known names, never seen denying a scan here). The block reason starts
with `kernel anti-cheat <name>`. A driver left running after its game makes another game that denies
the scan get the hook-free window too, which beats no overlay. A kernel anti-cheat outside the list
still leaves its game without an overlay.

PresentMon reports `D3D9` for a Direct3D 9 game (Resident Evil 6 on 2026-10-28), and neither the
hook nor the Vulkan layer draws on it (`RuntimeRequestsHookFreeFallback`). PresentMon's `Other` does
not qualify: Vulkan titles that present outside DXGI report it too, and the layer draws for the
target PID whatever PresentMon reports, so an OpenGL game stays `Unavailable`.

Ricochet is Call of Duty's kernel anti-cheat. It denies
the module scan even to an elevated CapFrameX (`module scan failed (5)`), so `HookTargetPolicy`
recognizes it from outside: `Randgrid.sys` in the executable's folder or up to two folders above
(`FindRicochetDriver`; COD HQ from the Xbox app keeps it in `Content\`, beside `cod.exe` and above
`sp26\sp26-cod.exe`), or a denied scan while a kernel driver service `atvi-randgrid*` runs
(`atvi-randgrid_msstore` for the Store build, read without administrator rights). The path comes
from `QueryFullProcessImageName` with `PROCESS_QUERY_LIMITED_INFORMATION`, which Ricochet grants;
`MainModule` needs the module access it denies. The block reason starts with `Ricochet anti-cheat`.

In every case the in-game renderer stays selected: `HookOverlayManager.HookFreeFallbackStream`
(transient, the stored selection stays `InGame`, log `HookOverlay: the hook-free overlay stands in
for pid …`) feeds `OsdOverlayBridge` (`Exists`/`IsShown`, the usual soft-hides apply), and the status
reads `Blocked` with "…; the hook-free overlay is shown instead." The design publisher keeps its
telemetry for the in-game mode anyway, so the stand-in draws the active design. RTSS stays off.
Tests: `HookOverlayStatusEvaluatorTest` (`HookFreeFallback_*`), `RicochetDetectionTest`,
`KernelAntiCheatDetectionTest`.

The policy's evaluation (process, image path, Ricochet's driver, a module snapshot, for a denied
scan the driver services) ran on the PresentMon reader thread every 2 s for the whole session. Its
verdict cache (`HookTargetPolicyCache`) evaluates on the calling thread only when no verdict for the
PID exists, returns a stale one and refreshes it in the background, and reports every changed
background verdict (`HookTargetPolicy.VerdictChanged`, which `HookOverlayManager` applies and, for a
target that now passes, injects). The row paths (`HookOverlayManager.OnFrameRow`, `TryInjectAsync`,
`HookFrametimePublisher`) only read it (`TryGetVerdict`); right before `LoadLibrary` the injection
asks for a current one (`IsAllowedFresh`). Lifetimes (`HookTargetPolicySchedule`): a clean verdict
2 s during the first 30 s of a target, then 10 s; a final denial (`RequestsHookFreeFallback`) is
kept for the process; any other denial, a transient startup failure above all, 2 s. `Invalidate`
also discards a background evaluation still running for the PID. Tests: `HookTargetPolicyCacheTest`.
