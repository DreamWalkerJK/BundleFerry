using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace BundleFerry.Desktop;

public partial class MainWindow
{
    internal string HistoryFile { get; set; } = Path.Combine(Environment.GetFolderPath(
        Environment.SpecialFolder.LocalApplicationData), "BundleFerry", "history.txt");

    private void Log(string action, string path, string name, string tip, string bundle)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(HistoryFile)!);
            var entry = $"{DateTime.Now:yyyy-MM-dd HH:mm:ss}    {action}    {name}    {tip[..9]}\n{path}\n{bundle}\n\n";
            var recent = File.Exists(HistoryFile) ? File.ReadLines(HistoryFile).Take(396).ToArray() : [];
            File.WriteAllText(HistoryFile, entry + string.Join('\n', recent) + "\n");
            Status(action + "完成，已保存至本机同步记录。");
        }
        catch (Exception e) { Status($"{action}成功，保存同步记录失败。\n{e.Message}", true); }
    }

    private void HistoryClick(object sender, RoutedEventArgs e)
    {
        try
        {
            Info("最近 100 次同步", File.Exists(HistoryFile) ? File.ReadAllText(HistoryFile) :
                "还没有同步记录。\n\n成功导出或导入后，这里会显示本机的时间、分支、提交 ID 和文件位置。");
        }
        catch (Exception ex) { Status(ex.Message, true); }
    }

    private void HelpClick(object sender, RoutedEventArgs e) => Info("使用说明", """
        第一次从外网带到内网

        1. 先在外网的 Git 仓库里提交代码。选择「导出同步包」，选仓库根目录和分支，选「完整包」。
        2. 保存到 U 盘，带上 .bundle 和同名 .sha256 两个文件。
        3. 内网选择「导入同步包」，选中 .bundle 和空文件夹，预览后创建本地仓库。已有仓库请选择对应根目录。

        内网改完后带回外网

        提交代码后，在内网导出同一分支。工具会从上次收到的提交计算增量。外网导入并确认后，再从外网导出即可往返。缺少基点时可改用完整包。

        双方都改过代码

        可自动合并时会提示确认。遇到冲突时将收到的版本保存为独立分支，再在 IDE 中合并到目标分支。每次快进或合并前，旧提交保留在 refs/bundleferry/previous/分支名。

        范围和校验

        每包一个分支。完整包包含这个分支的可达历史，包括以前删除过的文件。工作区、未提交文件、独立的子模块仓库及 Git LFS 大文件需另行处理。请按单位规定传递允许交换的代码。

        校验文件用于发现复制错误。只导入可信来源的同步包。同步记录保存在本机 %LOCALAPPDATA%\BundleFerry。
        """);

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
