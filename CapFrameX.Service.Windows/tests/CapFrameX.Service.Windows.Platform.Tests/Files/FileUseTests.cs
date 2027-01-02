using System.Reflection;
using CapFrameX.Service.Shared.Tests.Architecture;

namespace CapFrameX.Service.Windows.Platform.Tests.Files;

/// <summary>The rule of the shared core for the service's own assemblies: the user's files are touched through <c>UserFiles</c>.</summary>
public sealed class FileUseTests
{
    /// <summary>Everything that does not go through it, and what it touches instead of the user's files.</summary>
    private static readonly Dictionary<string, string> Known = new()
    {
        ["CapFrameX.Service.Windows.Host.PortableMode"] = "whether portable.json lies beside the program",
        ["CapFrameX.Service.Windows.Platform.Lifecycle.ProgramFolder"] = "the permissions of the program's folder",
        ["CapFrameX.Service.Windows.Platform.Lifecycle.ServiceTask"] = "whether the program and its starter are there",
        ["CapFrameX.Service.Windows.Platform.Lifecycle.DesktopProgram"] = "whether the window's program is there",
        ["CapFrameX.Service.Windows.Platform.Updates.WindowsUpdateInstaller"] = "a folder of the administrators, which is no user's",
        ["CapFrameX.Updater.PackageSignature"] = "a package in that folder",
        ["CapFrameX.Service.Windows.Platform.WindowsSecretFileWriter"] = "the token, inside UserFiles.Use",
        ["CapFrameX.Service.Capture.FrameSource.PresentMonLauncher"] = "whether PresentMon lies beside the program",
        ["CapFrameX.Service.Windows.Pmd.BenchlabMeter"] = "whether BENCHLAB's program lies beside ours",
        ["CapFrameX.PMD.Benchlab.BenchlabService"] = "the same, before it starts it",
        ["CapFrameX.Service.Input.HotkeyManager"] = "a file of its own; the service does not use this class",
    };

    /// <summary>
    /// The hardware's code, in step with 1.9's (<c>sync-hardware-copy.py</c>), and the overlay's, which is 1.9's: they read drivers, devices and
    /// what ships with the program. The overlay's writes into four folders, which are held (<c>OverlayFolders</c>).
    /// </summary>
    private static readonly string[] OfVersion1 = ["CapFrameX.Service.Monitoring", "CapFrameX.Service.Windows.Overlay"];

    /// <summary>Looked at by <c>SharedCoreBoundaryTests</c>.</summary>
    private static readonly string[] Shared =
        ["Analysis", "Api", "Application", "Contracts", "Core", "Data", "Mcp", "OverlayAuthoring", "OverlayEditor", "Pmd", "Records", "Rendering"];

    [Fact]
    public void Nothing_else_of_the_service_touches_files_itself()
    {
        // Where the service was built, beside this test.
        var folder = Path.GetFullPath(Path.Combine(
            AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "CapFrameX.Service.Windows", "bin", Configuration, "net11.0-windows"));
        var assemblies = Directory.GetFiles(folder, "CapFrameX.Service.*.dll")
            .Where(file => !Shared.Select(name => "CapFrameX.Service." + name).Concat(OfVersion1).Contains(Path.GetFileNameWithoutExtension(file)))
            .ToArray();

        Assert.True(assemblies.Length >= 5, $"'{folder}' has not what the service is made of: {string.Join(", ", assemblies.Select(Path.GetFileName))}");

        var found = assemblies.SelectMany(FileUse.TypesThatTouchFiles).ToHashSet(StringComparer.Ordinal);

        Assert.Empty(found.Except(Known.Keys).Order());

        // And no name stays on the list that is no longer needed there.
        Assert.Empty(Known.Keys.Except(found).Order());
    }

    private static string Configuration => typeof(FileUseTests).Assembly.GetCustomAttribute<AssemblyConfigurationAttribute>()!.Configuration;
}
