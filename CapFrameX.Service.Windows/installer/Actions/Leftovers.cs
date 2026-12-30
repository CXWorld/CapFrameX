using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security;
using Microsoft.Win32;

namespace CapFrameX.Setup.Actions;

/// <summary>
/// What CapFrameX 1.x leaves behind that its own setup does not take along when it is replaced.
/// </summary>
internal static class Leftovers
{
    /// <summary>Where the Vulkan loader looks for layers that games load by themselves.</summary>
    public const string ImplicitLayers = @"SOFTWARE\Khronos\Vulkan\ImplicitLayers";

    /// <summary>The variables 1.x' extended logging sets for the user, and that nothing switches off once 1.x is gone.</summary>
    public static readonly IReadOnlyList<string> LoggingVariables = new[] { "CFX_HOOK_LOG", "CFX_VKLAYER_LOG", "CFX_OSD_PRESENT_STATS", "CFX_OSD_VERBOSE_LOG" };

    /// <summary>
    /// Removes every registration of a layer of CapFrameX.
    /// </summary>
    /// <remarks>
    /// The loader goes by the name inside the manifest. One it can reach, but whose DLL it cannot load, does not merely fail: it hides the
    /// right one. So there may be only one, whoever wrote the others - an earlier version, another folder, a build of a developer.
    /// </remarks>
    /// <param name="hive">HKEY_LOCAL_MACHINE in one of its views, or HKEY_CURRENT_USER.</param>
    /// <param name="log">Hears what was removed.</param>
    public static void RemoveLayers(RegistryKey hive, Action<string> log) =>
        RemoveValues(hive, ImplicitLayers, IsOurLayer, log);

    /// <summary>Removes the logging switches of 1.x from the user's variables.</summary>
    /// <param name="user">HKEY_CURRENT_USER.</param>
    /// <param name="log">Hears what was removed.</param>
    /// <returns>Whether there were any, and running programs want to hear of it.</returns>
    public static bool RemoveLoggingVariables(RegistryKey user, Action<string> log) =>
        RemoveValues(user, "Environment", name => LoggingVariables.Contains(name, StringComparer.OrdinalIgnoreCase), log) > 0;

    /// <summary>
    /// Removes the entry by which early versions of 1.x started with Windows, before they had a task.
    /// </summary>
    /// <param name="machine">HKEY_LOCAL_MACHINE in the 32-bit view, where it is.</param>
    /// <param name="log">Hears what was removed.</param>
    /// <returns>Whether there was one.</returns>
    public static bool RemoveRunEntry(RegistryKey machine, Action<string> log) =>
        RemoveValues(machine, RunKey, name => name.Equals("CapFrameX", StringComparison.OrdinalIgnoreCase), log) > 0;

    /// <summary>Where 1.x keeps who is signed in to its web service: beside the program, encrypted for the user.</summary>
    public const string SignIn = "OAuthToken.dat";

    /// <summary>Removes the sign-in of 1.x from the folders it was in. 2.0 has no account.</summary>
    /// <remarks>
    /// Only by its name, and only in folders nobody but an administrator can put into another's place: this runs as the system.
    /// </remarks>
    /// <param name="folders">Where 1.x was, and where this version is.</param>
    /// <param name="isOwn">Whether a folder is such a one.</param>
    /// <param name="log">Hears what was removed, and what stays.</param>
    public static void RemoveSignIn(IEnumerable<string> folders, Func<string, bool> isOwn, Action<string> log)
    {
        foreach (var file in folders.Select(folder => Path.Combine(folder, SignIn)).Where(File.Exists))
        {
            if (!isOwn(Path.GetDirectoryName(file)!))
            {
                log($"'{file}' is not in a folder of the programs' and stays.");

                continue;
            }

            try
            {
                File.Delete(file);
                log($"Removed '{file}'.");
            }
            catch (Exception exception) when (exception is UnauthorizedAccessException or IOException)
            {
                log($"'{file}' could not be removed: {exception.Message}");
            }
        }
    }

    /// <summary>Whether CapFrameX starts with Windows by that entry.</summary>
    /// <param name="machine">HKEY_LOCAL_MACHINE in the 32-bit view.</param>
    public static bool HasRunEntry(RegistryKey machine)
    {
        using var key = machine.OpenSubKey(RunKey);

        return key?.GetValue("CapFrameX") is string;
    }

    private const string RunKey = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Run";

    private static bool IsOurLayer(string name)
    {
        // A value's name is the path of a manifest, but nothing makes sure that it is a possible one.
        var file = name.Substring(name.LastIndexOfAny(new[] { '\\', '/' }) + 1);

        return file.StartsWith("cfx_osd_vklayer", StringComparison.OrdinalIgnoreCase) && file.EndsWith(".json", StringComparison.OrdinalIgnoreCase);
    }

    private static int RemoveValues(RegistryKey hive, string path, Func<string, bool> which, Action<string> log)
    {
        var removed = 0;

        try
        {
            using var key = hive.OpenSubKey(path, writable: true);

            foreach (var name in key?.GetValueNames().Where(which).ToArray() ?? Array.Empty<string>())
            {
                key!.DeleteValue(name, throwOnMissingValue: false);
                log($"Removed '{name}' from {key.Name}.");
                removed++;
            }
        }
        catch (Exception exception) when (exception is SecurityException or UnauthorizedAccessException or IOException)
        {
            // No setup fails for something it could not tidy up.
            log($"{hive.Name}\\{path} could not be tidied up: {exception.Message}");
        }

        return removed;
    }
}
