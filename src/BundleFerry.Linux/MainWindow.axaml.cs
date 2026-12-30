using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using BundleFerry.Core;

namespace BundleFerry.Desktop;

public partial class MainWindow : Window
{
    private IBrush Teal => (IBrush)Resources["Teal"]!;
    private IBrush Pale => (IBrush)Resources["Pale"]!;
    private IBrush Muted => (IBrush)Resources["Muted"]!;
    private static string Input(TextBox box) => (box.Text ?? "").Trim().Trim('"');

    public MainWindow()
    {
        InitializeComponent();
        AddHandler(DragDrop.DragOverEvent, DragOverWindow, RoutingStrategies.Tunnel);
        AddHandler(DragDrop.DropEvent, DropWindow, RoutingStrategies.Tunnel);
        Opened += Started;
        Closing += ClosingWindow;
    }

    private async void Started(object? sender, EventArgs e)
    {
        Opened -= Started;
        if (Screens.ScreenFromWindow(this) is { } screen)
        {
            Width = Math.Min(Width, screen.WorkingArea.Width / screen.Scaling);
            Height = Math.Min(Height, screen.WorkingArea.Height / screen.Scaling - 44);
        }
        foreach (var box in new[] { SourceBox, OutputBox, BundleBox, TargetBox })
            box.TextChanged += (_, _) =>
            {
                ToolTip.SetTip(box, box.Text);
                if (!box.IsFocused) box.CaretIndex = box.Text?.Length ?? 0;
            };
        ready = true;
        await Run("正在检查 Git 环境…", _ => GitInstallation.Version(), v =>
        {
            VersionLabel.Text = v;
            Status("已就绪，所有同步操作均在本机进行");
        });
        if (Environment.GetCommandLineArgs().Skip(1).FirstOrDefault() is { } path)
        {
            try { await HandlePath(Path.GetFullPath(path)); }
            catch (Exception ex) { Status(ex.Message, true); }
        }
    }

    private void Status(string message, bool failure = false)
    {
        error = failure ? message : null;
        StatusDot.Fill = failure ? Brushes.DarkOrange : Teal;
        StatusText.Text = message.Split('\n')[0];
        ToolTip.SetTip(StatusText, message);
        DetailButton.IsVisible = failure;
    }

    private void ShowBusy(bool busy, bool cancel)
    {
        Workspace.IsEnabled = !busy;
        BusyBar.IsVisible = busy;
        Stop.IsVisible = cancel;
    }

    private void CancelClick(object? sender, RoutedEventArgs e) => work?.Cancel();

    private void ClosingWindow(object? sender, WindowClosingEventArgs e)
    {
        if (work is null) return;
        e.Cancel = true;
        if (canCancel) work.Cancel();
        else Status("正在写入仓库，请等操作完成后关闭窗口。");
    }

    private void ModeChanged(object? sender, RoutedEventArgs e)
    {
        if (!ready) return;
        bool input = Importing;
        ExportForm.IsVisible = !input;
        ImportForm.IsVisible = input;
        Direction.Text = input ? "U 盘 → 本机" : "本机 → U 盘";
        InArrow.IsVisible = input;
        OutArrow.IsVisible = !input;
        WelcomeHeading.Text = input ? "从 U 盘接收代码" : "从本地仓库出发";
        WelcomeBody.Text = input ? "选择同步包和目标文件夹后，先查看两端提交的差异，再决定是否导入。"
            : "选择仓库后，在这里核对分支、提交数量和最近的变更。";
        StepsTitle.Text = input ? "收到更新后" : "第一次同步";
        StepA.Text = input ? "将同步包与校验文件放在同一目录。" : "将选定分支导出为完整包。";
        StepB.Text = input ? "选择空文件夹或对应的本地仓库。" : "把同步包和校验文件一起带到另一台电脑。";
        StepC.Text = input ? "预览提交，核对分支并确认导入。" : "选择「导入同步包」，还原到空文件夹。";
        Fields.ScrollToHome();
        ResetImport();
        if (!input && plan is not null) DisplayPlan(plan);
        Status("已就绪");
    }

    private void ShowRecheck(bool visible)
    {
        ResetPreview.IsVisible = visible;
        ActionNote.IsVisible = !visible;
    }

    private void ClearSummary()
    {
        Summary.IsVisible = false;
        Welcome.IsVisible = true;
        SideHeading.Text = "传输预览";
        folder = null;
        CommitList.ItemsSource = null;
        SideScroll.ScrollToHome();
        UpdateButton();
    }

    private void Display(string heading, string details, string check, Revision[] revisions,
        bool warning = false, string? reveal = null)
    {
        Welcome.IsVisible = false;
        Summary.IsVisible = true;
        SideHeading.Text = reveal is null ? "传输预览" : "同步结果";
        ReviewTitle.Text = heading;
        ReviewDetails.Text = details;
        CheckStatus.Text = check;
        CheckStatus.Foreground = warning ? Brushes.SaddleBrown : Teal;
        CheckStatus.IsVisible = check.Length > 0;
        Reveal.IsVisible = reveal is not null;
        folder = reveal;
        ListTitle.Text = revisions.Length == 0 ? "" : $"最近提交（{revisions.Length}）";
        CommitList.ItemsSource = revisions;
        SideScroll.ScrollToHome();
        UpdateButton();
    }

    private async Task ChooseFolder(TextBox box, string title)
    {
        try
        {
            var current = Input(box);
            var start = Directory.Exists(current) ? await StorageProvider.TryGetFolderFromPathAsync(current) : null;
            var picked = await StorageProvider.OpenFolderPickerAsync(new() { Title = title, SuggestedStartLocation = start });
            if (picked.FirstOrDefault()?.TryGetLocalPath() is { } path)
            {
                box.Text = path;
                if (box == SourceBox) await ReadRepository();
            }
        }
        catch (Exception ex) { Status("无法选择文件夹，可直接填写完整路径。\n" + ex.Message, true); }
    }

    private async Task ChooseBundle()
    {
        try
        {
            var files = await StorageProvider.OpenFilePickerAsync(new()
            {
                Title = "选择 Git 同步包",
                FileTypeFilter = [new("Git 同步包") { Patterns = ["*.bundle"] }, FilePickerFileTypes.All]
            });
            if (files.FirstOrDefault()?.TryGetLocalPath() is { } path) BundleBox.Text = path;
        }
        catch (Exception ex) { Status("无法选择文件，可直接填写完整路径。\n" + ex.Message, true); }
    }

    private Task ChooseRepository() => ChooseFolder(SourceBox, "选择本地 Git 仓库");
    private Task ChooseOutput() => ChooseFolder(OutputBox, "保存同步包和校验文件");
    private Task ChooseTarget() => ChooseFolder(TargetBox, "选择接收更新的仓库或空文件夹");

    private async void ActionClick(object? sender, RoutedEventArgs e) => await ExecuteAction();
    private async void BundleClick(object? sender, RoutedEventArgs e) => await ChooseBundle();
    private async void TargetClick(object? sender, RoutedEventArgs e) => await ChooseTarget();
    private async void OutputClick(object? sender, RoutedEventArgs e) => await ChooseOutput();
    private async void ResetClick(object? sender, RoutedEventArgs e) => await InspectPackage();

    private async void SourceClick(object? sender, RoutedEventArgs e) => await ChooseRepository();
    private async void RefreshClick(object? sender, RoutedEventArgs e) => await ReadRepository();
    private async void SourceKey(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) await ReadRepository();
    }

    private void SourceEdited(object? sender, TextChangingEventArgs e)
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
        BranchHint.IsVisible = true;
        BaseBox.Clear();
        ShowKind();
        SourceHint.Text = "只导出已提交的代码，工作区修改请先提交。";
        SourceHint.Foreground = Muted;
        updating = false;
        ClearSummary();
    }

    private void ShowSourceState(bool dirty)
    {
        SourceHint.Foreground = dirty ? Brushes.SaddleBrown : Teal;
        BranchHint.IsVisible = false;
    }

    private async void BranchChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (ready && !updating) await ReadBranch();
    }

    private void ShowKind()
    {
        bool incremental = Incremental.IsChecked == true;
        BasePanel.IsVisible = incremental;
        BaseHint.Text = incremental
            ? branch?.Peer is null ? "请输入对端已有的提交 ID。无法确认时请用完整包。" : "默认从上次收到的提交开始，也可填写对端已有的提交 ID。"
            : branch?.Pending == 0 ? "没有新增提交。如需重建另一端，可再次导出完整包。" : "包含所选分支的全部历史，适合首次同步。";
    }

    private async void KindChanged(object? sender, RoutedEventArgs e)
    {
        if (!ready || updating) return;
        ShowKind();
        plan = null;
        ClearSummary();
        if (branch is not null && (Incremental.IsChecked != true || Input(BaseBox).Length > 0)) await UpdatePlan();
    }

    private void BaseEdited(object? sender, TextChangingEventArgs e)
    {
        if (!ready || updating) return;
        plan = null;
        ClearSummary();
    }

    private async void BaseKey(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) await UpdatePlan();
    }

    private async void BaseClick(object? sender, RoutedEventArgs e) => await UpdatePlan();

    private void OutputEdited(object? sender, TextChangingEventArgs e)
    {
        if (ready && !Importing && plan is not null) DisplayPlan(plan);
        UpdateButton();
    }

    private void ImportEdited(object? sender, TextChangingEventArgs e)
    {
        if (ready && Importing) ResetImport();
    }

    private void ResetImport()
    {
        preview = null;
        ImportTitle.Text = "先预览，再写入";
        ImportNote.Text = "将在临时目录校验同步包，比较两端提交并检查合并冲突。确认导入后才会更新本地仓库。";
        ImportBox.Background = Pale;
        CopyAction.IsVisible = false;
        ClearSummary();
    }

    private void ShowApproval(bool warning)
    {
        ImportBox.Background = warning ? new SolidColorBrush(Color.FromRgb(255, 244, 220)) : Pale;
        CopyAction.IsVisible = true;
    }

    private async void CopyClick(object? sender, RoutedEventArgs e)
    {
        try
        {
            if (Clipboard is null) throw new InvalidOperationException("当前桌面没有可用的剪贴板。");
            await Clipboard.SetTextAsync(ImportNote.Text + (preview is null ? "" : $"\nSHA-256  {preview.Package.Digest}"));
            Status("已复制详情");
        }
        catch (Exception ex) { Status(ex.Message, true); }
    }

    private void DragOverWindow(object? sender, DragEventArgs e)
    {
        e.DragEffects = work is null && e.DataTransfer.Contains(DataFormat.File)
            ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    private async void DropWindow(object? sender, DragEventArgs e)
    {
        e.Handled = true;
        if (work is null && e.DataTransfer.TryGetFiles()?.ToArray() is [var item] &&
            item.TryGetLocalPath() is { } path)
            await HandlePath(path);
    }

    private void DetailClick(object? sender, RoutedEventArgs e) => Info("操作详情", error ?? "");
    private void RevealClick(object? sender, RoutedEventArgs e)
    {
        try
        {
            if (!Directory.Exists(folder)) throw new IOException("文件夹不可用，请检查 U 盘。");
            bool useGio = !File.Exists("/usr/bin/xdg-open") && File.Exists("/usr/bin/gio");
            var start = new ProcessStartInfo(useGio ? "/usr/bin/gio" : "xdg-open") { UseShellExecute = false };
            if (useGio) start.ArgumentList.Add("open");
            start.ArgumentList.Add(folder);
            Process.Start(start)?.Dispose();
        }
        catch (Exception ex) { Status(ex.Message, true); }
    }

    private void HistoryClick(object? sender, RoutedEventArgs e)
    {
        try
        {
            Info("最近 100 次同步", Presentation.ReadHistory(HistoryFile));
        }
        catch (Exception ex) { Status(ex.Message, true); }
    }

    private void HelpClick(object? sender, RoutedEventArgs e) => Info("使用说明", Presentation.Help(HistoryFile));

    private async void Info(string title, string text)
    {
        var close = new Button { Content = "关闭", IsCancel = true, HorizontalAlignment = HorizontalAlignment.Right };
        var body = new TextBox
        {
            Text = text, TextWrapping = TextWrapping.Wrap, AcceptsReturn = true,
            IsReadOnly = true, Margin = new Thickness(0, 0, 0, 16), LineHeight = 24
        };
        var panel = new Grid { RowDefinitions = new RowDefinitions("*,Auto"), Margin = new Thickness(20) };
        Grid.SetRow(close, 1);
        panel.Children.Add(body);
        panel.Children.Add(close);
        var dialog = new Window
        {
            FontFamily = FontFamily, Title = title, Content = panel, Icon = Icon,
            Width = 600, Height = Math.Min(560, Height - 30), MinWidth = 340, MinHeight = 280,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, ShowInTaskbar = false
        };
        close.Click += (_, _) => dialog.Close();
        await dialog.ShowDialog(this);
    }
}
