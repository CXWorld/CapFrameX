using CapFrameX.Service.Linux.Telemetry.Readers.Gpu.Nvidia;

namespace CapFrameX.Service.Linux.Tests.Telemetry;

/// <summary>
/// An NVAPI that answers from memory: one GPU on a PCI bus with the readings a test sets, and a
/// count of every call, so a test can say that a sleeping or idle card was not asked. Every
/// connection hands out new handles and refuses the old ones, as a driver that was reloaded does.
/// </summary>
internal sealed class FakeNvapi : INvapiLibrary, INvapiLoader
{
    private nint _handle = 0x5678;

    /// <summary>Why the library cannot be loaded; <c>null</c> lets it load.</summary>
    public string? LoadFailure { get; set; }

    /// <summary>The PCI bus NVAPI knows the GPU on.</summary>
    public uint Bus { get; set; } = 1;

    /// <summary>How many GPUs NVAPI lists on <see cref="Bus"/>; two only cards in two PCI domains have.</summary>
    public int GpusOnBus { get; set; } = 1;

    /// <summary>What connecting answers.</summary>
    public int InitializeStatus { get; set; } = NvapiStatus.Ok;

    /// <summary>A status every reading of the GPU answers with instead of its value, as a lost connection does.</summary>
    public int? QueryStatus { get; set; }

    /// <summary>The thermal sensors in degrees, by number; a mask beyond them is refused.</summary>
    public double[] Temperatures { get; set; } = [61, 72.5, 61, 61, 61, 61, 68.25, 62, 62];

    public int ThermalStatus { get; set; } = NvapiStatus.Ok;

    public uint Microvolts { get; set; } = 1_081_250;

    public int VoltageStatus { get; set; } = NvapiStatus.Ok;

    public uint Limits { get; set; } = NvapiPerformanceLimits.Voltage;

    public int PerformanceStatus { get; set; } = NvapiStatus.Ok;

    public uint BusLoad { get; set; } = 41;

    public bool BusPresent { get; set; } = true;

    public int UsagesStatus { get; set; } = NvapiStatus.Ok;

    /// <summary>The coolers, id and speed.</summary>
    public (uint Id, uint Rpm)[] Coolers { get; set; } = [(1, 1650), (2, 1702)];

    public int CoolersStatus { get; set; } = NvapiStatus.Ok;

    public uint TachometerRpm { get; set; } = 1500;

    public int TachometerStatus { get; set; } = NvapiStatus.NotSupported;

    /// <summary>The power topology, domain and thousandths of a percent.</summary>
    public (uint Domain, uint MilliPercent)[] PowerEntries { get; set; } = [(NvapiPowerDomain.Gpu, 87_500), (NvapiPowerDomain.Board, 91_250)];

    public int PowerStatus { get; set; } = NvapiStatus.Ok;

    /// <summary>How often each function was called, by name.</summary>
    public Dictionary<string, int> Calls { get; } = new(StringComparer.Ordinal);

    /// <summary>Every call into the library.</summary>
    public int DriverCalls => Calls.Sum(call => call.Value);

    public bool IsDisposed { get; private set; }

    public int CallsOf(string function) => Calls.GetValueOrDefault(function);

    /// <summary>The calls that read something of the GPU: all but connecting, listing and unloading.</summary>
    public int Readings => DriverCalls
        - CallsOf(nameof(Initialize)) - CallsOf(nameof(Unload)) - CallsOf(nameof(PhysicalGpus)) - CallsOf(nameof(BusId));

    public INvapiLibrary? TryLoad(out string? failure)
    {
        failure = LoadFailure;
        return LoadFailure is null ? this : null;
    }

    public int Initialize()
    {
        if (InitializeStatus == NvapiStatus.Ok)
        {
            _handle += 0x100;
        }

        return Count(nameof(Initialize), InitializeStatus);
    }

    public int Unload() => Count(nameof(Unload), NvapiStatus.Ok);

    public int PhysicalGpus(out nint[] gpus)
    {
        gpus = [.. Enumerable.Range(0, GpusOnBus).Select(index => _handle + index)];
        return Count(nameof(PhysicalGpus), NvapiStatus.Ok);
    }

    public int BusId(nint gpu, out uint bus)
    {
        bus = Bus;
        return Count(nameof(BusId), NvapiStatus.Ok);
    }

    public int ThermalSensors(nint gpu, uint mask, Span<int> temperatures)
    {
        var status = Query(nameof(ThermalSensors), gpu, ThermalStatus);

        if (status != NvapiStatus.Ok)
        {
            return status;
        }

        if (mask >> Temperatures.Length != 0)
        {
            return NvapiStatus.InvalidArgument;
        }

        for (var number = 0; number < Temperatures.Length; number++)
        {
            temperatures[number] = (mask & (1u << number)) != 0 ? (int)Math.Round(Temperatures[number] * 256) : 0;
        }

        return status;
    }

    public int CurrentVoltage(nint gpu, out uint microvolts)
    {
        microvolts = Microvolts;
        return Query(nameof(CurrentVoltage), gpu, VoltageStatus);
    }

    public int PerformanceLimits(nint gpu, out uint limits)
    {
        limits = Limits;
        return Query(nameof(PerformanceLimits), gpu, PerformanceStatus);
    }

    public int Usages(nint gpu, Span<NvapiUsage> usages)
    {
        var status = Query(nameof(Usages), gpu, UsagesStatus);

        if (status == NvapiStatus.Ok)
        {
            usages[NvapiUsageDomain.Gpu] = new NvapiUsage(true, 97);
            usages[NvapiUsageDomain.BusInterface] = new NvapiUsage(BusPresent, BusPresent ? BusLoad : 0);
        }

        return status;
    }

    public int FanCoolers(nint gpu, Span<NvapiFanCooler> coolers, out int count)
    {
        count = 0;
        var status = Query(nameof(FanCoolers), gpu, CoolersStatus);

        if (status == NvapiStatus.Ok)
        {
            count = Coolers.Length;

            for (var index = 0; index < count; index++)
            {
                coolers[index] = new NvapiFanCooler(Coolers[index].Id, Coolers[index].Rpm);
            }
        }

        return status;
    }

    public int Tachometer(nint gpu, out uint rpm)
    {
        rpm = TachometerRpm;
        return Query(nameof(Tachometer), gpu, TachometerStatus);
    }

    public int PowerTopology(nint gpu, Span<NvapiPowerEntry> entries, out int count)
    {
        count = 0;
        var status = Query(nameof(PowerTopology), gpu, PowerStatus);

        if (status == NvapiStatus.Ok)
        {
            count = PowerEntries.Length;

            for (var index = 0; index < count; index++)
            {
                entries[index] = new NvapiPowerEntry(PowerEntries[index].Domain, PowerEntries[index].MilliPercent);
            }
        }

        return status;
    }

    public void Dispose() => IsDisposed = true;

    // A handle of an earlier connection is refused.
    private int Query(string function, nint gpu, int status) =>
        Count(function, QueryStatus ?? (gpu < _handle || gpu >= _handle + GpusOnBus ? NvapiStatus.InvalidHandle : status));

    private int Count(string function, int status)
    {
        Calls[function] = Calls.GetValueOrDefault(function) + 1;
        return status;
    }
}
