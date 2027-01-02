namespace CapFrameX.Service.Monitoring.Hardware.Cpu;

/// <summary>
/// Decodes the voltage a Zen core asks for: CurCpuVid, bits 21:14 of MSR 0xC0010293.
/// </summary>
/// <remarks>
/// <para>
/// The code is that of the interface between processor and voltage regulator. SVI2 counts down from 1.55 V in steps of
/// 6.25 mV, SVI3 up from 0.245 V in steps of 5 mV (coreboot, soc/amd/common/block/cpu/svi2.c and svi3.c). Read as SVI2, a
/// processor with SVI3 shows 0.3 V under load and more at idle.
/// </para>
/// <para>
/// Only processors with a source for SVI3 are listed, see .claude/rules/hardware/amd-core-vid.md. Every other one keeps
/// the formula of SVI2, also Zen 6: nobody has compared it, and AMD no longer documents a VID for its servers.
/// </para>
/// </remarks>
internal static class AmdCoreVid
{
    public static bool IsSvi3(uint family, uint model) => family switch
    {
        0x17 => model is >= 0xA0 and <= 0xAF,       // Mendocino
        0x19 => model is >= 0x10 and <= 0x1F        // Genoa, Storm Peak (Threadripper 7000)
                      or >= 0x40 and <= 0x4F        // Rembrandt
                      or >= 0x60 and <= 0x7F        // Raphael, Dragon Range, Phoenix, Hawk Point
                      or >= 0xA0 and <= 0xAF,       // Bergamo
        0x1A => model is <= 0x2F                    // Turin, Shimada Peak (Threadripper 9000), Strix Point
                      or >= 0x40 and <= 0x4F        // Granite Ridge
                      or >= 0x60 and <= 0x7F,       // Krackan Point, Strix Halo
        _ => false
    };

    /// <summary>
    /// The voltage in volts, or null without one: code 0 of SVI3 switches the regulator off, which no core that is being read
    /// asks for, and a failed read is 0 as well.
    /// </summary>
    /// <remarks>
    /// The P-state registers of a processor with SVI3 have a ninth bit for the code, above 1.52 V. AMD does not say where the
    /// register read here has it, so it is not used.
    /// </remarks>
    public static float? ToVoltage(uint family, uint model, uint vid)
    {
        if (!IsSvi3(family, model))
            return (float)(1.550 - (0.00625 * vid));

        return vid == 0 ? null : (float)(0.245 + (0.005 * vid));
    }
}
