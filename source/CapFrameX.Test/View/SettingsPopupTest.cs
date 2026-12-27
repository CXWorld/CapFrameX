using CapFrameX.View.Controls;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Threading;
using System.Xml.Linq;

namespace CapFrameX.Test.View
{
    [STATestClass]
    [DoNotParallelize]
    public class SettingsPopupTest
    {
        // Half of the settings were switches, the others check boxes, on one page.
        [TestMethod]
        public void OnOffSettings_AreSwitches()
        {
            var page = RenderedView.Load("ColorbarView.xaml", 1200, 100);
            var setting = new CheckBox { Style = (Style)((FrameworkElement)((Grid)page).Children[0]).Resources["SettingsCheckBox"] };
            var window = new Window { Content = setting, Left = -5000, WindowStyle = WindowStyle.None, ShowInTaskbar = false, ShowActivated = false };
            try
            {
                window.Show();
                // The switch of Material Design throws once its animation runs on a control without a width.
                setting.IsChecked = true;
                window.Dispatcher.Invoke(() => { }, DispatcherPriority.ContextIdle);

                Assert.AreEqual(34, setting.ActualWidth);
                Assert.IsNotNull(setting.FocusVisualStyle, "The position of the keyboard must stay visible.");
                Assert.AreEqual(AutomationControlType.CheckBox, UIElementAutomationPeer.CreatePeerForElement(setting).GetAutomationControlType());
            }
            finally
            {
                window.Close();
            }
        }

        [TestMethod]
        public void OnOffSettings_HaveTheNameOfTheirRow()
        {
            var boxes = RenderedView.Source("CapFrameX.View", "ColorbarView.xaml").Descendants().Where(element => element.Name.LocalName == "CheckBox").ToList();

            Assert.HasCount(10, boxes);
            foreach (var box in boxes)
            {
                string title = box.Parent.Descendants().First(element => element.Name.LocalName == "TextBlock").Attribute("Text").Value;
                Assert.AreEqual("{StaticResource SettingsCheckBox}", box.Attribute("Style")?.Value, title);
                Assert.AreEqual(title, box.Attribute("AutomationProperties.Name")?.Value);
            }
        }

        [TestMethod]
        public void HelpAndShowUpdate_UseTheirStyles()
        {
            var page = RenderedView.Source("CapFrameX.View", "ColorbarView.xaml").Descendants().ToList();

            Assert.IsTrue(page.Single(element => element.Name.LocalName == "RichTextBox").Descendants().Any(element => element.Name.LocalName == nameof(HelpTextFormatter)));
            Assert.AreEqual("{StaticResource ReadableOutlinedButton}", page.Single(element => element.Attribute("Click")?.Value == "ShowUpdate_Click").Attribute("Style")?.Value);
        }

        [TestMethod]
        [DataRow("")]
        [DataRow(".de")]
        [DataRow(".es")]
        [DataRow(".pt")]
        [DataRow(".ru")]
        [DataRow(".ko")]
        [DataRow(".zh")]
        public void HelpText_LooksLikeTheOtherSettings(string language)
        {
            var font = new FontFamily("Arial");
            var box = new Xceed.Wpf.Toolkit.RichTextBox { TextFormatter = new HelpTextFormatter(), FontFamily = font };

            // The second text stands for a change of the language.
            foreach (string file in new[] { "ChartControls.rtf", $"ChartControls{language}.rtf" })
                box.Text = File.ReadAllText(HelpFile(file));
            var document = box.Document;

            var paragraphs = document.Blocks.OfType<Paragraph>().ToList();
            Assert.HasCount(3, paragraphs, "A title, the list and a closing sentence.");
            Assert.AreEqual(TextAlignment.Left, paragraphs[0].TextAlignment);
            Assert.AreEqual(0, paragraphs[0].TextIndent);
            foreach (var run in paragraphs.SelectMany(Runs))
            {
                bool isTitle = paragraphs[0].Inlines.Contains(run) || Runs(paragraphs[0]).Contains(run);
                Assert.AreSame(font, run.FontFamily, run.Text);
                Assert.AreEqual(isTitle ? 14 : 12, run.FontSize, run.Text);
                Assert.IsEmpty(run.TextDecorations, run.Text);
            }
            Assert.IsTrue(Runs(paragraphs[0]).All(run => run.FontWeight == FontWeights.SemiBold));
            Assert.IsTrue(Runs(paragraphs[2]).All(run => run.FontWeight == FontWeights.Normal));
            Assert.IsFalse(paragraphs[2].Inlines.OfType<LineBreak>().Any(), "The closing sentence is one sentence.");
            Assert.AreEqual(9, Breaks(paragraphs[1]), "Ten lines.");
        }

        private static Run[] Runs(Paragraph paragraph)
            => paragraph.Inlines.SelectMany(inline => inline is Span span ? span.Inlines.OfType<Run>() : new[] { inline }.OfType<Run>()).ToArray();

        private static int Breaks(Paragraph paragraph)
            => paragraph.Inlines.Sum(inline => inline is Span span ? span.Inlines.OfType<LineBreak>().Count() : inline is LineBreak ? 1 : 0);

        private static string HelpFile(string name)
        {
            var directory = new DirectoryInfo(AppContext.BaseDirectory);
            while (!File.Exists(Path.Combine(directory.FullName, "CapFrameX.sln")))
                directory = directory.Parent;
            return Path.Combine(directory.FullName, "source", "CapFrameX", "HelpTexts", name);
        }
    }
}
