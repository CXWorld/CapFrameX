using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using LibreHardwareMonitor.Hardware;
using LibreHardwareMonitor.Hardware.Motherboard;
using LibreHardwareMonitor.Hardware.Motherboard.Lpc;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace CapFrameX.Test.Sensor.Mainboard
{
    /// <summary>
    /// Measures the estimates for unknown boards on the known ones: every board of the tables is treated as if they
    /// did not have it.
    /// </summary>
    [TestClass]
    public class MainboardSensorEstimateTest
    {
        public TestContext TestContext { get; set; }

        [TestMethod]
        [DataRow(Manufacturer.Gigabyte, Chip.IT8689E, 0.95)]
        [DataRow(Manufacturer.Gigabyte, Chip.IT87952E, 0.9)]
        [DataRow(Manufacturer.ASUS, Chip.NCT6798D, 0.85)]
        [DataRow(Manufacturer.ASRock, Chip.NCT6798D, 0.85)]
        public void EstimatesAreMostlyRight(object manufacturer, object chip, double minimumShare)
        {
            var superIO = new FakeSuperIO((Chip)chip);
            var maker = (Manufacturer)manufacturer;
            var standard = MainboardSensorCatalog.GetInputs(superIO, maker, Model.Unknown, 0);
            var boards = MainboardSensorCatalog.GetOtherBoards(superIO, new MainboardIdentity(maker, Model.Unknown, string.Empty), 0, standard);
            var results = new List<(SensorType Type, string Actual, string Estimate)>();

            foreach (var board in boards)
            {
                var others = boards.Where(other => other.Model != board.Model).ToArray();
                foreach (var input in board.Inputs.Where(input => input.Type != SensorType.Voltage && !input.Hidden && !MainboardSensorNames.IsUnnamed(input.Name) && !MainboardSensorNames.IsRelayed(input.Name)))
                {
                    // PECI is named by the chip, the inputs after AUXTIN4 differ between the chips.
                    if (superIO.Chip == Chip.NCT6798D && input.Type == SensorType.Temperature && (input.Index < 1 || input.Index >= 8))
                        continue;

                    results.Add((input.Type,
                                 MainboardSensorNames.Unify(input.Type, input.Name),
                                 MainboardSensorCatalog.Estimate(others, input.Type, input.Index, board.Chipset, out _)));
                }
            }

            var failures = new List<string>();
            foreach (var type in results.GroupBy(result => result.Type))
            {
                var estimated = type.Where(result => result.Estimate != null).ToArray();
                int right = estimated.Count(result => Meaning(result.Actual) == Meaning(result.Estimate));
                TestContext.WriteLine($"{maker} {superIO.Chip} {type.Key}: {boards.Count} boards, {type.Count()} inputs, {estimated.Length} estimated, {right} right ({(estimated.Length == 0 ? 0 : 100.0 * right / estimated.Length):F1} %)");
                foreach (var wrong in estimated.Where(result => Meaning(result.Actual) != Meaning(result.Estimate)).GroupBy(result => $"{result.Estimate} is {result.Actual}").OrderByDescending(group => group.Count()).Take(8))
                    TestContext.WriteLine($"    {wrong.Count()} x {wrong.Key}");

                if (right < minimumShare * estimated.Length)
                    failures.Add($"{maker} {type.Key}: only {right} of {estimated.Length} estimates are right.");
            }

            Assert.AreEqual(0, failures.Count, string.Join(" ", failures));
        }

        /// <summary>
        /// +12 V and +5 V with the divider of the other boards of the maker. A divider that is not the one of the board has
        /// to show in the value: the power supply delivers 12 and 5 V, whatever the board makes of it.
        /// </summary>
        [TestMethod]
        [DataRow(Manufacturer.ASUS, 70)]
        [DataRow(Manufacturer.ASRock, 0)]
        [DataRow(Manufacturer.MSI, 0)]
        public void TheVoltagesOfThePowerSupplyAreRight(object manufacturer, int minimum)
        {
            var superIO = new FakeSuperIO(Chip.NCT6798D);
            var maker = (Manufacturer)manufacturer;
            var standard = MainboardSensorCatalog.GetInputs(superIO, maker, Model.Unknown, 0);
            var boards = MainboardSensorCatalog.GetOtherBoards(superIO, new MainboardIdentity(maker, Model.Unknown, string.Empty), 0, standard);
            int right = 0, rejected = 0;

            foreach (var board in boards)
            {
                var others = boards.Where(other => other.Model != board.Model).ToArray();
                foreach (var actual in board.Inputs.Where(input => input.Type == SensorType.Voltage && !input.Hidden && !MainboardSensorNames.IsUnnamed(input.Name)))
                {
                    var estimate = MainboardSensorCatalog.EstimateSupply(others, actual.Index, out string evidence);
                    if (estimate == null)
                        continue;

                    // What the board feeds into the chip, were it exact.
                    string name = MainboardSensorNames.Unify(actual.Type, actual.Name);
                    float nominal = name switch { "+12V" => 12, "+5V" => 5, _ => float.NaN };
                    float shown = nominal / (1 + (actual.Ri / actual.Rf)) * (1 + (estimate.Ri / estimate.Rf));
                    if (!MainboardSensorCatalog.IsSupply(estimate.Name, shown))
                    {
                        rejected++;
                        TestContext.WriteLine($"{board.Model} input {actual.Index}: {estimate.Name} would show {shown:F2} V ({evidence})");
                        continue;
                    }

                    Assert.AreEqual(name, estimate.Name, $"{board.Model} input {actual.Index}");
                    Assert.AreEqual(nominal, shown, 0.01f * nominal, $"{board.Model} input {actual.Index}");
                    right++;
                }
            }

            TestContext.WriteLine($"{maker}: {boards.Count} boards, {right} right, {rejected} rejected by their value");
            Assert.IsGreaterThanOrEqualTo(minimum, right);
            if (minimum == 0)
                Assert.AreEqual(0, right + rejected, "The dividers of this maker are different or too few boards are known.");
        }

        // "System" and "System #1" name the same place, and whether a header is also a pump header is a detail.
        private static string Meaning(string name) => Regex.Replace(name, @"( #1)?( / Pump)?$", string.Empty);
    }
}
