using System.Windows;
using System.Windows.Controls;

namespace BundleFerry.Desktop;

public partial class Route : UserControl
{
    public Route() => InitializeComponent();

    public void SetDirection(bool importing)
    {
        InArrow.Visibility = importing ? Visibility.Visible : Visibility.Collapsed;
        OutArrow.Visibility = importing ? Visibility.Collapsed : Visibility.Visible;
    }
}
