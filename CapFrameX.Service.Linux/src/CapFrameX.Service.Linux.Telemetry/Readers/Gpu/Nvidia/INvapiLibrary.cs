namespace CapFrameX.Service.Linux.Telemetry.Readers.Gpu.Nvidia;

/// <summary>
/// The part of NVAPI (<c>libnvidia-api.so.1</c>) the source asks: what NVML does not report.
/// </summary>
/// <remarks>
/// <para>
/// NVIDIA's driver for Linux installs NVAPI beside NVML, with the one export it has on Windows,
/// <c>nvapi_QueryInterface</c>, which hands out a function by its interface id. NVML stays the
/// source of everything both report; NVAPI adds the hot spot, the core voltage, the voltage limit,
/// the bus load, a fan's speed in revolutions and the power topology. The interface exists because
/// the library is a native one that is only on machines with NVIDIA's driver: the tests hand the
/// reader a library that answers from memory.
/// </para>
/// <para>
/// Every member returns NVAPI's status, <see cref="NvapiStatus.Ok"/> when it worked, and never
/// throws. A function the installed library does not hand out answers
/// <see cref="NvapiStatus.FunctionNotFound"/>. Only functions that read are here: the Windows
/// reader also sets fan levels through NVAPI, which this one does not.
/// </para>
/// <para>
/// <b>What a call does to a sleeping card</b> (measured on an RTX A2000 in a hybrid laptop, driver
/// 595.104.02, 2026-12-17). Loading the library and asking for its interfaces leaves a sleeping
/// card asleep. <see cref="Initialize"/> wakes it and blocks for two seconds (2 ms on an awake
/// card); connected and not asked, the card went to sleep again 21 s later. Each function here,
/// asked alone four times a second for a minute while the card was awake, kept it awake - the
/// thermal sensors, the voltage, the performance status, the usages, the power topology, the bus
/// number, and the coolers even while answering "not supported" - unlike NVML's readings. One
/// call of a sleeping card, <see cref="Unload"/> too, woke it and took two seconds, and the end of
/// a connected process woke it. So the reader, not the library, decides when a card may be asked
/// (<see cref="NvidiaCard"/>).
/// </para>
/// </remarks>
internal interface INvapiLibrary : IDisposable
{
    /// <summary><c>NvAPI_Initialize</c>: connects to the driver. Wakes a sleeping card.</summary>
    int Initialize();

    /// <summary><c>NvAPI_Unload</c>.</summary>
    int Unload();

    /// <summary><c>NvAPI_EnumPhysicalGPUs</c>: the handles of the NVIDIA GPUs, at most 64.</summary>
    int PhysicalGpus(out nint[] gpus);

    /// <summary><c>NvAPI_GPU_GetBusId</c>: the PCI bus number a GPU sits on.</summary>
    int BusId(nint gpu, out uint bus);

    /// <summary>
    /// <c>NvAPI_GPU_GetThermalSensors</c>, structure version 2: the temperatures of the sensors whose
    /// bits are set in <paramref name="mask"/>, in 1/256 degrees Celsius, by sensor number.
    /// </summary>
    /// <param name="gpu">The GPU.</param>
    /// <param name="mask">Which sensors to read; a sensor the GPU does not have makes the call fail.</param>
    /// <param name="temperatures">32 places, filled by sensor number.</param>
    int ThermalSensors(nint gpu, uint mask, Span<int> temperatures);

    /// <summary><c>NvAPI_GPU_GetCurrentVoltage</c>, structure version 1: the core voltage in microvolts.</summary>
    int CurrentVoltage(nint gpu, out uint microvolts);

    /// <summary>
    /// <c>NvAPI_GPU_PerfGetStatus</c>, structure version 1: what limits the clocks right now, as
    /// <see cref="NvapiPerformanceLimits"/>.
    /// </summary>
    int PerformanceLimits(nint gpu, out uint limits);

    /// <summary>
    /// <c>NvAPI_GPU_GetUsages</c>, structure version 1: the load of each utilization domain, by
    /// <see cref="NvapiUsageDomain"/>.
    /// </summary>
    /// <param name="gpu">The GPU.</param>
    /// <param name="usages">Eight places, filled by domain.</param>
    int Usages(nint gpu, Span<NvapiUsage> usages);

    /// <summary>
    /// <c>NvAPI_GPU_ClientFanCoolersGetStatus</c>, structure version 1: each cooler's speed.
    /// </summary>
    /// <param name="gpu">The GPU.</param>
    /// <param name="coolers">32 places, filled with the coolers the GPU has.</param>
    /// <param name="count">How many it has.</param>
    int FanCoolers(nint gpu, Span<NvapiFanCooler> coolers, out int count);

    /// <summary><c>NvAPI_GPU_GetTachReading</c>: the speed of a card's only fan, in revolutions per minute.</summary>
    int Tachometer(nint gpu, out uint rpm);

    /// <summary>
    /// <c>NvAPI_GPU_ClientPowerTopologyGetStatus</c>, structure version 1: the power of each domain
    /// in thousandths of a percent of the design power.
    /// </summary>
    /// <param name="gpu">The GPU.</param>
    /// <param name="entries">Four places, filled with the domains the GPU reports.</param>
    /// <param name="count">How many it reports.</param>
    int PowerTopology(nint gpu, Span<NvapiPowerEntry> entries, out int count);
}

/// <summary>Loads NVAPI, where it is installed.</summary>
internal interface INvapiLoader
{
    /// <summary>
    /// Loads the library without connecting to the driver - no card is touched - or says why it
    /// cannot be loaded.
    /// </summary>
    INvapiLibrary? TryLoad(out string? failure);
}

/// <summary>One utilization domain of <see cref="INvapiLibrary.Usages"/>.</summary>
/// <param name="IsPresent">Whether the GPU reports the domain.</param>
/// <param name="Percent">Its load in percent.</param>
internal readonly record struct NvapiUsage(bool IsPresent, uint Percent);

/// <summary>One cooler of <see cref="INvapiLibrary.FanCoolers"/>.</summary>
/// <param name="CoolerId">The driver's number of the cooler.</param>
/// <param name="Rpm">Its speed in revolutions per minute.</param>
internal readonly record struct NvapiFanCooler(uint CoolerId, uint Rpm);

/// <summary>One domain of <see cref="INvapiLibrary.PowerTopology"/>.</summary>
/// <param name="Domain">Which power it is, as <see cref="NvapiPowerDomain"/>.</param>
/// <param name="MilliPercent">The power in thousandths of a percent of the design power.</param>
internal readonly record struct NvapiPowerEntry(uint Domain, uint MilliPercent);

/// <summary>The utilization domains of <see cref="INvapiLibrary.Usages"/>, by their place.</summary>
internal static class NvapiUsageDomain
{
    public const int Gpu = 0;
    public const int FrameBuffer = 1;
    public const int VideoEngine = 2;
    public const int BusInterface = 3;
}

/// <summary>The domains of <see cref="INvapiLibrary.PowerTopology"/>.</summary>
internal static class NvapiPowerDomain
{
    /// <summary>The GPU's own power.</summary>
    public const uint Gpu = 0;

    /// <summary>The whole board's power.</summary>
    public const uint Board = 1;
}

/// <summary>The bits of <see cref="INvapiLibrary.PerformanceLimits"/>, as the Windows reader names them.</summary>
internal static class NvapiPerformanceLimits
{
    public const uint Power = 0x1;
    public const uint Temperature = 0x2;
    public const uint Voltage = 0x4;
}

/// <summary>NVAPI's statuses, as far as the reader tells them apart (<c>nvapi.h</c>'s numbers).</summary>
internal static class NvapiStatus
{
    public const int Ok = 0;
    public const int Error = -1;
    public const int LibraryNotFound = -2;
    public const int NoImplementation = -3;
    public const int ApiNotInitialized = -4;
    public const int InvalidArgument = -5;
    public const int NvidiaDeviceNotFound = -6;
    public const int EndEnumeration = -7;
    public const int InvalidHandle = -8;
    public const int IncompatibleStructVersion = -9;
    public const int HandleInvalidated = -10;
    public const int NotSupported = -104;
    public const int FunctionNotFound = -136;

    /// <summary>
    /// Whether a status says the GPU lacks what was asked for good: the call or the structure
    /// version is unknown to this driver, or the GPU does not have the reading.
    /// </summary>
    public static bool IsAbsent(int status) => status is NotSupported or NoImplementation or IncompatibleStructVersion or FunctionNotFound;

    /// <summary>
    /// Whether a status says the connection is gone: the library was unloaded, the driver
    /// reloaded, a GPU fell off the bus or its handle no longer holds.
    /// </summary>
    public static bool IsLost(int status) => status is ApiNotInitialized or NvidiaDeviceNotFound or InvalidHandle or HandleInvalidated;

    /// <summary>
    /// What a status means, in <c>nvapi.h</c>'s words where the reader tells it apart. The
    /// library's own <c>NvAPI_GetErrorMessage</c> is not asked: it is one more call into the driver.
    /// </summary>
    public static string Describe(int status) => status switch
    {
        Error => "error",
        LibraryNotFound => "library not found",
        NoImplementation => "no implementation",
        ApiNotInitialized => "not initialized",
        InvalidArgument => "invalid argument",
        NvidiaDeviceNotFound => "no NVIDIA device found",
        EndEnumeration => "end of enumeration",
        InvalidHandle => "invalid handle",
        IncompatibleStructVersion => "incompatible structure version",
        HandleInvalidated => "handle invalidated",
        NotSupported => "not supported",
        FunctionNotFound => "not in this library",
        _ => $"NVAPI error {status.ToString(System.Globalization.CultureInfo.InvariantCulture)}",
    };
}
