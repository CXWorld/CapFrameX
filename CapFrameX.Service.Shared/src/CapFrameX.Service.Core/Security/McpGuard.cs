using System.Security.Cryptography;
using System.Text;

namespace CapFrameX.Service.Core.Security;

/// <summary>What becomes of a request to the MCP server.</summary>
public enum McpDecision
{
    /// <summary>It may proceed.</summary>
    Allow,

    /// <summary>The server is off. Whoever asks learns no more than that there is nothing.</summary>
    Off,

    /// <summary>It came from a web page, or under another name than this PC's own.</summary>
    Foreign,

    /// <summary>It has no access token, or a wrong one.</summary>
    Unauthorized,
}

/// <summary>
/// Decides whether a request may reach the MCP server, which has an access of its own.
/// </summary>
/// <remarks>
/// A client is set up once, so it cannot use the token of the session, which every start of the service makes anew. It has one that stays, which the
/// user hands to the clients of their choice, and that opens the MCP server and nothing else. The server is off until the user switches it on.
/// <para>
/// The other rules are those of <see cref="LocalApiGuard"/> and one more: no client of ours is a web page, so a request with an <c>Origin</c> is refused
/// whatever it says, also that of CapFrameX's own window.
/// </para>
/// </remarks>
/// <param name="own">Knows this service's address.</param>
/// <param name="token">The access token now; <c>null</c> while the server is off.</param>
public sealed class McpGuard(LocalApiGuard own, Func<string?> token)
{
    private const string Scheme = "Bearer ";

    /// <summary>Judges one request.</summary>
    /// <param name="host">Its <c>Host</c> header.</param>
    /// <param name="origin">Its <c>Origin</c> header, if it has one.</param>
    /// <param name="authorization">Its <c>Authorization</c> header, if it has one.</param>
    public McpDecision Evaluate(string host, string? origin, string? authorization)
    {
        if (!own.IsOwnEndpoint(host) || !string.IsNullOrEmpty(origin))
        {
            return McpDecision.Foreign;
        }

        if (token() is not { Length: > 0 } expected)
        {
            return McpDecision.Off;
        }

        return authorization is not null && authorization.StartsWith(Scheme, StringComparison.OrdinalIgnoreCase)
            && CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(authorization[Scheme.Length..].Trim()), Encoding.UTF8.GetBytes(expected))
                ? McpDecision.Allow
                : McpDecision.Unauthorized;
    }
}
