using CapFrameX.Service.Linux.Telemetry.Sensors;

namespace CapFrameX.Service.Linux.Telemetry.Readers.Gpu.Nvidia;

/// <summary>What a read finds an NVIDIA card doing.</summary>
internal enum NvidiaCardState
{
    /// <summary>The kernel has suspended the card, or is suspending or resuming it. NVML is not asked.</summary>
    Asleep,

    /// <summary>The card is awake and NVML cannot reach it; <see cref="NvidiaCard.Failure"/> says why.</summary>
    Failed,

    /// <summary>The card came up less than two seconds ago: its power and load are not reported yet.</summary>
    Settling,

    /// <summary>The card is awake and answers.</summary>
    Awake,
}

/// <summary>What NVML can say about a card. A laptop's card has no fan, an old one no power.</summary>
/// <param name="Temperature">The GPU's temperature.</param>
/// <param name="Power">The card's power.</param>
/// <param name="Utilization">The load of the GPU and of its memory controller.</param>
/// <param name="Memory">The memory in use.</param>
/// <param name="CoreClock">The graphics clock.</param>
/// <param name="MemoryClock">The memory clock.</param>
/// <param name="ClockReasons">Why the clocks are held down.</param>
/// <param name="VideoEngine">The load of the video encoder or decoder.</param>
/// <param name="Fans">The number of fans.</param>
internal sealed record NvidiaCapabilities(
    bool Temperature,
    bool Power,
    bool Utilization,
    bool Memory,
    bool CoreClock,
    bool MemoryClock,
    bool ClockReasons,
    bool VideoEngine,
    int Fans)
{
    /// <summary>
    /// What is offered for a card that has been asleep since the service started, so nobody could
    /// ask it: what every card of the last ten years answers, and no fan.
    /// </summary>
    public static NvidiaCapabilities Usual { get; } = new(true, true, true, true, true, true, true, true, 0);
}

/// <summary>A card's memory in bytes.</summary>
internal readonly record struct NvidiaMemory(ulong Total, ulong Used, ulong Free);

/// <summary>
/// One NVIDIA card behind NVML: when it may be asked, and its readings.
/// </summary>
/// <remarks>
/// <para>
/// <b>A sleeping card is never woken.</b> In a laptop with two GPUs the kernel suspends the
/// NVIDIA card while nothing renders on it, and says so in the device's
/// <c>power/runtime_status</c> (Documentation/ABI/testing/sysfs-devices-power). Every NVML query
/// would wake it and wait two seconds for it; polled four times a second the card would come up
/// every twenty-odd seconds for nothing. So each read looks at that file first, and while it says
/// <c>suspended</c>, <c>suspending</c> or <c>resuming</c> the library is not called and every
/// reading has no value. A card without runtime power management - every desktop card - never
/// says so and is always asked.
/// </para>
/// <para>
/// <b>Memory is asked sparingly</b>, because polling it is the one thing found to keep a card
/// awake that nothing else uses. While the kernel may suspend the card and the GPU's load is 0, it
/// is asked once a minute and repeats what it found in between; under load it is asked with every
/// read. A card whose runtime power management is off is always asked.
/// </para>
/// <para>
/// <b>After a wake</b> the power read 749.773 W for the first second on the machine this was
/// measured on, and the load 4 % with nothing running. Power and load therefore have no value for
/// two seconds after a card was seen coming up, and a power beyond five times the limit in force
/// is never reported.
/// </para>
/// </remarks>
internal sealed class NvidiaCard
{
    private static readonly TimeSpan Settle = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan IdleMemoryInterval = TimeSpan.FromSeconds(60);
    private const double ImplausiblePowerFactor = 5d;

    private readonly NvidiaRuntime _runtime;
    private readonly object _stateKey = new();
    private readonly object _utilizationKey = new();
    private readonly object _memoryKey = new();
    private readonly object _reasonsKey = new();
    private readonly object _videoKey = new();

    private string _statusFile = string.Empty;
    private string _controlFile = string.Empty;
    private nint _device;
    private bool _hasDevice;
    private bool _suspendable;
    private bool _settling;
    private long _awakeSince;
    private NvidiaMemory? _memory;
    private long _memoryAt;
    private uint? _powerLimit;

    /// <summary>Creates the card's state; asks nothing.</summary>
    public NvidiaCard(NvidiaRuntime runtime, string address)
    {
        _runtime = runtime;
        Address = address;
    }

    /// <summary>The card's PCI address, <c>0000:01:00.0</c>, which is also how NVML finds it.</summary>
    public string Address { get; }

    /// <summary>What the card supports, once it was asked; <c>null</c> for a card that has slept since the service started.</summary>
    public NvidiaCapabilities? Capabilities { get; private set; }

    /// <summary>Why the awake card cannot be read, phrased for a user; <c>null</c> while it can.</summary>
    public string? Failure { get; private set; }

    /// <summary>Whether the last read found the card awake.</summary>
    public bool WasAwake { get; private set; }

    /// <summary>
    /// Points the state at the card's device directory as the current discovery found it; the
    /// card's number in <c>/sys/class/drm</c> is not the same after every boot.
    /// </summary>
    public void Bind(string devicePath)
    {
        _statusFile = $"{devicePath}/power/runtime_status";
        _controlFile = $"{devicePath}/power/control";
    }

    /// <summary>Drops the card's handle after the connection to the driver was lost.</summary>
    public void Forget()
    {
        _hasDevice = false;
        _device = 0;
    }

    /// <summary>
    /// What the card is doing, decided once per read: the first sensor that asks looks at the
    /// kernel's file and, for an awake card, makes sure NVML is connected and knows the card.
    /// </summary>
    public NvidiaCardState State(ReadPass pass) => pass.Once(_stateKey, Enter);

    /// <summary>The GPU's temperature in degrees Celsius.</summary>
    public double? Temperature(ReadPass pass) =>
        IsUp(pass) && Worked(_runtime.Library!.Temperature(_device, out var celsius)) ? celsius : null;

    /// <summary>The card's power in watts.</summary>
    public double? Power(ReadPass pass)
    {
        if (State(pass) != NvidiaCardState.Awake || !Worked(_runtime.Library!.PowerUsage(_device, out var milliwatts)))
        {
            return null;
        }

        return _powerLimit is { } limit && milliwatts > limit * ImplausiblePowerFactor ? null : milliwatts / 1000d;
    }

    /// <summary>The share of time the GPU was busy, in percent.</summary>
    public double? CoreLoad(ReadPass pass) => Utilization(pass)?.Gpu;

    /// <summary>The share of time the memory controller was busy, in percent.</summary>
    public double? MemoryControllerLoad(ReadPass pass) => Utilization(pass)?.Memory;

    /// <summary>The load of the video encoder or the decoder, whichever is higher, in percent.</summary>
    public double? VideoEngineLoad(ReadPass pass) => pass.Once(_videoKey, inner =>
    {
        if (State(inner) != NvidiaCardState.Awake)
        {
            return (double?)null;
        }

        var library = _runtime.Library!;
        double? highest = null;

        if (Worked(library.EncoderUtilization(_device, out var encoder)))
        {
            highest = encoder;
        }

        if (_hasDevice && Worked(library.DecoderUtilization(_device, out var decoder)))
        {
            highest = Math.Max(highest ?? 0d, decoder);
        }

        return highest;
    });

    /// <summary>A clock in megahertz.</summary>
    public double? Clock(ReadPass pass, NvmlClock clock) =>
        IsUp(pass) && Worked(_runtime.Library!.Clock(_device, clock, out var megahertz)) ? megahertz : null;

    /// <summary>1 while one of the reasons holds the clocks down, 0 while none does.</summary>
    public double? Limit(ReadPass pass, ulong reasons)
    {
        var current = pass.Once(_reasonsKey, inner =>
            IsUp(inner) && Worked(_runtime.Library!.ClockReasons(_device, out var found)) ? found : (ulong?)null);

        return current is { } bits ? ((bits & reasons) != 0 ? 1d : 0d) : null;
    }

    /// <summary>What a fan is set to, in percent.</summary>
    public double? FanSpeed(ReadPass pass, uint fan) =>
        IsUp(pass) && Worked(_runtime.Library!.FanSpeed(_device, fan, out var percent)) ? percent : null;

    /// <summary>The card's memory, or <c>null</c> while it sleeps or cannot be asked.</summary>
    public NvidiaMemory? Memory(ReadPass pass) => pass.Once(_memoryKey, inner =>
    {
        if (!IsUp(inner))
        {
            return (NvidiaMemory?)null;
        }

        var now = inner.Timestamp();

        var due = _memory is null
            || !_suspendable
            || inner.Elapsed(_memoryAt, now) >= IdleMemoryInterval
            || Utilization(inner) is { Gpu: > 0 };

        if (due && _hasDevice && Worked(_runtime.Library!.Memory(_device, out var total, out var used, out var free)))
        {
            _memory = new NvidiaMemory(total, used, free);
            _memoryAt = now;
        }

        return _memory;
    });

    private bool IsUp(ReadPass pass) => State(pass) is NvidiaCardState.Awake or NvidiaCardState.Settling;

    private (uint Gpu, uint Memory)? Utilization(ReadPass pass) => pass.Once(_utilizationKey, inner =>
        State(inner) == NvidiaCardState.Awake && Worked(_runtime.Library!.Utilization(_device, out var gpu, out var memory))
            ? (gpu, memory)
            : ((uint Gpu, uint Memory)?)null);

    private NvidiaCardState Enter(ReadPass pass)
    {
        if (pass.Text(_statusFile)?.Trim() is "suspended" or "suspending" or "resuming")
        {
            WasAwake = false;
            _memory = null;

            return NvidiaCardState.Asleep;
        }

        var now = pass.Timestamp();

        if (!WasAwake)
        {
            WasAwake = true;
            _awakeSince = now;

            // "auto" lets the kernel suspend the device; "on" keeps it up, as does a kernel or a
            // card without runtime power management, which has no such file.
            _suspendable = pass.Text(_controlFile)?.Trim() == "auto";
            _settling = _suspendable;
        }

        if (_runtime.Library is not { } library)
        {
            Failure = "NVML is not loaded.";
            return NvidiaCardState.Failed;
        }

        var status = _runtime.Connect(pass);

        if (status != NvmlStatus.Success)
        {
            Failure = $"NVML cannot connect to NVIDIA's driver: {library.Describe(status)}.";
            return NvidiaCardState.Failed;
        }

        if (!_hasDevice)
        {
            status = library.Device(Address, out _device);

            if (status != NvmlStatus.Success)
            {
                Failure = $"NVML does not know the card at {Address}: {library.Describe(status)}.";
                return NvidiaCardState.Failed;
            }

            _hasDevice = true;
        }

        Failure = null;
        Capabilities ??= Ask(library);

        if (_settling && pass.Elapsed(_awakeSince, now) < Settle)
        {
            return NvidiaCardState.Settling;
        }

        _settling = false;

        return NvidiaCardState.Awake;
    }

    // Asked once, the first time the card is found awake. A reading the card does not have
    // answers "not supported" for good; anything else may be a failure of the moment.
    private NvidiaCapabilities Ask(INvmlLibrary library)
    {
        if (library.EnforcedPowerLimit(_device, out var limit) == NvmlStatus.Success && limit > 0)
        {
            _powerLimit = limit;
        }

        var fans = library.FanCount(_device, out var count) == NvmlStatus.Success ? (int)Math.Min(count, 8u) : 0;

        return new NvidiaCapabilities(
            Has(library.Temperature(_device, out _)),
            Has(library.PowerUsage(_device, out _)),
            Has(library.Utilization(_device, out _, out _)),
            Has(library.Memory(_device, out _, out _, out _)),
            Has(library.Clock(_device, NvmlClock.Graphics, out _)),
            Has(library.Clock(_device, NvmlClock.Memory, out _)),
            Has(library.ClockReasons(_device, out _)),
            Has(library.EncoderUtilization(_device, out _)) || Has(library.DecoderUtilization(_device, out _)),
            fans);

        static bool Has(int status) => status is not (NvmlStatus.NotSupported or NvmlStatus.FunctionNotFound);
    }

    // A query that says the connection is gone ends it, so the next read connects anew.
    private bool Worked(int status)
    {
        if (status is NvmlStatus.Uninitialized or NvmlStatus.GpuIsLost)
        {
            _runtime.Disconnect();
        }

        return status == NvmlStatus.Success;
    }
}
