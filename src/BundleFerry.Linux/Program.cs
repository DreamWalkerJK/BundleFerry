using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Styling;
using Avalonia.Themes.Fluent;
using BundleFerry.Core;
using BundleFerry.Desktop;
using System.Runtime.InteropServices;
using System.Security.Cryptography;

namespace BundleFerry.Linux;

internal static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        try
        {
            if (args is ["--check"])
            {
                Console.WriteLine($"BundleFerry {typeof(Program).Assembly.GetName().Version?.ToString(3)} · {RuntimeInformation.RuntimeIdentifier} · .NET {Environment.Version}");
                CheckLibraries();
                Console.WriteLine(GitInstallation.Version());
                _ = SHA256.HashData(Array.Empty<byte>());
                return 0;
            }
            if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("DISPLAY")))
                throw new InvalidOperationException("请在 Linux 图形桌面中启动 BundleFerry。Wayland 桌面需要启用 XWayland。");
            return Build().StartWithClassicDesktopLifetime(args);
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"BundleFerry 启动失败。{ex.Message}");
            return 1;
        }
    }

    private static void CheckLibraries()
    {
        var missing = new List<string>();
        foreach (var name in new[] { "libX11.so.6", "libXext.so.6", "libXrandr.so.2", "libXi.so.6",
                     "libXcursor.so.1", "libICE.so.6", "libSM.so.6", "libfontconfig.so.1",
                     "libSkiaSharp.so", "libHarfBuzzSharp.so" })
        {
            // Keep ICE loaded while probing SM, as the latter depends on it.
            if (!NativeLibrary.TryLoad(name, typeof(Program).Assembly, null, out _)) missing.Add(name);
        }
        if (missing.Count > 0)
            throw new InvalidOperationException("请补齐桌面运行库及其依赖。缺少 " + string.Join("、", missing));
    }

    internal static AppBuilder Build()
    {
        return AppBuilder.Configure<App>().UseX11().UseSkia().UseHarfBuzz()
            .With(new X11PlatformOptions { RenderingMode = [X11RenderingMode.Software] });
    }
}

public sealed class App : Application
{
    public override void Initialize()
    {
        Name = "BundleFerry";
        RequestedThemeVariant = ThemeVariant.Light;
        Styles.Add(new FluentTheme());
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
            desktop.MainWindow = new MainWindow();
        base.OnFrameworkInitializationCompleted();
    }
}
