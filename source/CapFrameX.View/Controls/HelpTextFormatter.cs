using System.Collections;
using System.Linq;
using System.Windows;
using System.Windows.Documents;
using Xceed.Wpf.Toolkit;

namespace CapFrameX.View.Controls
{
    /// <summary>
    /// Shows the RTF of the chart help in the type of the settings around it. The files hold a title, the
    /// list of controls and a closing sentence, a paragraph each; bold labels stay.
    /// </summary>
    public sealed class HelpTextFormatter : ITextFormatter
    {
        private readonly RtfFormatter _rtf = new();

        public string GetText(FlowDocument document) => _rtf.GetText(document);

        public void SetText(FlowDocument document, string text)
        {
            _rtf.SetText(document, text);

            foreach (var paragraph in document.Blocks.OfType<Paragraph>())
            {
                ClearType(paragraph);
                paragraph.FontSize = 12;
                paragraph.LineHeight = 21;
                paragraph.Margin = new Thickness(0, 0, 0, 8);
                paragraph.TextIndent = 0;
                paragraph.TextAlignment = TextAlignment.Left;
            }

            if (document.Blocks.FirstBlock is Paragraph title)
            {
                title.FontSize = 14;
                new TextRange(title.ContentStart, title.ContentEnd).ApplyPropertyValue(TextElement.FontWeightProperty, FontWeights.SemiBold);
            }
        }

        private static void ClearType(TextElement element)
        {
            element.ClearValue(TextElement.FontFamilyProperty);
            element.ClearValue(TextElement.FontSizeProperty);
            element.ClearValue(Inline.TextDecorationsProperty);
            IEnumerable children = element is Paragraph paragraph ? paragraph.Inlines : element is Span span ? span.Inlines : null;
            foreach (TextElement child in children ?? Enumerable.Empty<TextElement>())
                ClearType(child);
        }
    }
}
