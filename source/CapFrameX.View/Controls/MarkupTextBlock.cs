using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Markup;
using System.Xml;

namespace CapFrameX.View.Controls
{
    /// <summary>
    /// A <see cref="TextBlock"/> whose text may carry a small markup subset: <c>Bold</c>, <c>Italic</c>,
    /// <c>Underline</c>, <c>Span</c>, <c>LineBreak</c> and <c>Hyperlink NavigateUri="https://…"</c>.
    /// The text comes from the server (the app notification), so it is never handed to the XAML parser:
    /// XAML can instantiate any type, and the app runs elevated.
    /// </summary>
    [ContentProperty("MarkupText")]
    [Localizability(LocalizationCategory.Text)]
    public class MarkupTextBlock : TextBlock
    {
        public static readonly DependencyProperty MarkupTextProperty = DependencyProperty.Register(
            "MarkupText",
            typeof(string),
            typeof(MarkupTextBlock),
            new FrameworkPropertyMetadata(
                string.Empty,
                FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsRender,
                OnTextMarkupChanged));

        public MarkupTextBlock(string markupText)
        {
            MarkupText = markupText;
        }

        public MarkupTextBlock()
        {
        }

        [Localizability(LocalizationCategory.Text)]
        public string MarkupText
        {
            get { return (string)GetValue(MarkupTextProperty); }
            set { SetValue(MarkupTextProperty, value); }
        }

        private static void OnTextMarkupChanged(DependencyObject dependencyObject, DependencyPropertyChangedEventArgs e)
        {
            if (dependencyObject is MarkupTextBlock markupTextBlock)
            {
                markupTextBlock.Inlines.Clear();
                markupTextBlock.Inlines.Add(ParseMarkup(e.NewValue as string));
            }
        }

        /// <summary>
        /// Builds the inlines of <paramref name="markup"/>. Unknown elements keep their text, attributes
        /// other than an https <c>NavigateUri</c> are ignored, and text that is no well-formed markup is
        /// shown as it is.
        /// </summary>
        public static Inline ParseMarkup(string markup)
        {
            var root = new Span();
            if (string.IsNullOrEmpty(markup))
                return root;

            var settings = new XmlReaderSettings
            {
                DtdProcessing = DtdProcessing.Prohibit,
                XmlResolver = null,
                IgnoreComments = true,
                IgnoreProcessingInstructions = true
            };

            try
            {
                using (var reader = XmlReader.Create(new StringReader("<root>" + markup + "</root>"), settings))
                {
                    reader.MoveToContent();
                    AppendChildren(reader, root, insideHyperlink: false);
                }
            }
            catch (XmlException)
            {
                root = new Span(new Run(markup));
            }

            return root;
        }

        private static void AppendChildren(XmlReader reader, Span parent, bool insideHyperlink)
        {
            if (reader.IsEmptyElement)
                return;

            while (reader.Read())
            {
                switch (reader.NodeType)
                {
                    case XmlNodeType.EndElement:
                        return;
                    case XmlNodeType.Text:
                    case XmlNodeType.CDATA:
                    case XmlNodeType.SignificantWhitespace:
                    case XmlNodeType.Whitespace:
                        parent.Inlines.Add(new Run(reader.Value));
                        break;
                    case XmlNodeType.Element:
                        if (reader.LocalName == nameof(LineBreak))
                        {
                            parent.Inlines.Add(new LineBreak());
                            if (!reader.IsEmptyElement)
                                reader.Skip();
                            break;
                        }

                        var element = CreateElement(reader, insideHyperlink);
                        parent.Inlines.Add(element);
                        AppendChildren(reader, element, insideHyperlink || element is Hyperlink);
                        break;
                }
            }
        }

        private static Span CreateElement(XmlReader reader, bool insideHyperlink)
        {
            switch (reader.LocalName)
            {
                case nameof(Bold):
                    return new Bold();
                case nameof(Italic):
                    return new Italic();
                case nameof(Underline):
                    return new Underline();
                // WPF throws for a hyperlink inside another one.
                case nameof(Hyperlink) when !insideHyperlink:
                    var hyperlink = new Hyperlink();
                    if (TryGetHttpsUri(reader.GetAttribute(nameof(Hyperlink.NavigateUri)), out var uri))
                        hyperlink.NavigateUri = uri;
                    return hyperlink;
                default:
                    return new Span();
            }
        }

        public static bool TryGetHttpsUri(string value, out Uri uri)
        {
            return Uri.TryCreate(value, UriKind.Absolute, out uri) && uri.Scheme == Uri.UriSchemeHttps;
        }
    }
}
