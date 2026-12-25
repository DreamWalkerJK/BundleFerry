using System.Security.Cryptography;
using System.Text;

namespace BundleFerry.Core;

public sealed partial class Ferry
{
    public Package Export(ExportPlan plan, string output)
    {
        var path = Absolute(output);
        if (!path.EndsWith(".bundle", StringComparison.OrdinalIgnoreCase))
            throw new SyncException("请选择以 .bundle 结尾的文件名。");
        if (!Directory.Exists(Path.GetDirectoryName(path)))
            throw new SyncException("目标文件夹不可用。请检查 U 盘或重新选择保存位置。");
        if (Path.Exists(path) || Path.Exists(path + ".sha256"))
            throw new SyncException("同名文件已存在。请保留原包并更换文件名。");
        var git = Open(plan.Repository);
        string head = Head(CheckBranch(git, plan.Branch));
        if (Resolve(git, head) != plan.Tip)
            throw new SyncException("预览后分支有变化，请重新导出。");
        var temp = Path.Combine(Path.GetDirectoryName(path)!, $".ferry-{Guid.NewGuid():N}.partial");
        try
        {
            var args = new List<string> { "bundle", "create", "--quiet", temp, head };
            if (plan.Base is not null)
            {
                if (!IsId(plan.Base) || !IsAncestor(git, plan.Base, plan.Tip))
                    throw new SyncException("增量基点已失效，请重新选择。");
                args.Add("^" + plan.Base);
            }
            git.Run(args.ToArray());
            if (git.Run("bundle", "list-heads", temp) != $"{plan.Tip} {head}")
                throw new SyncException("生成时分支发生变化，请刷新后重试。");
            git.Run("bundle", "verify", "--quiet", temp);
            string digest;
            long length;
            using (var stream = new FileStream(temp, FileMode.Open, FileAccess.ReadWrite, FileShare.Read))
            {
                stream.Flush(true);
                digest = Hash(stream);
                length = stream.Length;
            }
            using (var sidecar = new FileStream(temp + ".sha256", FileMode.CreateNew, FileAccess.Write))
            {
                sidecar.Write(Encoding.UTF8.GetBytes($"{digest}  {Path.GetFileName(path)}\n"));
                sidecar.Flush(true);
            }
            token.ThrowIfCancellationRequested();
            File.Move(temp + ".sha256", path + ".sha256");
            try { File.Move(temp, path); }
            catch
            {
                File.Delete(path + ".sha256");
                throw;
            }
            return new(path, digest, true, length);
        }
        finally
        {
            foreach (var file in new[] { temp, temp + ".sha256", temp + ".lock" })
                try { File.Delete(file); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
        }
    }

    private static bool IsId(string value) => value.Length is 40 or 64 && value.All(char.IsAsciiHexDigit);

    private string Hash(FileStream file)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var buffer = new byte[128 * 1024];
        int length;
        while ((length = file.Read(buffer)) > 0)
        {
            token.ThrowIfCancellationRequested();
            hash.AppendData(buffer, 0, length);
        }
        return Convert.ToHexStringLower(hash.GetHashAndReset());
    }

    private Package VerifyFile(FileStream file)
    {
        var digest = Hash(file);
        string sidecar = file.Name + ".sha256";
        bool found = File.Exists(sidecar);
        if (found)
        {
            using var input = File.OpenRead(sidecar);
            if (input.Length is < 64 or > 4096)
                throw new SyncException("校验文件格式错误，请重新复制配套的 .sha256 文件。");
            using var reader = new StreamReader(input);
            var expected = reader.ReadToEnd().Trim().Split([' ', '\t', '\r', '\n'])[0];
            if (!digest.Equals(expected, StringComparison.OrdinalIgnoreCase))
                throw new SyncException("SHA-256 校验失败。请将 .bundle 和同名 .sha256 从来源端重新复制。");
        }
        return new(file.Name, digest, found, file.Length);
    }

    private static (string Branch, string Tip) ReadHead(Git git, string file)
    {
        var raw = git.Try("bundle", "list-heads", file);
        if (raw.Code != 0)
            throw new SyncException("无法读取 Git bundle。请检查文件是否完整。\n" + raw.Error.Trim());
        var heads = raw.Get().Split('\n').Select(row => row.Split(' ', 2))
            .Where(pair => pair.Length == 2 && pair[1].StartsWith("refs/heads/", StringComparison.Ordinal)).ToArray();
        if (heads.Length != 1 || !IsId(heads[0][0]))
            throw new SyncException("请选择只包含一个本地分支的同步包。多分支仓库请按分支分别导出。");
        return (CheckBranch(git, heads[0][1][11..]), heads[0][0]);
    }

    private static void ReadObjects(Git git, string file, string id)
    {
        var check = git.Try("bundle", "verify", "--quiet", file);
        if (check.Code != 0)
            throw new SyncException("无法应用此包。目标可能缺少增量基点，请先导入上一个包或改用完整包。\n" + check.Error.Trim());
        git.Run("-c", "fetch.fsckObjects=true", "bundle", "unbundle", file);
        if (Resolve(git, id) != id) throw new SyncException("同步包中找不到对应提交。");
    }
}
