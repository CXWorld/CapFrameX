using System.Globalization;
using System.Text.Json;
using CapFrameX.OSD.Controls;
using CapFrameX.Service.Application.Overlay;
using CapFrameX.Service.Contracts.Overlay;

namespace CapFrameX.Service.OverlayEditor;

// Tiles that show a reading for every core: the group's part of 1.x's inspector, and "Choose members" below it
// (OsdEditorState.GroupBars.cs and .GroupMembers.cs, the handlers of both in OsdEditorControl.Interactions.cs).
internal sealed partial class EditingSession
{
    /// <summary>The longest label of a reading, as in 1.x.</summary>
    private const int MemberLabelLength = 120;

    /// <summary>The fields that bring the rest of the group along.</summary>
    private static readonly string[] GroupFields =
        ["groupKey", "groupDisplay", "groupBarOrientation", "groupBarWidth", "groupBarHeight", "groupRows", "groupByCoreType", "groupShowValues", "groupWindowSeconds"];

    private static IEnumerable<string> EditableOfGroup(OsdDesignTile tile)
    {
        yield return "groupKey";
        yield return "groupDisplay";

        switch (tile.GroupDisplay)
        {
            case "bar":
                foreach (var name in (string[])["groupBarOrientation", "groupBarWidth", "groupBarHeight", "groupRows", "groupShowValues"])
                {
                    yield return name;
                }

                if (tile.GroupMembers?.Any(member => OsdSourceGroup.NormalizeCoreType(member?.CoreType) is not null) == true)
                {
                    yield return "groupByCoreType";
                }

                break;

            case "heatmap":
                yield return "groupWindowSeconds";

                // Its cells have no labels.
                yield break;

            default:
                yield return "groupColumns";
                break;
        }

        yield return "groupShowLabels";
    }

    private OverlayEditorGroupDto DescribeGroup(OsdDesignTile tile) => new(
        new OverlayEditorReadingDto(tile.GroupKey ?? string.Empty, OverlaySources.GroupNameOf(tile.GroupKey ?? string.Empty)),
        [.. (tile.GroupMembers ?? []).Select(member => new OverlayEditorGroupMemberDto(member.Key, NameOf(member), member.Label ?? string.Empty, member.IsEnabled))],
        tile.GroupDisplay == "bar" ? DescribeBars(tile) : null,
        (Document.IsCanvas || Document.GetParent(tile) is not null) && !tile.HasExplicitGroupBarLayout);

    private OverlayEditorGroupBarsDto DescribeBars(OsdDesignTile tile)
    {
        var layout = Document.GetGroupBarLayout(tile);

        return new OverlayEditorGroupBarsDto(
            tile.GroupBarWidth ?? layout.EffectiveWidth,
            layout.EffectiveWidth,
            layout.TrackHeight,
            layout.Columns,
            layout.Rows,
            [.. Document.GetGroupBarRowChoices(tile)]);
    }

    /// <summary>The sensor a design of 1.x names. One by its place in the group has only a stand-in for a name there.</summary>
    private static string NameOf(OsdGroupMember member) =>
        member.Key.StartsWith("role:", StringComparison.Ordinal) || string.IsNullOrWhiteSpace(member.SourceName) ? OverlaySources.NameOf(member.Key) : member.SourceName;

    private void SetGroupField(OsdDesignTile tile, string name, JsonElement value)
    {
        switch (name)
        {
            case "groupKey":
                SetReadings(tile, Text(name, value));
                break;

            case "groupDisplay":
                tile.GroupDisplay = Text(name, value) is var display && _state.GroupDisplays.Contains(display)
                    ? display
                    : throw new EditRefusedException($"A group cannot be shown as '{display}'.");
                break;

            case "groupBarOrientation":
                _state.SelectedGroupBarOrientation = value.ValueKind != JsonValueKind.Null && Text(name, value) == "vertical" ? "Vertical" : "Horizontal";
                break;

            case "groupBarWidth":
                _state.SelectedGroupBarWidth = Number(name, value);
                break;

            case "groupBarHeight":
                _state.SelectedGroupBarHeight = Number(name, value);
                break;

            case "groupRows":
                var rows = Whole(name, value);

                if (!_state.GroupRowChoices.Contains(rows))
                {
                    throw new EditRefusedException(OsdLocalization.T("Editor_233"));
                }

                _state.SelectedGroupRows = rows;
                break;

            case "groupByCoreType":
                _state.SelectedGroupByCoreType = Flag(name, value);
                break;

            case "groupShowValues":
                _state.SelectedGroupShowValues = value.ValueKind == JsonValueKind.Null || Flag(name, value);
                break;

            case "groupWindowSeconds":
                _state.SelectedGroupWindowSeconds = Number(name, value);
                break;
        }
    }

    private void SetReadings(OsdDesignTile tile, string key)
    {
        var group = Grouped(key);

        _state.SelectedGroupReadings = new OsdGroupReadings(group, null, group.Sources.Count);

        if (tile.GroupKey != key)
        {
            // The state keeps the group as it was and only says why.
            throw new EditRefusedException(_state.Status);
        }
    }

    private OsdDesignTile EnterGroup(OverlayEditOperation operation) =>
        Free(Enter(operation.Path)) is { Kind: "group", GroupMembers: not null } tile ? tile : throw new EditRefusedException("This tile is no group of readings.");

    private void UpdateMembers(OverlayEditOperation operation)
    {
        var members = EnterGroup(operation).GroupMembers;

        foreach (var change in operation.Members ?? throw new EditRefusedException("The operation names no reading of the group."))
        {
            var member = members.ElementAtOrDefault(change.Index)
                ?? throw new EditRefusedException(string.Create(CultureInfo.InvariantCulture, $"The group has no reading {change.Index + 1}."));

            if (change.Shown is { } shown)
            {
                if (!shown && member.IsEnabled && members.Count(other => other.IsEnabled) <= 1)
                {
                    throw new EditRefusedException(OsdLocalization.T("Editor_251"));
                }

                member.IsEnabled = shown;
            }

            if (change.Label?.Trim() is { } label)
            {
                member.Label = label[..Math.Min(label.Length, MemberLabelLength)];
            }
        }
    }

    private void ShowMembers(OsdDesignTile tile)
    {
        foreach (var member in tile.GroupMembers)
        {
            member.IsEnabled = true;
        }

        Document.EnsureGroupFits(tile);
    }

    private void RefreshMembers(OsdDesignTile tile)
    {
        var group = _groups.FirstOrDefault(group => group.Key == tile.GroupKey) ?? throw new EditRefusedException(
            tile.GroupKey?.StartsWith("role:", StringComparison.Ordinal) == true
                ? OsdLocalization.T("Editor_GroupReadingsEmpty")
                : "This group names the sensors of one PC. Choose its readings here, and it fits any.");
        var missing = group.Sources.Where(source => tile.GroupMembers.All(member => member.Key != source.Key)).Select(OsdSourceGroup.CreateMember).ToArray();

        if (tile.GroupMembers.Count + missing.Length > 128)
        {
            throw new EditRefusedException(OsdLocalization.T("Editor_255"));
        }

        var members = tile.GroupMembers.Concat(missing).ToArray();
        var places = group.Sources.Select((source, place) => (source, place)).ToDictionary(entry => entry.source.Key, StringComparer.Ordinal);

        foreach (var member in tile.GroupMembers)
        {
            // Which core it is belongs to the processor; its label and whether it is shown to the user.
            if (places.TryGetValue(member.Key, out var known))
            {
                member.CoreType = known.source.CoreType;
                member.CoreIndex = known.source.CoreIndex;
                member.ThreadIndex = known.source.ThreadIndex;
            }
        }

        tile.GroupMembers = [.. members.OrderBy(member => places.TryGetValue(member.Key, out var known) ? known.place : int.MaxValue)];
        Document.EnsureGroupFits(tile);
    }

    private void ResetMemberLabels(OsdDesignTile tile)
    {
        // A sensor that 1.x wrote is known here by the reading alone; which core it is the design says.
        var sensors = tile.GroupMembers
            .Select(member => (member, source: _sources.FirstOrDefault(source => source.Key == OverlaySources.Canonical(member.Key))))
            .Where(entry => entry.source is not null)
            .Select(entry => new OsdTelemetrySource { Key = entry.member.Key, Name = entry.source!.Name, CoreType = entry.member.CoreType });

        Document.ResetGroupMemberLabels(tile, _groups.SelectMany(group => group.Sources).Concat(sensors));
    }

    private void FitGroup(OsdDesignTile tile)
    {
        if (!Document.IsCanvas)
        {
            throw new EditRefusedException("The design arranges its tiles itself. Move one with the pointer first.");
        }

        if (tile.HasExplicitGroupBarLayout)
        {
            throw new EditRefusedException("The bars of this group have a size of their own, and it is as high as they need.");
        }

        Document.FitGroupToContent(tile);
    }
}
