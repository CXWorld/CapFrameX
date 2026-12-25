using CapFrameX.Service.Core.Platform;

namespace CapFrameX.Service.Data;

/// <summary>
/// The service cannot work with the database that is there, so it does not start. The captures in it are the only ones there are: it is
/// left as it is, and nobody but the user puts another one in its place.
/// </summary>
/// <param name="message">Why, and what the user can do, for the log.</param>
/// <param name="exitCode">What the service ends with (<see cref="ServiceExitCode"/>), by which the window says the same in its own words.</param>
/// <param name="inner">What the database said.</param>
public sealed class DatabaseUnusableException(string message, int exitCode, Exception? inner = null) : Exception(message, inner)
{
    /// <summary><see cref="ServiceExitCode.DatabaseUnusable"/> or <see cref="ServiceExitCode.DatabaseNewer"/>.</summary>
    public int ExitCode { get; } = exitCode;
}
