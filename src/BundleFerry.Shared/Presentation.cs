using System.IO;
using System.Text;
using BundleFerry.Core;

namespace BundleFerry.Desktop;

// Shared by the WPF and Linux windows. Keep approval wording and transfer names consistent.
internal static class Presentation
{
    public static string FileNameFor(ExportPlan next)
    {
        // The receiving filesystem may be Windows or FAT even when exporting on Linux.
        string name = Path.GetFileName(next.Repository) + "-" + next.Branch;
        var prefix = new StringBuilder();
        int bytes = 0;
        foreach (var rune in name.EnumerateRunes())
        {
            var part = rune.Value < 32 || "<>:\"/\\|?*".Contains(rune.ToString()) ? new Rune('-') : rune;
            if (prefix.Length + part.Utf16SequenceLength > 80 || bytes + part.Utf8SequenceLength > 200) break;
            prefix.Append(part);
            bytes += part.Utf8SequenceLength;
        }
        string kind = next.Base is null ? "full" : "delta";
        return $"{prefix}-{kind}-{DateTime.Now:yyyyMMdd-HHmmss}-{next.Tip[..9]}.bundle";
    }

    public static string Size(long bytes) => bytes switch
    {
        >= 1048576 => $"{bytes / 1048576d:N1} MB",
        >= 1024 => $"{bytes / 1024d:N1} KB",
        _ => $"{bytes} B"
    };

    public static (string Title, string Note) Describe(Preview review) => review.Mode switch
    {
        Integration.Initialize => ("将在目标文件夹创建仓库", $"检出 {review.Branch} 分支，保留包中的提交历史。"),
        Integration.NewBranch => ("将创建同名分支", $"新建 {review.Branch}，保留当前分支 {review.Current} 和工作区。"),
        Integration.FastForward => ("可以直接快进", $"将 {review.Branch} 从 {review.Tip![..9]} 更新到 {review.Incoming[..9]}，无需合并提交。"),
        Integration.Merge => ("双方都有新提交", $"预检未发现冲突。将在 {review.Branch} 创建合并提交，保留双方历史。"),
        Integration.UpToDate => ("已包含全部提交", "可记录本次收到的提交，用于下次反向导出增量包。"),
        _ => ("检测到合并冲突", $"将收到的提交放到独立分支 {review.ReviewBranch}，当前工作区保持原样。\n\n冲突文件\n" + string.Join("\n", review.Conflicts))
    };

    public static string Approval(Integration? mode) => mode switch
    {
        Integration.Initialize => "创建本地仓库",
        Integration.Conflicts => "保存为待合并分支",
        Integration.UpToDate => "记录同步进度",
        Integration.NewBranch => "新建本地分支",
        Integration.FastForward => "确认快进",
        Integration.Merge => "确认合并",
        _ => "预览同步包"
    };

    public static string HistoryPath => Path.Combine(Environment.GetFolderPath(
        Environment.SpecialFolder.LocalApplicationData), "BundleFerry", "history.txt");

    public static void AppendHistory(string file, string action, string path, string name, string tip, string bundle)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        var entry = $"{DateTime.Now:yyyy-MM-dd HH:mm:ss}    {action}    {name}    {tip[..9]}\n{path}\n{bundle}\n\n";
        var recent = File.Exists(file) ? File.ReadLines(file).Take(396).ToArray() : [];
        File.WriteAllText(file, entry + string.Join('\n', recent) + "\n");
    }

    public static string ReadHistory(string file) => File.Exists(file) ? File.ReadAllText(file) :
        "还没有同步记录。\n\n成功导出或导入后，这里会显示本机的时间、分支、提交 ID 和文件位置。";

    public static string Help(string file) => $"""
        第一次从外网带到内网

        1. 先在外网的 Git 仓库里提交代码。选择「导出同步包」，选仓库根目录和分支，选「完整包」。
        2. 保存到 U 盘，带上 .bundle 和同名 .sha256 两个文件。
        3. 内网选择「导入同步包」，选中 .bundle 和空文件夹，预览后创建本地仓库。已有仓库请选择对应根目录。

        内网改完后带回外网

        提交代码后，在内网导出同一分支。工具会从上次收到的提交计算增量。外网导入并确认后，再从外网导出即可往返。缺少基点时可改用完整包。

        双方都改过代码

        可自动合并时会提示确认。遇到冲突时将收到的版本保存为独立分支，再在 IDE 中合并到目标分支。每次快进或合并前，旧提交保留在 refs/bundleferry/previous/分支名。

        范围和校验

        每包一个分支。完整包包含这个分支的可达历史，包括以前删除过的文件。工作区、未提交文件、独立的子模块仓库及 Git LFS 大文件需另行处理。请按单位规定传递允许交换的代码。

        校验文件用于发现复制错误。只导入可信来源的同步包。同步记录保存在本机 {file}。
        """;
}
