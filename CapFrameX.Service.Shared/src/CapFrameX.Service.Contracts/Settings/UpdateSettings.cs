namespace CapFrameX.Service.Contracts.Settings;

/// <summary>What the user has set about updates.</summary>
/// <param name="Automatic">Whether the service looks for them by itself, soon after its start and once a day. It never downloads or installs by itself.</param>
/// <param name="Betas">Whether betas are offered as well. Whoever has a beta is offered later ones in any case.</param>
public sealed record UpdateSettingsDto(bool Automatic, bool Betas);

/// <summary>Changes to what the user has set about updates; a field left out is left alone.</summary>
/// <param name="Automatic">Whether the service looks for them by itself.</param>
/// <param name="Betas">Whether betas are offered as well.</param>
public sealed record UpdateSettingsPatch(bool? Automatic = null, bool? Betas = null);
