using CapFrameX.Contracts.Localization;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Media;

namespace CapFrameX.Test.View
{
    /// <summary>
    /// Roboto has no Chinese characters. Windows took them from a Japanese and a Traditional Chinese
    /// font, so one word had thick and thin characters.
    /// </summary>
    [STATestClass]
    [DoNotParallelize]
    public class ChineseFontTest
    {
        private const string ChineseFont = "Microsoft YaHei UI";

        [TestMethod]
        [DataRow(400)]
        [DataRow(500)]
        [DataRow(700)]
        public void ChineseTexts_UseOneFont(int weight)
        {
            if (!Fonts.SystemFontFamilies.Any(family => family.FamilyNames.Values.Contains(ChineseFont)))
                Assert.Inconclusive(ChineseFont + " is not installed.");

            var fonts = FontsOf(ChineseTexts(), weight);

            Assert.HasCount(1, fonts, string.Join(", ", fonts));
        }

        [TestMethod]
        public void LatinAndCyrillicTexts_StayInRoboto()
        {
            var fonts = FontsOf("Frametime distribution ñ ü ã Распределение", 400);

            Assert.HasCount(1, fonts);
            StringAssert.Contains(fonts.Single(), "Roboto");
        }

        private static string ChineseTexts()
        {
            string previous = CxLang.Instance.UiLanguage;
            try
            {
                CxLang.Instance.SetUiLanguage("zh");
                return string.Concat(new[] { "ColorbarView_CAPTURE", "DataView_NoRecordSelected", "ControlView_DirectoryIsEmptyRefreshDirectory" }
                    .Select(CxLang.T).SelectMany(text => text).Where(character => character >= '\u4e00' && character <= '\u9fff'));
            }
            finally
            {
                CxLang.Instance.SetUiLanguage(previous);
            }
        }

        private static List<string> FontsOf(string text, int weight)
        {
            // Pack URIs work once the class Application has been used.
            _ = Application.Current;
            var family = new FontFamily(new Uri("pack://application:,,,/"), RenderedView.Source("CapFrameX", "Shell.xaml").Attribute("FontFamily").Value);
            var visual = new DrawingVisual();
            using (var context = visual.RenderOpen())
            {
                context.DrawText(new FormattedText(text, CultureInfo.GetCultureInfo("en-US"), FlowDirection.LeftToRight,
                    new Typeface(family, FontStyles.Normal, FontWeight.FromOpenTypeWeight(weight), FontStretches.Normal), 14, Brushes.Black, 1), new Point());
            }
            return Runs(visual.Drawing).Select(run => run.GlyphTypeface.FamilyNames[CultureInfo.GetCultureInfo("en-US")]).Distinct().ToList();
        }

        private static IEnumerable<GlyphRun> Runs(Drawing drawing) => drawing switch
        {
            DrawingGroup group => group.Children.SelectMany(Runs),
            GlyphRunDrawing run => [run.GlyphRun],
            _ => []
        };
    }
}
