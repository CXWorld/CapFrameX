namespace CapFrameX.Service.Contracts.Crashes;

/// <summary>What is known of the error CapFrameX ended with. It is on this PC only until the user sends it, and this is all that would be sent.</summary>
/// <param name="ReportId">Its id, which the user names when he asks for help.</param>
/// <param name="CreatedUtc">When it happened.</param>
/// <param name="AppVersion">The version that ran.</param>
/// <param name="Component">What ended: <c>service</c>, or <c>desktop</c> for the program with the window.</param>
/// <param name="Os">The operating system.</param>
/// <param name="Error">The error with its stack.</param>
/// <param name="Log">The end of the log before it.</param>
public sealed record CrashReportDto(Guid ReportId, DateTimeOffset CreatedUtc, string AppVersion, string Component, string Os, string Error, string Log);

/// <summary>Sends it.</summary>
/// <param name="Comment">What the user says to it, or nothing.</param>
public sealed record SendCrashReportRequest(string? Comment = null);
