#nullable enable

using System.Globalization;
using System.Runtime.CompilerServices;
using CapFrameX.Service.Core.Platform;
using CapFrameX.Service.Linux.Telemetry.FileSystem;
using CapFrameX.Service.Linux.Telemetry.Readers.Cpu;
using CapFrameX.SystemInfo.NetStandard;

namespace CapFrameX.Service.Linux.SystemInfo;

/// <summary>What the kernel's files and <c>os-release</c> say about the PC, in the words of CapFrameX 1.x where it has some.</summary>
/// <remarks>
/// <list type="bullet">
/// <item><b>Mainboard:</b> <c>/sys/class/dmi/id</c>, shortened by 1.x's own rules, so that a board has one name on both systems.</item>
/// <item><b>Memory:</b> its size alone, <c>32GB</c>. The modules and their speed stand in the SMBIOS tables, which only root may
/// read. The size is that of the kernel's memory blocks: <c>MemTotal</c> leaves out what the kernel and an integrated GPU keep.</item>
/// <item><b>Operating system:</b> its name and the kernel, which is to Linux what the build is to Windows.</item>
/// <item><b>Not here:</b> the graphics card and its driver, which the layer in the game and the sensors know; the game mode and
/// the scheduling by the graphics card, which are Windows'.</item>
/// </list>
/// </remarks>
/// <param name="files">The files of the machine.</param>
public sealed class LinuxSystemInfoProvider(ILinuxFileSystem? files = null) : ISystemInfoProvider
{
    private const string Dmi = "/sys/class/dmi/id/";
    private const string MemoryBlocks = "/sys/devices/system/memory";
    private const double GiB = 1024d * 1024 * 1024;

    private readonly ILinuxFileSystem _files = files ?? new LinuxFileSystem();

    /// <inheritdoc />
    public async IAsyncEnumerable<SystemDescription> ReadAsync([EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        await Task.CompletedTask;

        // Files the kernel makes up as they are read; none of them waits for a device.
        yield return new SystemDescription
        {
            DeviceName = Line("/proc/sys/kernel/hostname"),
            Processor = Processor(),
            Mainboard = Text(MainboardNameShortener.Shorten(Line(Dmi + "board_vendor") ?? string.Empty, Line(Dmi + "board_name") ?? string.Empty)),
            Memory = Memory(),
            OperatingSystem = OperatingSystem(),
        };
    }

    /// <inheritdoc />
    public SystemDescription ReadChanging() => new();

    private string? Processor() =>
        CpuIdentity.Read(_files).NameOf(0) is { Length: > 0 } name && name != "CPU" ? name : null;

    private string? Memory()
    {
        double bytes = 0;

        if (long.TryParse(Line(MemoryBlocks + "/block_size_bytes"), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var size))
        {
            bytes = (double)size * _files.ListDirectory(MemoryBlocks).Count(name =>
                name.StartsWith("memory", StringComparison.Ordinal) && name.Length > 6 && char.IsAsciiDigit(name[6])
                && Line($"{MemoryBlocks}/{name}/state") is "online");
        }

        // A kernel without memory hotplug has no blocks.
        if (bytes <= 0 && _files.ReadText("/proc/meminfo") is { IsOk: true } info
            && info.Text.Split('\n').FirstOrDefault(line => line.StartsWith("MemTotal:", StringComparison.Ordinal)) is { } total
            && long.TryParse(total.Split(' ', StringSplitOptions.RemoveEmptyEntries).ElementAtOrDefault(1), CultureInfo.InvariantCulture, out var kilobytes))
        {
            bytes = kilobytes * 1024d;
        }

        return bytes > 0 ? $"{Math.Ceiling(bytes / GiB).ToString(CultureInfo.InvariantCulture)}GB" : null;
    }

    private string? OperatingSystem()
    {
        var name = ReleaseName("/etc/os-release") ?? ReleaseName("/usr/lib/os-release") ?? "Linux";
        var kernel = Line("/proc/sys/kernel/osrelease");

        return kernel is null ? name : $"{name} Kernel {kernel}";
    }

    private string? ReleaseName(string path)
    {
        const string key = "PRETTY_NAME=";

        return _files.ReadText(path) is { IsOk: true } read
            && read.Text.Split('\n').FirstOrDefault(line => line.StartsWith(key, StringComparison.Ordinal)) is { } line
            ? Text(line[key.Length..].Trim().Trim('"', '\''))
            : null;
    }

    private string? Line(string path) => _files.ReadText(path) is { IsOk: true } read ? Text(read.Text) : null;

    private static string? Text(string text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();
}
