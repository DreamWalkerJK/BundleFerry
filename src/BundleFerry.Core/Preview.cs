using System.Text;

namespace BundleFerry.Core;

public sealed partial class Ferry
{
    // A temporary object store can see the destination's commits through alternates.
    // Bundle objects and merge-tree's synthetic trees disappear with the preview.
    public Preview PreviewImport(string input, string destination)
    {
        string target = Absolute(destination);
        string path = Absolute(input);
        if (!File.Exists(path)) throw new SyncException("同步包不可用。请检查 U 盘或重新选择文件。");
        if (File.Exists(target)) throw new SyncException("请选择文件夹作为目标。");
        bool fresh = !Directory.Exists(target) || !Directory.EnumerateFileSystemEntries(target).Any();
        using var file = File.OpenRead(path);
        var package = VerifyFile(file);
        var scratch = Directory.CreateTempSubdirectory("BundleFerry-");
        try
        {
            var git = new Git(scratch.FullName, token);
            var (branch, incoming) = ReadHead(git, path);
            git.Run("init", "--quiet", "--bare", "--initial-branch=baseline",
                "--object-format=" + (incoming.Length == 64 ? "sha256" : "sha1"));

            if (fresh)
            {
                ReadObjects(git, path, incoming);
                return new(package, target, branch, incoming, null, null, Integration.Initialize,
                    Count(git, null, incoming), 0, Recent(git, incoming), [], "", null, true);
            }

            var local = Open(target);
            var current = Current(local);
            var tip = Resolve(local, "HEAD");
            if (tip is null)
                throw new SyncException("目标仓库没有本地提交。首次同步请选择空文件夹。");
            if (current is null) throw new SyncException("目标处于分离头指针状态。请先切换到本地分支。");
            bool different = current != branch;
            if (different && Resolve(local, Head(branch)) is not null)
                throw new SyncException($"包中是 {branch} 分支，当前是 {current}。请在目标仓库切换到 {branch} 后再预览。");

            string objects = local.Run("rev-parse", "--path-format=absolute", "--git-path", "objects");
            if (objects.Contains('\n') || objects.Contains('\r'))
                throw new SyncException("请使用不带换行符的仓库路径。");
            if (OperatingSystem.IsWindows()) objects = objects.Replace('\\', '/');
            File.WriteAllText(Path.Combine(scratch.FullName, "objects", "info", "alternates"),
                objects + "\n", new UTF8Encoding(false));
            git.Run("update-ref", "refs/heads/baseline", tip);
            ReadObjects(git, path, incoming);
            var common = git.Try("merge-base", tip, incoming);
            if (common.Code == 1) throw new SyncException("两个仓库没有共同历史。请确认目标项目，或选空目录单独还原。");
            var ancestor = common.Get();
            int ahead = Count(git, tip, incoming);
            int behind = Count(git, incoming, tip);
            var mode = different ? Integration.NewBranch : ahead == 0 ? Integration.UpToDate :
                behind == 0 ? Integration.FastForward : Integration.Merge;
            string[] conflicts = [];
            if (mode == Integration.Merge)
            {
                var merge = git.Try("merge-tree", "--write-tree", "--name-only", "-z", tip, incoming);
                if (merge.Code == 1)
                {
                    mode = Integration.Conflicts;
                    conflicts = merge.Output.Split('\0').Skip(1).TakeWhile(s => s.Length > 0).ToArray();
                }
                else merge.Get();
            }
            string? blocked = InProgress(local);
            if (blocked is null && mode is Integration.FastForward or Integration.Merge && Dirty(local))
                blocked = "目标仓库有未提交或未跟踪的文件。请先提交或暂存到 stash，再重新预览。";
            if (blocked is null && mode == Integration.Merge && local.Try("var", "GIT_AUTHOR_IDENT").Code != 0)
                blocked = "合并需要 Git 用户名和邮箱，请先配置 user.name 和 user.email。";
            string diff = git.Run("diff", "--no-ext-diff", "--shortstat", ancestor, incoming, "--").Trim();
            return new(package, target, branch, incoming, current, tip, mode, ahead, behind,
                Recent(git, incoming, tip), conflicts, diff, blocked, false);
        }
        finally { RemoveScratch(scratch); }
    }

    private static void RemoveScratch(DirectoryInfo scratch)
    {
        // On Windows pack files may be read-only.
        foreach (var file in scratch.EnumerateFiles("*", SearchOption.AllDirectories))
            if (file.IsReadOnly) file.IsReadOnly = false;
        scratch.Delete(true);
    }
}
