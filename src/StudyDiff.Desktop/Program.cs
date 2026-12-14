using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Microsoft.Extensions.DependencyInjection;

namespace StudyDiff.Desktop;

internal static class Program
{
    internal static bool IsDesktopProcess { get; private set; }
    internal static bool BackgroundLaunch { get; private set; }
    internal static EventWaitHandle? Activation { get; private set; }

    [STAThread]
    public static void Main(string[] args)
    {
        IsDesktopProcess = true;
        BackgroundLaunch = args.Contains("--background");
        using var activation = OperatingSystem.IsWindows()
            ? new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\StudyDiff.Open")
            : null;
        using var mutex = new Mutex(true, @"Local\StudyDiff.Desktop", out var first);
        if (!first)
        {
            if (!BackgroundLaunch)
                activation?.Set();
            return;
        }
        Activation = activation;
        try
        {
            AppBuilder.Configure<App>().UsePlatformDetect().StartWithClassicDesktopLifetime(args);
        }
        finally
        {
            mutex.ReleaseMutex();
        }
    }
}

public partial class App : Application
{
    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var services = new ServiceCollection()
                .AddLogging()
                .AddSingleton<ShellModel>()
                .AddSingleton<MainWindow>()
                .BuildServiceProvider();
            desktop.MainWindow = services.GetRequiredService<MainWindow>();
            var main = (MainWindow)desktop.MainWindow;
            var registration =
                Program.Activation == null
                    ? null
                    : ThreadPool.RegisterWaitForSingleObject(
                        Program.Activation,
                        (_, _) => Avalonia.Threading.Dispatcher.UIThread.Post(main.Reveal),
                        null,
                        Timeout.Infinite,
                        false
                    );
            desktop.Exit += (_, _) =>
            {
                registration?.Unregister(null);
                services.Dispose();
            };
        }
        base.OnFrameworkInitializationCompleted();
    }
}
