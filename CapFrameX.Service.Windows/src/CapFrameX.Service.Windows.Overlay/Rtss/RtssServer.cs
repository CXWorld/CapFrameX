#nullable enable

using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace CapFrameX.Service.Windows.Overlay.Rtss;

/// <summary>RTSS as it is installed on this PC.</summary>
/// <param name="Program">Its program.</param>
/// <param name="Version">Its version, as its setup wrote it down; <c>null</c> where it did not.</param>
internal sealed record RtssInstallation(string Program, Version? Version)
{
    /// <summary>The oldest version with everything the rows need: places in a corner with margins (April 2023).</summary>
    public static Version Oldest { get; } = new(7, 3, 4);

    /// <summary>Whether it is too old. One that does not say is tried.</summary>
    public bool IsTooOld => Version is not null && Version < Oldest;

    /// <summary>Looks for it where its setup writes it down, which only an administrator can change.</summary>
    /// <returns><c>null</c> where it is not installed.</returns>
    public static RtssInstallation? Find()
    {
        foreach (var name in new[] { @"SOFTWARE\WOW6432Node\Unwinder\RTSS", @"SOFTWARE\Unwinder\RTSS" })
        {
            try
            {
                using var key = Registry.LocalMachine.OpenSubKey(name);

                if (key?.GetValue("InstallPath") is string program && Path.IsPathFullyQualified(program) && File.Exists(program))
                {
                    // The program's own number is no help: that of 7.3.7 says 7.3.5.
                    return new RtssInstallation(program, Version.TryParse(key.GetValue("ProductVersion") as string, out var version) ? version : null);
                }
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or System.Security.SecurityException)
            {
                // As good as none.
            }
        }

        return null;
    }
}

/// <summary>What there is to know and to do about RTSS outside its memory. A test has its own.</summary>
/// <param name="Find">How it is installed; <c>null</c> where it is not.</param>
/// <param name="IsRunning">Whether its program runs.</param>
/// <param name="WhoElseCanChange">Who but an administrator can change a folder, in words; <c>null</c> for nobody.</param>
/// <param name="Start">Starts its program.</param>
/// <param name="HasVulkan">Whether a process has Vulkan loaded.</param>
/// <param name="Background">The colour the user has behind the texts in a game (<see cref="RtssProfiles"/>); <c>null</c> for none.</param>
internal sealed record RtssServer(
    Func<RtssInstallation?> Find, Func<bool> IsRunning, Func<string, string?> WhoElseCanChange, Action<string> Start, Func<int, bool> HasVulkan, Func<int, string?> Background)
{
    /// <summary>That of this PC.</summary>
    /// <param name="whoElseCanChange">The check the service has for its own folder.</param>
    public static RtssServer OfThisPc(Func<string, string?> whoElseCanChange) => new(RtssInstallation.Find, IsProgramRunning, whoElseCanChange, StartProgram, IsVulkanLoaded, RtssProfiles.OfThisPc().Background);

    private static bool IsProgramRunning()
    {
        var found = Process.GetProcessesByName("RTSS");

        foreach (var process in found)
        {
            process.Dispose();
        }

        return found.Length > 0;
    }

    private static void StartProgram(string program)
    {
        using var process = Process.Start(new ProcessStartInfo(program) { UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(program)! });
    }

    /// <summary>What cannot be found out counts as Vulkan: then RTSS is left alone, which harms nobody.</summary>
    private static bool IsVulkanLoaded(int processId)
    {
        try
        {
            using var process = Process.GetProcessById(processId);

            return process.Modules.Cast<ProcessModule>().Any(module => string.Equals(module.ModuleName, "vulkan-1.dll", StringComparison.OrdinalIgnoreCase));
        }
        catch (ArgumentException)
        {
            // It is gone.
            return false;
        }
        catch (Exception exception) when (exception is InvalidOperationException or System.ComponentModel.Win32Exception or ExternalException)
        {
            return true;
        }
    }
}
