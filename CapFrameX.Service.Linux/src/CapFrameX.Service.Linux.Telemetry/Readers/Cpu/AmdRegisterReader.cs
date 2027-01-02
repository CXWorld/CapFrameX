using CapFrameX.Service.Core.Platform;
using CapFrameX.Service.Linux.Telemetry.Helper;
using CapFrameX.Service.Linux.Telemetry.Sensors;
using CapFrameX.Service.Monitoring.Hardware.Cpu;

namespace CapFrameX.Service.Linux.Telemetry.Readers.Cpu;

/// <summary>
/// The voltage each core of an AMD processor asks for, from Zen on, read by the low-level telemetry
/// helper: "Core #n VID", as the Windows source (Amd17Cpu) names it.
/// </summary>
/// <remarks>
/// <para>
/// The kernel has no file for it. The register (0xC0010293) is read on the first thread of the core,
/// at most once a second, since a read wakes the core; the sensors say so in their
/// <c>MinInterval</c>. Listing them asks the helper nothing: which processors have the value follows
/// from family and model, as in the helper's own table (<c>registers.c</c>), and that is where the
/// code becomes a voltage.
/// </para>
/// <para>
/// <b>Which processors.</b> The code means another voltage with SVI2 than with SVI3
/// (<see cref="AmdCoreVid"/>). A processor nobody has a source for, Zen 6 above all, has no sensor
/// here: on Windows it keeps the value it always had, here it would be a new one that may be wrong.
/// </para>
/// <para>
/// <b>Ids.</b> The cores begin at <see cref="FirstIndex"/>, behind the two rails zenpower shows.
/// Windows has the voltages of the SMU's table between, whose number depends on the processor, so the
/// indices differ there; a design finds the sensor by its name.
/// </para>
/// </remarks>
internal sealed class AmdRegisterReader : ITelemetryReader
{
    private const string Subject = "Processor registers";

    /// <summary>The voltage index before that of the first core.</summary>
    private const int FirstIndex = 10;

    private static readonly TimeSpan Interval = TimeSpan.FromMilliseconds(HelperProtocol.RegisterIntervalMs);

    /// <inheritdoc />
    public string Name => TelemetryReaders.CpuRegisters;

    /// <inheritdoc />
    public void Discover(DiscoveryContext context)
    {
        var identity = CpuIdentity.Read(context.FileSystem);

        if (identity.Segment != "amdcpu" || !HasCoreVid(identity.Family, identity.Model))
        {
            return;
        }

        var helper = context.LowLevelHelper;

        foreach (var package in context.CpuPackages)
        {
            if (!helper.IsInstalled)
            {
                context.ReportUnavailable(
                    Name,
                    Subject,
                    $"The voltages the cores ask for need the low-level telemetry helper ({HelperTexts.LowLevelName}), which is not installed.",
                    package.Hardware.Id);

                continue;
            }

            foreach (var core in package.Cores)
            {
                var key = new HelperValueKey(HelperValueSource.Register, string.Empty, package.Number, core.Threads[0], "core-vid");

                context.Add(LinuxSensor.Create(
                    package.Hardware,
                    SensorKind.Voltage,
                    FirstIndex + core.Number,
                    $"{core.Name} VID",
                    pass => helper.Read(pass, key),
                    new CpuTopology(core.CoreType, core.Number),
                    interval: Interval));
            }

            if (helper.State == HelperState.Failed)
            {
                context.ReportUnavailable(Name, Subject, $"The low-level telemetry helper ({HelperTexts.LowLevelName}) did not answer: {helper.Problem}", package.Hardware.Id);
            }
            else
            {
                context.Report(Name, Subject, package.Hardware.Id);
            }
        }
    }

    /// <summary>
    /// Whether the processor's code is known to be that of SVI2 or SVI3: the blocks of models in the
    /// helper's table (<c>cfx_amd_vid_interface</c>).
    /// </summary>
    public static bool HasCoreVid(int? family, int? model) =>
        family is { } knownFamily && model is { } knownModel
        && (AmdCoreVid.IsSvi3((uint)knownFamily, (uint)knownModel)
            || (knownFamily, knownModel & 0xF0) is (0x17, 0x00 or 0x10 or 0x20 or 0x30 or 0x50 or 0x60 or 0x70 or 0x90) or (0x19, 0x00 or 0x20 or 0x50));
}
