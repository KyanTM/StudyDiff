using System.IO;
using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Microsoft.EntityFrameworkCore;
using StudyDiff.Storage;

namespace StudyDiff.Desktop;

public partial class MainWindow
{
    readonly DispatcherTimer watchTimer = new() { Interval = TimeSpan.FromSeconds(8) };

    record Watch(string? Path, bool Paused = false, string Ignore = "~$*", bool AutoImport = false);

    Watch watch = new(null);
    readonly Dictionary<string, (long Bytes, long Time)> seen = new(
        StringComparer.OrdinalIgnoreCase
    );
    readonly HashSet<string> suggestions = new(StringComparer.OrdinalIgnoreCase);
    bool polling;
    bool timerInitialized;

    void StartWatch()
    {
        watchTimer.Stop();
        seen.Clear();
        suggestions.Clear();
        var file = Path.Combine(W.Root, "monitor.json");
        watch = File.Exists(file)
            ? JsonSerializer.Deserialize<Watch>(File.ReadAllText(file)) ?? new(null)
            : new(null);
        if (!timerInitialized)
        {
            watchTimer.Tick += async (_, _) => await Safe(Poll);
            timerInitialized = true;
        }
        if (!watch.Paused && watch.Path != null)
            watchTimer.Start();
    }

    void SaveWatch()
    {
        File.WriteAllText(Path.Combine(W.Root, "monitor.json"), JsonSerializer.Serialize(watch));
        StartWatch();
    }

    async Task Poll()
    {
        if (
            polling
            || job != null
            || watch.Paused
            || watch.Path == null
            || !Directory.Exists(watch.Path)
        )
            return;
        polling = true;
        var root = watch.Path;
        var workspace = W;
        try
        {
            var files = await Task.Run(() =>
                Directory
                    .EnumerateFiles(
                        root,
                        "*",
                        new EnumerationOptions
                        {
                            RecurseSubdirectories = true,
                            IgnoreInaccessible = true,
                            AttributesToSkip =
                                FileAttributes.ReparsePoint
                                | FileAttributes.Hidden
                                | FileAttributes.System,
                        }
                    )
                    .Where(p =>
                        !Path.GetFullPath(p)
                            .StartsWith(
                                workspace.Root + Path.DirectorySeparatorChar,
                                StringComparison.OrdinalIgnoreCase
                            )
                    )
                    .Where(Supported)
                    .Where(p =>
                        !watch
                            .Ignore.Split(';', StringSplitOptions.RemoveEmptyEntries)
                            .Any(pattern =>
                                System.IO.Enumeration.FileSystemName.MatchesSimpleExpression(
                                    pattern.Trim(),
                                    Path.GetFileName(p),
                                    true
                                )
                            )
                    )
                    .Select(p => new FileInfo(p))
                    .Where(f => f.Exists)
                    .Select(f => (f.FullName, Stamp: (f.Length, f.LastWriteTimeUtc.Ticks)))
                    .ToList()
            );
            if (root != watch.Path || workspace != W)
                return;
            using var db = W.Connect();
            foreach (var f in files)
            {
                if (seen.TryGetValue(f.FullName, out var prior) && prior == f.Stamp)
                {
                    if (
                        !db.Editions.Any(v =>
                            v.Source == f.FullName
                            && v.Size == prior.Bytes
                            && v.Imported >= new DateTime(prior.Time, DateTimeKind.Utc)
                        )
                    )
                        suggestions.Add(f.FullName);
                }
                else
                {
                    seen[f.FullName] = f.Stamp;
                    suggestions.Remove(f.FullName);
                }
            }
            suggestions.RemoveWhere(p => !File.Exists(p));
            if (watch.AutoImport && IsActive && !vm.Busy)
            {
                foreach (var path in suggestions.ToArray())
                {
                    var targets = (
                        from e in db.Editions
                        join d in db.Documents on e.DocumentId equals d.Id
                        where e.Source == path
                        select new { d.Id, d.CourseId }
                    )
                        .Distinct()
                        .Take(2)
                        .ToList();
                    if (targets.Count != 1)
                        continue;
                    var target = targets[0];
                    try
                    {
                        bool saved = await RunWork("Checking a monitored revision", t =>
                        {
                            using var file = workspace.Prepare(path, t);
                            var matches = workspace.Suggestions(file, target.CourseId, t);
                            if (
                                matches.Count != 1
                                || matches[0].DocumentId != target.Id
                                || matches[0].Score < .80
                            )
                                return false;
                            workspace.Import(file, target.CourseId, target.Id, t);
                            return true;
                        });
                        if (saved)
                            suggestions.Remove(path);
                    }
                    catch (IOException)
                    { /* A writer may still hold this file. Retry on the next stable scan. */
                    }
                }
            }
            if (suggestions.Count > 0)
                vm.Status = $"{suggestions.Count} monitored files ready · open Settings to inspect";
        }
        finally
        {
            polling = false;
        }
    }

    async Task Palette()
    {
        var query = Input();
        query.Watermark = "Search commands, courses, passages and study items";
        var history = new CheckBox { Content = "Include historical versions" };
        var list = new ListBox { Height = 260 };
        int generation = 0;
        async Task Fill()
        {
            int seq = ++generation;
            string q = query.Text?.Trim() ?? "";
            bool hist = history.IsChecked == true;
            var rows = Sections
                .Where(n => vm.Open && n.Contains(q, StringComparison.OrdinalIgnoreCase))
                .Select(n => new Row(n, "Navigate", () => Go(n)))
                .ToList();
            var commands = new Row[]
            {
                new("Import files", "Ctrl O", () => Import(false)),
                new("Switch theme", "Appearance", () =>
                {
                    prefs.Dark = !prefs.Dark;
                    ApplyTheme();
                    SavePrefs();
                    return Task.CompletedTask;
                }),
                new("Switch workspace", "Workspace", () => Go("Workspace")),
            };
            rows.AddRange(
                commands.Where(c => c.Name.Contains(q, StringComparison.OrdinalIgnoreCase))
            );
            if (vm.Open && q.Length > 0)
            {
                var workspace = W;
                var more = await Task.Run(() =>
                {
                    using var db = workspace.Connect();
                    var result = new List<Row>();
                    result.AddRange(
                        db.Courses.Where(c =>
                                Microsoft.EntityFrameworkCore.EF.Functions.Like(
                                    c.Name,
                                    "%" + q + "%"
                                )
                            )
                            .Take(20)
                            .ToList()
                            .Select(c => new Row(c.Name, "Course", () =>
                            {
                                course = c.Id;
                                return Go("Courses");
                            }))
                    );
                    result.AddRange(
                        db.Documents.Where(d =>
                                Microsoft.EntityFrameworkCore.EF.Functions.Like(
                                    d.Name,
                                    "%" + q + "%"
                                )
                            )
                            .Take(30)
                            .ToList()
                            .Select(d => new Row(d.Name, "Document", () => OpenDocument(d.Id)))
                    );
                    result.AddRange(
                        db.Items.Where(i =>
                                Microsoft.EntityFrameworkCore.EF.Functions.Like(
                                    i.Title + " " + i.Body + " " + i.Tags,
                                    "%" + q + "%"
                                )
                            )
                            .Take(30)
                            .ToList()
                            .Select(i => new Row(i.Title, i.Kind, () => EditItem(i.Kind, i.Id)))
                    );
                    result.AddRange(
                        Search
                            .Find(workspace, q, hist)
                            .Select(h => new Row(
                                h.Text,
                                $"{h.Name}   /   v{h.Number} · unit {h.Position + 1}",
                                () => OpenDocument(h.Document, h.Version, h.Position)
                            ))
                    );
                    return result;
                });
                rows.AddRange(more);
            }
            if (seq != generation)
                return;
            list.ItemsSource = rows;
            list.SelectedIndex = rows.Count > 0 ? 0 : -1;
        }
        query.TextChanged += async (_, _) =>
        {
            int seq = generation;
            await Task.Delay(130);
            if (seq == generation)
                await Safe(Fill);
        };
        history.IsCheckedChanged += async (_, _) => await Safe(Fill);
        await Fill();
        if (
            await Dialog("Search workspace", Stack(query, history, list), ["Close", "Open"])
                == "Open"
            && list.SelectedItem is Row r
        )
            await r.Open();
    }

    async Task ClearPreviews()
    {
        string path = Path.Combine(W.Root, "previews");
        if (!Directory.Exists(path))
        {
            vm.Status = "No generated copies to clear";
            return;
        }
        if (
            await Dialog(
                "Clear generated copies?",
                Label(
                    "Close any originals opened through StudyDiff first. Only generated viewing copies are removed."
                ),
                ["Cancel", "Clear"]
            ) != "Clear"
        )
            return;
        int n = await RunWork("Clearing generated copies", t =>
        {
            int removed = 0;
            foreach (var folder in Directory.EnumerateDirectories(path))
            {
                if (
                    !Guid.TryParseExact(Path.GetFileName(folder), "N", out _)
                    || File.GetAttributes(folder).HasFlag(FileAttributes.ReparsePoint)
                )
                    continue;
                foreach (var file in Directory.EnumerateFiles(folder))
                {
                    t.ThrowIfCancellationRequested();
                    if (Path.GetFileNameWithoutExtension(file) == "Original" && Supported(file))
                    {
                        File.Delete(file);
                        removed++;
                    }
                }
                if (!Directory.EnumerateFileSystemEntries(folder).Any())
                    Directory.Delete(folder);
            }
            return removed;
        });
        vm.Status = $"{n} generated viewing copies removed";
    }

    void Settings()
    {
        var folder = watch.Path ?? "No folder selected";
        var ignore = Input(watch.Ignore);
        var days = Choices(
            new[] { "Manual only", "Daily", "Weekly" },
            prefs.BackupDays switch
            {
                1 => 1,
                7 => 2,
                _ => 0,
            }
        );
        var backup = Button("Create backup", async () =>
        {
            if (
                await SaveAs(
                    "Save workspace backup",
                    $"StudyDiff-{DateTime.Now:yyyyMMdd-HHmmss}.zip"
                ) is
                { } path
            )
            {
                await RunWork("Creating consistent backup", t =>
                {
                    Backup.Create(W, path, t);
                    return 0;
                });
                vm.Status = "Backup verified and saved";
            }
        });
        var auto = new CheckBox
        {
            Content =
                "Automatically import a unique, strongly matching revision from a previously imported path",
            IsChecked = watch.AutoImport,
        };
        auto.IsCheckedChanged += (_, _) =>
        {
            watch = watch with { AutoImport = auto.IsChecked == true };
            SaveWatch();
        };
        var suggest = new CheckBox
        {
            Content = "Preselect a likely existing document during import",
            IsChecked = prefs.SuggestVersions,
        };
        suggest.IsCheckedChanged += (_, _) =>
        {
            prefs.SuggestVersions = suggest.IsChecked == true;
            SavePrefs();
        };
        var comparisonMode = Choices(
            new[] { "Side by side", "Unified diff", "Structure" },
            Math.Clamp(prefs.ComparisonMode, 0, 2)
        );
        comparisonMode.SelectionChanged += (_, _) =>
        {
            prefs.ComparisonMode = comparisonMode.SelectedIndex;
            SavePrefs();
        };
        var unchanged = new CheckBox
        {
            Content = "Include unchanged units by default",
            IsChecked = prefs.ShowUnchanged,
        };
        unchanged.IsCheckedChanged += (_, _) =>
        {
            prefs.ShowUnchanged = unchanged.IsChecked == true;
            SavePrefs();
        };
        var shortcut = Input();
        shortcut.Watermark = "Find shortcut";
        var reference = Label("", "meta");
        string[] keys =
        [
            "Ctrl K / Ctrl F     Search workspace",
            "Ctrl O               Import files",
            "Ctrl Shift O         Import folder",
            "Ctrl N               Create note",
            "Ctrl S               Save item in editor",
            "Alt ↑ / Alt ↓       Previous / next change",
            "Ctrl Enter           Confirm dialog action",
            "Esc                  Cancel operation or close dialog",
        ];
        void Keys() =>
            reference.Text = string.Join(
                "\n",
                keys.Where(k => k.Contains(shortcut.Text ?? "", StringComparison.OrdinalIgnoreCase))
            );
        shortcut.TextChanged += (_, _) => Keys();
        Keys();
        using var db = W.Connect();
        long bytes = db
            .Editions.Select(v => new { v.Digest, v.Size })
            .Distinct()
            .AsEnumerable()
            .Sum(v => v.Size);
        Page.Content = Scroll(
            Stack(
                Panel(
                    Stack(
                        Label("Workspace", "section"),
                        Label(W.Root),
                        Label(
                            $"{bytes / 1048576d:N1} MiB in originals   ·   Local SQLite storage   ·   Unencrypted",
                            "meta"
                        ),
                        Bar(
                            Button("Switch workspace", () => Go("Workspace")),
                            Button("Clear generated copies", ClearPreviews),
                            Button("Switch light / dark", () =>
                            {
                                prefs.Dark = !prefs.Dark;
                                ApplyTheme();
                                SavePrefs();
                                return Task.CompletedTask;
                            })
                        )
                    )
                ),
                BackgroundSettings(),
                Panel(
                    Stack(
                        Label("Backup & restore", "section"),
                        Label("Automatic backup interval · checked when the workspace opens"),
                        Bar(days, Button("Save interval", () =>
                            {
                                prefs.BackupDays = days.SelectedIndex switch
                                {
                                    1 => 1,
                                    2 => 7,
                                    _ => 0,
                                };
                                SavePrefs();
                                vm.Status = "Backup interval saved";
                                return Task.CompletedTask;
                            })),
                        Bar(backup, Button("Restore to new folder", Restore))
                    )
                ),
                Panel(
                    Stack(
                        Label("Monitored folder", "section"),
                        Label(folder),
                        auto,
                        Label("File patterns to ignore · separate with semicolons"),
                        ignore,
                        Bar(Button("Choose folder", async () =>
                            {
                                if (await Folder("Monitor a course folder") is { } f)
                                {
                                    watch = new(
                                        f,
                                        false,
                                        ignore.Text ?? "",
                                        auto.IsChecked == true
                                    );
                                    SaveWatch();
                                    Settings();
                                }
                            }), Button(watch.Paused ? "Resume" : "Pause", () =>
                            {
                                watch = watch with { Paused = !watch.Paused };
                                SaveWatch();
                                Settings();
                                return Task.CompletedTask;
                            }), Button("Save patterns", () =>
                            {
                                watch = watch with { Ignore = ignore.Text ?? "" };
                                SaveWatch();
                                return Task.CompletedTask;
                            }), Button("Inspect suggestions", async () =>
                            {
                                if (suggestions.Count == 0)
                                {
                                    await Dialog(
                                        "Monitored files",
                                        Label("No stable new or updated files detected."),
                                        ["Close"]
                                    );
                                    return;
                                }
                                await Import(false, null, suggestions.ToArray());
                            }))
                    )
                ),
                Panel(
                    Stack(
                        Label("Import and comparison", "section"),
                        suggest,
                        Label("Default comparison view"),
                        comparisonMode,
                        unchanged
                    )
                ),
                Panel(Stack(Label("Keyboard shortcuts", "section"), shortcut, reference)),
                Panel(
                    Stack(
                        Label("StudyDiff 1.4.3", "section"),
                        Label(
                            "Documents stay in this workspace. The application uses no analytics or network service. Dependency licenses accompany the distribution."
                        )
                    )
                )
            )
        );
    }

    void EnableDrop()
    {
        DragDrop.SetAllowDrop(this, true);
#pragma warning disable CS0618
        AddHandler(DragDrop.DragOverEvent, (_, e) =>
        {
            e.DragEffects =
                vm.Open && e.Data.Contains(DataFormats.Files)
                    ? DragDropEffects.Copy
                    : DragDropEffects.None;
            e.Handled = true;
        });
        AddHandler(DragDrop.DropEvent, async (_, e) =>
        {
            var paths = e
                .Data.GetFiles()
                ?.Select(f => f.TryGetLocalPath())
                .OfType<string>()
                .Where(Supported)
                .ToArray();
            if (paths?.Length > 0)
                await Safe(() => Import(false, null, paths));
        });
#pragma warning restore CS0618
    }
}
