using System.Text.RegularExpressions;

namespace CapFrameX.Service.Core.Security;

/// <summary>Keeps session tokens out of what is written down.</summary>
/// <remarks>
/// The event and the live stream carry the token in their address, because a browser cannot send a header with them
/// (<see cref="LocalApiGuard.TokenQueryName"/>). A log outlives the token, but it is also what users attach to a report while the
/// service runs.
/// </remarks>
public static partial class TokenRedaction
{
    /// <summary>What stands where a token was.</summary>
    public const string Replacement = "(left out)";

    /// <summary>A text without a token: neither this session's nor any other in an address.</summary>
    /// <param name="text">The text as it would be written.</param>
    /// <param name="token">This session's token.</param>
    public static string Redact(string text, SessionToken token)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(token);

        return InAddress().Replace(text, "$1" + Replacement).Replace(token.Value, Replacement, StringComparison.Ordinal);
    }

    [GeneratedRegex("(" + LocalApiGuard.TokenQueryName + @"=)[^&\s""'<>]+", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex InAddress();
}
