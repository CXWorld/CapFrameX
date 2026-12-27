#nullable enable

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;

namespace CapFrameX.Service.Windows.Overlay.Rtss;

/// <summary>Whether RTSS shows texts in a game at all ("Show On-Screen Display").</summary>
internal enum RtssSwitch
{
    /// <summary>It does, as far as anybody can tell.</summary>
    On = 0,

    /// <summary>The user has switched it off, and not only for this game.</summary>
    Off,

    /// <summary>The user has switched it off for this game.</summary>
    OffForTheGame,
}

/// <summary>RTSS' display in a game.</summary>
/// <param name="Switch">Whether it shows anything.</param>
/// <param name="Background">The colour behind the texts, as RTSS writes it: two digits each for how solid it is, red, green and blue; <c>null</c> for none.</param>
internal readonly record struct RtssDisplay(RtssSwitch Switch = RtssSwitch.On, string? Background = null);

/// <summary>
/// What the user has set in RTSS for its display, as far as our rows need it: whether it shows anything, whether something lies behind the texts, and in
/// which colour.
/// </summary>
/// <remarks>
/// <para>
/// RTSS keeps it in a file for all games and one for each game the user has made an exception for, which may have only what differs. It draws the background itself
/// where the texts begin at its own place. In the other corners there is none unless somebody asks for it, so that the user's setting has to be known.
/// </para>
/// <para>
/// Only read, and asked again with every text: a change in RTSS is to be seen at once. A file is opened when it is another one than before.
/// </para>
/// </remarks>
/// <param name="folder">RTSS' folder; <c>null</c> where it is not installed.</param>
/// <param name="nameOf">The file name of a process' program; <c>null</c> where it is gone.</param>
internal sealed class RtssProfiles(Func<string?> folder, Func<int, string?> nameOf)
{
    // Those of 7.3.5 have about 2 KB.
    private const int MostBytes = 256 * 1024;

    private readonly Dictionary<string, Known> _known = new(StringComparer.OrdinalIgnoreCase);
    private (int Process, string? Name) _game;

    /// <summary>That of this PC.</summary>
    public static RtssProfiles OfThisPc() => new(static () => Path.GetDirectoryName(RtssInstallation.Find()?.Program), NameOf);

    /// <summary>The display in a game. What nobody can tell is as RTSS has it at first: switched on, and without a background.</summary>
    /// <param name="processId">The game.</param>
    public RtssDisplay Display(int processId)
    {
        if (folder() is not { } rtss)
        {
            return default;
        }

        if (_game.Process != processId || _game.Name is null)
        {
            _game = (processId, nameOf(processId));
        }

        var all = Read(Path.Combine(rtss, "Profiles", "Global"));
        var own = _game.Name is { } name ? Read(Path.Combine(rtss, "Profiles", name + ".cfg")) : default;

        // What is invisible need not be drawn.
        var background = (own.HasFill ?? all.HasFill) is true && (own.Color ?? all.Color) is { } color && color >> 24 != 0
            ? color.ToString("X8", CultureInfo.InvariantCulture)
            : null;

        return new RtssDisplay((own.IsShown ?? all.IsShown) is not false ? RtssSwitch.On : all.IsShown is false ? RtssSwitch.Off : RtssSwitch.OffForTheGame, background);
    }

    private Profile Read(string file)
    {
        var before = _known.GetValueOrDefault(file);

        try
        {
            var there = new FileInfo(file);

            if (!there.Exists)
            {
                _known.Remove(file);
                return default;
            }

            var now = (there.LastWriteTimeUtc, there.Length);

            if (before is null || before.Written != now)
            {
                _known[file] = before = new Known(now, there.Length <= MostBytes ? Parse(file) : default);
            }

            return before.Profile;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // RTSS writes it just now, perhaps: what was there before still holds.
            return before?.Profile ?? default;
        }
    }

    private static Profile Parse(string file)
    {
        using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var reader = new StreamReader(stream, Encoding.Latin1);
        var (profile, isDisplay) = (default(Profile), false);

        while (reader.ReadLine()?.Trim() is { } line)
        {
            if (line.StartsWith('['))
            {
                isDisplay = line.Equals("[OSD]", StringComparison.OrdinalIgnoreCase);
            }
            else if (isDisplay && line.Split('=', 2, StringSplitOptions.TrimEntries) is [var name, var value])
            {
                if (name.Equals("EnableOSD", StringComparison.OrdinalIgnoreCase) && IsNumber(value, out var isShown))
                {
                    profile = profile with { IsShown = isShown };
                }
                else if (name.Equals("EnableFill", StringComparison.OrdinalIgnoreCase) && IsNumber(value, out var hasFill))
                {
                    profile = profile with { HasFill = hasFill };
                }
                else if (name.Equals("FillColor", StringComparison.OrdinalIgnoreCase) && uint.TryParse(value, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var digits))
                {
                    profile = profile with { Color = digits };
                }
            }
        }

        return profile;
    }

    private static bool IsNumber(string value, out bool isOn)
    {
        var isNumber = int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var number);

        isOn = number != 0;
        return isNumber;
    }

    private static string? NameOf(int processId)
    {
        try
        {
            using var process = Process.GetProcessById(processId);

            return process.ProcessName + ".exe";
        }
        catch (Exception exception) when (exception is ArgumentException or InvalidOperationException)
        {
            return null;
        }
    }

    private readonly record struct Profile(bool? IsShown, bool? HasFill, uint? Color);

    private sealed record Known((DateTime At, long Length) Written, Profile Profile);
}
