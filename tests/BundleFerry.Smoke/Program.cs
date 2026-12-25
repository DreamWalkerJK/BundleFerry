using BundleFerry.Desktop;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace BundleFerry.Smoke;

// Exercise the real WPF controls and Git executable, keeping the test window off-screen.
internal static class Program
{
    private static readonly string Output = Path.GetFullPath("artifacts/smoke");
    private static readonly string TestRoot = Path.Combine(Output, Guid.NewGuid().ToString("N"));
    private static readonly string Outside = Path.Combine(TestRoot, "外网", "OrderService");
    private static readonly string Inside = Path.Combine(TestRoot, "内网", "OrderService");
    private static readonly string Usb = Path.Combine(TestRoot, "U 盘");
    private static MainWindow window = null!;

    [STAThread]
    public static int Main()
    {
        Directory.CreateDirectory(Outside);
        Directory.CreateDirectory(Usb);
        Git(Outside, "init", "--initial-branch=main");
        Commit(Outside, "README.md", "docs(order): 补充离线构建说明");
        Commit(Outside, "Order.cs", "feat(order): 增加订单状态校验");
        Commit(Outside, "OrderTests.cs", "test(order): 覆盖重复提交场景");
        var app = new App();
        app.Resources = new ResourceDictionary { Source = new Uri("/BundleFerry;component/Theme.xaml", UriKind.Relative) };
        window = new MainWindow
        {
            WindowStartupLocation = WindowStartupLocation.Manual, Top = -16000, Left = -16000,
            ShowActivated = false, ShowInTaskbar = false, HistoryFile = Path.Combine(TestRoot, "history.txt")
        };
        int code = 1;
        window.ContentRendered += async (_, _) =>
        {
            try
            {
                await Exercise();
                code = 0;
                Console.WriteLine("WPF smoke test passed.");
            }
            catch (Exception e) { Console.Error.WriteLine(e); }
            finally { app.Shutdown(); }
        };
        app.Run(window);
        return code;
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
                throw new Exception(window.StatusText.ToolTip?.ToString());
            if (window.Workspace.IsEnabled && condition()) return;
        }
        throw new Exception($"Timed out at {window.ActionButton.Content} / {window.StatusText.Text}");
    }

    private static async Task Exercise()
    {
        await WaitFor(() => window.VersionLabel.Text.Contains("Git"));
        Capture("start");
        window.SourceBox.Text = Outside;
        Click("读取分支");
        await WaitFor(() => window.CommitList.Items.Count == 3);
        window.OutputBox.Text = Usb;
        Capture("send");
        Click("导出同步包");
        await WaitFor(() => window.Reveal.IsVisible);
        window.ImportTab.IsChecked = true;
        window.BundleBox.Text = Directory.GetFiles(Usb, "*.bundle").Single();
        window.TargetBox.Text = Inside;
        Click("预览同步包");
        await WaitFor(() => window.ActionButton.Content.Equals("创建本地仓库"));
        Capture("receive");
        Click("创建本地仓库");
        await WaitFor(() => File.Exists(Path.Combine(Inside, "Order.cs")));
        Commit(Inside, "Return.cs", "feat(order): 记录退款原因");
        window.ExportTab.IsChecked = true;
        window.SourceBox.Text = Inside;
        Click("读取分支");
        await WaitFor(() => window.Incremental.IsChecked == true && window.CommitList.Items.Count == 1);
        Capture("increment");
        window.Width = 850;
        window.Height = 565;
        window.Fields.ScrollToBottom();
        await Task.Delay(100);
        Capture("small");
        Click("导出同步包");
        await WaitFor(() => window.Reveal.IsVisible);
        window.ImportTab.IsChecked = true;
        window.BundleBox.Text = Directory.GetFiles(Usb, "*-delta-*.bundle").Single();
        window.TargetBox.Text = Outside;
        Click("预览同步包");
        await WaitFor(() => window.ActionButton.Content.Equals("确认快进"));
        Click("确认快进");
        await WaitFor(() => File.Exists(Path.Combine(Outside, "Return.cs")));
        if (File.ReadAllLines(window.HistoryFile).Count(line => line.Contains("    main    ")) != 4)
            throw new Exception("History incomplete");
        Console.WriteLine(window.VersionLabel.Text);
    }

    private static void Click(string expected)
    {
        if (!window.ActionButton.IsEnabled || !window.ActionButton.Content.Equals(expected))
            throw new Exception($"Expected {expected}, got {window.ActionButton.Content}");
        window.ActionButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    }

    private static void Capture(string name)
    {
        window.UpdateLayout();
        var view = (Grid)window.Content;
        var bitmap = new RenderTargetBitmap((int)view.ActualWidth, (int)view.ActualHeight, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(view);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var file = File.Create(Path.Combine(Output, name + ".png"));
        encoder.Save(file);
    }
}
