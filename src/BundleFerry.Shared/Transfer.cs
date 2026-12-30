using System.IO;
using BundleFerry.Core;

namespace BundleFerry.Desktop;

// The two native windows expose the same form controls. Only picker, layout and
// presentation details are platform specific. A review always precedes a write.
public partial class MainWindow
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

    private async Task Run<T>(string label, Func<Ferry, T> operation, Action<T> completed, bool cancel = true)
    {
        if (work is not null) return;
        using var source = new CancellationTokenSource();
        work = source;
        canCancel = cancel;
        ShowBusy(true, cancel);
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
            ShowBusy(false, false);
            UpdateButton();
        }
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
            ShowSourceState(repo.Dirty);
            updating = true;
            BranchList.ItemsSource = repo.Branches;
            BranchList.SelectedItem = previous is not null && repo.Branches.Contains(previous) ? previous :
                repo.Branches.Contains(repo.Current) ? repo.Current : repo.Branches[0];
            BranchList.IsEnabled = true;
            updating = false;
        });
        if (repository is not null) await ReadBranch();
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

    private async Task SavePackage(ExportPlan next)
    {
        var output = Input(OutputBox);
        await Run("正在打包提交并校验文件…", f => f.Export(next, Path.Combine(output, Presentation.FileNameFor(next))), result =>
        {
            Display("同步包已保存", $"{Path.GetFileName(result.Path)}\n{Presentation.Size(result.Size)}，共 {next.Count:N0} 个提交\n\n请将 .bundle 和 .sha256 一起带到另一台电脑。",
                "已生成 SHA-256 校验文件", next.Revisions, reveal: output);
            Log("导出", next.Repository, next.Branch, next.Tip, result.Path);
        });
    }

    private async Task InspectPackage()
    {
        ResetImport();
        var file = Input(BundleBox);
        var destination = Input(TargetBox);
        if (file.Length == 0) { await ChooseBundle(); return; }
        if (destination.Length == 0) { await ChooseTarget(); return; }
        await Run("正在校验同步包并比较提交…", f => f.PreviewImport(file, destination), ShowPreview);
    }

    private void ShowPreview(Preview review)
    {
        preview = review;
        var (title, note) = Presentation.Describe(review);
        ImportTitle.Text = review.Obstacle is null ? title : "请先处理本地仓库";
        ImportNote.Text = review.Obstacle ?? note;
        ShowApproval(review.Obstacle is not null || review.Mode == Integration.Conflicts);
        string check = review.Package.HasChecksum ? "SHA-256 校验通过" : "未附校验文件，请确认同步包来源";
        string details = review.IsNew ? $"共 {review.Ahead:N0} 个提交" :
            $"包中独有 {review.Ahead:N0} 个提交，本地独有 {review.Behind:N0} 个";
        details += $"\n收到 {review.Incoming[..9]}，文件 {Presentation.Size(review.Package.Size)}";
        if (review.Diff.Length > 0) details += "\n" + review.Diff;
        Display(review.Branch, details, check, review.Revisions, !review.Package.HasChecksum);
        if (review.Obstacle is not null) Status(review.Obstacle, true);
        else Status("预览完成，请核对分支和提交后再确认。");
    }

    private async Task ApplyPackage(Preview approved)
    {
        preview = null;
        await Run("正在更新本地仓库，请勿拔出 U 盘…", f => f.Apply(approved), result =>
        {
            ImportTitle.Text = "导入完成";
            ImportNote.Text = result.Message;
            ShowApproval(false);
            if (result.RecoveryRef is not null)
                ImportNote.Text += $"\n\n更新前的提交保存在 {result.RecoveryRef}";
            Log("导入", approved.Target, approved.Branch, approved.Incoming, approved.Package.Path);
            // Re-read the destination before the next return trip, including its new peer reference.
            SourceBox.Text = approved.Target;
            ResetSource();
            Display(approved.Branch, ImportNote.Text!, "已完成本次导入", approved.Revisions, reveal: approved.Target);
        }, cancel: false);
    }

    private void UpdateButton()
    {
        if (!ready) return;
        ShowRecheck(Importing && preview is not null);
        ActionButton.IsEnabled = !Importing || preview?.Obstacle is null;
        if (Importing)
        {
            ActionNote.Text = "预览不会修改目标仓库";
            ActionButton.Content = Presentation.Approval(preview?.Mode);
            return;
        }
        ActionNote.Text = plan is null ? "支持拖放文件夹和同步包" : $"本次将导出 {plan.Count:N0} 个提交";
        ActionButton.Content = Input(SourceBox).Length == 0 ? "选择本地仓库" :
            repository is null ? "读取分支" : plan is null ? "更新预览" :
            Input(OutputBox).Length == 0 ? "选择保存位置" : "导出同步包";
    }

    private async Task ExecuteAction()
    {
        if (Importing)
        {
            if (preview is null) await InspectPackage();
            else await ApplyPackage(preview);
        }
        else if (Input(SourceBox).Length == 0) await ChooseRepository();
        else if (repository is null) await ReadRepository();
        else if (plan is null) await UpdatePlan();
        else if (Input(OutputBox).Length == 0) await ChooseOutput();
        else await SavePackage(plan);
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

    internal string HistoryFile { get; set; } = Presentation.HistoryPath;

    private void Log(string action, string path, string name, string tip, string bundle)
    {
        try
        {
            Presentation.AppendHistory(HistoryFile, action, path, name, tip, bundle);
            Status(action + "完成，已保存至本机同步记录。");
        }
        catch (Exception e) { Status($"{action}成功，保存同步记录失败。\n{e.Message}", true); }
    }
}
