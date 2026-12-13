using System;
using System.Buffers.Binary;
using System.IO.MemoryMappedFiles;
using System.Runtime.ExceptionServices;
using System.Threading;
using CapFrameX.OSD.Integration;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace CapFrameX.Test.Integration
{
    /// <summary>
    /// The frame generation state the Vulkan layer publishes for a Vulkan game, where no hook
    /// runs, and the rule that picks the telemetry of a process: the layer's while the game
    /// presents through it, else the hook's. The native mirror of the block is
    /// frame_generation_telemetry_test.cpp (TestPublishedState) in the OSD repository.
    /// </summary>
    [TestClass]
    [DoNotParallelize]
    public class FrameGenerationTelemetryTest
    {
        private static int _nextTestPid = 1640000000;

        [TestMethod]
        public void Layout_IsTheOneTheLayerWrites()
        {
            Assert.AreEqual(48, FrameGenerationStateProbe.Size);
            Assert.AreEqual(0x31474643, FrameGenerationStateProbe.Magic);
            Assert.AreEqual(16, FrameGenerationStateProbe.PublicationOffset);
            Assert.AreEqual(24, FrameGenerationStateProbe.HeartbeatOffset);
            Assert.AreEqual(32, FrameGenerationStateProbe.TechnologyOffset);
            Assert.AreEqual(36, FrameGenerationStateProbe.ActivityOffset);
            Assert.AreEqual(40, FrameGenerationStateProbe.HooksArmedOffset);
            Assert.AreEqual(44, FrameGenerationStateProbe.RevisionOffset);
            Assert.AreEqual(@"Local\CfxOsdVkFrameGenerationV1_4711",
                FrameGenerationStateProbe.MappingName(4711));
        }

        [TestMethod]
        public void EveryBlockCarriesItsHostInItsName()
        {
            // The hook and the layer may be loaded into one process, each with its own counters.
            Assert.AreEqual(@"Local\CfxOsdHookFrameCountsV1_4711", HookFrameCountsProbe.MappingName(4711));
            Assert.AreEqual(@"Local\CfxOsdVkFrameCountsV1_4711",
                HookFrameCountsProbe.MappingName(4711, ETelemetryHost.VulkanLayer));
            Assert.AreEqual(@"Local\CfxOsdHookFidelityFxV1_4711", HookFidelityFxVersionProbe.MappingName(4711));
            Assert.AreEqual(@"Local\CfxOsdVkFidelityFxV1_4711",
                HookFidelityFxVersionProbe.MappingName(4711, ETelemetryHost.VulkanLayer));
            Assert.AreEqual(@"Local\CfxOsdHookUpscalerUseV1_4711", HookUpscalerUseProbe.MappingName(4711));
            Assert.AreEqual(@"Local\CfxOsdVkUpscalerUseV1_4711",
                HookUpscalerUseProbe.MappingName(4711, ETelemetryHost.VulkanLayer));
        }

        [TestMethod]
        public void TryParse_ReadsTheStateOfTheLayer()
        {
            byte[] block = Block(4711, 900250, technology: 3, activity: 2, hooksArmed: 3, revision: 17);

            Assert.IsTrue(FrameGenerationStateProbe.TryParse(block, 4711, out var state));

            Assert.AreEqual(900250UL, state.HeartbeatTickMs);
            Assert.AreEqual(UpscalingVersionText.TechnologyFsr, state.Technology);
            Assert.AreEqual(UpscalingVersionText.ActivityActive, state.Activity);
            Assert.AreEqual(3u, state.HooksArmed);
            Assert.AreEqual(17u, state.Revision);
        }

        [TestMethod]
        public void TryParse_AValueWithoutANameIsUnknown()
        {
            // The game's process writes the block: a later layer may know more than this reader.
            byte[] block = Block(4711, 900250, technology: 4, activity: 3);

            Assert.IsTrue(FrameGenerationStateProbe.TryParse(block, 4711, out var state));

            Assert.AreEqual(0, state.Technology);
            Assert.AreEqual(0, state.Activity);
        }

        [TestMethod]
        public void TryParse_RejectsABlockThatIsNotThisProcessOrThisLayout()
        {
            Assert.IsFalse(FrameGenerationStateProbe.TryParse(Block(4711), 4712, out _),
                "A recycled name must not hand over another process' frame generation.");

            byte[] magic = Block(4711);
            BinaryPrimitives.WriteInt32LittleEndian(magic, HookFrameCountsProbe.Magic);
            Assert.IsFalse(FrameGenerationStateProbe.TryParse(magic, 4711, out _),
                "The block of the frame counters is another one.");

            byte[] version = Block(4711);
            BinaryPrimitives.WriteInt32LittleEndian(version.AsSpan(4), 2);
            Assert.IsFalse(FrameGenerationStateProbe.TryParse(version, 4711, out _),
                "A later layout is not read with these offsets.");

            byte[] size = Block(4711);
            BinaryPrimitives.WriteInt32LittleEndian(size.AsSpan(12), 56);
            Assert.IsFalse(FrameGenerationStateProbe.TryParse(size, 4711, out _));

            Assert.IsFalse(FrameGenerationStateProbe.TryParse(Block(4711).AsSpan(0, 47), 4711, out _));
        }

        [TestMethod]
        public void TryRead_MissingMappingReportsFalseWithoutFirstChanceException()
        {
            // The overlay refresh asks once per tick for every target, Vulkan or not.
            int pid = NextTestPid();
            int callingThread = Environment.CurrentManagedThreadId;
            int exceptions = 0;
            EventHandler<FirstChanceExceptionEventArgs> handler = (_, args) =>
            {
                if (Environment.CurrentManagedThreadId == callingThread) exceptions++;
            };

            bool state, telemetry;
            AppDomain.CurrentDomain.FirstChanceException += handler;
            try
            {
                state = FrameGenerationStateProbe.TryRead(pid, out _);
                telemetry = FrameGenerationTelemetryReader.TryRead(pid, out _);
            }
            finally
            {
                AppDomain.CurrentDomain.FirstChanceException -= handler;
            }

            Assert.IsFalse(state);
            Assert.IsFalse(telemetry);
            Assert.AreEqual(0, exceptions);
            Assert.IsFalse(FrameGenerationStateProbe.TryRead(0, out _));
            Assert.IsFalse(FrameGenerationTelemetryReader.TryRead(0, out _));
        }

        [TestMethod]
        public void TryRead_ReadsTheMappingOfTheLayer()
        {
            int pid = NextTestPid();
            ulong now = HookStatusProbe.CurrentTickCount;

            using var mapping = Publish(FrameGenerationStateProbe.MappingName(pid),
                Block(pid, now, technology: 3, activity: 2, hooksArmed: 2, revision: 1));

            Assert.IsTrue(FrameGenerationStateProbe.TryRead(pid, out var state));
            Assert.AreEqual(UpscalingVersionText.TechnologyFsr, state.Technology);

            Assert.IsTrue(FrameGenerationTelemetryReader.TryRead(pid, out var telemetry),
                "A Vulkan game has no hook status block: the layer's state is its telemetry.");
            Assert.AreEqual(ETelemetryHost.VulkanLayer, telemetry.Host);
            Assert.AreEqual(UpscalingVersionText.TechnologyFsr, telemetry.Technology);
            Assert.AreEqual(UpscalingVersionText.ActivityActive, telemetry.Activity);
            Assert.AreEqual(ETelemetryHost.VulkanLayer,
                FrameGenerationTelemetryReader.HostOf(pid, HookStatusProbe.CurrentTickCount));

            // Odd while the layer is inside: a half-written state is no state.
            mapping.View.Write(FrameGenerationStateProbe.PublicationOffset, 7);
            Assert.IsFalse(FrameGenerationStateProbe.TryRead(pid, out _));
            mapping.View.Write(FrameGenerationStateProbe.PublicationOffset, 8);
            Assert.IsTrue(FrameGenerationStateProbe.TryRead(pid, out _));
        }

        [TestMethod]
        public void TryRead_ALayerThatPresentsNothingIsNoTelemetry()
        {
            // Paused or minimized: the state is as old as the last displayed frame.
            int pid = NextTestPid();
            ulong now = HookStatusProbe.CurrentTickCount;

            using var mapping = Publish(FrameGenerationStateProbe.MappingName(pid),
                Block(pid, now - 10000, technology: 3, activity: 2));

            Assert.IsTrue(FrameGenerationStateProbe.TryRead(pid, out _));
            Assert.IsFalse(FrameGenerationTelemetryReader.TryRead(pid, out _));
            Assert.AreEqual(ETelemetryHost.Hook,
                FrameGenerationTelemetryReader.HostOf(pid, HookStatusProbe.CurrentTickCount));
        }

        [TestMethod]
        public void TrySelect_TheLayerComesFirstWhileItPresents()
        {
            const ulong now = 5000000;
            var layer = new FrameGenerationState(now - 200, UpscalingVersionText.TechnologyFsr,
                UpscalingVersionText.ActivityActive, 2, 1);
            var hook = Hook(now - 100, UpscalingVersionText.TechnologyDlss,
                UpscalingVersionText.ActivityInactive);

            // A Vulkan game without a hook.
            Assert.IsTrue(FrameGenerationTelemetryReader.TrySelect(layer, null, now, out var telemetry));
            Assert.AreEqual(ETelemetryHost.VulkanLayer, telemetry.Host);
            Assert.AreEqual(UpscalingVersionText.TechnologyFsr, telemetry.Technology);
            Assert.AreEqual(UpscalingVersionText.ActivityActive, telemetry.Activity);
            Assert.AreEqual(now, telemetry.NowTickMs);

            // Both loaded and both current (a Vulkan game that presents through a DXGI swapchain
            // of the driver): the layer sees the game's Vulkan runtimes.
            Assert.IsTrue(FrameGenerationTelemetryReader.TrySelect(layer, hook, now, out telemetry));
            Assert.AreEqual(ETelemetryHost.VulkanLayer, telemetry.Host);

            // A Direct3D game: as before.
            Assert.IsTrue(FrameGenerationTelemetryReader.TrySelect(null, hook, now, out telemetry));
            Assert.AreEqual(ETelemetryHost.Hook, telemetry.Host);
            Assert.AreEqual(UpscalingVersionText.TechnologyDlss, telemetry.Technology);
            Assert.AreEqual(UpscalingVersionText.ActivityInactive, telemetry.Activity);
        }

        [TestMethod]
        public void TrySelect_AStaleHostIsPassedOver()
        {
            const ulong now = 5000000;
            var staleLayer = new FrameGenerationState(now - 3001, UpscalingVersionText.TechnologyFsr,
                UpscalingVersionText.ActivityActive, 2, 1);
            var edgeLayer = new FrameGenerationState(now - 3000, UpscalingVersionText.TechnologyFsr,
                UpscalingVersionText.ActivityActive, 2, 1);
            var neverPublished = new FrameGenerationState(0, UpscalingVersionText.TechnologyFsr,
                UpscalingVersionText.ActivityActive, 2, 1);
            var hook = Hook(now - 100, UpscalingVersionText.TechnologyXess,
                UpscalingVersionText.ActivityActive);
            var staleHook = Hook(now - 3001, UpscalingVersionText.TechnologyXess,
                UpscalingVersionText.ActivityActive);

            Assert.IsTrue(FrameGenerationTelemetryReader.TrySelect(edgeLayer, null, now, out var telemetry));
            Assert.AreEqual(ETelemetryHost.VulkanLayer, telemetry.Host);

            // The layer armed in this process earlier, the game presents through DXGI now.
            Assert.IsTrue(FrameGenerationTelemetryReader.TrySelect(staleLayer, hook, now, out telemetry));
            Assert.AreEqual(ETelemetryHost.Hook, telemetry.Host);
            Assert.AreEqual(UpscalingVersionText.TechnologyXess, telemetry.Technology);

            Assert.IsFalse(FrameGenerationTelemetryReader.TrySelect(staleLayer, null, now, out _));
            Assert.IsFalse(FrameGenerationTelemetryReader.TrySelect(staleLayer, staleHook, now, out _));
            Assert.IsFalse(FrameGenerationTelemetryReader.TrySelect(neverPublished, null, now, out _));
            Assert.IsFalse(FrameGenerationTelemetryReader.TrySelect(null, null, now, out _));
            Assert.IsFalse(FrameGenerationTelemetryReader.TrySelect(null, Hook(0, 1, 2), now, out _),
                "A hook that never saw a Present has no heartbeat.");
        }

        private static NativeHookStatusSnapshot Hook(ulong heartbeatTickMs, int technology, int activity)
            => new NativeHookStatusSnapshot
            {
                Version = 2,
                LastHeartbeatTickMs = (long)heartbeatTickMs,
                FgTechnology = technology,
                FgActivity = activity
            };

        internal static byte[] Block(int pid, ulong heartbeatTickMs = 0, uint technology = 0,
            uint activity = 0, uint hooksArmed = 0, uint revision = 0)
        {
            var block = new byte[FrameGenerationStateProbe.Size];
            BinaryPrimitives.WriteInt32LittleEndian(block, FrameGenerationStateProbe.Magic);
            BinaryPrimitives.WriteInt32LittleEndian(block.AsSpan(4), FrameGenerationStateProbe.Version);
            BinaryPrimitives.WriteInt32LittleEndian(block.AsSpan(8), pid);
            BinaryPrimitives.WriteInt32LittleEndian(block.AsSpan(12), FrameGenerationStateProbe.Size);
            BinaryPrimitives.WriteUInt64LittleEndian(block.AsSpan(FrameGenerationStateProbe.HeartbeatOffset), heartbeatTickMs);
            BinaryPrimitives.WriteUInt32LittleEndian(block.AsSpan(FrameGenerationStateProbe.TechnologyOffset), technology);
            BinaryPrimitives.WriteUInt32LittleEndian(block.AsSpan(FrameGenerationStateProbe.ActivityOffset), activity);
            BinaryPrimitives.WriteUInt32LittleEndian(block.AsSpan(FrameGenerationStateProbe.HooksArmedOffset), hooksArmed);
            BinaryPrimitives.WriteUInt32LittleEndian(block.AsSpan(FrameGenerationStateProbe.RevisionOffset), revision);
            return block;
        }

        /// <summary>A named block as a host publishes it, for as long as the test holds it.</summary>
        internal static PublishedBlock Publish(string name, byte[] block) => new PublishedBlock(name, block);

        internal sealed class PublishedBlock : IDisposable
        {
            private readonly MemoryMappedFile _mapping;

            internal PublishedBlock(string name, byte[] block)
            {
                _mapping = MemoryMappedFile.CreateNew(name, block.Length, MemoryMappedFileAccess.ReadWrite);
                View = _mapping.CreateViewAccessor(0, block.Length, MemoryMappedFileAccess.ReadWrite);
                Write(block);
            }

            internal MemoryMappedViewAccessor View { get; }

            internal void Write(byte[] block) => View.WriteArray(0, block, 0, block.Length);

            public void Dispose()
            {
                View.Dispose();
                _mapping.Dispose();
            }
        }

        private static int NextTestPid() => Interlocked.Increment(ref _nextTestPid);
    }
}
