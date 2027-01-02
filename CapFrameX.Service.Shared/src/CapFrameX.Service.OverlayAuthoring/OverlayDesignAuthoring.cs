#nullable enable

using System.Diagnostics;
using System.Text.Json;
using System.Text.RegularExpressions;
using CapFrameX.Contracts.Overlay;
using CapFrameX.OSD.Controls;
using CapFrameX.OSD.Interop;
using CapFrameX.Service.Application.Overlay;
using CapFrameX.Service.Contracts.Overlay;
using CapFrameX.Service.Core.Platform;
using CapFrameX.View.OverlayDesignAuthoring;
using Newtonsoft.Json.Linq;

namespace CapFrameX.Service.OverlayAuthoring;

/// <summary>
/// The user's overlay designs as tile documents: read, made, edited and drawn for a program, by the rules of 1.9's designer.
/// </summary>
/// <remarks>
/// <para>
/// <b>A design stays one by meaning.</b> In 1.9 a key such as <c>gpuTemp</c> becomes the sensor of the PC at once. Here the readings by meaning are readings of
/// their own, and come first in the list, so a design that uses them fits every PC, as one made in the editor does.
/// </para>
/// <para>
/// <b>An editor that has the design open with unsaved edits keeps it.</b> A change from here is refused then, since saving would have to throw one of the two away.
/// </para>
/// </remarks>
/// <param name="profiles">The user's designs.</param>
/// <param name="overlay">The overlay.</param>
/// <param name="sources">What a tile can read on this PC.</param>
/// <param name="previews">Draws designs.</param>
/// <param name="editor">The editor: its templates, its import, and what is open in it.</param>
/// <param name="renderer">Says where tiles lie.</param>
/// <param name="live">What this PC reads now.</param>
internal sealed partial class OverlayDesignAuthoring(
    OverlayProfiles profiles,
    OverlayCoordinator overlay,
    OverlaySources sources,
    OverlayPreviews previews,
    IOverlayEditor editor,
    IOverlayPreviewRenderer? renderer = null,
    OverlayLiveReadings? live = null) : IOverlayDesignAuthoringService
{
    private static readonly TimeSpan LongestWait = TimeSpan.FromSeconds(4);
    private static readonly TimeSpan Settled = TimeSpan.FromSeconds(1);

    // What 1.9's guide says of that program, and what holds here.
    private static readonly (string Of1, string Here)[] GuideChanges =
    [
        ("""
            (FPS, frame times, temperatures, clocks, loads, ...), charts, text, icons and images. The in-game and
            the hook-free renderer draw tile profiles; RTSS cannot (it always shows the classic row overlay).
            The profile library is shared with the tile editor in CapFrameX (Overlay tab > tile overlay > Open
            designer): everything you save here opens there, and the user can fine-tune it by mouse.
            """, """
            (FPS, frame times, temperatures, clocks, loads, ...), charts, text, icons and images. The profile
            library is shared with the editor in CapFrameX (Overlay): everything you save here opens there, and
            the user can fine-tune it by mouse.
            """),
        ("""
            5. Show it: cfx_activate_tile_profile puts the profile on the OSD. It needs the in-game or the
               hook-free renderer (cfx_set_osd_options renderer=InGame or HookFree). While a profile is active,
               every saved change appears on screen immediately. cfx_deactivate_tile_profile returns to rows.
            """, """
            5. Show it: cfx_activate_tile_profile puts the profile on the OSD. While a profile is active, every
               saved change appears on screen immediately. cfx_deactivate_tile_profile takes it off the screen.
            """),
        ("""
            Where the overlay sits on screen (corner, margins, zoom, scale with resolution) is a global OSD
            option (cfx_set_osd_options anchor/marginX/marginY/zoom), not part of a profile.
            """, """
            Where the overlay sits on screen and how it gets there is a setting for all profiles and not part of
            one: cfx_set_config {"overlay": {"anchor": "topLeft", "marginX": 16, "marginY": 16, "zoomPercent": 100,
            "scaleWithResolution": false, "delivery": "inGame"}}. anchor: topLeft, topRight, bottomLeft,
            bottomRight, topCenter. delivery: inGame, hookFree (a window above the game), rtss (Windows; rows of
            text with the profile's readings), off.
            """),
        ("""
            If the user has unsaved changes in the open tile editor, every library change is refused until they
            save or discard them. Tell the user; never ask them to lose their work.
            """, """
            If the user has unsaved changes of a profile in the open editor, every change of that profile is
            refused until they save or discard them. Tell the user; never ask them to lose their work.
            """),
        ("""
            - classicRows, image and container: backgroundColor and borderColor only; the classic rows keep the
              colors of the Overlay tab.
            """, """
            - image and container: backgroundColor and borderColor only.
            """),
        ("""
            - classicRows: embeds the classic row overlay (the entries configured on the Overlay tab, see
              cfx_get_overlay_entries). height (24..2048), classicRowScale (0.5..2). classicRowsAutoHeight
              true makes the block as tall as its rows and graphs, so a long profile never clips; it grows
              downward, so on a canvas no tile may sit below it (frameHeight only reserves room in the editor)
              and it cannot sit in a container.

            """, string.Empty),
    ];

    private static readonly Lazy<string> Guide = new(() => ClassicRows().Replace(GuideChanges.Aggregate(
        OverlayTileDesignGuide.Text.ReplaceLineEndings("\n"),
        (text, change) => text.Replace(change.Of1.ReplaceLineEndings("\n"), change.Here.ReplaceLineEndings("\n"), StringComparison.Ordinal)), string.Empty));

    /// <summary>The kind and its fields in the lists of all there are: this overlay has no rows a tile could show.</summary>
    [GeneratedRegex(@"\bclassicRow\w*, |, classicRow\w*")]
    private static partial Regex ClassicRows();

    /// <inheritdoc />
    public async Task<OverlayDesignLibraryState> GetLibraryAsync()
    {
        var open = await editor.ListAsync();
        var state = overlay.State;

        return new OverlayDesignLibraryState
        {
            Profiles = [.. profiles.All.Select(profile => Describe(profile.Id, open))],
            ActiveProfileId = state.ProfileId,
            CanActivate = state.Available,
            OverlayStatus = state.UnavailableReason ?? state.State,
            EditorOpen = open.Count > 0,
            EditorProfileId = open.FirstOrDefault()?.ProfileId,
            EditorHasUnsavedChanges = open.Any(session => session.Dirty),
        };
    }

    /// <inheritdoc />
    public async Task<OverlayDesignProfileContent> GetProfileAsync(string profile) => await ContentAsync(Find(profile).Id, []);

    /// <inheritdoc />
    public async Task<OverlayDesignProfileContent> CreateProfileAsync(string name, string documentJson, string templateId, string copyFromProfile)
    {
        if (new[] { documentJson, templateId, copyFromProfile }.Count(given => !string.IsNullOrWhiteSpace(given)) != 1)
        {
            throw new OverlayDesignAuthoringException("Give exactly one starting point: a tile document, a templateId or copyFromProfile.");
        }

        var warnings = new List<string>();
        string design;

        if (!string.IsNullOrWhiteSpace(documentJson))
        {
            design = Write(documentJson, name, await SourcesAsync(), warnings);
        }
        else if (!string.IsNullOrWhiteSpace(templateId))
        {
            var wanted = editor.Templates.FirstOrDefault(template => Is(template.Id, templateId) || Is(template.Name, templateId))
                ?? throw new OverlayDesignAuthoringException($"There is no template '{templateId}'. cfx_list_tile_templates lists them.");
            design = (await editor.TemplateAsync(wanted.Id))?.Json ?? throw new OverlayDesignAuthoringException($"The template '{templateId}' cannot be read.");
        }
        else
        {
            design = DesignOf(Find(copyFromProfile).Id);
        }

        return await ContentAsync(Created(name, design), warnings);
    }

    /// <inheritdoc />
    public async Task<OverlayDesignProfileContent> UpdateProfileAsync(string profile, string documentJson)
    {
        var current = Find(profile);
        var warnings = new List<string>();

        await SaveAsync(current, Write(documentJson, current.Name, await SourcesAsync(), warnings));

        return await ContentAsync(current.Id, warnings);
    }

    /// <inheritdoc />
    public async Task<OverlayDesignProfileContent> EditProfileAsync(string profile, string operationsJson)
    {
        JArray operations;

        try
        {
            operations = JArray.Parse(operationsJson ?? string.Empty);
        }
        catch (Newtonsoft.Json.JsonException exception)
        {
            throw new OverlayDesignAuthoringException("'operations' must be a JSON array of edit operations: " + exception.Message, exception);
        }

        var current = Find(profile);
        var readings = await SourcesAsync();
        var warnings = new List<string>();

        ToFamilies(operations, readings);

        var edited = Guarded(() => OverlayTileDocument.ApplyOperations(
            ToFamilies(OverlayTileDocument.ToJson(OsdDesignDocument.FromJson(DesignOf(current.Id))), readings),
            operations,
            new OverlayTileEditContext
            {
                Name = current.Name,
                Sources = readings,
                Warnings = warnings,
                LoadProfile = other => OsdDesignDocument.FromJson(DesignOf(Find(other).Id)),
            }));

        await SaveAsync(current, Write(edited, current.Name, readings, warnings));

        return await ContentAsync(current.Id, warnings);
    }

    /// <inheritdoc />
    public async Task<OverlayDesignProfileContent> ImportProfileAsync(string designJson, string name, string replaceProfile, bool adaptToThisMachine)
    {
        if (string.IsNullOrWhiteSpace(designJson))
        {
            throw new OverlayDesignAuthoringException("'design' must be the whole design file as the editor exports it.");
        }

        if (!string.IsNullOrWhiteSpace(replaceProfile) && !string.IsNullOrWhiteSpace(name))
        {
            throw new OverlayDesignAuthoringException("Give either a name for a new profile or replaceProfile, not both: a replaced profile keeps its name.");
        }

        var own = Guarded(() => OsdDesignDocument.FromJson(designJson));
        var fit = adaptToThisMachine ? await editor.FitAsync(designJson) : null;
        var warnings = new List<string>();

        if (adaptToThisMachine && fit is null)
        {
            warnings.Add("The readings of this PC are not known, so the design was taken as it came.");
        }

        string id;

        if (string.IsNullOrWhiteSpace(replaceProfile))
        {
            id = Created(string.IsNullOrWhiteSpace(name) ? own.Name : name, fit?.Json ?? designJson);
        }
        else
        {
            var current = Find(replaceProfile);
            await SaveAsync(current, fit?.Json ?? designJson);
            id = current.Id;
        }

        var content = await ContentAsync(id, warnings);

        content.Import = new OverlayDesignImportSummary
        {
            IsGeneric = fit?.Import.Devices.Count == 0,
            IsMapped = fit is not null,
            Devices = [.. (fit?.Import.Devices ?? []).Select(device => new OverlayDesignImportDevice { SourceDevice = device.Name, TargetDevice = device.Target, Issue = device.Reason })],
            Unresolved = [.. (fit?.Import.Missing ?? []).Select(missing => new OverlayDesignImportReading { Tile = missing.Tile, Key = missing.Reading, Issue = missing.Reason })],
        };

        return content;
    }

    /// <inheritdoc />
    public async Task<OverlayDesignProfileInfo> RenameProfileAsync(string profile, string name)
    {
        var current = Find(profile);

        await RefuseOpenAsync(current);
        Done(profiles.Update(current.Id, new UpdateOverlayProfileRequest(Name: name)));
        await overlay.FollowProfileAsync(current.Id);

        return Describe(current.Id, await editor.ListAsync());
    }

    /// <inheritdoc />
    public async Task<OverlayDesignLibraryState> DeleteProfileAsync(string profile)
    {
        var current = Find(profile);

        await RefuseOpenAsync(current);
        Done(profiles.Delete(current.Id));
        await editor.ForgetAsync(current.Id);
        await overlay.FollowProfileAsync(current.Id);

        return await GetLibraryAsync();
    }

    /// <inheritdoc />
    public Task<OverlayDesignLibraryState> ActivateProfileAsync(string profile) => ShowAsync(new OverlayActiveRequest(Find(profile).Id, true));

    /// <inheritdoc />
    public Task<OverlayDesignLibraryState> DeactivateProfileAsync() => ShowAsync(new OverlayActiveRequest(string.Empty));

    /// <inheritdoc />
    public async Task<OverlayDesignPreview> RenderPreviewAsync(string profile, string documentJson, bool liveValues)
    {
        if (string.IsNullOrWhiteSpace(profile) == string.IsNullOrWhiteSpace(documentJson))
        {
            throw new OverlayDesignAuthoringException("Preview either a saved profile or an unsaved tile document, not both.");
        }

        var readings = await SourcesAsync();
        var warnings = new List<string>();
        var name = string.IsNullOrWhiteSpace(profile) ? null : Find(profile).Name;
        var design = name is null ? Write(documentJson, null, readings, warnings) : DesignOf(Find(profile).Id);
        var document = Guarded(() => OsdDesignDocument.FromJson(design));

        if (liveValues && live is not null)
        {
            await ReadAsync(live, OverlayDesign.Parse("document", design).Keys);
        }

        using var parsed = JsonDocument.Parse(design);

        var drawn = await previews.RenderAsync(new OverlayPreviewRequest(Design: parsed.RootElement, Live: liveValues));

        if (drawn.Value is not { } picture)
        {
            throw new OverlayDesignAuthoringException(drawn.Error ?? "The design cannot be drawn.");
        }

        var tiles = OverlayTileDocument.EnumerateWithPaths(document).Where(tile => !tile.Path.Contains('/')).ToArray();

        return new OverlayDesignPreview
        {
            PngBytes = picture.Png,
            Width = picture.Layout.Width,
            Height = picture.Layout.Height,
            Scale = Math.Round(picture.Layout.Scale, 3),
            Values = liveValues ? "live" : "demo",
            ProfileName = name ?? document.Name,
            Warnings = [.. warnings.Concat(OverlayTileDocument.FindUnboundKeys(document, readings)).Distinct()],
            Tiles = [.. picture.Layout.Tiles.Take(tiles.Length).Select((place, index) => new OverlayDesignPreviewTile
            {
                Path = tiles[index].Path,
                Kind = tiles[index].Tile.Kind,
                Label = tiles[index].Tile.Label,
                X = place.X,
                Y = place.Y,
                Width = place.Width,
                Height = place.Height,
            })],
        };
    }

    /// <inheritdoc />
    /// <remarks>The editor is a page of the window, and nobody but the user opens it.</remarks>
    public Task<bool> OpenEditorAsync(string profile) => throw new OverlayDesignAuthoringException("The editor is opened in CapFrameX's window.");

    /// <inheritdoc />
    public async Task<OverlayDesignSourceCatalog> GetSourcesAsync()
    {
        var readings = await SourcesAsync();
        var groups = OsdSourceGroup.Build(readings.Where(reading => reading.IsAvailable));

        return new OverlayDesignSourceCatalog
        {
            Sources = [.. readings.Where(reading => !IsOfOneType(reading.GroupKey)).Select(reading => new OverlayDesignSourceInfo
            {
                Key = reading.Key,
                Name = reading.Name,
                Unit = reading.Unit,
                Category = reading.Category,
                Subcategory = reading.Subcategory,
                Device = reading.DeviceName,
                SemanticKey = reading.SemanticKey,
                IsText = reading.IsText,
                IsAvailable = reading.IsAvailable,
                GroupKey = reading.GroupKey,
                CoreType = OverlayTileDocument.NormalizeCoreType(reading.CoreType),
            })],
            Groups = [.. groups.Where(group => !IsOfOneType(group.Sources[0].GroupKey)).Select(group => new OverlayDesignSourceGroupInfo
            {
                Key = group.Sources[0].GroupKey,
                Name = group.Name,
                Category = group.Category,
                Unit = group.Unit,
                MemberCount = group.Sources.Count,
                CoreTypes = group.Sources.Select(member => OverlayTileDocument.NormalizeCoreType(member.CoreType)).OfType<string>().Distinct().ToArray() is { Length: > 1 } types ? types : null,
            })],
        };
    }

    /// <inheritdoc />
    public IReadOnlyList<OverlayDesignTemplateInfo> GetTemplates() => [.. editor.Templates.Select(template =>
    {
        var preset = OsdDesignPresets.All.FirstOrDefault(preset => preset.Id == template.Id);

        return new OverlayDesignTemplateInfo
        {
            Id = template.Id,
            Name = template.Name,
            Category = template.Category,
            Description = template.Description,
            Columns = preset?.Columns ?? 1,
            TileCount = preset?.TileCount ?? 1,
        };
    })];

    /// <inheritdoc />
    public string GetDesignGuide() => Guide.Value;

    /// <summary>What a tile can read, as the designer's model knows it: the readings by meaning first, and every member of a family.</summary>
    private async Task<IReadOnlyList<OsdTelemetrySource>> SourcesAsync()
    {
        var here = await sources.GetAsync();

        return
        [
            .. here.Sources.Select(source => new OsdTelemetrySource
            {
                Key = source.Key,
                Name = source.Name,
                Unit = source.Unit,
                Category = source.Category,
                DeviceName = source.Device,
                DeviceKey = source.Device,
                SemanticKey = source.Device is null ? source.Key : source.Meaning,
                IsText = source.IsText,
                IsAvailable = source.Available,
            }),
            .. here.Groups.SelectMany(group => group.Members.Select((member, index) => new OsdTelemetrySource
            {
                Key = member.Key,
                Name = member.Name,
                Unit = group.Unit,
                Category = "CPU",
                DeviceKey = string.Empty,
                GroupKey = group.Key,
                GroupName = group.Name,
                GroupOrder = index,
                CoreType = member.CoreType,
                CoreIndex = member.Core,
                ThreadIndex = member.Thread,
                IsAvailable = true,
            })),
        ];
    }

    /// <summary>
    /// Waits until the readings of a design are there. The editor's picture is one of many and fills with them; this one is looked at by itself. What a PC has no
    /// value for, such as a frame rate without a game, never comes: it is over when nothing more does.
    /// </summary>
    private static async Task ReadAsync(OverlayLiveReadings live, IReadOnlyCollection<string> keys)
    {
        var begun = Stopwatch.GetTimestamp();
        var (known, since) = (0, begun);

        while (Stopwatch.GetElapsedTime(begun) < LongestWait)
        {
            var now = live.Read(keys).Sample.Values.Count;

            if (now >= keys.Count || (now > 0 && now == known && Stopwatch.GetElapsedTime(since) > Settled))
            {
                return;
            }

            (known, since) = now == known ? (known, since) : (now, Stopwatch.GetTimestamp());

            await Task.Delay(TimeSpan.FromMilliseconds(100));
        }
    }

    /// <summary>A tile document as the design a profile holds.</summary>
    private string Write(string documentJson, string? name, IReadOnlyList<OsdTelemetrySource> readings, List<string> warnings)
    {
        try
        {
            return Write(JObject.Parse(documentJson ?? string.Empty), name, readings, warnings);
        }
        catch (Newtonsoft.Json.JsonException exception)
        {
            throw new OverlayDesignAuthoringException("The tile document is not a JSON object: " + exception.Message, exception);
        }
    }

    private string Write(JObject document, string? name, IReadOnlyList<OsdTelemetrySource> readings, List<string> warnings) => Guarded(() =>
    {
        var design = OverlayTileDocument.FromJson(ToFamilies(document, readings), name, readings, warnings);

        foreach (var tile in design.EnumerateTiles().Where(tile => tile.Kind == "group"))
        {
            (tile.GroupKey, tile.Key) = (ToOwn(tile.GroupKey, readings), ToOwn(tile.Key, readings));
        }

        // One the overlay cannot load is no design.
        return OverlayDesign.Parse("document", design.ToJson()) is not null ? design.ToJson() : string.Empty;
    });

    /// <summary>Runs 1.9's code with our renderer, and says what it refuses as the tools do.</summary>
    private T Guarded<T>(Func<T> run)
    {
        try
        {
            return OsdPreview.With(renderer, run);
        }
        catch (Exception exception) when (exception is not OverlayDesignAuthoringException && (OverlayTileDocument.IsEditorError(exception) || exception is FormatException or JsonException))
        {
            throw new OverlayDesignAuthoringException(exception.Message, exception);
        }
    }

    // The model names a family by device, family and unit, this service by the family alone, which every PC has: "|role:cpu-loads|%" is "role:cpu-loads".
    // The cores of one type are a family of their own, "role:cpu-loads|P", whose first member is the first P-core of every PC. Where a type has a single
    // core there is none, and the model takes it out of the whole family: "|role:cpu-loads|%|LPE".
    private static IEnumerable<(string Own, string Model)> Families(IReadOnlyList<OsdTelemetrySource> readings) => readings
        .Where(reading => reading.GroupKey is not null).DistinctBy(reading => reading.GroupKey)
        .Select(reading => (reading.GroupKey, $"|{reading.GroupKey}|{reading.Unit}"));

    private static string? ToOwn(string? key, IReadOnlyList<OsdTelemetrySource> readings) => key is null ? null : Families(readings)
        .Where(family => key == family.Model || key.StartsWith(family.Model + "|", StringComparison.Ordinal))
        .Select(family => family.Own + key[family.Model.Length..])
        .FirstOrDefault(key);

    private static T ToFamilies<T>(T json, IReadOnlyList<OsdTelemetrySource> readings)
        where T : JContainer
    {
        var families = Families(readings).ToDictionary(family => family.Own, family => family.Model, StringComparer.Ordinal);

        foreach (var key in json.Descendants().OfType<JProperty>().Where(property => property is { Name: "groupKey", Value.Type: JTokenType.String }).ToArray())
        {
            var own = (string)key.Value!;

            // An operation can name the type beside the family.
            if (key.Parent?["coreType"] is JValue { Type: JTokenType.String } type && families.ContainsKey($"{own}|{type.Value}"))
            {
                own = $"{own}|{type.Value}";
                type.Parent!.Remove();
            }

            var end = own.LastIndexOf('|');

            if (families.TryGetValue(own, out var family))
            {
                key.Value = family;
            }
            else if (end > 0 && families.TryGetValue(own[..end], out family))
            {
                key.Value = family + own[end..];
            }
        }

        return json;
    }

    /// <summary>Whether a family is the cores of one type, which is named with the family they belong to.</summary>
    private static bool IsOfOneType(string? family) => family?.Contains('|') == true;

    private async Task<OverlayDesignProfileContent> ContentAsync(string id, List<string> warnings)
    {
        var document = Guarded(() => OsdDesignDocument.FromJson(DesignOf(id)));

        return new OverlayDesignProfileContent
        {
            Profile = Describe(id, await editor.ListAsync()),
            DocumentJson = OverlayTileDocument.ToJson(document).ToString(Newtonsoft.Json.Formatting.None),
            Warnings = [.. warnings.Concat(OverlayTileDocument.FindUnboundKeys(document, await SourcesAsync())).Distinct()],
            OverlayUpdated = overlay.State.ProfileId == id,
        };
    }

    private OverlayDesignProfileInfo Describe(string id, IReadOnlyList<OverlayEditorSummaryDto> open)
    {
        var profile = Done(profiles.Get(id));
        var info = new OverlayDesignProfileInfo
        {
            Id = id,
            Name = profile.Name,
            ModifiedUtc = profile.ModifiedUtc.UtcDateTime,
            IsActiveInOverlay = overlay.State.ProfileId == id,
            IsOpenInEditor = open.Any(session => session.ProfileId == id),
        };

        try
        {
            var document = Guarded(() => OsdDesignDocument.FromJson(profile.Design.GetRawText()));
            info.Layout = document.IsCanvas ? OverlayTileDocument.CanvasLayout : OverlayTileDocument.GridLayout;
            info.TileCount = document.EnumerateTiles().Count();
        }
        catch (OverlayDesignAuthoringException exception)
        {
            info.LoadError = exception.Message;
        }

        return info;
    }

    private async Task<OverlayDesignLibraryState> ShowAsync(OverlayActiveRequest request)
    {
        var shown = await overlay.SetAsync(request);

        return shown.Accepted ? await GetLibraryAsync() : throw new OverlayDesignAuthoringException(shown.Problem ?? "The overlay cannot show it.");
    }

    private string Created(string name, string design)
    {
        using var parsed = JsonDocument.Parse(design);

        return Done(profiles.Create(new CreateOverlayProfileRequest(Design: parsed.RootElement, Name: name))).Id;
    }

    private async Task SaveAsync(OverlayProfileSummaryDto current, string design)
    {
        await RefuseOpenAsync(current);

        using var parsed = JsonDocument.Parse(design);

        Done(profiles.Update(current.Id, new UpdateOverlayProfileRequest(Design: parsed.RootElement, ExpectedRevision: current.Revision)));
        await overlay.FollowProfileAsync(current.Id);
    }

    private async Task RefuseOpenAsync(OverlayProfileSummaryDto profile)
    {
        if ((await editor.ListAsync()).Any(session => session.Dirty && session.ProfileId == profile.Id))
        {
            throw new OverlayDesignAuthoringException($"'{profile.Name}' is open in the editor with edits that are not saved. Have the user save or discard them first.");
        }
    }

    /// <summary>A profile by its id or its name.</summary>
    private OverlayProfileSummaryDto Find(string profile)
    {
        var all = profiles.All;
        var wanted = profile?.Trim() ?? string.Empty;

        return all.FirstOrDefault(candidate => candidate.Id == wanted)
            ?? all.FirstOrDefault(candidate => Is(candidate.Name, wanted))
            ?? throw new OverlayDesignAuthoringException($"There is no tile profile '{profile}'. cfx_list_tile_profiles lists them.");
    }

    private string DesignOf(string id) => Done(profiles.Get(id)).Design.GetRawText();

    private static OverlayProfileDto Done(OverlayProfileOutcome outcome) => outcome.IsSuccess
        ? outcome.Profile!
        : throw new OverlayDesignAuthoringException(outcome.Error ?? "The profile could not be changed.");

    private static bool Is(string name, string wanted) => string.Equals(name, wanted.Trim(), StringComparison.OrdinalIgnoreCase);
}
