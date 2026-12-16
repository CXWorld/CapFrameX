using System.Runtime.InteropServices;
using CapFrameX.Service.Contracts.App;
using CapFrameX.Service.Core.Platform;

namespace CapFrameX.Service.Windows.Platform;

/// <summary>What the Windows host tells the shared core about its platform.</summary>
public sealed class WindowsPlatformInfo : IPlatformInfo
{
    /// <inheritdoc />
    public string Id => PlatformIds.Windows;

    /// <inheritdoc />
    public string Description { get; } = RuntimeInformation.OSDescription;

    /// <inheritdoc />
    public string Architecture { get; } = RuntimeInformation.ProcessArchitecture.ToString();

    /// <inheritdoc />
    public string ExecutableExtension => ".exe";
}
