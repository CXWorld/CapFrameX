using CapFrameX.Service.Linux.Telemetry.Readers.Gpu.Nvidia;

namespace CapFrameX.Service.Linux.Tests.Telemetry;

/// <summary>
/// An NVML that answers from memory: one card at a PCI address with the readings a test sets, and
/// a count of every call, so a test can say that a sleeping card was not asked.
/// </summary>
internal sealed class FakeNvml : INvmlLibrary, INvmlLoader
{
    private const nint Handle = 0x1234;

    /// <summary>Why the library cannot be loaded; <c>null</c> lets it load.</summary>
    public string? LoadFailure { get; set; }

    /// <summary>The address NVML knows a card at.</summary>
    public string Address { get; set; } = "0000:01:00.0";

    /// <summary>What connecting answers.</summary>
    public int InitializeStatus { get; set; } = NvmlStatus.Success;

    /// <summary>A status every query answers with instead of its value, as a lost connection does.</summary>
    public int? QueryStatus { get; set; }

    public uint Celsius { get; set; } = 61;

    public uint Milliwatts { get; set; } = 215_300;

    public uint LimitMilliwatts { get; set; } = 320_000;

    public int PowerStatus { get; set; } = NvmlStatus.Success;

    public uint GpuLoad { get; set; } = 97;

    public uint MemoryLoad { get; set; } = 41;

    public ulong TotalBytes { get; set; } = 10UL * 1024 * 1024 * 1024;

    public ulong UsedBytes { get; set; } = 6UL * 1024 * 1024 * 1024;

    public uint CoreClock { get; set; } = 1905;

    public uint MemoryClock { get; set; } = 9502;

    public ulong Reasons { get; set; }

    public uint Encoder { get; set; }

    public uint Decoder { get; set; } = 12;

    public uint[] Fans { get; set; } = [45, 47];

    /// <summary>When the driver took the load samples it keeps, in microseconds since the Unix epoch; <c>null</c> for none.</summary>
    public ulong[]? SampleTimes { get; set; }

    /// <summary>How often each function was called, by name.</summary>
    public Dictionary<string, int> Calls { get; } = new(StringComparer.Ordinal);

    /// <summary>Every call that asks the driver: all but loading and describing a status.</summary>
    public int DriverCalls => Calls.Sum(call => call.Value);

    public bool IsDisposed { get; private set; }

    public int CallsOf(string function) => Calls.GetValueOrDefault(function);

    public INvmlLibrary? TryLoad(out string? failure)
    {
        failure = LoadFailure;
        return LoadFailure is null ? this : null;
    }

    public int Initialize() => Count(nameof(Initialize), InitializeStatus);

    public int Shutdown() => Count(nameof(Shutdown), NvmlStatus.Success);

    public string? DriverVersion() => "595.104.02";

    public string Describe(int status) => status switch
    {
        NvmlStatus.NotFound => "Not Found",
        NvmlStatus.Uninitialized => "Uninitialized",
        9 => "Driver Not Loaded",
        _ => $"NVML error {status}",
    };

    public int Device(string pciAddress, out nint device)
    {
        device = pciAddress == Address ? Handle : 0;
        return Count(nameof(Device), pciAddress == Address ? NvmlStatus.Success : NvmlStatus.NotFound);
    }

    public int Temperature(nint device, out uint celsius) => Query(nameof(Temperature), Celsius, out celsius);

    public int PowerUsage(nint device, out uint milliwatts)
    {
        var status = Query(nameof(PowerUsage), Milliwatts, out milliwatts);
        return status == NvmlStatus.Success ? PowerStatus : status;
    }

    public int EnforcedPowerLimit(nint device, out uint milliwatts) => Query(nameof(EnforcedPowerLimit), LimitMilliwatts, out milliwatts);

    public int Utilization(nint device, out uint gpu, out uint memory)
    {
        memory = MemoryLoad;
        return Query(nameof(Utilization), GpuLoad, out gpu);
    }

    public int Memory(nint device, out ulong total, out ulong used, out ulong free)
    {
        total = TotalBytes;
        used = UsedBytes;
        free = TotalBytes - UsedBytes;
        return Query(nameof(Memory), 0u, out _);
    }

    public int Clock(nint device, NvmlClock clock, out uint megahertz) =>
        Query(nameof(Clock), clock == NvmlClock.Graphics ? CoreClock : MemoryClock, out megahertz);

    public int ClockReasons(nint device, out ulong reasons)
    {
        reasons = Reasons;
        return Query(nameof(ClockReasons), 0u, out _);
    }

    public int EncoderUtilization(nint device, out uint percent) => Query(nameof(EncoderUtilization), Encoder, out percent);

    public int DecoderUtilization(nint device, out uint percent) => Query(nameof(DecoderUtilization), Decoder, out percent);

    public int FanCount(nint device, out uint count) => Query(nameof(FanCount), (uint)Fans.Length, out count);

    public int FanSpeed(nint device, uint fan, out uint percent) =>
        Query(nameof(FanSpeed), fan < Fans.Length ? Fans[fan] : 0u, out percent);

    public int UtilizationSampleTimes(nint device, out ulong[] microseconds)
    {
        microseconds = SampleTimes ?? [];
        var status = Count(nameof(UtilizationSampleTimes), QueryStatus ?? NvmlStatus.Success);

        return status == NvmlStatus.Success && SampleTimes is null ? NvmlStatus.NotFound : status;
    }

    public void Dispose() => IsDisposed = true;

    private int Query(string function, uint value, out uint result)
    {
        result = value;
        return Count(function, QueryStatus ?? NvmlStatus.Success);
    }

    private int Count(string function, int status)
    {
        Calls[function] = Calls.GetValueOrDefault(function) + 1;
        return status;
    }
}
