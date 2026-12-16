using System;
using System.IO;

namespace CapFrameX.Mcp.Tools
{
    /// <summary>
    /// Record ids are absolute paths. Only local files count: opening a UNC or device path from the
    /// elevated app would make it authenticate to another host or reach a device.
    /// </summary>
    internal static class McpRecordPath
    {
        public static bool IsLocal(string path)
        {
            return !string.IsNullOrWhiteSpace(path)
                && Path.IsPathFullyQualified(path)
                && !path.StartsWith(@"\\", StringComparison.Ordinal)
                && !path.StartsWith("//", StringComparison.Ordinal);
        }

        public static bool Exists(string path) => IsLocal(path) && File.Exists(path);
    }
}
