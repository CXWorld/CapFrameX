using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace CapFrameX.View.Controls
{
    /// <summary>Profile, undo, save, templates and the rarely used actions of the row overlay.</summary>
    public partial class OverlayProfileBar : UserControl
    {
        public OverlayProfileBar()
        {
            InitializeComponent();
        }

        private void OnOpenMenu(object sender, RoutedEventArgs e)
        {
            var button = (Button)sender;
            // A menu is no child of its button, so nothing hands the data context down.
            button.ContextMenu.DataContext = DataContext;
            button.ContextMenu.PlacementTarget = button;
            button.ContextMenu.Placement = PlacementMode.Bottom;
            button.ContextMenu.IsOpen = true;
        }
    }
}
