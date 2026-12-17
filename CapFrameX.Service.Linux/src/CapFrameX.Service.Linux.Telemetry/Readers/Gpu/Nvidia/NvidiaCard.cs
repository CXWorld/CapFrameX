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
/// What NVAPI can say about a card, asked once with the structure versions the Windows reader
/// uses; what it lacks, with the reason.
/// </summary>
/// <param name="ThermalMask">The thermal sensors that answer, bit by sensor number; the hot spot is sensor 1.</param>
/// <param name="Voltage">The core voltage.</param>
/// <param name="PerformanceLimits">The performance status with the voltage limit.</param>
/// <param name="BusLoad">The bus interface's load.</param>
/// <param name="Coolers">The ids of the coolers whose speed the card reports.</param>
/// <param name="Tachometer">The speed of a card's only fan, where it reports no coolers.</param>
/// <param name="PowerDomains">The domains of the power topology, as <see cref="NvapiPowerDomain"/>.</param>
/// <param name="Missing">The sensors the card lacks, and why, phrased for a user.</param>
internal sealed record NvapiCapabilities(
    uint ThermalMask,
    bool Voltage,
    bool PerformanceLimits,
    bool BusLoad,
    IReadOnlyList<uint> Coolers,
    bool Tachometer,
    IReadOnlyList<uint> PowerDomains,
    IReadOnlyList<NvapiMissing> Missing)
{
    /// <summary>
    /// What is offered for a card that has been asleep since the service started, so nobody could
    /// ask it: what the cards the Windows reader reads answer, without a fan and a power topology,
    /// which a laptop's card - the one that sleeps - does not have.
    /// </summary>
    public static NvapiCapabilities Usual { get; } = new(0b11, true, true, true, [], false, [], []);

    /// <summary>Whether a thermal sensor answers.</summary>
    public bool HasThermalSensor(int number) => number is >= 0 and < 32 && (ThermalMask & (1u << number)) != 0;
}

/// <summary>Sensors NVAPI cannot read for a card.</summary>
/// <param name="Sensors">Their names.</param>
/// <param name="Reason">Why, phrased for a user.</param>
internal sealed record NvapiMissing(string Sensors, string Reason);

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
/// two seconds after a card came up, and a power beyond five times the limit in force is never
/// reported.
/// </para>
/// <para>
/// <b>When the card came up</b> is not taken from the read that first finds it awake: nothing
/// reads a card before a capture, and such a read used to take a card that had been rendering for
/// minutes for one that had just woken, so a capture's first two seconds had no power, no load and
/// no NVAPI reading. Two sources tell it, both measured on that machine:
/// </para>
/// <list type="bullet">
/// <item>NVML's load samples (<see cref="INvmlLibrary.UtilizationSampleTimes"/>): the driver takes
/// one every 200 ms while the card is up, the first 0.06 s after it is, none while it sleeps, and
/// keeps those of an earlier wake. The last run of them without a gap began when the card came up
/// last, however often it woke before. Asked once per wake; samples that stopped more than a second
/// ago may be an earlier wake's and tell nothing.</item>
/// <item>The kernel's count of the device's time suspended (<c>power/runtime_suspended_time</c>,
/// milliseconds), which stops when a resume begins; reading it leaves a sleeping card asleep. Each
/// look at the card keeps it; at the first look that finds the card awake, the time since the
/// previous look less the time suspended in between and the resume (1.70 to 1.76 s) is how long
/// the card has been up - if it woke once since; after several wakes it is longer than the truth.
/// The count also shows a card that slept and woke between two looks that both found it awake,
/// which then settles again.</item>
/// </list>
/// <para>
/// Of what the two tell, the shorter time counts: the samples' run cannot be longer than the
/// truth, the count cannot be shorter. Where neither tells anything - no samples and the very first
/// look, or a kernel without the count - the card settles from the read that finds it awake.
/// </para>
/// <para>
/// <b>NVAPI is asked only while the card works</b>, where the kernel may suspend it. Unlike NVML's,
/// every NVAPI reading kept the card awake on the machine this was measured on: each asked alone
/// four times a second for a minute, the card never went to sleep, where it slept 21 s after the
/// connection without them. So on such a card NVAPI's readings are made while NVML's core load is
/// above zero - asking that load costs the card no sleep - and for five seconds after; otherwise
/// they have no value, as a sleeping card's have none. A card whose runtime power management is off
/// is asked whenever its sensors are. NVAPI is connected and the card's handle found by the first
/// read that may ask it, or by a discovery that finds the card awake.
/// </para>
/// </remarks>
internal sealed class NvidiaCard
{
    private static readonly TimeSpan Settle = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan IdleMemoryInterval = TimeSpan.FromSeconds(60);
    private static readonly TimeSpan NvapiAfterWork = TimeSpan.FromSeconds(5);

    // From the start of a resume, when the kernel stops counting the card as suspended, to
    // "active": 1.70 to 1.76 s on the machine this was measured on.
    private static readonly TimeSpan Resume = TimeSpan.FromSeconds(2);

    // NVML samples the load every 200 ms while the card is up; a sleep leaves a gap of 2.5 s or
    // more (suspending, resuming, and the sampling stopped before the card went to sleep).
    private const ulong SampleGapMicroseconds = 1_000_000;
    private const double ImplausiblePowerFactor = 5d;
    private const int ThermalSensorCount = 32;

    private readonly NvidiaRuntime _runtime;
    private readonly object _stateKey = new();
    private readonly object _utilizationKey = new();
    private readonly object _memoryKey = new();
    private readonly object _reasonsKey = new();
    private readonly object _videoKey = new();
    private readonly object _nvapiKey = new();
    private readonly object _thermalKey = new();
    private readonly object _performanceKey = new();
    private readonly object _usagesKey = new();
    private readonly object _coolersKey = new();
    private readonly object _powerTopologyKey = new();

    private string _statusFile = string.Empty;
    private string _controlFile = string.Empty;
    private string _suspendedTimeFile = string.Empty;
    private nint _device;
    private bool _hasDevice;
    private bool _suspendable;
    private bool _settling;
    private long _awakeSince;
    private TimeSpan _upBefore;
    private TimeSpan? _upByCount;
    private bool _wakeMeasured;
    private bool _hasLooked;
    private long _lookedAt;
    private long? _suspendedAtLook;
    private NvidiaMemory? _memory;
    private long _memoryAt;
    private uint? _powerLimit;
    private nint _gpu;
    private bool _hasGpu;
    private bool _hasWorked;
    private long _workedAt;

    /// <summary>Creates the card's state; asks nothing.</summary>
    public NvidiaCard(NvidiaRuntime runtime, string address)
    {
        _runtime = runtime;
        Address = address;
        Bus = BusOf(address);
    }

    /// <summary>The card's PCI address, <c>0000:01:00.0</c>, which is also how NVML finds it.</summary>
    public string Address { get; }

    /// <summary>The PCI bus of <see cref="Address"/>, which is how NVAPI's GPUs are told apart.</summary>
    public uint? Bus { get; }

    /// <summary>What the card supports, once it was asked; <c>null</c> for a card that has slept since the service started.</summary>
    public NvidiaCapabilities? Capabilities { get; private set; }

    /// <summary>Why the awake card cannot be read, phrased for a user; <c>null</c> while it can.</summary>
    public string? Failure { get; private set; }

    /// <summary>What NVAPI can read of the card, once it was asked; <c>null</c> before.</summary>
    public NvapiCapabilities? NvapiCapabilities { get; private set; }

    /// <summary>Why NVAPI cannot read the awake card, phrased for a user; <c>null</c> while it can or was not tried.</summary>
    public string? NvapiFailure { get; private set; }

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
        _suspendedTimeFile = $"{devicePath}/power/runtime_suspended_time";
    }

    /// <summary>Drops the card's handle after the connection to the driver was lost.</summary>
    public void Forget()
    {
        _hasDevice = false;
        _device = 0;
    }

    /// <summary>Drops the card's NVAPI handle after NVAPI's connection was lost.</summary>
    public void ForgetNvapi()
    {
        _hasGpu = false;
        _gpu = 0;
    }

    /// <summary>
    /// For a discovery: connects NVAPI and asks what it can read of the card if the card is awake
    /// anyway, whether or not it works - once, so the catalogue lists what the card has. Never
    /// wakes it.
    /// </summary>
    public void DiscoverNvapi(ReadPass pass)
    {
        if (State(pass) is NvidiaCardState.Awake or NvidiaCardState.Settling)
        {
            ConnectNvapi(pass);
        }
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

    /// <summary>One of NVAPI's thermal sensors in degrees Celsius; sensor 1 is the hot spot.</summary>
    public double? ThermalSensor(ReadPass pass, int number)
    {
        var temperatures = pass.Once(_thermalKey, inner =>
        {
            if (!MayAskNvapi(inner) || NvapiCapabilities is not { ThermalMask: not 0 } has)
            {
                return null;
            }

            var values = new int[ThermalSensorCount];

            return NvapiWorked(_runtime.Nvapi!.ThermalSensors(_gpu, has.ThermalMask, values)) ? values : (int[]?)null;
        });

        // In 1/256 degrees; the sensors move in steps of a tenth or more.
        return temperatures is not null && NvapiCapabilities?.HasThermalSensor(number) == true
            ? Numbers.Round(temperatures[number] / 256d, 1)
            : null;
    }

    /// <summary>The core voltage in volts, from NVAPI.</summary>
    public double? Voltage(ReadPass pass) =>
        MayAskNvapi(pass) && NvapiCapabilities!.Voltage && NvapiWorked(_runtime.Nvapi!.CurrentVoltage(_gpu, out var microvolts))
            ? microvolts / 1_000_000d
            : null;

    /// <summary>1 while NVAPI's performance status names the limit, 0 while it does not.</summary>
    public double? PerformanceLimit(ReadPass pass, uint limit)
    {
        var current = pass.Once(_performanceKey, inner =>
            MayAskNvapi(inner) && NvapiCapabilities!.PerformanceLimits && NvapiWorked(_runtime.Nvapi!.PerformanceLimits(_gpu, out var limits))
                ? limits
                : (uint?)null);

        return current is { } bits ? ((bits & limit) != 0 ? 1d : 0d) : null;
    }

    /// <summary>The bus interface's load in percent, from NVAPI.</summary>
    public double? BusLoad(ReadPass pass)
    {
        var usages = pass.Once(_usagesKey, inner =>
        {
            if (!MayAskNvapi(inner) || !NvapiCapabilities!.BusLoad)
            {
                return null;
            }

            var values = new NvapiUsage[8];

            return NvapiWorked(_runtime.Nvapi!.Usages(_gpu, values)) ? values : (NvapiUsage[]?)null;
        });

        return usages?[NvapiUsageDomain.BusInterface] is { IsPresent: true } bus ? bus.Percent : null;
    }

    /// <summary>
    /// A fan's speed in revolutions per minute, by its place among the coolers NVAPI listed when it
    /// was asked what the card has; the tachometer for a card that lists none.
    /// </summary>
    public double? FanRpm(ReadPass pass, int place)
    {
        var speeds = pass.Once(_coolersKey, ReadFans);

        return speeds is not null && place < speeds.Length ? speeds[place] : null;
    }

    /// <summary>A domain's power in percent of the design power, from NVAPI's power topology.</summary>
    public double? PowerShare(ReadPass pass, uint domain)
    {
        var entries = pass.Once(_powerTopologyKey, inner =>
        {
            if (!MayAskNvapi(inner) || NvapiCapabilities!.PowerDomains.Count == 0)
            {
                return null;
            }

            var values = new NvapiPowerEntry[4];

            return NvapiWorked(_runtime.Nvapi!.PowerTopology(_gpu, values, out var count)) ? values[..count] : (NvapiPowerEntry[]?)null;
        });

        foreach (var entry in entries ?? [])
        {
            if (entry.Domain == domain)
            {
                return entry.MilliPercent / 1000d;
            }
        }

        return null;
    }

    private double?[]? ReadFans(ReadPass pass)
    {
        if (!MayAskNvapi(pass))
        {
            return null;
        }

        var has = NvapiCapabilities!;
        var nvapi = _runtime.Nvapi!;

        if (has.Coolers.Count > 0)
        {
            var coolers = new NvapiFanCooler[32];

            if (!NvapiWorked(nvapi.FanCoolers(_gpu, coolers, out var count)))
            {
                return null;
            }

            var speeds = new double?[has.Coolers.Count];

            for (var place = 0; place < speeds.Length; place++)
            {
                for (var index = 0; index < count; index++)
                {
                    if (coolers[index].CoolerId == has.Coolers[place])
                    {
                        speeds[place] = coolers[index].Rpm;
                    }
                }
            }

            return speeds;
        }

        return has.Tachometer && NvapiWorked(nvapi.Tachometer(_gpu, out var rpm)) ? [rpm] : null;
    }

    private bool IsUp(ReadPass pass) => State(pass) is NvidiaCardState.Awake or NvidiaCardState.Settling;

    // Whether NVAPI may be asked in this read: the card is awake and settled, works or never
    // sleeps, and NVAPI is connected and knows it.
    private bool MayAskNvapi(ReadPass pass) => pass.Once(_nvapiKey, inner =>
        _runtime.Nvapi is not null
        && State(inner) == NvidiaCardState.Awake
        && (!_suspendable || Works(inner))
        && ConnectNvapi(inner));

    // NVML's core load, which a card that renders nothing reads 0 and which costs it no sleep;
    // NVAPI is left alone five seconds after the load has gone.
    private bool Works(ReadPass pass)
    {
        var now = pass.Timestamp();

        if (Utilization(pass) is { Gpu: > 0 })
        {
            _hasWorked = true;
            _workedAt = now;

            return true;
        }

        return _hasWorked && pass.Elapsed(_workedAt, now) < NvapiAfterWork;
    }

    private bool ConnectNvapi(ReadPass pass)
    {
        if (_runtime.Nvapi is not { } nvapi)
        {
            return false;
        }

        var status = _runtime.ConnectNvapi(pass);

        if (status != NvapiStatus.Ok)
        {
            NvapiFailure = $"NVAPI cannot connect to NVIDIA's driver: {NvapiStatus.Describe(status)}.";
            return false;
        }

        if (!_hasGpu)
        {
            if (Bus is not { } bus || !_runtime.TryGetNvapiGpu(bus, out _gpu))
            {
                NvapiFailure = $"NVAPI knows no GPU on the card's bus ({Address}).";
                return false;
            }

            _hasGpu = true;
        }

        NvapiFailure = null;
        NvapiCapabilities ??= AskNvapi(nvapi);

        return NvapiCapabilities is not null;
    }

    // Asked once, the first time NVAPI knows the card: each interface with the structure version
    // the Windows reader uses. One that answers anything but success costs its sensors, with the
    // reason; one that says the connection is gone leaves the question for the next connection.
    private NvapiCapabilities? AskNvapi(INvapiLibrary nvapi)
    {
        var missing = new List<NvapiMissing>();
        var statuses = new List<int>();

        // The sensors are found as on Windows: bit after bit, until one does not answer.
        var temperatures = new int[ThermalSensorCount];
        var mask = 0u;
        var thermal = NvapiStatus.Ok;

        for (var number = 0; number < ThermalSensorCount; number++)
        {
            thermal = nvapi.ThermalSensors(_gpu, 1u << number, temperatures);

            if (thermal != NvapiStatus.Ok)
            {
                break;
            }

            mask |= 1u << number;
        }

        statuses.Add(mask == 0 ? thermal : NvapiStatus.Ok);

        if ((mask & 0b10) == 0)
        {
            missing.Add(new NvapiMissing(
                "GPU Hot Spot",
                mask == 0 ? $"NVAPI's thermal sensors answer \"{NvapiStatus.Describe(thermal)}\"." : "NVAPI reports one thermal sensor, and the hot spot is the second."));
        }

        var voltage = Asked(nvapi.CurrentVoltage(_gpu, out _), "GPU Voltage", "core voltage");
        var limits = Asked(nvapi.PerformanceLimits(_gpu, out _), "GPU Voltage Limit", "performance status");

        var usages = new NvapiUsage[8];
        var usagesStatus = nvapi.Usages(_gpu, usages);
        var bus = usagesStatus == NvapiStatus.Ok && usages[NvapiUsageDomain.BusInterface].IsPresent;

        statuses.Add(usagesStatus);

        if (!bus)
        {
            missing.Add(new NvapiMissing(
                "GPU Bus",
                usagesStatus == NvapiStatus.Ok ? "NVAPI reports no load for the bus interface." : $"NVAPI's usages answer \"{NvapiStatus.Describe(usagesStatus)}\"."));
        }

        var coolers = new NvapiFanCooler[32];
        var coolersStatus = nvapi.FanCoolers(_gpu, coolers, out var coolerCount);
        IReadOnlyList<uint> coolerIds = coolersStatus == NvapiStatus.Ok ? [.. coolers[..coolerCount].Select(cooler => cooler.CoolerId)] : [];
        var tachometer = false;

        statuses.Add(coolersStatus);

        if (coolerIds.Count == 0)
        {
            var tachometerStatus = nvapi.Tachometer(_gpu, out _);

            statuses.Add(tachometerStatus);
            tachometer = tachometerStatus == NvapiStatus.Ok;

            if (!tachometer)
            {
                missing.Add(new NvapiMissing(
                    "GPU Fan",
                    $"NVAPI's coolers answer \"{(coolersStatus == NvapiStatus.Ok ? "none" : NvapiStatus.Describe(coolersStatus))}\" "
                    + $"and its tachometer \"{NvapiStatus.Describe(tachometerStatus)}\"."));
            }
        }

        var entries = new NvapiPowerEntry[4];
        var topologyStatus = nvapi.PowerTopology(_gpu, entries, out var entryCount);
        IReadOnlyList<uint> domains = topologyStatus == NvapiStatus.Ok
            ? [.. entries[..entryCount].Select(entry => entry.Domain).Where(domain => domain is NvapiPowerDomain.Gpu or NvapiPowerDomain.Board).Distinct()]
            : [];

        statuses.Add(topologyStatus);

        if (domains.Count == 0)
        {
            missing.Add(new NvapiMissing(
                "GPU Power, GPU Board Power",
                topologyStatus == NvapiStatus.Ok ? "NVAPI's power topology has no entry for this card." : $"NVAPI's power topology answers \"{NvapiStatus.Describe(topologyStatus)}\"."));
        }

        if (statuses.Any(NvapiStatus.IsLost))
        {
            _runtime.DisconnectNvapi();
            return null;
        }

        return new NvapiCapabilities(mask, voltage, limits, bus, coolerIds, tachometer, domains, missing);

        bool Asked(int status, string sensor, string function)
        {
            statuses.Add(status);

            if (status != NvapiStatus.Ok)
            {
                missing.Add(new NvapiMissing(sensor, $"NVAPI's {function} answers \"{NvapiStatus.Describe(status)}\"."));
            }

            return status == NvapiStatus.Ok;
        }
    }

    // A call that says the connection is gone ends it, so the next read connects anew.
    private bool NvapiWorked(int status)
    {
        if (NvapiStatus.IsLost(status))
        {
            _runtime.DisconnectNvapi();
        }

        return status == NvapiStatus.Ok;
    }

    // How long the card had been up at this look, as far as the kernel's count of its time suspended
    // tells: its resume began that time after the previous look, if it woke once since. Unknown at
    // the first look and without the count.
    private TimeSpan? UpSinceLook(ReadPass pass, long now, long? suspended)
    {
        if (!_hasLooked || suspended is not { } total || _suspendedAtLook is not { } before || total < before)
        {
            return null;
        }

        var up = pass.Elapsed(_lookedAt, now) - TimeSpan.FromMilliseconds(total - before) - Resume;

        return up > TimeSpan.Zero ? up : TimeSpan.Zero;
    }

    // How long the card had been up at the look that first found it awake: the shorter of what NVML's
    // samples and the kernel's count tell, both taken to now; nothing known, nothing.
    private TimeSpan UpAtWake(ReadPass pass, INvmlLibrary library, long now)
    {
        var since = pass.Elapsed(_awakeSince, now);
        var bySamples = UpBySamples(pass, library);
        var byCount = _upByCount + since;

        TimeSpan? up = (bySamples, byCount) switch
        {
            ({ } samples, { } count) => samples < count ? samples : count,
            ({ } samples, null) => samples,
            (null, { } count) => count,
            _ => null,
        };

        return up is { } value && value > since ? value - since : TimeSpan.Zero;
    }

    // How long the card has been up by NVML's load samples: since the start of their last run without
    // a gap.
    private TimeSpan? UpBySamples(ReadPass pass, INvmlLibrary library)
    {
        if (!Worked(library.UtilizationSampleTimes(_device, out var times)) || times.Length == 0)
        {
            return null;
        }

        var now = (ulong)((pass.UtcNow() - DateTimeOffset.UnixEpoch).Ticks / 10);
        var first = times[^1];

        if (now > first && now - first > SampleGapMicroseconds)
        {
            return null;
        }

        for (var index = times.Length - 1; index > 0 && times[index] - times[index - 1] <= SampleGapMicroseconds; index--)
        {
            first = times[index - 1];
        }

        return now > first ? TimeSpan.FromTicks((long)(now - first) * 10) : TimeSpan.Zero;
    }

    // "0000:01:00.0": the bus is the second part, in hexadecimal.
    private static uint? BusOf(string address)
    {
        var parts = address.Split(':');

        return parts.Length == 3 && uint.TryParse(parts[1], System.Globalization.NumberStyles.HexNumber, System.Globalization.CultureInfo.InvariantCulture, out var bus)
            ? bus
            : null;
    }

    private (uint Gpu, uint Memory)? Utilization(ReadPass pass) => pass.Once(_utilizationKey, inner =>
        State(inner) == NvidiaCardState.Awake && Worked(_runtime.Library!.Utilization(_device, out var gpu, out var memory))
            ? (gpu, memory)
            : ((uint Gpu, uint Memory)?)null);

    private NvidiaCardState Enter(ReadPass pass)
    {
        var now = pass.Timestamp();
        var asleep = pass.Text(_statusFile)?.Trim() is "suspended" or "suspending" or "resuming";
        var suspended = pass.Integer(_suspendedTimeFile);
        var sleptSinceLook = _hasLooked && suspended > _suspendedAtLook;
        var upBefore = UpSinceLook(pass, now, suspended);

        _hasLooked = true;
        _lookedAt = now;
        _suspendedAtLook = suspended;

        if (asleep)
        {
            WasAwake = false;
            _memory = null;
            _hasWorked = false;

            return NvidiaCardState.Asleep;
        }

        if (!WasAwake || sleptSinceLook)
        {
            WasAwake = true;
            _awakeSince = now;
            _upBefore = TimeSpan.Zero;
            _upByCount = upBefore;
            _wakeMeasured = false;
            _memory = null;
            _hasWorked = false;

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

        if (_settling && !_wakeMeasured)
        {
            _wakeMeasured = true;
            _upBefore = UpAtWake(pass, library, now);
        }

        if (_settling && pass.Elapsed(_awakeSince, now) + _upBefore < Settle)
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
