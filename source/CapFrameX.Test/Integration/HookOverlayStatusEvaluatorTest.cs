using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Reactive.Linq;
using System.Reactive.Subjects;
using CapFrameX.Contracts.Configuration;
using CapFrameX.Contracts.Overlay;
using CapFrameX.OSD.Integration;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Moq;

namespace CapFrameX.Test.Integration
{
    [TestClass]
    public class HookOverlayStatusEvaluatorTest
    {
        private const ulong Now = 10000;

        // A manager on a visibility event of its own. The live event is system-wide, and every
        // manager hides its hook once at construction: on the live one, a test run hid the overlay
        // in the game beside a running CapFrameX until the next change of its visibility.
        private static HookOverlayManager NewManager(IAppConfiguration configuration,
            IObservable<int> pids, IObservable<string[]> rows, string visibilityEventName = null)
            => new HookOverlayManager(configuration, pids, rows, processIdColumnIndex: 0,
                runtimeColumnIndex: 1,
                visibilityEventName: visibilityEventName ?? NewVisibilityEventName(),
                dllPathOverride: @"C:\missing\cfx_osd_hook.dll");

        private static string NewVisibilityEventName()
            => @"Local\CfxOsdOverlayVisibleTest_" + Guid.NewGuid().ToString("N");

        [TestMethod]
        public void TheManagerOfATestHidesAndShowsItsOwnVisibilityEvent()
        {
            // The event exists and is signalled before the manager opens it, as the live one of a
            // running CapFrameX would be. A manager without a target hides its hook at construction.
            string name = NewVisibilityEventName();
            Assert.AreNotEqual(HookVisibilityChannel.EventName, name);
            using var shared = new System.Threading.EventWaitHandle(true,
                System.Threading.EventResetMode.ManualReset, name);
            using var changes = new Subject<(string key, object value)>();
            using var pids = new BehaviorSubject<int>(0);
            using var rows = new Subject<string[]>();
            var configuration = new Mock<IAppConfiguration>();
            configuration.SetupGet(x => x.OnValueChanged).Returns(changes);
            configuration.SetupGet(x => x.EnableHookOverlay).Returns(true);
            configuration.SetupGet(x => x.IsOverlayActive).Returns(true);

            using (NewManager(configuration.Object, pids, rows, name))
                Assert.IsFalse(shared.WaitOne(0), "The manager reset the event it was given.");

            // The channel itself, both ways.
            using var channel = HookVisibilityChannel.Create(initiallyVisible: false, name);
            channel.SetVisible(true);
            Assert.IsTrue(shared.WaitOne(0));
            channel.SetVisible(false);
            Assert.IsFalse(shared.WaitOne(0));
            Assert.ThrowsExactly<ArgumentException>(
                () => HookVisibilityChannel.Create(initiallyVisible: false, " "));
        }

        [TestMethod]
        public void TheVisibilityIsAlsoInSharedMemoryForTheHook()
        {
            // VisibleState in the hook's overlay.cpp: { magic, version, visible, reserved }.
            string name = NewVisibilityEventName();
            using (var channel = HookVisibilityChannel.Create(initiallyVisible: true, name))
            {
                using var map = System.IO.MemoryMappedFiles.MemoryMappedFile.OpenExisting(
                    name + "_State", System.IO.MemoryMappedFiles.MemoryMappedFileRights.Read);
                using var view = map.CreateViewAccessor(0, 16, System.IO.MemoryMappedFiles.MemoryMappedFileAccess.Read);
                Assert.AreEqual(0x31565343, view.ReadInt32(0));
                Assert.AreEqual(1, view.ReadInt32(4));
                Assert.AreEqual(1, view.ReadInt32(8), "The initial state.");
                channel.SetVisible(false);
                Assert.AreEqual(0, view.ReadInt32(8));
                channel.SetVisible(true);
                Assert.AreEqual(1, view.ReadInt32(8));
            }
            Assert.ThrowsExactly<System.IO.FileNotFoundException>(
                () => System.IO.MemoryMappedFiles.MemoryMappedFile.OpenExisting(name + "_State"),
                "The mapping ends with the channel.");
        }

        [TestMethod]
        public void AReservedNameLeavesTheHookWithTheEvent()
        {
            // Another process may hold the name without memory behind it: a write there would fault.
            string name = NewVisibilityEventName();
            using var reserved = System.IO.MemoryMappedFiles.MemoryMappedFile.CreateNew(name + "_State", 16,
                System.IO.MemoryMappedFiles.MemoryMappedFileAccess.ReadWrite,
                System.IO.MemoryMappedFiles.MemoryMappedFileOptions.DelayAllocatePages,
                System.IO.HandleInheritability.None);
            using var shared = new System.Threading.EventWaitHandle(false,
                System.Threading.EventResetMode.ManualReset, name);
            using var channel = HookVisibilityChannel.Create(initiallyVisible: false, name);
            channel.SetVisible(true);
            Assert.IsTrue(shared.WaitOne(0));
        }

        [TestMethod]
        public void ForeignPresenterActivity_FollowsCurrentNativeState()
        {
            Assert.IsTrue(HookOverlayManager.ResolveForeignPresenterActivity(
                previousActivity: false, hasNativeStatus: true, reportedActivity: true));
            Assert.IsFalse(HookOverlayManager.ResolveForeignPresenterActivity(
                previousActivity: true, hasNativeStatus: true, reportedActivity: false));
        }

        [TestMethod]
        public void ForeignPresenterActivity_PreservesStateWithoutNativeSample()
        {
            Assert.IsTrue(HookOverlayManager.ResolveForeignPresenterActivity(
                previousActivity: true, hasNativeStatus: false, reportedActivity: false));
        }

        [TestMethod]
        public void EarlyInjectionLearning_RequiresANativeQueueMissTransition()
        {
            Assert.IsTrue(HookOverlayManager.ShouldRememberEarlyInjectionTarget(
                previousRequirement: false, hasNativeStatus: true,
                reportedRequirement: true));
            Assert.IsFalse(HookOverlayManager.ShouldRememberEarlyInjectionTarget(
                previousRequirement: true, hasNativeStatus: true,
                reportedRequirement: true));
            Assert.IsFalse(HookOverlayManager.ShouldRememberEarlyInjectionTarget(
                previousRequirement: false, hasNativeStatus: false,
                reportedRequirement: true));
            Assert.IsFalse(HookOverlayManager.ShouldRememberEarlyInjectionTarget(
                previousRequirement: false, hasNativeStatus: true,
                reportedRequirement: false));
        }

        [TestMethod]
        public void EarlyInjectionLearning_UsesD3D12BeforeADynamicXeFgLoad()
        {
            Assert.AreEqual("d3d12.dll",
                HookOverlayManager.ResolveLearnedEarlyInjectionGateModule(
                    "LIBXESS_FG.DLL"));
            Assert.AreEqual("sl.interposer.dll",
                HookOverlayManager.ResolveLearnedEarlyInjectionGateModule(
                    "sl.interposer.dll"));
            Assert.IsNull(HookOverlayManager.ResolveLearnedEarlyInjectionGateModule(null));
        }

        [TestMethod]
        public void EvaluateNative_ReportsMissedXeFgInitializationQueue()
        {
            NativeHookStatusSnapshot native = ReadySnapshot();
            native.Flags |= NativeHookStatusFlags.ForeignPresenter |
                            NativeHookStatusFlags.EarlyInjectionRequired;

            HookOverlayStatus status = HookOverlayStatusEvaluator.EvaluateNative(
                42, "DXGI", native, Now);

            Assert.AreEqual(EHookOverlayStatus.Initializing, status.State);
            StringAssert.Contains(status.Detail, "initialization queue");
            StringAssert.Contains(status.Detail, "restart the game");
        }

        [TestMethod]
        public void EvaluateNative_ReturnsActiveForFreshRenderedHeartbeat()
        {
            NativeHookStatusSnapshot native = ReadySnapshot();

            HookOverlayStatus status = HookOverlayStatusEvaluator.EvaluateNative(
                42, "DXGI", native, Now);

            Assert.AreEqual(EHookOverlayStatus.Active, status.State);
            Assert.AreEqual(500, status.HeartbeatAgeMilliseconds);
            Assert.AreEqual(1, status.SteadyRefcount);
            Assert.AreEqual(0, status.ReleaseThreshold);
        }

        [TestMethod]
        public void EvaluateNative_ReturnsIdleAfterThreeMissedHeartbeats()
        {
            NativeHookStatusSnapshot native = ReadySnapshot();
            native.LastHeartbeatTickMs = (long)(Now - HookStatusProbe.HeartbeatStaleAfterMs - 1);

            HookOverlayStatus status = HookOverlayStatusEvaluator.EvaluateNative(
                42, "DXGI", native, Now);

            Assert.AreEqual(EHookOverlayStatus.Idle, status.State);
        }

        [TestMethod]
        public void EvaluateNative_ReturnsHiddenWhilePresentRemainsLive()
        {
            NativeHookStatusSnapshot native = ReadySnapshot();
            native.Flags &= ~NativeHookStatusFlags.Visible;

            HookOverlayStatus status = HookOverlayStatusEvaluator.EvaluateNative(
                42, "DXGI", native, Now);

            Assert.AreEqual(EHookOverlayStatus.Hidden, status.State);
        }

        [TestMethod]
        public void EvaluateNative_WaitsForFirstPresent()
        {
            var native = new NativeHookStatusSnapshot
            {
                Flags = NativeHookStatusFlags.Loaded | NativeHookStatusFlags.HooksArmed
            };

            HookOverlayStatus status = HookOverlayStatusEvaluator.EvaluateNative(
                42, "DXGI", native, Now);

            Assert.AreEqual(EHookOverlayStatus.Waiting, status.State);
        }

        [TestMethod]
        public void EvaluateNative_NamesTheInstallPhaseWhileHooksAreNotArmed()
        {
            // A version-2 hook publishes the InstallHooks step it is in. When the install stops
            // (the FidelityFX export arming hang), this is what tells the reader where.
            var native = new NativeHookStatusSnapshot
            {
                Version = HookStatusProbe.Version2,
                Flags = NativeHookStatusFlags.Loaded,
                InstallPhase = NativeHookInstallPhase.FidelityFxExports,
                InstallDetail = (1 << 8) | 2
            };

            HookOverlayStatus status = HookOverlayStatusEvaluator.EvaluateNative(
                42, "DXGI", native, Now);

            Assert.AreEqual(EHookOverlayStatus.Initializing, status.State);
            StringAssert.Contains(status.Detail, "phase FidelityFxExports");
            StringAssert.Contains(status.Detail, "module 1, export 2");
        }

        [TestMethod]
        public void EvaluateNative_KeepsThePlainInstallTextForAVersion1Hook()
        {
            var native = new NativeHookStatusSnapshot
            {
                Version = HookStatusProbe.Version1,
                Flags = NativeHookStatusFlags.Loaded
            };

            HookOverlayStatus status = HookOverlayStatusEvaluator.EvaluateNative(
                42, "DXGI", native, Now);

            Assert.AreEqual(EHookOverlayStatus.Initializing, status.State);
            StringAssert.EndsWith(status.Detail, "installing DXGI hooks.");
            Assert.IsFalse(status.Detail.Contains("phase"));
            Assert.IsNull(HookOverlayStatusEvaluator.DescribeInstallPhase(
                NativeHookInstallPhase.None, 0));
        }

        [TestMethod]
        public void EvaluateNative_AppendsTheLastDeclineReasonWhileInitializing()
        {
            NativeHookStatusSnapshot native = ReadySnapshot();
            native.Flags &= ~NativeHookStatusFlags.Rendered;
            native.LastDeclineReason = NativeHookDeclineReason.D3D12NoQueue;

            HookOverlayStatus status = HookOverlayStatusEvaluator.EvaluateNative(
                42, "DXGI", native, Now);

            Assert.AreEqual(EHookOverlayStatus.Initializing, status.State);
            StringAssert.Contains(status.Detail, "no compatible D3D12 command queue");
        }

        [TestMethod]
        public void EvaluateNative_DoesNotExplainAHiddenOverlayWithItsOwnReason()
        {
            // "Hidden because hidden" says nothing; a stuck owner deferral does.
            NativeHookStatusSnapshot hidden = ReadySnapshot();
            hidden.Flags &= ~NativeHookStatusFlags.Visible;
            hidden.LastDeclineReason = NativeHookDeclineReason.Hidden;
            NativeHookStatusSnapshot deferred = ReadySnapshot();
            deferred.Flags &= ~NativeHookStatusFlags.Visible;
            deferred.LastDeclineReason = NativeHookDeclineReason.OwnerDeferral;

            Assert.IsFalse(HookOverlayStatusEvaluator.EvaluateNative(42, "DXGI", hidden, Now)
                .Detail.Contains("Last decline"));
            StringAssert.Contains(
                HookOverlayStatusEvaluator.EvaluateNative(42, "DXGI", deferred, Now).Detail,
                "previous resource owner");
        }

        [TestMethod]
        public void EvaluateNative_NamesTheFrameGenerationTechnologyOfAForeignPresenter()
        {
            NativeHookStatusSnapshot native = ReadySnapshot();
            native.Flags |= NativeHookStatusFlags.ForeignPresenter;
            native.FgTechnology = 1;

            HookOverlayStatus status = HookOverlayStatusEvaluator.EvaluateNative(
                42, "DXGI", native, Now);

            Assert.AreEqual(EHookOverlayStatus.Initializing, status.State);
            StringAssert.Contains(status.Detail, "(DLSS-FG)");
            Assert.IsNull(HookOverlayStatusEvaluator.DescribeFrameGenerationTechnology(0));
        }

        [TestMethod]
        public void WithProbe_ReportsProbingWhileAStageIsUnderObservation()
        {
            NativeHookStatusSnapshot native = ReadySnapshot();
            native.Flags &= ~NativeHookStatusFlags.Rendered;
            HookOverlayStatus initializing = HookOverlayStatusEvaluator.EvaluateNative(
                42, "DXGI", native, Now);
            var probe = new HookProbeStatusView(observing: true, stageNumber: 2, stageCount: 3,
                stageName: "generic D3D12", remainingMs: 4200);

            HookOverlayStatus status = HookOverlayStatusEvaluator.WithProbe(initializing, in probe, overlayActive: true);

            Assert.AreEqual(EHookOverlayStatus.Probing, status.State);
            StringAssert.Contains(status.Detail, "stage 2/3: generic D3D12 (5 s left)");
            Assert.AreEqual("Probing", HookOverlayStatusLabel.ForState(EHookOverlayStatus.Probing));
            Assert.AreEqual("Restart game",
                HookOverlayStatusLabel.ForState(EHookOverlayStatus.RestartPending));
        }

        // Hiding the overlay makes a verified stage confirm itself again once it is shown. Until then
        // the status is the one the user chose, as it is for a Vulkan game. With the overlay on, a hook
        // that draws nothing yet reports the same native state, and that is a stage under observation.
        [TestMethod]
        [DataRow(false, EHookOverlayStatus.Hidden)]
        [DataRow(true, EHookOverlayStatus.Probing)]
        public void WithProbe_HiddenIsTheAnswerOnlyWhileTheOverlayIsOff(bool overlayActive, EHookOverlayStatus expected)
        {
            NativeHookStatusSnapshot native = ReadySnapshot();
            native.Flags &= ~NativeHookStatusFlags.Visible;
            HookOverlayStatus hidden = HookOverlayStatusEvaluator.EvaluateNative(
                42, "DXGI", native, Now);
            var probe = new HookProbeStatusView(true, 1, 1, "vendor-aware", 15000);

            HookOverlayStatus status = HookOverlayStatusEvaluator.WithProbe(hidden, in probe, overlayActive);

            Assert.AreEqual(expected, status.State);
        }

        [TestMethod]
        public void WithProbe_LeavesActiveAndErrorAlone()
        {
            HookOverlayStatus active = HookOverlayStatusEvaluator.EvaluateNative(
                42, "DXGI", ReadySnapshot(), Now);
            var probe = new HookProbeStatusView(true, 1, 2, "vendor-aware", 1000);
            var idle = new HookProbeStatusView(false, 1, 2, "vendor-aware", 1000);

            Assert.AreSame(active, HookOverlayStatusEvaluator.WithProbe(active, in probe, overlayActive: true));
            NativeHookStatusSnapshot native = ReadySnapshot();
            native.Flags &= ~NativeHookStatusFlags.Rendered;
            HookOverlayStatus initializing = HookOverlayStatusEvaluator.EvaluateNative(
                42, "DXGI", native, Now);
            Assert.AreSame(initializing, HookOverlayStatusEvaluator.WithProbe(initializing, in idle, overlayActive: true));
        }

        [TestMethod]
        public void EvaluateNative_ReportsNativeRendererError()
        {
            NativeHookStatusSnapshot native = ReadySnapshot();
            native.Flags |= NativeHookStatusFlags.Error;
            native.LastError = 2;

            HookOverlayStatus status = HookOverlayStatusEvaluator.EvaluateNative(
                42, "DXGI", native, Now);

            Assert.AreEqual(EHookOverlayStatus.Error, status.State);
            StringAssert.Contains(status.Detail, "renderer creation failed");
        }

        [TestMethod]
        public void EvaluateVulkan_ReturnsActiveForFreshLayerPresent()
        {
            var native = new VulkanActivitySnapshot
            {
                IsLayerLoaded = true,
                LastVulkanPresentTickMs = (long)Now - 250
            };

            HookOverlayStatus status = HookOverlayStatusEvaluator.EvaluateVulkan(
                42, "Vulkan", native, Now, overlayVisible: true);

            Assert.AreEqual(EHookOverlayStatus.Active, status.State);
            Assert.AreEqual(250, status.HeartbeatAgeMilliseconds);
        }

        [TestMethod]
        public void EvaluateVulkan_ReturnsIdleForStaleLayerPresent()
        {
            var native = new VulkanActivitySnapshot
            {
                IsLayerLoaded = true,
                LastVulkanPresentTickMs =
                    (long)(Now - HookStatusProbe.HeartbeatStaleAfterMs - 1)
            };

            HookOverlayStatus status = HookOverlayStatusEvaluator.EvaluateVulkan(
                42, "Vulkan", native, Now, overlayVisible: true);

            Assert.AreEqual(EHookOverlayStatus.Idle, status.State);
        }

        [TestMethod]
        public void EvaluateVulkan_ReportsFallbackWhenTheCompositorCannotServeTheQueueFamily()
        {
            // The layer is healthy and presents keep arriving; it simply cannot draw on the
            // family this title presents from. Reporting Active here claimed an overlay that was
            // never on screen, which is how a whole class of missing-OSD reports stayed invisible.
            var native = new VulkanActivitySnapshot
            {
                IsLayerLoaded = true,
                LastVulkanPresentTickMs = (long)Now - 250,
                CompositeState = VulkanCompositeState.UnsupportedQueueFamily
            };

            HookOverlayStatus status = HookOverlayStatusEvaluator.EvaluateVulkan(
                42, "Vulkan", native, Now, overlayVisible: true);

            Assert.AreEqual(EHookOverlayStatus.Unavailable, status.State);
            StringAssert.Contains(status.Detail, "queue family");
        }

        [TestMethod]
        public void EvaluateVulkan_PrefersHiddenOverFallbackWhileTheOverlayIsOff()
        {
            // A switched-off overlay is not compositing by design. Surfacing the pass-through as
            // a fallback there would report a problem the user created on purpose.
            var native = new VulkanActivitySnapshot
            {
                IsLayerLoaded = true,
                LastVulkanPresentTickMs = (long)Now - 250,
                CompositeState = VulkanCompositeState.UnsupportedQueueFamily
            };

            HookOverlayStatus status = HookOverlayStatusEvaluator.EvaluateVulkan(
                42, "Vulkan", native, Now, overlayVisible: false);

            Assert.AreEqual(EHookOverlayStatus.Hidden, status.State);
        }

        [TestMethod]
        public void EvaluateVulkan_ReturnsHiddenForLiveLayerWhenOverlayIsHidden()
        {
            var native = new VulkanActivitySnapshot
            {
                IsLayerLoaded = true,
                LastVulkanPresentTickMs = (long)Now - 250
            };

            HookOverlayStatus status = HookOverlayStatusEvaluator.EvaluateVulkan(
                42, "Vulkan", native, Now, overlayVisible: false);

            Assert.AreEqual(EHookOverlayStatus.Hidden, status.State);
        }

        [TestMethod]
        public void EvaluateVulkan_ReturnsErrorWhenCompositorYieldsToDxgi()
        {
            var native = new VulkanActivitySnapshot
            {
                IsLayerLoaded = true,
                LastVulkanPresentTickMs = (long)Now - 250,
                PreferredBackend = 1
            };

            HookOverlayStatus status = HookOverlayStatusEvaluator.EvaluateVulkan(
                42, "Vulkan", native, Now, overlayVisible: true);

            Assert.AreEqual(EHookOverlayStatus.Error, status.State);
        }

        [TestMethod]
        public void ShouldUseVulkanStatus_PrefersFreshVulkanEvidenceOverReportedDxgi()
        {
            bool useVulkan = HookOverlayManager.ShouldUseVulkanStatus("DXGI",
                hasVulkanStatus: true, vulkanHeartbeatAgeMs: 250,
                hasDxgiStatus: false, dxgiTransitionStarted: false);

            Assert.IsTrue(useVulkan);
        }

        [TestMethod]
        public void ShouldUseVulkanStatus_KeepsPausedVulkanWithoutDxgiTakeover()
        {
            bool useVulkan = HookOverlayManager.ShouldUseVulkanStatus("DXGI",
                hasVulkanStatus: true, vulkanHeartbeatAgeMs: 10000,
                hasDxgiStatus: false, dxgiTransitionStarted: false);

            Assert.IsTrue(useVulkan);
        }

        [TestMethod]
        public void ShouldUseVulkanStatus_AllowsConfirmedDxgiTakeoverAfterVulkanStops()
        {
            bool useVulkan = HookOverlayManager.ShouldUseVulkanStatus("DXGI",
                hasVulkanStatus: true, vulkanHeartbeatAgeMs: 10000,
                hasDxgiStatus: true, dxgiTransitionStarted: true);

            Assert.IsFalse(useVulkan);
        }

        [TestMethod]
        public void IsDxgiInjectionAllowed_SuppressedDuringTheVulkanLayerStartupGrace()
        {
            bool allowed = HookOverlayManager.IsDxgiInjectionAllowed(
                probeSucceeded: true, hasRecentVulkanPresent: false,
                vulkanLayerLoaded: true, vulkanLayerHasEverPresented: false,
                vulkanLayerFirstPresentGraceElapsed: false);

            Assert.IsFalse(allowed);
        }

        [TestMethod]
        public void IsDxgiInjectionAllowed_AllowsDxgiWhenLoadedLayerNeverPresents()
        {
            // Crysis Remastered creates Vulkan objects for an auxiliary API while its actual
            // swapchain remains DXGI. Module presence alone must not block that title forever.
            bool allowed = HookOverlayManager.IsDxgiInjectionAllowed(
                probeSucceeded: true, hasRecentVulkanPresent: false,
                vulkanLayerLoaded: true, vulkanLayerHasEverPresented: false,
                vulkanLayerFirstPresentGraceElapsed: true);

            Assert.IsTrue(allowed);
        }

        [TestMethod]
        public void IsDxgiInjectionAllowed_DoesNotExpireAnEstablishedVulkanRenderer()
        {
            // A paused Vulkan title can have no recent heartbeat. Once it has presented, the
            // startup timeout must never reinterpret it as a DXGI renderer.
            bool allowed = HookOverlayManager.IsDxgiInjectionAllowed(
                probeSucceeded: true, hasRecentVulkanPresent: false,
                vulkanLayerLoaded: true, vulkanLayerHasEverPresented: true,
                vulkanLayerFirstPresentGraceElapsed: true);

            Assert.IsFalse(allowed);
        }

        [TestMethod]
        public void HasVulkanLayerFirstPresentGraceElapsed_UsesTheConfiguredBoundary()
        {
            long graceTicks = System.Math.Max(1,
                System.Diagnostics.Stopwatch.Frequency *
                (long)HookOverlayManager.VulkanLayerFirstPresentGraceMs / 1000L);
            long since = 1234;

            Assert.IsFalse(HookOverlayManager.HasVulkanLayerFirstPresentGraceElapsed(
                since, since + graceTicks - 1));
            Assert.IsTrue(HookOverlayManager.HasVulkanLayerFirstPresentGraceElapsed(
                since, since + graceTicks));
            Assert.IsFalse(HookOverlayManager.HasVulkanLayerFirstPresentGraceElapsed(
                since, since - 1));
        }

        [TestMethod]
        public void IsDxgiInjectionAllowed_AllowsDxgiWithoutTheVulkanLayer()
        {
            bool allowed = HookOverlayManager.IsDxgiInjectionAllowed(
                probeSucceeded: true, hasRecentVulkanPresent: false,
                vulkanLayerLoaded: false);

            Assert.IsTrue(allowed);
        }

        [TestMethod]
        public void IsDxgiInjectionAllowed_SuppressedWhenTheLayerCheckIsInconclusive()
        {
            // An unreadable module list is not evidence that no Vulkan layer is present, and
            // injection cannot be undone once it happened.
            bool allowed = HookOverlayManager.IsDxgiInjectionAllowed(
                probeSucceeded: true, hasRecentVulkanPresent: false,
                vulkanLayerLoaded: false, vulkanLayerCheckInconclusive: true);

            Assert.IsFalse(allowed);
        }

        [TestMethod]
        public void IsDxgiInjectionAllowed_NeverOverridesVulkanOrProbeFailure()
        {
            Assert.IsFalse(HookOverlayManager.IsDxgiInjectionAllowed(
                probeSucceeded: true, hasRecentVulkanPresent: true,
                vulkanLayerLoaded: false));
            Assert.IsFalse(HookOverlayManager.IsDxgiInjectionAllowed(
                probeSucceeded: false, hasRecentVulkanPresent: false,
                vulkanLayerLoaded: false));
        }

        [TestMethod]
        public void HasRendererInitializationStalled_TrueOnceTheTimeoutElapsed()
        {
            ulong since = 1000;

            Assert.IsFalse(HookOverlayManager.HasRendererInitializationStalled(
                since, since + HookOverlayManager.HookRendererReadyTimeoutMs - 1));
            Assert.IsTrue(HookOverlayManager.HasRendererInitializationStalled(
                since, since + HookOverlayManager.HookRendererReadyTimeoutMs));
        }

        [TestMethod]
        public void HasRendererInitializationStalled_IgnoresUntrackedOrRolledBackClock()
        {
            Assert.IsFalse(HookOverlayManager.HasRendererInitializationStalled(
                initializingSinceTickMs: 0, nowTickMs: ulong.MaxValue));
            Assert.IsFalse(HookOverlayManager.HasRendererInitializationStalled(
                initializingSinceTickMs: 5000, nowTickMs: 4000));
        }

        [TestMethod]
        public void HasFirstPresentTimedOut_TrueAfterFifteenSeconds()
        {
            ulong since = 1000;

            Assert.IsFalse(HookOverlayManager.HasFirstPresentTimedOut(since, since + 14999));
            Assert.IsTrue(HookOverlayManager.HasFirstPresentTimedOut(since, since + 15000));
        }

        [TestMethod]
        public void HasFirstPresentTimedOut_IgnoresUntrackedOrRolledBackClock()
        {
            Assert.IsFalse(HookOverlayManager.HasFirstPresentTimedOut(
                waitingSinceTickMs: 0, nowTickMs: ulong.MaxValue));
            Assert.IsFalse(HookOverlayManager.HasFirstPresentTimedOut(
                waitingSinceTickMs: 5000, nowTickMs: 4000));
        }

        [TestMethod]
        public void EarlyInjectionTargetMatch_RequiresTheSameExecutableIdentity()
        {
            const string path =
                @"C:\Games\Dying Light The Beast\DyingLightGame_TheBeast_x64_rwdi.exe";

            Assert.IsTrue(HookOverlayManager.IsEarlyInjectionTargetMatch(
                "DyingLightGame_TheBeast_x64_rwdi", path,
                "dyinglightgame_thebeast_x64_rwdi", path.ToUpperInvariant()));
            Assert.IsTrue(HookOverlayManager.IsEarlyInjectionTargetMatch(
                "DyingLightGame_TheBeast_x64_rwdi", null,
                "dyinglightgame_thebeast_x64_rwdi", path));
            Assert.IsFalse(HookOverlayManager.IsEarlyInjectionTargetMatch(
                "DyingLightGame_TheBeast_x64_rwdi", path,
                "DyingLightGame_TheBeast_x64_rwdi", @"D:\Other\game.exe"));
            Assert.IsFalse(HookOverlayManager.IsEarlyInjectionTargetMatch(
                "DyingLightGame_TheBeast_x64_rwdi", path,
                "unrelated", path));
        }

        [TestMethod]
        public void EarlyInjectionModuleGate_RequiresAMappedModule()
        {
            int processId = Process.GetCurrentProcess().Id;

            Assert.IsTrue(HookTargetPolicy.TryFindLoadedModule(processId,
                new[] { "kernel32.dll" }, out string loadedModule,
                out string error), error);
            Assert.IsTrue(string.Equals("kernel32.dll", loadedModule,
                System.StringComparison.OrdinalIgnoreCase));

            Assert.IsTrue(HookTargetPolicy.TryFindLoadedModule(processId,
                new[] { "definitely-not-loaded-cfx-test.dll" },
                out loadedModule, out error), error);
            Assert.IsNull(loadedModule);
        }

        [TestMethod]
        public void Constructor_AcceptsTheBehaviorSubjectsSynchronousInitialPid()
        {
            using var changes = new Subject<(string key, object value)>();
            using var pids = new BehaviorSubject<int>(0);
            using var rows = new Subject<string[]>();
            var configuration = new Mock<IAppConfiguration>();
            configuration.SetupGet(x => x.OnValueChanged).Returns(changes);
            configuration.SetupGet(x => x.EnableHookOverlay).Returns(true);
            configuration.SetupGet(x => x.IsOverlayActive).Returns(true);

            using var manager = NewManager(configuration.Object, pids, rows);
        }

        [TestMethod]
        public void TheShowRaisesTheVisibilityAfterThePublishers_TheHideBeforeThem()
        {
            // 2026-12-12: the visibility went up first, and a present of the hook read the hide
            // state of the metrics (target 0, no entries) and design channels before they were
            // published again: it dropped the design for the classic layout for about 20 ms.
            using var changes = new Subject<(string key, object value)>();
            using var pids = new BehaviorSubject<int>(0);
            using var rows = new Subject<string[]>();
            var configuration = new Mock<IAppConfiguration>();
            configuration.SetupGet(x => x.OnValueChanged).Returns(changes);
            configuration.SetupGet(x => x.EnableHookOverlay).Returns(true);
            bool active = true;
            configuration.SetupGet(x => x.IsOverlayActive).Returns(() => active);
            using var manager = NewManager(configuration.Object, pids, rows);
            var order = new List<string>();
            manager.VisibilityUpdated = _ => order.Add("visibility");
            // The publishers subscribe after the manager, as in the Bootstrapper.
            using var publishers = changes.Where(x => x.key == nameof(IAppConfiguration.IsOverlayActive))
                .Subscribe(_ => order.Add("publishers"));
            void Toggle(bool shown)
            {
                active = shown;
                changes.OnNext((nameof(IAppConfiguration.IsOverlayActive), shown));
            }

            Toggle(false);
            Toggle(true);
            CollectionAssert.AreEqual(new[] { "visibility", "publishers", "visibility", "publishers" }, order,
                "Without ShowAfterPublishers both toggles reach the hook first.");

            order.Clear();
            manager.ShowAfterPublishers();
            Toggle(false);
            CollectionAssert.AreEqual(new[] { "visibility", "publishers" }, order,
                "A hide hides the hook before the publishers withdraw its data.");
            order.Clear();
            Toggle(true);
            CollectionAssert.AreEqual(new[] { "publishers", "visibility" }, order,
                "A show raises the visibility after the publishers published.");
        }

        [TestMethod]
        public void HasRecentTargetFrames_FollowsThePresentMonRowsOfTheSelectedPid()
        {
            int pid = Process.GetCurrentProcess().Id;
            using var changes = new Subject<(string key, object value)>();
            using var pids = new BehaviorSubject<int>(0);
            using var rows = new Subject<string[]>();
            var configuration = new Mock<IAppConfiguration>();
            configuration.SetupGet(x => x.OnValueChanged).Returns(changes);
            // Not selected: rows are tracked for the probe but nothing is injected.
            configuration.SetupGet(x => x.EnableHookOverlay).Returns(false);
            configuration.SetupGet(x => x.IsOverlayActive).Returns(true);
            using var manager = NewManager(configuration.Object, pids, rows);
            ulong now() => HookStatusProbe.CurrentTickCount;

            pids.OnNext(pid);
            Assert.IsFalse(manager.HasRecentTargetFrames(now()), "no row delivered yet");

            rows.OnNext(new[] { (pid + 1).ToString(), "DXGI" });
            Assert.IsFalse(manager.HasRecentTargetFrames(now()), "a row of another process does not count");

            rows.OnNext(new[] { pid.ToString(), "DXGI" });
            Assert.IsTrue(manager.HasRecentTargetFrames(now()));
            Assert.IsFalse(manager.HasRecentTargetFrames(
                now() + HookCompatibilityVerdictClassifier.ProbeTargetPresentRecentMs + 1000),
                "PresentMon went quiet");

            rows.OnNext(new[] { pid.ToString(), "DXGI" });
            pids.OnNext(0);
            pids.OnNext(pid);
            Assert.IsFalse(manager.HasRecentTargetFrames(now()),
                "a newly selected process does not inherit the rows of the previous selection");
        }

        [TestMethod]
        public void IsInGameUnavailable_ForD3D9()
        {
            bool unavailable = HookOverlayManager.IsInGameUnavailable(
                hookEnabled: true, processId: 42, runtime: "D3D9");

            Assert.IsTrue(unavailable);
        }

        [TestMethod]
        public void HookFreeFallback_StandsInForD3D9ButNotOther()
        {
            // Resident Evil 6 (BH6.exe) on 2026-10-28: the in-game overlay was unavailable for
            // D3D9 and nothing drew.
            string d3d9 = HookOverlayManager.GetInGameUnavailableReason(true, 3288, "D3D9");
            Assert.IsTrue(HookOverlayManager.IsHookFreeFallback(d3d9, null, "D3D9"));

            // A block changes the reason, not that the in-game renderer cannot draw on D3D9.
            const string antiCheat = "anti-cheat module 'EasyAntiCheat.dll' matched 'easyanticheat'";
            Assert.IsTrue(HookOverlayManager.IsHookFreeFallback(HookOverlayManager
                .GetInGameUnavailableReason(true, 3288, "D3D9", antiCheat), antiCheat, "D3D9"));

            // Another renderer selected or the game gone.
            Assert.IsFalse(HookOverlayManager.IsHookFreeFallback(HookOverlayManager
                .GetInGameUnavailableReason(false, 3288, "D3D9"), null, "D3D9"));
            Assert.IsFalse(HookOverlayManager.IsHookFreeFallback(HookOverlayManager
                .GetInGameUnavailableReason(true, 3288, "D3D9", targetProcessAlive: false),
                null, "D3D9"));

            // "Other" stays unavailable without a stand-in: Vulkan titles outside DXGI report it
            // too, and the Vulkan layer may draw there.
            string other = HookOverlayManager.GetInGameUnavailableReason(true, 42, "Other");
            Assert.IsNotNull(other);
            Assert.IsFalse(HookOverlayManager.IsHookFreeFallback(other, null, "Other"));

            // A hook that failed on a DXGI game leaves it without an overlay.
            string failed = HookOverlayManager.GetInGameUnavailableReason(true, 42, "DXGI",
                nativeFallbackReason: "in-game hook injection failed (5)");
            Assert.IsFalse(HookOverlayManager.IsHookFreeFallback(failed, null, "DXGI"));
        }

        [TestMethod]
        public void HookFreeFallback_StandsInForFinalPolicyDenials()
        {
            Assert.IsTrue(HookTargetPolicy.IsInjectionBlacklisted("cs2", out string blacklisted));
            Assert.IsTrue(HookTargetPolicy.IsInjectionBlacklisted("VALORANT-Win64-Shipping.exe",
                out string vanguard));
            foreach (string final in new[]
            {
                HookTargetPolicy.GetAntiCheatReason("EasyAntiCheat_EOS.dll", "easyanticheat"),
                HookTargetPolicy.GetAntiCheatReason("BEClient_x64.dll", "beclient"),
                blacklisted,
                vanguard
            })
            {
                Assert.IsTrue(HookTargetPolicy.RequestsHookFreeFallback(final), final);
                Assert.IsFalse(HookTargetPolicy.IsTransientStartupFailure(final), final);
                Assert.IsTrue(HookOverlayManager.IsHookFreeFallback(HookOverlayManager
                    .GetInGameUnavailableReason(true, 42, "DXGI", final), final, "DXGI"), final);
                // Another renderer selected or the game gone.
                Assert.IsFalse(HookOverlayManager.IsHookFreeFallback(HookOverlayManager
                    .GetInGameUnavailableReason(false, 42, "DXGI", final), final, "DXGI"), final);
                Assert.IsFalse(HookOverlayManager.IsHookFreeFallback(HookOverlayManager
                    .GetInGameUnavailableReason(true, 42, "DXGI", final, targetProcessAlive: false),
                    final, "DXGI"), final);
            }

            // Startup failures often pass within seconds; switching the window each time would
            // create and remove it.
            foreach (string transient in new[]
            {
                "process identity check failed (Process with an Id of 42 is not running.)",
                "module scan failed (5)",
                "module scan returned no modules (299)",
                "module enumeration failed (299)"
            })
            {
                Assert.IsTrue(HookTargetPolicy.IsTransientStartupFailure(transient), transient);
                Assert.IsFalse(HookTargetPolicy.RequestsHookFreeFallback(transient), transient);
                Assert.IsFalse(HookOverlayManager.IsHookFreeFallback(HookOverlayManager
                    .GetInGameUnavailableReason(true, 42, "DXGI", transient), transient, "DXGI"),
                    transient);
            }
        }

        [TestMethod]
        public void HookFreeFallbackStream_FollowsTheRuntimeOfTheSelectedPid()
        {
            int pid = Process.GetCurrentProcess().Id;
            using var changes = new Subject<(string key, object value)>();
            using var pids = new BehaviorSubject<int>(0);
            using var rows = new Subject<string[]>();
            var configuration = new Mock<IAppConfiguration>();
            configuration.SetupGet(x => x.OnValueChanged).Returns(changes);
            configuration.SetupGet(x => x.EnableHookOverlay).Returns(true);
            configuration.SetupGet(x => x.IsOverlayActive).Returns(true);
            using var manager = NewManager(configuration.Object, pids, rows);
            bool standsIn() => manager.HookFreeFallbackStream.FirstAsync().Wait();

            Assert.IsFalse(standsIn(), "no target yet");
            pids.OnNext(pid);
            rows.OnNext(new[] { pid.ToString(), "D3D9" });
            Assert.IsTrue(standsIn(), "a D3D9 game gets the hook-free overlay");

            pids.OnNext(0);
            Assert.IsFalse(standsIn(), "nothing stands in without a target");

            pids.OnNext(pid);
            rows.OnNext(new[] { pid.ToString(), "Other" });
            Assert.IsFalse(standsIn(), "Other may be a Vulkan title the layer draws in");
        }

        [TestMethod]
        public void ASecondRuntimeOfTheTargetDoesNotDecideItsRuntime()
        {
            // CS2 on 2026-11-17 presented through DXGI and Other. Following the latest row flipped
            // the runtime in bursts of up to 26 per second, each one a re-evaluation of the target
            // and a log line.
            int pid = Process.GetCurrentProcess().Id;
            using var changes = new Subject<(string key, object value)>();
            using var pids = new BehaviorSubject<int>(0);
            using var rows = new Subject<string[]>();
            var configuration = new Mock<IAppConfiguration>();
            configuration.SetupGet(x => x.OnValueChanged).Returns(changes);
            configuration.SetupGet(x => x.EnableHookOverlay).Returns(true);
            configuration.SetupGet(x => x.IsOverlayActive).Returns(true);
            using var manager = NewManager(configuration.Object, pids, rows);
            bool standsIn() => manager.HookFreeFallbackStream.FirstAsync().Wait();

            pids.OnNext(pid);
            for (int i = 0; i < 20; i++)
                rows.OnNext(new[] { pid.ToString(), "Other" });
            rows.OnNext(new[] { pid.ToString(), "D3D9" });
            Assert.IsFalse(standsIn(), "one D3D9 present does not make the target a D3D9 game");

            for (int i = 0; i < 50; i++)
                rows.OnNext(new[] { pid.ToString(), "D3D9" });
            Assert.IsTrue(standsIn(), "the runtime of most presents decides");
        }

        [TestMethod]
        public void IsInGameUnavailable_NotForNativeRenderers()
        {
            Assert.IsFalse(HookOverlayManager.IsInGameUnavailable(
                hookEnabled: true, processId: 42, runtime: "DXGI"));
            Assert.IsFalse(HookOverlayManager.IsInGameUnavailable(
                hookEnabled: true, processId: 42, runtime: "D3D11"));
            Assert.IsFalse(HookOverlayManager.IsInGameUnavailable(
                hookEnabled: true, processId: 42, runtime: "D3D12"));
            Assert.IsFalse(HookOverlayManager.IsInGameUnavailable(
                hookEnabled: true, processId: 42, runtime: "Vulkan"));
        }

        [TestMethod]
        public void IsInGameUnavailable_ForBlockedTarget()
        {
            bool unavailable = HookOverlayManager.IsInGameUnavailable(
                hookEnabled: true, processId: 42, runtime: "DXGI",
                targetBlockReason: "process 'cs2' is on the in-game injection blacklist");

            Assert.IsTrue(unavailable);
        }

        [TestMethod]
        public void IsInGameUnavailable_ForNativeHookFailure()
        {
            bool unavailable = HookOverlayManager.IsInGameUnavailable(
                hookEnabled: true, processId: 42, runtime: "D3D11",
                nativeFallbackReason: "in-game hook injection failed");

            Assert.IsTrue(unavailable);
        }

        [TestMethod]
        public void IsInGameUnavailable_WaitsForEnabledHookAndValidTarget()
        {
            Assert.IsFalse(HookOverlayManager.IsInGameUnavailable(
                hookEnabled: false, processId: 42, runtime: "D3D9"));
            Assert.IsFalse(HookOverlayManager.IsInGameUnavailable(
                hookEnabled: true, processId: 0, runtime: "D3D9"));
            Assert.IsFalse(HookOverlayManager.IsInGameUnavailable(
                hookEnabled: true, processId: 42, runtime: null));
            Assert.IsFalse(HookOverlayManager.IsInGameUnavailable(
                hookEnabled: true, processId: 42, runtime: "<error>"));
        }

        [TestMethod]
        public void IsInGameUnavailable_DoesNotOutliveTargetProcess()
        {
            Assert.IsFalse(HookOverlayManager.IsInGameUnavailable(
                hookEnabled: true, processId: 42, runtime: "DXGI",
                targetBlockReason: "process identity check failed",
                targetProcessAlive: false));
            Assert.IsFalse(HookOverlayManager.IsInGameUnavailable(
                hookEnabled: true, processId: 42, runtime: "D3D11",
                nativeFallbackReason: "native hook status was unavailable",
                targetProcessAlive: false));
            Assert.IsFalse(HookOverlayManager.IsInGameUnavailable(
                hookEnabled: true, processId: 42, runtime: "D3D9",
                targetProcessAlive: false));
        }

        [TestMethod]
        public void CreateInGameUnavailableStatus_ReportsUnavailableWhileVisible()
        {
            HookOverlayStatus status = HookOverlayManager.CreateInGameUnavailableStatus(
                processId: 42, runtime: "D3D9", visible: true);

            Assert.AreEqual(EHookOverlayStatus.Unavailable, status.State);
            StringAssert.Contains(status.Detail, "the in-game overlay is unavailable");
        }

        [TestMethod]
        public void CreateInGameUnavailableStatus_ReportsHiddenWhenOverlayIsOff()
        {
            HookOverlayStatus status = HookOverlayManager.CreateInGameUnavailableStatus(
                processId: 42, runtime: "D3D9", visible: false);

            Assert.AreEqual(EHookOverlayStatus.Hidden, status.State);
            StringAssert.Contains(status.Detail, "the in-game overlay is unavailable");
        }

        [TestMethod]
        public void CreateInGameUnavailableStatus_ReportsNativeFailureReason()
        {
            HookOverlayStatus status = HookOverlayManager.CreateInGameUnavailableStatus(
                processId: 42, runtime: "DXGI", visible: true,
                unavailableReason: "native hook did not publish status within 3 seconds after injection");

            Assert.AreEqual(EHookOverlayStatus.Unavailable, status.State);
            StringAssert.Contains(status.Detail, "did not publish status within 3 seconds");
        }

        [TestMethod]
        public void HasHookStatusTimedOut_WaitsForGracePeriod()
        {
            Assert.IsFalse(HookOverlayManager.HasHookStatusTimedOut(
                injectionSucceeded: true, injectionSucceededTickMs: 1000,
                lastNativeStatusTickMs: 0, hasNativeStatus: false,
                nowTickMs: 1000 + HookOverlayManager.HookHandshakeTimeoutMs - 1));
            Assert.IsTrue(HookOverlayManager.HasHookStatusTimedOut(
                injectionSucceeded: true, injectionSucceededTickMs: 1000,
                lastNativeStatusTickMs: 0, hasNativeStatus: false,
                nowTickMs: 1000 + HookOverlayManager.HookHandshakeTimeoutMs));
        }

        [TestMethod]
        public void HasHookStatusTimedOut_DoesNotFallbackWithNativeStatus()
        {
            Assert.IsFalse(HookOverlayManager.HasHookStatusTimedOut(
                injectionSucceeded: true, injectionSucceededTickMs: 1000,
                lastNativeStatusTickMs: 0, hasNativeStatus: true,
                nowTickMs: 1000 + HookOverlayManager.HookHandshakeTimeoutMs));
        }

        [TestMethod]
        public void HookTargetPolicy_BlacklistsConfiguredProcessesForInjectionOnly()
        {
            Assert.IsTrue(HookTargetPolicy.IsInjectionBlacklisted(
                "AoE2DE_s.exe", out string aoeReason));
            StringAssert.Contains(aoeReason, "in-game injection blacklist");
            Assert.IsTrue(HookOverlayManager.IsInGameUnavailable(
                hookEnabled: true, processId: 4711, runtime: "DXGI",
                targetBlockReason: aoeReason));
            Assert.IsTrue(HookTargetPolicy.IsInjectionBlacklisted(
                "AoMRT_s.exe", out string aomReason));
            Assert.IsTrue(HookOverlayManager.IsInGameUnavailable(
                hookEnabled: true, processId: 4712, runtime: "DXGI",
                targetBlockReason: aomReason));
            Assert.IsTrue(HookTargetPolicy.IsInjectionBlacklisted("CS2.exe", out string reason));
            StringAssert.Contains(reason, "in-game injection blacklist");
            Assert.IsTrue(HookTargetPolicy.IsInjectionBlacklisted(
                "VALORANT-Win64-Shipping.exe", out _));
            Assert.IsFalse(HookTargetPolicy.IsInjectionBlacklisted("hl2.exe", out _));
        }

        [TestMethod]
        public void HookTargetPolicy_OnlyTreatsLoaderReadinessErrorsAsTransient()
        {
            Assert.IsTrue(HookTargetPolicy.IsTransientStartupFailure(
                "module scan returned no modules (18)"));
            Assert.IsTrue(HookTargetPolicy.IsTransientStartupFailure(
                "process identity check failed (process is still starting)"));
            Assert.IsFalse(HookTargetPolicy.IsTransientStartupFailure(
                "anti-cheat module 'beclient_x64.dll' matched 'beclient'"));
            Assert.IsFalse(HookTargetPolicy.IsTransientStartupFailure(
                "process 'cs2' is on the in-game injection blacklist"));
        }

        /// <summary>
        /// The capture file's ResolutionInfo is written from this value. It used to come only
        /// from RTSS, which is never started while the in-game overlay renders — so every
        /// capture taken that way recorded an empty resolution.
        /// </summary>
        [TestMethod]
        public void EvaluateNative_PublishesTheHooksSwapchainExtent()
        {
            var snapshot = ReadySnapshot();
            snapshot.ResolutionX = 2560;
            snapshot.ResolutionY = 1440;

            var status = HookOverlayStatusEvaluator.EvaluateNative(4711, "DXGI", snapshot, Now);

            Assert.AreEqual("2560x1440", status.RenderResolution);
        }

        [TestMethod]
        public void EvaluateNative_ReportsAnUnmeasuredExtentAsUnknown()
        {
            // A hook that has not presented yet publishes 0/0, and so does an older hook build
            // that does not know the field at all. Neither may turn into a "0x0" in the file.
            var status = HookOverlayStatusEvaluator.EvaluateNative(4711, "DXGI", ReadySnapshot(),
                Now);

            Assert.IsNull(status.RenderResolution);
            Assert.IsNull(HookOverlayStatusEvaluator.FormatResolution(0, 0));
            Assert.IsNull(HookOverlayStatusEvaluator.FormatResolution(3840, 0));
            Assert.IsNull(HookOverlayStatusEvaluator.FormatResolution(0, 2160));
        }

        /// <summary>
        /// The capture file's ApiInfo. RTSS answers only for processes it hooked itself, so with
        /// the in-game overlay the hook's own proven device type is the only source.
        /// </summary>
        [TestMethod]
        public void EvaluateNative_PublishesTheProvenDeviceType()
        {
            var d3d11 = ReadySnapshot();
            d3d11.Api = NativeHookApi.D3D11;
            var d3d12 = ReadySnapshot();
            d3d12.Api = NativeHookApi.D3D12;

            // Spelled the way RTSS spells it, so both sources produce comparable records.
            Assert.AreEqual("D3D11",
                HookOverlayStatusEvaluator.EvaluateNative(1, "DXGI", d3d11, Now).RenderApi);
            Assert.AreEqual("D3D12",
                HookOverlayStatusEvaluator.EvaluateNative(1, "DXGI", d3d12, Now).RenderApi);
        }

        [TestMethod]
        public void EvaluateNative_ReportsAnUnprovenDeviceTypeAsUnknown()
        {
            // Before the first present, and for any hook older than the field, this reads 0.
            Assert.IsNull(
                HookOverlayStatusEvaluator.EvaluateNative(1, "DXGI", ReadySnapshot(), Now)
                    .RenderApi);
            Assert.IsNull(HookOverlayStatusEvaluator.FormatApi(NativeHookApi.Unknown));
        }

        [TestMethod]
        public void EvaluateVulkan_ReportsVulkanOnceTheLayerIsLoaded()
        {
            var loaded = new VulkanActivitySnapshot
            {
                IsLayerLoaded = true,
                LastVulkanPresentTickMs = (long)Now - 250
            };
            var notLoaded = new VulkanActivitySnapshot { IsLayerLoaded = false };

            Assert.AreEqual("Vulkan", HookOverlayStatusEvaluator
                .EvaluateVulkan(1, "Vulkan", loaded, Now, overlayVisible: true).RenderApi);
            // Nothing is proven before the layer is in the process.
            Assert.IsNull(HookOverlayStatusEvaluator
                .EvaluateVulkan(1, "Vulkan", notLoaded, Now, overlayVisible: true).RenderApi);
        }

        [TestMethod]
        public void EvaluateVulkan_PublishesTheLayersSwapchainExtent()
        {
            var native = new VulkanActivitySnapshot
            {
                IsLayerLoaded = true,
                LastVulkanPresentTickMs = (long)Now - 250,
                ResolutionX = 3440,
                ResolutionY = 1440
            };

            var active = HookOverlayStatusEvaluator.EvaluateVulkan(1, "Vulkan", native, Now,
                overlayVisible: true);
            var hidden = HookOverlayStatusEvaluator.EvaluateVulkan(1, "Vulkan", native, Now,
                overlayVisible: false);

            Assert.AreEqual(EHookOverlayStatus.Active, active.State);
            Assert.AreEqual("3440x1440", active.RenderResolution);
            // A capture may well be taken with the overlay switched off.
            Assert.AreEqual(EHookOverlayStatus.Hidden, hidden.State);
            Assert.AreEqual("3440x1440", hidden.RenderResolution);
        }

        [TestMethod]
        public void EvaluateVulkan_ReportsAnUnmeasuredExtentAsUnknown()
        {
            // An older layer leaves the packed word at 0, which must not become "0x0".
            var native = new VulkanActivitySnapshot
            {
                IsLayerLoaded = true,
                LastVulkanPresentTickMs = (long)Now - 250
            };

            Assert.IsNull(HookOverlayStatusEvaluator
                .EvaluateVulkan(1, "Vulkan", native, Now, overlayVisible: true)
                .RenderResolution);
        }

        [TestMethod]
        public void EvaluateNative_KeepsTheExtentAcrossEveryLiveState()
        {
            // The resolution must survive the states a capture can end in — a game paused at the
            // end of a run (Idle) or an overlay toggled off (Hidden) still has a resolution.
            var idle = ReadySnapshot();
            idle.ResolutionX = 1920;
            idle.ResolutionY = 1080;
            idle.LastHeartbeatTickMs = (long)(Now - HookStatusProbe.HeartbeatStaleAfterMs - 1);

            var hidden = ReadySnapshot();
            hidden.ResolutionX = 1920;
            hidden.ResolutionY = 1080;
            hidden.Flags &= ~NativeHookStatusFlags.Visible;

            var idleStatus = HookOverlayStatusEvaluator.EvaluateNative(1, "DXGI", idle, Now);
            var hiddenStatus = HookOverlayStatusEvaluator.EvaluateNative(1, "DXGI", hidden, Now);

            Assert.AreEqual(EHookOverlayStatus.Idle, idleStatus.State);
            Assert.AreEqual("1920x1080", idleStatus.RenderResolution);
            Assert.AreEqual(EHookOverlayStatus.Hidden, hiddenStatus.State);
            Assert.AreEqual("1920x1080", hiddenStatus.RenderResolution);
        }

        private static NativeHookStatusSnapshot ReadySnapshot()
        {
            return new NativeHookStatusSnapshot
            {
                Flags = NativeHookStatusFlags.Loaded |
                        NativeHookStatusFlags.HooksArmed |
                        NativeHookStatusFlags.PresentSeen |
                        NativeHookStatusFlags.RendererReady |
                        NativeHookStatusFlags.Visible |
                        NativeHookStatusFlags.MetricsConnected |
                        NativeHookStatusFlags.Rendered,
                LastHeartbeatTickMs = (long)Now - 500,
                MetricsEntryCount = 52,
                SteadyRefcount = 1,
                ReleaseThreshold = 0
            };
        }
    }
}
