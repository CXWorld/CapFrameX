using System.Globalization;
using System.Linq;
using System.Xml.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace CapFrameX.Test.View
{
    /// <summary>
    /// The values of a table start below the first letter of their header. Header and cells take their
    /// left edge from two paddings, which had drifted apart by 3 to 5 px.
    /// </summary>
    [TestClass]
    public class TableHeaderAlignmentTest
    {
        private static readonly XNamespace Wpf = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";
        private static readonly XNamespace Xaml = "http://schemas.microsoft.com/winfx/2006/xaml";

        [TestMethod]
        [DataRow("AggregationView.xaml", 1)]
        [DataRow("CloudView.xaml", 1)]
        [DataRow("DataView.xaml", 2)]
        [DataRow("ReportView.xaml", 1)]
        [DataRow("SensorView.xaml", 2)]
        public void Values_StartBelowTheirHeader(string view, int tables)
        {
            var grids = RenderedView.Source("CapFrameX.View", view).Descendants(Wpf + "DataGrid").ToList();
            Assert.HasCount(tables, grids);

            foreach (var grid in grids)
            {
                double header = LeftOf(Assist(grid, "ColumnHeaderPadding"));
                double cell = LeftOf(CellStylePadding(grid) ?? Assist(grid, "CellPadding"));

                Assert.AreEqual(header, cell, $"{view}, {(string)grid.Attribute("ItemsSource")}: left edge of the cells");
            }
        }

        // A cell style with a template of its own replaces the padding of the table.
        private static string CellStylePadding(XElement grid)
            => (string)grid.Descendants(Wpf + "Style").SingleOrDefault(style => (string)style.Attribute(Xaml + "Key") == "CellStyle")
                ?.Elements(Wpf + "Setter").Single(setter => (string)setter.Attribute("Property") == "Padding").Attribute("Value");

        private static string Assist(XElement grid, string property)
            => (string)grid.Attributes().Single(attribute => attribute.Name.LocalName == "DataGridAssist." + property);

        private static double LeftOf(string thickness)
            => double.Parse(thickness.Split(' ', ',')[0], CultureInfo.InvariantCulture);
    }
}
