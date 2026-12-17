using CapFrameX.Service.Linux.Telemetry.Sensors;

namespace CapFrameX.Service.Linux.Telemetry.Helper;

/// <summary>What the service knows about a telemetry helper.</summary>
internal enum HelperState
{
    /// <summary>Its socket does not exist: the helper is not installed for this user.</summary>
    NotInstalled,

    /// <summary>Its socket exists and it was not asked yet - asking starts it, which only a read does.</summary>
    Installed,

    /// <summary>It answered the last time it was asked.</summary>
    Answering,

    /// <summary>The last attempt failed; <see cref="ILinuxTelemetryHelper.Problem"/> says how.</summary>
    Failed,
}

/// <summary>
/// The privileged telemetry helper as the readers see it: values it reads for the service, which
/// the service may not read itself (Linux service plan, section 5.1).
/// </summary>
/// <remarks>
/// <para>
/// Asking costs a process: systemd starts the helper on the first connection, and it leaves 10 s
/// after the last one. So nothing here connects but a read of a value - not the discovery of the
/// hardware, not the question whether it is installed, not the capabilities - and the connection
/// is closed once no value was read for a grace period.
/// </para>
/// <para>
/// A value is named by a <see cref="HelperValueKey"/>, which the readers build from sysfs: the
/// helper offers what perf's PMUs list there, so the sensors can be listed without asking it.
/// </para>
/// </remarks>
internal interface ILinuxTelemetryHelper : IDisposable
{
    /// <summary>Whether it is installed for this user: its socket exists. One stat call; starts nothing.</summary>
    bool IsInstalled { get; }

    /// <summary>What the last contact found.</summary>
    HelperState State { get; }

    /// <summary>
    /// How the last contact failed, phrased to follow "the telemetry helper ... did not answer:";
    /// <c>null</c> unless <see cref="State"/> is <see cref="HelperState.Failed"/>.
    /// </summary>
    string? Problem { get; }

    /// <summary>What the helper said it reads (<see cref="HelperProtocol.AccessPerf"/>, ...); 0 before it answered.</summary>
    uint Access { get; }

    /// <summary>
    /// The average of a value since its previous read, in the catalogue's unit - watts, percent, MHz,
    /// volts, 0 or 1 - or <c>null</c> while there is none: on the first reads after the value was
    /// asked for, when the helper is not there or does not have the value.
    /// </summary>
    double? Read(ReadPass pass, HelperValueKey key);
}

/// <summary>No helper: what the source uses over a file system in memory, and where none can be.</summary>
internal sealed class AbsentTelemetryHelper : ILinuxTelemetryHelper
{
    /// <inheritdoc />
    public bool IsInstalled => false;

    /// <inheritdoc />
    public HelperState State => HelperState.NotInstalled;

    /// <inheritdoc />
    public string? Problem => null;

    /// <inheritdoc />
    public uint Access => 0;

    /// <inheritdoc />
    public double? Read(ReadPass pass, HelperValueKey key) => null;

    /// <inheritdoc />
    public void Dispose()
    {
    }
}

/// <summary>How the readers name the helper to a user.</summary>
internal static class HelperTexts
{
    /// <summary>The helper's name, as its program and its units are called.</summary>
    public const string Name = "capframex-telemetry-helper";

    /// <summary>The low-level helper's name, as its units are called: the same program, which reads registers.</summary>
    public const string LowLevelName = "capframex-telemetry-helper-lowlevel";

    /// <summary>
    /// Why something the helper would read has no value: "CPU package power needs the telemetry
    /// helper (capframex-telemetry-helper), which is not installed".
    /// </summary>
    /// <param name="what">What needs it, at the start of the sentence.</param>
    /// <param name="helper">The helper; <c>null</c> where there is none to ask.</param>
    public static string Needs(string what, ILinuxTelemetryHelper? helper) => helper?.State switch
    {
        HelperState.Failed => $"{what} needs the telemetry helper ({Name}), which did not answer: {helper.Problem}",
        _ => $"{what} needs the telemetry helper ({Name}), which is not installed",
    };
}
