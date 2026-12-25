namespace BundleFerry.Core;

public sealed partial class Ferry
{
    public Receipt Apply(Preview preview)
    {
        if (preview.Obstacle is not null) throw new SyncException(preview.Obstacle);
        token.ThrowIfCancellationRequested();
        // Re-open and lock the reviewed file for the complete operation, including unbundle.
        using var file = File.OpenRead(preview.Package.Path);
        var verified = VerifyFile(file);
        if (verified != preview.Package)
            throw new SyncException("同步包或校验文件已变化，请重新预览。");
        if (preview.IsNew) return Initialize(preview);

        var local = Open(preview.Target);
        var git = new Git(local.Path); // writes must finish, including checkout and ref updates
        string branch = CheckBranch(git, preview.Branch);
        if (ReadHead(git, file.Name) != (branch, preview.Incoming))
            throw new SyncException("包中的分支已变化。请重新预览。");
        CheckTarget(git, preview);
        ReadObjects(git, file.Name, preview.Incoming);
        CheckTarget(git, preview);
        string message;
        string? backup = null;
        switch (preview.Mode)
        {
            case Integration.Conflicts:
                var name = preview.ReviewBranch;
                if (Resolve(git, Head(name)) != preview.Incoming)
                    git.Run("branch", "--no-track", name, preview.Incoming);
                message = $"已保存到 {name}。当前分支未合并。请在 IDE 中将此分支合入 {branch}，解决冲突并提交。";
                break;
            case Integration.NewBranch:
                git.Run("branch", "--no-track", branch, preview.Incoming);
                message = $"已新建 {branch}，当前仍是 {preview.Current}。请在 IDE 中切换分支查看。";
                break;
            case Integration.UpToDate:
                message = "当前分支已包含包中全部提交，已记录对端进度。";
                break;
            case Integration.Merge:
            case Integration.FastForward:
                backup = preview.Backup!;
                git.Run("update-ref", backup, preview.Tip!);
                bool merge = preview.Mode == Integration.Merge;
                var result = merge
                    ? git.Try("merge", "--no-ff", "--no-edit", "--no-overwrite-ignore", "--no-autostash",
                        "-m", $"Merge offline updates into {branch}", preview.Incoming)
                    : git.Try("merge", "--ff-only", "--no-overwrite-ignore", "--no-autostash", preview.Incoming);
                if (result.Code != 0)
                {
                    bool merging = Resolve(git, "MERGE_HEAD") is not null;
                    string hint = merging ? "请在 IDE 中完成合并，或使用 git merge --abort 中止。" : "请查看 Git 状态后重试。";
                    throw new SyncException($"Git 未能完成同步。{hint}\n原提交记录在 {backup}\n{result.Error}\n{result.Output}".Trim());
                }
                message = merge ? $"已合并到 {branch}，两端的提交都已保留。" : $"已快进 {branch}，接收 {preview.Ahead} 个提交。";
                break;
            default: throw new SyncException("导入状态已失效。请重新预览。");
        }

        return RecordPeer(git, preview, message, backup);
    }

    private static void CheckTarget(Git git, Preview preview)
    {
        if (InProgress(git) is { } busy) throw new SyncException(busy);
        if (Current(git) != preview.Current || Resolve(git, "HEAD") != preview.Tip ||
            (preview.Mode != Integration.NewBranch && preview.Branch != preview.Current))
            throw new SyncException("目标分支或提交已变化，请重新预览。");
        if (preview.Mode is Integration.Merge or Integration.FastForward && Dirty(git))
            throw new SyncException("目标工作区有变化。请先提交或 stash，再重新预览。");
    }

    private static Receipt RecordPeer(Git git, Preview preview, string message, string? backup = null)
    {
        try
        {
            string reference = Peer(preview.Branch);
            var previous = Resolve(git, reference);
            if (previous is null || !IsAncestor(git, preview.Incoming, previous))
                git.Run("update-ref", reference, preview.Incoming);
        }
        catch (SyncException e)
        {
            message += $"\n未能保存增量基点，请下次导出完整包。\n{e.Message}";
        }
        return new Receipt(message, backup);
    }

    private static Receipt Initialize(Preview preview)
    {
        var path = preview.Target;
        if (File.Exists(path) || (Directory.Exists(path) && Directory.EnumerateFileSystemEntries(path).Any()))
            throw new SyncException("目标文件夹已经有内容。请重新选择空文件夹。");
        Directory.CreateDirectory(path);
        var git = new Git(path);
        string branch = CheckBranch(git, preview.Branch);
        if (ReadHead(git, preview.Package.Path) != (branch, preview.Incoming))
            throw new SyncException("包中的分支已变化。请重新预览。");
        if (Directory.EnumerateFileSystemEntries(path).Any())
            throw new SyncException("目标文件夹已经有内容。请重新预览。");
        git.Run("init", "--quiet", "--initial-branch=" + branch,
            "--object-format=" + (preview.Incoming.Length == 64 ? "sha256" : "sha1"));
        ReadObjects(git, preview.Package.Path, preview.Incoming);
        git.Run("switch", "-c", branch, preview.Incoming);
        return RecordPeer(git, preview, $"已创建本地仓库，检出 {branch} 分支。");
    }
}
