using System.Collections.Generic;

namespace CapFrameX.Service.Monitoring.Hardware.Cpu;

/// <summary>
/// Decodes MSR_CORE_PERF_LIMIT_REASONS (0x64F): the reasons the package currently holds the cores
/// below the frequency the operating system asks for.
/// </summary>
/// <remarks>
/// <para>
/// Bit layout of the 6th generation Core (Skylake) tables of the Intel SDM, Vol. 4: status bits 0 to
/// 13, each with a log bit 16 above it. The log bits stay set until software writes 0 to them, and
/// the PawnIO IntelMSR module does not allow that write, so only the status bits are read: they show
/// the reasons active at the moment of the read. The register is package scoped.
/// </para>
/// <para>
/// The PawnIO IntelMSR module allows the read from release 0.2.12 on; an older module refuses it, and
/// then no sensor is created. Haswell and Broadwell use other meanings for bits 4, 5, 8 and 9, the
/// Atom SoCs (Goldmont: Max Turbo at bit 11) and the servers other tables, so only the client
/// processors from Skylake on are listed.
/// </para>
/// </remarks>
internal static class IntelPerfLimitReasons
{
    public const uint MsrCorePerfLimitReasons = 0x64F;

    /// <summary>One status bit of the register and the sensor that shows it.</summary>
    public readonly struct Reason
    {
        public Reason(int bit, string sensorName)
        {
            Bit = bit;
            SensorName = sensorName;
        }

        /// <summary>The status bit; its log bit is <c>Bit + 16</c>.</summary>
        public int Bit { get; }

        /// <summary>Sensor name, part of the stable identifier: never rename.</summary>
        public string SensorName { get; }

        public bool IsActive(ulong registerValue) => (registerValue & (1UL << Bit)) != 0;
    }

    /// <summary>
    /// The documented status bits, in the order of their sensors. A sensor's position in this list
    /// is its index, so new reasons go to the end.
    /// </summary>
    public static IReadOnlyList<Reason> Reasons { get; } =
    [
        new Reason(0, "CPU PROCHOT Limit"),
        new Reason(1, "CPU Thermal Limit"),
        new Reason(4, "CPU Residency State Limit"),
        new Reason(5, "CPU Average Thermal Limit"),
        new Reason(6, "CPU VR Thermal Limit"),
        new Reason(7, "CPU VR Current Limit"),
        new Reason(8, "CPU Electrical Limit"),
        new Reason(10, "CPU PL1 Limit"),
        new Reason(11, "CPU PL2 Limit"),
        new Reason(12, "CPU Max Turbo Limit"),
        new Reason(13, "CPU Turbo Attenuation Limit")
    ];

    /// <summary>
    /// Whether the processor uses the Skylake layout of the register: client Core processors from
    /// Skylake to Nova Lake, by the CPUID models Linux names.
    /// </summary>
    public static bool IsSupported(uint family, uint model)
    {
        if (family == 0x12)
            return true; // Nova Lake: the codebase treats every Family 18 model as Nova Lake.

        if (family != 0x06)
            return false;

        return model is
            0x4E or 0x5E or // Skylake (not Skylake-X 0x55)
            0x8E or 0x9E or // Kaby Lake, Coffee Lake
            0x66 or // Cannon Lake
            0x7D or 0x7E or // Ice Lake client (not the servers 0x6A/0x6C)
            0xA5 or 0xA6 or // Comet Lake
            0x8C or 0x8D or // Tiger Lake
            0xA7 or // Rocket Lake
            0x97 or 0x9A or // Alder Lake (not the Atom-only Alder Lake-N 0xBE)
            0xB7 or 0xBA or // Raptor Lake (not the Atom-only Raptor Lake-N 0xBF)
            0xD7 or // Bartlett Lake
            0xAA or 0xAC or // Meteor Lake
            0xB5 or 0xC5 or 0xC6 or // Arrow Lake (not the reserved 0xC7/0xC8)
            0xBD or // Lunar Lake
            0xCC or // Panther Lake
            0xD5; // Wildcat Lake
    }

    /// <summary>
    /// Index of the first limit sensor among the processor's factor sensors. The limit sensors take
    /// the indices from 0 on unless another factor sensor already holds one of them; then they
    /// follow it.
    /// </summary>
    /// <param name="occupiedFactorIndex">The index of the processor's other factor sensor, or null.</param>
    public static int FirstSensorIndex(int? occupiedFactorIndex)
    {
        return occupiedFactorIndex is int occupied && occupied < Reasons.Count
            ? occupied + 1
            : 0;
    }
}
