using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Controls;
using CapFrameX.Contracts.Localization;
using CapFrameX.Statistics.NetStandard.Contracts;
using MaterialDesignThemes.Wpf;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace CapFrameX.Test.View
{
    /// <summary>
    /// The lists for the second and third metric show the chosen name in full. Longer ones like
    /// "GPU Active 1% percentile" were cut off.
    /// </summary>
    [STATestClass]
    [DoNotParallelize]
    public class MetricNameWidthTest
    {
        private const double ArrowWidth = 24;

        [TestMethod]
        [DataRow("AggregationView.xaml")]
        [DataRow("CaptureView.xaml")]
        public void EveryMetricName_FitsInItsList(string view)
        {
            var names = MetricNames();
            var lists = RenderedView.Descendants<ComboBox>(RenderedView.Load(view, 1070, 780))
                .Where(list => HintAssist.GetHint(list) is "Second metric" or "Third metric").ToList();
            Assert.HasCount(2, lists);

            foreach (var list in lists)
            {
                double available = list.ActualWidth - ArrowWidth;
                var cut = names.Where(name => RenderedView.TextWidth(name, list.FontSize) > available).ToList();
                Assert.IsEmpty(cut, $"{HintAssist.GetHint(list)} has {available} px for: {string.Join(", ", cut)}");
            }
        }

        private static List<string> MetricNames()
        {
            string language = CxLang.Instance.UiLanguage;
            try
            {
                var names = new List<string>();
                foreach (var option in CxLang.Instance.Languages)
                {
                    CxLang.Instance.SetUiLanguage(option.Code);
                    names.AddRange(Enum.GetValues<EMetric>().Select(metric => CxLang.TranslateEnum(metric)));
                }
                return [.. names.Distinct()];
            }
            finally
            {
                CxLang.Instance.SetUiLanguage(language);
            }
        }
    }
}
