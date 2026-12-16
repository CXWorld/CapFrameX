using System.Runtime.InteropServices;
using CapFrameX.Service.Contracts.App;
using CapFrameX.Service.Core.Platform;

namespace CapFrameX.Service.Linux.Platform;

/// <summary>What the Linux host tells the shared core about its platform.</summary>
public sealed class LinuxPlatformInfo : IPlatformInfo
{
    /// <inheritdoc />
    public string Id => PlatformIds.Linux;

    /// <inheritdoc />
    public string Description { get; } = RuntimeInformation.OSDescription;

    /// <inheritdoc />
    public string Architecture { get; } = RuntimeInformation.ProcessArchitecture.ToString();

    /// <inheritdoc />
    /// <remarks>
    /// Linux programs carry no extension. A game that runs through Proton is reported under the
    /// name of its Windows executable and keeps that <c>.exe</c>; nothing is added to it.
    /// </remarks>
    public string ExecutableExtension => string.Empty;
}
