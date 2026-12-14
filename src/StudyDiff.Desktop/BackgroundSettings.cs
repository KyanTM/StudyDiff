using Avalonia.Controls;
using Avalonia.Threading;

namespace StudyDiff.Desktop;

public partial class MainWindow
{
    WindowsMonitor? monitor;
    bool initializingDone,
        quit,
        backgroundEnabled;

    internal void Reveal()
    {
        Show();
        if (WindowState == WindowState.Minimized)
            WindowState = WindowState.Normal;
        Activate();
    }

    void SetupMonitor()
    {
        if (!OperatingSystem.IsWindows() || !Program.IsDesktopProcess)
            return;
        backgroundEnabled = WindowsMonitor.StartsAtLogin;
        void OpenChanges()
        {
            Reveal();
            if (vm.Open && job == null)
                _ = Safe(() => Go("Websites"));
        }
        monitor = new WindowsMonitor(this, OpenChanges, () =>
        {
            quit = true;
            Close();
        });
        Closing += (_, e) =>
        {
            if (
                e.CloseReason == WindowCloseReason.WindowClosing
                && !quit
                && backgroundEnabled
                && monitor.Available
            )
            {
                e.Cancel = true;
                Hide();
            }
        };
        if (Program.BackgroundLaunch && backgroundEnabled && monitor.Available && vm.Open)
            Hide();
    }

    Control BackgroundSettings()
    {
        var toggle = new CheckBox
        {
            Content = "Start at Windows sign-in and keep checking when the window closes",
            IsChecked = backgroundEnabled,
        };
        if (monitor == null)
            return Panel(Stack(Label("Background monitoring", "section"),
                Label("Start StudyDiff on Windows to set up background checks and notifications.")));
        toggle.IsCheckedChanged += async (_, _) =>
        {
            if (toggle.IsChecked == backgroundEnabled)
                return;
            await Safe(() =>
            {
                var enabled = toggle.IsChecked == true;
                try
                {
                    if (enabled && monitor?.Available != true)
                        throw new InvalidOperationException(
                            "The Windows notification area is unavailable."
                        );
                    WindowsMonitor.SetLogin(enabled);
                    backgroundEnabled = enabled;
                }
                finally
                {
                    toggle.IsChecked = backgroundEnabled;
                }
                return Task.CompletedTask;
            });
        };
        return Panel(
            Stack(
                Label("Background monitoring", "section"),
                toggle,
                Label(
                    "Online courses are checked hourly. Click the StudyDiff tray icon to open the app, or right-click it to quit."
                )
            )
        );
    }
}
