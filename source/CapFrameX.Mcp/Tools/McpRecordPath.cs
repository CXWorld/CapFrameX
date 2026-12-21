using System.IO;

namespace CapFrameX.Mcp.Tools
{
    /// <summary>
    /// Record ids are absolute paths. Only files on a drive count: opening a UNC or device path from
    /// the elevated app would make it authenticate to another host or reach a device, and \??\ (the
    /// NT form of \\?\) reaches both while looking like neither.
    /// </summary>
    internal static class McpRecordPath
    {
        public static bool IsLocal(string path)
            => path != null
                && path.Length >= 3
                && char.IsAsciiLetter(path[0])
                && path[1] == ':'
                && (path[2] == '\\' || path[2] == '/');

        public static bool Exists(string path) => IsLocal(path) && File.Exists(path);
    }
}
