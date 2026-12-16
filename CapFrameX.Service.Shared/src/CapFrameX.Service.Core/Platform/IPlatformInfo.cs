namespace CapFrameX.Service.Core.Platform;

/// <summary>
/// What the shared core may know about the platform it runs on. Each host says it once; shared
/// code never asks the runtime which operating system this is (architecture plan 1 and 4).
/// </summary>
/// <remarks>
/// Deliberately small. A difference in behaviour belongs behind the port of the feature it
/// concerns - frames, sensors, paths, hotkeys - and not behind a platform name that shared code
/// would then branch on.
/// </remarks>
public interface IPlatformInfo
{
    /// <summary>The platform, one of the <c>PlatformIds</c> of the contracts.</summary>
    string Id { get; }

    /// <summary>The operating system as it describes itself, for the About page and for logs.</summary>
    string Description { get; }

    /// <summary>The architecture the service process runs as, for example <c>X64</c> or <c>Arm64</c>.</summary>
    string Architecture { get; }

    /// <summary>
    /// The extension the platform's programs carry, with its dot, or empty where they carry none:
    /// <c>.exe</c> on Windows, nothing on Linux.
    /// </summary>
    /// <remarks>
    /// A capture record names the process that was captured. CapFrameX 1.x always wrote
    /// <c>game.exe</c>; a native Linux game has no extension to add, and a game that runs through
    /// Proton brings its own.
    /// </remarks>
    string ExecutableExtension { get; }
}
