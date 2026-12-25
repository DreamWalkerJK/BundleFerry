using System.Globalization;
using System.Text.RegularExpressions;

namespace BundleFerry.Core;

public sealed partial class Ferry(CancellationToken cancellation = default)
{
    private readonly CancellationToken token = cancellation;

    private static string Head(string branch) => "refs/heads/" + branch;
    private static string Peer(string branch) => "refs/bundleferry/peer/" + branch;
    private static string? Resolve(Git git, string reference)
    {
        var result = git.Try("rev-parse", "-q", "--verify", "--end-of-options", reference + "^{commit}");
        if (result.Code == 1) return null;
        return result.Get();
    }

    private static string? Current(Git git)
    {
        var result = git.Try("symbolic-ref", "-q", "HEAD");
        if (result.Code == 1) return null;
        var name = result.Get();
        return name.StartsWith("refs/heads/", StringComparison.Ordinal) ? name[11..] : null;
    }

    private static string CheckBranch(Git git, string branch)
    {
        if (string.IsNullOrWhiteSpace(branch) || branch.StartsWith('-') || branch == "HEAD" ||
            git.Try("check-ref-format", Head(branch)).Code != 0)
            throw new SyncException("分支名无效。请重新选择要传递的本地分支。");
        return branch;
    }

    private static bool IsAncestor(Git git, string first, string second)
    {
        var result = git.Try("merge-base", "--is-ancestor", first, second);
        if (result.Code > 1) result.Get();
        return result.Code == 0;
    }

    private static bool Dirty(Git git) =>
        git.Run("status", "--porcelain=v1", "--untracked-files=normal", "--ignore-submodules=none").Length != 0;

    private static string? InProgress(Git git)
    {
        string directory = git.Run("rev-parse", "--absolute-git-dir");
        foreach (string name in new[] { "MERGE_HEAD", "REBASE_HEAD", "rebase-apply", "rebase-merge",
                    "CHERRY_PICK_HEAD", "REVERT_HEAD", "BISECT_START", "sequencer", "index.lock" })
            if (Path.Exists(Path.Combine(directory, name)))
                return $"仓库正在执行其他 Git 操作（{name}）。请完成后重新预览。";
        return null;
    }

    private Git Open(string directory)
    {
        var path = Absolute(directory);
        if (!Directory.Exists(path)) throw new SyncException("找不到仓库目录。请重新选择。");
        var git = new Git(path, token);
        var top = git.Try("rev-parse", "--show-toplevel");
        if (top.Code != 0) throw new SyncException("请选择已有 Git 工作仓库的根目录。\n" + top.Error.Trim());
        if (!string.Equals(Absolute(top.Get()), path, OperatingSystem.IsWindows()
            ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal))
            throw new SyncException("请直接选择仓库根目录\n" + top.Get());
        if (git.Run("rev-parse", "--is-shallow-repository") == "true")
            throw new SyncException("当前仓库只有部分历史。请在联网环境补齐历史后再同步。");
        return git;
    }

    private static string Absolute(string value)
    {
        if (string.IsNullOrWhiteSpace(value) || !Path.IsPathFullyQualified(value))
            throw new SyncException("请先选择完整路径。");
        return Path.TrimEndingDirectorySeparator(Path.GetFullPath(value));
    }

    public Repository Inspect(string directory)
    {
        var git = Open(directory);
        var branches = git.Run("for-each-ref", "--format=%(refname:strip=2)", "refs/heads/")
            .Split('\n', StringSplitOptions.RemoveEmptyEntries);
        if (branches.Length == 0) throw new SyncException("当前仓库还没有提交。请先在 Git 中提交代码。");
        return new(git.Path, Current(git) ?? "", branches, Dirty(git));
    }

    public BranchInfo Describe(string directory, string branch)
    {
        var git = Open(directory);
        var id = Resolve(git, Head(CheckBranch(git, branch))) ?? throw new SyncException("找不到该分支。请刷新。");
        var peer = Resolve(git, Peer(branch));
        if (peer is not null && !IsAncestor(git, peer, id)) peer = null;
        return new(branch, id, peer, peer is null ? null : Count(git, peer, id));
    }

    private static int Count(Git git, string? from, string to) =>
        int.Parse(git.Run("rev-list", "--count", from is null ? to : from + ".." + to), CultureInfo.InvariantCulture);

    private static Revision[] Recent(Git git, string to, string? from = null)
    {
        var entries = git.Run("log", "-n", "30", "--no-show-signature", "-z",
            "--format=%H%x00%s%x00%an%x00%as", from is null ? to : from + ".." + to).Split('\0');
        var revisions = new List<Revision>();
        for (int i = 0; i + 3 < entries.Length; i += 4)
            revisions.Add(new(entries[i], entries[i + 1], entries[i + 2], entries[i + 3]));
        return revisions.ToArray();
    }

    public ExportPlan Plan(string directory, string branch, string? baseId = null)
    {
        var git = Open(directory);
        string tip = Resolve(git, Head(CheckBranch(git, branch))) ?? throw new SyncException("找不到导出分支。");
        if (baseId is not null)
        {
            if (!Regex.IsMatch(baseId, @"\A[0-9a-fA-F]{7,64}\z"))
                throw new SyncException("请输入 7 到 64 位的 Git 提交 ID。");
            baseId = Resolve(git, baseId) ?? throw new SyncException("找不到该基点。请检查提交 ID，或改用完整包。");
            if (!IsAncestor(git, baseId, tip)) throw new SyncException("这个基点不在所选分支的历史中。请改用完整包。");
            if (baseId == tip) throw new SyncException("从这个基点到当前分支没有新提交，无需导出增量包。");
        }
        return new(git.Path, branch, tip, baseId, Count(git, baseId, tip), Recent(git, tip, baseId));
    }
}
