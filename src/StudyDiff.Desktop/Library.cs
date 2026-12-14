using System.Diagnostics;
using System.IO;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using StudyDiff.Core;
using StudyDiff.Storage;

namespace StudyDiff.Desktop;

public partial class MainWindow
{
    sealed record Row(string Name, string Detail, Func<Task> Open)
    {
        public override string ToString() => Name + "    ·    " + Detail;
    }

    Control Rows(IEnumerable<Row> source, string empty, bool filter = true)
    {
        var rows = source.ToList();
        if (rows.Count == 0)
            return Panel(Label(empty));
        var search = Input();
        search.Watermark = "Filter list";
        var list = new ListBox
        {
            ItemsSource = rows,
            ItemTemplate = new Avalonia.Controls.Templates.FuncDataTemplate<Row>(
                (r, _) =>
                {
                    var p = Stack(Label(r!.Name), Label(r.Detail, "meta"));
                    p.Spacing = 2;
                    p.Margin = new Thickness(4);
                    return p;
                }
            ),
        };
        list.DoubleTapped += async (_, _) =>
        {
            if (list.SelectedItem is Row r)
                await Safe(r.Open);
        };
        list.KeyDown += async (_, e) =>
        {
            if (e.Key == Avalonia.Input.Key.Enter && list.SelectedItem is Row r)
            {
                e.Handled = true;
                await Safe(r.Open);
            }
        };
        search.TextChanged += (_, _) =>
            list.ItemsSource = rows.Where(r =>
                    r.ToString().Contains(search.Text ?? "", StringComparison.OrdinalIgnoreCase)
                )
                .ToList();
        return Layout(Bar(filter ? search : new TextBlock(), Button("Open selected", async () =>
                {
                    if (list.SelectedItem is Row r)
                        await r.Open();
                })), list);
    }

    void Overview()
    {
        using var db = W.Connect();
        int count = db.Reviews.Count(r => r.Resolved == null);
        var latest = (
            from v in db.Editions
            join d in db.Documents on v.DocumentId equals d.Id
            join c in db.Courses on d.CourseId equals c.Id
            orderby v.Imported descending
            select new
            {
                d.Id,
                d.Name,
                c.Code,
                v.Number,
                v.Imported,
            }
        )
            .Take(20)
            .ToList();
        var rows = latest.Select(x => new Row(
            x.Name,
            $"{x.Code}   /   v{x.Number}   /   {x.Imported.ToLocalTime():dd MMM HH:mm}",
            () => OpenDocument(x.Id)
        ));
        var notes = db
            .Items.OrderByDescending(x => x.Updated)
            .Take(8)
            .ToList()
            .Select(x => new Row(x.Title, x.Kind, () => EditItem(x.Kind, x.Id)));
        var links = CourseWeb.List(W).Count;
        var start = Stack(
            Label("What would you like to do?", "section"),
            Label("Follow an online course or Canvas PowerPoint to get notified when it changes."),
            Bar(
                Button(
                    links == 0 ? "Track a link" : $"View tracked links ({links})",
                    () => Go("Websites"),
                    true
                )
            ),
            Label(
                course == 0
                    ? "Have files on your computer? Create a course first, then import your slides, Word documents or PDFs."
                    : "Compare files on your computer. Import a PowerPoint, Word document or PDF, then add a revised copy."
            ),
            course == 0
                ? Bar(Button("Create course", NewCourse, true))
                : Bar(
                    Button("Import files", () => Import(false)),
                    Button("Import folder", () => Import(true)),
                    Button("Create course", NewCourse)
                )
        );
        if (count > 0)
            start.Children.Insert(
                0,
                Bar(Button($"Review changed sources ({count})", () => Go("Review queue"), true))
            );
        if (latest.Count == 0 && !notes.Any())
        {
            Page.Content = Scroll(Panel(start));
            return;
        }
        Page.Content = Layout(
            Panel(start),
            Split(
                Layout(
                    Label("Recent imports", "section"),
                    Rows(rows, "No documents imported yet.", false)
                ),
                Layout(
                    Label("Recently edited study material", "section"),
                    Rows(notes, "Create a note or flashcard from a document.", false)
                )
            )
        );
    }

    async Task NewCourse()
    {
        using var db = W.Connect();
        var name = Input();
        var code = Input();
        var teacher = Input();
        var description = Input();
        var periods = db.Periods.ToList();
        var period = Choices(periods.Select(p => p.Name));
        var newPeriod = Input();
        newPeriod.Watermark = "Optional new semester";
        if (
            await Dialog(
                "Create course",
                Stack(
                    Label("Give your course a name. The other details are optional."),
                    Label("Course name"),
                    name,
                    Label("Course code"),
                    code,
                    Label("Teacher"),
                    teacher,
                    Label("Description"),
                    description,
                    Label("Academic period"),
                    period,
                    newPeriod
                ),
                ["Cancel", "Create"]
            ) != "Create"
        )
            return;
        using var tx = db.Database.BeginTransaction();
        int pid = periods[Math.Max(0, period.SelectedIndex)].Id;
        if (!string.IsNullOrWhiteSpace(newPeriod.Text))
        {
            var p = db.Periods.Add(new() { Name = newPeriod.Text.Trim() }).Entity;
            db.SaveChanges();
            pid = p.Id;
        }
        var c = db
            .Courses.Add(
                new()
                {
                    Name = Required(name),
                    Code = code.Text ?? "",
                    Teacher = teacher.Text ?? "",
                    Description = description.Text ?? "",
                    PeriodId = pid,
                }
            )
            .Entity;
        db.SaveChanges();
        tx.Commit();
        course = c.Id;
        if (screen == "Quick tour")
            ShowTour(2);
        else
            await Go("Courses");
    }

    void Courses()
    {
        using var db = W.Connect();
        var all = db.Courses.OrderBy(c => c.Name).ToList();
        var selected = all.Find(c => c.Id == course);
        var left = Rows(all.Select(c => new Row(c.Name, c.Code + "   " + c.Teacher, () =>
            {
                course = c.Id;
                return Go("Courses");
            })), "Create your first course.");
        Control right = Label("Select a course.");
        if (selected != null)
        {
            var docs = db.Documents.Where(d => d.CourseId == course).OrderBy(d => d.Name).ToList();
            right = Layout(
                Stack(
                    Label(selected.Code, "meta"),
                    Label(selected.Name, "section"),
                    Label(selected.Description),
                    Bar(
                        Button("Import files", () => Import(false)),
                        Button("Course notes", () => Go("Notes")),
                        Button("Course flashcards", () => Go("Flashcards"))
                    )
                ),
                Rows(
                    docs.Select(d => new Row(d.Name, d.Extension.ToUpperInvariant(), () =>
                        OpenDocument(d.Id)
                    )),
                    "Import a document into this course."
                )
            );
        }
        Page.Content = Layout(
            Bar(Button("Create course", NewCourse, true)),
            Split(left, Panel(right))
        );
    }

    sealed record LibraryEntry(
        int Id,
        string Name,
        string Format,
        string Course,
        int Version,
        DateTime Imported,
        int Reviews
    );

    static Grid LibraryLine(params string[] labels)
    {
        var row = new Grid
        {
            ColumnDefinitions = new("2.2*,56,1.3*,48,90,52"),
            HorizontalAlignment = HorizontalAlignment.Stretch,
            Margin = new Thickness(4),
        };
        for (int i = 0; i < labels.Length; i++)
        {
            var text = Label(labels[i], i is 1 or 3 or 4 or 5 ? "meta" : null);
            text.TextWrapping = TextWrapping.NoWrap;
            text.TextTrimming = TextTrimming.CharacterEllipsis;
            Grid.SetColumn(text, i);
            row.Children.Add(text);
        }
        return row;
    }

    void Library()
    {
        using var db = W.Connect();
        var rows = (
            from d in db.Documents
            join c in db.Courses on d.CourseId equals c.Id
            select new LibraryEntry(
                d.Id,
                d.Name,
                d.Extension,
                c.Name,
                db.Editions.Where(v => v.DocumentId == d.Id).Max(v => v.Number),
                db.Editions.Where(v => v.DocumentId == d.Id).Max(v => v.Imported),
                (
                    from r in db.Reviews
                    join rev in db.Revisions on r.RevisionId equals rev.Id
                    join v in db.Editions on rev.NewId equals v.Id
                    where v.DocumentId == d.Id && r.Resolved == null
                    select r.Id
                ).Count()
            )
        ).ToList();
        var search = Input();
        search.Watermark = "Filter documents";
        var sort = Choices(new[] { "Document name", "Last imported", "Course", "Open reviews" });
        var list = new ListBox
        {
            SelectionMode = SelectionMode.Multiple | SelectionMode.Toggle,
            ItemTemplate = new Avalonia.Controls.Templates.FuncDataTemplate<LibraryEntry>(
                (r, _) =>
                    LibraryLine(
                        r!.Name,
                        r.Format.TrimStart('.').ToUpperInvariant(),
                        r.Course,
                        "v" + r.Version,
                        r.Imported.ToLocalTime().ToString("dd MMM yy"),
                        r.Reviews.ToString()
                    )
            ),
        };
        Task OpenSelected() =>
            list.SelectedItem is LibraryEntry entry ? OpenDocument(entry.Id) : Task.CompletedTask;
        list.DoubleTapped += async (_, _) => await Safe(OpenSelected);
        list.KeyDown += async (_, e) =>
        {
            if (e.Key == Avalonia.Input.Key.Enter)
            {
                e.Handled = true;
                await Safe(OpenSelected);
            }
        };
        void Refresh()
        {
            var match = rows.Where(r =>
                (r.Name + " " + r.Course + " " + r.Format).Contains(
                    search.Text ?? "",
                    StringComparison.OrdinalIgnoreCase
                )
            );
            list.ItemsSource = (
                sort.SelectedIndex switch
                {
                    1 => match.OrderByDescending(r => r.Imported),
                    2 => match.OrderBy(r => r.Course).ThenBy(r => r.Name),
                    3 => match.OrderByDescending(r => r.Reviews),
                    _ => match.OrderBy(r => r.Name),
                }
            ).ToList();
        }
        async Task ExportSelected()
        {
            var chosen = list.SelectedItems!.Cast<LibraryEntry>().ToArray();
            if (chosen.Length == 0)
                return;
            if (await Folder("Export selected current originals") is not { } folder)
                return;
            await RunWork("Exporting selected documents", t =>
            {
                using var store = W.Connect();
                foreach (var entry in chosen)
                {
                    t.ThrowIfCancellationRequested();
                    var ed = store
                        .Editions.Where(v => v.DocumentId == entry.Id)
                        .OrderByDescending(v => v.Number)
                        .First();
                    var name = Path.GetFileName(ed.Filename);
                    var target = Path.Combine(folder, name);
                    for (int n = 2; File.Exists(target); n++)
                        target = Path.Combine(
                            folder,
                            Path.GetFileNameWithoutExtension(name) + " (" + n + ")" + entry.Format
                        );
                    File.Copy(W.Original(ed.Digest), target);
                }
                return 0;
            });
        }
        search.TextChanged += (_, _) => Refresh();
        sort.SelectionChanged += (_, _) => Refresh();
        Refresh();
        var header = Stack(
            Bar(
                search,
                sort,
                Button("Import folder", () => Import(true)),
                Button("Open selected", OpenSelected),
                Button("Export selected", ExportSelected)
            ),
            LibraryLine("Document", "Type", "Course", "Ver.", "Imported", "Open")
        );
        Page.Content = Layout(
            header,
            rows.Count == 0
                ? Panel(
                    Stack(
                        Label(
                            "Choose Import files for a PowerPoint, Word document or PDF. If you have no courses yet, StudyDiff will ask you to create one first."
                        ),
                        Bar(Button("Track a website or Canvas link", () => Go("Websites")))
                    )
                )
                : list
        );
    }

    async Task OpenDocument(int id, int edition = 0, int position = 0)
    {
        document = id;
        version = edition;
        unit = position;
        using var db = W.Connect();
        course = db.Documents.Single(d => d.Id == id).CourseId;
        await Go("Document");
    }

    async Task Import(bool folder, int? target = null, string[]? paths = null)
    {
        if (!vm.Open || job != null)
            return;
        using var db = W.Connect();
        var courses = db.Courses.OrderBy(c => c.Name).ToList();
        if (courses.Count == 0)
        {
            await NewCourse();
            courses = db.Courses.OrderBy(c => c.Name).ToList();
            if (courses.Count == 0)
                return;
        }
        if (paths == null && folder)
        {
            if (await Folder("Import documents from folder") is not { } p)
                return;
            paths = Directory.GetFiles(p).Where(Supported).ToArray();
        }
        if (paths == null)
            paths = (
                await StorageProvider.OpenFilePickerAsync(
                    new()
                    {
                        Title = "Import course documents",
                        AllowMultiple = true,
                        FileTypeFilter =
                        [
                            new("Course documents") { Patterns = ["*.pptx", "*.docx", "*.pdf"] },
                        ],
                    }
                )
            )
                .Select(x => x.TryGetLocalPath())
                .OfType<string>()
                .ToArray();
        if (paths.Length == 0)
            return;
        if (target == null)
        {
            var chooser = Choices(courses, Math.Max(0, courses.FindIndex(c => c.Id == course)));
            if (
                await Dialog(
                    "Import documents",
                    Stack(Label($"{paths.Length} selected · assign to course"), chooser),
                    ["Cancel", "Continue"]
                ) != "Continue"
            )
                return;
            course = ((Course)chooser.SelectedItem!).Id;
        }
        var failures = new List<string>();
        int imported = 0,
            duplicates = 0,
            last = 0;
        foreach (var path in paths)
        {
            try
            {
                using var file = await RunWork($"Reading {Path.GetFileName(path)}", t =>
                    W.Prepare(path, t)
                );
                var dest = target;
                if (
                    dest == null
                    && !db.Editions.Any(v =>
                        v.Digest == file.Hash
                        && db.Documents.Any(d => d.Id == v.DocumentId && d.CourseId == course)
                    )
                )
                {
                    var matches = await RunWork("Checking document history", t =>
                        W.Suggestions(file, course, t)
                    );
                    if (matches.Count > 0)
                    {
                        var choice = Choices(
                            new[] { "Create a separate document" }.Concat(
                                matches.Select(m => $"{m.Name}   ·   {m.Score:P0} matched units")
                            ),
                            prefs.SuggestVersions && matches[0].Score >= .5 ? 1 : 0
                        );
                        if (
                            await Dialog(
                                "Confirm document identity",
                                Stack(
                                    Label(Path.GetFileName(path)),
                                    Label("Choose the document this version belongs to."),
                                    choice
                                ),
                                ["Skip", "Import"]
                            ) != "Import"
                        )
                            continue;
                        if (choice.SelectedIndex > 0)
                            dest = matches[choice.SelectedIndex - 1].DocumentId;
                    }
                }
                var result = await RunWork("Saving version and checking linked passages", t =>
                    W.Import(file, course, dest, t)
                );
                last = result.Document;
                if (result.Duplicate)
                    duplicates++;
                else
                    imported++;
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (Exception ex)
            {
                failures.Add(
                    Path.GetFileName(path)
                        + " — "
                        + (
                            ex is InvalidDataException
                                ? ex.Message
                                : "Could not read or store this document. Check its format and file permissions."
                        )
                );
            }
        }
        if (last > 0)
            await OpenDocument(last);
        vm.Status =
            $"{imported} imported   ·   {duplicates} identical   ·   {failures.Count} failed";
        if (failures.Count > 0)
            await Dialog("Import report", Label(string.Join("\n", failures)), ["Close"]);
    }

    static bool Supported(string path) =>
        Path.GetExtension(path).ToLowerInvariant() is ".pptx" or ".docx" or ".pdf";

    async Task Details()
    {
        using var db = W.Connect();
        var d = db.Documents.Single(x => x.Id == document);
        vm.Heading = d.Name;
        vm.Location = W.Info.Name + "   /   " + db.Courses.Single(c => c.Id == course).Name;
        var editions = await RunWork("Reading version history", _ =>
            VersionHistory.List(W, document)
        );
        var ed = editions.Find(e => e.Id == version) ?? editions[0];
        version = ed.Id;
        var units = await RunWork("Loading structured preview", _ => VersionHistory.Read(W, ed.Id));
        unit = Math.Clamp(unit, 0, Math.Max(0, units.Length - 1));
        var versions = Choices(editions, editions.IndexOf(ed));
        versions.SelectionChanged += async (_, _) =>
        {
            if (versions.SelectedItem is EditionSummary v)
                await Safe(() => OpenDocument(document, v.Id));
        };
        var list = new ListBox
        {
            ItemsSource = units.Select((u, i) => $"{i + 1:D2}   {u.Title}").ToArray(),
            SelectedIndex = units.Length == 0 ? -1 : unit,
        };
        var preview = new ContentControl();
        void Paint()
        {
            if (list.SelectedIndex < 0)
            {
                preview.Content = Label("No extractable sections.");
                return;
            }
            unit = list.SelectedIndex;
            var u = units[unit];
            var blocks = new ListBox
            {
                ItemsSource = u.Blocks.Select(b => b.Text).ToArray(),
                SelectedIndex = u.Blocks.Length > 0 ? 0 : -1,
                MaxHeight = 280,
                ItemTemplate = new Avalonia.Controls.Templates.FuncDataTemplate<string>(
                    (s, _) => Label(s ?? "")
                ),
            };
            Task Add(string kind) =>
                blocks.SelectedItem is string quote
                    ? EditItem(kind, null, ed.Id, unit, quote)
                    : Task.CompletedTask;
            preview.Content = Scroll(
                Stack(
                    Label($"STRUCTURED PREVIEW   /   {unit + 1:D2} OF {units.Length:D2}", "meta"),
                    Label(u.Title, "heading"),
                    blocks,
                    Bar(
                        Button("Create note", () => Add("Note")),
                        Button("Create flashcard", () => Add("Flashcard")),
                        Button("Link existing", async () =>
                        {
                            if (blocks.SelectedItem is string q)
                                await LinkExisting(ed.Id, unit, q);
                        })
                    )
                )
            );
        }
        list.SelectionChanged += (_, _) => Paint();
        Paint();
        Page.Content = Layout(
            Stack(
                Bar(
                    versions,
                    Button("Import version", () => Import(false, document), true),
                    Button("Compare versions", () => Go("Compare")),
                    Button("Version actions", () => EditionActions(ed, d)),
                    Button("Timeline", async () =>
                    {
                        var choices = Choices(
                            editions.Select(v =>
                                $"v{v.Number} · {v.Imported.ToLocalTime():dd MMM yyyy} · {v.Changes} changes · {v.Outstanding} open"
                            )
                        );
                        if (
                            await Dialog(
                                "Version timeline",
                                Stack(Label(d.Name), choices),
                                ["Close", "Open"]
                            ) == "Open"
                        )
                            await OpenDocument(d.Id, editions[choices.SelectedIndex].Id);
                    })
                )
            ),
            Split(list, Panel(preview), "2*,5,4*")
        );
    }

    async Task EditionActions(EditionSummary ed, Document doc)
    {
        var name = Input(ed.Label);
        var action = await Dialog(
            "Version " + ed.Number,
            Stack(
                Label($"{ed.Filename}   ·   {ed.Imported.ToLocalTime():g}"),
                Label("Display label"),
                name
            ),
            ["Close", "Rename", "Open original", "Export", "Delete"]
        );
        using var db = W.Connect();
        if (action == "Rename")
        {
            db.Editions.Find(ed.Id)!.Label = name.Text ?? "";
            db.SaveChanges();
            await Details();
        }
        if (action == "Export" && await SaveAs("Export original", ed.Filename) is { } path)
            File.Copy(W.Original(ed.Digest), path, true);
        if (action == "Open original")
        {
            if (doc.Extension is not (".pptx" or ".docx" or ".pdf"))
                throw new InvalidDataException("Unsupported original format.");
            var dir = Path.Combine(W.Root, "previews", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            var copy = Path.Combine(dir, "Original" + doc.Extension);
            File.Copy(W.Original(ed.Digest), copy);
            Process.Start(new ProcessStartInfo(copy) { UseShellExecute = true });
        }
        if (action == "Delete")
        {
            if (
                await Dialog(
                    "Delete version?",
                    Label(
                        "Removing this version also removes its comparisons and outstanding document-change reviews. Linked sources and resolved evidence protect a version from deletion."
                    ),
                    ["Cancel", "Delete"]
                ) == "Delete"
            )
            {
                VersionHistory.Remove(W, ed.Id);
                version = 0;
                await Details();
            }
        }
    }
}
