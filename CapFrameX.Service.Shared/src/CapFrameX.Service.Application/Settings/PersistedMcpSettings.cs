using System.Security.Cryptography;
using CapFrameX.Service.Contracts.Settings;

namespace CapFrameX.Service.Application.Settings;

/// <summary>The MCP section of the settings file.</summary>
/// <remarks>
/// The access token lies in the file as it is, as in 1.x: the user has to be able to copy it into a client. It opens nothing that a program of the user's could
/// not open with the token of the session, which lies in a file of the user's, too.
/// </remarks>
public sealed class PersistedMcpSettings
{
    /// <summary>Whether the server answers. Off until the user wants it.</summary>
    public bool Enabled { get; set; }

    /// <summary>What a client has to send.</summary>
    public string? AccessToken { get; set; }

    /// <summary>A copy, so a rejected patch leaves the live settings untouched.</summary>
    public PersistedMcpSettings Copy() => new() { Enabled = Enabled, AccessToken = AccessToken };

    /// <summary>The section as the API reports it.</summary>
    public McpSettingsDto Describe() => new(Enabled, AccessToken);

    /// <summary>Applies a patch of the section to <paramref name="result"/>.</summary>
    /// <param name="patch">What to change.</param>
    /// <param name="result">The copy the whole patch is applied to.</param>
    public static void Apply(McpSettingsPatch patch, PersistedMcpSettings result)
    {
        ArgumentNullException.ThrowIfNull(patch);
        ArgumentNullException.ThrowIfNull(result);

        result.Enabled = patch.Enabled ?? result.Enabled;

        if (patch.RenewToken is true || (result.Enabled && string.IsNullOrWhiteSpace(result.AccessToken)))
        {
            result.AccessToken = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(32));
        }
    }
}
