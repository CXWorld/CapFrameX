using System;
using System.Linq;
using CapFrameX.Contracts.Localization;
using CapFrameX.Test.View;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace CapFrameX.Test.Localization
{
    /// <summary>
    /// Texts that looked untidy or did not fit where they are shown.
    /// </summary>
    [STATestClass]
    [DoNotParallelize]
    public class InterfaceTextTest
    {
        [TestMethod]
        [DataRow("Core #1  Thread #1", "Core #1 Thread #1")]
        [DataRow("Core #12  (MHz)", "Core #12 (MHz)")]
        [DataRow("Core #1 ", "Core #1")]
        [DataRow("Core #7 E Thread #1", "Core #7 E Thread #1")]
        [DataRow("\"Total  War\" ready", "\"Total  War\" ready")]
        public void CoreName_HasNoGapWhereTheCoreTypeIsMissing(string name, string expected)
            => InLanguage("en", () => Assert.AreEqual(expected, CxLang.Instance.TranslateUiText(name)));

        [TestMethod]
        public void StutteringLegend_HasSingleSpaces()
            => InEveryLanguage(language =>
            {
                foreach (string key in new[] { "DataViewModel_Smooth01", "DataViewModel_LowFPS01", "DataViewModel_Stuttering01" })
                {
                    Assert.DoesNotContain("  ", CxLang.T(key), language);
                    Assert.DoesNotContain("： ", CxLang.T(key), language);
                }
            });

        [TestMethod]
        public void GpuLimitTime_IsTranslated()
            => InEveryLanguage(language =>
            {
                if (language != "en")
                    Assert.AreEqual(CxLang.T("EReportSensorName_GpuLoadLimit"), CxLang.Instance.TranslateUiText("GPU Limit Time (%)"), language);
            });

        [TestMethod]
        public void RecordedTime_FitsOnOneLineOfTheComparisonList()
            => InEveryLanguage(language =>
            {
                string text = CxLang.Format("ComparisonViewModel_FramesIn01", 16383, "108.01");
                Assert.IsLessThanOrEqualTo(167, RenderedView.TextWidth(text, 13), $"{language}: {text}");
            });

        [TestMethod]
        public void SearchHint_FitsInTheSmallestWindow()
            => InEveryLanguage(language =>
            {
                string text = CxLang.Format("ControlViewModel_SearchIn01Items", CxLang.T("ControlView_Captures"), 99);
                Assert.IsLessThanOrEqualTo(176, RenderedView.TextWidth(text, 12), $"{language}: {text}");
            });

        private static void InEveryLanguage(Action<string> check)
        {
            foreach (string language in CxLang.Instance.Languages.Select(option => option.Code).ToList())
                InLanguage(language, () => check(language));
        }

        private static void InLanguage(string language, Action check)
        {
            using var subscriptions = new CxLangSubscriptions();
            string previous = CxLang.Instance.UiLanguage;
            try
            {
                CxLang.Instance.SetUiLanguage(language);
                check();
            }
            finally
            {
                CxLang.Instance.SetUiLanguage(previous);
            }
        }
    }
}
