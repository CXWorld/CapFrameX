namespace CapFrameX.Service.Linux.Telemetry.Readers;

/// <summary>
/// One of the small readers the source is built from: it knows one kernel interface, finds what
/// that interface offers on this machine and says how each of its sensors is read.
/// </summary>
/// <remarks>
/// A reader only discovers. It adds its sensors to the context, each with the function that reads
/// it, and a status that says whether it can do its job; reading is then a matter of the sensors
/// alone. A reader that finds nothing adds nothing and never throws - one that throws all the same
/// is reported as unavailable and does not take the others with it.
/// </remarks>
internal interface ITelemetryReader
{
    /// <summary>The reader's name, one of <see cref="TelemetryReaders"/>.</summary>
    string Name { get; }

    /// <summary>Finds the reader's hardware and adds its sensors.</summary>
    void Discover(DiscoveryContext context);
}
