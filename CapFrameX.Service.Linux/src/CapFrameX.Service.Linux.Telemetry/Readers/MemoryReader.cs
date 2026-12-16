using System.Globalization;
using CapFrameX.Service.Linux.Telemetry.Sensors;

namespace CapFrameX.Service.Linux.Telemetry.Readers;

/// <summary>
/// System memory and swap, from <c>/proc/meminfo</c>.
/// </summary>
/// <remarks>
/// <para>
/// The file counts in kibibytes and writes them "kB" (Documentation/filesystems/proc.rst).
/// <c>MemAvailable</c> is the kernel's estimate of what a new program can have without swapping,
/// the counterpart of Windows' available memory, so "RAM Used" is <c>MemTotal - MemAvailable</c>
/// and compares with the Windows reading of the same name. It is not <c>MemTotal - MemFree</c>:
/// that would count the page cache, which the kernel gives up on demand, as used.
/// </para>
/// <para>
/// "RAM Used", "RAM Available" and "RAM Usage" are the names of LibreHardwareMonitor's memory
/// hardware and are given in its unit, GB as 1024³ bytes. "RAM Total" has no counterpart there.
/// The swap readings are named for what they are; Windows' "Virtual RAM" is the commit charge,
/// which is something else.
/// </para>
/// <para>
/// Not offered: "RAM Game Used", the memory of the captured game, which CapFrameX 1.x logs by
/// default. It is a reading of one process (<c>VmRSS</c> in <c>/proc/&lt;pid&gt;/status</c>), and a
/// telemetry source is not told which process is being captured.
/// </para>
/// </remarks>
internal sealed class MemoryReader : ITelemetryReader
{
    /// <summary>The file.</summary>
    public const string Path = "/proc/meminfo";

    private static readonly HardwareInfo Hardware = new("/memory/0", "Memory", HardwareClass.Memory);

    /// <inheritdoc />
    public string Name => TelemetryReaders.Memory;

    /// <inheritdoc />
    public void Discover(DiscoveryContext context)
    {
        var text = context.FileSystem.ReadText(Path);

        if (!text.IsOk || MemoryInfo.Parse(text.Text) is not { Total: > 0 } info)
        {
            context.ReportUnavailable(Name, Hardware.Name, $"{Path} cannot be read, so there is no memory reading.", Hardware.Id);

            return;
        }

        Add(context, SensorKind.Data, 0, "RAM Used", memory => Gigabytes(memory.Used));
        Add(context, SensorKind.Data, 1, "RAM Available", memory => Gigabytes(memory.Available));
        Add(context, SensorKind.Data, 5, "RAM Total", memory => Gigabytes(memory.Total));
        Add(context, SensorKind.Load, 0, "RAM Usage", memory => Percent(memory.Used, memory.Total));

        // A machine without swap has the lines, with zeros; three readings of nothing help nobody.
        if (info.SwapTotal is > 0)
        {
            Add(context, SensorKind.Data, 2, "Swap Used", memory => Gigabytes(memory.SwapUsed));
            Add(context, SensorKind.Data, 3, "Swap Free", memory => Gigabytes(memory.SwapFree));
            Add(context, SensorKind.Load, 1, "Swap Usage", memory => Percent(memory.SwapUsed, memory.SwapTotal));
        }

        context.Report(Name, Hardware.Name, Hardware.Id);
    }

    private void Add(DiscoveryContext context, SensorKind kind, int index, string name, Func<MemoryInfo, double?> value) =>
        context.Add(LinuxSensor.Create(Hardware, kind, index, name, pass => Read(pass) is { } memory ? value(memory) : null));

    private MemoryInfo? Read(ReadPass pass) =>
        pass.Once(this, static current => current.Text(Path) is { } text ? MemoryInfo.Parse(text) : null);

    private static double? Gigabytes(long? kilobytes) =>
        Numbers.Round(kilobytes / Numbers.KilobytesPerGigabyte, 3);

    private static double? Percent(long? part, long? whole) =>
        part is { } share && whole is > 0 ? Numbers.Round(100d * share / whole.Value, 2) : null;

    /// <summary>The lines of the file the readings need, in kibibytes.</summary>
    private sealed record MemoryInfo(long? Total, long? Available, long? SwapTotal, long? SwapFree)
    {
        public long? Used => Total - Available;

        public long? SwapUsed => SwapTotal - SwapFree;

        public static MemoryInfo Parse(string text)
        {
            long? total = null;
            long? available = null;
            long? free = null;
            long? buffers = null;
            long? cached = null;
            long? swapTotal = null;
            long? swapFree = null;

            foreach (var line in text.AsSpan().EnumerateLines())
            {
                var colon = line.IndexOf(':');

                if (colon < 0)
                {
                    continue;
                }

                var key = line[..colon];
                var value = line[(colon + 1)..].Trim();
                var space = value.IndexOf(' ');

                if (!long.TryParse(space < 0 ? value : value[..space], NumberStyles.None, CultureInfo.InvariantCulture, out var kilobytes))
                {
                    continue;
                }

                if (key.SequenceEqual("MemTotal"))
                {
                    total = kilobytes;
                }
                else if (key.SequenceEqual("MemAvailable"))
                {
                    available = kilobytes;
                }
                else if (key.SequenceEqual("MemFree"))
                {
                    free = kilobytes;
                }
                else if (key.SequenceEqual("Buffers"))
                {
                    buffers = kilobytes;
                }
                else if (key.SequenceEqual("Cached"))
                {
                    cached = kilobytes;
                }
                else if (key.SequenceEqual("SwapTotal"))
                {
                    swapTotal = kilobytes;
                }
                else if (key.SequenceEqual("SwapFree"))
                {
                    swapFree = kilobytes;
                }
            }

            // MemAvailable is there since kernel 3.14; before it, what free(1) used to add up.
            available ??= free is null ? null : free + (buffers ?? 0) + (cached ?? 0);

            return new MemoryInfo(total, available, swapTotal, swapFree);
        }
    }
}
