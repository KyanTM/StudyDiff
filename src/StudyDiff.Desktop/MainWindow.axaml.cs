using System.Diagnostics;
using System.IO;
using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Styling;
using StudyDiff.Core;
using StudyDiff.Storage;

namespace StudyDiff.Desktop;

public partial class MainWindow : Window
{
    readonly ShellModel vm;
    Workspace W => vm.Workspace ?? throw new InvalidOperationException("Open a workspace first.");
    string screen = "Workspace";
    int course,
        document,
        version,
        unit;
    CancellationTokenSource? job;
    Action<int>? step;
    Func<Task>? confirm;
    static readonly string[] Sections =
    [
        "Overview",
        "Workspaces",
        "Courses",
        "Documents",
        "Compare",
        "Notes",
        "Flashcards",
        "Review queue",
        "Websites",
        "Settings",
        "Help",
    ];
    readonly string PrefPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "StudyDiff",
        "preferences.json"
    );
    Preferences prefs = new();

    sealed class Preferences
    {
        public string? Workspace { get; set; }
        public List<string> RecentWorkspaces { get; set; } = [];
        public bool Dark { get; set; }
        public int BackupDays { get; set; }
        public bool SuggestVersions { get; set; } = true;
        public int ComparisonMode { get; set; }
        public bool ShowUnchanged { get; set; }
        public bool TourSeen { get; set; }
    }

    public MainWindow()
        : this(new ShellModel()) { }

    public MainWindow(ShellModel model, string? preferencesPath = null)
    {
        if (preferencesPath != null)
            PrefPath = preferencesPath;
        vm = model;
        DataContext = vm;
        InitializeComponent();
        foreach (var name in Sections)
        {
            var b = Button(name, () => Go(name));
            b.ContentTemplate = new Avalonia.Controls.Templates.FuncDataTemplate<string>(
                (text, _) =>
                {
                    string geometry = text switch
                    {
                        "Workspaces" => "M2 5V3H9L11 5H19V17H2Z M2 8H19",
                        "Help" =>
                            "M10 1 A9 9 0 1 0 10 19 A9 9 0 1 0 10 1 M7 7 Q7 4 10 4 Q14 4 13 8 Q13 9 10 11 L10 12 M10 14 L10 16",
                        "Overview" => "M2 2h7v7H2z M12 2h7v7h-7z M2 12h7v7H2z M12 12h7v7h-7z",
                        "Courses" => "M2 4q5 -2 8 1q4 -3 9 -1v13q-4 -1 -9 1q-4 -2 -8 -1z M10 5v13",
                        "Documents" => "M4 2h9l5 5v12H4z M13 2v6h5 M7 12h8 M7 15h6",
                        "Compare" => "M3 5h14l-3 -3 M17 5l-3 3 M18 15H4l3 -3 M4 15l3 3",
                        "Notes" => "M3 3h14v8 M3 3v15h8 M6 7h8 M6 10h5 M11 17l1 -4l5 -5l3 3l-5 5z",
                        "Flashcards" => "M2 6h14v12H2z M5 3h14v12 M5 10h8 M5 13h5",
                        "Review queue" => "M2 4l2 2l3 -4 M9 5h10 M2 11l2 2l3 -4 M9 12h10 M9 18h10",
                        _ => "M2 5h4m4 0h9 M6 2h4v6H6z M2 15h10m4 0h3 M12 12h4v6h-4z",
                    };
                    var icon = new Avalonia.Controls.Shapes.Path
                    {
                        Data = Geometry.Parse(geometry),
                        StrokeThickness = 1.5,
                        Width = 18,
                        Height = 18,
                        Stretch = Stretch.Uniform,
                        VerticalAlignment = VerticalAlignment.Center,
                    };
                    icon.Bind(
                        Avalonia.Controls.Shapes.Shape.StrokeProperty,
                        b.GetObservable(ForegroundProperty)
                    );
                    return new StackPanel
                    {
                        Orientation = Orientation.Horizontal,
                        Spacing = 10,
                        Children = { icon, Label(text ?? "") },
                    };
                }
            );
            Avalonia.Automation.AutomationProperties.SetName(b, name);
            b.Classes.Add("nav");
            Navigation.Children.Add(b);
        }
        KeyDown += Shortcuts;
        EnableDrop();
        websiteTimer.Tick += async (_, _) => await Safe(CheckDueWebsites);
        Opened += async (_, _) =>
            await Safe(async () =>
            {
                if (initializingDone)
                    return;
                initializingDone = true;
                if (File.Exists(PrefPath))
                    prefs = JsonSerializer.Deserialize<Preferences>(File.ReadAllText(PrefPath))
                        ?? new();
                ApplyTheme();
                if (
                    prefs.Workspace != null
                    && File.Exists(Path.Combine(prefs.Workspace, "workspace.db"))
                )
                    await Use(new Workspace(prefs.Workspace));
                else
                    await Go("Workspace");
                SetupMonitor();
                if (!prefs.TourSeen && !Program.BackgroundLaunch)
                    await Go("Quick tour");
            });
        Closed += (_, _) =>
        {
            monitor?.Dispose();
            job?.Cancel();
            watchTimer.Stop();
            websiteTimer.Stop();
        };
    }

    void SavePrefs()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(PrefPath)!);
        var temp = PrefPath + "." + Guid.NewGuid() + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(prefs));
        File.Move(temp, PrefPath, true);
    }

    void ApplyTheme() =>
        Application.Current!.RequestedThemeVariant = prefs.Dark
            ? ThemeVariant.Dark
            : ThemeVariant.Light;

    async Task Safe(Func<Task> work)
    {
        try
        {
            await work();
        }
        catch (OperationCanceledException)
        {
            vm.Status = "Cancelled";
        }
        catch (Exception ex)
        {
            vm.Status = "Action needs attention";
            var log = Path.Combine(Path.GetDirectoryName(PrefPath)!, "diagnostics.log");
            Directory.CreateDirectory(Path.GetDirectoryName(log)!);
            File.AppendAllText(log, $"{DateTime.UtcNow:o} {screen} {ex.GetType().Name}\n");
            string message = ex switch
            {
                InvalidDataException => ex.Message,
                UnauthorizedAccessException => "Access denied. Choose a folder you can write to.",
                IOException => ex.Message,
                InvalidOperationException => ex.Message,
                _ =>
                    "StudyDiff could not complete this operation. Check the file format, available storage, and workspace location.",
            };
            await Dialog("Action needs attention", Label(message), ["Close"]);
            if (Page.Content == null)
                await Go("Workspace");
        }
    }

    async Task<T> RunWork<T>(string text, Func<CancellationToken, T> work)
    {
        if (job != null)
            throw new InvalidOperationException("Finish or cancel the current operation first.");
        using var cts = new CancellationTokenSource();
        job = cts;
        vm.Busy = true;
        vm.Status = text;
        Page.IsEnabled = Navigation.IsEnabled = false;
        try
        {
            return await Task.Run(() => work(cts.Token));
        }
        finally
        {
            job = null;
            vm.Busy = false;
            Page.IsEnabled = Navigation.IsEnabled = true;
            if (vm.Status == text)
                vm.Status = "Ready";
        }
    }

    async Task Use(Workspace w)
    {
        selectedWebsite = null;
        canvasFailures.Clear();
        retryAfter.Clear();
        vm.Use(w);
        prefs.RecentWorkspaces = new[] { w.Root, prefs.Workspace }
            .OfType<string>()
            .Concat(prefs.RecentWorkspaces)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(8)
            .ToList();
        prefs.Workspace = w.Root;
        SavePrefs();
        course = document = version = unit = 0;
        using var db = w.Connect();
        course = db.Courses.OrderBy(c => c.Id).Select(c => c.Id).FirstOrDefault();
        if (screen == "Quick tour")
        {
            vm.Location = w.Info.Name;
            foreach (var button in Navigation.Children.OfType<Button>())
                button.IsEnabled = true;
            ShowTour(1);
        }
        else
            await Go("Overview");
        StartWatch();
        websiteTimer.Stop();
        websiteTimer.Start();
        if (prefs.BackupDays > 0)
        {
            var folder = Path.Combine(w.Root, "backups");
            Directory.CreateDirectory(folder);
            var last = Directory
                .GetFiles(folder, "auto-*.zip")
                .Select(File.GetLastWriteTimeUtc)
                .DefaultIfEmpty(DateTime.MinValue)
                .Max();
            if ((DateTime.UtcNow - last).TotalDays >= prefs.BackupDays)
                await RunWork("Creating scheduled backup", t =>
                {
                    Backup.Create(
                        w,
                        Path.Combine(folder, $"auto-{DateTime.UtcNow:yyyyMMdd-HHmmss}.zip"),
                        t
                    );
                    return 0;
                });
        }
    }

    async Task Go(string name)
    {
        if (job != null)
            return;
        if (name == "Workspaces" || !vm.Open && name is not ("Help" or "Quick tour"))
            name = "Workspace";
        if (screen == "Quick tour" && name != screen && !prefs.TourSeen)
        {
            prefs.TourSeen = true;
            SavePrefs();
        }
        screen = name;
        addingLink = false;
        ImportDocuments.IsVisible = name == "Documents";
        step = null;
        confirm = null;
        vm.Heading = name;
        vm.Location = vm.Open ? W.Info.Name : "StudyDiff";
        var active = name switch
        {
            "Quick tour" => "Help",
            "Workspace" => "Workspaces",
            _ => name,
        };
        foreach (var b in Navigation.Children.OfType<Button>())
        {
            b.IsEnabled = vm.Open || b.Content is "Help" or "Workspaces";
            b.Classes.Set("active", Equals(b.Content, active));
        }
        switch (name)
        {
            case "Quick tour":
                ShowTour(0);
                break;
            case "Help":
                ShowHelp();
                break;
            case "Workspace":
                Welcome();
                break;
            case "Overview":
                Overview();
                break;
            case "Courses":
                Courses();
                break;
            case "Documents":
                Library();
                break;
            case "Document":
                await Details();
                break;
            case "Compare":
                await CompareScreen();
                break;
            case "Notes":
            case "Flashcards":
                Items(name == "Notes" ? "Note" : "Flashcard");
                break;
            case "Review queue":
                await Reviews();
                break;
            case "Websites":
                Websites();
                break;
            case "Settings":
                Settings();
                break;
        }
    }

    Button Button(string name, Func<Task> action, bool primary = false)
    {
        var b = new Button { Content = name };
        if (primary)
            b.Classes.Add("primary");
        b.Click += async (_, _) => await Safe(action);
        return b;
    }

    static TextBlock Label(string s, string? cls = null)
    {
        var t = new TextBlock { Text = s, TextWrapping = TextWrapping.Wrap };
        if (cls != null)
            t.Classes.Add(cls);
        return t;
    }

    static StackPanel Stack(params Control[] controls)
    {
        var s = new StackPanel { Spacing = 10 };
        foreach (var c in controls)
            s.Children.Add(c);
        return s;
    }

    static WrapPanel Bar(params Control[] controls)
    {
        var p = new WrapPanel();
        foreach (var c in controls)
            p.Children.Add(c);
        return p;
    }

    static Grid Layout(Control top, Control main)
    {
        var g = new Grid { RowDefinitions = new("Auto,*") };
        Grid.SetRow(main, 1);
        g.Children.Add(top);
        g.Children.Add(main);
        return g;
    }

    static Grid Split(Control left, Control right, string cols = "2*,5,3*")
    {
        var g = new Grid { ColumnDefinitions = new(cols) };
        g.Children.Add(left);
        var s = new GridSplitter { Width = 4, HorizontalAlignment = HorizontalAlignment.Center };
        Grid.SetColumn(s, 1);
        g.Children.Add(s);
        Grid.SetColumn(right, 2);
        g.Children.Add(right);
        return g;
    }

    static ScrollViewer Scroll(Control child) =>
        new() { Content = child, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };

    static Border Panel(Control child)
    {
        var b = new Border
        {
            Child = child,
            Padding = new Thickness(16),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(3),
        };
        b.Classes.Add("panel");
        return b;
    }

    static TextBox Input(string value = "", bool multiline = false) =>
        new()
        {
            Text = value,
            AcceptsReturn = multiline,
            TextWrapping = TextWrapping.Wrap,
            MinHeight = multiline ? 96 : 32,
            MaxHeight = multiline ? 240 : 72,
        };

    static ComboBox Choices<T>(IEnumerable<T> choices, int index = 0)
    {
        var c = new ComboBox
        {
            ItemsSource = choices.ToArray(),
            MinWidth = 140,
            MaxWidth = 370,
            Margin = new Thickness(0, 0, 6, 6),
        };
        c.SelectedIndex = index;
        return c;
    }

    async Task<string?> Dialog(string title, Control content, string[] actions)
    {
        var w = new Window
        {
            Title = title,
            Width = 540,
            MaxHeight = 720,
            SizeToContent = SizeToContent.Height,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            CanResize = true,
        };
        var bar = new WrapPanel();
        foreach (var name in actions)
        {
            var b = new Button { Content = name };
            if (name == actions[^1])
                b.Classes.Add("primary");
            b.Click += (_, _) => w.Close(name);
            bar.Children.Add(b);
        }
        var stack = Stack(Label(title, "section"), content, bar);
        stack.Margin = new Thickness(22);
        w.Content = Scroll(stack);
        w.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape)
                w.Close();
            if (
                e.Key == Key.Enter
                && e.KeyModifiers.HasFlag(KeyModifiers.Control)
                && actions[^1] is "Still correct" or "Mark reviewed" or "Save" or "Open"
            )
                w.Close(actions[^1]);
            if (
                e.Key == Key.S
                && e.KeyModifiers.HasFlag(KeyModifiers.Control)
                && actions.Contains("Save")
            )
                w.Close("Save");
        };
        return await w.ShowDialog<string?>(this);
    }

    async Task<string?> Folder(string title) =>
        (
            await StorageProvider.OpenFolderPickerAsync(
                new() { Title = title, AllowMultiple = false }
            )
        )
            .FirstOrDefault()
            ?.TryGetLocalPath();

    async Task<string?> SaveAs(string title, string filename) =>
        (
            await StorageProvider.SaveFilePickerAsync(
                new() { Title = title, SuggestedFileName = filename }
            )
        )?.TryGetLocalPath();

    static string Required(TextBox t) =>
        string.IsNullOrWhiteSpace(t.Text)
            ? throw new InvalidDataException("Enter a value for the required field.")
            : t.Text.Trim();

    void Welcome()
    {
        vm.Heading = "Your workspaces";
        var recent = Stack();
        foreach (var path in prefs.RecentWorkspaces)
        {
            if (vm.Open && string.Equals(W.Root, path, StringComparison.OrdinalIgnoreCase))
                continue;
            if (!File.Exists(Path.Combine(path, "workspace.json")))
                continue;
            if (recent.Children.Count == 0)
                recent.Children.Add(Label("Recently opened", "section"));
            recent.Children.Add(Button(Path.GetFileName(path), () => Use(new Workspace(path))));
            recent.Children.Add(Label(path, "meta"));
        }
        Page.Content = Scroll(
            Stack(
                Panel(
                    Stack(
                        Label(
                            vm.Open ? $"Current workspace · {W.Info.Name}" : "Choose a workspace",
                            "section"
                        ),
                        Label(
                            vm.Open
                                ? W.Root
                                : "Keep courses, notes and revision history together in a folder on your computer."
                        ),
                        Bar(
                            Button("Create workspace", Create, true),
                            Button("Open workspace", Open),
                            Button("Restore backup", Restore)
                        )
                    )
                ),
                recent,
                Panel(
                    Stack(
                        Label("Try StudyDiff with sample files", "section"),
                        Label(
                            "Explore two editions of a delivery pipelines lecture and review the notes linked to its slides."
                        ),
                        Bar(Button("Open sample workspace", Sample))
                    )
                )
            )
        );
    }

    async Task Create()
    {
        var parent = await Folder("Choose where to create the workspace");
        if (parent == null)
            return;
        var name = Input("My semester");
        if (
            await Dialog(
                "Create workspace",
                Stack(Label("Workspace name"), name),
                ["Cancel", "Create"]
            ) != "Create"
        )
            return;
        await Use(new Workspace(NewFolder(parent, Required(name)), true, Required(name)));
    }

    static string NewFolder(string parent, string name)
    {
        if (
            name is "." or ".."
            || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0
            || Path.GetFileName(name) != name
        )
            throw new InvalidDataException("Use a folder name without path separators.");
        return Path.Combine(parent, name);
    }

    async Task Open()
    {
        if (await Folder("Open StudyDiff workspace") is { } path)
            await Use(new Workspace(path));
    }

    async Task Sample()
    {
        var path = Path.Combine(Path.GetDirectoryName(PrefPath)!, "Samples", "Revision studio");
        var w = File.Exists(Path.Combine(path, "workspace.json"))
            ? new Workspace(path)
            : await RunWork("Preparing sample documents", t =>
                Demo.Create(path, Path.Combine(AppContext.BaseDirectory, "Samples"), t)
            );
        await Use(w);
    }

    async Task Restore()
    {
        var file = (
            await StorageProvider.OpenFilePickerAsync(
                new()
                {
                    Title = "Open StudyDiff backup",
                    FileTypeFilter = [new("Backup") { Patterns = ["*.zip"] }],
                }
            )
        )
            .FirstOrDefault()
            ?.TryGetLocalPath();
        if (
            file == null
            || await Folder("Choose a parent folder for the restored workspace") is not { } parent
        )
            return;
        var name = Input("Restored workspace");
        if (
            await Dialog(
                "Restore workspace",
                Stack(Label("New folder name"), name),
                ["Cancel", "Restore"]
            ) != "Restore"
        )
            return;
        var path = NewFolder(parent, Required(name));
        await Use(
            await RunWork("Verifying backup and restoring files", t =>
                Backup.Restore(file, path, t)
            )
        );
    }

    async void ImportClick(object? sender, RoutedEventArgs e) => await Safe(() => Import(false));

    async void PaletteClick(object? sender, RoutedEventArgs e) => await Safe(Palette);

    void CancelClick(object? sender, RoutedEventArgs e) => job?.Cancel();

    async void Shortcuts(object? sender, KeyEventArgs e)
    {
        if (job != null)
        {
            if (e.Key == Key.Escape)
                job.Cancel();
            return;
        }
        Func<Task>? action = (e.Key, e.KeyModifiers) switch
        {
            (Key.K, KeyModifiers.Control) or (Key.F, KeyModifiers.Control) => Palette,
            (Key.O, KeyModifiers.Control) when vm.Open => () => Import(false),
            (Key.O, KeyModifiers.Control | KeyModifiers.Shift) when vm.Open => () => Import(true),
            (Key.N, KeyModifiers.Control) when course > 0 => () => EditItem("Note"),
            (Key.Enter, KeyModifiers.Control) => confirm,
            _ => null,
        };
        if (action != null)
        {
            e.Handled = true;
            await Safe(action);
        }
        if (step != null && e.KeyModifiers == KeyModifiers.Alt && e.Key is Key.Down or Key.Up)
        {
            e.Handled = true;
            step(e.Key == Key.Down ? 1 : -1);
        }
    }
}
