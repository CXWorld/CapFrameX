using System.Collections.Generic;
using System.Linq;
using CapFrameX.Contracts.Overlay;
using CapFrameX.OSD.Integration;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace CapFrameX.Test.Integration
{
    /// <summary>
    /// GPU-independent regression for a working DLSS-FG overlay losing presentation when
    /// FSR-FG takes over. Module evidence and native status are synthetic; planning, verdicts,
    /// the manager's rearm gate and the session state machine are production code.
    /// </summary>
    [TestClass]
    public class HookFrameGenerationSwitchTest
    {
        private const int ProcessId = 4242;
        private const string HookHash = "fg-switch-test";
        private const int DlssFg = 1;
        private const int FsrFg = 3;
        private const NativeHookCompatibilityFlags Generic =
            NativeHookCompatibilityFlags.EnableGenericD3D12PresentRoute;
        private const NativeHookCompatibilityFlags GenericWithoutFidelityFx = Generic |
            NativeHookCompatibilityFlags.DisableFidelityFxSwapchainLifecycleHooks;

        [TestMethod]
        [DataRow(true)]
        [DataRow(false)]
        public void DlssToFsrAndBack_AfterLearning_RecoversLiveWithoutGameRestart(
            bool fidelityFxResidentAtPlanTime)
        {
            HookTargetEvidence initialEvidence = Evidence(fidelityFxResidentAtPlanTime);
            HookCompatibilityStagePlan plan = HookCompatibilityStagePlanner.Plan(initialEvidence,
                null, null, HookHash, autoCompatibility: true);
            var session = new HookCompatibilityProbeSession(ProcessId, plan);
            Assert.AreEqual(HookCompatibilityStageId.Generic, session.CurrentStage.Id);
            Assert.AreEqual(fidelityFxResidentAtPlanTime,
                plan.Ladder.Any(stage => stage.Id == HookCompatibilityStageId.GenericNoFfxLifecycle));
            session.OnInjectionSucceeded(1000);

            // DLSS-FG renders long enough to settle the original probe. The bug is after
            // learning, not a provider switch while the initial probe is still running.
            Observe(session, Snapshot(DlssFg, Generic, rendering: true), 2000);
            IReadOnlyList<HookProbeAction> learned = Observe(session,
                Snapshot(DlssFg, Generic, rendering: true),
                2000 + HookCompatibilityVerdictClassifier.ProbeSuccessConfirmMs);
            Assert.AreEqual(HookProbeSettlement.Learned, session.Settlement);
            Assert.IsTrue(learned.Any(action => action.Kind == HookProbeActionKind.Learn));

            // The game enables FSR-FG and a FidelityFX replacement swapchain takes ownership.
            // Either its modules were already known, or they appear only at this switch.
            HookTargetEvidence fsrEvidence = Evidence(fidelityFx: true);
            var fsrStandDown = Snapshot(FsrFg, Generic, rendering: false);
            ulong switchTickMs = 6000;
            IReadOnlyList<HookProbeAction> actions = Observe(session, fsrStandDown, switchTickMs);

            if (!fidelityFxResidentAtPlanTime)
            {
                Assert.AreNotEqual(initialEvidence.Signature, fsrEvidence.Signature);
                HookCompatibilityStagePlan refreshed = HookCompatibilityStagePlanner.Replan(
                    fsrEvidence, null, null, HookHash, true, session.CurrentStage);
                HookCompatibilityStage next = refreshed.Ladder.Single(stage =>
                    stage.Id == HookCompatibilityStageId.GenericNoFfxLifecycle &&
                    !stage.RequiresEarlyInjection);
                Assert.IsTrue(HookCompatibilityStagePlanner.CanEscalateLive(
                    session.CurrentStage, next, fsrStandDown),
                    "The newly discovered FidelityFX-free route is live-applicable on this hook.");

                // Regression: the old ladder schedules Generic+early, then the manager rejects
                // RestartPending before scanning the newly loaded modules. Do not bypass that
                // production gate with an unconditional manual re-plan in the test.
                Assert.IsTrue(HookOverlayManager.CanRearmProbeForChangedEvidence(session.Settlement),
                    $"New FSR evidence must permit re-planning the running hook, but the manager " +
                    $"rejects {session.Settlement} (pending: {session.PendingStage?.Key}).");

                session = new HookCompatibilityProbeSession(ProcessId, refreshed);
                switchTickMs += HookOverlayManager.ProbeRearmStandDownMs;
                session.OnInjectionSucceeded(switchTickMs);
                actions = Observe(session, fsrStandDown, switchTickMs);
            }

            Assert.IsFalse(session.RestartPending, "Switching providers must not require a game restart.");
            Assert.IsFalse(actions.Any(action => action.Kind == HookProbeActionKind.ScheduleRestart));
            Assert.AreEqual(HookCompatibilityStageId.GenericNoFfxLifecycle, session.CurrentStage.Id);
            Assert.IsTrue(actions.Any(action => action.Kind == HookProbeActionKind.EscalateLive));
            Assert.AreEqual(GenericWithoutFidelityFx,
                actions.Single(action => action.Kind == HookProbeActionKind.PublishStage).Stage.Flags);

            // A last sample from the old route must not fail the requested route before its echo.
            Assert.AreEqual(0, Observe(session, fsrStandDown, switchTickMs + 250).Count);
            Assert.IsTrue(session.Observing);
            ulong appliedTickMs = switchTickMs + 500;
            var fsrRendering = Snapshot(FsrFg, GenericWithoutFidelityFx, rendering: true);
            Observe(session, fsrRendering, appliedTickMs);
            IReadOnlyList<HookProbeAction> recovered = Observe(session, fsrRendering,
                appliedTickMs + HookCompatibilityVerdictClassifier.ProbeSuccessConfirmMs);
            Assert.AreEqual(HookProbeSettlement.Learned, session.Settlement);
            Assert.IsTrue(recovered.Any(action => action.Kind == HookProbeActionKind.Learn &&
                action.Stage.Id == HookCompatibilityStageId.GenericNoFfxLifecycle));
            Assert.IsNull(session.FallbackReason);

            // Switching back to DLSS keeps the compatible native route; live-only routing bits
            // must not be removed just because the frame-generation provider changed again.
            IReadOnlyList<HookProbeAction> backToDlss = Observe(session,
                Snapshot(DlssFg, GenericWithoutFidelityFx, rendering: true), appliedTickMs + 4000);
            Assert.AreEqual(0, backToDlss.Count);
            Assert.AreEqual(HookProbeSettlement.Learned, session.Settlement);
            Assert.AreEqual(GenericWithoutFidelityFx, session.CurrentStage.Flags);
        }

        [TestMethod]
        public void DrawsThroughTheFidelityFxProxy_VerifyAGenericStage()
        {
            // The Last Caretaker on 2026-12-12: injected early under its profile (generic + early
            // injection), FSR-FG's replacement swapchain owned presentation from the start, and the
            // hook drew through that proxy on the queue it captured at creation. The generic route
            // never drew, so the stage never verified, and the first ResizeBuffers after its budget
            // failed it with RendererStalled.
            var catalog = new HookCompatibilityProfile("VoyageSteam-Win64-Shipping.exe",
                enableXeFgNativePresentQueueRoute: false, enableGenericD3D12PresentRoute: true,
                disableFidelityFxSwapchainLifecycleHooks: false, System.TimeSpan.Zero,
                earlyInjectionModule: "d3d12.dll", source: "test");
            HookTargetEvidence gateOnly = HookCompatibilityStagePlannerTest.Evidence(d3d12: true,
                attach: HookAttachMode.Early);

            foreach (int routeSource in new[] { FidelityFxProxyRoute, NativeRoute })
            {
                HookCompatibilityStagePlan plan = HookCompatibilityStagePlanner.Plan(gateOnly,
                    catalog, null, HookHash, autoCompatibility: true);
                var session = new HookCompatibilityProbeSession(ProcessId, plan);
                Assert.AreEqual("Generic+early", session.CurrentStage.Key);
                session.OnInjectionSucceeded(1000);

                // Frame generation was off: the proxy passes every frame through, so a draw on its
                // Present is on every displayed frame.
                NativeHookStatusSnapshot drawing = ProxyDraws(FrameGenerationOff);
                IReadOnlyList<HookProbeAction> actions = new List<HookProbeAction>();
                for (ulong now = 1500; now <= 1500 + 2 * HookCompatibilityVerdictClassifier.ProbeSuccessConfirmMs;
                     now += 250)
                    actions = actions.Concat(Observe(session, drawing, now, routeSource)).ToList();

                if (routeSource == FidelityFxProxyRoute)
                {
                    Assert.AreEqual(HookProbeSettlement.Learned, session.Settlement,
                        "Confirmed draws through the FidelityFX proxy prove the generic stage.");
                    Assert.IsTrue(actions.Any(action => action.Kind == HookProbeActionKind.Learn &&
                        action.Stage.Key == "Generic+early"));
                }
                else
                {
                    // Draws of the native route are the generic route's own: without its coverage
                    // they prove nothing yet.
                    Assert.AreEqual(HookProbeSettlement.None, session.Settlement);
                    Assert.IsFalse(actions.Any(action => action.Kind == HookProbeActionKind.Learn));
                }
            }
        }

        [TestMethod]
        [DataRow(true)]
        [DataRow(false)]
        public void DrawsThroughTheFidelityFxProxy_MoveToTheRuntimesPresentsOnceFramesAreGenerated(
            bool fidelityFxKnownAtPlanTime)
        {
            // The same game an hour later: FSR frame generation switched on in its menu. The hook
            // kept drawing through the proxy, 160 times beside 320 displayed frames in two seconds,
            // and the overlay flickered. The early attach of one launch scanned the modules after
            // the game had loaded FidelityFX, another before it, which left a ladder of one stage.
            HookCompatibilityProbeSession session = LearnedThroughTheProxy(fidelityFxKnownAtPlanTime);
            Assert.AreEqual(fidelityFxKnownAtPlanTime ? 2 : 1, session.StageCount);

            // A context rebuild switches the frame generation off and on within milliseconds, and
            // a switch that lasts shorter than the confirmation changes nothing.
            ulong now = 10000;
            Assert.AreEqual(0, Observe(session, ProxyDraws(FrameGenerationOn), now,
                FidelityFxProxyRoute).Count);
            Assert.AreEqual(0, Observe(session, ProxyDraws(FrameGenerationOff), now += 1000,
                FidelityFxProxyRoute).Count);
            Assert.AreEqual(HookProbeSettlement.Learned, session.Settlement);

            IReadOnlyList<HookProbeAction> actions = new List<HookProbeAction>();
            ulong switchedOn = now += 1000;
            for (; now < switchedOn + HookCompatibilityVerdictClassifier.ProbeBeforeFrameGenerationMs;
                 now += 250)
                actions = actions.Concat(Observe(session, ProxyDraws(FrameGenerationOn), now,
                    FidelityFxProxyRoute)).ToList();
            Assert.AreEqual(0, actions.Count, "The draws have to last before the stage ends.");

            actions = Observe(session, ProxyDraws(FrameGenerationOn), now, FidelityFxProxyRoute);
            Assert.AreEqual(HookCompatibilityVerdict.DrawsBeforeFrameGeneration,
                actions.Single(action => action.Kind == HookProbeActionKind.LogVerdict).Verdict);
            Assert.IsTrue(actions.Any(action => action.Kind == HookProbeActionKind.EscalateLive));
            Assert.IsFalse(actions.Any(action => action.Kind == HookProbeActionKind.ScheduleRestart));
            Assert.IsFalse(actions.Any(action => action.Kind == HookProbeActionKind.SetFallback &&
                action.Reason != null), "The overlay stays on while the hook changes its route.");
            Assert.AreEqual(GenericWithoutFidelityFx,
                actions.Single(action => action.Kind == HookProbeActionKind.PublishStage).Stage.Flags);
            Assert.AreEqual("GenericNoFfxLifecycle+early", session.CurrentStage.Key);
            Assert.AreEqual(2, session.StageCount);

            // The hook echoes the flags and draws on the Presents of the runtime: its coverage
            // counts again, and the stage is learned for the next launch.
            NativeHookStatusSnapshot native = Snapshot(FsrFg, GenericWithoutFidelityFx,
                rendering: true);
            Observe(session, native, now += 500);
            IReadOnlyList<HookProbeAction> learned = Observe(session, native,
                now + HookCompatibilityVerdictClassifier.ProbeSuccessConfirmMs);
            Assert.AreEqual(HookProbeSettlement.Learned, session.Settlement);
            Assert.IsTrue(learned.Any(action => action.Kind == HookProbeActionKind.Learn &&
                action.Stage.Key == "GenericNoFfxLifecycle+early"));
        }

        [TestMethod]
        public void DrawsThroughTheFidelityFxProxy_StayWithoutAStageTheHookCanTakeLive()
        {
            // A restart or no overlay at all would be worse than an overlay the generated frames
            // show unreliably: a hook that cannot switch the lifecycle hooks off live keeps drawing.
            HookCompatibilityProbeSession session = LearnedThroughTheProxy(fidelityFxKnownAtPlanTime: true);
            NativeHookStatusSnapshot generating = ProxyDraws(FrameGenerationOn);
            generating.LiveReloadCapabilities = 0;

            IReadOnlyList<HookProbeAction> actions = new List<HookProbeAction>();
            for (ulong now = 10000;
                 now <= 10000 + 2 * HookCompatibilityVerdictClassifier.ProbeBeforeFrameGenerationMs;
                 now += 250)
                actions = actions.Concat(Observe(session, generating, now, FidelityFxProxyRoute)).ToList();

            Assert.AreEqual(0, actions.Count);
            Assert.AreEqual(HookProbeSettlement.Learned, session.Settlement);
            Assert.AreEqual("Generic+early", session.CurrentStage.Key);
        }

        // The Last Caretaker's profile, injected early, drawing through the FidelityFX proxy
        // with frame generation off until the stage is learned.
        private static HookCompatibilityProbeSession LearnedThroughTheProxy(
            bool fidelityFxKnownAtPlanTime)
        {
            var catalog = new HookCompatibilityProfile("VoyageSteam-Win64-Shipping.exe",
                enableXeFgNativePresentQueueRoute: false, enableGenericD3D12PresentRoute: true,
                disableFidelityFxSwapchainLifecycleHooks: false, System.TimeSpan.Zero,
                earlyInjectionModule: "d3d12.dll", source: "test");
            HookTargetEvidence evidence = HookCompatibilityStagePlannerTest.Evidence(
                ffxFg: fidelityFxKnownAtPlanTime, d3d12: true, attach: HookAttachMode.Early);
            var session = new HookCompatibilityProbeSession(ProcessId,
                HookCompatibilityStagePlanner.Plan(evidence, catalog, null, HookHash,
                    autoCompatibility: true));
            Assert.AreEqual("Generic+early", session.CurrentStage.Key);
            session.OnInjectionSucceeded(1000);
            for (ulong now = 1500; now <= 1500 + 2 * HookCompatibilityVerdictClassifier.ProbeSuccessConfirmMs;
                 now += 250)
                Observe(session, ProxyDraws(FrameGenerationOff), now, FidelityFxProxyRoute);
            Assert.AreEqual(HookProbeSettlement.Learned, session.Settlement);
            return session;
        }

        // The hook draws through the FidelityFX proxy on its creation queue: the generic route
        // itself never draws, so it has no coverage.
        private static NativeHookStatusSnapshot ProxyDraws(int frameGenerationActivity)
        {
            NativeHookStatusSnapshot drawing = Snapshot(FsrFg, Generic, rendering: true);
            drawing.CoverageAttempts = 0;
            drawing.CoverageSubmitted = 0;
            drawing.QueueState = NativeHookQueueState.Explicit;
            drawing.FgActivity = frameGenerationActivity;
            drawing.FgAuthoritative = false;
            return drawing;
        }

        // FrameGenerationActivity, as the hook publishes it.
        private const int FrameGenerationOff = 1;
        private const int FrameGenerationOn = 2;

        // OverlayPresentSource + 1, as the hook stamps its draws.
        private const int NativeRoute = 1;
        private const int FidelityFxProxyRoute = 3;

        private static HookTargetEvidence Evidence(bool fidelityFx)
            => HookCompatibilityStagePlannerTest.Evidence(streamline: true, dlssg: true,
                ffxFg: fidelityFx, loaderCopies: fidelityFx ? 1 : 0, d3d12: true,
                attach: HookAttachMode.Late);

        private static IReadOnlyList<HookProbeAction> Observe(HookCompatibilityProbeSession session,
            NativeHookStatusSnapshot snapshot, ulong nowTickMs, int routeSource = NativeRoute)
        {
            snapshot.LastHeartbeatTickMs = (long)nowTickMs;
            if ((snapshot.Flags & NativeHookStatusFlags.Rendered) != 0)
            {
                snapshot.Progress = new HookRenderProgress
                {
                    Generation = 1, Presents = nowTickMs, Draws = nowTickMs,
                    LastDrawTickMs = (long)nowTickMs, RouteSource = routeSource,
                    AppliedFlags = snapshot.AppliedFlags, AppliedSequence = snapshot.AppliedSequence
                };
            }
            HookOverlayStatus status = HookOverlayStatusEvaluator.EvaluateNative(ProcessId,
                "DXGI", snapshot, nowTickMs);
            return session.Observe(true, snapshot, status.State, nowTickMs);
        }

        private static NativeHookStatusSnapshot Snapshot(int technology,
            NativeHookCompatibilityFlags appliedFlags, bool rendering)
        {
            NativeHookStatusFlags flags = NativeHookStatusFlags.Loaded |
                NativeHookStatusFlags.HooksArmed | NativeHookStatusFlags.PresentSeen;
            flags |= rendering
                ? NativeHookStatusFlags.Visible | NativeHookStatusFlags.RendererReady |
                  NativeHookStatusFlags.MetricsConnected | NativeHookStatusFlags.Rendered
                : NativeHookStatusFlags.ForeignPresenter;
            return new NativeHookStatusSnapshot
            {
                Version = HookStatusProbe.Version2,
                Flags = flags,
                Api = NativeHookApi.D3D12,
                InstallPhase = NativeHookInstallPhase.Done,
                AppliedFlags = (uint)appliedFlags,
                LiveReloadCapabilities = 0xE,
                CompatChannelVersion = 2,
                CoverageAttempts = 20,
                CoverageSubmitted = 10,
                FgTechnology = technology,
                FgActivity = 2,
                FgAuthoritative = true,
                StreamlineDlssgMode = technology == DlssFg ? 2 : 1,
                QueueState = NativeHookQueueState.Observed,
                LastDeclineReason = rendering ? NativeHookDeclineReason.None :
                    NativeHookDeclineReason.FidelityFxOwnsPresentation
            };
        }
    }
}
