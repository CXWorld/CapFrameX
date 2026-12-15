using System;
using System.IO.MemoryMappedFiles;
using System.Threading;
using CapFrameX.OSD.Integration;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace CapFrameX.Test.Integration
{
    /// <summary>
    /// The "Upscaler version", "Frame generation version" and "Frame generation factor" entries
    /// read from the blocks a game's telemetry publishes. In a Vulkan game no hook runs: the
    /// Vulkan layer hosts the same observers and publishes under its own names. Every test
    /// publishes the blocks itself, under a process id no process has.
    /// </summary>
    [TestClass]
    [DoNotParallelize]
    public class UpscalingTechnologyVersionServiceTest
    {
        private const int HookStatusSize = 128;
        private const int HookStatusMagic = 0x31534843; // CHS1
        private static int _nextTestPid = 1650000000;

        [TestMethod]
        public void AVulkanGame_NamesTheFrameGenerationTheLayerSaw()
        {
            int pid = NextTestPid();
            ulong now = HookStatusProbe.CurrentTickCount;
            var service = new UpscalingTechnologyVersionService();

            using var state = FrameGenerationTelemetryTest.Publish(
                FrameGenerationStateProbe.MappingName(pid),
                FrameGenerationTelemetryTest.Block(pid, now, technology: 3, activity: 2, hooksArmed: 2, revision: 1));
            byte[] versions = HookFidelityFxVersionProbeTest.Block(pid);
            HookFidelityFxVersionProbeTest.WriteEffect(versions, 0, now - 20, 0x040102, 1, "4.1.2");
            HookFidelityFxVersionProbeTest.WriteEffect(versions, 1, now - 10, 0x040002, 1, "4.0.2");
            using var fidelityFx = FrameGenerationTelemetryTest.Publish(
                HookFidelityFxVersionProbe.MappingName(pid, ETelemetryHost.VulkanLayer), versions);

            Assert.AreEqual("FSR 4.0.2", service.GetFrameGenerationVersion(pid));
            Assert.AreEqual("FSR 4.1.2", service.GetUpscalerVersion(pid));

            // The factor spans the calls: three publications of the layer, a second apart, with
            // three presents for every prepared frame (displayed, proxy, Streamline, FSR prepare).
            using var counts = FrameGenerationTelemetryTest.Publish(
                HookFrameCountsProbe.MappingName(pid, ETelemetryHost.VulkanLayer),
                HookFrameCountsProbeTest.Block(pid, now - 2200, 300, 0, 0, 100));
            Assert.IsNull(service.GetFrameGenerationFactor(pid), "One publication is no span.");
            counts.Write(HookFrameCountsProbeTest.Block(pid, now - 1200, 660, 0, 0, 220));
            Assert.IsNull(service.GetFrameGenerationFactor(pid),
                "The first publication only shows that the counters were running.");
            counts.Write(HookFrameCountsProbeTest.Block(pid, now - 100, 1056, 0, 0, 352));
            Assert.AreEqual("3x", service.GetFrameGenerationFactor(pid));

            // Nothing was read from the hook's names: this process has no such blocks.
            Assert.IsFalse(HookFrameCountsProbe.TryRead(pid, out _));
            Assert.IsFalse(HookFidelityFxVersionProbe.TryRead(pid, out _));
        }

        [TestMethod]
        public void AVulkanGame_NamesTheUpscalerLibraryTheLayerSawEvaluate()
        {
            int pid = NextTestPid();
            ulong now = HookStatusProbe.CurrentTickCount;
            var service = new UpscalingTechnologyVersionService();

            using var state = FrameGenerationTelemetryTest.Publish(
                FrameGenerationStateProbe.MappingName(pid),
                FrameGenerationTelemetryTest.Block(pid, now));
            byte[] uses = HookUpscalerUseProbeTest.Block(pid);
            HookUpscalerUseProbeTest.WriteRuntime(uses, 2, now - 50, 2, 0, 1, 32);
            using var upscalers = FrameGenerationTelemetryTest.Publish(
                HookUpscalerUseProbe.MappingName(pid, ETelemetryHost.VulkanLayer), uses);

            Assert.AreEqual("XeSS 2.0.1", service.GetUpscalerVersion(pid));
            // The layer is armed and knows no frame generation: nothing is named.
            Assert.IsNull(service.GetFrameGenerationVersion(pid));
            Assert.IsNull(service.GetFrameGenerationFactor(pid));
        }

        [TestMethod]
        public void AVulkanGame_FrameGenerationSwitchedOffNamesNothing()
        {
            int pid = NextTestPid();
            ulong now = HookStatusProbe.CurrentTickCount;
            var service = new UpscalingTechnologyVersionService();

            using var state = FrameGenerationTelemetryTest.Publish(
                FrameGenerationStateProbe.MappingName(pid),
                FrameGenerationTelemetryTest.Block(pid, now, technology: 3, activity: 1, hooksArmed: 2, revision: 2));
            byte[] versions = HookFidelityFxVersionProbeTest.Block(pid);
            HookFidelityFxVersionProbeTest.WriteEffect(versions, 1, now - 10, 0x040002, 1, "4.0.2");
            using var fidelityFx = FrameGenerationTelemetryTest.Publish(
                HookFidelityFxVersionProbe.MappingName(pid, ETelemetryHost.VulkanLayer), versions);
            using var counts = FrameGenerationTelemetryTest.Publish(
                HookFrameCountsProbe.MappingName(pid, ETelemetryHost.VulkanLayer),
                HookFrameCountsProbeTest.Block(pid, now - 2200, 300, 0, 0, 100));

            Assert.IsNull(service.GetFrameGenerationVersion(pid));
            Assert.IsNull(service.GetFrameGenerationFactor(pid));
            counts.Write(HookFrameCountsProbeTest.Block(pid, now - 1200, 660, 0, 0, 220));
            Assert.IsNull(service.GetFrameGenerationFactor(pid));
            counts.Write(HookFrameCountsProbeTest.Block(pid, now - 100, 1056, 0, 0, 352));
            Assert.IsNull(service.GetFrameGenerationFactor(pid),
                "A frame generation the game switched off has no factor, whatever was counted.");
        }

        [TestMethod]
        public void AVulkanGameThatPresentsNothing_NamesNothing()
        {
            // Paused or minimized: the layer's state is as old as its last displayed frame.
            int pid = NextTestPid();
            ulong now = HookStatusProbe.CurrentTickCount;
            var service = new UpscalingTechnologyVersionService();

            using var state = FrameGenerationTelemetryTest.Publish(
                FrameGenerationStateProbe.MappingName(pid),
                FrameGenerationTelemetryTest.Block(pid, now - 10000, technology: 3, activity: 2, hooksArmed: 2, revision: 1));
            byte[] versions = HookFidelityFxVersionProbeTest.Block(pid);
            HookFidelityFxVersionProbeTest.WriteEffect(versions, 0, now - 10000, 0x040102, 1, "4.1.2");
            HookFidelityFxVersionProbeTest.WriteEffect(versions, 1, now - 10000, 0x040002, 1, "4.0.2");
            using var fidelityFx = FrameGenerationTelemetryTest.Publish(
                HookFidelityFxVersionProbe.MappingName(pid, ETelemetryHost.VulkanLayer), versions);
            using var counts = FrameGenerationTelemetryTest.Publish(
                HookFrameCountsProbe.MappingName(pid, ETelemetryHost.VulkanLayer),
                HookFrameCountsProbeTest.Block(pid, now - 10000, 300, 0, 0, 100));

            Assert.IsNull(service.GetFrameGenerationVersion(pid));
            Assert.IsNull(service.GetFrameGenerationFactor(pid));
            Assert.IsNull(service.GetUpscalerVersion(pid));
        }

        [TestMethod]
        public void ADirect3DGame_StillReadsTheBlocksOfTheHook()
        {
            int pid = NextTestPid();
            ulong now = HookStatusProbe.CurrentTickCount;
            var service = new UpscalingTechnologyVersionService();

            using var status = PublishHookStatus(pid, now, technology: 3, activity: 2);
            byte[] versions = HookFidelityFxVersionProbeTest.Block(pid);
            HookFidelityFxVersionProbeTest.WriteEffect(versions, 0, now - 20, 0x030105, 1, "3.1.5");
            HookFidelityFxVersionProbeTest.WriteEffect(versions, 1, now - 10, 0x030106, 1, "3.1.6");
            using var fidelityFx = FrameGenerationTelemetryTest.Publish(
                HookFidelityFxVersionProbe.MappingName(pid), versions);

            Assert.AreEqual("FSR 3.1.6", service.GetFrameGenerationVersion(pid));
            Assert.AreEqual("FSR 3.1.5", service.GetUpscalerVersion(pid));

            using var counts = FrameGenerationTelemetryTest.Publish(
                HookFrameCountsProbe.MappingName(pid),
                HookFrameCountsProbeTest.Block(pid, now - 2200, 200, 0, 0, 100));
            Assert.IsNull(service.GetFrameGenerationFactor(pid));
            counts.Write(HookFrameCountsProbeTest.Block(pid, now - 1200, 440, 0, 0, 220));
            Assert.IsNull(service.GetFrameGenerationFactor(pid));
            counts.Write(HookFrameCountsProbeTest.Block(pid, now - 100, 704, 0, 0, 352));
            Assert.AreEqual("2x", service.GetFrameGenerationFactor(pid));
        }

        [TestMethod]
        public void BothHostsInOneProcess_TheLayerIsReadAndItsCountersAreNotMixedWithTheHooks()
        {
            // A Vulkan game that presents through a DXGI swapchain of the driver may carry the
            // hook too. The hook knows nothing of the game's FidelityFX Vulkan libraries.
            int pid = NextTestPid();
            ulong now = HookStatusProbe.CurrentTickCount;
            var service = new UpscalingTechnologyVersionService();

            using var status = PublishHookStatus(pid, now, technology: 0, activity: 0);
            using var hookCounts = FrameGenerationTelemetryTest.Publish(
                HookFrameCountsProbe.MappingName(pid),
                HookFrameCountsProbeTest.Block(pid, now - 100, 5000, 0, 0, 0));
            using var state = FrameGenerationTelemetryTest.Publish(
                FrameGenerationStateProbe.MappingName(pid),
                FrameGenerationTelemetryTest.Block(pid, now, technology: 3, activity: 2, hooksArmed: 2, revision: 1));
            byte[] versions = HookFidelityFxVersionProbeTest.Block(pid);
            HookFidelityFxVersionProbeTest.WriteEffect(versions, 1, now - 10, 0x040002, 1, "4.0.2");
            using var fidelityFx = FrameGenerationTelemetryTest.Publish(
                HookFidelityFxVersionProbe.MappingName(pid, ETelemetryHost.VulkanLayer), versions);
            using var counts = FrameGenerationTelemetryTest.Publish(
                HookFrameCountsProbe.MappingName(pid, ETelemetryHost.VulkanLayer),
                HookFrameCountsProbeTest.Block(pid, now - 2200, 400, 0, 0, 100));

            Assert.AreEqual("FSR 4.0.2", service.GetFrameGenerationVersion(pid));
            Assert.IsNull(service.GetFrameGenerationFactor(pid));
            counts.Write(HookFrameCountsProbeTest.Block(pid, now - 1200, 880, 0, 0, 220));
            Assert.IsNull(service.GetFrameGenerationFactor(pid));
            counts.Write(HookFrameCountsProbeTest.Block(pid, now - 100, 1408, 0, 0, 352));
            Assert.AreEqual("4x", service.GetFrameGenerationFactor(pid));
        }

        // The hook status block, version 2, with a current heartbeat and the frame generation word.
        private static FrameGenerationTelemetryTest.PublishedBlock PublishHookStatus(int pid,
            ulong heartbeatTickMs, int technology, int activity)
        {
            var block = new byte[HookStatusSize];
            BitConverter.TryWriteBytes(block.AsSpan(0), HookStatusMagic);
            BitConverter.TryWriteBytes(block.AsSpan(4), 2);
            BitConverter.TryWriteBytes(block.AsSpan(8), pid);
            BitConverter.TryWriteBytes(block.AsSpan(12), unchecked((int)(uint)(
                NativeHookStatusFlags.Loaded | NativeHookStatusFlags.HooksArmed)));
            BitConverter.TryWriteBytes(block.AsSpan(16), (long)heartbeatTickMs);
            BitConverter.TryWriteBytes(block.AsSpan(100), technology | (activity << 2));
            return FrameGenerationTelemetryTest.Publish(HookStatusProbe.GetMappingName(pid), block);
        }

        private static int NextTestPid() => Interlocked.Increment(ref _nextTestPid);
    }
}
