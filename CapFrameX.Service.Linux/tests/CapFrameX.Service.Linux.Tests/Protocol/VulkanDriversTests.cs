using CapFrameX.Service.Linux.Capture.Protocol;

namespace CapFrameX.Service.Linux.Tests.Protocol;

/// <summary>The version a driver is known by, out of the number it gives Vulkan.</summary>
public sealed class VulkanDriversTests
{
    private static uint Nvidia(uint major, uint minor, uint patch) => (major << 22) | (minor << 14) | (patch << 6);

    private static uint Vulkan(uint major, uint minor, uint patch) => (major << 22) | (minor << 12) | patch;

    public static TheoryData<uint, uint, string, string?> Drivers => new()
    {
        { 0x10DE, Nvidia(595, 71, 5), "NVIDIA RTX A2000 8GB Laptop GPU", "595.71.05" },
        { 0x10DE, Nvidia(535, 183, 1), "NVIDIA GeForce RTX 3080", "535.183.01" },
        { 0x10DE, Nvidia(515, 76, 0), "NVIDIA GeForce RTX 3080", "515.76" },
        { 0x10DE, Vulkan(25, 1, 5), "NVIDIA GeForce RTX 4090 (NVK AD102)", "Mesa 25.1.5" },
        { 0x8086, Vulkan(25, 1, 5), "Intel(R) UHD Graphics 770 (ADL-S GT1)", "Mesa 25.1.5" },
        { 0x1002, Vulkan(26, 0, 0), "AMD Radeon RX 9070 XT (RADV GFX1201)", "Mesa 26.0.0" },
        { 0x1002, Vulkan(2, 0, 353), "AMD Radeon RX 7900 XTX", "2.0.353" },
        { 0x10005, Vulkan(25, 1, 5), "llvmpipe (LLVM 20.1.2, 256 bits)", "Mesa 25.1.5" },
        { 0x10DE, 0, "", null },
    };

    [Theory]
    [MemberData(nameof(Drivers))]
    public void A_version_reads_as_the_drivers_users_know_it(uint vendor, uint version, string device, string? expected) =>
        Assert.Equal(expected, VulkanDrivers.Describe(vendor, version, device));
}
