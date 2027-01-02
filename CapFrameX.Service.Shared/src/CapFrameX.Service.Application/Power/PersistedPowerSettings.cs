using CapFrameX.Service.Contracts.Power;

namespace CapFrameX.Service.Application.Power;

/// <summary>The power measurement section of the settings file.</summary>
public sealed class PersistedPowerSettings
{
    /// <summary>The longest time one reading may stand for.</summary>
    public const int LongestSample = 1000;

    /// <summary>The longest name of a device.</summary>
    public const int LongestName = 64;

    /// <summary>The longest name of a port: on Linux it is that of a file, which says what is connected.</summary>
    public const int LongestPort = 255;

    /// <summary>The device used last.</summary>
    public string? Meter { get; set; }

    /// <summary>The serial port it was at.</summary>
    public string? Port { get; set; }

    /// <summary>How long one reading stands for; <c>null</c> for what fits the device.</summary>
    public int? SampleMs { get; set; }

    /// <summary>Whether a capture takes in what is measured meanwhile. On, unlike in 1.x: whoever has the device measure wants to have it.</summary>
    public bool LogWithCaptures { get; set; } = true;

    /// <summary>Whether the measurement begins with the service.</summary>
    public bool Automatic { get; set; }

    /// <summary>A copy, so a rejected patch leaves the live settings untouched.</summary>
    public PersistedPowerSettings Copy() => new() { Meter = Meter, Port = Port, SampleMs = SampleMs, LogWithCaptures = LogWithCaptures, Automatic = Automatic };

    /// <summary>The section as the API reports it.</summary>
    public PowerSettingsDto Describe() => new(Meter, Port, SampleMs, LogWithCaptures, Automatic);

    /// <summary>Checks a patch of the section and applies it to <paramref name="result"/>.</summary>
    /// <param name="patch">What to change.</param>
    /// <param name="result">The copy the whole patch is applied to.</param>
    /// <param name="errors">Where everything wrong with the patch is collected.</param>
    public static void Apply(PowerSettingsPatch patch, PersistedPowerSettings result, List<string> errors)
    {
        ArgumentNullException.ThrowIfNull(patch);
        ArgumentNullException.ThrowIfNull(result);
        ArgumentNullException.ThrowIfNull(errors);

        if (patch.Meter is { Length: > LongestName } || patch.Port is { Length: > LongestPort })
        {
            errors.Add($"power.meter has at most {LongestName} characters, power.port {LongestPort}.");
        }
        else
        {
            result.Meter = patch.Meter is null ? result.Meter : patch.Meter is "" ? null : patch.Meter;
            result.Port = patch.Port is null ? result.Port : patch.Port is "" ? null : patch.Port;
        }

        if (patch.SampleMs is < 0 or > LongestSample)
        {
            errors.Add($"power.sampleMs has to be between 1 and {LongestSample}, or 0 for what fits the device.");
        }
        else if (patch.SampleMs is { } sample)
        {
            result.SampleMs = sample == 0 ? null : sample;
        }

        result.LogWithCaptures = patch.LogWithCaptures ?? result.LogWithCaptures;
        result.Automatic = patch.Automatic ?? result.Automatic;
    }
}
