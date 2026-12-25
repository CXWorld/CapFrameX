using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using MaterialDesignThemes.Wpf;

namespace CapFrameX.View.Controls
{
    /// <summary>Profile, undo, save, templates and the rarely used actions of the row overlay.</summary>
    public partial class OverlayProfileBar : UserControl
    {
        public OverlayProfileBar()
        {
            InitializeComponent();
            foreach (var button in new[] { TemplateButton, MoreButton })
            {
                button.ContextMenu.PlacementTarget = button;
                button.ContextMenu.Placement = PlacementMode.Custom;
                button.ContextMenu.CustomPopupPlacementCallback = (menu, target, _) => PlaceMenu(button, menu, target);
            }
        }

        private void OnOpenMenu(object sender, RoutedEventArgs e)
        {
            var button = (Button)sender;
            // A menu is no child of its button, so nothing hands the data context down.
            button.ContextMenu.DataContext = DataContext;
            button.ContextMenu.IsOpen = true;
        }

        // Below the button and level with its right edge: the buttons stand at the right end of the page, and a
        // menu that starts at their left edge leaves the window. The sizes are in pixels of the screen.
        private static CustomPopupPlacement[] PlaceMenu(Button button, Size menu, Size target)
        {
            const double shadow = 8, gap = 4;
            double scale = VisualTreeHelper.GetDpi(button).DpiScaleX;
            return [new(new Point(target.Width - menu.Width + shadow * scale, target.Height + (gap - shadow) * scale), PopupPrimaryAxis.Vertical)];
        }

        // MDIX gives a submenu the color of the cards and moves it up by the 16 px that its own menus have above the first item.
        private void OnSubmenuItemLoaded(object sender, RoutedEventArgs e)
        {
            var item = (MenuItem)sender;
            item.ApplyTemplate();
            if (item.Template.FindName("PART_Popup", item) is not Popup { Child: Border surface } popup)
                return;
            surface.SetResourceReference(Border.BackgroundProperty, "Cx.Brush.Floating.Background");
            surface.SetResourceReference(Border.BorderBrushProperty, "Cx.Brush.Floating.Border");
            surface.BorderThickness = new Thickness(1);
            surface.CornerRadius = new CornerRadius(4);
            popup.VerticalOffset = -MenuAssist.GetMenuItemsPresenterMargin(item).Top - surface.BorderThickness.Top;
        }
    }
}
