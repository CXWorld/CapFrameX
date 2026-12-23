using CapFrameX.Contracts.Data;
using CapFrameX.Service.Core.Platform;
using CapFrameX.Service.Windows.SystemInfo;

namespace CapFrameX.Service.Windows.Platform.Tests;

/// <summary>What 1.9's code says about a PC, in the words 1.9 writes into a capture.</summary>
public sealed class WindowsSystemInfoProviderTests
{
    [Theory]
    [InlineData(ESystemInfoTertiaryStatus.Enabled, ESystemInfoTertiaryStatus.Enabled, ESystemInfoTertiaryStatus.Enabled, "Enabled")]
    [InlineData(ESystemInfoTertiaryStatus.Enabled, ESystemInfoTertiaryStatus.Enabled, ESystemInfoTertiaryStatus.Disabled, "Partial")]
    [InlineData(ESystemInfoTertiaryStatus.Enabled, ESystemInfoTertiaryStatus.Error, ESystemInfoTertiaryStatus.Enabled, "Partial")]
    [InlineData(ESystemInfoTertiaryStatus.Enabled, ESystemInfoTertiaryStatus.Disabled, ESystemInfoTertiaryStatus.Disabled, "Disabled")]
    [InlineData(ESystemInfoTertiaryStatus.Disabled, ESystemInfoTertiaryStatus.Enabled, ESystemInfoTertiaryStatus.Enabled, "Disabled")]
    [InlineData(ESystemInfoTertiaryStatus.Error, ESystemInfoTertiaryStatus.Enabled, ESystemInfoTertiaryStatus.Enabled, null)]
    [InlineData(ESystemInfoTertiaryStatus.Enabled, ESystemInfoTertiaryStatus.Error, ESystemInfoTertiaryStatus.Error, null)]
    public void Resizable_BAR_reads_as_in_a_capture_of_1_9(
        ESystemInfoTertiaryStatus hardware, ESystemInfoTertiaryStatus direct3D, ESystemInfoTertiaryStatus vulkan, string? written) =>
        Assert.Equal(written, WindowsSystemInfoProvider.State(new Pc
        {
            ResizableBarHardwareStatus = hardware, ResizableBarD3DStatus = direct3D, ResizableBarVulkanStatus = vulkan,
        }).ResizableBar);

    [Fact]
    public void What_1_9_puts_together_when_it_could_read_nothing_is_left_out()
    {
        var nothing = WindowsSystemInfoProvider.Hardware(new Pc { Memory = "0GB (1x0GB) unknownMT/s", Mainboard = "", OperatingSystem = "Windows OS Build " });

        Assert.Equal(new SystemDescription(), nothing);
        Assert.Equal(new SystemDescription(), WindowsSystemInfoProvider.Hardware(new Pc { Memory = "0GB (0x0GB) unknownMT/s", Mainboard = " ", OperatingSystem = " Build " }));
        Assert.Null(WindowsSystemInfoProvider.State(new Pc()).HardwareScheduling);
    }

    [Fact]
    public void What_it_could_read_is_passed_on_as_it_is()
    {
        var pc = new Pc { Memory = "32GB (8x4GB) 8533MT/s", Mainboard = "MSI MS-14T2", OperatingSystem = "Microsoft Windows 11 Home Build 26200" };

        Assert.Equal(
            new SystemDescription { Memory = pc.Memory, Mainboard = pc.Mainboard, OperatingSystem = pc.OperatingSystem },
            WindowsSystemInfoProvider.Hardware(pc));
    }

    [Fact]
    public void This_PC_answers_in_the_form_of_1_9()
    {
        // The real WMI, read only. Which PC it is does not matter, and a virtual one may have no modules.
        var pc = WindowsSystemInfoProvider.Hardware(new global::CapFrameX.SystemInfo.NetStandard.SystemInfo(
            new NoSensors(), Microsoft.Extensions.Logging.Abstractions.NullLogger<global::CapFrameX.SystemInfo.NetStandard.SystemInfo>.Instance));

        Assert.Matches(@"^Microsoft Windows .+ Build \d+$", pc.OperatingSystem);
        Assert.Matches(@"^\d+GB \(\d+x\d+GB(\+\d+x\d+GB)*\) (\d+|unknown)MT/s$", pc.Memory ?? "1GB (1x1GB) 1MT/s");
        Assert.Contains(new WindowsSystemInfoProvider().ReadChanging().GameMode, new[] { "Enabled", "Disabled" });
    }

    private sealed class Pc : ISystemInfo
    {
        public string Memory { get; init; } = string.Empty;

        public string Mainboard { get; init; } = string.Empty;

        public string OperatingSystem { get; init; } = string.Empty;

        public ESystemInfoTertiaryStatus ResizableBarD3DStatus { get; init; } = ESystemInfoTertiaryStatus.Error;

        public ESystemInfoTertiaryStatus ResizableBarVulkanStatus { get; init; } = ESystemInfoTertiaryStatus.Error;

        public ESystemInfoTertiaryStatus ResizableBarHardwareStatus { get; init; } = ESystemInfoTertiaryStatus.Error;

        public ulong PciBarSizeD3D => 0;

        public ulong PciBarSizeHardware => 0;

        public ulong PciBarSizeVulkan => 0;

        public ESystemInfoTertiaryStatus GameModeStatus => ESystemInfoTertiaryStatus.Error;

        public ESystemInfoTertiaryStatus HardwareAcceleratedGPUSchedulingStatus => ESystemInfoTertiaryStatus.Error;

        public ESystemInfoTertiaryStatus SecureBootStatus => ESystemInfoTertiaryStatus.Error;

        public ESystemInfoTertiaryStatus TestSigningStatus => ESystemInfoTertiaryStatus.Error;

        public ESystemInfoTertiaryStatus VirtualizationBasedSecurityStatus => ESystemInfoTertiaryStatus.Error;

        public ESystemInfoTertiaryStatus MemoryIntegrityStatus => ESystemInfoTertiaryStatus.Error;

        public string GetDeviceName() => string.Empty;

        public string GetProcessorName() => string.Empty;

        public string GetGraphicCardName() => string.Empty;

        public string GetOSVersion() => OperatingSystem;

        public string GetMotherboardName() => Mainboard;

        public string GetMotherboardManufacturerBrand() => string.Empty;

        public string GetBiosVersion() => string.Empty;

        public string GetSystemRAMInfoName() => Memory;

        public string GetSystemRAMManufacturer() => string.Empty;

        public string GetProcessorCoreCountInfo() => string.Empty;

        public void SetSystemInfosStatus()
        {
        }

        public double GetCapFrameXAppCpuUsage() => 0;
    }
}
