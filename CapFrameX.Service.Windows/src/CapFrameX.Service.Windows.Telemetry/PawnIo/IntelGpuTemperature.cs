using System;

namespace CapFrameX.Service.Monitoring.PawnIo;

/// <summary>
/// Temperature of the graphics integrated into Core Ultra processors, for which the graphics driver
/// reports none (IGCL, Level Zero and D3DKMT alike). The Punit writes it into its PMT telemetry,
/// which <see cref="IntelOobmsm"/> reads.
/// </summary>
/// <remarks>
/// <para>
/// Fields and positions come from <c>github.com/intel/Intel-PMT</c>: GT_MIN and GT_MAX, the lowest
/// and highest graphics temperature in whole degrees Celsius, one signed byte each. The GUID in the
/// chip selects the layout, so a processor with another one gets no sensor instead of a wrong value.
/// </para>
/// <para>
/// While the graphics is powered down, GT_MIN reads 0 and GT_MAX is no graphics temperature: on a
/// Core Ultra X7 358H it then follows the hottest CPU core about 20 degrees below it. Such samples
/// are dropped. Under light load the graphics sleeps between two frames as well, which is why the
/// last reading stays valid for <see cref="HoldTime"/>.
/// </para>
/// </remarks>
internal sealed class IntelGpuTemperature
{
    /// <summary>How long the last reading stands in for samples taken while the graphics sleeps.</summary>
    internal static readonly TimeSpan HoldTime = TimeSpan.FromSeconds(10);

    /// <summary>The telemetry regions with GT_MIN and GT_MAX, and the 64-bit container that holds them.</summary>
    internal static readonly (uint Guid, int Container)[] Layouts =
    {
        (0x03086000, 15), // Panther Lake, checked on a Core Ultra X7 358H
        (0x0308D000, 15), // Wildcat Lake, from Intel's definitions only
        (0x03072005, 16), // Lunar Lake, from Intel's definitions only
    };

    private readonly Func<uint?> _readSample;
    private readonly Action _close;
    private readonly TimeProvider _time;

    private bool _hasReading;
    private float _lastReading;
    private long _lastReadingTimestamp;

    internal IntelGpuTemperature(Func<uint?> readSample, Action close, TimeProvider time)
    {
        _readSample = readSample;
        _close = close;
        _time = time;
    }

    /// <summary>
    /// Opens the telemetry of the running processor; <c>null</c> when it has no graphics temperature
    /// or cannot be read (no administrator rights, no PawnIO driver).
    /// </summary>
    public static IntelGpuTemperature Create()
    {
        var oobmsm = new IntelOobmsm();

        foreach ((uint guid, int container) in Layouts)
        {
            if (!oobmsm.TryFindTelemetryRegion(guid, out uint regionOffset))
                continue;

            int sampleOffset = GetSampleOffset(regionOffset, container);
            return new IntelGpuTemperature(
                () => oobmsm.TryReadBarDword(sampleOffset, out uint sample) ? sample : null,
                oobmsm.Close,
                TimeProvider.System);
        }

        oobmsm.Close();
        return null;
    }

    /// <summary>Byte offset of the dword with GT_MIN and GT_MAX: the upper half of its container.</summary>
    internal static int GetSampleOffset(uint regionOffset, int container) => (int)regionOffset + container * 8 + 4;

    /// <summary>Decodes GT_MAX; <c>false</c> when the graphics was powered down.</summary>
    internal static bool TryDecode(uint sample, out float celsius)
    {
        // Bits 48..55 (GT_MIN) and 56..63 (GT_MAX) of the container. A bus error reads as all ones.
        sbyte min = unchecked((sbyte)(sample >> 16));
        sbyte max = unchecked((sbyte)(sample >> 24));

        celsius = max;
        return min > 0 && max >= min;
    }

    /// <summary>Reads the highest graphics temperature in degrees Celsius.</summary>
    public bool TryRead(out float celsius)
    {
        if (_readSample() is { } sample && TryDecode(sample, out celsius))
        {
            _hasReading = true;
            _lastReading = celsius;
            _lastReadingTimestamp = _time.GetTimestamp();
            return true;
        }

        if (_hasReading && _time.GetElapsedTime(_lastReadingTimestamp) > HoldTime)
            _hasReading = false;

        celsius = _hasReading ? _lastReading : 0;
        return _hasReading;
    }

    /// <summary>Closes the PawnIO module.</summary>
    public void Close() => _close();
}
