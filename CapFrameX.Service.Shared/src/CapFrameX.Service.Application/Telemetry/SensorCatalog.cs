using CapFrameX.Service.Contracts.Capabilities;
using CapFrameX.Service.Contracts.Settings;
using CapFrameX.Service.Contracts.Telemetry;
using CapFrameX.Service.Core.Platform;

namespace CapFrameX.Service.Application.Telemetry;

/// <summary>
/// Turns what a telemetry source offers into what the sensor view lists.
/// </summary>
/// <remarks>
/// Pure, so the grouping and the selection can be tested without hardware: a source hands over a
/// flat list of sensors, the view wants hardware with its sensors under it, and whether a sensor is
/// logged is the default the source names unless the user changed it.
/// </remarks>
public static class SensorCatalog
{
    /// <summary>Whether captures log a sensor.</summary>
    /// <param name="sensor">The sensor.</param>
    /// <param name="logged">The user's changes to the defaults, by sensor id.</param>
    public static bool IsLogged(SensorDescriptor sensor, IReadOnlyDictionary<string, bool> logged)
    {
        ArgumentNullException.ThrowIfNull(sensor);
        ArgumentNullException.ThrowIfNull(logged);

        return logged.TryGetValue(sensor.Id, out var chosen) ? chosen : sensor.LoggedByDefault;
    }

    /// <summary>Describes the catalogue.</summary>
    /// <param name="sensors">What the source offers, in its order.</param>
    /// <param name="settings">The user's sensor settings.</param>
    /// <param name="telemetry">Whether sensors can be read at all.</param>
    /// <param name="lowLevel">Whether privileged hardware access works.</param>
    /// <param name="source">What reads the sensors, for the footer.</param>
    public static SensorsResponse Describe(
        IReadOnlyList<SensorDescriptor> sensors,
        SensorSettingsDto settings,
        PlatformAvailability telemetry,
        PlatformAvailability lowLevel,
        string? source)
    {
        ArgumentNullException.ThrowIfNull(sensors);
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(telemetry);
        ArgumentNullException.ThrowIfNull(lowLevel);

        // Hardware in the order of its kind, and within a kind in the order the source found it:
        // the source's order is the machine's (CPU 0 before CPU 1), which no name sort reproduces.
        var devices = new List<(int Rank, int Seen, SensorDescriptor First, List<SensorDto> Sensors)>();
        var byId = new Dictionary<string, int>(StringComparer.Ordinal);

        foreach (var sensor in sensors)
        {
            if (!byId.TryGetValue(sensor.HardwareId, out var index))
            {
                index = devices.Count;
                byId.Add(sensor.HardwareId, index);
                devices.Add((Rank(sensor.HardwareKind), index, sensor, []));
            }

            devices[index].Sensors.Add(Describe(sensor, settings.Logged));
        }

        return new SensorsResponse(
            Access(telemetry),
            Access(lowLevel),
            source,
            settings.PollingIntervalMs,
            [.. devices
                .OrderBy(device => device.Rank)
                .ThenBy(device => device.Seen)
                .Select(device => new SensorDeviceDto(
                    device.First.HardwareId,
                    device.First.HardwareName,
                    Kind(device.First.HardwareKind),
                    device.Sensors))]);
    }

    /// <summary>One sensor as the view lists it.</summary>
    /// <param name="sensor">The sensor.</param>
    /// <param name="logged">The user's changes to the defaults.</param>
    public static SensorDto Describe(SensorDescriptor sensor, IReadOnlyDictionary<string, bool> logged)
    {
        ArgumentNullException.ThrowIfNull(sensor);

        return new SensorDto(
            sensor.Id,
            sensor.Name,
            sensor.Type,
            sensor.Unit,
            sensor.MetricKey,
            IsLogged(sensor, logged),
            sensor.LoggedByDefault,
            sensor.Topology?.CoreType,
            sensor.Topology?.Core,
            sensor.Topology?.Thread);
    }

    /// <summary>The access as the contract spells it.</summary>
    /// <param name="availability">What the port reported.</param>
    public static SensorAccessDto Access(PlatformAvailability availability)
    {
        ArgumentNullException.ThrowIfNull(availability);

        return availability.IsAvailable
            ? new SensorAccessDto(CapabilityStates.Available)
            : new SensorAccessDto(CapabilityStates.Unavailable, availability.Reason);
    }

    private static string Kind(string kind) =>
        SensorHardwareKinds.Order.Contains(kind, StringComparer.Ordinal) ? kind : SensorHardwareKinds.Other;

    private static int Rank(string kind)
    {
        var known = Kind(kind);

        for (var rank = 0; rank < SensorHardwareKinds.Order.Count; rank++)
        {
            if (string.Equals(SensorHardwareKinds.Order[rank], known, StringComparison.Ordinal))
            {
                return rank;
            }
        }

        return int.MaxValue;
    }
}
