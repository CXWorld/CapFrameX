using CapFrameX.Service.Contracts.Settings;

namespace CapFrameX.Service.Application.Updates;

/// <summary>The updates section of the settings file.</summary>
public sealed class PersistedUpdateSettings
{
    /// <summary>Whether the service looks for updates by itself. On, as 1.x always looks.</summary>
    public bool Automatic { get; set; } = true;

    /// <summary>Whether betas are offered as well.</summary>
    public bool Betas { get; set; }

    /// <summary>A copy, so a rejected patch leaves the live settings untouched.</summary>
    public PersistedUpdateSettings Copy() => new() { Automatic = Automatic, Betas = Betas };

    /// <summary>The section as the API reports it.</summary>
    public UpdateSettingsDto Describe() => new(Automatic, Betas);
}
