using System;
using System.IO;

namespace CapFrameX.Configuration
{
    /// <summary>
    /// The folders of the settings in portable mode. One inside the application folder is stored relative to
    /// it, so it moves along with the folder: to another drive letter, or with the Portable folder copied into
    /// a newer version. Everything else, the documents placeholders included, is stored as it is.
    /// </summary>
    internal static class PortableFolderSetting
    {
        private const string RelativePrefix = @".\";

        public static string ToStored(string folder, string appDirectory)
        {
            if (string.IsNullOrWhiteSpace(folder) || !Path.IsPathFullyQualified(folder))
                return folder;

            string relative = Path.GetRelativePath(appDirectory, folder);
            if (relative == ".")
                return RelativePrefix;

            bool isOutside = Path.IsPathRooted(relative) || relative == ".."
                || relative.StartsWith(@"..\", StringComparison.Ordinal);
            return isOutside ? folder : RelativePrefix + relative;
        }

        public static string FromStored(string stored, string appDirectory)
        {
            bool isRelative = stored != null
                && (stored.StartsWith(RelativePrefix, StringComparison.Ordinal) || stored.StartsWith("./", StringComparison.Ordinal));
            if (!isRelative)
                return stored;

            return Path.TrimEndingDirectorySeparator(Path.GetFullPath(Path.Combine(appDirectory, stored)));
        }
    }
}
