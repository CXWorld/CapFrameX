namespace CapFrameX.Service.Contracts.Settings;

/// <summary>The MCP server, over which an AI client can use CapFrameX.</summary>
/// <param name="Enabled">Whether it answers.</param>
/// <param name="AccessToken">What a client has to send; <c>null</c> until it was switched on for the first time.</param>
public sealed record McpSettingsDto(bool Enabled, string? AccessToken);

/// <summary>What to change about it.</summary>
/// <param name="Enabled">Whether it answers.</param>
/// <param name="RenewToken">Whether to make a new access token. Clients with the old one are then refused.</param>
public sealed record McpSettingsPatch(bool? Enabled = null, bool? RenewToken = null);
