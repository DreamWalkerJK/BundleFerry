using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using BundleFerry.Desktop;
using System.Diagnostics;

namespace BundleFerry.Linux.Smoke;

internal static class Program
{
    private static readonly string Output = Path.GetFullPath("artifacts/linux-smoke");
    private static readonly string TestRoot = Directory.CreateTempSubdirectory("BundleFerry-").FullName;
    private static readonly string Outside = Path.Combine(TestRoot, "外网", "OrderService");
    private static readonly string Inside = Path.Combine(TestRoot, "内网", "OrderService");
    private static readonly string Usb = Path.Combine(TestRoot, "U 盘");
    private static MainWindow window = null!;

    [STAThread]
    public static int Main()
    {
        Directory.CreateDirectory(Output);
        Directory.CreateDirectory(Outside);
        Directory.CreateDirectory(Usb);
        Git(Outside, "init", "--initial-branch=main");
        Commit(Outside, "README.md", "docs(order): 补充离线构建说明");
        Commit(Outside, "Order.cs", "feat(order): 增加订单状态校验");
        Commit(Outside, "OrderTests.cs", "test(order): 覆盖重复提交场景");
        return Linux.Program.Build().StartWithClassicDesktopLifetime([], lifetime =>
            lifetime.Startup += (_, _) => Dispatcher.UIThread.Post(() => Run(lifetime)));
    }

    private static async void Run(IClassicDesktopStyleApplicationLifetime lifetime)
    {
        try
        {
            window = (MainWindow)lifetime.MainWindow!;
            window.HistoryFile = Path.Combine(TestRoot, "history.txt");
            await Exercise();
            Console.WriteLine("Linux desktop smoke test passed.");
            Directory.Delete(TestRoot, true);
            lifetime.Shutdown(0);
        }
        catch (Exception e)
        {
            Console.Error.WriteLine(e);
            lifetime.Shutdown(1);
        }
    }

    private static void Git(string directory, params string[] args)
    {
        var start = new ProcessStartInfo("git") { WorkingDirectory = directory,
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true };
        foreach (var arg in args) start.ArgumentList.Add(arg);
        using var process = Process.Start(start)!;
        process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        if (process.ExitCode != 0) throw new Exception("Git fixture creation failed");
    }

    private static void Commit(string directory, string file, string message)
    {
        File.WriteAllText(Path.Combine(directory, file), message);
        Git(directory, "add", "--", file);
        Git(directory, "-c", "user.name=Ferry Tester", "-c", "user.email=tester@example.org",
            "-c", "commit.gpgsign=false", "commit", "-m", message);
    }

    private static async Task WaitFor(Func<bool> condition)
    {
        var watch = Stopwatch.StartNew();
        while (watch.Elapsed < TimeSpan.FromSeconds(45))
        {
            await Task.Delay(80);
            if (window.DetailButton.IsVisible)
                throw new Exception(ToolTip.GetTip(window.StatusText)?.ToString());
            if (window.Workspace.IsEnabled && condition()) return;
        }
        throw new Exception($"Timed out at {window.ActionButton.Content} / {window.StatusText.Text}");
    }

    private static async Task Exercise()
    {
        await WaitFor(() => window.VersionLabel.Text?.Contains("Git") == true);
        await Capture("start");
        window.SourceBox.Text = Outside;
        Click("读取分支");
        await WaitFor(() => window.CommitList.Items.Count == 3);
        window.OutputBox.Text = Usb;
        await Capture("send");
        Click("导出同步包");
        await WaitFor(() => window.Reveal.IsVisible);
        window.ImportTab.IsChecked = true;
        window.BundleBox.Text = Directory.GetFiles(Usb, "*.bundle").Single();
        window.TargetBox.Text = Inside;
        Click("预览同步包");
        await WaitFor(() => window.ActionButton.Content!.Equals("创建本地仓库"));
        await Capture("receive");
        if (Directory.Exists(Inside)) throw new Exception("Preview must not create the target");
        window.TargetBox.Text = Inside + "-changed";
        if (!Equals(window.ActionButton.Content, "预览同步包")) throw new Exception("Stale preview");
        window.TargetBox.Text = Inside;
        Click("预览同步包");
        await WaitFor(() => Equals(window.ActionButton.Content, "创建本地仓库"));
        Click("创建本地仓库");
        await WaitFor(() => File.Exists(Path.Combine(Inside, "Order.cs")));
        Commit(Inside, "Return.cs", "feat(order): 记录退款原因");
        window.ExportTab.IsChecked = true;
        window.SourceBox.Text = Inside;
        Click("读取分支");
        await WaitFor(() => window.Incremental.IsChecked == true && window.CommitList.Items.Count == 1);
        await Capture("increment");
        window.Width = 850;
        window.Height = 565;
        window.Fields.ScrollToEnd();
        await Task.Delay(100);
        await Capture("small");
        Click("导出同步包");
        await WaitFor(() => window.Reveal.IsVisible);
        window.ImportTab.IsChecked = true;
        window.BundleBox.Text = Directory.GetFiles(Usb, "*-delta-*.bundle").Single();
        window.TargetBox.Text = Outside;
        Click("预览同步包");
        await WaitFor(() => window.ActionButton.Content!.Equals("确认快进"));
        Click("确认快进");
        await WaitFor(() => File.Exists(Path.Combine(Outside, "Return.cs")));
        if (File.ReadAllLines(window.HistoryFile).Count(line => line.Contains("    main    ")) != 4)
            throw new Exception("History incomplete");
        Console.WriteLine(window.VersionLabel.Text);
    }

    private static void Click(string expected)
    {
        if (!window.ActionButton.IsEnabled || !window.ActionButton.Content!.Equals(expected))
            throw new Exception($"Expected {expected}, got {window.ActionButton.Content}");
        window.ActionButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    }

    private static async Task Capture(string name)
    {
        await Task.Delay(120);
        var view = (Grid)window.Content!;
        using var bitmap = new RenderTargetBitmap(new PixelSize((int)view.Bounds.Width, (int)view.Bounds.Height));
        bitmap.Render(view);
        bitmap.Save(Path.Combine(Output, name + ".png"), PngBitmapEncoderOptions.Default);
    }
}
