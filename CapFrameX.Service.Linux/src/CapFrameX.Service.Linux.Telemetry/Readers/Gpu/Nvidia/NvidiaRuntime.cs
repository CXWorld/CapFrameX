using CapFrameX.Service.Linux.Telemetry.Sensors;

namespace CapFrameX.Service.Linux.Telemetry.Readers.Gpu.Nvidia;

/// <summary>
/// NVML and NVAPI for the life of the source: the loaded libraries, their connections to the
/// driver and what is known about each NVIDIA card. Outlives a discovery, as the samplers do.
/// </summary>
/// <remarks>
/// <para>
/// Loading a library and connecting it to the driver are two steps, because only the second
/// touches a card. The libraries are loaded when the hardware is discovered. A connection is made
/// by the first read that finds a card awake (<see cref="NvidiaCard"/>), and kept: connected and
/// idle, a card went to sleep as it does without either library.
/// </para>
/// <para>
/// NVAPI (<see cref="INvapiLibrary"/>) is the second library, for what NVML does not report. It is
/// loaded and connected apart from NVML, so a machine without it, or a driver it cannot reach,
/// costs its sensors and nothing else. Connected, it lists the GPUs it knows by their PCI bus,
/// which is how a card finds its handle.
/// </para>
/// <para>
/// All members are called under the source's lock.
/// </para>
/// </remarks>
internal sealed class NvidiaRuntime : IDisposable
{
    /// <summary>How long a failed connection is left alone before it is tried again.</summary>
    private static readonly TimeSpan RetryAfterFailure = TimeSpan.FromSeconds(10);

    private readonly INvmlLoader _loader;
    private readonly INvapiLoader _nvapiLoader;
    private readonly Dictionary<string, NvidiaCard> _cards = new(StringComparer.Ordinal);

    private INvmlLibrary? _library;
    private bool _connected;
    private bool _hasFailed;
    private long _failedAt;
    private int _failure;

    private INvapiLibrary? _nvapi;
    private bool _nvapiConnected;
    private bool _nvapiHasFailed;
    private long _nvapiFailedAt;
    private int _nvapiFailure;
    private Dictionary<uint, nint> _nvapiGpus = [];
    private HashSet<uint> _nvapiSharedBuses = [];

    /// <summary>Creates the runtime; loads nothing.</summary>
    public NvidiaRuntime(INvmlLoader loader, INvapiLoader nvapiLoader)
    {
        _loader = loader;
        _nvapiLoader = nvapiLoader;
    }

    /// <summary>The loaded library, or <c>null</c> before <see cref="Load"/> succeeded.</summary>
    public INvmlLibrary? Library => _library;

    /// <summary>NVAPI, or <c>null</c> before <see cref="LoadNvapi"/> succeeded.</summary>
    public INvapiLibrary? Nvapi => _nvapi;

    /// <summary>Why NVAPI could not be loaded at the last attempt; <c>null</c> while it is loaded.</summary>
    public string? NvapiLoadFailure { get; private set; }

    /// <summary>The driver's version, once the library was connected.</summary>
    public string? DriverVersion { get; private set; }

    /// <summary>
    /// Loads the library if it is not loaded yet. A machine on which that failed is asked again by
    /// every discovery, which is what installing the driver and refreshing the sensors needs.
    /// </summary>
    public INvmlLibrary? Load(out string? failure)
    {
        failure = null;

        return _library ??= _loader.TryLoad(out failure);
    }

    /// <summary>
    /// Loads NVAPI if it is not loaded yet, as <see cref="Load"/> loads NVML: a machine on which that
    /// failed is asked again by every discovery.
    /// </summary>
    public INvapiLibrary? LoadNvapi()
    {
        if (_nvapi is null)
        {
            _nvapi = _nvapiLoader.TryLoad(out var failure);
            NvapiLoadFailure = _nvapi is null ? failure ?? $"{NativeNvapiLoader.LibraryName} was not found" : null;
        }

        return _nvapi;
    }
    /// <summary>What is known about the card at a PCI address.</summary>
    public NvidiaCard Card(string address)
    {
        if (!_cards.TryGetValue(address, out var card))
        {
            card = new NvidiaCard(this, address);
            _cards.Add(address, card);
        }

        return card;
    }

    /// <summary>
    /// Connects the library to the driver, once. Only called for a card that is awake: connecting
    /// wakes a sleeping one and waits two seconds for it.
    /// </summary>
    /// <returns>NVML's status.</returns>
    public int Connect(ReadPass pass)
    {
        if (_connected)
        {
            return NvmlStatus.Success;
        }

        if (_library is null)
        {
            return NvmlStatus.Uninitialized;
        }

        var now = pass.Timestamp();

        if (_hasFailed && pass.Elapsed(_failedAt, now) < RetryAfterFailure)
        {
            return _failure;
        }

        var status = _library.Initialize();

        if (status == NvmlStatus.Success)
        {
            _connected = true;
            _hasFailed = false;
            DriverVersion = _library.DriverVersion();
        }
        else
        {
            _hasFailed = true;
            _failedAt = now;
            _failure = status;
        }

        return status;
    }

    /// <summary>
    /// Connects NVAPI to the driver, once, and lists the GPUs it knows by their PCI bus. Only called
    /// for a card that is awake: connecting wakes a sleeping one and waits two seconds for it.
    /// </summary>
    /// <returns>NVAPI's status.</returns>
    public int ConnectNvapi(ReadPass pass)
    {
        if (_nvapiConnected)
        {
            return NvapiStatus.Ok;
        }

        if (_nvapi is null)
        {
            return NvapiStatus.LibraryNotFound;
        }

        var now = pass.Timestamp();

        if (_nvapiHasFailed && pass.Elapsed(_nvapiFailedAt, now) < RetryAfterFailure)
        {
            return _nvapiFailure;
        }

        var status = _nvapi.Initialize();

        if (status == NvapiStatus.Ok)
        {
            status = _nvapi.PhysicalGpus(out var gpus);

            if (status == NvapiStatus.Ok)
            {
                ListByBus(_nvapi, gpus);
            }
            else
            {
                _nvapi.Unload();
            }
        }

        if (status == NvapiStatus.Ok)
        {
            _nvapiConnected = true;
            _nvapiHasFailed = false;
        }
        else
        {
            _nvapiHasFailed = true;
            _nvapiFailedAt = now;
            _nvapiFailure = status;
        }

        return status;
    }

    /// <summary>
    /// The NVAPI handle of the GPU on a PCI bus, once NVAPI is connected. Two GPUs that report one
    /// bus - which only cards in two PCI domains can - are not told apart, and neither gets one.
    /// </summary>
    public bool TryGetNvapiGpu(uint bus, out nint gpu)
    {
        gpu = 0;

        return _nvapiConnected && !_nvapiSharedBuses.Contains(bus) && _nvapiGpus.TryGetValue(bus, out gpu);
    }

    /// <summary>
    /// Gives NVAPI's connection up after a call said it is gone, so the next read of a working card
    /// connects anew and finds its handle again.
    /// </summary>
    public void DisconnectNvapi()
    {
        if (_nvapiConnected)
        {
            _nvapi?.Unload();
            _nvapiConnected = false;
        }

        _nvapiGpus = [];
        _nvapiSharedBuses = [];

        foreach (var card in _cards.Values)
        {
            card.ForgetNvapi();
        }
    }

    // A GPU's bus is asked once per connection: asked four times a second, even this call kept a
    // card awake.
    private void ListByBus(INvapiLibrary nvapi, nint[] gpus)
    {
        var byBus = new Dictionary<uint, nint>();
        var shared = new HashSet<uint>();

        foreach (var gpu in gpus)
        {
            if (nvapi.BusId(gpu, out var bus) != NvapiStatus.Ok)
            {
                continue;
            }

            if (!byBus.TryAdd(bus, gpu))
            {
                shared.Add(bus);
            }
        }

        _nvapiGpus = byBus;
        _nvapiSharedBuses = shared;
    }

    /// <summary>
    /// Gives the connection up after a query said it is gone - the driver was reloaded, a card
    /// fell off the bus - so the next read of an awake card connects anew.
    /// </summary>
    public void Disconnect()
    {
        if (_connected)
        {
            _library?.Shutdown();
            _connected = false;
        }

        foreach (var card in _cards.Values)
        {
            card.Forget();
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        var awake = _cards.Values.Any(card => card.WasAwake);

        // Disconnecting is a call into the driver like any other: NVAPI's unload, asked of a
        // sleeping card, took 2.08 s and woke it. With every card asleep both are left to the
        // process's end, which releases the connections - and wakes the card once, as the end of
        // a process connected to either library did on the machine this was measured on.
        if (_connected && awake)
        {
            _library?.Shutdown();
        }

        if (_nvapiConnected && awake)
        {
            _nvapi?.Unload();
        }

        _connected = false;
        _nvapiConnected = false;
        _library?.Dispose();
        _library = null;
        _nvapi?.Dispose();
        _nvapi = null;
    }
}
