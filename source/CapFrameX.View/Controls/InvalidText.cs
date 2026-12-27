using System.Windows;
using System.Windows.Controls;

namespace CapFrameX.View.Controls
{
    /// <summary>
    /// For number boxes: a text that is no number gives way to the value in use when the box is left.
    /// WPF would keep the text and write its message, in the language of Windows, over what is below the box.
    /// </summary>
    public static class InvalidText
    {
        public static readonly DependencyProperty RestoresValueProperty = DependencyProperty.RegisterAttached(
            "RestoresValue", typeof(bool), typeof(InvalidText), new PropertyMetadata(false, OnRestoresValueChanged));

        public static bool GetRestoresValue(DependencyObject element) => (bool)element.GetValue(RestoresValueProperty);

        public static void SetRestoresValue(DependencyObject element, bool value) => element.SetValue(RestoresValueProperty, value);

        private static void OnRestoresValueChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        {
            if (d is not TextBox box)
                return;

            box.LostFocus -= OnLostFocus;
            DataObject.RemovePastingHandler(box, OnPasting);
            if ((bool)e.NewValue)
            {
                box.LostFocus += OnLostFocus;
                DataObject.AddPastingHandler(box, OnPasting);
                Validation.SetErrorTemplate(box, null);
            }
            else
            {
                box.ClearValue(Validation.ErrorTemplateProperty);
            }
        }

        // The binding takes a comma for a thousands separator and would read 15 from "1,5".
        private static void OnPasting(object sender, DataObjectPastingEventArgs e)
        {
            if (e.DataObject.GetData(DataFormats.UnicodeText) is string text && text.Contains(','))
                e.DataObject = new DataObject(DataFormats.UnicodeText, text.Replace(',', '.'));
        }

        private static void OnLostFocus(object sender, RoutedEventArgs e)
        {
            // Whether the binding has tried the text by now depends on which of the two handlers came first.
            var binding = ((TextBox)sender).GetBindingExpression(TextBox.TextProperty);
            if (binding != null && !binding.ValidateWithoutUpdate())
                binding.UpdateTarget();
        }
    }
}
