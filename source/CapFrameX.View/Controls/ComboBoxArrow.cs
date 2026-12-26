using System.Windows;
using System.Windows.Controls;

namespace CapFrameX.View.Controls
{
    /// <summary>
    /// Keeps the arrow of a list beside its text. MaterialDesign centres the arrow in the box, which only
    /// fits while the text is centred as well; the CxComboBox style anchors it to the underline.
    /// </summary>
    public static class ComboBoxArrow
    {
        public static readonly DependencyProperty FollowsTextProperty = DependencyProperty.RegisterAttached(
            "FollowsText", typeof(bool), typeof(ComboBoxArrow), new PropertyMetadata(false, OnFollowsTextChanged));

        public static bool GetFollowsText(DependencyObject element) => (bool)element.GetValue(FollowsTextProperty);

        public static void SetFollowsText(DependencyObject element, bool value) => element.SetValue(FollowsTextProperty, value);

        private static void OnFollowsTextChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        {
            if (d is not ComboBox list)
                return;

            list.SizeChanged -= OnSizeChanged;
            if ((bool)e.NewValue)
                list.SizeChanged += OnSizeChanged;
        }

        private static void OnSizeChanged(object sender, SizeChangedEventArgs e)
        {
            var list = (ComboBox)sender;
            if (list.Template?.FindName("InnerRoot", list) is not FrameworkElement text
                || list.Template.FindName("toggleButton", list) is not Control button
                || button.Template?.FindName("splitBorder", button) is not FrameworkElement arrow)
                return;

            // The arrow stays centred, in what the space above the text leaves of the box.
            double above = button.ActualHeight - text.ActualHeight - text.Margin.Top - text.Margin.Bottom;
            arrow.Margin = new Thickness(0, above > 0 ? above : 0, 0, 0);
        }
    }
}
