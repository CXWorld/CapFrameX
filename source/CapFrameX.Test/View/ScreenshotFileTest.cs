using System;
using System.Drawing;
using System.IO;
using System.Linq;
using CapFrameX.View;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace CapFrameX.Test.View
{
    /// <summary>
    /// The Analysis page names its screenshot after the record's game and comment. A long comment made
    /// the path longer than MAX_PATH, GDI+ refused to save it ("A generic error occurred in GDI+") and
    /// the button saved nothing, while the other pages, named after the page, kept working.
    /// </summary>
    [TestClass]
    public class ScreenshotFileTest
    {
        private static readonly DateTime Time = new DateTime(2026, 12, 16, 10, 11, 12);

        [TestMethod]
        public void AShortNameStaysAsBefore()
        {
            string path = ScreenshotFile.GetPath(@"D:\CX", Time, "Doom_1440p Ultra");

            Assert.AreEqual(@"D:\CX\CX_2026-12-16_10-11-12_Doom_1440p Ultra.png", path);
        }

        [TestMethod]
        public void CharactersAFileNameCannotHoldBecomeSpaces()
        {
            string path = ScreenshotFile.GetPath(@"D:\CX", Time, "S.T.A.L.K.E.R. 2_FG on/off: \"test\"?\r\nrun 2");

            Assert.AreEqual(@"D:\CX\CX_2026-12-16_10-11-12_S.T.A.L.K.E.R. 2_FG on off   test    run 2.png", path);
        }

        [TestMethod]
        public void ALongCommentIsCutSoThatThePathFitsMaxPath()
        {
            string directory = @"C:\Users\someone\OneDrive - Company\Documents\CapFrameX\Screenshots";
            string comment = string.Concat(Enumerable.Repeat("RTX 5090, DLSS Quality, FG 4x, Reflex on, ", 6));

            string path = ScreenshotFile.GetPath(directory, Time, "Cyberpunk 2077_" + comment);

            Assert.AreEqual(ScreenshotFile.MaxPathLength, path.Length);
            StringAssert.StartsWith(path, directory + @"\CX_2026-12-16_10-11-12_Cyberpunk 2077_RTX 5090");
            StringAssert.EndsWith(path, "Reflex on, RTX 5090, DLSS Quality,.png");
        }

        [TestMethod]
        public void TheCutDoesNotLeaveASpaceDotOrUnderscoreBeforeTheExtension()
        {
            string directory = @"D:\CX";
            int room = ScreenshotFile.MaxPathLength - (directory.Length + 1) - ".png".Length;
            string prefix = "CX_2026-12-16_10-11-12_";
            // The cut falls right after "end _.", which is trimmed to "end".
            string description = new string('a', room - prefix.Length - "end _.".Length) + "end _. tail that does not fit";

            string path = ScreenshotFile.GetPath(directory, Time, description);

            StringAssert.EndsWith(path, "end.png");
        }

        [TestMethod]
        public void ANameNeverExceedsTheLimitOfOnePathComponent()
        {
            string path = ScreenshotFile.GetPath(@"D:\", Time, new string('x', 400));

            Assert.AreEqual(ScreenshotFile.MaxFileNameLength, Path.GetFileName(path).Length);
            Assert.IsTrue(path.Length <= ScreenshotFile.MaxPathLength);
        }

        [TestMethod]
        public void TheCutDoesNotSplitASurrogatePair()
        {
            string directory = @"D:\CX";
            int room = ScreenshotFile.MaxPathLength - (directory.Length + 1) - ".png".Length;
            string prefix = "CX_2026-12-16_10-11-12_";
            // The emoji's high surrogate is the last character that fits, its low surrogate the first that does not.
            string description = new string('a', room - prefix.Length - 1) + "\U0001F3AE" + "rest";

            string path = ScreenshotFile.GetPath(directory, Time, description);

            Assert.IsFalse(char.IsHighSurrogate(path[path.Length - ".png".Length - 1]), "A lone high surrogate before the extension.");
            Assert.AreEqual(ScreenshotFile.MaxPathLength - 1, path.Length);
        }

        [TestMethod]
        public void AFolderTooDeepForAnyDescriptionKeepsTheTimeStamp()
        {
            string directory = @"D:\" + new string('d', 250);

            string path = ScreenshotFile.GetPath(directory, Time, "Doom_comment");

            Assert.AreEqual(Path.Combine(directory, "CX_2026-12-16_10-11-12.png"), path);
        }

        [TestMethod]
        public void TheOtherPagesKeepTheirNames()
        {
            string path = ScreenshotFile.GetPath(@"D:\CX", Time, "Comparison");

            Assert.AreEqual(@"D:\CX\CX_2026-12-16_10-11-12_Comparison.png", path);
        }

        [TestMethod]
        public void SaveWritesAPngIntoAFolderLongerThanMaxPathAndCreatesIt()
        {
            string root = Path.Combine(Path.GetTempPath(), "CfxScreenshotTest_" + Guid.NewGuid().ToString("N"));
            string directory = Path.Combine(root, new string('a', 120), new string('b', 120));
            try
            {
                string path = ScreenshotFile.GetPath(directory, Time, "Doom_comment");
                Assert.IsTrue(path.Length > ScreenshotFile.MaxPathLength, "The test needs a path beyond MAX_PATH.");

                using (var bitmap = new Bitmap(4, 3))
                {
                    bitmap.SetPixel(1, 1, Color.FromArgb(255, 2, 113, 249));
                    ScreenshotFile.Save(bitmap, path);
                }

                Assert.IsTrue(File.Exists(path));
                using var stream = File.OpenRead(path);
                using var saved = new Bitmap(stream);
                Assert.AreEqual(4, saved.Width);
                Assert.AreEqual(3, saved.Height);
                Assert.AreEqual(Color.FromArgb(255, 2, 113, 249).ToArgb(), saved.GetPixel(1, 1).ToArgb());
                Assert.AreEqual(System.Drawing.Imaging.ImageFormat.Png.Guid, saved.RawFormat.Guid);
            }
            finally
            {
                if (Directory.Exists(root))
                    Directory.Delete(root, recursive: true);
            }
        }
    }
}
