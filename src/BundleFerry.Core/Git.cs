using System.ComponentModel;
using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;

namespace BundleFerry.Core;

public sealed class SyncException(string message) : Exception(message);

internal sealed record CommandResult(int Code, string Output, string Error)
{
    public string Get()
    {
        if (Code == 0) return Output.TrimEnd('\r', '\n');
        string message = string.IsNullOrWhiteSpace(Error) ? Output : Error;
        throw new SyncException(string.IsNullOrWhiteSpace(message)
            ? $"Git 退出码为 {Code}。" : message.Trim());
    }
}

// All invocations use a fixed executable, an explicit working directory and distinct arguments.
// The desktop layer runs these blocking operations on a worker thread.
internal sealed class Git(string path, CancellationToken cancellation = default)
{
    public string Path { get; } = path;
    public CancellationToken Cancellation { get; } = cancellation;
    public string Run(params string[] args) => Try(args).Get();

    public CommandResult Try(params string[] args)
    {
        Cancellation.ThrowIfCancellationRequested();
        var start = new ProcessStartInfo
        {
            FileName = GitInstallation.Executable,
            WorkingDirectory = Path,
            CreateNoWindow = true,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            RedirectStandardInput = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8
        };
        foreach (string key in start.Environment.Keys.Where(k => k.StartsWith("GIT_", StringComparison.OrdinalIgnoreCase)).ToArray())
            start.Environment.Remove(key);
        // Git starts child commands such as "git pack-objects" through PATH.
        if (OperatingSystem.IsLinux())
        {
            string bin = System.IO.Path.GetDirectoryName(start.FileName)!;
            start.Environment.TryGetValue("PATH", out string? search);
            start.Environment["PATH"] = string.IsNullOrEmpty(search) ? bin : bin + System.IO.Path.PathSeparator + search;
        }
        start.Environment["LC_ALL"] = "C";
        start.Environment["GIT_TERMINAL_PROMPT"] = "0";
        start.Environment["GIT_ALLOW_PROTOCOL"] = "file";
        start.Environment["GIT_NO_LAZY_FETCH"] = "1";
        start.Environment["GIT_NO_REPLACE_OBJECTS"] = "1";
        start.Environment["GIT_LFS_SKIP_SMUDGE"] = "1";
        start.Environment["GIT_OPTIONAL_LOCKS"] = "0";
        foreach (var option in new[] { "-c", "core.quotepath=false", "-c", "color.ui=false",
                     "-c", "submodule.recurse=false", "-c", "gc.auto=0", "-c", "maintenance.auto=false",
                     "-c", "i18n.logOutputEncoding=utf-8", "--no-pager" })
            start.ArgumentList.Add(option);
        foreach (string arg in args) start.ArgumentList.Add(arg);
        using var process = new Process { StartInfo = start };
        try
        {
            process.Start();
        }
        catch (Win32Exception e)
        {
            throw new SyncException($"无法启动 Git。{GitInstallation.Hint}\n{e.Message}");
        }
        process.StandardInput.Close();
        using var registration = Cancellation.Register(() =>
        {
            try { process.Kill(entireProcessTree: true); }
            catch (Exception e) when (e is Win32Exception or InvalidOperationException) { }
        });
        var output = process.StandardOutput.ReadToEndAsync();
        var error = process.StandardError.ReadToEndAsync();
        process.WaitForExit();
        var result = new CommandResult(process.ExitCode, output.GetAwaiter().GetResult(), error.GetAwaiter().GetResult());
        Cancellation.ThrowIfCancellationRequested();
        return result;
    }
}

public static class GitInstallation
{
    internal static string Hint => OperatingSystem.IsWindows()
        ? "请安装 Git for Windows 2.39+，或把 MinGit 解压到程序旁的 MinGit 文件夹。"
        : "请安装离线版 BundleFerry，或将可执行的 Git 2.39+ 加入 PATH。";
    private static readonly Lazy<string> Location = new(Find);
    internal static string Executable => Location.Value;
    public static string Version()
    {
        var value = new Git(AppContext.BaseDirectory).Run("--version");
        var match = Regex.Match(value, @"\d+\.\d+");
        if (!match.Success || new Version(match.Value) < new Version(2, 39))
            throw new SyncException("请使用 Git 2.39 或更高版本。");
        return value.Replace("git version ", "Git ");
    }

    private static string Find()
    {
        string exe = OperatingSystem.IsWindows() ? "git.exe" : "git";
        var paths = (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator).AsEnumerable();
        if (OperatingSystem.IsWindows())
        {
            paths = paths.Prepend(Path.Combine(AppContext.BaseDirectory, "MinGit", "cmd"))
                .Append(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Git", "cmd"))
                .Append(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "Git", "cmd"));
        }
        else if (OperatingSystem.IsLinux())
        {
            paths = paths.Prepend(Path.Combine(AppContext.BaseDirectory, "git", "bin"));
        }
        return paths.Select(p => p.Trim('"')).Where(Path.IsPathFullyQualified)
            .Select(p => Path.Combine(p, exe)).FirstOrDefault(File.Exists)
            ?? throw new SyncException("未找到 Git。" + Hint);
    }
}
