using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;

namespace BundleFerry.Desktop;

public partial class MainWindow
{
    private void ImportEdited(object sender, TextChangedEventArgs e)
    {
        if (ready && Importing) ResetImport();
    }

    private void ResetImport()
    {
        preview = null;
        ImportTitle.Text = "先预览，再写入";
        ImportNote.Text = "将在临时目录校验同步包，比较两端提交并检查合并冲突。确认导入后才会更新本地仓库。";
        ImportBox.Background = (Brush)FindResource("Pale");
        CopyAction.Visibility = Visibility.Collapsed;
        ClearSummary();
    }

    private async void TargetClick(object sender, RoutedEventArgs e) => await ChooseTarget();
    private Task ChooseTarget()
    {
        var path = SelectFolder(this, "选择接收更新的仓库或空文件夹", Input(TargetBox));
        if (path is not null) TargetBox.Text = path;
        return Task.CompletedTask;
    }

    private async void BundleClick(object sender, RoutedEventArgs e) => await ChooseBundle();
    private Task ChooseBundle()
    {
        var picker = new OpenFileDialog { Title = "选择 Git 同步包", Filter = "Git 同步包|*.bundle|所有文件|*.*" };
        if (picker.ShowDialog(this) == true) BundleBox.Text = picker.FileName;
        return Task.CompletedTask;
    }

    private async void ResetClick(object sender, RoutedEventArgs e) => await InspectPackage();

    private void ShowApproval(bool warning)
    {
        ImportBox.Background = warning ? new SolidColorBrush(Color.FromRgb(255, 244, 220)) : (Brush)FindResource("Pale");
        CopyAction.Visibility = Visibility.Visible;
    }

    private void CopyClick(object sender, RoutedEventArgs e)
    {
        try
        {
            Clipboard.SetText(ImportNote.Text + (preview is null ? "" : $"\nSHA-256  {preview.Package.Digest}"));
            Status("已复制详情");
        }
        catch (Exception ex) { Status(ex.Message, true); }
    }
}
