using CapFrameX.Contracts.Overlay;
using CapFrameX.OSD.Integration;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace CapFrameX.Test.Integration
{
    [TestClass]
    public class HookCompatibilityVerdictClassifierTest
    {
        private static readonly HookCompatibilityStage Vendor =
            HookCompatibilityStage.Create(HookCompatibilityStageId.VendorAware);
        private static readonly HookCompatibilityStage Generic =
            HookCompatibilityStage.Create(HookCompatibilityStageId.Generic);

        [TestMethod]
        public void Classify_MissingStatusBecomesATimeoutAfterTheHandshakeWindow()
        {
            HookProbeTimings timings = Timings(now: 1000 + HookOverlayManager.HookHandshakeTimeoutMs - 1);
            Assert.AreEqual(HookCompatibilityVerdict.Pending,
                HookCompatibilityVerdictClassifier.Classify(Vendor, false, default, null, in timings));

            timings = Timings(now: 1000 + HookOverlayManager.HookHandshakeTimeoutMs);
            Assert.AreEqual(HookCompatibilityVerdict.StatusTimeout,
                HookCompatibilityVerdictClassifier.Classify(Vendor, false, default, null, in timings));
        }

        [TestMethod]
        public void Classify_ErrorsComeFirst()
        {
            var osd = new NativeHookStatusSnapshot { Flags = NativeHookStatusFlags.Loaded | NativeHookStatusFlags.Error, LastError = 2 };
            var install = new NativeHookStatusSnapshot { Flags = NativeHookStatusFlags.Loaded | NativeHookStatusFlags.Error, LastError = 1 };
            HookProbeTimings timings = Timings(now: 2000);

            Assert.AreEqual(HookCompatibilityVerdict.OsdCreateFailed,
                HookCompatibilityVerdictClassifier.Classify(Vendor, true, osd, EHookOverlayStatus.Error, in timings));
            Assert.AreEqual(HookCompatibilityVerdict.InstallFailed,
                HookCompatibilityVerdictClassifier.Classify(Vendor, true, install, EHookOverlayStatus.Error, in timings));
        }

        [TestMethod]
        public void Classify_AnUnarmedHookIsHungAfterSixSeconds()
        {
            var loaded = new NativeHookStatusSnapshot
            {
                Version = 2,
                Flags = NativeHookStatusFlags.Loaded,
                InstallPhase = NativeHookInstallPhase.FidelityFxExports
            };

            HookProbeTimings before = Timings(now: 1000 + HookCompatibilityVerdictClassifier.ProbeInstallHungMs - 1);
            HookProbeTimings after = Timings(now: 1000 + HookCompatibilityVerdictClassifier.ProbeInstallHungMs);

            Assert.AreEqual(HookCompatibilityVerdict.Pending,
                HookCompatibilityVerdictClassifier.Classify(Vendor, true, loaded, EHookOverlayStatus.Initializing, in before));
            Assert.AreEqual(HookCompatibilityVerdict.InstallHung,
                HookCompatibilityVerdictClassifier.Classify(Vendor, true, loaded, EHookOverlayStatus.Initializing, in after));
        }

        [TestMethod]
        public void Classify_FlagsAndIdleAreReportedDirectly()
        {
            HookProbeTimings timings = Timings(now: 2000);
            var early = new NativeHookStatusSnapshot { Flags = Armed | NativeHookStatusFlags.EarlyInjectionRequired };
            var foreign = new NativeHookStatusSnapshot { Flags = Armed | NativeHookStatusFlags.ForeignPresenter };
            var idle = new NativeHookStatusSnapshot { Flags = Armed | NativeHookStatusFlags.PresentSeen };

            Assert.AreEqual(HookCompatibilityVerdict.EarlyInjectionRequired,
                HookCompatibilityVerdictClassifier.Classify(Vendor, true, early, EHookOverlayStatus.Initializing, in timings));
            Assert.AreEqual(HookCompatibilityVerdict.ForeignPresenter,
                HookCompatibilityVerdictClassifier.Classify(Vendor, true, foreign, EHookOverlayStatus.Initializing, in timings));
            Assert.AreEqual(HookCompatibilityVerdict.Inconclusive,
                HookCompatibilityVerdictClassifier.Classify(Vendor, true, idle, EHookOverlayStatus.Idle, in timings));
        }

        [TestMethod]
        public void Classify_NoQueueOnlyForTheGenericRouteOfAVersion2Hook()
        {
            var snapshot = new NativeHookStatusSnapshot
            {
                Version = 2,
                Flags = Armed | NativeHookStatusFlags.PresentSeen | NativeHookStatusFlags.Visible,
                Api = NativeHookApi.D3D12,
                QueueState = NativeHookQueueState.None
            };
            HookProbeTimings timings = Timings(now: 10000, noQueueSince: 10000 - HookCompatibilityVerdictClassifier.ProbeNoQueueMs);

            Assert.AreEqual(HookCompatibilityVerdict.NoQueue,
                HookCompatibilityVerdictClassifier.Classify(Generic, true, snapshot, EHookOverlayStatus.Initializing, in timings));
            Assert.AreNotEqual(HookCompatibilityVerdict.NoQueue,
                HookCompatibilityVerdictClassifier.Classify(Vendor, true, snapshot, EHookOverlayStatus.Initializing, in timings));
            snapshot.Version = 1;
            Assert.AreNotEqual(HookCompatibilityVerdict.NoQueue,
                HookCompatibilityVerdictClassifier.Classify(Generic, true, snapshot, EHookOverlayStatus.Initializing, in timings));
        }

        [TestMethod]
        public void Classify_GenericPresentsThatProveNoDeviceAreNoD3D12Swapchain()
        {
            // Metro 2033 Redux with FSR: d3d12.dll is loaded, the swapchain is D3D11. A hook that
            // still refuses D3D11 under the generic route never reaches a device there, so neither
            // the API nor a queue is ever proven.
            var snapshot = new NativeHookStatusSnapshot
            {
                Version = 2,
                Flags = Armed | NativeHookStatusFlags.PresentSeen | NativeHookStatusFlags.Visible,
                QueueState = NativeHookQueueState.None
            };
            HookProbeTimings before = Timings(now: 10000, noQueueSince: 10000 - HookCompatibilityVerdictClassifier.ProbeNoQueueMs + 1);
            HookProbeTimings after = Timings(now: 10000, noQueueSince: 10000 - HookCompatibilityVerdictClassifier.ProbeNoQueueMs);

            Assert.AreEqual(HookCompatibilityVerdict.Pending,
                HookCompatibilityVerdictClassifier.Classify(Generic, true, snapshot, EHookOverlayStatus.Initializing, in before));
            Assert.AreEqual(HookCompatibilityVerdict.NoD3D12Swapchain,
                HookCompatibilityVerdictClassifier.Classify(Generic, true, snapshot, EHookOverlayStatus.Initializing, in after));
            // A proven D3D12 device without a queue is the case early injection exists for.
            snapshot.Api = NativeHookApi.D3D12;
            Assert.AreEqual(HookCompatibilityVerdict.NoQueue,
                HookCompatibilityVerdictClassifier.Classify(Generic, true, snapshot, EHookOverlayStatus.Initializing, in after));
            // A D3D11 swapchain needs no queue: the generic route draws it with the D3D11 renderer.
            snapshot.Api = NativeHookApi.D3D11;
            Assert.AreEqual(HookCompatibilityVerdict.Pending,
                HookCompatibilityVerdictClassifier.Classify(Generic, true, snapshot, EHookOverlayStatus.Initializing, in after));
            // Vendor-aware draws on D3D11 itself; the rule belongs to the generic route.
            snapshot.Api = NativeHookApi.Unknown;
            Assert.AreEqual(HookCompatibilityVerdict.Pending,
                HookCompatibilityVerdictClassifier.Classify(Vendor, true, snapshot, EHookOverlayStatus.Initializing, in after));
        }

        [TestMethod]
        public void Classify_GenericRouteSucceedsOnAD3D11SwapchainWithoutAQueue()
        {
            // The generic route draws a D3D11 swapchain like RTSS: no queue, but drawn coverage.
            var active = new NativeHookStatusSnapshot
            {
                Version = 2,
                Api = NativeHookApi.D3D11,
                Flags = Armed | NativeHookStatusFlags.PresentSeen | NativeHookStatusFlags.Visible |
                        NativeHookStatusFlags.RendererReady | NativeHookStatusFlags.MetricsConnected |
                        NativeHookStatusFlags.Rendered,
                QueueState = NativeHookQueueState.None,
                CoverageSubmitted = 1
            };
            HookProbeTimings confirmed = Timings(now: 60000, noQueueSince: 1000,
                successSince: 60000 - HookCompatibilityVerdictClassifier.ProbeSuccessConfirmMs);
            confirmed.RenderProgressConfirmed = true;

            Assert.AreEqual(HookCompatibilityVerdict.Success,
                HookCompatibilityVerdictClassifier.Classify(Generic, true, active, EHookOverlayStatus.Active, in confirmed));
        }

        [TestMethod]
        public void Classify_UsesTheExistingPresentAndRendererTimeouts()
        {
            var waiting = new NativeHookStatusSnapshot { Flags = Armed };
            var initializing = new NativeHookStatusSnapshot { Flags = Armed | NativeHookStatusFlags.PresentSeen | NativeHookStatusFlags.Visible };

            HookProbeTimings noPresent = Timings(now: 20000, waitingSince: 20000 - HookOverlayManager.HookFirstPresentTimeoutMs);
            HookProbeTimings stalled = Timings(now: 20000, initializingSince: 20000 - HookOverlayManager.HookRendererReadyTimeoutMs);

            Assert.AreEqual(HookCompatibilityVerdict.NoPresent,
                HookCompatibilityVerdictClassifier.Classify(Vendor, true, waiting, EHookOverlayStatus.Waiting, in noPresent));
            Assert.AreEqual(HookCompatibilityVerdict.RendererStalled,
                HookCompatibilityVerdictClassifier.Classify(Vendor, true, initializing, EHookOverlayStatus.Initializing, in stalled));
        }

        [TestMethod]
        public void Classify_NoPresentIsInconclusiveWhilePresentMonSeesNoPresents()
        {
            // A title that is still loading presents nothing the hook could have missed.
            var waiting = new NativeHookStatusSnapshot { Flags = Armed };
            HookProbeTimings timings = Timings(now: 90000, waitingSince: 1000);
            timings.ActiveElapsedMs = HookCompatibilityVerdictClassifier.ProbeStageBudgetMs * 3;

            Assert.AreEqual(HookCompatibilityVerdict.NoPresent,
                HookCompatibilityVerdictClassifier.Classify(Vendor, true, waiting, EHookOverlayStatus.Waiting, in timings));

            timings.TargetNotPresenting = true;
            Assert.AreEqual(HookCompatibilityVerdict.Inconclusive,
                HookCompatibilityVerdictClassifier.Classify(Vendor, true, waiting, EHookOverlayStatus.Waiting, in timings),
                "neither NoPresent nor the stage budget may decide while the title does not present");
        }

        [TestMethod]
        public void Classify_APresentMonSilenceOnlyExcusesAHookThatSawNoPresent()
        {
            var initializing = new NativeHookStatusSnapshot
            {
                Flags = Armed | NativeHookStatusFlags.PresentSeen | NativeHookStatusFlags.Visible
            };
            var early = new NativeHookStatusSnapshot { Flags = Armed | NativeHookStatusFlags.EarlyInjectionRequired };
            var foreign = new NativeHookStatusSnapshot { Flags = Armed | NativeHookStatusFlags.ForeignPresenter };
            HookProbeTimings timings = Timings(now: 30000);
            timings.TargetNotPresenting = true;
            timings.ActiveElapsedMs = HookCompatibilityVerdictClassifier.ProbeStageBudgetMs;

            Assert.AreEqual(HookCompatibilityVerdict.RendererStalled,
                HookCompatibilityVerdictClassifier.Classify(Vendor, true, initializing,
                    EHookOverlayStatus.Initializing, in timings));
            Assert.AreEqual(HookCompatibilityVerdict.EarlyInjectionRequired,
                HookCompatibilityVerdictClassifier.Classify(Vendor, true, early,
                    EHookOverlayStatus.Initializing, in timings));
            Assert.AreEqual(HookCompatibilityVerdict.ForeignPresenter,
                HookCompatibilityVerdictClassifier.Classify(Vendor, true, foreign,
                    EHookOverlayStatus.Initializing, in timings));
        }

        [TestMethod]
        public void IsTargetPresenting_FollowsThePresentMonRows()
        {
            const ulong recent = HookCompatibilityVerdictClassifier.ProbeTargetPresentRecentMs;

            Assert.IsFalse(HookCompatibilityVerdictClassifier.IsTargetPresenting(0, 5000),
                "PresentMon never delivered a row");
            Assert.IsTrue(HookCompatibilityVerdictClassifier.IsTargetPresenting(5000, 5000));
            Assert.IsTrue(HookCompatibilityVerdictClassifier.IsTargetPresenting(5000, 5000 + recent));
            Assert.IsFalse(HookCompatibilityVerdictClassifier.IsTargetPresenting(5000, 5000 + recent + 1));
            Assert.IsTrue(HookCompatibilityVerdictClassifier.IsTargetPresenting(5100, 5000),
                "a row stamped while the status was read is current");
        }

        [TestMethod]
        public void Classify_SuccessNeedsConfirmationAndCoverageOnTheGenericRoute()
        {
            var active = new NativeHookStatusSnapshot
            {
                Version = 2,
                Flags = Armed | NativeHookStatusFlags.PresentSeen | NativeHookStatusFlags.Visible |
                        NativeHookStatusFlags.RendererReady | NativeHookStatusFlags.MetricsConnected |
                        NativeHookStatusFlags.Rendered
            };
            HookProbeTimings fresh = Timings(now: 5000, successSince: 5000 - HookCompatibilityVerdictClassifier.ProbeSuccessConfirmMs + 1);
            HookProbeTimings confirmed = Timings(now: 5000, successSince: 5000 - HookCompatibilityVerdictClassifier.ProbeSuccessConfirmMs);
            confirmed.RenderProgressConfirmed = true;

            Assert.AreEqual(HookCompatibilityVerdict.Pending,
                HookCompatibilityVerdictClassifier.Classify(Vendor, true, active, EHookOverlayStatus.Active, in fresh));
            Assert.AreEqual(HookCompatibilityVerdict.Success,
                HookCompatibilityVerdictClassifier.Classify(Vendor, true, active, EHookOverlayStatus.Active, in confirmed));
            // Generic + V2: the route must have submitted at least one draw.
            Assert.AreEqual(HookCompatibilityVerdict.Pending,
                HookCompatibilityVerdictClassifier.Classify(Generic, true, active, EHookOverlayStatus.Active, in confirmed));
            active.CoverageSubmitted = 1;
            Assert.AreEqual(HookCompatibilityVerdict.Success,
                HookCompatibilityVerdictClassifier.Classify(Generic, true, active, EHookOverlayStatus.Active, in confirmed));
        }

        [TestMethod]
        public void Classify_DrawsBeforeARunningFrameGenerationEndTheStageOnceTheyLasted()
        {
            var drawing = new NativeHookStatusSnapshot
            {
                Version = 2,
                Flags = Armed | NativeHookStatusFlags.PresentSeen | NativeHookStatusFlags.Visible |
                        NativeHookStatusFlags.RendererReady | NativeHookStatusFlags.MetricsConnected |
                        NativeHookStatusFlags.Rendered,
                AppliedFlags = (uint)NativeHookCompatibilityFlags.EnableGenericD3D12PresentRoute,
                FgTechnology = 3, FgActivity = 2,
                Progress = new HookRenderProgress { Generation = 1, RouteSource = 3 }
            };
            Assert.IsTrue(HookCompatibilityVerdictClassifier.DrawsBeforeFrameGeneration(drawing));

            // The session starts the clock; the verdict follows once the draws lasted, also for
            // a route that would otherwise count as confirmed.
            const ulong confirm = HookCompatibilityVerdictClassifier.ProbeBeforeFrameGenerationMs;
            HookProbeTimings fresh = Timings(now: 9000, successSince: 1000);
            fresh.RenderProgressConfirmed = true;
            fresh.BeforeFrameGenerationSinceTickMs = 9000 - confirm + 1;
            HookProbeTimings lasted = fresh;
            lasted.BeforeFrameGenerationSinceTickMs = 9000 - confirm;
            HookProbeTimings noClock = fresh;
            noClock.BeforeFrameGenerationSinceTickMs = 0;
            foreach (HookCompatibilityStage stage in new[] { Vendor, Generic })
            {
                Assert.AreEqual(HookCompatibilityVerdict.Pending, HookCompatibilityVerdictClassifier
                    .Classify(stage, true, drawing, EHookOverlayStatus.Active, in fresh));
                Assert.AreEqual(HookCompatibilityVerdict.DrawsBeforeFrameGeneration,
                    HookCompatibilityVerdictClassifier.Classify(stage, true, drawing,
                        EHookOverlayStatus.Active, in lasted));
                // Without a stage to go to, the session starts no clock and the draws count.
                Assert.AreEqual(HookCompatibilityVerdict.Success, HookCompatibilityVerdictClassifier
                    .Classify(stage, true, drawing, EHookOverlayStatus.Active, in noClock));
            }
            // A hidden overlay decides nothing.
            Assert.AreEqual(HookCompatibilityVerdict.Inconclusive, HookCompatibilityVerdictClassifier
                .Classify(Generic, true, drawing, EHookOverlayStatus.Hidden, in lasted));

            // Frame generation off, another technology, the native route, the stage without the
            // FidelityFX lifecycle hooks and a version-1 block: none of them draws before a
            // running FSR frame generation.
            NativeHookStatusSnapshot other = drawing;
            other.FgActivity = 1;
            Assert.IsFalse(HookCompatibilityVerdictClassifier.DrawsBeforeFrameGeneration(other));
            other = drawing;
            other.FgTechnology = 1;
            Assert.IsFalse(HookCompatibilityVerdictClassifier.DrawsBeforeFrameGeneration(other));
            other = drawing;
            other.Progress = new HookRenderProgress { Generation = 1, RouteSource = 1 };
            Assert.IsFalse(HookCompatibilityVerdictClassifier.DrawsBeforeFrameGeneration(other));
            other.Progress = null;
            Assert.IsFalse(HookCompatibilityVerdictClassifier.DrawsBeforeFrameGeneration(other));
            other = drawing;
            other.AppliedFlags |= (uint)NativeHookCompatibilityFlags.DisableFidelityFxSwapchainLifecycleHooks;
            Assert.IsFalse(HookCompatibilityVerdictClassifier.DrawsBeforeFrameGeneration(other));
            other = drawing;
            other.Version = 1;
            Assert.IsFalse(HookCompatibilityVerdictClassifier.DrawsBeforeFrameGeneration(other));
        }

        [TestMethod]
        public void Classify_TheStageBudgetEndsAnUndecidedStage()
        {
            var initializing = new NativeHookStatusSnapshot
            {
                Flags = Armed | NativeHookStatusFlags.PresentSeen | NativeHookStatusFlags.Visible
            };
            HookProbeTimings timings = Timings(now: 30000);
            timings.ActiveElapsedMs = HookCompatibilityVerdictClassifier.ProbeStageBudgetMs;

            Assert.AreEqual(HookCompatibilityVerdict.RendererStalled,
                HookCompatibilityVerdictClassifier.Classify(Vendor, true, initializing,
                    EHookOverlayStatus.Initializing, in timings));
        }

        [TestMethod]
        public void Classify_HiddenIsInconclusiveEvenAfterTheBudgetAndQueueTimeout()
        {
            var hidden = new NativeHookStatusSnapshot
            {
                Version = 2, Flags = Armed | NativeHookStatusFlags.PresentSeen,
                QueueState = NativeHookQueueState.None
            };
            HookProbeTimings timings = Timings(now: 30000, noQueueSince: 1000);
            timings.ActiveElapsedMs = HookCompatibilityVerdictClassifier.ProbeStageBudgetMs;

            Assert.AreEqual(HookCompatibilityVerdict.Inconclusive,
                HookCompatibilityVerdictClassifier.Classify(Generic, true, hidden,
                    EHookOverlayStatus.Hidden, in timings));
        }

        private const NativeHookStatusFlags Armed =
            NativeHookStatusFlags.Loaded | NativeHookStatusFlags.HooksArmed;

        private static HookProbeTimings Timings(ulong now, ulong waitingSince = 0,
            ulong initializingSince = 0, ulong noQueueSince = 0, ulong successSince = 0)
            => new HookProbeTimings
            {
                NowTickMs = now,
                InjectionSucceeded = true,
                InjectionSucceededTickMs = 1000,
                WaitingSinceTickMs = waitingSince,
                InitializingSinceTickMs = initializingSince,
                NoQueueSinceTickMs = noQueueSince,
                SuccessSinceTickMs = successSince
            };
    }
}
