#nullable enable

using System.Runtime.CompilerServices;
using System.Runtime.Versioning;
using CapFrameX.Contracts.Data;
using CapFrameX.Service.Core.Platform;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Win32;
using Cfx1SystemInfo = CapFrameX.SystemInfo.NetStandard.SystemInfo;

namespace CapFrameX.Service.Windows.SystemInfo;

/// <summary>What Windows says about the PC, asked by the code of CapFrameX 1.9 and put into its words.</summary>
/// <remarks>
/// Three questions beside each other: the mainboard, the memory and Windows itself (WMI), the state of the graphics card (setup
/// API, Direct3D, Vulkan, WMI), and the names that stand in where there are no sensors. Each may take long or never end.
/// </remarks>
/// <param name="loggers">1.9's code says what it could not read.</param>
[SupportedOSPlatform("windows")]
public sealed class WindowsSystemInfoProvider(ILoggerFactory? loggers = null) : ISystemInfoProvider
{
    private readonly ILoggerFactory _loggers = loggers ?? NullLoggerFactory.Instance;

    /// <inheritdoc />
    public async IAsyncEnumerable<SystemDescription> ReadAsync([EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        // It keeps what it has read, also when that was nothing, so each reading has one of its own.
        ISystemInfo system = new Cfx1SystemInfo(new NoSensors(), _loggers.CreateLogger<Cfx1SystemInfo>());

        yield return new SystemDescription { DeviceName = Text(system.GetDeviceName()), Processor = ProcessorName() };

        var parts = new List<Task<SystemDescription>>
        {
            Task.Run(() => Hardware(system), cancellationToken),
            Task.Run(() => State(system), cancellationToken),
            Task.Run(() => new SystemDescription { GraphicsCard = Text(system.GetGraphicCardName()) }, cancellationToken),
        };

        while (parts.Count > 0)
        {
            var part = await Task.WhenAny(parts).WaitAsync(cancellationToken);

            parts.Remove(part);

            yield return await part;
        }
    }

    /// <inheritdoc />
    public SystemDescription ReadChanging()
    {
        // As 1.9 reads it. On unless somebody has switched it off.
        using var bar = Registry.CurrentUser.OpenSubKey(@"SOFTWARE\Microsoft\GameBar");

        return new SystemDescription { GameMode = OnOff(bar?.GetValue("AutoGameModeEnabled") is not { } value || Convert.ToBoolean(value)) };
    }

    internal static SystemDescription Hardware(ISystemInfo system) => new()
    {
        Mainboard = Text(system.GetMotherboardName()),
        Memory = Known(system.GetSystemRAMInfoName(), "0GB"),
        OperatingSystem = Known(system.GetOSVersion(), "Build", "Windows OS"),
    };

    internal static SystemDescription State(ISystemInfo system)
    {
        system.SetSystemInfosStatus();

        return new SystemDescription
        {
            ResizableBar = ResizableBar(system),
            GameMode = OnOff(system.GameModeStatus),
            HardwareScheduling = OnOff(system.HardwareAcceleratedGPUSchedulingStatus),
        };
    }

    /// <summary>1.9's rule (<c>RecordManager.SaveSessionRunsToFile</c>): the card offers it, and both or one of the interfaces use it.</summary>
    private static string? ResizableBar(ISystemInfo system)
    {
        var (hardware, direct3D, vulkan) = (system.ResizableBarHardwareStatus, system.ResizableBarD3DStatus, system.ResizableBarVulkanStatus);

        if (hardware == ESystemInfoTertiaryStatus.Error
            || (direct3D == ESystemInfoTertiaryStatus.Error && vulkan == ESystemInfoTertiaryStatus.Error))
        {
            return null;
        }

        var uses = (direct3D == ESystemInfoTertiaryStatus.Enabled ? 1 : 0) + (vulkan == ESystemInfoTertiaryStatus.Enabled ? 1 : 0);

        return hardware != ESystemInfoTertiaryStatus.Enabled || uses == 0 ? "Disabled" : uses == 2 ? "Enabled" : "Partial";
    }

    private static string? OnOff(ESystemInfoTertiaryStatus status) =>
        status == ESystemInfoTertiaryStatus.Error ? null : OnOff(status == ESystemInfoTertiaryStatus.Enabled);

    private static string OnOff(bool on) => on ? "Enabled" : "Disabled";

    private static string? Text(string? text) => string.IsNullOrWhiteSpace(text) || text == "Unknown" ? null : text.Trim();

    /// <summary>A text of 1.9 that is not the one it puts together when it could read nothing.</summary>
    private static string? Known(string? text, params string[] nothing) =>
        Text(text) is { } known && !nothing.Any(start => known.StartsWith(start, StringComparison.Ordinal)) ? known : null;

    /// <summary>The processor as it names itself, for a PC without sensors.</summary>
    private static string? ProcessorName()
    {
        using var processor = Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\CentralProcessor\0");

        return Text(processor?.GetValue("ProcessorNameString") as string);
    }
}
