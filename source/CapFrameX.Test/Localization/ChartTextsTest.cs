using CapFrameX.Contracts.Localization;
using CapFrameX.ViewModel.DataContext;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace CapFrameX.Test.Localization
{
    [TestClass]
    public class ChartTextsTest
    {
        [TestMethod]
        public void EveryTextOfTheAnalysisChartsIsTranslated()
        {
            string source = string.Concat(Directory.GetFiles(FindPlotBuilderFolder(), "*.cs").Select(File.ReadAllText));
            var texts = Regex.Matches(source, @"Translate\(""([^""]+)""\)").Select(match => match.Groups[1].Value)
                .Append("Recording time [s]").Append("Frametime [ms]").Append("Frametime distribution [%]")
                .Append("FPS [1/s]").Append("Percentage [%]").Distinct().ToList();
            Assert.IsTrue(texts.Count > 20, "The texts of the plot builders were not found.");

            string previous = CxLang.Instance.UiLanguage;
            try
            {
                // Every one of these texts differs from the English one in Russian.
                CxLang.Instance.SetUiLanguage("ru");
                foreach (string text in texts)
                    Assert.AreNotEqual(text, ChartTexts.Translate(text), $"'{text}' is not translated.");

                CxLang.Instance.SetUiLanguage("en");
                foreach (string text in texts)
                    Assert.AreEqual(text, ChartTexts.Translate(text));
            }
            finally
            {
                CxLang.Instance.SetUiLanguage(previous);
            }
        }

        private static string FindPlotBuilderFolder()
        {
            for (var folder = new DirectoryInfo(AppContext.BaseDirectory); folder != null; folder = folder.Parent)
            {
                string path = Path.Combine(folder.FullName, "source", "CapFrameX.Statistics.PlotBuilder");
                if (Directory.Exists(path))
                    return path;
            }
            throw new DirectoryNotFoundException("CapFrameX.Statistics.PlotBuilder");
        }
    }
}
