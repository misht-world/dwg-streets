using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace SimpleRoad.UI.Palette;

/// <summary>Палитра: улица и библиотека шаблонов. Вся логика — в <see cref="PaletteViewModel"/>.</summary>
public partial class PaletteView : UserControl
{
    public PaletteView()
    {
        InitializeComponent();
    }

    private void CommitOnEnter(object sender, KeyEventArgs e) => CrossSectionView.Commit(sender, e);

    /// <summary>«⋯» на плитке шаблона — то же меню, что по правой кнопке на плитке.</summary>
    private void OpenTileMenu(object sender, RoutedEventArgs e)
    {
        for (var node = sender as DependencyObject; node is not null; node = VisualTreeHelper.GetParent(node))
        {
            if (node is FrameworkElement { ContextMenu: { } menu } owner)
            {
                menu.PlacementTarget = owner;
                menu.Placement = PlacementMode.Bottom;
                menu.IsOpen = true;
                return;
            }
        }
    }
}
