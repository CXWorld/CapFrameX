using CapFrameX.Service.Core.Security;
using Microsoft.Extensions.Logging;

namespace CapFrameX.Service.Api.Hosting;

/// <summary>What both hosts leave out of their logs.</summary>
/// <remarks>
/// <para>
/// ASP.NET Core writes the whole address of every request it starts and finishes, and those of the two streams carry the
/// session's token. So the framework speaks from Warning on, where it names no address. A host that writes a file searches it
/// for the token besides (<see cref="TokenRedaction"/>): a setting, an environment variable or a later version may let the
/// lines through again.
/// </para>
/// <para>
/// Entity Framework writes every statement it executes, which says nothing to anybody and would be most of the log.
/// </para>
/// </remarks>
public static class ServiceLogging
{
    /// <summary>The categories that speak from Warning on.</summary>
    private static readonly string[] Quiet =
    [
        "Microsoft.AspNetCore",
        // By its full name, which no more general setting overrides: it is the one that writes addresses.
        "Microsoft.AspNetCore.Hosting.Diagnostics",
        "Microsoft.EntityFrameworkCore",
    ];

    /// <summary>Sets the levels every host of the API logs with.</summary>
    /// <param name="logging">The host's logging.</param>
    public static ILoggingBuilder AddCapFrameXLevels(this ILoggingBuilder logging)
    {
        ArgumentNullException.ThrowIfNull(logging);

        foreach (var category in Quiet)
        {
            logging.AddFilter(category, LogLevel.Warning);
        }

        return logging;
    }
}
