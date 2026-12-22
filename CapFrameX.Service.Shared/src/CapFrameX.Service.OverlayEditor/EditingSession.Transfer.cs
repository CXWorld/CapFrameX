using System.Globalization;
using CapFrameX.OSD.Controls;
using CapFrameX.Service.Application.Overlay;
using CapFrameX.Service.Contracts.Overlay;
using CapFrameX.Service.Contracts.Telemetry;
using CapFrameX.Service.Core.Platform;

namespace CapFrameX.Service.OverlayEditor;

// A design that was made on another PC. 1.x fits it in OverlayDesignImportMapper; whose reading stands for whose is in
// OverlayTransfer, and here is what that does to the tiles.
internal sealed partial class EditingSession
{
    /// <summary>Has a design read this PC instead of the one it was made on. One that names no PC stays as it is.</summary>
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

            if (tile.Kind == "group" && Generalize(tile, transfer) is { } reason)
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
            Missing(tiles, problems, hardware)));
    }

    /// <summary>
    /// Has a group read the cores of any processor instead of those of the one it was made on. Which of them it shows and what
    /// they are called stays, and so does their number, except for a type of core it hides beside the one it shows. How many it
    /// has here is settled where the design is shown (<see cref="LayOut(string, IReadOnlyList{SensorDescriptor})"/>).
    /// </summary>
    /// <returns>Why it cannot.</returns>
    private static OverlayTransferProblem? Generalize(OsdDesignTile tile, OverlayTransfer transfer)
    {
        var members = MembersOf(tile).ToArray();

        if (IsRole(tile.GroupKey) || members.All(member => !member.IsEnabled || transfer.IsHere(member.Key)))
        {
            return null;
        }

        if (transfer.Group([.. members.Select(member => new OverlayTransferMember(member.Key, OsdSourceGroup.NormalizeCoreType(member.CoreType), member.IsEnabled))]) is not { } role)
        {
            return OverlayTransferProblem.NoReading;
        }

        tile.Key = tile.GroupKey = role.Key;
        tile.GroupMembers = [.. role.Members.Select(index => members[index])];

        for (var index = 0; index < tile.GroupMembers.Count; index++)
        {
            tile.GroupMembers[index].Key = string.Create(CultureInfo.InvariantCulture, $"{role.Key}/{index + 1}");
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
            targetGpu: null,
            hardware.Game).UnboundKeys.ToHashSet(StringComparer.Ordinal);
        var missing = new List<OverlayImportMissingDto>();

        foreach (var tile in all)
        {
            foreach (var (_, key) in ReadingsOf(tile).Where(reading => unbound.Contains(reading.Key)))
            {
                missing.Add(new OverlayImportMissingDto(LabelOf(tile), OverlaySources.NameOf(key), ReasonOf(key, problems.TryGetValue((tile, key), out var problem) ? problem : null, hardware)));
            }

            if (tile.Kind == "group" && EmptyGroup(tile) is { } why)
            {
                missing.Add(new OverlayImportMissingDto(LabelOf(tile), OverlaySources.GroupNameOf(tile.GroupKey ?? string.Empty), why));
            }
        }

        return missing;

        // One that names no processor has the cores of this one when it is shown.
        string? EmptyGroup(OsdDesignTile tile)
        {
            var key = tile.GroupKey ?? string.Empty;

            if (IsRole(key))
            {
                return CoresOf(key, hardware.Sensors).Count > 0 ? null
                    : ReasonOf(key, CoresOf(key.Split('|')[0], hardware.Sensors).Count > 0 ? OverlayTransferProblem.NoCoreType : null, hardware);
            }

            return MembersOf(tile).Any(member => member.IsEnabled && unbound.Contains(member.Key))
                ? ReasonOf(key, problems.TryGetValue((tile, key), out var problem) ? problem : null, hardware)
                : null;
        }
    }

    private static string ReasonOf(string key, OverlayTransferProblem? problem, OverlayHardware hardware) => problem switch
    {
        OverlayTransferProblem.NoDevice => "This PC has no such device.",
        OverlayTransferProblem.SeveralDevices => "Several devices of this PC could be meant.",
        OverlayTransferProblem.NoCoreType => "This processor has no cores of that type.",
        OverlayTransferProblem.UnknownDevice => "The design does not say what device that is.",
        _ => OverlaySources.IsKnown(key, hardware.Game) ? "This PC does not report it." : "This version of CapFrameX does not read it.",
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
