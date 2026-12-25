using System.Runtime.Versioning;
using CapFrameX.Service.Core.Platform;

namespace CapFrameX.Service.Windows.Platform.Files;

/// <summary>
/// The folders of the user's in which code that is not the service's writes with administrator rights: 1.9's way into the game and the overlay's
/// renderer. They are held while the service runs (<see cref="HeldFolder"/>).
/// </summary>
/// <remarks>
/// <para>
/// That code is 1.9's and stays as it is, so it cannot be told to use the user's rights. It writes into four folders and into no other: what the hook
/// learned (<c>OverlayHook</c>), the copies of the hook that go into games (<c>hook\x64</c>, <c>hook\x86</c>), the renderer's log
/// (<c>%TEMP%\cfx-osd-logs</c>) and its report on the display (<c>OsdDiag.txt</c>, in <c>%APPDATA%\CapFrameX\Configuration</c>).
/// </para>
/// <para>Where one of them is reached by a link, that code is told the real place, or goes without.</para>
/// </remarks>
[SupportedOSPlatform("windows")]
public sealed class OverlayFolders : IDisposable
{
    /// <summary>The folder of what the hook learned, in the folder of the settings.</summary>
    public const string LearnedFolder = "OverlayHook";

    /// <summary>The folder of the renderer's logs, in the one for temporary files.</summary>
    public const string LogFolder = "cfx-osd-logs";

    private readonly List<HeldFolder> _held = [];
    private readonly Action<string> _say;

    private OverlayFolders(Action<string> say) => _say = say;

    /// <summary>The folder of the settings, for what the hook learned; <c>null</c> where that has to stay in memory.</summary>
    public string? Configuration { get; private set; }

    /// <summary>Why no hook goes into a game; <c>null</c> where it may.</summary>
    public string? HookProblem { get; private set; }

    /// <summary>Holds them. Before anything of the overlay is loaded.</summary>
    /// <param name="paths">Where the service keeps its files.</param>
    /// <param name="say">Hears what is not as it should be.</param>
    public static OverlayFolders Hold(IAppPaths paths, Action<string> say) =>
        Hold(paths, Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), say);

    /// <summary>The same with the user's local folder of a test's own.</summary>
    internal static OverlayFolders Hold(IAppPaths paths, string local, Action<string> say)
    {
        ArgumentNullException.ThrowIfNull(paths);
        ArgumentNullException.ThrowIfNull(say);

        var folders = new OverlayFolders(say);

        folders.Configuration = folders.Below(paths.ConfigurationDirectory, LearnedFolder);

        if (folders.Configuration is null)
        {
            say("What the hook learns about games is not kept.");
        }

        // GetTempPath asks for the first of the two, and the user's profile where there is none.
        var temporary = folders.Below(Path.TrimEndingDirectorySeparator(Path.GetTempPath()), LogFolder)
            ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "SystemTemp");
        Say("TMP", temporary);
        Say("TEMP", temporary);

        // Where it is not there the renderer writes and reads nothing in it, and a portable copy leaves no folder in the profile.
        var roaming = Environment.GetEnvironmentVariable("APPDATA");
        var settings = Path.Combine("CapFrameX", "Configuration");
        Say("APPDATA", !string.IsNullOrEmpty(roaming) && UserFiles.FolderExists(Path.Combine(roaming, settings)) ? folders.Below(roaming, settings) : null);

        foreach (var architecture in new[] { "x64", "x86" })
        {
            var hook = Path.Combine("CapFrameX", "hook", architecture);

            // 1.9's code goes by the user's local folder and does not ask where that is. A link above it is Windows' or an administrator's.
            if (folders.Below(local, hook) is not { } real || !string.Equals(real, RealPath.Of(local), StringComparison.OrdinalIgnoreCase))
            {
                folders.HookProblem = $"'{Path.Combine(local, hook)}' is a link or cannot be used, so CapFrameX brings nothing into games.";
                say(folders.HookProblem);

                break;
            }
        }

        return folders;
    }

    /// <summary>Holds a folder below another one.</summary>
    /// <returns>Where that other one really is; <c>null</c> where a link lies between the two, or it cannot be held.</returns>
    private string? Below(string above, string name)
    {
        var folder = Path.Combine(above, name);

        try
        {
            var held = HeldFolder.Hold(folder);
            _held.Add(held);

            if (held.Folder.EndsWith('\\' + name, StringComparison.OrdinalIgnoreCase))
            {
                return held.Folder[..^(name.Length + 1)];
            }

            _say($"'{folder}' is a link to '{held.Folder}'.");
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            _say($"'{folder}' cannot be used: {exception.Message}");
        }

        return null;
    }

    /// <summary>For the native code of this process, which has these folders from the environment.</summary>
    private static void Say(string variable, string? folder)
    {
        if (!string.Equals(Environment.GetEnvironmentVariable(variable), folder, StringComparison.OrdinalIgnoreCase))
        {
            Environment.SetEnvironmentVariable(variable, folder);
        }
    }

    /// <summary>Lets go of them.</summary>
    public void Dispose()
    {
        foreach (var held in _held)
        {
            held.Dispose();
        }

        _held.Clear();
    }
}
