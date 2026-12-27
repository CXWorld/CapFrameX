using CapFrameX.Contracts.Data;
using CapFrameX.Contracts.Sensor;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;

namespace CapFrameX.SystemInfo.NetStandard
{
    /// <summary>One GPU as one of the three probes (PCI, Direct3D, Vulkan) sees it.</summary>
    public sealed class GpuBarReading
    {
        public uint VendorId { get; init; }

        public uint DeviceId { get; init; }

        /// <summary>Size of the memory the CPU can address directly, in bytes.</summary>
        public ulong Size { get; init; }

        public bool InUse { get; init; }

        /// <summary><c>null</c> where the probe cannot tell.</summary>
        public bool? IsIntegrated { get; init; }

        public bool IsSameGpu(GpuBarReading other) => VendorId == other.VendorId && DeviceId == other.DeviceId;
    }

    /// <summary>
    /// Turns the readings of the probes into the Resizable BAR status of the selected adapter.
    /// Integrated GPUs have none: their memory is the system memory, so Vulkan reports all of it as
    /// visible to the CPU, while the Direct3D reading cannot exceed their small dedicated part and
    /// the PCI BAR keeps its size. Taken for cards, they read "partial".
    /// </summary>
    public sealed class ResizableBarEvaluation
    {
        private static readonly Regex PciId = new Regex(@"\bVEN_([0-9A-F]{4})&DEV_([0-9A-F]{4})",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        public static readonly ResizableBarEvaluation Unread = new ResizableBarEvaluation();

        public EResizableBarStatus Status { get; private init; } = EResizableBarStatus.Unknown;

        public ESystemInfoTertiaryStatus HardwareStatus { get; private init; } = ESystemInfoTertiaryStatus.Error;

        public ESystemInfoTertiaryStatus D3DStatus { get; private init; } = ESystemInfoTertiaryStatus.Error;

        public ESystemInfoTertiaryStatus VulkanStatus { get; private init; } = ESystemInfoTertiaryStatus.Error;

        public ulong HardwareSize { get; private init; }

        public ulong D3DSize { get; private init; }

        public ulong VulkanSize { get; private init; }

        /// <summary>
        /// A probe that failed passes <c>null</c>. Without a selection, as before the sensor service
        /// is ready, or for one without a device ID, every card counts. Two cards of the same model
        /// share their ID and count together.
        /// </summary>
        public static ResizableBarEvaluation Evaluate(IReadOnlyCollection<GpuBarReading> hardware,
            IReadOnlyCollection<GpuBarReading> d3d, IReadOnlyCollection<GpuBarReading> vulkan, SelectedGpu selected)
        {
            bool hasId = TryParsePciId(selected?.DeviceId, out var vendorId, out var deviceId);
            if (!hasId && selected?.IsIntegrated == true)
                return new ResizableBarEvaluation { Status = EResizableBarStatus.NotApplicable };

            List<GpuBarReading> OfSelection(IReadOnlyCollection<GpuBarReading> readings)
                => (readings ?? Array.Empty<GpuBarReading>())
                    .Where(gpu => !hasId || (gpu.VendorId == vendorId && gpu.DeviceId == deviceId))
                    .ToList();

            var hardwareGpus = OfSelection(hardware);
            var d3dGpus = OfSelection(d3d);
            var vulkanGpus = OfSelection(vulkan);

            // Vulkan names the type of each device. A GPU Vulkan does not list, since a layer for
            // switchable graphics can hide one, is known from the driver: through its Direct3D flag
            // or, if it is the selected one, through the sensor library.
            bool IsCard(GpuBarReading gpu)
            {
                bool? type = vulkanGpus.FirstOrDefault(other => other.IsSameGpu(gpu) && other.IsIntegrated.HasValue)?.IsIntegrated;
                return !(type ?? ((hasId && selected.IsIntegrated)
                    || d3dGpus.Any(other => other.IsSameGpu(gpu) && other.IsIntegrated == true)));
            }

            var hardwareCards = hardwareGpus.Where(IsCard).ToList();
            var d3dCards = d3dGpus.Where(IsCard).ToList();
            var vulkanCards = vulkanGpus.Where(IsCard).ToList();

            bool anyGpu = hardwareGpus.Count + d3dGpus.Count + vulkanGpus.Count > 0 || selected?.IsIntegrated == true;
            bool anyCard = hardwareCards.Count + d3dCards.Count + vulkanCards.Count > 0;

            var hardwareStatus = StatusOf(hardwareCards);
            var d3dStatus = StatusOf(d3dCards);
            var vulkanStatus = StatusOf(vulkanCards);

            return new ResizableBarEvaluation
            {
                Status = anyGpu && !anyCard ? EResizableBarStatus.NotApplicable : Combine(hardwareStatus, d3dStatus, vulkanStatus),
                HardwareStatus = hardwareStatus,
                D3DStatus = d3dStatus,
                VulkanStatus = vulkanStatus,
                HardwareSize = SizeOf(hardwareCards),
                D3DSize = SizeOf(d3dCards),
                VulkanSize = SizeOf(vulkanCards)
            };
        }

        /// <summary>
        /// Without a large BAR it is off, whatever the drivers report. Otherwise Direct3D and Vulkan
        /// decide; a reading that is missing has no say.
        /// </summary>
        public static EResizableBarStatus Combine(ESystemInfoTertiaryStatus hardware,
            ESystemInfoTertiaryStatus d3d, ESystemInfoTertiaryStatus vulkan)
        {
            if (hardware == ESystemInfoTertiaryStatus.Disabled)
                return EResizableBarStatus.Disabled;

            var drivers = new[] { d3d, vulkan }.Where(status => status != ESystemInfoTertiaryStatus.Error).ToList();
            if (drivers.Count == 0)
                return EResizableBarStatus.Unknown;

            if (drivers.All(status => status == ESystemInfoTertiaryStatus.Enabled))
                return EResizableBarStatus.Enabled;

            return drivers.Contains(ESystemInfoTertiaryStatus.Enabled)
                ? EResizableBarStatus.Partial : EResizableBarStatus.Disabled;
        }

        /// <summary>
        /// Vendor and device from a hardware ID (<c>PCI\VEN_8086&amp;DEV_B080&amp;...</c>) or a device
        /// path (<c>\\?\PCI#VEN_8086&amp;DEV_B080&amp;...</c>).
        /// </summary>
        public static bool TryParsePciId(string hardwareId, out uint vendorId, out uint deviceId)
        {
            var match = PciId.Match(hardwareId ?? string.Empty);
            vendorId = match.Success ? uint.Parse(match.Groups[1].Value, NumberStyles.HexNumber, CultureInfo.InvariantCulture) : 0;
            deviceId = match.Success ? uint.Parse(match.Groups[2].Value, NumberStyles.HexNumber, CultureInfo.InvariantCulture) : 0;
            return match.Success;
        }

        private static ESystemInfoTertiaryStatus StatusOf(List<GpuBarReading> cards)
        {
            if (cards.Count == 0)
                return ESystemInfoTertiaryStatus.Error;

            return cards.Any(card => card.InUse) ? ESystemInfoTertiaryStatus.Enabled : ESystemInfoTertiaryStatus.Disabled;
        }

        private static ulong SizeOf(List<GpuBarReading> cards) => cards.Count == 0 ? 0UL : cards.Max(card => card.Size);
    }
}
