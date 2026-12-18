namespace CapFrameX.Service.Contracts.Overlay;

/// <summary>A shipped overlay design.</summary>
/// <param name="Id">Its identity: the file's name without the extension.</param>
/// <param name="Name">Its name.</param>
public sealed record OverlayPresetDto(string Id, string Name);

/// <summary>The shipped designs.</summary>
/// <param name="Presets">The designs, by name.</param>
public sealed record OverlayPresetsResponse(IReadOnlyList<OverlayPresetDto> Presets);

/// <summary>What the overlay is to show. A member that is left out stays as it is.</summary>
/// <param name="ProfileId">The design: the id of a shipped one. An empty text ends the overlay.</param>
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
    IReadOnlyList<string> UnboundKeys);

/// <summary>The states of <see cref="OverlayStateDto.State"/>.</summary>
public static class OverlayStates
{
    /// <summary>No design is active.</summary>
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
}
