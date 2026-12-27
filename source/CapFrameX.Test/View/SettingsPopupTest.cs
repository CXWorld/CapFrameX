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
    }
}
