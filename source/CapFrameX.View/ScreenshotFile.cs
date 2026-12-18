using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;

namespace CapFrameX.View
{
    /// <summary>
    /// Names and writes the screenshots of the colour bar's screenshot button.
    /// </summary>
    /// <remarks>
    /// The Analysis page names its screenshot after the record's game and its whole comment, so a long
    /// comment made the path longer than MAX_PATH, and GDI+'s <see cref="Image.Save(string)"/> refused
    /// it with "A generic error occurred in GDI+": nothing was saved (40 failures in a user's log, every
    /// path 260 to 299 characters long). The description is now cut so that the path fits MAX_PATH, and
    /// the file is written through a stream, which also takes a folder that alone is longer.
    /// </remarks>
    public static class ScreenshotFile
    {
        /// <summary>MAX_PATH without the terminating null.</summary>
        public const int MaxPathLength = 259;

        /// <summary>The longest name of one path component on NTFS.</summary>
        public const int MaxFileNameLength = 255;

        public const string Extension = ".png";

        private static readonly char[] InvalidChars =
            Path.GetInvalidFileNameChars().Concat(Path.GetInvalidPathChars()).Distinct().ToArray();

        /// <summary>
        /// The full path of a screenshot taken at <paramref name="time"/>:
        /// <c>CX_yyyy-MM-dd_HH-mm-ss_description.png</c> in <paramref name="directory"/>. Characters a
        /// file name cannot hold become spaces. The description is shortened until the path fits
        /// <see cref="MaxPathLength"/> and the name <see cref="MaxFileNameLength"/>; the time stamp
        /// always stays, so a folder too deep for any description gets <c>CX_yyyy-MM-dd_HH-mm-ss.png</c>.
        /// </summary>
        public static string GetPath(string directory, DateTime time, string description)
        {
            string fullDirectory = Path.GetFullPath(directory);
            string stamp = "CX_" + time.ToString("yyyy-MM-dd_HH-mm-ss");
            string name = Sanitize(stamp + "_" + description + Extension);

            // The length of the directory with the separator Path.Combine puts before the name.
            int directoryLength = Path.Combine(fullDirectory, "x").Length - 1;
            int maxNameLength = Math.Min(MaxFileNameLength, MaxPathLength - directoryLength);

            if (name.Length > maxNameLength)
            {
                // The name starts with the stamp, which ends in a digit: neither the surrogate check
                // nor the trim reach into it.
                int stemLength = Math.Max(stamp.Length, maxNameLength - Extension.Length);
                if (char.IsHighSurrogate(name[stemLength - 1]))
                    stemLength--;

                name = name.Substring(0, stemLength).TrimEnd(' ', '.', '_') + Extension;
            }

            return Path.Combine(fullDirectory, name);
        }

        /// <summary>
        /// Writes <paramref name="bitmap"/> as PNG to <paramref name="path"/> and creates its folder.
        /// .NET's file APIs take paths longer than MAX_PATH, GDI+'s own file access does not.
        /// </summary>
        public static void Save(Bitmap bitmap, string path)
        {
            ArgumentNullException.ThrowIfNull(bitmap);

            Directory.CreateDirectory(Path.GetDirectoryName(path));

            using var stream = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None);
            bitmap.Save(stream, ImageFormat.Png);
        }

        private static string Sanitize(string name)
        {
            var chars = name.ToCharArray();
            for (int i = 0; i < chars.Length; i++)
            {
                if (Array.IndexOf(InvalidChars, chars[i]) >= 0)
                    chars[i] = ' ';
            }

            return new string(chars);
        }
    }
}
