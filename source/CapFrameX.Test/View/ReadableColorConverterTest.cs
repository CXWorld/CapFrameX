using System.Windows.Media;
using CapFrameX.MVVM.Converter;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace CapFrameX.Test.View
{
    /// <summary>Names and values on the overlay page are drawn in the colors of the overlay, on a light or dark page.</summary>
    [TestClass]
    public class ReadableColorConverterTest
    {
        private static readonly SolidColorBrush Dark = new(Color.FromRgb(0x2D, 0x2D, 0x30));
        private static readonly SolidColorBrush Light = new(Color.FromRgb(0xED, 0xED, 0xED));

        [TestMethod]
        [DataRow("FFFFFFFF")]
        [DataRow("FFFFD700")]
        [DataRow("FF76B900")]
        [DataRow("FFED1C24")]
        [DataRow("00000000")]
        [DataRow("000080")]
        public void EveryColorCanBeRead(string color)
        {
            foreach (var background in new[] { Dark, Light })
                Assert.IsTrue(ReadableColorConverter.GetContrast(Convert(color, background), background.Color) >= ReadableColorConverter.MinimumContrast,
                    $"{color} on {background.Color} becomes {Convert(color, background)}");
        }

        [TestMethod]
        public void AReadableColorStaysAsItIs()
        {
            Assert.AreEqual(Color.FromRgb(0x76, 0xB9, 0x00), Convert("FF76B900", Dark));
            Assert.AreEqual(Color.FromRgb(0xED, 0x1C, 0x24), Convert("ED1C24", Light));
        }

        [TestMethod]
        [DataRow(null)]
        [DataRow("")]
        [DataRow("no color")]
        public void ABrokenColorDoesNotBreakThePage(string color)
            => Assert.AreEqual(Colors.White, Convert(color, Dark));

        private static Color Convert(string color, SolidColorBrush background)
            => ((SolidColorBrush)new ReadableColorConverter().Convert(new object[] { color, background }, typeof(Brush), null, null)).Color;
    }
}
