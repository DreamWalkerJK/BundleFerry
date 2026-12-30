using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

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

    private void ShowSourceState(bool dirty)
    {
        SourceHint.Foreground = dirty ? Brushes.SaddleBrown : (Brush)FindResource("Teal");
        BranchHint.Visibility = Visibility.Collapsed;
    }

    private async void BranchChanged(object sender, SelectionChangedEventArgs e)
    {
        if (ready && !updating) await ReadBranch();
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

    private async void OutputClick(object sender, RoutedEventArgs e) => await ChooseOutput();
    private Task ChooseOutput()
    {
        var selected = SelectFolder(this, "保存同步包和校验文件", Input(OutputBox));
        if (selected is not null) OutputBox.Text = selected;
        return Task.CompletedTask;
    }

    private void OutputEdited(object sender, TextChangedEventArgs e)
    {
        if (ready && !Importing && plan is not null) DisplayPlan(plan);
        UpdateButton();
    }
}
