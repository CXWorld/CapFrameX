namespace CapFrameX.Service.Contracts.Comparison;

/// <summary>What the service remembers about the comparison view.</summary>
/// <remarks>
/// A section of <c>/api/settings</c>. Which saved set was open is kept here rather than in the
/// page, as the app mode is: the comparison view opens it again after a restart of the frontend or
/// of the service, in whichever window it is opened. The service keeps the identity and nothing
/// else about it - a set deleted since is forgotten with the deletion.
/// </remarks>
/// <param name="LastSetId">The saved set that was open last, or <c>null</c> where none was.</param>
public sealed record ComparisonSettingsDto(Guid? LastSetId);

/// <summary>Changes to what the service remembers about the comparison view.</summary>
/// <param name="LastSetId">The saved set that is open now.</param>
/// <param name="ForgetLastSet">
/// No set is open any more. A field left out is left alone, so letting go of the set needs a word
/// of its own; applied before <paramref name="LastSetId"/>.
/// </param>
public sealed record ComparisonSettingsPatch(Guid? LastSetId = null, bool? ForgetLastSet = null);
