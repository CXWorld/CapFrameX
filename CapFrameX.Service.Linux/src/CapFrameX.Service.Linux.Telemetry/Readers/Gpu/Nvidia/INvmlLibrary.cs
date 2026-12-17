namespace CapFrameX.Service.Linux.Telemetry.Readers.Gpu.Nvidia;

/// <summary>
/// The part of NVIDIA's management library NVML (<c>libnvidia-ml.so.1</c>) the source asks.
/// </summary>
/// <remarks>
/// <para>
/// NVIDIA's own kernel driver, proprietary or open, publishes no telemetry through the kernel:
/// everything it measures goes through this user-space library, which ships with the driver and
/// needs no privilege. The interface exists because the library is a native one that is only on
/// machines with such a card: the tests hand the reader a library that answers from memory.
/// </para>
/// <para>
/// Every member returns NVML's status, <see cref="NvmlStatus.Success"/> when it worked, and never
/// throws. A function the installed library does not export answers
/// <see cref="NvmlStatus.FunctionNotFound"/>, so a driver branch that lacks one costs that one
/// reading and nothing else.
/// </para>
/// <para>
/// <b>What a call does to a sleeping card</b> (measured on an RTX A2000 in a hybrid laptop, driver
/// 595, 2026-12-17). <see cref="Initialize"/> and every query wake a card the kernel has
/// suspended, and block for two seconds while it comes up. Polling temperature, power, load,
/// clocks, the clock reasons or the encoder does not keep a card awake that nothing else uses -
/// it goes to sleep after about twenty seconds all the same, and the next query wakes it again.
/// Polling <see cref="Memory"/> does keep it awake. So the reader, not the library, has to know
/// whether the card sleeps (<see cref="NvidiaCard"/>).
/// </para>
/// </remarks>
internal interface INvmlLibrary : IDisposable
{
    /// <summary><c>nvmlInit_v2</c>: connects to the driver. Wakes a sleeping card.</summary>
    int Initialize();

    /// <summary><c>nvmlShutdown</c>.</summary>
    int Shutdown();

    /// <summary><c>nvmlSystemGetDriverVersion</c>: the driver's version, or <c>null</c>.</summary>
    string? DriverVersion();

    /// <summary>What a status means, in NVML's words.</summary>
    string Describe(int status);

    /// <summary><c>nvmlDeviceGetHandleByPciBusId_v2</c>: the card at a PCI address such as <c>0000:01:00.0</c>.</summary>
    int Device(string pciAddress, out nint device);

    /// <summary>The GPU's temperature in degrees Celsius.</summary>
    int Temperature(nint device, out uint celsius);

    /// <summary><c>nvmlDeviceGetPowerUsage</c>: the card's power in milliwatts.</summary>
    int PowerUsage(nint device, out uint milliwatts);

    /// <summary><c>nvmlDeviceGetEnforcedPowerLimit</c>: the power limit in force, in milliwatts.</summary>
    int EnforcedPowerLimit(nint device, out uint milliwatts);

    /// <summary><c>nvmlDeviceGetUtilizationRates</c>: the share of time the GPU and its memory controller were busy, in percent.</summary>
    int Utilization(nint device, out uint gpu, out uint memory);

    /// <summary>
    /// <c>nvmlDeviceGetMemoryInfo_v2</c>: the card's memory in bytes, without what the driver
    /// reserves for itself. Polling it keeps a card awake.
    /// </summary>
    int Memory(nint device, out ulong total, out ulong used, out ulong free);

    /// <summary><c>nvmlDeviceGetClockInfo</c>: a clock in megahertz.</summary>
    int Clock(nint device, NvmlClock clock, out uint megahertz);

    /// <summary>
    /// <c>nvmlDeviceGetCurrentClocksEventReasons</c>, in older libraries
    /// <c>...ThrottleReasons</c>: why the clocks are lower than they could be, as
    /// <see cref="NvmlClockReasons"/>.
    /// </summary>
    int ClockReasons(nint device, out ulong reasons);

    /// <summary><c>nvmlDeviceGetEncoderUtilization</c>: the video encoder's load in percent.</summary>
    int EncoderUtilization(nint device, out uint percent);

    /// <summary><c>nvmlDeviceGetDecoderUtilization</c>: the video decoder's load in percent.</summary>
    int DecoderUtilization(nint device, out uint percent);

    /// <summary><c>nvmlDeviceGetNumFans</c>: how many fans the card reports; none on a laptop.</summary>
    int FanCount(nint device, out uint count);

    /// <summary><c>nvmlDeviceGetFanSpeed_v2</c>: what a fan is set to, in percent of its highest speed.</summary>
    int FanSpeed(nint device, uint fan, out uint percent);

    /// <summary>
    /// <c>nvmlDeviceGetSamples</c> of the GPU's load: when the samples the driver keeps were taken, in
    /// microseconds since the Unix epoch, oldest first; <see cref="NvmlStatus.NotFound"/> while it
    /// keeps none.
    /// </summary>
    /// <remarks>
    /// The driver samples the load every 200 ms while the card is up and not while it sleeps, and
    /// keeps the samples of an earlier wake beside those of the current one (driver 595, measured):
    /// the gap in their times is the sleep, so the samples tell when the card came up last - which
    /// the kernel does not.
    /// </remarks>
    int UtilizationSampleTimes(nint device, out ulong[] microseconds);
}

/// <summary>Loads NVML, where it is installed.</summary>
internal interface INvmlLoader
{
    /// <summary>
    /// Loads the library without connecting to the driver - no card is touched - or says why it
    /// cannot be loaded.
    /// </summary>
    INvmlLibrary? TryLoad(out string? failure);
}

/// <summary>The clocks <c>nvmlDeviceGetClockInfo</c> knows, by NVML's numbers.</summary>
internal enum NvmlClock
{
    /// <summary>The graphics clock.</summary>
    Graphics = 0,

    /// <summary>The memory clock.</summary>
    Memory = 2,
}

/// <summary>NVML's statuses, as far as the reader tells them apart.</summary>
internal static class NvmlStatus
{
    public const int Success = 0;
    public const int Uninitialized = 1;
    public const int NotSupported = 3;
    public const int NotFound = 6;
    public const int FunctionNotFound = 13;
    public const int GpuIsLost = 15;
    public const int Unknown = 999;
}

/// <summary>The bits of <see cref="INvmlLibrary.ClockReasons"/>.</summary>
internal static class NvmlClockReasons
{
    /// <summary>The software power cap holds the clocks down: the card is at its power limit.</summary>
    public const ulong SoftwarePowerCap = 0x4;

    /// <summary>The software's thermal limit holds the clocks down.</summary>
    public const ulong SoftwareThermalSlowdown = 0x20;

    /// <summary>The hardware's thermal protection holds the clocks down.</summary>
    public const ulong HardwareThermalSlowdown = 0x40;

    /// <summary>The power supply's brake signal holds the clocks down.</summary>
    public const ulong HardwarePowerBrakeSlowdown = 0x80;

    /// <summary>The reasons that are a power limit.</summary>
    public const ulong Power = SoftwarePowerCap | HardwarePowerBrakeSlowdown;

    /// <summary>The reasons that are a temperature limit.</summary>
    public const ulong Thermal = SoftwareThermalSlowdown | HardwareThermalSlowdown;
}
