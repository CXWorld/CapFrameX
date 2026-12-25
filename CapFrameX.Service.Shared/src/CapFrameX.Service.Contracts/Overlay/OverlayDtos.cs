using System.Text.Json;

namespace CapFrameX.Service.Contracts.Overlay;

/// <summary>A shipped overlay design.</summary>
/// <param name="Id">Its identity: the file's name without the extension.</param>
/// <param name="Name">Its name.</param>
public sealed record OverlayPresetDto(string Id, string Name);

/// <summary>The shipped designs.</summary>
/// <param name="Presets">The designs, by name.</param>
public sealed record OverlayPresetsResponse(IReadOnlyList<OverlayPresetDto> Presets);

/// <summary>An overlay profile: a design of the user's.</summary>
/// <param name="Id">Its identity: the file's name without the extension. It stays when the profile is renamed.</param>
/// <param name="Name">Its name.</param>
/// <param name="ModifiedUtc">When it was saved.</param>
/// <param name="Revision">Another one after every change, for <see cref="UpdateOverlayProfileRequest.ExpectedRevision"/>.</param>
public sealed record OverlayProfileSummaryDto(string Id, string Name, DateTimeOffset ModifiedUtc, string Revision);

/// <summary>The user's profiles.</summary>
/// <param name="Profiles">The profiles, by name.</param>
public sealed record OverlayProfilesResponse(IReadOnlyList<OverlayProfileSummaryDto> Profiles);

/// <summary>A profile with its design.</summary>
/// <param name="Id">Its identity.</param>
/// <param name="Name">Its name.</param>
/// <param name="ModifiedUtc">When it was saved.</param>
/// <param name="Revision">Another one after every change.</param>
/// <param name="Design">The design in the format CapFrameX 1.x's designer exports; saved to a file, 1.x imports it.</param>
public sealed record OverlayProfileDto(string Id, string Name, DateTimeOffset ModifiedUtc, string Revision, JsonElement Design);

/// <summary>A new profile: of a design, of a copy of one, or of a template.</summary>
/// <param name="Name">Its name. Left out, the design's own, with a number behind it where that is taken.</param>
/// <param name="Design">The design, in the format of <see cref="OverlayProfileDto.Design"/>.</param>
/// <param name="CopyOf">A profile or a shipped design to copy instead.</param>
/// <param name="Template">A template to begin with instead (<see cref="OverlayTemplateDto"/>).</param>
/// <param name="Fit">Whether a design made on another PC is fitted to this one (<see cref="OverlayImportDto"/>); without it, it is kept as it came.</param>
public sealed record CreateOverlayProfileRequest(
    string? Name = null,
    JsonElement? Design = null,
    string? CopyOf = null,
    string? Template = null,
    bool Fit = false);

/// <summary>A design file to look at before it becomes a profile.</summary>
/// <param name="Design">The design, in the format of <see cref="OverlayProfileDto.Design"/>.</param>
public sealed record OverlayImportRequest(JsonElement Design);

/// <summary>What fitting a design to this PC comes to. Nothing is saved yet.</summary>
/// <param name="Name">The design's name.</param>
/// <param name="Changed">Whether the fitted design is another one than the file's.</param>
/// <param name="Devices">The devices of another PC it reads, and what stands for them here.</param>
/// <param name="Missing">What nothing here reads, also where the design names no PC.</param>
public sealed record OverlayImportDto(
    string Name,
    bool Changed,
    IReadOnlyList<OverlayImportDeviceDto> Devices,
    IReadOnlyList<OverlayImportMissingDto> Missing);

/// <summary>A device of another PC.</summary>
/// <param name="Name">Its name.</param>
/// <param name="Target">What stands for it here; <c>null</c> where nothing does.</param>
/// <param name="Reason">Why nothing does, in a sentence.</param>
public sealed record OverlayImportDeviceDto(string Name, string? Target, string? Reason);

/// <summary>A reading that stays empty here.</summary>
/// <param name="Tile">The tile's label; empty for a tile without one.</param>
/// <param name="Reading">What the reading is called.</param>
/// <param name="Reason">Why it is empty, in a sentence.</param>
public sealed record OverlayImportMissingDto(string Tile, string Reading, string Reason);

/// <summary>What to change in a profile. A member that is left out stays as it is.</summary>
/// <param name="Name">Its new name. Left out with a design, the profile takes the design's.</param>
/// <param name="Design">Its new design.</param>
/// <param name="ExpectedRevision">The revision the change was made from: a profile saved meanwhile is not written over.</param>
public sealed record UpdateOverlayProfileRequest(string? Name = null, JsonElement? Design = null, string? ExpectedRevision = null);

/// <summary>A profile was created, changed or deleted.</summary>
/// <param name="Id">The profile.</param>
/// <param name="Change"><c>created</c>, <c>updated</c> or <c>deleted</c>.</param>
public sealed record OverlayProfilesChangedDto(string Id, string Change);

/// <summary>What the overlay is to show. A member that is left out stays as it is.</summary>
/// <param name="ProfileId">
/// The design: the id of a profile or of a shipped one; a profile comes first where both have it. An empty text ends the overlay.
/// </param>
/// <param name="Visible">Whether it is shown.</param>
public sealed record OverlayActiveRequest(string? ProfileId = null, bool? Visible = null);

/// <summary>The overlay as it stands.</summary>
/// <param name="Available">Whether this machine can show an overlay.</param>
/// <param name="UnavailableReason">Why not.</param>
/// <param name="ProfileId">The active design; <c>null</c> without one.</param>
/// <param name="ProfileName">Its name.</param>
/// <param name="Visible">Whether the user wants it shown.</param>
/// <param name="State">One of <see cref="OverlayStates"/>.</param>
/// <param name="Detail">Why, in words, when there is something to say.</param>
/// <param name="DeliveryPath">How it gets into the game, one of <see cref="OverlayDeliveryPaths"/>; <c>null</c> while it does not.</param>
/// <param name="TargetProcessId">The process that shows it, the capture target; <c>null</c> without one.</param>
/// <param name="TargetProcessName">Its name.</param>
/// <param name="Width">Width of the picture it is drawn into; <c>null</c> while unknown.</param>
/// <param name="Height">Its height.</param>
/// <param name="UnboundKeys">Keys of the design nothing on this machine reads.</param>
/// <param name="Warning">What the overlay costs the game by the way it takes, where that is out of the ordinary.</param>
public sealed record OverlayStateDto(
    bool Available,
    string? UnavailableReason,
    string? ProfileId,
    string? ProfileName,
    bool Visible,
    string State,
    string? Detail,
    string? DeliveryPath,
    int? TargetProcessId,
    string? TargetProcessName,
    int? Width,
    int? Height,
    IReadOnlyList<string> UnboundKeys,
    string? Warning = null);

/// <summary>The states of <see cref="OverlayStateDto.State"/>.</summary>
public static class OverlayStates
{
    /// <summary>No design is active, or the overlay is switched off in the settings, whichever design is.</summary>
    public const string Off = "off";

    /// <summary>A design is active and no game is there to show it.</summary>
    public const string Waiting = "waiting";

    /// <summary>The target runs without the part of CapFrameX that draws.</summary>
    public const string Unreachable = "unreachable";

    /// <summary>The overlay is drawn in the target.</summary>
    public const string Drawing = "drawing";

    /// <summary>The overlay is switched off, or hidden while a capture records.</summary>
    public const string Hidden = "hidden";

    /// <summary>The renderer does not accept the design.</summary>
    public const string Rejected = "rejected";

    /// <summary>The renderer cannot draw into the target.</summary>
    public const string Failed = "failed";
}

/// <summary>The ways of an overlay into a game.</summary>
public static class OverlayDeliveryPaths
{
    /// <summary>The Vulkan layer.</summary>
    public const string VulkanLayer = "vulkanLayer";

    /// <summary>The hook in a game with Direct3D 11 or 12 (Windows).</summary>
    public const string Hook = "hook";

    /// <summary>A window above the game; nothing of CapFrameX is in it (Windows).</summary>
    public const string HookFree = "hookFree";

    /// <summary>RTSS, which shows the readings of a design as rows of text (Windows).</summary>
    public const string Rtss = "rtss";
}
