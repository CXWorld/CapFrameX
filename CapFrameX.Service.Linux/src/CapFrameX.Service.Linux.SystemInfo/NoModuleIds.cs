#nullable enable

namespace LibreHardwareMonitor.Hardware.Memory;

/// <summary>
/// The table of memory makers 1.x's brand names ask for the ids of memory modules. This service sees no such id: they stand in
/// the SMBIOS tables, which only root may read.
/// </summary>
internal static class JedecManufacturerTable
{
    /// <summary>Knows none.</summary>
    public static bool TryGetName(ushort id, out string name)
    {
        name = string.Empty;

        return false;
    }
}
