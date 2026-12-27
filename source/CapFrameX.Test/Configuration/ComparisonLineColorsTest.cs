using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using CapFrameX.Configuration;
using CapFrameX.Contracts.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Newtonsoft.Json;

namespace CapFrameX.Test.Configuration
{
    /// <summary>
    /// The 11th record of a comparison, and every later one, got a black line, which the dark theme hides.
    /// </summary>
    [TestClass]
    public class ComparisonLineColorsTest
    {
        private static readonly string[] FormerColors =
        [
            "#FF76B900", "#FFED1C24", "#FF0071C5", "#FFF17D20", "#FFFFB400", "#FF6400A0",
            "#FF9865EB", "#FF00FFFF", "#FFA0522D", "#FF0000CD", "#FF000000"
        ];

        [TestMethod]
        public void TheLastDefaultColor_ShowsOnTheDarkAndOnTheLightTheme()
        {
            var colors = Load(new MemorySettings()).ComparisonLineGraphColors;

            Assert.HasCount(11, colors);
            CollectionAssert.AreEqual(FormerColors.Take(10).ToList(), colors.Take(10).ToList());
            Assert.IsGreaterThanOrEqualTo(3, Contrast(colors[10], "#FF2B2B2B"));
            Assert.IsGreaterThanOrEqualTo(3, Contrast(colors[10], "#FFFFFFFF"));
        }

        // The first start stores the defaults, so every user has them in the settings file.
        [TestMethod]
        public void StoredFormerDefaults_GetTheNewColor()
        {
            var storage = new MemorySettings();
            storage.SetValue(nameof(IAppConfiguration.ComparisonLineGraphColors), FormerColors.ToList());

            var colors = Load(storage).ComparisonLineGraphColors;

            Assert.AreNotEqual("#FF000000", colors[10]);
            CollectionAssert.AreEqual(Load(new MemorySettings()).ComparisonLineGraphColors, colors);
        }

        [TestMethod]
        [DataRow(false)]
        [DataRow(true)]
        public void BlackChosenLater_Stays(bool firstSession)
        {
            var storage = new MemorySettings();
            if (!firstSession)
                storage.SetValue(nameof(IAppConfiguration.ComparisonLineGraphColors), FormerColors.ToList());
            Load(storage).ComparisonLineGraphColors = [.. FormerColors];

            Assert.AreEqual("#FF000000", Load(storage).ComparisonLineGraphColors[10]);
        }

        [TestMethod]
        public void AListThatCannotBeRead_DoesNotStopTheConfiguration()
        {
            var storage = new MemorySettings();
            storage.SetValue(nameof(IAppConfiguration.ComparisonLineGraphColors), new JsonReaderException());

            Assert.IsNotNull(Load(storage));
        }

        [TestMethod]
        public void ColorsTheUserChose_Stay()
        {
            var chosen = FormerColors.Reverse().ToList();
            var storage = new MemorySettings();
            storage.SetValue(nameof(IAppConfiguration.ComparisonLineGraphColors), chosen.ToList());

            CollectionAssert.AreEqual(chosen, Load(storage).ComparisonLineGraphColors);
        }

        private static IAppConfiguration Load(ISettingsStorage storage)
            => new CapFrameXConfiguration(NullLogger<CapFrameXConfiguration>.Instance, storage);

        private static double Contrast(string first, string second)
        {
            double a = Luminance(first), b = Luminance(second);
            return (Math.Max(a, b) + 0.05) / (Math.Min(a, b) + 0.05);
        }

        private static double Luminance(string color)
        {
            double Channel(int start)
            {
                double value = int.Parse(color.AsSpan(start, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture) / 255d;
                return value <= 0.04045 ? value / 12.92 : Math.Pow((value + 0.055) / 1.055, 2.4);
            }
            return 0.2126 * Channel(3) + 0.7152 * Channel(5) + 0.0722 * Channel(7);
        }

        private sealed class MemorySettings : ISettingsStorage
        {
            private readonly Dictionary<string, object> _values = [];
            public Task Load() => Task.CompletedTask;
            public T GetValue<T>(string key) => _values[key] is JsonException error ? throw error : (T)_values[key];
            public void SetValue(string key, object value) => _values[key] = value;
        }
    }
}
