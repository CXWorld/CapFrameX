using CapFrameX.OSD.Controls;
using CapFrameX.Service.Application.Overlay;
using CapFrameX.Service.Contracts.Overlay;
using CapFrameX.Service.Contracts.Telemetry;

namespace CapFrameX.Service.OverlayEditor;

// A design that was made on another PC. 1.x fits it in OverlayDesignImportMapper; whose reading stands for whose is in
// OverlayTransfer, and here is what that does to the tiles.
internal sealed partial class EditingSession
{
    /// <summary>Fits a design to the hardware of this PC.</summary>
    /// <param name="json">The design.</param>
    /// <param name="hardware">The hardware.</param>
    /// <exception cref="EditRefusedException">1.x's designer would not open the design.</exception>
    public static OverlayFit Fit(string json, OverlayHardware hardware)
    {
        try
        {
            return Fit(OsdDesignDocument.FromJson(json), json, hardware);
        }
        catch (Exception exception) when (IsRefusal(exception))
        {
            throw new EditRefusedException(MessageOf(exception));
        }
    }

    private static OverlayFit Fit(OsdDesignDocument document, string json, OverlayHardware hardware)
    {
        var before = Write(document);
        var tiles = document.EnumerateTiles().ToArray();
        var transfer = new OverlayTransfer(
            hardware.Sensors,
            tiles.SelectMany(tile => ReadingsOf(tile).Select(reading => reading.Key).Concat(MembersOf(tile).Select(member => member.Key))),
            tiles.Select(tile => tile.Kind == "group" ? tile.GroupKey : null));
        var groups = Build(hardware.Groups);
        var resized = new List<OverlayImportGroupDto>();
        var problems = new Dictionary<(OsdDesignTile Tile, string Key), OverlayTransferProblem>();

        foreach (var tile in tiles)
        {
            foreach (var (field, key) in ReadingsOf(tile).ToArray())
            {
                if (transfer.Reading(key, out var problem) is not { } found)
                {
                    problems[(tile, key)] = problem!.Value;
                }
                else if (field == "key")
                {
                    tile.Key = found;
                }
                else
                {
                    tile.SecondaryKey = found;
                }
            }

            if (tile.Kind == "group" && Refit(document, tile, transfer, groups, resized) is { } reason)
            {
                problems[(tile, tile.GroupKey ?? string.Empty)] = reason;
            }
        }

        var fitted = Write(document);
        var changed = fitted != before;

        return new OverlayFit(changed ? fitted : json, new OverlayImportDto(
            document.Name,
            changed,
            [.. transfer.Devices.Select(device => Describe(device, hardware))],
            resized,
            Missing(tiles, problems, hardware)));
    }

    /// <summary>Gives a group the cores of this processor.</summary>
    /// <returns>Why it cannot have them.</returns>
    private static OverlayTransferProblem? Refit(
        OsdDesignDocument document,
        OsdDesignTile tile,
        OverlayTransfer transfer,
        IReadOnlyList<OsdSourceGroup> groups,
        List<OverlayImportGroupDto> resized)
    {
        var members = MembersOf(tile).ToArray();
        var before = members.Length;
        var byRole = tile.GroupKey?.StartsWith("role:", StringComparison.Ordinal) == true;
        var target = byRole
            ? new OverlayTransferGroup(tile.GroupKey, [], null)
            : members.All(member => !member.IsEnabled || transfer.IsHere(member.Key))
                ? null
                : transfer.Group(tile.GroupKey, [.. members.Select(member => new OverlayTransferMember(member.Key, OsdSourceGroup.NormalizeCoreType(member.CoreType), member.IsEnabled))]);

        if (target is null)
        {
            return null;
        }

        if (target.Key is null)
        {
            return target.Problem;
        }

        if (groups.FirstOrDefault(group => group.Key == target.Key) is not { } group)
        {
            // What is missing is said with the readings; a group of one reading is none.
            return byRole ? null : OverlayTransferProblem.NoReading;
        }

        // A group that every PC knows is only too long or too short.
        if (byRole && members.Select(member => member.Key).ToHashSet(StringComparer.Ordinal).SetEquals(group.Sources.Select(source => source.Key)))
        {
            return null;
        }

        try
        {
            document.ReplaceGroupReadings(tile, group);
        }
        catch (FormatException)
        {
            // More readings than the design has room for. It stays as it came.
            return OverlayTransferProblem.NoReading;
        }

        // What the user did to a reading stays with the reading of that name, or of that place in the group.
        var known = members.GroupBy(member => byRole ? member.Key : SensorOf(member.Key), StringComparer.Ordinal).ToDictionary(named => named.Key, named => named.First(), StringComparer.Ordinal);
        var numbered = members.Where(member => member.IsEnabled).All(member => int.TryParse(member.Label, out _));

        foreach (var member in tile.GroupMembers)
        {
            if (target.HiddenTypes.Contains(OsdSourceGroup.NormalizeCoreType(member.CoreType) ?? string.Empty))
            {
                member.IsEnabled = false;
            }
            else if (known.TryGetValue(byRole ? member.Key : member.SourceName ?? string.Empty, out var old))
            {
                member.IsEnabled = old.IsEnabled;

                if (!byRole && !numbered)
                {
                    member.Label = old.Label;
                }
            }
        }

        if (!tile.GroupMembers.Any(member => member.IsEnabled))
        {
            tile.GroupMembers[0].IsEnabled = true;
        }

        document.EnsureGroupFits(tile);

        if (tile.GroupMembers.Count != before)
        {
            resized.Add(new OverlayImportGroupDto(LabelOf(tile), OverlaySources.GroupNameOf(tile.GroupKey), before, tile.GroupMembers.Count));
        }

        return null;
    }

    /// <summary>The keys of a tile that name one reading each.</summary>
    private static IEnumerable<(string Field, string Key)> ReadingsOf(OsdDesignTile tile)
    {
        if (tile.Kind is not ("metric" or "bar" or "gauge"))
        {
            yield break;
        }

        if (!string.IsNullOrEmpty(tile.Key))
        {
            yield return ("key", tile.Key);
        }

        if (!string.IsNullOrEmpty(tile.SecondaryKey))
        {
            yield return ("secondaryKey", tile.SecondaryKey);
        }
    }

    private static IEnumerable<OsdGroupMember> MembersOf(OsdDesignTile tile) => tile.Kind == "group" ? tile.GroupMembers?.Where(member => member is not null) ?? [] : [];

    /// <summary>What the tile is called; nothing where it only keeps the room of a label.</summary>
    private static string LabelOf(OsdDesignTile tile) => tile.Label?.Trim() ?? string.Empty;

    /// <summary>The name of the sensor in a key, without its device.</summary>
    private static string SensorOf(string key) => OverlaySources.NameOf(key);

    /// <summary>What nothing here reads, a group as one.</summary>
    private static List<OverlayImportMissingDto> Missing(
        IEnumerable<OsdDesignTile> tiles,
        IReadOnlyDictionary<(OsdDesignTile Tile, string Key), OverlayTransferProblem> problems,
        OverlayHardware hardware)
    {
        var all = tiles.ToArray();
        var unbound = OverlayBinding.Create(
            all.SelectMany(tile => ReadingsOf(tile).Select(reading => reading.Key).Concat(MembersOf(tile).Where(member => member.IsEnabled).Select(member => member.Key))).Distinct(StringComparer.Ordinal),
            hardware.Sensors,
            hardware.Frames,
            targetGpu: null).UnboundKeys.ToHashSet(StringComparer.Ordinal);
        var missing = new List<OverlayImportMissingDto>();

        foreach (var tile in all)
        {
            foreach (var (_, key) in ReadingsOf(tile).Where(reading => unbound.Contains(reading.Key)))
            {
                missing.Add(new OverlayImportMissingDto(LabelOf(tile), OverlaySources.NameOf(key), ReasonOf(key, problems.TryGetValue((tile, key), out var problem) ? problem : null)));
            }

            if (MembersOf(tile).Any(member => member.IsEnabled && unbound.Contains(member.Key)))
            {
                var key = tile.GroupKey ?? string.Empty;

                missing.Add(new OverlayImportMissingDto(LabelOf(tile), OverlaySources.GroupNameOf(key), problems.TryGetValue((tile, key), out var problem)
                    ? ReasonOf(key, problem)
                    : ReasonOf(key, hardware.Groups.Any(group => group.Key == key.Split('|')[0]) ? OverlayTransferProblem.NoCoreType : null)));
            }
        }

        return missing;
    }

    private static string ReasonOf(string key, OverlayTransferProblem? problem) => problem switch
    {
        OverlayTransferProblem.NoDevice => "This PC has no such device.",
        OverlayTransferProblem.SeveralDevices => "Several devices of this PC could be meant.",
        OverlayTransferProblem.NoCoreType => "This processor has no cores of that type.",
        OverlayTransferProblem.UnknownDevice => "The design does not say what device that is.",
        _ => OverlaySources.IsKnown(key) ? "This PC does not report it." : "This version of CapFrameX does not read it.",
    };

    private static OverlayImportDeviceDto Describe(OverlayTransferDevice device, OverlayHardware hardware)
    {
        // What is written by its meaning is of this PC's one device of the kind, or of the card the game runs on.
        var here = hardware.Sensors.Where(sensor => sensor.HardwareKind == device.Kind).Select(sensor => sensor.HardwareName).Distinct(StringComparer.Ordinal).ToArray();

        if (device is { ByMeaning: true, Kind: SensorHardwareKinds.Gpu } && here.Length > 1)
        {
            return new OverlayImportDeviceDto(device.Name, device.ByName ? $"the graphics card the game runs on, and {device.Target}" : "the graphics card the game runs on", null);
        }

        if ((device.Target ?? (device.ByMeaning ? here[0] : null)) is { } target)
        {
            return new OverlayImportDeviceDto(device.Name, target, null);
        }

        var kind = device.Kind switch
        {
            SensorHardwareKinds.Gpu => "graphics card",
            SensorHardwareKinds.Cpu => "processor",
            _ => null,
        };

        return new OverlayImportDeviceDto(device.Name, null, device.Problem switch
        {
            OverlayTransferProblem.SeveralDevices => $"This PC has several {kind}s of {device.Vendor} that could be meant.",
            OverlayTransferProblem.UnknownDevice => "Its name does not say what it is.",
            _ when kind is not null => $"This PC has no {kind} of {device.Vendor}.",
            _ => "This PC does not have it.",
        });
    }
}
