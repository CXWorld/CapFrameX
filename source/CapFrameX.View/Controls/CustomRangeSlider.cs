using MahApps.Metro.Controls;
using System.Windows;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace CapFrameX.View.Controls
{
    /// <summary>
    /// Bind <see cref="RangeSlider.LowerValue"/> and <see cref="RangeSlider.UpperValue"/> with
    /// UpdateSourceTrigger=Explicit. MahApps 3 writes the dragged value before it is limited to
    /// MinRange, and a binding that updates by itself hands exactly that to the view model: a start
    /// behind the end.
    /// </summary>
    public class CustomRangeSlider: RangeSlider
    {
        private bool _movedByKey;

        public CustomRangeSlider()
        {
            LowerValueChanged += (_, _) => UpdateSources();
            UpperValueChanged += (_, _) => UpdateSources();
            // Also when the value stays at its limit, or the unlimited one would return later.
            LowerThumbDragDelta += (_, _) => UpdateSources();
            UpperThumbDragDelta += (_, _) => UpdateSources();
            CentralThumbDragDelta += (_, _) => UpdateSources();
        }

        public Brush TrackColor
        {
            get { return (Brush)GetValue(TrackColorProperty); }
            set { SetValue(TrackColorProperty, value); }
        }

        public static readonly DependencyProperty TrackColorProperty =
                DependencyProperty.Register("TrackColor", typeof(Brush), typeof(CustomRangeSlider), new PropertyMetadata(null));

        protected override void OnKeyDown(KeyEventArgs e)
        {
            var wasHandled = e.Handled;
            base.OnKeyDown(e);

            if (e.Handled && !wasHandled)
            {
                _movedByKey = true;
                UpdateSources();
            }
        }

        /// <summary>The pages update their charts when a drag ends, so moving by key ends like one.</summary>
        protected override void OnKeyUp(KeyEventArgs e)
        {
            base.OnKeyUp(e);

            if (_movedByKey)
            {
                _movedByKey = false;
                RaiseEvent(new DragCompletedEventArgs(0, 0, false));
            }
        }

        private void UpdateSources()
        {
            UpdateSource(LowerValueProperty);
            UpdateSource(UpperValueProperty);
        }

        private void UpdateSource(DependencyProperty property)
        {
            var binding = GetBindingExpression(property);
            if (binding is null || !binding.IsDirty)
                return;

            SetValue(property, GetValue(property));
            binding.UpdateSource();
        }
    }
}
