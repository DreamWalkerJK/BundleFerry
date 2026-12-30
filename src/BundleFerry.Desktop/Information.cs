using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace BundleFerry.Desktop;

public partial class MainWindow
{
    private void HistoryClick(object sender, RoutedEventArgs e)
    {
        try
        {
            Info("最近 100 次同步", Presentation.ReadHistory(HistoryFile));
        }
        catch (Exception ex) { Status(ex.Message, true); }
    }

    private void HelpClick(object sender, RoutedEventArgs e) => Info("使用说明", Presentation.Help(HistoryFile));

    private void Info(string title, string text)
    {
        var dialog = new Window
        {
            Owner = this, Title = title, Style = (Style)FindResource("Shell"),
            Width = 570, Height = Math.Min(562, Height - 30), MinWidth = 340, MinHeight = 280,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, ShowInTaskbar = false
        };
        var close = new Button { Content = "关闭", IsCancel = true, IsDefault = true,
            HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0) };
        close.Click += (_, _) => dialog.Close();
        var heading = new TextBlock { Text = title, FontWeight = FontWeights.SemiBold,
            FontSize = 20, Margin = new Thickness(0, 0, 0, 14) };
        var body = new TextBox { Style = null, FontSize = 14, IsReadOnly = true,
            TextWrapping = TextWrapping.Wrap, Text = text, BorderThickness = new Thickness(0),
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Foreground = (Brush)FindResource("Ink") };
        TextBlock.SetLineHeight(body, 23);
        var panel = new DockPanel { Margin = new Thickness(24, 20, 24, 18) };
        DockPanel.SetDock(heading, Dock.Top);
        DockPanel.SetDock(close, Dock.Bottom);
        panel.Children.Add(heading);
        panel.Children.Add(close);
        panel.Children.Add(body);
        dialog.Content = panel;
        dialog.ShowDialog();
    }
}
