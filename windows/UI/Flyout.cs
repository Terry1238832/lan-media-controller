using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using ContextMenu = System.Windows.Controls.ContextMenu;
using MenuItem = System.Windows.Controls.MenuItem;

namespace LanMediaController.UI;

internal static class Flyout
{
    internal static ContextMenu Create(System.Windows.Controls.Button button, PlacementMode placement) =>
        new()
        {
            PlacementTarget = button,
            Placement = placement,
            Background = new SolidColorBrush(System.Windows.Media.Color.FromRgb(21, 32, 53)),
            Padding = new Thickness(5),
            BorderThickness = new Thickness(1),
            BorderBrush = System.Windows.Media.Brushes.SlateGray,
            MinWidth = 174,
            FontSize = 14
        };

    internal static void Add(ContextMenu menu, MenuItem item)
    {
        item.Foreground = System.Windows.Media.Brushes.White;
        item.Padding = new Thickness(8);
        item.MouseEnter += (_, _) => item.Foreground = System.Windows.Media.Brushes.MidnightBlue;
        item.MouseLeave += (_, _) => item.Foreground = System.Windows.Media.Brushes.White;
        menu.Items.Add(item);
    }
}
