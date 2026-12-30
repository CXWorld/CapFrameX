using CapFrameX.Service.Application.Overlay;
using CapFrameX.Service.Core.Platform;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace CapFrameX.Service.Application.SystemInfo;

/// <summary>
/// What is known of this PC, for the captures and the overlay's designs: read once, in the background, with the first question.
/// </summary>
/// <remarks>
/// <para>
/// Nothing is read when the service starts. The first question comes when a capture could start, or with a design that names the
/// mainboard or the memory; until a capture is written there is time.
/// </para>
/// <para>
/// WMI answers late on some PCs and never on a few. A record waits for it, but no longer than <see cref="Patience"/>, and is then
/// written with what is known. What was left open is asked for again later, not with every capture.
/// </para>
/// </remarks>
public sealed class SystemInformation
{
    /// <summary>How long a record waits for what is still being read.</summary>
    public static readonly TimeSpan Patience = TimeSpan.FromSeconds(2);

    /// <summary>The pause before something that was left open is asked for again.</summary>
    public static readonly TimeSpan RetryAfter = TimeSpan.FromMinutes(1);

    private readonly ISystemInfoProvider? _provider;
    private readonly Func<CancellationToken, Task<IReadOnlyList<SensorDescriptor>>>? _sensorsOf;
    private readonly TimeProvider _time;
    private readonly ILogger _logger;
    private readonly Lock _gate = new();
    private SystemDescription _known = new();
    private IReadOnlyList<SensorDescriptor> _sensors = [];
    private Task? _reading;
    private long _finished;

    /// <summary>Creates it; reads nothing.</summary>
    /// <param name="provider">The platform's; without one only the sensors' catalogue is asked.</param>
    /// <param name="sensors">The sensors of this PC, whose hardware is the processor and the graphics cards.</param>
    /// <param name="time">The clock of the patience and the retries.</param>
    /// <param name="logger">Records what could not be read.</param>
    public SystemInformation(
        ISystemInfoProvider? provider,
        Func<CancellationToken, Task<IReadOnlyList<SensorDescriptor>>>? sensors = null,
        TimeProvider? time = null,
        ILogger<SystemInformation>? logger = null)
    {
        _provider = provider;
        _sensorsOf = sensors;
        _time = time ?? TimeProvider.System;
        _logger = logger ?? NullLogger<SystemInformation>.Instance;
    }

    /// <summary>What is known by now, for who asks again soon: a tile of the overlay. Begins to read if nobody has.</summary>
    /// <param name="gpuName">The GPU the game presents on, as its driver names it; <c>null</c> while unknown.</param>
    public SystemDescription Now(string? gpuName = null)
    {
        Prepare();

        return Describe(gpuName, null);
    }

    /// <summary>Begins to read, if nobody has. Returns at once.</summary>
    public void Prepare() => _ = EnsureAsync();

    /// <summary>The PC as it is now, for somebody who looks at it: with what the user can change meanwhile, and without a long wait.</summary>
    /// <returns>What is known, and whether that is all there will be.</returns>
    public async Task<(SystemDescription Description, bool Complete)> LookAsync()
    {
        var reading = EnsureAsync();

        try
        {
            await reading.WaitAsync(Patience, _time);
        }
        catch (TimeoutException)
        {
            // He is told what there is, and may ask again.
        }

        return (WithChanging(Describe(null, null)), reading.IsCompleted);
    }

    /// <summary>The PC for a record that is about to be written.</summary>
    /// <param name="gpuName">The GPU the game presented on, as its driver names it; <c>null</c> where nobody knows.</param>
    /// <param name="gpuDriver">The version of its driver, where the frame source knows it.</param>
    public async Task<SystemDescription> DescribeAsync(string? gpuName, string? gpuDriver)
    {
        try
        {
            await EnsureAsync().WaitAsync(Patience, _time);
        }
        catch (TimeoutException)
        {
            _logger.LogWarning("The PC has not said everything about itself yet; the capture is written with what is known.");
        }

        return WithChanging(Describe(gpuName, gpuDriver));
    }

    private SystemDescription WithChanging(SystemDescription description)
    {
        try
        {
            return _provider is null ? description : description.With(_provider.ReadChanging());
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            _logger.LogWarning(exception, "What the user can change of the system could not be read.");

            return description;
        }
    }

    private SystemDescription Describe(string? gpuName, string? gpuDriver)
    {
        lock (_gate)
        {
            var gpu = OverlayBinding.GpuOf(_sensors, gpuName);

            return _known.With(new SystemDescription
            {
                Processor = OverlayBinding.CpuName(_sensors),
                GraphicsCard = gpu?.Name ?? gpuName,
                GraphicsDriver = gpuDriver ?? gpu?.Driver,
            });
        }
    }

    private Task EnsureAsync()
    {
        lock (_gate)
        {
            if (_reading is null || (_reading.IsCompleted && LeftOpen() && _time.GetElapsedTime(_finished) >= RetryAfter))
            {
                _reading = Task.Run(ReadAsync);
            }

            return _reading;
        }
    }

    /// <summary>Whether something every PC has is missing. Under the lock.</summary>
    private bool LeftOpen() =>
        (_provider is not null && (_known.Memory is null || _known.Mainboard is null || _known.OperatingSystem is null))
        || (_sensorsOf is not null && _sensors.Count == 0);

    private async Task ReadAsync()
    {
        await Task.WhenAll(ReadSystemAsync(), ReadSensorsAsync());

        lock (_gate)
        {
            _finished = _time.GetTimestamp();
        }
    }

    private async Task ReadSystemAsync()
    {
        if (_provider is null)
        {
            return;
        }

        try
        {
            await foreach (var part in _provider.ReadAsync())
            {
                lock (_gate)
                {
                    _known = _known.With(part);
                }
            }
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            _logger.LogWarning(exception, "The system information could not be read.");
        }
    }

    private async Task ReadSensorsAsync()
    {
        if (_sensorsOf is null)
        {
            return;
        }

        try
        {
            var sensors = await _sensorsOf(CancellationToken.None);

            lock (_gate)
            {
                _sensors = sensors;
            }
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            _logger.LogWarning(exception, "The names of the processor and the graphics card could not be read.");
        }
    }
}
