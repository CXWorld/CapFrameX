using System;
using System.Buffers.Binary;

namespace CapFrameX.OSD.Integration
{
    /// <summary>
    /// Who hosts the frame generation and upscaler telemetry in a game: the injected hook in a
    /// Direct3D game, the Vulkan layer in a Vulkan game. Both run the same observers and publish
    /// the same blocks, each under its own name (telemetry_channel.h in the OSD repository), so
    /// a process that has both loaded keeps their counters apart.
    /// </summary>
    internal enum ETelemetryHost
    {
        Hook = 0,
        VulkanLayer = 1
    }

    internal static class TelemetryChannel
    {
        /// <summary>
        /// <c>Local\CfxOsdHook&lt;block&gt;V1_&lt;pid&gt;</c> for the hook,
        /// <c>Local\CfxOsdVk&lt;block&gt;V1_&lt;pid&gt;</c> for the Vulkan layer.
        /// </summary>
        internal static string MappingName(ETelemetryHost host, string block, int pid)
            => $"Local\\CfxOsd{(host == ETelemetryHost.VulkanLayer ? "Vk" : "Hook")}{block}V1_{pid}";
    }

    /// <summary>The frame generation state the Vulkan layer publishes.</summary>
    internal readonly struct FrameGenerationState
    {
        internal FrameGenerationState(ulong heartbeatTickMs, int technology, int activity,
            uint hooksArmed, uint revision)
        {
            HeartbeatTickMs = heartbeatTickMs;
            Technology = technology;
            Activity = activity;
            HooksArmed = hooksArmed;
            Revision = revision;
        }

        /// <summary>
        /// GetTickCount64 of the publication: the layer writes with a displayed frame, on a
        /// change and otherwise four times per second.
        /// </summary>
        internal ulong HeartbeatTickMs { get; }
        /// <summary>FrameGenerationTechnology: 0 unknown, 1 DLSS, 2 XeSS, 3 FSR.</summary>
        internal int Technology { get; }
        /// <summary>FrameGenerationActivity: 0 unknown, 1 inactive, 2 active.</summary>
        internal int Activity { get; }
        /// <summary>The runtimes whose control calls are observed: bit0 Streamline, bit1 FidelityFX, bit2 XeSS.</summary>
        internal uint HooksArmed { get; }
        internal uint Revision { get; }
    }

    /// <summary>
    /// Reads the frame generation state of a Vulkan game
    /// (<c>Local\CfxOsdVkFrameGenerationV1_&lt;pid&gt;</c>, frame_generation_telemetry.cpp). The
    /// hook carries the same state in its status block; the Vulkan layer has none, so it
    /// publishes this block once its telemetry is armed. A layer from before it, and every
    /// process the layer did not arm in, has no such mapping.
    /// </summary>
    internal static class FrameGenerationStateProbe
    {
        internal const int Size = 48;
        internal const int Magic = 0x31474643; // CFG1
        internal const int Version = 1;
        internal const int PublicationOffset = 16;
        internal const int HeartbeatOffset = 24;
        internal const int TechnologyOffset = 32;
        internal const int ActivityOffset = 36;
        internal const int HooksArmedOffset = 40;
        internal const int RevisionOffset = 44;
        private const string Block = "FrameGeneration";

        internal static string MappingName(int pid)
            => TelemetryChannel.MappingName(ETelemetryHost.VulkanLayer, Block, pid);

        /// <summary>
        /// False without the mapping, which is the normal state for every process that is no
        /// Vulkan target, and while the layer is writing.
        /// </summary>
        internal static bool TryRead(int pid, out FrameGenerationState state)
        {
            state = default;
            return pid > 0 &&
                   HookSideChannel.TryCopy(MappingName(pid), Size, PublicationOffset,
                       out byte[] block) &&
                   TryParse(block, pid, out state);
        }

        internal static bool TryParse(ReadOnlySpan<byte> block, int pid,
            out FrameGenerationState state)
        {
            state = default;
            if (block.Length < Size ||
                BinaryPrimitives.ReadInt32LittleEndian(block) != Magic ||
                BinaryPrimitives.ReadInt32LittleEndian(block.Slice(4)) != Version ||
                BinaryPrimitives.ReadInt32LittleEndian(block.Slice(8)) != pid ||
                BinaryPrimitives.ReadInt32LittleEndian(block.Slice(12)) != Size)
                return false;
            uint technology = BinaryPrimitives.ReadUInt32LittleEndian(block.Slice(TechnologyOffset));
            uint activity = BinaryPrimitives.ReadUInt32LittleEndian(block.Slice(ActivityOffset));
            // The game's process writes this block: a value this reader has no name for is
            // unknown, never a technology or a state of its own.
            state = new FrameGenerationState(
                BinaryPrimitives.ReadUInt64LittleEndian(block.Slice(HeartbeatOffset)),
                technology <= UpscalingVersionText.TechnologyFsr ? (int)technology : 0,
                activity <= UpscalingVersionText.ActivityActive ? (int)activity : 0,
                BinaryPrimitives.ReadUInt32LittleEndian(block.Slice(HooksArmedOffset)),
                BinaryPrimitives.ReadUInt32LittleEndian(block.Slice(RevisionOffset)));
            return true;
        }
    }

    /// <summary>What a game's telemetry says about its frame generation, and who says it.</summary>
    internal readonly struct FrameGenerationTelemetry
    {
        internal FrameGenerationTelemetry(ETelemetryHost host, int technology, int activity,
            ulong nowTickMs)
        {
            Host = host;
            Technology = technology;
            Activity = activity;
            NowTickMs = nowTickMs;
        }

        /// <summary>Whose blocks hold the frame counts and versions that belong to this state.</summary>
        internal ETelemetryHost Host { get; }
        /// <summary>FrameGenerationTechnology: 0 unknown, 1 DLSS, 2 XeSS, 3 FSR.</summary>
        internal int Technology { get; }
        /// <summary>FrameGenerationActivity: 0 unknown, 1 inactive, 2 active.</summary>
        internal int Activity { get; }
        /// <summary>The time of the read on the clock both hosts stamp with (GetTickCount64).</summary>
        internal ulong NowTickMs { get; }
    }

    /// <summary>
    /// Finds the telemetry of a process: the Vulkan layer's while the game presents through it,
    /// else the hook's while its heartbeat is current. The layer comes first because it only
    /// publishes in a game that presents through Vulkan, where it sees every displayed frame and
    /// the game's Vulkan runtimes; a hook that is loaded beside it sees neither for certain.
    /// </summary>
    internal static class FrameGenerationTelemetryReader
    {
        /// <summary>The age of a host's heartbeat up to which its telemetry is current.</summary>
        internal const long HeartbeatWindowMs = UpscalingVersionText.HeartbeatWindowMs;

        /// <summary>
        /// False for a process without current telemetry: no host, or one that saw no frame for
        /// <see cref="HeartbeatWindowMs"/> (the game is paused or minimized).
        /// </summary>
        internal static bool TryRead(int processId, out FrameGenerationTelemetry telemetry)
        {
            telemetry = default;
            if (processId <= 0) return false;
            // Both hosts stamp with GetTickCount64, which counts sleep time;
            // Environment.TickCount64 does not since .NET 11.
            ulong now = HookStatusProbe.CurrentTickCount;
            FrameGenerationState? layer = FrameGenerationStateProbe.TryRead(processId,
                out FrameGenerationState layerState) ? layerState : (FrameGenerationState?)null;
            if (IsCurrent(layer, now))
                return TrySelect(layer, null, now, out telemetry);
            // Only now: the hook's status is a second mapping, and a Vulkan game has none.
            NativeHookStatusSnapshot? hook = HookStatusProbe.TryRead(processId,
                out NativeHookStatusSnapshot hookStatus, out _) ? hookStatus : (NativeHookStatusSnapshot?)null;
            return TrySelect(layer, hook, now, out telemetry);
        }

        /// <summary>
        /// Whose side channels describe the process now: the layer's while its state is current,
        /// else the hook's, also for a process without any telemetry (its blocks are then missing).
        /// </summary>
        internal static ETelemetryHost HostOf(int processId, ulong nowTickMs)
            => processId > 0 &&
               FrameGenerationStateProbe.TryRead(processId, out FrameGenerationState layer) &&
               IsCurrent(layer, nowTickMs)
                ? ETelemetryHost.VulkanLayer
                : ETelemetryHost.Hook;

        /// <summary>The rule of <see cref="TryRead"/>, with everything it reads passed in.</summary>
        internal static bool TrySelect(FrameGenerationState? layer, NativeHookStatusSnapshot? hook,
            ulong nowTickMs, out FrameGenerationTelemetry telemetry)
        {
            if (IsCurrent(layer, nowTickMs))
            {
                telemetry = new FrameGenerationTelemetry(ETelemetryHost.VulkanLayer,
                    layer.Value.Technology, layer.Value.Activity, nowTickMs);
                return true;
            }
            if (hook != null)
            {
                long heartbeatAge = HookStatusProbe.GetHeartbeatAgeMilliseconds(
                    hook.Value.LastHeartbeatTickMs, nowTickMs);
                if (heartbeatAge >= 0 && heartbeatAge <= HeartbeatWindowMs)
                {
                    telemetry = new FrameGenerationTelemetry(ETelemetryHost.Hook,
                        hook.Value.FgTechnology, hook.Value.FgActivity, nowTickMs);
                    return true;
                }
            }
            telemetry = default;
            return false;
        }

        private static bool IsCurrent(FrameGenerationState? layer, ulong nowTickMs)
            => layer != null && IsCurrent(layer.Value, nowTickMs);

        private static bool IsCurrent(FrameGenerationState layer, ulong nowTickMs)
            => layer.HeartbeatTickMs != 0 &&
               (nowTickMs < layer.HeartbeatTickMs ||
                nowTickMs - layer.HeartbeatTickMs <= (ulong)HeartbeatWindowMs);
    }
}
