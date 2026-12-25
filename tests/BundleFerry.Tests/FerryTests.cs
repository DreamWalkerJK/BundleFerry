using BundleFerry.Core;
using System.Diagnostics;
using System.Text;
using Xunit;

namespace BundleFerry.Tests;

public class FerryTests : IDisposable
{
    private readonly DirectoryInfo root = Directory.CreateTempSubdirectory("双向同步 & 空格 ");
    private readonly Ferry ferry = new();
    private readonly string a;
    private readonly string b;
    private readonly string first;
    private readonly string initial;

    public FerryTests()
    {
        a = Path.Combine(root.FullName, "外网");
        b = Path.Combine(root.FullName, "内网");
        first = Usb("第一份");
        Directory.CreateDirectory(a);
        Git(a, "init", "-b", "main");
        Configure(a);
        initial = Commit(a, "项目.txt", "初始提交");
        ferry.Export(ferry.Plan(a, "main"), first);
    }

    private string Usb(string name) => Path.Combine(root.FullName, name + ".bundle");

    private static string Git(string path, params string[] args)
    {
        var start = new ProcessStartInfo("git")
        {
            WorkingDirectory = path,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        foreach (var arg in args) start.ArgumentList.Add(arg);
        using var process = Process.Start(start)!;
        var output = process.StandardOutput.ReadToEndAsync();
        var error = process.StandardError.ReadToEndAsync();
        process.WaitForExit();
        if (process.ExitCode != 0) throw new InvalidOperationException(error.Result);
        return output.Result.TrimEnd();
    }

    private static void Configure(string dir)
    {
        Git(dir, "config", "user.name", "Ferry Tester");
        Git(dir, "config", "user.email", "tester@example.org");
        Git(dir, "config", "commit.gpgsign", "false");
    }

    private static string Id(string dir, string name = "HEAD") => Git(dir, "rev-parse", name);
    private static string Commit(string dir, string name, string text)
    {
        File.WriteAllText(Path.Combine(dir, name), text);
        Git(dir, "add", "--", name);
        Git(dir, "commit", "-m", text);
        return Id(dir);
    }

    private void Initialize()
    {
        var preview = ferry.PreviewImport(first, b);
        Assert.Equal(Integration.Initialize, preview.Mode);
        Assert.Equal("初始提交", Assert.Single(preview.Revisions).Subject);
        Assert.True(preview.Package.HasChecksum);
        Assert.False(Directory.Exists(b));
        ferry.Apply(preview);
        Configure(b);
        Assert.Equal(initial, Id(b));
        Assert.Equal("", Git(b, "remote"));
        Assert.Equal("", Git(b, "status", "--porcelain"));
    }

    private string Send(string dir, string name, string? basis = null, string branch = "main") =>
        ferry.Export(ferry.Plan(dir, branch, basis), Usb(name)).Path;

    [Fact]
    public void FullThenIncrementalBothWaysIncludesSkippedExportAndKeepsBackup()
    {
        Initialize();
        string? basis = ferry.Describe(b, "main").Peer;
        Assert.Equal(initial, basis);
        Commit(b, "内网修改", "第一处");
        Send(b, "丢失的包", basis);
        var next = Commit(b, "第二处", "还要补上上次未送达的提交");
        var path = Send(b, "补发", ferry.Describe(b, "main").Peer);
        Assert.Throws<SyncException>(() => ferry.PreviewImport(path, Path.Combine(root.FullName, "空仓库")));
        var preview = ferry.PreviewImport(path, a);
        Assert.Equal(2, preview.Ahead);
        Assert.Equal(Integration.FastForward, preview.Mode);
        Assert.Equal(initial, Id(a));
        var receipt = ferry.Apply(preview);
        Assert.Equal(initial, Id(a, receipt.RecoveryRef!));
        Assert.Equal(next, Id(a));
        Assert.Equal(next, ferry.Describe(a, "main").Peer);
        var duplicate = ferry.PreviewImport(path, a);
        Assert.Equal(Integration.UpToDate, duplicate.Mode);
        ferry.Apply(duplicate);
        var last = Commit(a, "外网修改", "再传回内网");
        var back = Send(a, "返回", next[..9]);
        ferry.Apply(ferry.PreviewImport(back, b));
        Assert.Equal(last, Id(b));
        Assert.Equal(0, ferry.Describe(b, "main").Pending);
        Assert.Throws<SyncException>(() => ferry.Plan(b, "main", last));
    }

    [Fact]
    public void DivergenceKeepsBothParentsAndProducesUsableReturnPackage()
    {
        Initialize();
        var mine = Commit(a, "我的文件.cs", "外网代码");
        var theirs = Commit(b, "对端文件.cs", "内网代码");
        var input = Send(b, "同时开发", initial);
        var preview = ferry.PreviewImport(input, a);
        Assert.Equal(Integration.Merge, preview.Mode);
        Assert.Equal((1, 1), (preview.Ahead, preview.Behind));
        Assert.Null(preview.Obstacle);
        ferry.Apply(preview);
        Assert.Equal(mine, Id(a, "HEAD^1"));
        Assert.Equal(theirs, Id(a, "HEAD^2"));
        string path = Send(a, "合并后", ferry.Describe(a, "main").Peer);
        ferry.Apply(ferry.PreviewImport(path, b));
        Assert.Equal(Id(a), Id(b));
        Assert.Equal("外网代码", File.ReadAllText(Path.Combine(b, "我的文件.cs")));
    }

    [Fact]
    public void ConflictSavesReviewBranchWithoutChangingCheckout()
    {
        Initialize();
        var mine = Commit(a, "项目.txt", "我改的");
        var theirs = Commit(b, "项目.txt", "他们改的");
        var preview = ferry.PreviewImport(Send(a, "冲突"), b);
        Assert.Equal(Integration.Conflicts, preview.Mode);
        Assert.Contains("项目.txt", preview.Conflicts);
        ferry.Apply(preview);
        Assert.Equal(theirs, Id(b));
        Assert.Equal(mine, Id(b, preview.ReviewBranch));
        Assert.Equal("他们改的", File.ReadAllText(Path.Combine(b, "项目.txt")));
        Assert.Equal("", Git(b, "status", "--porcelain"));
    }

    [Fact]
    public void PreviewAndStaleApplicationDoNotTouchDestination()
    {
        Initialize();
        Commit(a, "new", "new");
        var input = Send(a, "新的");
        string before = Git(b, "count-objects", "-v");
        var clean = ferry.PreviewImport(input, b);
        Assert.Equal(before, Git(b, "count-objects", "-v"));
        File.WriteAllText(Path.Combine(b, "pending"), "local");
        Assert.Throws<SyncException>(() => ferry.Apply(clean));
        var blocked = ferry.PreviewImport(input, b);
        Assert.NotNull(blocked.Obstacle);
        Assert.Throws<SyncException>(() => ferry.Apply(blocked));
        var changed = Commit(b, "pending", "modified");
        Assert.Throws<SyncException>(() => ferry.Apply(clean));
        Assert.Equal(changed, Id(b));
        Assert.Equal("modified", File.ReadAllText(Path.Combine(b, "pending")));
    }

    [Fact]
    public void CorruptOrReplacedBundleAndExistingOutputAreRejected()
    {
        var approved = ferry.PreviewImport(first, b);
        Assert.Throws<SyncException>(() => ferry.Export(ferry.Plan(a, "main"), first));
        File.AppendAllText(first, "damaged");
        var error = Assert.Throws<SyncException>(() => ferry.PreviewImport(first, b));
        Assert.Contains("SHA-256", error.Message);
        Commit(a, "new", "changed");
        string replacement = Send(a, "另一个包");
        File.Copy(replacement, first, true);
        File.Copy(replacement + ".sha256", first + ".sha256", true);
        Assert.Throws<SyncException>(() => ferry.Apply(approved));
        Assert.False(Directory.Exists(b));
    }

    [Fact]
    public void FirstImportRejectsAnOccupiedDirectoryEvenAfterPreview()
    {
        Directory.CreateDirectory(b);
        var preview = ferry.PreviewImport(first, b);
        var existing = Path.Combine(b, "保留.txt");
        File.WriteAllText(existing, "hello");
        Assert.Throws<SyncException>(() => ferry.Apply(preview));
        Assert.Throws<SyncException>(() => ferry.PreviewImport(first, b));
        Assert.Equal("hello", File.ReadAllText(existing));
        Assert.False(Directory.Exists(Path.Combine(b, ".git")));
    }

    [Fact]
    public void UnrelatedAndMismatchedRepositoriesAreRejected()
    {
        Directory.CreateDirectory(b);
        Git(b, "init", "-b", "main");
        Configure(b);
        var other = Commit(b, "different", "unrelated");
        Assert.Throws<SyncException>(() => ferry.PreviewImport(first, b));
        Assert.Equal(other, Id(b));
        Git(b, "switch", "-c", "topic");
        Assert.Throws<SyncException>(() => ferry.PreviewImport(first, b));
        Assert.Equal("topic", ferry.Inspect(b).Current);
    }

    [Fact]
    public void AdditionalBranchDoesNotSwitchOrOverwriteCurrentWork()
    {
        Initialize();
        Git(a, "switch", "-c", "feature/订单");
        var tip = Commit(a, "new", "add");
        var path = Send(a, "新分支", branch: "feature/订单");
        var review = ferry.PreviewImport(path, b);
        Assert.Equal(Integration.NewBranch, review.Mode);
        ferry.Apply(review);
        Assert.Equal(initial, Id(b));
        Assert.Equal(tip, Id(b, "feature/订单"));
        Assert.Equal("main", ferry.Inspect(b).Current);
    }

    [Fact]
    public void NativeBundleCanBeReadAndExportWorksWithNativeGit()
    {
        Git(root.FullName, "clone", "-b", "main", first, b);
        Assert.Equal(initial, Id(b));
        var path = Usb("原生");
        Git(a, "bundle", "create", path, "main");
        var preview = ferry.PreviewImport(path, b);
        Assert.False(preview.Package.HasChecksum);
        Assert.Equal(Integration.UpToDate, preview.Mode);
        ferry.Apply(preview);
        Assert.Equal(initial, ferry.Describe(b, "main").Peer);
    }

    [Fact]
    public void IgnoredLocalFileIsNotOverwrittenByIncomingTrackedFile()
    {
        Initialize();
        File.WriteAllText(Path.Combine(b, ".git", "info", "exclude"), "/local.config\n");
        File.WriteAllText(Path.Combine(b, "local.config"), "local settings");
        Commit(a, "local.config", "shipped settings");
        var preview = ferry.PreviewImport(Send(a, "配置更新", initial), b);
        Assert.Throws<SyncException>(() => ferry.Apply(preview));
        Assert.Equal("local settings", File.ReadAllText(Path.Combine(b, "local.config")));
        Assert.Equal(initial, Id(b));
    }

    [Fact]
    public void ExportSkipsUncommittedChangesAndHonorsCancellation()
    {
        File.WriteAllText(Path.Combine(a, "项目.txt"), "未提交");
        File.WriteAllText(Path.Combine(a, "notes"), "private");
        Assert.True(ferry.Inspect(a).Dirty);
        var path = Send(a, "工作区");
        ferry.Apply(ferry.PreviewImport(path, b));
        Assert.Equal("初始提交", File.ReadAllText(Path.Combine(b, "项目.txt")));
        Assert.False(File.Exists(Path.Combine(b, "notes")));
        var plan = ferry.Plan(a, "main");
        var cancelled = new Ferry(new CancellationToken(true));
        Assert.Throws<OperationCanceledException>(() => cancelled.Export(plan, Usb("cancelled")));
        Assert.False(File.Exists(Usb("cancelled")));
        Assert.False(File.Exists(Usb("cancelled") + ".sha256"));
        Commit(a, "new", "new");
        Assert.Throws<SyncException>(() => ferry.Export(plan, Usb("stale")));
    }

    [Fact]
    public void RepeatedFullImportCannotRollBackPeerOrLocalBranch()
    {
        Initialize();
        var newest = Commit(a, "next.txt", "next");
        ferry.Apply(ferry.PreviewImport(Send(a, "下一份", initial), b));
        var repeated = ferry.PreviewImport(first, b);
        Assert.Equal(Integration.UpToDate, repeated.Mode);
        ferry.Apply(repeated);
        Assert.Equal(newest, ferry.Describe(b, "main").Peer);
        Assert.Equal(newest, Id(b));
        Assert.Equal(initial, Id(b, "refs/bundleferry/previous/main"));
    }

    [Fact]
    public void UnsupportedMultipleHeadsAndDamagedPayloadNeverCreateRepository()
    {
        Git(a, "branch", "second");
        var path = Usb("多分支");
        Git(a, "bundle", "create", path, "--branches");
        Assert.Throws<SyncException>(() => ferry.PreviewImport(path, b));
        var broken = Usb("损坏的包");
        var bytes = File.ReadAllBytes(first);
        File.WriteAllBytes(broken, bytes[..^23]);
        Assert.Throws<SyncException>(() => ferry.PreviewImport(broken, b));
        Assert.False(Directory.Exists(b));
    }

    public void Dispose()
    {
        foreach (var file in root.EnumerateFiles("*", SearchOption.AllDirectories))
            if (file.IsReadOnly) file.IsReadOnly = false;
        root.Delete(true);
    }
}
