using System.Linq;
using System.Windows.Documents;
using CapFrameX.View.Controls;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace CapFrameX.Test.View
{
    /// <summary>
    /// The app notification comes from the server and is shown by the elevated app. It was parsed as
    /// XAML, which can create any object; it now only builds the inlines of a small markup subset.
    /// </summary>
    [STATestClass]
    public class MarkupTextBlockTest
    {
        [TestMethod]
        public void BuildsTheSupportedInlines()
        {
            var root = (Span)MarkupTextBlock.ParseMarkup(
                "New <Bold>version</Bold><LineBreak/><Hyperlink NavigateUri=\"https://www.capframex.com/\">Read more</Hyperlink>");

            var inlines = root.Inlines.ToList();
            Assert.AreEqual("New ", ((Run)inlines[0]).Text);
            Assert.IsInstanceOfType(inlines[1], typeof(Bold));
            Assert.IsInstanceOfType(inlines[2], typeof(LineBreak));
            Assert.AreEqual("https://www.capframex.com/", ((Hyperlink)inlines[3]).NavigateUri.AbsoluteUri);
        }

        [TestMethod]
        public void ObjectElementsOnlyKeepTheirText()
        {
            const string markup =
                "</Span><ObjectDataProvider xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' " +
                "MethodName='Start'>calc</ObjectDataProvider><Span>";

            var root = (Span)MarkupTextBlock.ParseMarkup(markup);

            Assert.AreEqual(markup, ((Run)root.Inlines.Single()).Text);
        }

        [TestMethod]
        public void UnknownElementsKeepTheirTextAndCreateNothing()
        {
            var root = (Span)MarkupTextBlock.ParseMarkup(
                "<ObjectDataProvider MethodName=\"Start\">calc</ObjectDataProvider>");

            var element = root.Inlines.Single();
            Assert.AreEqual(typeof(Span), element.GetType());
            Assert.AreEqual("calc", ((Run)((Span)element).Inlines.Single()).Text);
        }

        [TestMethod]
        public void HyperlinksOnlyKeepHttpsTargets()
        {
            foreach (var target in new[] { "file:///C:/Windows/System32/calc.exe", @"\\host\share\setup.exe", "http://example.com/", "search-ms:query=x" })
            {
                var root = (Span)MarkupTextBlock.ParseMarkup($"<Hyperlink NavigateUri=\"{target}\">link</Hyperlink>");

                Assert.IsNull(((Hyperlink)root.Inlines.Single()).NavigateUri, target);
            }
        }

        [TestMethod]
        [DataRow("<Hyperlink NavigateUri=\"https://a.invalid/\">one <Hyperlink NavigateUri=\"https://b.invalid/\">two</Hyperlink></Hyperlink>")]
        [DataRow("<Hyperlink NavigateUri=\"https://a.invalid/\">one <Bold><Hyperlink>two</Hyperlink></Bold></Hyperlink>")]
        public void AHyperlinkInsideAHyperlinkKeepsItsText(string markup)
        {
            // WPF refuses it with an InvalidOperationException.
            var root = (Span)MarkupTextBlock.ParseMarkup(markup);

            Assert.AreEqual("https://a.invalid/", ((Hyperlink)root.Inlines.Single()).NavigateUri.AbsoluteUri);
            Assert.AreEqual("one two", new TextRange(root.ContentStart, root.ContentEnd).Text);
        }

        [TestMethod]
        public void DocumentTypeDefinitionsAreRefused()
        {
            const string markup = "<!DOCTYPE x [<!ENTITY e SYSTEM \"file:///C:/Windows/win.ini\">]><Bold>&e;</Bold>";

            var root = (Span)MarkupTextBlock.ParseMarkup(markup);

            Assert.AreEqual(markup, ((Run)root.Inlines.Single()).Text);
        }
    }
}
