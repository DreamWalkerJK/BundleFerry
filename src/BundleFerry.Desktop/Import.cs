using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using BundleFerry.Core;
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

    private void TargetClick(object sender, RoutedEventArgs e)
    {
        var path = SelectFolder(this, "选择接收更新的仓库或空文件夹", Input(TargetBox));
        if (path is not null) TargetBox.Text = path;
    }

    private void BundleClick(object sender, RoutedEventArgs e)
    {
        var picker = new OpenFileDialog { Title = "选择 Git 同步包", Filter = "Git 同步包|*.bundle|所有文件|*.*" };
        if (picker.ShowDialog(this) == true) BundleBox.Text = picker.FileName;
    }

    private async void ResetClick(object sender, RoutedEventArgs e) => await InspectPackage();

    private async Task InspectPackage()
    {
        ResetImport();
        var file = Input(BundleBox);
        var destination = Input(TargetBox);
        if (file.Length == 0) { BundleClick(this, new()); return; }
        if (destination.Length == 0) { TargetClick(this, new()); return; }
        await Run("正在校验同步包并比较提交…", f => f.PreviewImport(file, destination), ShowPreview);
    }

    private static string Size(long bytes) => bytes switch
    {
        >= 1048576 => $"{bytes / 1048576d:N1} MB",
        >= 1024 => $"{bytes / 1024d:N1} KB",
        _ => $"{bytes} B"
    };

    private void ShowPreview(Preview review)
    {
        preview = review;
        (string title, string note) = review.Mode switch
        {
            Integration.Initialize => ("将在目标文件夹创建仓库", $"检出 {review.Branch} 分支，保留包中的提交历史。"),
            Integration.NewBranch => ("将创建同名分支", $"新建 {review.Branch}，保留当前分支 {review.Current} 和工作区。"),
            Integration.FastForward => ("可以直接快进", $"将 {review.Branch} 从 {review.Tip![..9]} 更新到 {review.Incoming[..9]}，无需合并提交。"),
            Integration.Merge => ("双方都有新提交", $"预检未发现冲突。将在 {review.Branch} 创建合并提交，保留双方历史。"),
            Integration.UpToDate => ("已包含全部提交", "可记录本次收到的提交，用于下次反向导出增量包。"),
            _ => ("检测到合并冲突", $"将收到的提交放到独立分支 {review.ReviewBranch}，当前工作区保持原样。\n\n冲突文件\n" + string.Join("\n", review.Conflicts))
        };
        ImportTitle.Text = review.Obstacle is null ? title : "请先处理本地仓库";
        ImportNote.Text = review.Obstacle ?? note;
        if (review.Obstacle is not null || review.Mode == Integration.Conflicts)
            ImportBox.Background = new SolidColorBrush(Color.FromRgb(255, 244, 220));
        CopyAction.Visibility = Visibility.Visible;
        string check = review.Package.HasChecksum ? "SHA-256 校验通过" : "未附校验文件，请确认同步包来源";
        string details = review.IsNew ? $"共 {review.Ahead:N0} 个提交" :
            $"包中独有 {review.Ahead:N0} 个提交，本地独有 {review.Behind:N0} 个";
        details += $"\n收到 {review.Incoming[..9]}，文件 {Size(review.Package.Size)}";
        if (review.Diff.Length > 0) details += "\n" + review.Diff;
        Display(review.Branch, details, check, review.Revisions, !review.Package.HasChecksum);
        if (review.Obstacle is not null) Status(review.Obstacle, true);
        else Status("预览完成，请核对分支和提交后再确认。");
    }

    private async Task ApplyPackage(Preview approved)
    {
        await Run("正在更新本地仓库，请勿拔出 U 盘…", f => f.Apply(approved), result =>
        {
            preview = null;
            ImportTitle.Text = "导入完成";
            ImportNote.Text = result.Message;
            ImportBox.Background = (Brush)FindResource("Pale");
            if (result.RecoveryRef is not null)
                ImportNote.Text += $"\n\n更新前的提交保存在 {result.RecoveryRef}";
            Log("导入", approved.Target, approved.Branch, approved.Incoming, approved.Package.Path);
            // Re-read the destination before the next return trip, including its new peer reference.
            SourceBox.Text = approved.Target;
            ResetSource();
            Display(approved.Branch, ImportNote.Text, "已完成本次导入", approved.Revisions, reveal: approved.Target);
        }, cancel: false);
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
