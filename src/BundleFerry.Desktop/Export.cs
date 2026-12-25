using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using BundleFerry.Core;

namespace BundleFerry.Desktop;

public partial class MainWindow
{
    private async void SourceClick(object sender, RoutedEventArgs e) => await ChooseRepository();
    private async void RefreshClick(object sender, RoutedEventArgs e) => await ReadRepository();
    private async void SourceKey(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) await ReadRepository();
    }

    private async Task ChooseRepository()
    {
        var path = SelectFolder(this, "选择本地 Git 仓库", Input(SourceBox));
        if (path is null) return;
        SourceBox.Text = path;
        await ReadRepository();
    }

    private void SourceEdited(object sender, TextChangedEventArgs e)
    {
        if (!ready) return;
        ResetSource();
    }

    private void ResetSource()
    {
        repository = null;
        branch = null;
        plan = null;
        updating = true;
        BranchList.ItemsSource = null;
        BranchList.IsEnabled = false;
        BranchHint.Visibility = Visibility.Visible;
        BaseBox.Clear();
        ShowKind();
        SourceHint.Text = "只导出已提交的代码，工作区修改请先提交。";
        SourceHint.Foreground = (Brush)FindResource("Muted");
        updating = false;
        ClearSummary();
    }

    private async Task ReadRepository()
    {
        var path = Input(SourceBox);
        var previous = BranchList.SelectedItem as string;
        ResetSource();
        await Run("正在读取本地仓库…", f => f.Inspect(path), repo =>
        {
            repository = repo;
            SourceHint.Text = repo.Dirty ? "有未提交的改动，这些文件不会进入同步包。" : "工作区干净，已读取本地分支。";
            SourceHint.Foreground = repo.Dirty ? Brushes.SaddleBrown : (Brush)FindResource("Teal");
            updating = true;
            BranchList.ItemsSource = repo.Branches;
            BranchList.SelectedItem = previous is not null && repo.Branches.Contains(previous) ? previous :
                repo.Branches.Contains(repo.Current) ? repo.Current : repo.Branches[0];
            BranchHint.Visibility = Visibility.Collapsed;
            BranchList.IsEnabled = true;
            updating = false;
        });
        if (repository is not null) await ReadBranch();
    }

    private async void BranchChanged(object sender, SelectionChangedEventArgs e)
    {
        if (ready && !updating) await ReadBranch();
    }

    private async Task ReadBranch()
    {
        if (repository is null || BranchList.SelectedItem is not string selected) return;
        branch = null;
        plan = null;
        ClearSummary();
        string path = repository.Path;
        await Run("正在比较对端进度…", f => f.Describe(path, selected), info =>
        {
            updating = true;
            branch = info;
            BaseBox.Text = info.Peer ?? "";
            if (info.Pending is > 0) Incremental.IsChecked = true;
            else Full.IsChecked = true;
            updating = false;
            ShowKind();
        });
        if (branch is not null) await UpdatePlan();
    }

    private void ShowKind()
    {
        bool incremental = Incremental.IsChecked == true;
        BasePanel.Visibility = Show(incremental);
        BaseHint.Text = incremental
            ? branch?.Peer is null ? "请输入对端已有的提交 ID。无法确认时请用完整包。" : "默认从上次收到的提交开始，也可填写对端已有的提交 ID。"
            : branch?.Pending == 0 ? "没有新增提交。如需重建另一端，可再次导出完整包。" : "包含所选分支的全部历史，适合首次同步。";
    }

    private async void KindChanged(object sender, RoutedEventArgs e)
    {
        if (!ready || updating) return;
        ShowKind();
        plan = null;
        ClearSummary();
        if (branch is not null && (Full.IsChecked == true || Input(BaseBox).Length > 0)) await UpdatePlan();
    }

    private void BaseEdited(object sender, TextChangedEventArgs e)
    {
        if (!ready || updating) return;
        plan = null;
        ClearSummary();
    }

    private async void BaseKey(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) await UpdatePlan();
    }

    private async void BaseClick(object sender, RoutedEventArgs e) => await UpdatePlan();

    private async Task UpdatePlan()
    {
        if (repository is null || branch is null) { await ReadRepository(); return; }
        var basis = Incremental.IsChecked == true ? Input(BaseBox) : null;
        string path = repository.Path;
        string selected = branch.Branch;
        plan = null;
        ClearSummary();
        await Run("正在生成提交预览…", f => f.Plan(path, selected, basis), DisplayPlan);
    }

    private void DisplayPlan(ExportPlan next)
    {
        plan = next;
        string label = next.Base is null ? "完整包" : "增量包";
        var range = next.Base is null ? $"最新提交  {next.Tip[..9]}" : $"提交范围  {next.Base[..9]} → {next.Tip[..9]}";
        Display(next.Branch, $"{label}，共 {next.Count:N0} 个提交\n{range}",
            next.Base is null ? "可在空文件夹还原" : $"接收端需包含 {next.Base[..9]}", next.Revisions);
    }

    private void OutputClick(object sender, RoutedEventArgs e) => ChooseOutput();
    private void ChooseOutput()
    {
        var selected = SelectFolder(this, "保存同步包和校验文件", Input(OutputBox));
        if (selected is not null) OutputBox.Text = selected;
    }

    private void OutputEdited(object sender, TextChangedEventArgs e)
    {
        if (ready && !Importing && plan is not null) DisplayPlan(plan);
        UpdateButton();
    }

    private static string FileNameFor(ExportPlan next)
    {
        var prefix = Path.GetFileName(next.Repository) + "-" + next.Branch;
        foreach (char c in Path.GetInvalidFileNameChars()) prefix = prefix.Replace(c, '-');
        string kind = next.Base is null ? "full" : "delta";
        if (prefix.Length > 80) prefix = prefix[..(char.IsHighSurrogate(prefix[79]) ? 79 : 80)];
        return $"{prefix}-{kind}-{DateTime.Now:yyyyMMdd-HHmmss}-{next.Tip[..9]}.bundle";
    }

    private async Task SavePackage(ExportPlan next)
    {
        var output = Input(OutputBox);
        await Run("正在打包提交并校验文件…", f => f.Export(next, Path.Combine(output, FileNameFor(next))), result =>
        {
            Display("同步包已保存", $"{Path.GetFileName(result.Path)}\n{Size(result.Size)}，共 {next.Count:N0} 个提交\n\n请将 .bundle 和 .sha256 一起带到另一台电脑。",
                "已生成 SHA-256 校验文件", next.Revisions, reveal: output);
            Log("导出", next.Repository, next.Branch, next.Tip, result.Path);
        });
    }
}
