using CapFrameX.Service.Contracts.Telemetry;
using CapFrameX.Service.Core.Platform;

namespace CapFrameX.Service.Application.Overlay;

/// <summary>Why nothing here stands for a reading of another PC.</summary>
public enum OverlayTransferProblem
{
    /// <summary>This PC has no such device: no graphics card of that maker, for example.</summary>
    NoDevice,

    /// <summary>It has several that could be meant.</summary>
    SeveralDevices,

    /// <summary>Its processor has no cores of that type.</summary>
    NoCoreType,

    /// <summary>The device that stands for the other one does not report it.</summary>
    NoReading,

    /// <summary>The design does not say what the device is.</summary>
    UnknownDevice,
}

/// <summary>A device of another PC that a design reads.</summary>
/// <param name="Name">Its name.</param>
/// <param name="Kind">One of <see cref="SensorHardwareKinds"/>.</param>
/// <param name="Vendor">Its maker, where it is a processor or a graphics card whose name says so.</param>
/// <param name="Target">The device here that stands for it; <c>null</c> without one.</param>
/// <param name="Problem">Why there is none.</param>
/// <param name="ByMeaning">
/// Whether some of its readings are written by their meaning: its load, its temperature. They are then those of the graphics
/// card the game runs on, or of the processor, whoever made it.
/// </param>
/// <param name="ByName">Whether some are written as sensors of the target.</param>
public sealed record OverlayTransferDevice(string Name, string Kind, string? Vendor, string? Target, OverlayTransferProblem? Problem, bool ByMeaning, bool ByName);

/// <summary>A reading of a group of CPU cores, as a design holds it.</summary>
/// <param name="Key">Its key.</param>
/// <param name="CoreType">The type of its core, where the design says it.</param>
/// <param name="Shown">Whether the group shows it.</param>
public readonly record struct OverlayTransferMember(string Key, string? CoreType, bool Shown);

/// <summary>What a group of another PC's cores becomes.</summary>
/// <param name="Key">The group that stands for it on every PC: <c>role:cpu-loads|P</c>; <c>null</c> where there is none here.</param>
/// <param name="HiddenTypes">The types of core of it that the design does not show.</param>
/// <param name="Problem">Why there is none.</param>
public sealed record OverlayTransferGroup(string? Key, IReadOnlyList<string> HiddenTypes, OverlayTransferProblem? Problem);

/// <summary>
/// Finds out what here stands for the readings of the PC a design was made on. CapFrameX 1.x saves the sensors of that PC
/// by their names, so on any other one such a design would stay empty.
/// </summary>
/// <remarks>
/// <para>
/// The rules are those of 1.x's import (<c>OverlayDesignImportMapper</c>): a device stands for one of the same model, else a
/// graphics card for one of the same maker and a processor for one of the same maker, and of several the one that reports
/// most of what the design reads, if one does. A sensor is the one of the same name there, else the one of the same meaning.
/// A group of CPU cores shows cores of the same type, however many this processor has.
/// </para>
/// <para>
/// 1.x then writes the sensors of this PC into the design. Here a reading that has a meaning is written by it ("gpuLoad"),
/// as everywhere in 2.0: the design then fits this PC, the next one, and this one with another graphics card. Which is also
/// why such a reading needs no device of the same maker. Both hold only where the design reads one device of the kind: the two
/// graphics cards of a PC stay two.
/// </para>
/// </remarks>
public sealed class OverlayTransfer
{
    /// <summary>A model here: one device, or several alike.</summary>
    private sealed record Device(string Name, string Kind, string? Vendor, IReadOnlyList<SensorDescriptor> Sensors)
    {
        /// <summary>The sensor of a name; <c>null</c> also for a name the device has twice, which says nothing.</summary>
        public SensorDescriptor? Find(string type, string sensor)
        {
            var named = Sensors.Where(candidate => candidate.Name == sensor && string.Equals(candidate.Type, type, StringComparison.OrdinalIgnoreCase)).Take(2).ToArray();

            return named.Length == 1 ? named[0] : null;
        }
    }

    private sealed class Origin(string name)
    {
        public string Name { get; } = name;

        public string? KnownKind { get; set; }

        public HashSet<(string Type, string Sensor)> Readings { get; } = [];

        public string Kind { get; set; } = SensorHardwareKinds.Other;

        public string? Vendor { get; set; }

        public Device? Target { get; set; }

        public OverlayTransferProblem? Problem { get; set; }

        public bool ByMeaning { get; set; }

        public bool ByName { get; set; }
    }

    private readonly IReadOnlyList<SensorDescriptor> _sensors;
    private readonly Device[] _devices;
    private readonly Dictionary<string, Origin> _origins = new(StringComparer.Ordinal);

    // Devices this PC has and the design reads, by name with their kind: with another one of the kind they are two.
    private readonly Dictionary<string, string> _own = new(StringComparer.Ordinal);

    /// <summary>Looks at what a design reads.</summary>
    /// <param name="sensors">The sensors of this PC.</param>
    /// <param name="keys">Every key of the design, those in its groups too.</param>
    /// <param name="groupKeys">The keys of its groups, which 1.x begins with the device.</param>
    public OverlayTransfer(IReadOnlyList<SensorDescriptor> sensors, IEnumerable<string> keys, IEnumerable<string?> groupKeys)
    {
        ArgumentNullException.ThrowIfNull(sensors);
        ArgumentNullException.ThrowIfNull(keys);
        ArgumentNullException.ThrowIfNull(groupKeys);

        _sensors = sensors;
        _devices =
        [
            .. sensors.GroupBy(sensor => (sensor.HardwareName, sensor.HardwareKind)).Select(model => new Device(
                model.Key.HardwareName,
                model.Key.HardwareKind,
                DesignHardware.VendorOf(model.Key.HardwareKind, model.Key.HardwareName),
                [.. model.Where(sensor => sensor.HardwareId == model.First().HardwareId)])),
        ];

        foreach (var key in keys)
        {
            if (Here(key) is { } known)
            {
                _own[known.HardwareName] = known.HardwareKind;
            }
            else if (SavedOverlayKeys.TryReadSensor(key, out var names, out _) && names is not null && DesignHardware.TryRead(names, out var device, out var type, out var sensor))
            {
                if (!_origins.TryGetValue(device, out var origin))
                {
                    _origins[device] = origin = new Origin(device);
                }

                origin.Readings.Add((type, sensor));
            }
        }

        foreach (var key in groupKeys)
        {
            if (DesignHardware.TryReadDevice(key, out var kind, out var device) && _origins.TryGetValue(device, out var origin))
            {
                origin.KnownKind ??= kind;
            }
        }

        foreach (var origin in _origins.Values)
        {
            Resolve(origin);
        }
    }

    /// <summary>The devices of another PC the design reads. Ask after the readings: how they are written is known then.</summary>
    public IReadOnlyList<OverlayTransferDevice> Devices =>
        [.. _origins.Values.Select(origin => new OverlayTransferDevice(origin.Name, origin.Kind, origin.Vendor, origin.Target?.Name, origin.Problem, origin.ByMeaning, origin.ByName))];

    /// <summary>Whether a key needs nothing done: it names no sensor of a PC, or one this PC has.</summary>
    /// <param name="key">The key of a design.</param>
    public bool IsHere(string key) => !SavedOverlayKeys.TryReadSensor(key, out _, out _) || Here(key) is not null;

    /// <summary>The sensor of this PC a key names; <c>null</c> also for a key that names none.</summary>
    private SensorDescriptor? Here(string key) =>
        SavedOverlayKeys.TryReadSensor(key, out var names, out var id) ? OverlayBinding.FindSaved(names, id, _sensors, gpuId: null) : null;

    /// <summary>What stands here for a sensor of another PC.</summary>
    /// <param name="key">The key of a design.</param>
    /// <param name="problem">Why nothing does.</param>
    /// <returns>The key to write; <c>null</c> where the old one stays.</returns>
    public string? Reading(string key, out OverlayTransferProblem? problem)
    {
        problem = null;

        if (IsHere(key))
        {
            return key;
        }

        if (!SavedOverlayKeys.TryReadSensor(key, out var names, out _) || names is null || !DesignHardware.TryRead(names, out var device, out var type, out var sensor))
        {
            problem = OverlayTransferProblem.UnknownDevice;
            return null;
        }

        var origin = _origins[device];
        var meaning = OverlayBinding.MeaningOf(origin.Kind, type, sensor);
        var alone = _origins.Values.All(other => other == origin || other.Kind != origin.Kind) && _own.All(own => own.Key == origin.Name || own.Value != origin.Kind);

        if (origin.Target is { } target && (target.Find(type, sensor) ?? (meaning is null ? null : OverlayBinding.Read(meaning, target.Sensors))) is { } found)
        {
            if (alone && meaning is not null && OverlayBinding.Read(meaning, target.Sensors)?.Id == found.Id)
            {
                origin.ByMeaning = true;
                return meaning;
            }

            origin.ByName = true;
            return SavedOverlayKeys.SensorKey($"{target.Name}/{found.Type.ToLowerInvariant()}/{found.Name}");
        }

        if (alone && meaning is not null && _devices.Any(here => here.Kind == origin.Kind && OverlayBinding.Read(meaning, here.Sensors) is not null))
        {
            origin.ByMeaning = true;
            return meaning;
        }

        problem = origin.Target is null ? origin.Problem
            : OverlayBinding.CoreFamilyOf(type, sensor) is { } core && !TypesOf(core.Family).Contains(core.Core.CoreType) ? OverlayTransferProblem.NoCoreType
            : OverlayTransferProblem.NoReading;

        return null;
    }

    /// <summary>What a group of another PC's cores becomes here.</summary>
    /// <param name="groupKey">Its key in the design.</param>
    /// <param name="members">Its readings there.</param>
    public OverlayTransferGroup Group(string? groupKey, IReadOnlyList<OverlayTransferMember> members)
    {
        ArgumentNullException.ThrowIfNull(members);

        var readings = members
            .Select(member => SavedOverlayKeys.TryReadSensor(member.Key, out var names, out _) && names is not null
                && DesignHardware.TryRead(names, out _, out var type, out var sensor) && OverlayBinding.CoreFamilyOf(type, sensor) is { } core
                    ? (core.Family, Type: member.CoreType ?? core.Core.CoreType, member.Shown)
                    : (Family: null, Type: string.Empty, member.Shown))
            .ToArray();

        // 1.x makes a group of other readings too, of which 2.0 has none.
        if (readings.Select(reading => reading.Family).Distinct().ToArray() is not [{ } family])
        {
            return new OverlayTransferGroup(null, [], OverlayTransferProblem.NoReading);
        }

        var here = TypesOf(family);
        var shown = readings.Where(reading => reading.Shown).Select(reading => reading.Type).Distinct().ToArray();

        if (here.Count == 0)
        {
            return new OverlayTransferGroup(null, [], _devices.Any(device => device.Kind == SensorHardwareKinds.Cpu) ? OverlayTransferProblem.NoReading : OverlayTransferProblem.NoDevice);
        }

        if (shown.All(here.Contains))
        {
            return shown is [{ Length: > 0 } single]
                ? new OverlayTransferGroup($"role:{family}|{single}", [], null)
                : new OverlayTransferGroup($"role:{family}", [.. here.Where(type => !shown.Contains(type))], null);
        }

        // A group of every core of that processor is one of every core of this one, whatever types there are. One of a single
        // type is not: it may show the P-cores of a processor that has others.
        return shown is [""] or [_, _, ..] && !OverlayBinding.CoreTypes.Contains(groupKey?.Split('|')[^1]) && readings.All(reading => shown.Contains(reading.Type))
            ? new OverlayTransferGroup($"role:{family}", [], null)
            : new OverlayTransferGroup(null, [], OverlayTransferProblem.NoCoreType);
    }

    private HashSet<string> TypesOf(string family) =>
        OverlayBinding.CoresOf(family, _sensors).Select(reading => reading.Core.CoreType ?? string.Empty).ToHashSet(StringComparer.Ordinal);

    private void Resolve(Origin origin)
    {
        var same = _devices.FirstOrDefault(device => device.Name == origin.Name);

        origin.Kind = same?.Kind ?? origin.KnownKind ?? DesignHardware.KindOf(origin.Name, [.. origin.Readings.Select(reading => reading.Sensor)]);
        origin.Vendor = DesignHardware.VendorOf(origin.Kind, origin.Name);

        if (same is not null)
        {
            origin.Target = same;
            return;
        }

        // Every PC has its memory, which LibreHardwareMonitor, its versions and Linux call differently.
        if (origin.Kind == SensorHardwareKinds.Memory && origin.Name.EndsWith("Memory", StringComparison.Ordinal)
            && _devices.FirstOrDefault(device => device.Kind == origin.Kind && OverlayBinding.Read("ramUsed", device.Sensors) is not null) is { } memory)
        {
            origin.Target = memory;
            return;
        }

        // Drives and whatever else there is: another one is not the same thing.
        if (origin.Kind is not (SensorHardwareKinds.Cpu or SensorHardwareKinds.Gpu))
        {
            origin.Problem = OverlayTransferProblem.NoDevice;
            return;
        }

        if (origin.Vendor is null)
        {
            origin.Problem = OverlayTransferProblem.UnknownDevice;
            return;
        }

        var candidates = _devices
            .Where(device => device.Kind == origin.Kind && device.Vendor == origin.Vendor)
            .Select(device => (Device: device, Readings: origin.Readings.Count(reading => device.Find(reading.Type, reading.Sensor) is not null)))
            .OrderByDescending(candidate => candidate.Readings)
            .ToArray();

        (origin.Target, origin.Problem) = candidates switch
        {
            [] => (null, OverlayTransferProblem.NoDevice),
            [var only] => (only.Device, null),
            [var first, var second, ..] when first.Readings > second.Readings => (first.Device, null),
            _ => ((Device?)null, (OverlayTransferProblem?)OverlayTransferProblem.SeveralDevices),
        };
    }
}
