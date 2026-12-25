using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using BundleFerry.Core;
using Microsoft.Win32;

namespace BundleFerry.Desktop;

public partial class MainWindow : Window
{
    private CancellationTokenSource? work;
    private bool canCancel;
    private bool ready;
    private bool updating;
    private string? folder;
    private string? error;
    private ExportPlan? plan;
    private Preview? preview;
    private BranchInfo? branch;
    private Repository? repository;
    private bool Importing => ImportTab.IsChecked == true;
    private static Visibility Show(bool condition) => condition ? Visibility.Visible : Visibility.Collapsed;
    private static string Input(TextBox box) => box.Text.Trim().Trim('"');

    public MainWindow()
    {
        InitializeComponent();
        Width = Math.Min(Width, SystemParameters.WorkArea.Width);
        Height = Math.Min(Height, SystemParameters.WorkArea.Height);
        MinHeight = Math.Min(MinHeight, Height);
        MinWidth = Math.Min(MinWidth, Width);
    }

    private async void Started(object sender, RoutedEventArgs e)
    {
        foreach (var pathInput in new[] { SourceBox, OutputBox, BundleBox, TargetBox })
        {
            pathInput.TextChanged += (_, _) => pathInput.Dispatcher.InvokeAsync(() =>
            {
                if (!pathInput.IsKeyboardFocused) pathInput.CaretIndex = pathInput.Text.Length;
            });
        }
        ready = true;
        await Run("正在检查 Git 环境…", _ => GitInstallation.Version(), v =>
        {
            VersionLabel.Text = v;
            Status("已就绪，所有同步操作均在本机进行");
        });
        if (Environment.GetCommandLineArgs().Skip(1).FirstOrDefault() is { } path)
            await HandlePath(path);
    }

    private void Status(string message, bool failure = false)
    {
        error = failure ? message : null;
        StatusDot.Fill = failure ? Brushes.DarkOrange : (Brush)FindResource("Teal");
        StatusText.Text = message.Split('\n')[0];
        StatusText.ToolTip = message;
        DetailButton.Visibility = Show(failure);
    }

    private async Task Run<T>(string label, Func<Ferry, T> operation, Action<T> completed, bool cancel = true)
    {
        if (work is not null) return;
        using var source = new CancellationTokenSource();
        work = source;
        canCancel = cancel;
        Workspace.IsEnabled = false;
        BusyBar.Visibility = Visibility.Visible;
        Stop.Visibility = Show(cancel);
        Status(label);
        try
        {
            var result = await Task.Run(() => operation(new Ferry(source.Token)));
            Status("已就绪");
            completed(result);
        }
        catch (OperationCanceledException) { Status("已取消操作"); }
        catch (Exception ex) { Status(ex.Message, true); }
        finally
        {
            work = null;
            BusyBar.Visibility = Stop.Visibility = Visibility.Collapsed;
            Workspace.IsEnabled = true;
            UpdateButton();
        }
    }

    private void CancelClick(object sender, RoutedEventArgs e) => work?.Cancel();

    private void ClosingWindow(object? sender, CancelEventArgs e)
    {
        if (work is null) return;
        e.Cancel = true;
        if (canCancel) work.Cancel();
        else Status("正在写入仓库，请等操作完成后关闭窗口。");
    }

    private void ModeChanged(object sender, RoutedEventArgs e)
    {
        if (!ready) return;
        bool input = Importing;
        ExportForm.Visibility = Show(!input);
        ImportForm.Visibility = Show(input);
        Direction.Text = input ? "U 盘 → 本机" : "本机 → U 盘";
        Sketch.SetDirection(input);
        WelcomeHeading.Text = input ? "从 U 盘接收代码" : "从本地仓库出发";
        WelcomeBody.Text = input ? "选择同步包和目标文件夹后，先查看两端提交的差异，再决定是否导入。"
            : "选择仓库后，在这里核对分支、提交数量和最近的变更。";
        StepsTitle.Text = input ? "收到更新后" : "第一次同步";
        StepA.Text = input ? "将同步包与校验文件放在同一目录。" : "将选定分支导出为完整包。";
        StepB.Text = input ? "选择空文件夹或对应的本地仓库。" : "把同步包和校验文件一起带到另一台电脑。";
        StepC.Text = input ? "预览提交，核对分支并确认导入。" : "选择「导入同步包」，还原到空文件夹。";
        Fields.ScrollToTop();
        ResetImport();
        if (!input && plan is not null) DisplayPlan(plan);
        Status("已就绪");
    }

    private void UpdateButton()
    {
        if (!ready) return;
        ResetPreview.Visibility = Show(Importing && preview is not null);
        ActionNote.Visibility = Show(!Importing || preview is null);
        ActionButton.IsEnabled = !Importing || preview?.Obstacle is null;
        if (Importing)
        {
            ActionNote.Text = "预览不会修改目标仓库";
            ActionButton.Content = preview?.Mode switch
            {
                Integration.Initialize => "创建本地仓库",
                Integration.Conflicts => "保存为待合并分支",
                Integration.UpToDate => "记录同步进度",
                Integration.NewBranch => "新建本地分支",
                Integration.FastForward => "确认快进",
                Integration.Merge => "确认合并",
                _ => "预览同步包"
            };
            return;
        }
        ActionNote.Text = plan is null ? "支持拖放文件夹和同步包" : $"本次将导出 {plan.Count:N0} 个提交";
        ActionButton.Content = Input(SourceBox).Length == 0 ? "选择本地仓库" :
            repository is null ? "读取分支" : plan is null ? "更新预览" :
            Input(OutputBox).Length == 0 ? "选择保存位置" : "导出同步包";
    }

    private void ClearSummary()
    {
        Summary.Visibility = Visibility.Collapsed;
        Welcome.Visibility = Visibility.Visible;
        SideHeading.Text = "传输预览";
        folder = null;
        CommitList.ItemsSource = null;
        SideScroll.ScrollToTop();
        UpdateButton();
    }

    private void Display(string heading, string details, string check, Revision[] revisions,
        bool warning = false, string? reveal = null)
    {
        Welcome.Visibility = Visibility.Collapsed;
        Summary.Visibility = Visibility.Visible;
        SideHeading.Text = reveal is null ? "传输预览" : "同步结果";
        ReviewTitle.Text = heading;
        ReviewDetails.Text = details;
        CheckStatus.Text = check;
        CheckStatus.Foreground = warning ? Brushes.SaddleBrown : (Brush)FindResource("Teal");
        CheckStatus.Visibility = Show(check.Length > 0);
        Reveal.Visibility = Show(reveal is not null);
        folder = reveal;
        ListTitle.Text = revisions.Length == 0 ? "" : $"最近提交（{revisions.Length}）";
        CommitList.ItemsSource = revisions;
        SideScroll.ScrollToTop();
        UpdateButton();
    }

    private static string? SelectFolder(Window owner, string title, string current)
    {
        var picker = new OpenFolderDialog { Title = title };
        if (Directory.Exists(current)) picker.InitialDirectory = current;
        return picker.ShowDialog(owner) == true ? picker.FolderName : null;
    }

    private async void ActionClick(object sender, RoutedEventArgs e)
    {
        if (Importing)
        {
            if (preview is null) await InspectPackage();
            else await ApplyPackage(preview);
        }
        else if (Input(SourceBox).Length == 0) await ChooseRepository();
        else if (repository is null) await ReadRepository();
        else if (plan is null) await UpdatePlan();
        else if (Input(OutputBox).Length == 0) ChooseOutput();
        else await SavePackage(plan);
    }

    private void DragOverWindow(object sender, DragEventArgs e)
    {
        e.Effects = work is null && e.Data.GetDataPresent(DataFormats.FileDrop)
            ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    private async void DropWindow(object sender, DragEventArgs e)
    {
        e.Handled = true;
        if (work is null && e.Data.GetData(DataFormats.FileDrop) is string[] { Length: 1 } files)
            await HandlePath(files[0]);
    }

    private async Task HandlePath(string path)
    {
        if (Directory.Exists(path))
        {
            if (Importing) TargetBox.Text = path;
            else { SourceBox.Text = path; await ReadRepository(); }
        }
        else if (path.EndsWith(".bundle", StringComparison.OrdinalIgnoreCase))
        {
            ImportTab.IsChecked = true;
            BundleBox.Text = path;
        }
    }

    private void DetailClick(object sender, RoutedEventArgs e) => Info("操作详情", error ?? "");
    private void RevealClick(object sender, RoutedEventArgs e)
    {
        try
        {
            if (!Directory.Exists(folder)) throw new IOException("文件夹不可用，请检查 U 盘。");
            var start = new ProcessStartInfo(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),
                "explorer.exe")) { UseShellExecute = false };
            start.ArgumentList.Add(folder);
            Process.Start(start)?.Dispose();
        }
        catch (Exception ex) { Status(ex.Message, true); }
    }
}
