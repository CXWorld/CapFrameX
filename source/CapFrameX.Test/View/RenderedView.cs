using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Packaging;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;
using System.Windows.Media;
using System.Xml.Linq;
using MaterialDesignThemes.Wpf;

namespace CapFrameX.Test.View
{
    /// <summary>
    /// Lays out the XAML of a page with the styles of the app, but without its code-behind and view
    /// model, so a test can measure where the controls really end up.
    /// </summary>
    internal static class RenderedView
    {
        private static readonly XNamespace Xaml = "http://schemas.microsoft.com/winfx/2006/xaml";

        // The resources of App.xaml.
        private const string AppResources = """
            <ResourceDictionary xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                                xmlns:materialDesign="http://materialdesigninxaml.net/winfx/xaml/themes">
                <ResourceDictionary.MergedDictionaries>
                    <materialDesign:CustomColorTheme BaseTheme="Dark" PrimaryColor="#0271F9" SecondaryColor="Lime" />
                    <ResourceDictionary Source="pack://application:,,,/MaterialDesignThemes.Wpf;component/Themes/MaterialDesign3.Defaults.xaml" />
                    <ResourceDictionary Source="pack://application:,,,/CapFrameX.View;component/Styles/CxTextFields.xaml" />
                </ResourceDictionary.MergedDictionaries>
            </ResourceDictionary>
            """;

        public static FrameworkElement Load(string view, double width, double height)
        {
            _ = PackUriHelper.UriSchemePack;
            string folder = Path.Combine(RepositoryRoot(), "source", "CapFrameX.View");
            var page = Parse(folder, view);
            string codeBehind = File.ReadAllText(Path.Combine(folder, view + ".cs"));
            foreach (var element in page.DescendantsAndSelf())
            {
                element.Attributes().Where(attribute => attribute.Name == Xaml + "Class"
                    || attribute.Name.LocalName.StartsWith("ViewModelLocator.", StringComparison.Ordinal)
                    || codeBehind.Contains($"void {attribute.Value}(", StringComparison.Ordinal)).Remove();
            }

            page.Descendants().Where(element => element.Name.LocalName == "EventSetter" && element.Attribute("Handler") == null).Remove();

            XNamespace wpf = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";
            var appResources = XElement.Parse(AppResources);
            appResources.Elements().Single().Add(Parse(Path.Combine(RepositoryRoot(), "source", "CapFrameX", "Themes"), "CxToggleButton.xaml"));
            var root = new XElement(wpf + "Grid", new XElement(wpf + "Grid.Resources", appResources), page);
            var grid = (Grid)XamlReader.Parse(root.ToString());
            grid.Measure(new Size(width, height));
            grid.Arrange(new Rect(0, 0, width, height));
            grid.UpdateLayout();
            return grid;
        }

        public static XElement Source(string project, string file)
            => XElement.Load(Path.Combine(RepositoryRoot(), "source", project, file));

        public static double CentreOf(FrameworkElement element, FrameworkElement page)
            => element.TranslatePoint(new Point(0, element.ActualHeight / 2), page).Y;

        public static double TextWidth(string text, double size)
        {
            _ = PackUriHelper.UriSchemePack;
            return new FormattedText(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
                new Typeface((FontFamily)new MaterialDesignFontExtension().ProvideValue(null), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal),
                size, Brushes.Black, 1).Width;
        }

        public static IEnumerable<T> Descendants<T>(DependencyObject root) where T : DependencyObject
        {
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
            {
                var child = VisualTreeHelper.GetChild(root, i);
                if (child is T match)
                    yield return match;
                foreach (var descendant in Descendants<T>(child))
                    yield return descendant;
            }
        }

        // A dictionary loaded through its Source finds the styles it is based on only in an application,
        // so those of the views are put in its place.
        private static XElement Parse(string folder, string file)
        {
            string text = File.ReadAllText(Path.Combine(folder, file));
            var root = XElement.Parse(Regex.Replace(text, "\"clr-namespace:(CapFrameX\\.View[^\";]*)\"", "\"clr-namespace:$1;assembly=CapFrameX.View\""));
            foreach (var dictionary in root.Descendants().Where(element => element.Name.LocalName == "ResourceDictionary"
                && element.Attribute("Source") is { } source && !source.Value.StartsWith("pack:", StringComparison.Ordinal)).ToList())
            {
                dictionary.ReplaceWith(Parse(Path.GetDirectoryName(Path.Combine(folder, file)), dictionary.Attribute("Source").Value));
            }
            return root;
        }

        private static string RepositoryRoot()
        {
            var directory = new DirectoryInfo(AppContext.BaseDirectory);
            while (directory != null && !File.Exists(Path.Combine(directory.FullName, "CapFrameX.sln")))
                directory = directory.Parent;
            return directory?.FullName ?? throw new DirectoryNotFoundException("The repository was not found.");
        }
    }
}
