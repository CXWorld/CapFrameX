using System;
using System.Collections.Generic;
using System.Linq;
using CapFrameX.Contracts.Overlay;
using CapFrameX.OSD.Integration;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace CapFrameX.Test.Integration
{
    [TestClass]
    public class HookCompatibilityProbeSessionTest
    {
        private const NativeHookStatusFlags Armed =
            NativeHookStatusFlags.Loaded | NativeHookStatusFlags.HooksArmed;
        private const NativeHookStatusFlags Ready = Armed | NativeHookStatusFlags.PresentSeen |
            NativeHookStatusFlags.Visible | NativeHookStatusFlags.RendererReady |
            NativeHookStatusFlags.MetricsConnected | NativeHookStatusFlags.Rendered;

        [TestMethod]
        public void ForeignPresenterOnVendorAware_SchedulesAGenericRestart()
        {
            HookCompatibilityProbeSession session = Session(streamline: true);
            session.OnInjectionSucceeded(1000);
            var foreign = new NativeHookStatusSnapshot { Version = 2, Flags = Armed | NativeHookStatusFlags.PresentSeen | NativeHookStatusFlags.ForeignPresenter };

            IReadOnlyList<HookProbeAction> actions = ObserveRendering(session, true, foreign,
                EHookOverlayStatus.Initializing, 2000);

            Assert.IsTrue(session.RestartPending);
            Assert.AreEqual(HookCompatibilityStageId.Generic, session.PendingStage.Id);
            CollectionAssert.AreEqual(
                new[] { HookProbeActionKind.LogVerdict, HookProbeActionKind.ScheduleRestart,
                        HookProbeActionKind.SetFallback, HookProbeActionKind.SetPollInterval },
                actions.Select(a => a.Kind).ToArray());
            StringAssert.Contains(session.FallbackReason, "restart the game to apply compatibility stage 2/");
            StringAssert.Contains(session.FallbackReason, "generic D3D12");
            Assert.IsFalse(session.Observing);
        }

        [TestMethod]
        public void ForeignPresenterOnVendorAware_EscalatesLiveWhenTheHookAdvertisesIt()
        {
            HookCompatibilityProbeSession session = Session(streamline: true);
            session.OnInjectionSucceeded(1000);
            var foreign = new NativeHookStatusSnapshot
            {
                Version = 2,
                LiveReloadCapabilities = 0x6,
                Flags = Armed | NativeHookStatusFlags.PresentSeen | NativeHookStatusFlags.ForeignPresenter
            };

            IReadOnlyList<HookProbeAction> actions = ObserveRendering(session, true, foreign,
                EHookOverlayStatus.Initializing, 2000);

            Assert.IsFalse(session.RestartPending);
            Assert.IsTrue(session.Observing);
            Assert.AreEqual(HookCompatibilityStageId.Generic, session.CurrentStage.Id);
            CollectionAssert.AreEqual(
                new[] { HookProbeActionKind.LogVerdict, HookProbeActionKind.EscalateLive,
                        HookProbeActionKind.PublishStage, HookProbeActionKind.SetFallback },
                actions.Select(a => a.Kind).ToArray());
            Assert.IsNull(session.FallbackReason);

            // Until the hook echoes the new flags the old stand-down is not a verdict.
            Assert.AreEqual(0, ObserveRendering(session, true, foreign, EHookOverlayStatus.Initializing, 2300).Count);
            Assert.IsFalse(session.RestartPending);

            // Echo: the generic route is in effect; a clean sample sequence then confirms it.
            var applied = new NativeHookStatusSnapshot
            {
                Version = 2,
                LiveReloadCapabilities = 0x6,
                AppliedFlags = (uint)NativeHookCompatibilityFlags.EnableGenericD3D12PresentRoute,
                Flags = Ready,
                CoverageSubmitted = 3
            };
            Assert.AreEqual(0, ObserveRendering(session, true, applied, EHookOverlayStatus.Active, 2600).Count);
            Assert.AreEqual(0, ObserveRendering(session, true, applied, EHookOverlayStatus.Active, 3000).Count);
            IReadOnlyList<HookProbeAction> learned = ObserveRendering(session, true, applied,
                EHookOverlayStatus.Active, 3000 + HookCompatibilityVerdictClassifier.ProbeSuccessConfirmMs);
            Assert.AreEqual(HookProbeSettlement.Learned, session.Settlement);
            Assert.IsTrue(learned.Any(a => a.Kind == HookProbeActionKind.Learn &&
                                           a.Stage.Id == HookCompatibilityStageId.Generic));
        }

        [TestMethod]
        public void ForeignPresenterOnGeneric_EscalatesLiveToTheFidelityFxFreeStage()
        {
            // The mid-session case: a FidelityFX replacement swapchain takes presentation over
            // while the generic route is already running. A hook that advertises the lifecycle
            // bit can drop that claim in place, so this must not end in a restart.
            HookTargetEvidence evidence = HookCompatibilityStagePlannerTest.Evidence(
                streamline: true, ffxFg: true, d3d12: true, attach: HookAttachMode.Late);
            HookCompatibilityStagePlan plan = HookCompatibilityStagePlanner.Plan(evidence, null,
                null, "hash", autoCompatibility: true);
            var session = new HookCompatibilityProbeSession(4242, plan);
            Assert.AreEqual(HookCompatibilityStageId.Generic, session.CurrentStage.Id);
            session.OnInjectionSucceeded(1000);

            var standDown = new NativeHookStatusSnapshot
            {
                Version = 2,
                LiveReloadCapabilities = 0xE,
                AppliedFlags = (uint)NativeHookCompatibilityFlags.EnableGenericD3D12PresentRoute,
                Flags = Armed | NativeHookStatusFlags.PresentSeen |
                        NativeHookStatusFlags.ForeignPresenter
            };

            IReadOnlyList<HookProbeAction> actions = ObserveRendering(session, true, standDown,
                EHookOverlayStatus.Initializing, 2000);

            Assert.IsFalse(session.RestartPending);
            Assert.AreEqual(HookCompatibilityStageId.GenericNoFfxLifecycle,
                session.CurrentStage.Id);
            CollectionAssert.AreEqual(
                new[] { HookProbeActionKind.LogVerdict, HookProbeActionKind.EscalateLive,
                        HookProbeActionKind.PublishStage, HookProbeActionKind.SetFallback },
                actions.Select(a => a.Kind).ToArray());

            // Only once the hook echoes both routing bits is the new stage judged on its own.
            var applied = new NativeHookStatusSnapshot
            {
                Version = 2,
                LiveReloadCapabilities = 0xE,
                AppliedFlags = (uint)(NativeHookCompatibilityFlags.EnableGenericD3D12PresentRoute |
                    NativeHookCompatibilityFlags.DisableFidelityFxSwapchainLifecycleHooks),
                Flags = Ready,
                CoverageSubmitted = 5
            };
            Assert.AreEqual(0,
                ObserveRendering(session, true, applied, EHookOverlayStatus.Active, 2500).Count);
            IReadOnlyList<HookProbeAction> learned = ObserveRendering(session, true, applied,
                EHookOverlayStatus.Active,
                2500 + HookCompatibilityVerdictClassifier.ProbeSuccessConfirmMs);
            Assert.AreEqual(HookProbeSettlement.Learned, session.Settlement);
            Assert.IsTrue(learned.Any(a => a.Kind == HookProbeActionKind.Learn &&
                a.Stage.Id == HookCompatibilityStageId.GenericNoFfxLifecycle));
        }

        [TestMethod]
        public void ForeignPresenterUnderAnEarlyProfileRunLate_EscalatesLiveInsteadOfAskingForARestart()
        {
            // The Last Caretaker on 2026-12-12: CapFrameX started next to the running game, whose
            // profile is generic + early injection, and the resident hook had stood down under FSR-FG
            // on the generic route. The session asked for a restart for generic + early injection.
            var catalog = new HookCompatibilityProfile("VoyageSteam-Win64-Shipping.exe",
                enableXeFgNativePresentQueueRoute: false, enableGenericD3D12PresentRoute: true,
                disableFidelityFxSwapchainLifecycleHooks: false, TimeSpan.Zero,
                earlyInjectionModule: "d3d12.dll", source: "test");
            HookCompatibilityStagePlan plan = HookCompatibilityStagePlanner.Plan(
                HookCompatibilityStagePlannerTest.Evidence(xefg: true, ffxFg: true, d3d12: true,
                    attach: HookAttachMode.Late), catalog, null, "hash", true);
            var session = new HookCompatibilityProbeSession(17120, plan);
            Assert.AreEqual("Generic", session.CurrentStage.Key);
            session.OnInjectionSucceeded(1000);

            var standDown = new NativeHookStatusSnapshot
            {
                Version = 2,
                LiveReloadCapabilities = 0xE,
                AppliedFlags = (uint)NativeHookCompatibilityFlags.EnableGenericD3D12PresentRoute,
                Api = NativeHookApi.D3D12,
                LastDeclineReason = NativeHookDeclineReason.FidelityFxOwnsPresentation,
                Flags = Armed | NativeHookStatusFlags.PresentSeen | NativeHookStatusFlags.ForeignPresenter
            };
            IReadOnlyList<HookProbeAction> actions = ObserveRendering(session, true, standDown,
                EHookOverlayStatus.Initializing, 1010);

            Assert.IsFalse(session.RestartPending);
            Assert.AreEqual("GenericNoFfxLifecycle", session.CurrentStage.Key);
            Assert.AreEqual(2, session.StageNumber);
            CollectionAssert.AreEqual(
                new[] { HookProbeActionKind.LogVerdict, HookProbeActionKind.EscalateLive,
                        HookProbeActionKind.PublishStage, HookProbeActionKind.SetFallback },
                actions.Select(a => a.Kind).ToArray());
            Assert.AreEqual(HookCompatibilityStageId.GenericNoFfxLifecycle,
                actions.Single(a => a.Kind == HookProbeActionKind.PublishStage).Stage.Id);

            // If that stage stands down as well, the restart for early injection follows.
            var applied = standDown;
            applied.AppliedFlags = (uint)(NativeHookCompatibilityFlags.EnableGenericD3D12PresentRoute |
                NativeHookCompatibilityFlags.DisableFidelityFxSwapchainLifecycleHooks);
            ObserveRendering(session, true, applied, EHookOverlayStatus.Initializing, 1300);
            Assert.IsTrue(session.RestartPending);
            Assert.AreEqual("GenericNoFfxLifecycle+early", session.PendingStage.Key);
        }

        [TestMethod]
        public void LiveEscalation_FallsBackToARestartWhenTheHookNeverEchoes()
        {
            HookCompatibilityProbeSession session = Session(streamline: true);
            session.OnInjectionSucceeded(1000);
            var foreign = new NativeHookStatusSnapshot
            {
                Version = 2,
                LiveReloadCapabilities = 0x6,
                Flags = Armed | NativeHookStatusFlags.PresentSeen | NativeHookStatusFlags.ForeignPresenter
            };
            ObserveRendering(session, true, foreign, EHookOverlayStatus.Initializing, 2000);

            IReadOnlyList<HookProbeAction> actions = ObserveRendering(session, true, foreign,
                EHookOverlayStatus.Initializing, 2000 + HookCompatibilityProbeSession.LiveApplyGraceMs);

            Assert.IsTrue(session.RestartPending);
            Assert.AreEqual(HookCompatibilityStageId.Generic, session.PendingStage.Id);
            Assert.IsTrue(actions.Any(a => a.Kind == HookProbeActionKind.ScheduleRestart));
            StringAssert.Contains(session.FallbackReason, "did not apply the live stage change");
        }

        [TestMethod]
        public void Success_LearnsTheStageAndClearsTheFallback()
        {
            HookCompatibilityProbeSession session = Session(streamline: true);
            session.OnInjectionSucceeded(1000);
            var active = new NativeHookStatusSnapshot { Version = 2, Flags = Ready, CoverageSubmitted = 5 };

            Assert.AreEqual(0, ObserveRendering(session, true, active, EHookOverlayStatus.Active, 1500).Count);
            IReadOnlyList<HookProbeAction> actions = ObserveRendering(session, true, active,
                EHookOverlayStatus.Active, 1500 + HookCompatibilityVerdictClassifier.ProbeSuccessConfirmMs);

            Assert.AreEqual(HookProbeSettlement.Learned, session.Settlement);
            Assert.IsTrue(actions.Any(a => a.Kind == HookProbeActionKind.Learn));
            Assert.IsTrue(actions.Any(a => a.Kind == HookProbeActionKind.SetFallback && a.Reason == null));
            Assert.IsNull(session.FallbackReason);
        }

        [TestMethod]
        public void LastStageFailure_GivesUpAndMarksTheLadderExhausted()
        {
            HookCompatibilityProbeSession session = Session(streamline: false, d3d12: true);
            // Ladder without FG evidence: vendor-aware and generic only; start generic.
            Assert.AreEqual(2, session.StageCount);
            session.OnInjectionSucceeded(1000);
            var hidden = new NativeHookStatusSnapshot { Version = 2, Flags = Armed | NativeHookStatusFlags.PresentSeen | NativeHookStatusFlags.Visible };

            IReadOnlyList<HookProbeAction> first = ObserveRendering(session, true, hidden,
                EHookOverlayStatus.Initializing, 2000);
            IReadOnlyList<HookProbeAction> stalled = ObserveRendering(session, true, hidden,
                EHookOverlayStatus.Initializing, 2000 + HookOverlayManager.HookRendererReadyTimeoutMs);

            Assert.AreEqual(0, first.Count);
            Assert.IsTrue(session.RestartPending, "vendor-aware escalates to generic first");
            Assert.AreEqual(HookCompatibilityStageId.Generic, session.PendingStage.Id);
            Assert.IsTrue(stalled.Any(a => a.Kind == HookProbeActionKind.ScheduleRestart));
        }

        [TestMethod]
        public void GenericWithoutFurtherStages_GivesUpExhausted()
        {
            HookTargetEvidence evidence = HookCompatibilityStagePlannerTest.Evidence(d3d12: true);
            HookCompatibilityStagePlan plan = HookCompatibilityStagePlanner.Plan(evidence, null,
                null, "hash", true);
            var pendingEntry = HookCompatibilityStagePlannerTest.Entry(
                HookCompatibilityStageId.VendorAware, false, "hash");
            pendingEntry.SetPending(HookCompatibilityStage.Create(HookCompatibilityStageId.Generic), "r");
            plan = HookCompatibilityStagePlanner.Plan(evidence, null, pendingEntry, "hash", true);
            var session = new HookCompatibilityProbeSession(42, plan);
            Assert.AreEqual(HookCompatibilityStageId.Generic, session.CurrentStage.Id);
            session.OnInjectionSucceeded(1000);
            var foreign = new NativeHookStatusSnapshot { Version = 2, Flags = Armed | NativeHookStatusFlags.PresentSeen | NativeHookStatusFlags.ForeignPresenter };

            IReadOnlyList<HookProbeAction> actions = ObserveRendering(session, true, foreign,
                EHookOverlayStatus.Initializing, 2000);

            Assert.AreEqual(HookProbeSettlement.GaveUp, session.Settlement);
            HookProbeAction giveUp = actions.Single(a => a.Kind == HookProbeActionKind.GiveUp);
            Assert.IsTrue(giveUp.Exhausted);
            StringAssert.Contains(session.FallbackReason, "no further compatibility stage");
        }

        [TestMethod]
        public void StatusTimeout_IsRetriedOnceThenGivenUpWithoutExhausting()
        {
            HookCompatibilityProbeSession session = Session(streamline: true);
            session.OnInjectionSucceeded(1000);

            IReadOnlyList<HookProbeAction> first = ObserveRendering(session, false, default, null,
                1000 + HookOverlayManager.HookHandshakeTimeoutMs);
            Assert.IsTrue(session.RestartPending);
            Assert.AreEqual(session.CurrentStage.Key, session.PendingStage.Key);
            Assert.IsTrue(first.Any(a => a.Kind == HookProbeActionKind.ScheduleRestart));

            // Same session, fresh injection, same silence.
            session.OnInjectionSucceeded(10000);
            IReadOnlyList<HookProbeAction> second = ObserveRendering(session, false, default, null,
                10000 + HookOverlayManager.HookHandshakeTimeoutMs);
            Assert.AreEqual(HookProbeSettlement.GaveUp, session.Settlement);
            Assert.IsFalse(second.Single(a => a.Kind == HookProbeActionKind.GiveUp).Exhausted);
        }

        [TestMethod]
        public void LegacyMode_OnlySetsAndClearsTheFallbackReason()
        {
            HookCompatibilityStagePlan plan = HookCompatibilityStagePlanner.Plan(
                HookCompatibilityStagePlannerTest.Evidence(streamline: true, d3d12: true), null,
                null, "hash", autoCompatibility: false);
            var session = new HookCompatibilityProbeSession(42, plan);
            session.OnInjectionSucceeded(1000);
            var foreign = new NativeHookStatusSnapshot { Version = 2, Flags = Armed | NativeHookStatusFlags.PresentSeen | NativeHookStatusFlags.ForeignPresenter };
            var active = new NativeHookStatusSnapshot { Version = 2, Flags = Ready };

            IReadOnlyList<HookProbeAction> failed = ObserveRendering(session, true, foreign,
                EHookOverlayStatus.Initializing, 2000);
            Assert.AreEqual(1, failed.Count);
            Assert.AreEqual(HookProbeActionKind.SetFallback, failed[0].Kind);
            StringAssert.Contains(failed[0].Reason, "frame-generation runtime");
            Assert.IsFalse(session.RestartPending);

            // The FG toggle went off in-game: the reason clears once the hook renders again.
            ObserveRendering(session, true, active, EHookOverlayStatus.Active, 3000);
            IReadOnlyList<HookProbeAction> recovered = ObserveRendering(session, true, active,
                EHookOverlayStatus.Active, 3000 + HookCompatibilityVerdictClassifier.ProbeSuccessConfirmMs);
            Assert.IsTrue(recovered.Any(a => a.Kind == HookProbeActionKind.SetFallback && a.Reason == null));
            Assert.IsFalse(recovered.Any(a => a.Kind == HookProbeActionKind.Learn));
        }

        [TestMethod]
        public void RestartPending_TakesARecoveryInsteadOfInsistingOnTheRestart()
        {
            HookCompatibilityProbeSession session = Session(streamline: true);
            session.OnInjectionSucceeded(1000);
            var foreign = new NativeHookStatusSnapshot { Version = 2, Flags = Armed | NativeHookStatusFlags.PresentSeen | NativeHookStatusFlags.ForeignPresenter };
            var active = new NativeHookStatusSnapshot { Version = 2, Flags = Ready };
            ObserveRendering(session, true, foreign, EHookOverlayStatus.Initializing, 2000);
            Assert.IsTrue(session.RestartPending);

            ObserveRendering(session, true, active, EHookOverlayStatus.Active, 3000);
            IReadOnlyList<HookProbeAction> actions = ObserveRendering(session, true, active,
                EHookOverlayStatus.Active, 3000 + HookCompatibilityVerdictClassifier.ProbeSuccessConfirmMs);

            Assert.AreEqual(HookProbeSettlement.Learned, session.Settlement);
            Assert.IsNull(session.PendingStage);
            Assert.IsTrue(actions.Any(a => a.Kind == HookProbeActionKind.Learn));
        }

        [TestMethod]
        public void InconclusiveSamples_PauseTheStageBudget()
        {
            HookCompatibilityProbeSession session = Session(streamline: true);
            session.OnInjectionSucceeded(1000);
            var idle = new NativeHookStatusSnapshot { Version = 2, Flags = Armed | NativeHookStatusFlags.PresentSeen };

            ObserveRendering(session, true, idle, EHookOverlayStatus.Idle, 1000 + HookCompatibilityVerdictClassifier.ProbeStageBudgetMs);
            ObserveRendering(session, true, idle, EHookOverlayStatus.Idle, 2000 + HookCompatibilityVerdictClassifier.ProbeStageBudgetMs);

            Assert.IsTrue(session.Observing);
            Assert.AreEqual(HookCompatibilityVerdict.Inconclusive, session.LastVerdict);
            Assert.AreEqual((long)HookCompatibilityVerdictClassifier.ProbeStageBudgetMs,
                session.RemainingBudgetMs(2000 + HookCompatibilityVerdictClassifier.ProbeStageBudgetMs));
        }

        [TestMethod]
        public void TitleThatIsStillLoading_KeepsItsStageWhilePresentMonSeesNoPresents()
        {
            // Metro 2033 Redux: the hook is armed 11 s into the process, the first Present follows
            // 42 s later. Neither the 15 s first-Present timeout nor the 20 s stage budget may
            // fail the stage while the title presents nothing the hook could have missed.
            HookCompatibilityProbeSession session = Session(streamline: true);
            session.OnInjectionSucceeded(1000);
            var waiting = new NativeHookStatusSnapshot { Version = 2, Flags = Armed };

            foreach (ulong now in new ulong[] { 2000, 17000, 30000, 70000 })
            {
                Assert.AreEqual(0, session.Observe(true, waiting, EHookOverlayStatus.Waiting, now,
                    targetPresenting: false).Count, $"at {now} ms");
                Assert.AreEqual(HookCompatibilityVerdict.Inconclusive, session.LastVerdict);
            }
            Assert.IsTrue(session.Observing);
            Assert.AreEqual(HookProbeSettlement.None, session.Settlement);
            Assert.AreEqual(HookCompatibilityStageId.VendorAware, session.CurrentStage.Id);
            Assert.AreEqual((long)HookCompatibilityVerdictClassifier.ProbeStageBudgetMs,
                session.RemainingBudgetMs(70000), "the UI budget stays paused");

            // The title finally presents and the unchanged first stage renders: it is the verified one.
            var ready = new NativeHookStatusSnapshot { Version = 2, Flags = Ready };
            Assert.AreEqual(0, ObserveRendering(session, true, ready, EHookOverlayStatus.Active, 71000).Count);
            IReadOnlyList<HookProbeAction> actions = ObserveRendering(session, true, ready,
                EHookOverlayStatus.Active, 71000 + HookCompatibilityVerdictClassifier.ProbeSuccessConfirmMs);
            Assert.AreEqual(HookProbeSettlement.Learned, session.Settlement);
            Assert.IsTrue(actions.Any(a => a.Kind == HookProbeActionKind.Learn &&
                a.Stage.Id == HookCompatibilityStageId.VendorAware));
        }

        [TestMethod]
        public void NoPresent_StillEscalatesWhilePresentMonSeesThePresents()
        {
            // The case the timeout exists for: the title presents, the hook sees nothing.
            HookCompatibilityProbeSession session = Session(streamline: true);
            session.OnInjectionSucceeded(1000);
            var waiting = new NativeHookStatusSnapshot { Version = 2, Flags = Armed };

            Assert.AreEqual(0, session.Observe(true, waiting, EHookOverlayStatus.Waiting, 2000,
                targetPresenting: true).Count);
            Assert.AreEqual(0, session.Observe(true, waiting, EHookOverlayStatus.Waiting,
                2000 + HookOverlayManager.HookFirstPresentTimeoutMs - 1, targetPresenting: true).Count);
            IReadOnlyList<HookProbeAction> actions = session.Observe(true, waiting,
                EHookOverlayStatus.Waiting, 2000 + HookOverlayManager.HookFirstPresentTimeoutMs,
                targetPresenting: true);

            Assert.AreEqual(HookCompatibilityVerdict.NoPresent, session.LastVerdict);
            Assert.IsTrue(session.RestartPending);
            Assert.IsTrue(actions.Any(a => a.Kind == HookProbeActionKind.ScheduleRestart));
            StringAssert.Contains(session.FallbackReason, "did not observe a DXGI Present");
        }

        [TestMethod]
        public void FirstPresentWait_OnlyCountsTheTimeTheTitlePresents()
        {
            HookCompatibilityProbeSession session = Session(streamline: true);
            session.OnInjectionSucceeded(1000);
            var waiting = new NativeHookStatusSnapshot { Version = 2, Flags = Armed };
            IReadOnlyList<HookProbeAction> Observe(ulong now, bool presenting)
                => session.Observe(true, waiting, EHookOverlayStatus.Waiting, now, presenting);

            // 11 s of presenting, then a loading screen without a single Present for 47 s.
            Assert.AreEqual(0, Observe(2000, true).Count);
            Assert.AreEqual(0, Observe(12000, true).Count);
            Assert.AreEqual(0, Observe(13000, false).Count);
            Assert.AreEqual(0, Observe(60000, false).Count);
            Assert.AreEqual(HookCompatibilityVerdict.Inconclusive, session.LastVerdict);

            // Presenting again: the earlier 11 s still count (4 s of the 15 s remain), the pause
            // does not, and the stage budget cannot overtake the wait (NoPresent, not a stall).
            Assert.AreEqual(0, Observe(61000, true).Count);
            Assert.AreEqual(0, Observe(64999, true).Count);
            Assert.AreNotEqual(HookCompatibilityVerdict.NoPresent, session.LastVerdict);
            IReadOnlyList<HookProbeAction> actions = Observe(65000, true);

            Assert.AreEqual(HookCompatibilityVerdict.NoPresent, session.LastVerdict);
            Assert.IsTrue(session.RestartPending);
            Assert.IsTrue(actions.Any(a => a.Kind == HookProbeActionKind.ScheduleRestart));
        }

        [TestMethod]
        [DataRow(false)]
        [DataRow(true)]
        public void HiddenSamples_PauseBothTheBudgetAndQueueTimeout(bool generic)
        {
            HookTargetEvidence evidence = HookCompatibilityStagePlannerTest.Evidence(d3d12: generic);
            HookLearnedProfileEntry entry = generic
                ? HookCompatibilityStagePlannerTest.Entry(HookCompatibilityStageId.Generic, true, "hash")
                : null;
            var session = new HookCompatibilityProbeSession(42,
                HookCompatibilityStagePlanner.Plan(evidence, null, entry, "hash", true));
            session.OnInjectionSucceeded(1000);
            var hidden = new NativeHookStatusSnapshot
            {
                Version = 2, Flags = Armed | NativeHookStatusFlags.PresentSeen,
                AppliedFlags = (uint)session.CurrentStage.Flags, QueueState = NativeHookQueueState.None
            };

            Assert.AreEqual(0, ObserveRendering(session, true, hidden, EHookOverlayStatus.Hidden, 2000).Count);
            Assert.AreEqual(0, ObserveRendering(session, true, hidden, EHookOverlayStatus.Hidden, 62000).Count);
            Assert.AreEqual(HookProbeSettlement.None, session.Settlement);
            Assert.AreEqual(HookCompatibilityVerdict.Inconclusive, session.LastVerdict);
            Assert.AreEqual((long)HookCompatibilityVerdictClassifier.ProbeStageBudgetMs,
                session.RemainingBudgetMs(63000), "the UI budget must also stay paused between samples");

            var visible = hidden;
            visible.Flags = Ready;
            visible.CoverageSubmitted = 3;
            ObserveRendering(session, true, visible, EHookOverlayStatus.Active, 164000);
            Assert.AreEqual((long)HookCompatibilityVerdictClassifier.ProbeStageBudgetMs,
                session.RemainingBudgetMs(164000), "resuming must not charge the hidden interval");
            Assert.IsTrue(ObserveRendering(session, true, visible, EHookOverlayStatus.Active, 166000)
                .Any(action => action.Kind == HookProbeActionKind.Learn));
        }

        // A hidden overlay made a learned route reconfirm at the probe cadence for the whole hidden
        // time: four status reads per second that could only answer Inconclusive.
        [TestMethod]
        public void HiddenLearnedRoute_IsPolledAtTheIdleCadenceUntilItResumes()
        {
            HookCompatibilityProbeSession session = Session(streamline: true);
            LearnVendorStage(session);
            int requested = HookCompatibilityProbeSession.IdlePollIntervalMs;
            int Effective() => HookCompatibilityProbeSession.EffectivePollIntervalMs(requested,
                session.Observing, session.LastVerdict);
            void Apply(IReadOnlyList<HookProbeAction> actions)
            {
                foreach (HookProbeAction action in actions)
                    if (action.Kind == HookProbeActionKind.SetPollInterval) requested = action.PollIntervalMs;
            }
            Assert.AreEqual(HookCompatibilityProbeSession.IdlePollIntervalMs, Effective(), "learned");

            var hidden = new NativeHookStatusSnapshot
            {
                Version = 2, Flags = Armed | NativeHookStatusFlags.PresentSeen,
                AppliedFlags = (uint)session.CurrentStage.Flags
            };
            Apply(ObserveRendering(session, true, hidden, EHookOverlayStatus.Hidden, 6000));
            Assert.AreEqual(HookCompatibilityProbeSession.ProbePollIntervalMs, requested,
                "the reconfirmation asks for the probe cadence");
            Assert.IsTrue(session.Observing);
            Assert.AreEqual(HookCompatibilityProbeSession.IdlePollIntervalMs, Effective(),
                "but a hidden overlay is polled once per second");
            for (ulong t = 7000; t <= 60000; t += 1000)
            {
                Apply(ObserveRendering(session, true, hidden, EHookOverlayStatus.Hidden, t));
                Assert.AreEqual(HookCompatibilityProbeSession.IdlePollIntervalMs, Effective(), $"hidden at {t}");
            }

            var active = new NativeHookStatusSnapshot { Version = 2, Flags = Ready };
            Apply(ObserveRendering(session, true, active, EHookOverlayStatus.Active, 61000));
            Assert.AreEqual(HookCompatibilityVerdict.Pending, session.LastVerdict);
            Assert.AreEqual(HookCompatibilityProbeSession.ProbePollIntervalMs, Effective(),
                "shown again: the reconfirmation runs at the probe cadence");
            Apply(ObserveRendering(session, true, active, EHookOverlayStatus.Active, 61000 +
                HookCompatibilityVerdictClassifier.ProbeSuccessConfirmMs));
            Assert.AreEqual(HookProbeSettlement.Learned, session.Settlement);
            Assert.AreEqual(HookCompatibilityProbeSession.IdlePollIntervalMs, Effective(), "reconfirmed");
        }

        [TestMethod]
        public void EffectivePollInterval_OnlySlowsAnObservingInconclusiveSession()
        {
            const int probe = HookCompatibilityProbeSession.ProbePollIntervalMs;
            const int idle = HookCompatibilityProbeSession.IdlePollIntervalMs;
            foreach (HookCompatibilityVerdict verdict in Enum.GetValues(typeof(HookCompatibilityVerdict)))
            {
                int expected = verdict == HookCompatibilityVerdict.Inconclusive ? idle : probe;
                Assert.AreEqual(expected, HookCompatibilityProbeSession.EffectivePollIntervalMs(probe, true, verdict),
                    verdict.ToString());
                Assert.AreEqual(probe, HookCompatibilityProbeSession.EffectivePollIntervalMs(probe, false, verdict),
                    $"{verdict}, not observing");
                Assert.AreEqual(idle, HookCompatibilityProbeSession.EffectivePollIntervalMs(idle, true, verdict),
                    $"{verdict}, idle requested");
            }
        }

        [TestMethod]
        public void EvidenceRescansOfAStandDownBackOffToThirtySeconds()
        {
            var waits = new List<ulong>();
            ulong interval = 0;
            for (int i = 0; i < 8; i++)
            {
                interval = HookOverlayManager.NextEvidenceRescanIntervalMs(interval);
                waits.Add(interval);
            }
            CollectionAssert.AreEqual(new ulong[] { 2000, 4000, 8000, 16000, 30000, 30000, 30000, 30000 }, waits);
        }

        [TestMethod]
        public void LearnedStage_FgToggleEscalatesWithoutANewEvidenceSignature()
        {
            HookCompatibilityProbeSession session = Session(streamline: true);
            LearnVendorStage(session);
            var foreign = new NativeHookStatusSnapshot
            {
                Version = 2, LiveReloadCapabilities = 0xE,
                Flags = Armed | NativeHookStatusFlags.PresentSeen | NativeHookStatusFlags.ForeignPresenter
            };

            IReadOnlyList<HookProbeAction> actions = ObserveRendering(session, true, foreign,
                EHookOverlayStatus.Initializing, 6000);

            Assert.IsTrue(session.Observing);
            Assert.AreEqual(HookCompatibilityStageId.Generic, session.CurrentStage.Id);
            Assert.IsTrue(actions.Any(action => action.Kind == HookProbeActionKind.EscalateLive));
            Assert.IsTrue(actions.Any(action => action.Kind == HookProbeActionKind.SetPollInterval &&
                action.PollIntervalMs == HookCompatibilityProbeSession.ProbePollIntervalMs));
            Assert.AreEqual(0, ObserveRendering(session, true, foreign, EHookOverlayStatus.Initializing, 6250).Count);
        }

        [TestMethod]
        public void LearnedStage_RendererFailureEnablesFallback()
        {
            HookCompatibilityProbeSession session = Session(streamline: true);
            LearnVendorStage(session);
            var error = new NativeHookStatusSnapshot
            {
                Version = 2, Flags = Armed | NativeHookStatusFlags.Error, LastError = 2
            };

            IReadOnlyList<HookProbeAction> actions = ObserveRendering(session, true, error,
                EHookOverlayStatus.Error, 6000);

            Assert.AreEqual(HookProbeSettlement.GaveUp, session.Settlement);
            Assert.IsTrue(actions.Any(action => action.Kind == HookProbeActionKind.SetFallback &&
                action.Reason != null));
            Assert.IsFalse(actions.Single(action => action.Kind == HookProbeActionKind.GiveUp).Exhausted);
        }

        [TestMethod]
        public void LearnedStage_HealthyTimeDoesNotExhaustALaterInitializationBudget()
        {
            HookCompatibilityProbeSession session = Session(streamline: true);
            LearnVendorStage(session);
            var active = new NativeHookStatusSnapshot { Version = 2, Flags = Ready };
            Assert.AreEqual(0, ObserveRendering(session, true, active, EHookOverlayStatus.Active, 100000).Count);
            var initializing = new NativeHookStatusSnapshot
            {
                Version = 2, Flags = Armed | NativeHookStatusFlags.PresentSeen | NativeHookStatusFlags.Visible
            };

            // A renderer rebuild asks for fresh confirmation; the stored verification stays.
            IReadOnlyList<HookProbeAction> rebuilding = ObserveRendering(session, true, initializing,
                EHookOverlayStatus.Initializing, 101000);
            Assert.IsFalse(rebuilding.Any(a => a.Kind == HookProbeActionKind.InvalidateVerification));
            Assert.IsTrue(rebuilding.Any(a => a.Kind == HookProbeActionKind.SetPollInterval));
            Assert.AreEqual(HookProbeSettlement.None, session.Settlement);
            Assert.AreEqual(HookCompatibilityVerdict.Pending, session.LastVerdict);
            Assert.AreEqual(0, ObserveRendering(session, true, initializing, EHookOverlayStatus.Initializing, 102000).Count);
        }

        [TestMethod]
        public void VerifiedProfileFailure_TriesTheNextRouteInsteadOfExhaustingTheTitle()
        {
            HookTargetEvidence evidence = HookCompatibilityStagePlannerTest.Evidence(ffxFg: true);
            HookLearnedProfileEntry learned = HookCompatibilityStagePlannerTest.Entry(
                HookCompatibilityStageId.VendorAware, true, "hash");
            var session = new HookCompatibilityProbeSession(42,
                HookCompatibilityStagePlanner.Plan(evidence, null, learned, "hash", true));
            session.OnInjectionSucceeded(1000);
            var foreign = new NativeHookStatusSnapshot
            {
                Version = 2, LiveReloadCapabilities = 0xE,
                Flags = Armed | NativeHookStatusFlags.PresentSeen | NativeHookStatusFlags.ForeignPresenter
            };

            IReadOnlyList<HookProbeAction> actions = ObserveRendering(session, true, foreign,
                EHookOverlayStatus.Initializing, 2000);

            Assert.AreEqual(HookCompatibilityStageId.Generic, session.CurrentStage.Id);
            Assert.IsFalse(actions.Any(action => action.Kind == HookProbeActionKind.GiveUp));
        }

        [TestMethod]
        public void ReplannedSession_DoesNotAttributeTheOldStandDownToAnUnappliedRoute()
        {
            HookTargetEvidence evidence = HookCompatibilityStagePlannerTest.Evidence(ffxFg: true);
            HookCompatibilityStagePlan plan = HookCompatibilityStagePlanner.Replan(evidence,
                null, null, "hash", true, HookCompatibilityStage.Create(HookCompatibilityStageId.VendorAware));
            var session = new HookCompatibilityProbeSession(42, plan);
            session.OnInjectionSucceeded(1000);
            var old = new NativeHookStatusSnapshot
            {
                Version = 2, AppliedFlags = 0, LiveReloadCapabilities = 0xE,
                Flags = Armed | NativeHookStatusFlags.PresentSeen | NativeHookStatusFlags.ForeignPresenter
            };

            ObserveRendering(session, true, old, EHookOverlayStatus.Initializing, 1250);
            Assert.AreEqual(HookCompatibilityStageId.Generic, session.CurrentStage.Id);
            Assert.AreEqual(0, ObserveRendering(session, true, old, EHookOverlayStatus.Initializing, 1500).Count);
            Assert.AreEqual(HookCompatibilityStageId.Generic, session.CurrentStage.Id);

            // A superset is not an acknowledgement that the requested route is in effect.
            var wrong = old;
            wrong.AppliedFlags = 12;
            Assert.AreEqual(0, ObserveRendering(session, true, wrong, EHookOverlayStatus.Initializing, 1750).Count);
            Assert.AreEqual(HookCompatibilityStageId.Generic, session.CurrentStage.Id);
        }

        [TestMethod]
        public void QueueReplacement_RecoversWhileHiddenAndRequiresNewSubmissions()
        {
            HookCompatibilityProbeSession session = GenericLateSession();
            session.OnInjectionSucceeded(1000);
            var active = new NativeHookStatusSnapshot
            {
                Version = 2, Flags = Ready, QueueState = NativeHookQueueState.Explicit,
                AppliedFlags = (uint)session.CurrentStage.Flags, CoverageSubmitted = 100
            };
            ObserveRendering(session, true, active, EHookOverlayStatus.Active, 2000);
            ObserveRendering(session, true, active, EHookOverlayStatus.Active, 4000);
            Assert.AreEqual(HookProbeSettlement.Learned, session.Settlement);

            // No module/signature change is involved, including the second replacement.
            foreach (ulong start in new[] { 6000UL, 20000UL })
            {
                var missing = active;
                missing.QueueState = NativeHookQueueState.BindingUnavailable;
                IReadOnlyList<HookProbeAction> fallback = ObserveRendering(session, true, missing,
                    EHookOverlayStatus.Initializing, start);
                Assert.AreEqual(HookProbeSettlement.QueueRecovery, session.Settlement);
                Assert.IsTrue(fallback.Any(a => a.Kind == HookProbeActionKind.InvalidateVerification));
                Assert.IsNull(session.PendingStage);
                Assert.IsFalse(session.RestartPending);
                Assert.IsFalse(fallback.Any(a => a.Kind == HookProbeActionKind.ScheduleRestart ||
                    a.Kind == HookProbeActionKind.GiveUp || a.Kind == HookProbeActionKind.Learn));
                Assert.IsTrue(fallback.Any(a => a.Kind == HookProbeActionKind.SetFallback && a.Reason != null));

                var hidden = active;
                hidden.Flags &= ~(NativeHookStatusFlags.Visible | NativeHookStatusFlags.RendererReady);
                hidden.LastHeartbeatTickMs = (long)start + 500;
                IReadOnlyList<HookProbeAction> retry = ObserveRendering(session, true, hidden,
                    EHookOverlayStatus.Hidden, start + 500);
                Assert.IsTrue(retry.Any(a => a.Kind == HookProbeActionKind.SetFallback && a.Reason == null));
                Assert.IsTrue(session.Observing);
                Assert.IsFalse(retry.Any(a => a.Kind == HookProbeActionKind.Learn));

                // Renderer flags and the old cumulative count are insufficient.
                ObserveRendering(session, true, active, EHookOverlayStatus.Active, start + 750);
                Assert.AreEqual(0, ObserveRendering(session, true, active,
                    EHookOverlayStatus.Active, start + 3000).Count);
                Assert.AreEqual(HookProbeSettlement.None, session.Settlement);
                active.CoverageSubmitted += 50;
                IReadOnlyList<HookProbeAction> recovered = ObserveRendering(session, true, active,
                    EHookOverlayStatus.Active, start + 3250);
                Assert.AreEqual(HookProbeSettlement.Learned, session.Settlement);
                Assert.IsTrue(recovered.Any(a => a.Kind == HookProbeActionKind.Learn));
            }
        }

        [TestMethod]
        public void QueueRecovery_RejectsMissingStaleObservedAndBlockedStatus()
        {
            HookCompatibilityProbeSession session = GenericLateSession();
            session.OnInjectionSucceeded(1000);
            var missing = new NativeHookStatusSnapshot
            {
                Version = 2, Flags = Armed | NativeHookStatusFlags.PresentSeen,
                QueueState = NativeHookQueueState.BindingUnavailable
            };
            ObserveRendering(session, true, missing, EHookOverlayStatus.Initializing, 2000);
            var proven = missing;
            proven.QueueState = NativeHookQueueState.Explicit;
            proven.AppliedFlags = (uint)session.CurrentStage.Flags;
            proven.LastHeartbeatTickMs = 100000;
            var stale = proven;
            stale.LastHeartbeatTickMs = 2000;
            var observed = proven;
            observed.QueueState = NativeHookQueueState.Observed;
            var blocked = proven;
            blocked.Flags |= NativeHookStatusFlags.ForeignPresenter;
            var pending = proven;
            pending.PendingRestartFlags = 4;
            var wrongStage = proven;
            wrongStage.AppliedFlags = 0;
            Assert.AreEqual(0, ObserveRendering(session, false, proven, EHookOverlayStatus.Hidden, 100000).Count);
            foreach (var sample in new[] { missing, stale, observed, blocked, pending, wrongStage })
            {
                Assert.AreEqual(0, ObserveRendering(session, true, sample, EHookOverlayStatus.Hidden, 100000).Count);
                Assert.AreEqual(HookProbeSettlement.QueueRecovery, session.Settlement);
                Assert.IsNotNull(session.FallbackReason);
            }
            Assert.IsFalse(session.RestartPending);
            Assert.IsNull(session.PendingStage);
        }

        [TestMethod]
        [DataRow(false)]
        [DataRow(true)]
        public void NoQueue_AfterRenderingNeverSchedulesEarlyInjection(bool replan)
        {
            HookCompatibilityProbeSession session = GenericLateSession();
            session.OnInjectionSucceeded(1000);
            var active = new NativeHookStatusSnapshot
            {
                Version = 2, Flags = Ready, Api = NativeHookApi.D3D12,
                QueueState = NativeHookQueueState.Observed, CoverageSubmitted = 10
            };
            ObserveRendering(session, true, active, EHookOverlayStatus.Active, 2000);
            ObserveRendering(session, true, active, EHookOverlayStatus.Active, 4000);
            if (replan)
            {
                session = new HookCompatibilityProbeSession(42, session.Plan, session.HasRenderedD3D12);
                session.OnInjectionSucceeded(5000);
            }
            var missing = active;
            missing.Flags &= ~NativeHookStatusFlags.RendererReady;
            missing.QueueState = NativeHookQueueState.None;
            ObserveRendering(session, true, missing, EHookOverlayStatus.Initializing, 6000);
            IReadOnlyList<HookProbeAction> actions = ObserveRendering(session, true, missing,
                EHookOverlayStatus.Initializing, 6000 + HookCompatibilityVerdictClassifier.ProbeNoQueueMs);
            Assert.AreEqual(HookProbeSettlement.QueueRecovery, session.Settlement);
            Assert.IsNull(session.PendingStage);
            Assert.IsFalse(actions.Any(a => a.Kind == HookProbeActionKind.ScheduleRestart));
        }

        [TestMethod]
        public void NoQueue_DuringInitialAttachmentStillUsesTheCompatibilityLadder()
        {
            HookCompatibilityProbeSession session = GenericLateSession();
            session.OnInjectionSucceeded(1000);
            // A D3D12 swapchain (its Present proved the device) whose queue the hook never saw.
            var missing = new NativeHookStatusSnapshot
            {
                Version = 2, Flags = Armed | NativeHookStatusFlags.PresentSeen,
                Api = NativeHookApi.D3D12, QueueState = NativeHookQueueState.None
            };
            ObserveRendering(session, true, missing, EHookOverlayStatus.Initializing, 2000);
            ObserveRendering(session, true, missing, EHookOverlayStatus.Initializing,
                2000 + HookCompatibilityVerdictClassifier.ProbeNoQueueMs);
            Assert.AreEqual(HookCompatibilityVerdict.NoQueue, session.LastVerdict);
            Assert.IsTrue(session.RestartPending);
            Assert.IsTrue(session.PendingStage.RequiresEarlyInjection);
        }

        [TestMethod]
        public void GenericRoute_DrawsAD3D11SwapchainWithoutARestart()
        {
            // Metro 2033 Redux with FSR (2026-10-25): amd_fidelityfx_dx12.dll and d3d12.dll are
            // resident, so the late attach starts generic, and the swapchain is D3D11. The hook
            // draws it with the D3D11 renderer like RTSS: no queue, no restart.
            HookTargetEvidence evidence = HookCompatibilityStagePlannerTest.Evidence(ffxFg: true,
                d3d12: true, attach: HookAttachMode.Late);
            var session = new HookCompatibilityProbeSession(42,
                HookCompatibilityStagePlanner.Plan(evidence, null, null, "hash", true));
            Assert.AreEqual(HookCompatibilityStageId.Generic, session.CurrentStage.Id);
            session.OnInjectionSucceeded(1000);
            var drawing = new NativeHookStatusSnapshot
            {
                Version = 2, Flags = Ready, Api = NativeHookApi.D3D11,
                AppliedFlags = (uint)session.CurrentStage.Flags,
                QueueState = NativeHookQueueState.None, CoverageSubmitted = 10
            };

            ObserveRendering(session, true, drawing, EHookOverlayStatus.Active, 2000);
            IReadOnlyList<HookProbeAction> actions = ObserveRendering(session, true, drawing,
                EHookOverlayStatus.Active, 4000);
            Assert.AreEqual(HookProbeSettlement.Learned, session.Settlement);
            Assert.IsTrue(actions.Any(a => a.Kind == HookProbeActionKind.Learn &&
                a.Stage.Id == HookCompatibilityStageId.Generic));

            // Long past the queue window the route still holds.
            Assert.AreEqual(0, ObserveRendering(session, true, drawing, EHookOverlayStatus.Active,
                4000 + HookCompatibilityVerdictClassifier.ProbeNoQueueMs + 1000).Count);
            Assert.AreEqual(HookProbeSettlement.Learned, session.Settlement);
            Assert.IsFalse(session.RestartPending);
        }

        [TestMethod]
        public void ParkedSession_ResumesWithoutChargingTheParkedInterval()
        {
            // Metro 2033 Redux on 2026-10-25, 12:29: the overlay target went to a second process
            // (testhost) and back while the hook stayed injected. The minute in between was never
            // observed; charging it would end the stage on its budget at the first sample.
            HookTargetEvidence evidence = HookCompatibilityStagePlannerTest.Evidence(ffxFg: true,
                d3d12: true, attach: HookAttachMode.Late);
            var session = new HookCompatibilityProbeSession(42,
                HookCompatibilityStagePlanner.Plan(evidence, null, null, "hash", true));
            session.OnInjectionSucceeded(1000);
            var starting = new NativeHookStatusSnapshot
            {
                Version = 2, Flags = Armed | NativeHookStatusFlags.PresentSeen,
                Api = NativeHookApi.D3D11, AppliedFlags = (uint)session.CurrentStage.Flags
            };
            Assert.AreEqual(0, ObserveRendering(session, true, starting,
                EHookOverlayStatus.Initializing, 2000).Count);

            IReadOnlyList<HookProbeAction> resumed = session.ResumeAfterParking(62000);
            Assert.IsTrue(resumed.Any(a => a.Kind == HookProbeActionKind.SetPollInterval &&
                a.PollIntervalMs == HookCompatibilityProbeSession.ProbePollIntervalMs));
            Assert.AreEqual((long)(HookCompatibilityVerdictClassifier.ProbeStageBudgetMs - 1000),
                session.RemainingBudgetMs(62000), "the parked minute is not part of the budget");

            var drawing = starting;
            drawing.Flags = Ready;
            drawing.CoverageSubmitted = 10;
            ObserveRendering(session, true, drawing, EHookOverlayStatus.Active, 62000);
            Assert.AreNotEqual(HookCompatibilityVerdict.RendererStalled, session.LastVerdict);
            IReadOnlyList<HookProbeAction> actions = ObserveRendering(session, true, drawing,
                EHookOverlayStatus.Active, 64000);
            Assert.AreEqual(HookProbeSettlement.Learned, session.Settlement);
            Assert.IsTrue(actions.Any(a => a.Kind == HookProbeActionKind.Learn));
        }

        [TestMethod]
        public void ParkedSession_GetsAFreshStatusHandshakeWindow()
        {
            HookCompatibilityProbeSession session = GenericLateSession();
            session.OnInjectionSucceeded(1000);
            var presenting = new NativeHookStatusSnapshot
            {
                Version = 2, Flags = Armed | NativeHookStatusFlags.PresentSeen,
                Api = NativeHookApi.D3D12, QueueState = NativeHookQueueState.Observed
            };
            ObserveRendering(session, true, presenting, EHookOverlayStatus.Initializing, 2000);

            session.ResumeAfterParking(60000);
            // The first polls after the switch may come before the status block is read again.
            Assert.AreEqual(0, session.Observe(false, default, null, 60000 +
                HookOverlayManager.HookHandshakeTimeoutMs - 1).Count);
            Assert.AreNotEqual(HookCompatibilityVerdict.StatusTimeout, session.LastVerdict);
            Assert.IsTrue(session.Observing);
        }

        [TestMethod]
        public void SessionPlannedBeforeItsProcessWasSelected_DoesNotChargeTheWait()
        {
            // Metro 2033 Redux on 2026-10-25, 14:31: CapFrameX started after the game and
            // minimized it. The early path injected at once, but PresentMon selected the game only
            // 100 s later, when it presented again. The manager parks such a session until the
            // selection; observed straight away, the wait failed vendor-aware at the first sample.
            var starting = new NativeHookStatusSnapshot
            {
                Version = 2, Flags = Armed | NativeHookStatusFlags.PresentSeen,
                Api = NativeHookApi.D3D11
            };

            HookCompatibilityProbeSession charged = VendorAwareLateSession();
            charged.OnInjectionSucceeded(1000);
            ObserveRendering(charged, true, starting, EHookOverlayStatus.Initializing, 101000);
            Assert.AreEqual(HookCompatibilityVerdict.RendererStalled, charged.LastVerdict);

            HookCompatibilityProbeSession parked = VendorAwareLateSession();
            parked.OnInjectionSucceeded(1000);
            parked.ResumeAfterParking(101000);
            ObserveRendering(parked, true, starting, EHookOverlayStatus.Initializing, 101000);
            Assert.AreEqual(HookCompatibilityVerdict.Pending, parked.LastVerdict);
            Assert.AreEqual((long)HookCompatibilityVerdictClassifier.ProbeStageBudgetMs,
                parked.RemainingBudgetMs(101000), "the wait is not part of the budget");
        }

        [TestMethod]
        public void ResumeAfterParking_IsInertBeforeTheInjection()
        {
            HookCompatibilityProbeSession session = GenericLateSession();

            Assert.AreEqual(0, session.ResumeAfterParking(5000).Count);
            Assert.IsFalse(session.Observing);
        }

        [TestMethod]
        public void D3D11Draws_LeaveTheD3D12QueueRulesToTheGameSwapchain()
        {
            // A D3D11 splash or launcher inside a D3D12 title: the generic route draws it, which
            // says nothing about the game's D3D12 queue. A queue that then stays missing is the
            // early-injection case, not a rebinding, and its window starts with the D3D12 swapchain.
            HookCompatibilityProbeSession session = GenericLateSession();
            session.OnInjectionSucceeded(1000);
            var splash = new NativeHookStatusSnapshot
            {
                Version = 2, Flags = Ready, Api = NativeHookApi.D3D11,
                AppliedFlags = (uint)session.CurrentStage.Flags,
                QueueState = NativeHookQueueState.None, CoverageSubmitted = 10
            };
            ObserveRendering(session, true, splash, EHookOverlayStatus.Active, 2000);
            ObserveRendering(session, true, splash, EHookOverlayStatus.Active, 4000);
            ObserveRendering(session, true, splash, EHookOverlayStatus.Active, 12000);
            Assert.AreEqual(HookProbeSettlement.Learned, session.Settlement);
            Assert.IsFalse(session.HasRenderedD3D12, "a D3D11 draw proves no D3D12 queue binding");

            var game = splash;
            game.Flags = Armed | NativeHookStatusFlags.PresentSeen | NativeHookStatusFlags.Visible;
            game.Api = NativeHookApi.D3D12;
            ObserveRendering(session, true, game, EHookOverlayStatus.Initializing, 13000);
            ObserveRendering(session, true, game, EHookOverlayStatus.Initializing,
                13000 + HookCompatibilityVerdictClassifier.ProbeNoQueueMs - 1);
            Assert.AreNotEqual(HookCompatibilityVerdict.NoQueue, session.LastVerdict,
                "the splash used up the D3D12 swapchain's queue window");
            ObserveRendering(session, true, game, EHookOverlayStatus.Initializing,
                13000 + HookCompatibilityVerdictClassifier.ProbeNoQueueMs);

            Assert.AreEqual(HookCompatibilityVerdict.NoQueue, session.LastVerdict);
            Assert.AreNotEqual(HookProbeSettlement.QueueRecovery, session.Settlement);
            Assert.IsTrue(session.RestartPending);
            Assert.IsTrue(session.PendingStage.RequiresEarlyInjection);
        }

        [TestMethod]
        public void NoD3D12Swapchain_RestartsOnVendorAwareInsteadOfEarlyInjection()
        {
            // Metro 2033 Redux with FSR (2026-10-25) on a hook that still refused D3D11 under the
            // generic route: amd_fidelityfx_dx12.dll and d3d12.dll are resident, so the late attach
            // starts generic, the swapchain is D3D11, and the hook proves no device at all.
            HookTargetEvidence evidence = HookCompatibilityStagePlannerTest.Evidence(ffxFg: true,
                d3d12: true, attach: HookAttachMode.Late);
            var session = new HookCompatibilityProbeSession(42,
                HookCompatibilityStagePlanner.Plan(evidence, null, null, "hash", true));
            Assert.AreEqual(HookCompatibilityStageId.Generic, session.CurrentStage.Id);
            session.OnInjectionSucceeded(1000);
            var presenting = new NativeHookStatusSnapshot
            {
                Version = 2,
                Flags = Armed | NativeHookStatusFlags.PresentSeen | NativeHookStatusFlags.Visible,
                LiveReloadCapabilities = 0xE, AppliedFlags = (uint)session.CurrentStage.Flags,
                QueueState = NativeHookQueueState.None
            };

            Assert.AreEqual(0, ObserveRendering(session, true, presenting,
                EHookOverlayStatus.Initializing, 2000).Count);
            IReadOnlyList<HookProbeAction> actions = ObserveRendering(session, true, presenting,
                EHookOverlayStatus.Initializing, 2000 + HookCompatibilityVerdictClassifier.ProbeNoQueueMs);

            Assert.AreEqual(HookCompatibilityVerdict.NoD3D12Swapchain, session.LastVerdict);
            // Leaving the generic route takes a fresh process, also for a hook with live reload.
            Assert.IsTrue(session.RestartPending);
            Assert.AreEqual(HookCompatibilityStageId.VendorAware, session.PendingStage.Id);
            Assert.IsFalse(session.PendingStage.RequiresEarlyInjection);
            Assert.IsFalse(actions.Any(a => a.Kind == HookProbeActionKind.EscalateLive));
            Assert.IsTrue(actions.Any(a => a.Kind == HookProbeActionKind.ScheduleRestart &&
                a.Stage.Id == HookCompatibilityStageId.VendorAware &&
                a.Verdict == HookCompatibilityVerdict.NoD3D12Swapchain));
            StringAssert.Contains(session.FallbackReason, "without a D3D12 swapchain");
            StringAssert.Contains(session.FallbackReason,
                "restart the game to apply compatibility stage 1/6 (vendor-aware)");
        }

        private static HookCompatibilityProbeSession VendorAwareLateSession()
            => new HookCompatibilityProbeSession(42, HookCompatibilityStagePlanner.Plan(
                HookCompatibilityStagePlannerTest.Evidence(attach: HookAttachMode.Late),
                null, null, "hash", true));

        private static HookCompatibilityProbeSession GenericLateSession()
        {
            HookTargetEvidence evidence = HookCompatibilityStagePlannerTest.Evidence(
                streamline: true, ffxFg: true, d3d12: true, attach: HookAttachMode.Late);
            HookCompatibilityStagePlan plan = HookCompatibilityStagePlanner.Replan(evidence,
                null, null, "hash", true, HookCompatibilityStage.Create(HookCompatibilityStageId.Generic));
            return new HookCompatibilityProbeSession(42, plan);
        }

        // Existing routing tests simulate continuing rendering; frozen/status-only cases are
        // covered separately in HookRenderProgressTest.
        private static IReadOnlyList<HookProbeAction> ObserveRendering(HookCompatibilityProbeSession session,
            bool hasStatus, NativeHookStatusSnapshot snapshot, EHookOverlayStatus? state, ulong now)
        {
            if (hasStatus && state == EHookOverlayStatus.Active)
            {
                snapshot.LastHeartbeatTickMs = (long)now;
                snapshot.Progress = new HookRenderProgress
                {
                    Generation = 1, Presents = now, Draws = now, LastDrawTickMs = (long)now,
                    RouteSource = 1, AppliedFlags = snapshot.AppliedFlags,
                    AppliedSequence = snapshot.AppliedSequence
                };
            }
            return session.Observe(hasStatus, snapshot, state, now);
        }

        private static void LearnVendorStage(HookCompatibilityProbeSession session)
        {
            session.OnInjectionSucceeded(1000);
            var active = new NativeHookStatusSnapshot { Version = 2, Flags = Ready };
            ObserveRendering(session, true, active, EHookOverlayStatus.Active, 2000);
            ObserveRendering(session, true, active, EHookOverlayStatus.Active, 4000);
            Assert.AreEqual(HookProbeSettlement.Learned, session.Settlement);
        }

        private static HookCompatibilityProbeSession Session(bool streamline, bool d3d12 = true)
        {
            HookTargetEvidence evidence = HookCompatibilityStagePlannerTest.Evidence(
                streamline: streamline, d3d12: d3d12, attach: HookAttachMode.Early);
            HookCompatibilityStagePlan plan = HookCompatibilityStagePlanner.Plan(evidence, null,
                null, "hash", autoCompatibility: true);
            return new HookCompatibilityProbeSession(42, plan);
        }
    }
}
