---
paths:
  - "source/**/HookCompatibility*"
  - "source/**/HookLearnedProfileStore*.cs"
  - "source/**/HookProbeSessionShelf*.cs"
  - "source/**/HookTargetEvidenceProbe*.cs"
  - "source/**/HookRenderProgress*.cs"
  - "source/**/HookStatusProbe*.cs"
  - "source/**/HookFrameGenerationSwitchTest.cs"
  - "source/**/HookOverlayManager*.cs"
---

# In-game hook compatibility probing

The profile catalog (`HookCompatibilityProfileCatalog.LoadProfiles`, read once at startup) merges the
embedded `HookCompatibilityProfiles.xml`, the editable copy next to the executable and the user file
`HookCompatibilityProfiles.xml` in the configuration folder (created empty if missing). A later source
replaces the whole profile per executable name; an invalid or unreadable file is logged and ignored as a
whole. User-facing documentation: README "Custom in-game compatibility profiles" and "Learned compatibility
profiles". The catalog is only a starting point. For every injection `HookOverlayManager` plans a
**stage ladder** (`HookCompatibilityStagePlanner`), judges the injected hook's status against per-stage time
budgets (`HookCompatibilityProbeSession` + `HookCompatibilityVerdictClassifier`) and persists the outcome in
`%appdata%\CapFrameX\Configuration\HookCompatibilityProfiles.learned.json` (`HookLearnedProfileStore`;
keyed by executable name + evidence signature, bound to the hook build hash so a hook update re-verifies).
Learning is mandatory: `_autoCompatibility` is a constant `true`, legacy `HookOverlayAutoCompatibility=false`
settings are ignored. All of it is pure and unit-tested; the manager only executes the session's actions.

- **Stages**: vendor-aware (flags None) → vendor-aware + XeSS-FG native queue → generic D3D12 (RTSS model)
  → generic without FidelityFX lifecycle hooks, each optionally with early injection (gate `d3d12.dll`, or
  `sl.interposer.dll` for Streamline-only evidence). Generic stages exist only when `d3d12.dll` is loaded.
  The module is only a hint: a D3D11 title may load it for other work, so the generic route also draws
  D3D11 swapchains with the D3D11 renderer, as RTSS does (see "Generic route on a D3D11 title" below).
  A stage with early injection on a launch the hook joins late runs its routing without it
  (`HookCompatibilityStagePlanner.Plan`, the reason ends "...without early injection"): that verdict
  neither verifies nor exhausts the early stage, which NoQueue, NoPresent and EarlyInjectionRequired
  still reach. Early-injection targets come from `LearnedStartStage`, the stage Plan starts an entry
  with, so an entry of an older hook build keeps its target after a hook update. Targets are per
  executable, entries per signature: an early attach whose thin signature matches neither an entry
  nor an early signature plans from the entry that registered the target
  (`SelectEarlyInjectionEntry`). Which runtimes are resident when the gate module maps varies
  (Metro 2033 Redux: DLSS-G or not); planned from scratch, the session described no early injection
  and its verified outcome erased the entry's `earlyInjectionModule` (2026-10-25). The early path's
  probe also finds targets that were running before CapFrameX watched for them (CapFrameX started
  next to the game, or the renderer was switched on): `ResolveEarlyPathAttachMode` makes those a late
  attach, from the process start time against the target's `WatchedSinceUtc` and
  `_hookEnabledAtUtc` (an unreadable start time counts as late). The log then reads "injected …
  into the already running pid … through the early path" instead of "EARLY injected".
- **Sessions survive a target switch**: the manager observes only the selected PID, and a resident
  hook gets no second plan. `HookProbeSessionShelf` parks the session of a process that stops being
  the target with its re-plan count, and every session planned for a process that is not selected
  (`WaitsForSelection`): an early injection while another process or none is selected. A game
  running before CapFrameX started is often minimized by the start and presents again minutes
  later; observed from the injection, that wait failed its stage at the first sample (Metro on
  2026-10-25: `RendererStalled` 0.13 s after the selection). `OnProcessId` takes a session back
  when its process is selected; exited
  processes and failed injections drop theirs. `HookCompatibilityProbeSession.ResumeAfterParking`
  counts the unobserved interval as a pause (phase clocks restart, the first-Present wait keeps
  its count, fresh status handshake and live-apply grace), and the fallback reason comes back
  with the session. Log: `resumed the compatibility probe of pid … after another process was the
  overlay target`, or `… starts now that the process is the overlay target; it was injected
  before` for a session that was never observed. Before, a second candidate (on 2026-10-25 the
  test suite's testhost) cost the verdict, the learning and the live escalation for the rest of
  the game's process life.
- **Evidence** (`HookTargetEvidenceProbe`, ToolHelp scan *with paths*): Streamline / DLSS-G / XeSS-FG /
  FSR-FG modules, a `dxgi.dll` outside System32/SysWOW64 (OptiScaler), duplicate FidelityFX loader copies.
  Late attach with FG evidence starts on generic; loader duplicates or a dxgi proxy start on generic-without-FFX;
  a catalog entry is always stage 1 and the ladder continues after it. A learned stage (pending, verified,
  or from an older hook build) starts the ladder when the ladder holds it or when it comes after the
  catalog's stage, never before a catalog/user profile (`ResolveLearnedStart`). A stage without early
  injection was learned by a launch the hook joined late and carries no timing of its own: under a
  catalog profile it runs with the catalog's injection timing. A verified entry is the start stage; the
  rest of the ladder stays. Until 2026-12-12 only a stage on the ladder counted, and the ladder of an
  early attach may be planned before the game loaded what puts the stage on it. The Last Caretaker
  (profile generic + early injection) had the stage without the FidelityFX lifecycle hooks learned
  and still started on the profile's stage, drawing through the FidelityFX proxy until frame
  generation moved it again. The entry had also lost its early injection: a CapFrameX started next to
  the running game runs an early stage without it and stored that stage (18:02 `… + no FidelityFX
  lifecycle hooks + early injection`, 18:04 the same without, 18:36 the next launch `[catalog]`). A
  late launch now keeps the early injection of an entry that holds the same routing
  (`HookLearnedProfileEntry.StageToRecord`, applied in `RecordStageOutcome`); for a title without a
  profile the entry's early stage is also what registers its early-injection target. Tests:
  `HookCompatibilityStagePlannerTest` (`Plan_ALearnedRoutingAfterTheCatalog…`,
  `Plan_ALearnedRoutingBeforeTheCatalog…`, `StageToRecord_ALateLaunchKeepsTheEarlyInjection…`).
  Exhaustion belongs to the observed run: it runs without an overlay and the entry is marked
  exhausted, but the next launch probes again. There is no reset in the UI: delete
  `HookCompatibilityProfiles.learned.json` while CapFrameX is closed (the store loads once and rewrites it).
- **Verdicts** read status block V2 (`HookStatusProbe`: install phase + FidelityFX module/export detail,
  present coverage, queue state, decline reason, FG telemetry): success confirmed after 2 s, install hung
  after 6 s, no queue after 5 s, stage budget 20 s; idle/dormant samples pause the clocks.
  A hook that is armed but has seen no Present is only judged while PresentMon still delivers frame
  rows of the target (within 3 s, `HookCompatibilityVerdictClassifier.IsTargetPresenting`, fed by
  `HookOverlayManager.OnFrameRow`): a title that is still loading (Metro 2033 Redux presents its
  first frame 42 s after the hook is armed) gives the hook nothing to see, so the verdict is
  `Inconclusive` and both the 15 s first-Present wait and the stage budget stand still. The wait
  keeps what it already counted (`HookCompatibilityProbeSession.UpdateClocks` moves its start
  along), so NoPresent still precedes the budget when the title presents and the hook sees nothing.
  A verified route that pauses, hides or loses its draw progress (a resize, a swapchain replacement)
  leaves `Learned` and is confirmed again within the session (`Reconfirmation` actions). The stored entry
  keeps `verified` until a real failure revokes it, because an unverified entry is not reused on the next
  launch and quitting a game passes through exactly such a moment. A reconfirmation that changes nothing
  is not written (`HookLearnedProfileEntry.RecordsVerifiedOutcome`) and logs its verdict at Debug.
  A generic stage verifies with present coverage of the generic route, or with confirmed render
  progress through a FidelityFX proxy (`FidelityFxProxyRouteSource`, the route the render progress
  block names): while a FidelityFX replacement swapchain owns presentation, the hook draws only
  through that proxy on its creation queue, by design. Until 2026-12-12 such draws never counted: The
  Last Caretaker with FSR-FG, injected early, drew for two minutes without a verdict, and the first
  `ResizeBuffers` after the stage budget restarted the render progress check and failed the stage
  with `RendererStalled` (the hook log shows `native D3D12 FidelityFX session … submitted overlay`
  until CapFrameX hid it). Test: `HookFrameGenerationSwitchTest`
  (`DrawsThroughTheFidelityFxProxy_VerifyAGenericStage`).
  That proof only holds while the proxy passes every frame through. With FSR frame generation on
  (`FgTechnology` FSR, `FgActivity` active) the proxy's Present is still the application's: the
  hook draws once per rendered frame, into the frame the runtime generates from, and what the
  generated frames show of it is up to the game's integration. In The Last Caretaker (FSR 4 frame
  generation, same day) the overlay flickered while the hook drew steadily (`frame counts in 2.0 s:
  displayed 320, proxy presents 160`). Such draws
  (`HookCompatibilityVerdictClassifier.DrawsBeforeFrameGeneration`) verify no stage and, after 2 s
  (`ProbeBeforeFrameGenerationMs`: a context rebuild switches the frame generation off and on
  within milliseconds), end one with `DrawsBeforeFrameGeneration`, a verified one too. The next
  stage is the one without the FidelityFX lifecycle hooks of the same injection timing, whatever
  the stage: only it draws on the Presents of the runtime (in `cfxhook.log` a process under flags
  `0xC` keeps `generic D3D12 profile Present coverage` at every attempt submitted after
  `FidelityFX frame-generation control ON accepted`, on the runtime's presenter thread). The
  session starts that clock only while the hook can
  take the stage live (`StageAfterFrameGeneration`); otherwise the draws stay, because a restart or
  no overlay would be worse. A ladder planned before the game loaded FidelityFX lacks the stage (an
  early attach: one launch of the game planned with `[FSR-FG, d3d12]`, another with `[d3d12]` and
  one stage), so the session adds it (`HookCompatibilityStagePlanner.WithFidelityFxFreeStage`): a
  draw through a FidelityFX proxy proves the runtime better than a module list. Tests:
  `HookFrameGenerationSwitchTest` (`DrawsThroughTheFidelityFxProxy_MoveToTheRuntimesPresents…`,
  `…_StayWithoutAStageTheHookCanTakeLive`), `HookCompatibilityStagePlannerTest`
  (`ResolveEscalation_DrawsBeforeFrameGeneration…`, `WithFidelityFxFreeStage_…`),
  `HookCompatibilityVerdictClassifierTest` (`Classify_DrawsBeforeARunningFrameGeneration…`).
- **Generic route on a D3D11 title**: Metro 2033 Redux imports `amd_fidelityfx_dx12.dll` (evidence
  `FSR-FG`) and presents D3D11. On a Radeon with FSR selected it also had `d3d12.dll` loaded, so a
  late attach starts on the generic route. The hook picks the renderer per swapchain like RTSS: under
  the generic route a native swapchain that exposes an `ID3D11Device` keeps the D3D11 renderer (OSD
  `PresentTakesD3D12OnlyRoute`, log `generic D3D11 profile Present draw #1 submitted`), so the stage
  succeeds in the running game. Both renderers record the device in the status block's `Api` before
  anything can fail (`OverlayD3D11OnPresent`, and `OverlayD3D12OnPresent` before its queue lookup).
  The queue rules are D3D12's: with `Api = D3D11` neither the NoQueue window runs nor the queue verdicts
  apply, and `HookCompatibilityProbeSession.HasRenderedD3D12` (the QueueRecovery rule's "has
  rendered") counts D3D12 draws only, so a
  D3D11 splash in a D3D12 title neither uses up the game swapchain's queue window nor turns its NoQueue
  into a rebinding. 5 s of Presents without a queue then split by `Api`: `D3D12` is `NoQueue` (a D3D12
  swapchain whose queue the hook missed, the case early injection exists for); no device at all is
  `NoD3D12Swapchain`, which only a hook from before 2026-10-25 produces (it skipped D3D11 under the
  route). That verdict moves to the first untried stage without the generic route, in ladder order
  (vendor-aware, then vendor-aware + early injection), and takes a restart. Tests: CapFrameX.Test's
  `verify-osd-generic-d3d11.ps1` (hook, x64/x86) and `verify-osd-generic-d3d11-learning.ps1` (real app).
- **Escalation** runs **live** for every bit the hook advertises in `liveReloadCapabilities` (`0xE`: the
  XeSS-FG queue bit, the generic route, the FidelityFX lifecycle switch). `HookCompatibilityChannel` always
  creates the 64-byte V2 mapping (`Local\CfxOsdHookCompatibilityV2_{pid}`, plus the 16-byte V1 one for older
  hooks when flags ≠ None) and `TryPublishStage` rewrites it with a bumped sequence; the hook polls it per
  present, releases its renderer and rebuilds on the new route. The two routing bits only ever turn *on* —
  they neutralize hooks that are already installed, which cannot be undone — so dropping one, early injection
  and the injection delay still need a fresh process: `ScheduleRestart` sets status `RestartPending`, the
  session runs without an overlay, the next stage is persisted as pending and applied on the next
  launch. The session waits up to 3 s for the hook to echo the flags in `AppliedFlags` before it judges the
  new stage; no echo → restart. A stage that stood down or stalled (`ForeignPresenter`, `RendererStalled`)
  continues on the next routing of the same injection timing, vendor-aware → generic → generic without
  the FidelityFX lifecycle hooks, which the hook takes live; only a late stage then falls back to early
  injection. A late launch under an early stage also gets the late run of every early stage after it
  (`HookCompatibilityStagePlanner.Plan`). Until 2026-12-12 an early stage ended the ladder there, and a
  profile with early injection left only early stages after its late run: The Last Caretaker with
  FSR-FG (profile generic + early injection, a FidelityFX replacement swapchain owning presentation)
  asked for a game restart for the very stage that had already run early in that process, while the
  lifecycle switch, the stage meant for that case, was never tried. The hook's `ForeignPresenter` stays
  set until a draw succeeds, a routing bit changes or the runtime gives presentation back, so a
  CapFrameX started next to the game judges its first stage at the first sample by what the resident
  hook saw under the same flags. Tests: `HookCompatibilityStagePlannerTest`
  (`Plan_LateAttachOffersTheLaterRoutesOfAnEarlyProfileWithoutEarlyInjection`,
  `ResolveEscalation_AnEarlyStageThatStoodDownContinuesOnTheLaterEarlyRoutes`),
  `HookCompatibilityProbeSessionTest` (`ForeignPresenterUnderAnEarlyProfileRunLate_…`).
- **A frame-generation switch inside the running game** is the case the ladder alone cannot see: the probe
  settled minutes earlier, and a new runtime taking over presentation stands the hook down for good.
  `TryRearmProbeOnEvidenceChange` re-scans the target's modules while the overlay is down (after
  `ProbeRearmStandDownMs`, then 2, 4, 8, 16 and every 30 s while the stand-down lasts,
  `NextEvidenceRescanIntervalMs`; a provider that takes over presentation loads at the switch, which
  the first scans see; at most `MaxProbeRearmsPerProcess` times) and re-plans through
  `HookCompatibilityStagePlanner.Replan` when the evidence signature really changed. `Replan` keeps the
  stage the hook is running in the ladder and never starts below it, so what the re-probe learns
  describes what is actually in effect. The re-probe lifts the old session's fallback: the fallback
  hides the hook, a hidden hook yields only inconclusive samples, and until 2026-12-12 the new stage
  was therefore never judged and the overlay stayed off until CapFrameX restarted.
- **Status polling**: the timer runs at 1 s and at 250 ms while a session probes or reconfirms. A
  paused target (overlay hidden, hook idle or dormant, no Presents) answers `Inconclusive`, and every
  pause of a learned route turns into a reconfirmation, so such a session is polled at 1 s until it
  resumes (`HookCompatibilityProbeSession.EffectivePollIntervalMs`, applied after every observation).
  Name and path of the target are read once (`TryReadTargetIdentity`; `MainModule` enumerates the
  game's modules) and forgotten with the target.
- **Log lines**: `HookOverlay: compatibility plan for pid …` (evidence, signature, start stage, reason),
  `… compatibility stage k/n (…) … ended with <verdict>: …`, `… learned profile for '<exe>' (…) is now …`.
