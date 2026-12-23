namespace CapFrameX.Service.Contracts.App;

/// <summary>Whether the service starts with the system.</summary>
/// <param name="Enabled">Whether it does, as the system has it.</param>
/// <param name="Available">Whether that can be changed on this installation.</param>
/// <param name="Reason">Why it cannot, phrased for a user; <c>null</c> when it can.</param>
public sealed record AutostartDto(bool Enabled, bool Available, string? Reason);

/// <summary>Asks for the service to start with the system, or no longer.</summary>
/// <remarks>It names no program: the only one there is to start is the service that is asked.</remarks>
/// <param name="Enabled">Whether it shall.</param>
public sealed record AutostartRequest(bool Enabled);
