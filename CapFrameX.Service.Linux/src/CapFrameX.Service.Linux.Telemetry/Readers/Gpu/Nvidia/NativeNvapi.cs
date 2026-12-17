using System.Runtime.InteropServices;

namespace CapFrameX.Service.Linux.Telemetry.Readers.Gpu.Nvidia;

/// <summary>Loads <c>libnvidia-api.so.1</c> with the dynamic loader.</summary>
/// <remarks>
/// The library is NVIDIA's NVAPI for Linux, installed with the driver (the README of 550.54.14
/// lists it; since which version it is there was not looked up). It exports one function, <c>nvapi_QueryInterface</c>, which hands out the
/// others by their interface ids. Loading it and finding that export runs no code of the library:
/// the interfaces are asked for when the library is connected (<see cref="NativeNvapi.Initialize"/>),
/// which only happens for a card that is awake.
/// </remarks>
internal sealed class NativeNvapiLoader : INvapiLoader
{
    /// <summary>The library's name.</summary>
    public const string LibraryName = "libnvidia-api.so.1";

    /// <inheritdoc />
    public INvapiLibrary? TryLoad(out string? failure)
    {
        try
        {
            if (!NativeLibrary.TryLoad(LibraryName, out var handle))
            {
                failure = $"{LibraryName} was not found";
                return null;
            }

            if (!NativeLibrary.TryGetExport(handle, "nvapi_QueryInterface", out var queryInterface))
            {
                NativeLibrary.Free(handle);
                failure = $"{LibraryName} lacks nvapi_QueryInterface";
                return null;
            }

            failure = null;
            return new NativeNvapi(handle, queryInterface);
        }
        catch (Exception exception)
        {
            failure = $"{LibraryName} could not be loaded: {exception.Message}";
            return null;
        }
    }
}

/// <summary>NVAPI as the dynamic loader loaded it: every function is asked for by its id and called through its address.</summary>
/// <remarks>
/// <para>
/// The ids and the structures are those the Windows reader uses (<c>Interop/NvApi.cs</c> of the
/// Windows telemetry), which are NVIDIA's published ones for the documented functions and the
/// community's for the others - the thermal sensors, the voltage, the performance status, the
/// usages, the coolers and the power topology are not in NVIDIA's public header. A structure's
/// version is its size with the version number in the upper half, so a driver that changed one
/// answers <see cref="NvapiStatus.IncompatibleStructVersion"/> rather than writing past it.
/// </para>
/// <para>
/// The functions are asked for once, by the first <see cref="Initialize"/>: until then no code of
/// the library runs. A function the library does not hand out leaves its address empty, and the
/// member answers <see cref="NvapiStatus.FunctionNotFound"/>.
/// </para>
/// </remarks>
internal sealed unsafe class NativeNvapi : INvapiLibrary
{
    private const int MaxPhysicalGpus = 64;
    private const int ThermalSensorCount = 32;
    private const int UsageCount = 8;
    private const int CoolerCount = 32;
    private const int CoolerFields = 13;
    private const int PowerEntryCount = 4;

    private readonly delegate* unmanaged[Cdecl]<uint, nint> _queryInterface;

    private delegate* unmanaged[Cdecl]<int> _initialize;
    private delegate* unmanaged[Cdecl]<int> _unload;
    private delegate* unmanaged[Cdecl]<nint*, uint*, int> _enumPhysicalGpus;
    private delegate* unmanaged[Cdecl]<nint, uint*, int> _busId;
    private delegate* unmanaged[Cdecl]<nint, ThermalSensorsV2*, int> _thermalSensors;
    private delegate* unmanaged[Cdecl]<nint, VoltageStatusV1*, int> _currentVoltage;
    private delegate* unmanaged[Cdecl]<nint, PerformanceStatusV1*, int> _perfGetStatus;
    private delegate* unmanaged[Cdecl]<nint, UsagesV1*, int> _usages;
    private delegate* unmanaged[Cdecl]<nint, FanCoolersStatusV1*, int> _fanCoolers;
    private delegate* unmanaged[Cdecl]<nint, uint*, int> _tachReading;
    private delegate* unmanaged[Cdecl]<nint, PowerTopologyV1*, int> _powerTopology;

    private nint _library;
    private bool _resolved;

    /// <summary>Takes over a loaded library and the address of its <c>nvapi_QueryInterface</c>; asks it nothing yet.</summary>
    public NativeNvapi(nint library, nint queryInterface)
    {
        _library = library;
        _queryInterface = (delegate* unmanaged[Cdecl]<uint, nint>)queryInterface;
    }

    /// <summary>The structure version <c>NvAPI_GPU_GetThermalSensors</c> is asked with: 168 bytes, version 2.</summary>
    internal static uint ThermalSensorsVersion => Version<ThermalSensorsV2>(2);

    /// <summary>The structure version <c>NvAPI_GPU_GetCurrentVoltage</c> is asked with: 76 bytes, version 1.</summary>
    internal static uint VoltageVersion => Version<VoltageStatusV1>(1);

    /// <summary>The structure version <c>NvAPI_GPU_PerfGetStatus</c> is asked with: 1360 bytes, version 1.</summary>
    internal static uint PerformanceStatusVersion => Version<PerformanceStatusV1>(1);

    /// <summary>The structure version <c>NvAPI_GPU_GetUsages</c> is asked with: 136 bytes, version 1.</summary>
    internal static uint UsagesVersion => Version<UsagesV1>(1);

    /// <summary>The structure version <c>NvAPI_GPU_ClientFanCoolersGetStatus</c> is asked with: 1704 bytes, version 1.</summary>
    internal static uint FanCoolersVersion => Version<FanCoolersStatusV1>(1);

    /// <summary>The structure version <c>NvAPI_GPU_ClientPowerTopologyGetStatus</c> is asked with: 72 bytes, version 1.</summary>
    internal static uint PowerTopologyVersion => Version<PowerTopologyV1>(1);

    /// <inheritdoc />
    public int Initialize()
    {
        Resolve();

        return _initialize is null ? NvapiStatus.FunctionNotFound : _initialize();
    }

    /// <inheritdoc />
    public int Unload() => _unload is null ? NvapiStatus.FunctionNotFound : _unload();

    /// <inheritdoc />
    public int PhysicalGpus(out nint[] gpus)
    {
        gpus = [];

        if (_enumPhysicalGpus is null)
        {
            return NvapiStatus.FunctionNotFound;
        }

        var handles = stackalloc nint[MaxPhysicalGpus];
        uint count = 0;
        var status = _enumPhysicalGpus(handles, &count);

        if (status == NvapiStatus.Ok)
        {
            gpus = new nint[Math.Min(count, (uint)MaxPhysicalGpus)];

            for (var index = 0; index < gpus.Length; index++)
            {
                gpus[index] = handles[index];
            }
        }

        return status;
    }

    /// <inheritdoc />
    public int BusId(nint gpu, out uint bus) => Number(_busId, gpu, out bus);

    /// <inheritdoc />
    public int ThermalSensors(nint gpu, uint mask, Span<int> temperatures)
    {
        if (_thermalSensors is null)
        {
            return NvapiStatus.FunctionNotFound;
        }

        var query = new ThermalSensorsV2 { Version = ThermalSensorsVersion, Mask = mask };
        var status = _thermalSensors(gpu, &query);

        if (status == NvapiStatus.Ok)
        {
            for (var index = 0; index < Math.Min(temperatures.Length, ThermalSensorCount); index++)
            {
                temperatures[index] = query.Temperatures[index];
            }
        }

        return status;
    }

    /// <inheritdoc />
    public int CurrentVoltage(nint gpu, out uint microvolts)
    {
        microvolts = 0;

        if (_currentVoltage is null)
        {
            return NvapiStatus.FunctionNotFound;
        }

        var query = new VoltageStatusV1 { Version = VoltageVersion };
        var status = _currentVoltage(gpu, &query);

        if (status == NvapiStatus.Ok)
        {
            microvolts = query.Microvolts;
        }

        return status;
    }

    /// <inheritdoc />
    public int PerformanceLimits(nint gpu, out uint limits)
    {
        limits = 0;

        if (_perfGetStatus is null)
        {
            return NvapiStatus.FunctionNotFound;
        }

        var query = new PerformanceStatusV1 { Version = PerformanceStatusVersion };
        var status = _perfGetStatus(gpu, &query);

        if (status == NvapiStatus.Ok)
        {
            limits = query.Limits;
        }

        return status;
    }

    /// <inheritdoc />
    public int Usages(nint gpu, Span<NvapiUsage> usages)
    {
        if (_usages is null)
        {
            return NvapiStatus.FunctionNotFound;
        }

        var query = new UsagesV1 { Version = UsagesVersion };
        var status = _usages(gpu, &query);

        if (status == NvapiStatus.Ok)
        {
            // Four numbers per domain: whether it is present, its load, two reserved.
            for (var domain = 0; domain < Math.Min(usages.Length, UsageCount); domain++)
            {
                usages[domain] = new NvapiUsage(query.Entries[domain * 4] != 0, query.Entries[(domain * 4) + 1]);
            }
        }

        return status;
    }

    /// <inheritdoc />
    public int FanCoolers(nint gpu, Span<NvapiFanCooler> coolers, out int count)
    {
        count = 0;

        if (_fanCoolers is null)
        {
            return NvapiStatus.FunctionNotFound;
        }

        var query = new FanCoolersStatusV1 { Version = FanCoolersVersion };
        var status = _fanCoolers(gpu, &query);

        if (status == NvapiStatus.Ok)
        {
            count = (int)Math.Min(query.Count, (uint)Math.Min(coolers.Length, CoolerCount));

            // Thirteen numbers per cooler: its id, its speed, the lowest, highest and current
            // level, eight reserved.
            for (var cooler = 0; cooler < count; cooler++)
            {
                coolers[cooler] = new NvapiFanCooler(query.Items[cooler * CoolerFields], query.Items[(cooler * CoolerFields) + 1]);
            }
        }

        return status;
    }

    /// <inheritdoc />
    public int Tachometer(nint gpu, out uint rpm) => Number(_tachReading, gpu, out rpm);

    /// <inheritdoc />
    public int PowerTopology(nint gpu, Span<NvapiPowerEntry> entries, out int count)
    {
        count = 0;

        if (_powerTopology is null)
        {
            return NvapiStatus.FunctionNotFound;
        }

        var query = new PowerTopologyV1 { Version = PowerTopologyVersion };
        var status = _powerTopology(gpu, &query);

        if (status == NvapiStatus.Ok)
        {
            count = (int)Math.Min(query.Count, (uint)Math.Min(entries.Length, PowerEntryCount));

            // Four numbers per domain: the domain, one reserved, the power, one reserved.
            for (var entry = 0; entry < count; entry++)
            {
                entries[entry] = new NvapiPowerEntry(query.Entries[entry * 4], query.Entries[(entry * 4) + 2]);
            }
        }

        return status;
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_library != 0)
        {
            NativeLibrary.Free(_library);
            _library = 0;
        }
    }

    private static uint Version<T>(uint version)
        where T : unmanaged => (uint)sizeof(T) | (version << 16);

    private static int Number(delegate* unmanaged[Cdecl]<nint, uint*, int> function, nint gpu, out uint number)
    {
        number = 0;

        if (function is null)
        {
            return NvapiStatus.FunctionNotFound;
        }

        fixed (uint* value = &number)
        {
            return function(gpu, value);
        }
    }

    // Only the functions that read are asked for; the ids are the Windows reader's.
    private void Resolve()
    {
        if (_resolved)
        {
            return;
        }

        _resolved = true;
        _initialize = (delegate* unmanaged[Cdecl]<int>)Interface(0x0150E828);
        _unload = (delegate* unmanaged[Cdecl]<int>)Interface(0xD22BDD7E);
        _enumPhysicalGpus = (delegate* unmanaged[Cdecl]<nint*, uint*, int>)Interface(0xE5AC921F);
        _busId = (delegate* unmanaged[Cdecl]<nint, uint*, int>)Interface(0x1BE0B8E5);
        _thermalSensors = (delegate* unmanaged[Cdecl]<nint, ThermalSensorsV2*, int>)Interface(0x65FE3AAD);
        _currentVoltage = (delegate* unmanaged[Cdecl]<nint, VoltageStatusV1*, int>)Interface(0x465F9BCF);
        _perfGetStatus = (delegate* unmanaged[Cdecl]<nint, PerformanceStatusV1*, int>)Interface(0x3D358A0C);
        _usages = (delegate* unmanaged[Cdecl]<nint, UsagesV1*, int>)Interface(0x189A1FDF);
        _fanCoolers = (delegate* unmanaged[Cdecl]<nint, FanCoolersStatusV1*, int>)Interface(0x35AED5E8);
        _tachReading = (delegate* unmanaged[Cdecl]<nint, uint*, int>)Interface(0x5F608315);
        _powerTopology = (delegate* unmanaged[Cdecl]<nint, PowerTopologyV1*, int>)Interface(0xEDCF624E);
    }

    private nint Interface(uint id) => _library == 0 ? 0 : _queryInterface(id);

    /// <summary>The thermal sensors, version 2: a mask, eight reserved, 32 temperatures in 1/256 °C.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct ThermalSensorsV2
    {
        public uint Version;
        public uint Mask;
        public fixed int Reserved[8];
        public fixed int Temperatures[ThermalSensorCount];
    }

    /// <summary>The core voltage, version 1: microvolts between two blocks nobody has named.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct VoltageStatusV1
    {
        public uint Version;
        public uint Flags;
        public fixed uint Reserved[8];
        public uint Microvolts;
        public fixed uint Reserved2[8];
    }

    /// <summary>The performance status, version 1: the limit bits at byte 16.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct PerformanceStatusV1
    {
        public uint Version;
        public uint Unknown;
        public ulong Timer;
        public uint Limits;
        public uint Unknown2;
        public uint Unknown3;
        public uint Unknown4;
        public fixed ulong Timers[3];
        public fixed uint Unknown5[326];
    }

    /// <summary>The usages, version 1: four numbers for each of eight domains.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct UsagesV1
    {
        public uint Version;
        public uint Reserved;
        public fixed uint Entries[UsageCount * 4];
    }

    /// <summary>The coolers' status, version 1: a count, 32 reserved bytes, thirteen numbers per cooler.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct FanCoolersStatusV1
    {
        public uint Version;
        public uint Count;
        public fixed ulong Reserved[4];
        public fixed uint Items[CoolerCount * CoolerFields];
    }

    /// <summary>The power topology, version 1: a count, four numbers per domain.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct PowerTopologyV1
    {
        public uint Version;
        public uint Count;
        public fixed uint Entries[PowerEntryCount * 4];
    }
}
