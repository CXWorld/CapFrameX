namespace CapFrameX.Service.Contracts.Settings;

/// <summary>What the service remembers about the first start.</summary>
/// <param name="Answered">
/// Whether the user has been through the page of the first start, or has left it with "Skip". Then it is not shown again. A user whose
/// settings are from before there was one counts as having answered.
/// </param>
public sealed record WelcomeSettingsDto(bool Answered);

/// <summary>Changes to what the service remembers about the first start.</summary>
/// <param name="Answered">Whether the page of the first start was answered.</param>
public sealed record WelcomeSettingsPatch(bool? Answered = null);
