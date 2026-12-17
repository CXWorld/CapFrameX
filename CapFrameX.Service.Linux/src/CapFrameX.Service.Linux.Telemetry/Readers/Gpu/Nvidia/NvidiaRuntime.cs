using CapFrameX.Service.Linux.Telemetry.Sensors;

namespace CapFrameX.Service.Linux.Telemetry.Readers.Gpu.Nvidia;

/// <summary>
/// NVML for the life of the source: the loaded library, its connection to the driver and what is
/// known about each NVIDIA card. Outlives a discovery, as the samplers do.
/// </summary>
/// <remarks>
/// <para>
/// Loading the library and connecting to the driver are two steps, because only the second
/// touches a card. The library is loaded when the hardware is discovered. The connection is made
/// by the first read that finds a card awake (<see cref="NvidiaCard"/>), and kept: connected and
/// idle, a card went to sleep as it does without the library.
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
    private readonly Dictionary<string, NvidiaCard> _cards = new(StringComparer.Ordinal);

    private INvmlLibrary? _library;
    private bool _connected;
    private bool _hasFailed;
    private long _failedAt;
    private int _failure;

    /// <summary>Creates the runtime; loads nothing.</summary>
    public NvidiaRuntime(INvmlLoader loader) => _loader = loader;

    /// <summary>The loaded library, or <c>null</c> before <see cref="Load"/> succeeded.</summary>
    public INvmlLibrary? Library => _library;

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
        // Disconnecting is a call into the driver like any other. With every card asleep it is
        // left out, since the process's end releases the connection without waking one.
        if (_connected && _cards.Values.Any(card => card.WasAwake))
        {
            _library?.Shutdown();
        }

        _connected = false;
        _library?.Dispose();
        _library = null;
    }
}
