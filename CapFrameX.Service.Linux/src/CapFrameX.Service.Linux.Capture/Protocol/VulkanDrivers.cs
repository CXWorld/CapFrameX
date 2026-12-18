using System.Globalization;

namespace CapFrameX.Service.Linux.Capture.Protocol;

/// <summary>A driver's version from the number Vulkan reports.</summary>
/// <remarks>
/// Vulkan leaves the number to the driver (<c>VkPhysicalDeviceProperties::driverVersion</c>): NVIDIA's own
/// packs its four parts differently from everybody else, who use Vulkan's version format. Which of the
/// two it is follows from the vendor and, where a vendor has several drivers, from the device's name, in
/// which Mesa's drivers name themselves ("AMD Radeon RX 9070 XT (RADV GFX1201)").
/// </remarks>
public static class VulkanDrivers
{
    private const uint Nvidia = 0x10DE;
    private const uint Intel = 0x8086;

    /// <summary><c>VK_VENDOR_ID_MESA</c>: its software driver, which belongs to no vendor.</summary>
    private const uint Mesa = 0x10005;

    /// <summary>The version as the driver's users know it: <c>595.71.05</c>, <c>Mesa 25.1.5</c>.</summary>
    /// <param name="vendorId">PCI vendor id of the device, or Khronos' for a driver without one.</param>
    /// <param name="version">The number.</param>
    /// <param name="deviceName">The device as the driver names it.</param>
    /// <returns>The version, or <c>null</c> when there is none.</returns>
    public static string? Describe(uint vendorId, uint version, string deviceName)
    {
        ArgumentNullException.ThrowIfNull(deviceName);

        if (version == 0)
        {
            return null;
        }

        var mesa = vendorId is Mesa or Intel
            || deviceName.Contains("(RADV", StringComparison.Ordinal)
            || deviceName.Contains("(NVK", StringComparison.Ordinal);

        if (vendorId == Nvidia && !mesa)
        {
            // 10, 8, 8 and 6 bits. The last part is not used, and some releases have two parts only.
            var (major, minor, patch) = (version >> 22, (version >> 14) & 0xFF, (version >> 6) & 0xFF);

            return patch == 0
                ? string.Create(CultureInfo.InvariantCulture, $"{major}.{minor:00}")
                : string.Create(CultureInfo.InvariantCulture, $"{major}.{minor:00}.{patch:00}");
        }

        // VK_API_VERSION_MAJOR, _MINOR and _PATCH.
        var number = string.Create(CultureInfo.InvariantCulture, $"{(version >> 22) & 0x7F}.{(version >> 12) & 0x3FF}.{version & 0xFFF}");

        return mesa ? "Mesa " + number : number;
    }
}
