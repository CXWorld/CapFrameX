namespace CapFrameX.Service.Application.Crashes;

/// <summary>
/// The report as the server takes it. Kept identical in CapFrameX.UpdateServer (<c>CrashReport.cs</c>), which refuses one with anything else in it.
/// </summary>
public sealed record CrashReport
{
    /// <summary>The form of the report.</summary>
    public int SchemaVersion { get; init; } = 1;

    /// <summary>What the user has agreed to: that this one report is sent, which he could read.</summary>
    public int ConsentVersion { get; init; } = 1;

    /// <summary>Its id.</summary>
    public Guid ReportId { get; init; }

    /// <summary>When it happened.</summary>
    public DateTime CreatedUtc { get; init; }

    /// <summary>The version that ran.</summary>
    public string AppVersion { get; init; } = "";

    /// <summary>What ended: <see cref="CrashReports.Service"/> or <see cref="CrashReports.Desktop"/>.</summary>
    public string Component { get; init; } = CrashReports.Service;

    /// <summary>The operating system.</summary>
    public string Os { get; init; } = "";

    /// <summary>The error with its stack.</summary>
    public string Error { get; init; } = "";

    /// <summary>The end of the log before it.</summary>
    public string Log { get; init; } = "";

    /// <summary>What the user says to it.</summary>
    public string Comment { get; init; } = "";
}
