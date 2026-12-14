using System.IO;
using System.Text;
using Avalonia.Controls;
using Avalonia.Platform.Storage;
using Microsoft.VisualBasic.FileIO;
using StudyDiff.Storage;

namespace StudyDiff.Desktop;

public partial class MainWindow
{
    void Items(string kind)
    {
        using var db = W.Connect();
        var courses = db.Courses.OrderBy(c => c.Name).ToList();
        var selected = Choices(courses, courses.FindIndex(c => c.Id == course));
        selected.SelectionChanged += (_, _) =>
        {
            if (selected.SelectedItem is Course c)
            {
                course = c.Id;
                Items(kind);
            }
        };
        var items = db
            .Items.Where(i => i.CourseId == course && i.Kind == kind)
            .OrderByDescending(i => i.Updated)
            .ToList();
        var actions = Bar(
            selected,
            Button("New " + kind.ToLowerInvariant(), () => EditItem(kind), true)
        );
        if (kind == "Flashcard")
        {
            actions.Children.Add(Button("Practice due", Practice));
            actions.Children.Add(Button("Import CSV", ImportCsv));
            actions.Children.Add(Button("Export CSV", ExportCsv));
        }
        Page.Content = Layout(
            actions,
            Rows(
                items.Select(i => new Row(
                    i.Title,
                    (kind == "Flashcard" ? i.Tags + "  ·  " : "")
                        + i.Updated.ToLocalTime().ToString("dd MMM")
                        + "  ·  "
                        + i.Body.ReplaceLineEndings(" "),
                    () => EditItem(kind, i.Id)
                )),
                "No " + kind.ToLowerInvariant() + "s in this course."
            )
        );
    }

    async Task EditItem(
        string kind,
        int? id = null,
        int? ed = null,
        int pos = 0,
        string? quote = null
    )
    {
        if (course == 0)
        {
            await NewCourse();
            if (course == 0)
                return;
        }
        using var db = W.Connect();
        var item = id.HasValue ? db.Items.Find(id) : null;
        var title = Input(item?.Title ?? "");
        var body = Input(item?.Body ?? quote ?? "", true);
        var tags = Input(item?.Tags ?? "");
        var form = Stack(
            Label(kind == "Flashcard" ? "Question" : "Title"),
            title,
            Label(kind == "Flashcard" ? "Answer" : "Note · Markdown"),
            body,
            Label("Tags"),
            tags
        );
        if (kind == "Note")
        {
            Task Format(string prefix, string suffix = "")
            {
                string text = body.Text ?? "";
                int start = Math.Min(body.SelectionStart, body.SelectionEnd);
                int end = Math.Max(body.SelectionStart, body.SelectionEnd);
                body.Text = text[..start] + prefix + text[start..end] + suffix + text[end..];
                body.Focus();
                body.SelectionStart = start + prefix.Length;
                body.SelectionEnd = end + prefix.Length;
                return Task.CompletedTask;
            }
            form.Children.Insert(
                4,
                Bar(
                    Button("Heading", () => Format("## ")),
                    Button("Bold", () => Format("**", "**")),
                    Button("List item", () => Format("- "))
                )
            );
        }
        if (quote != null)
            form.Children.Add(Label("Source · " + quote));
        var anchors = id == null ? [] : db.Anchors.Where(a => a.ItemId == id).ToList();
        var sources = Choices(anchors.Select(a => $"Unit {a.Position + 1}   ·   {a.Quote}"));
        if (anchors.Count > 0)
        {
            form.Children.Add(Label("Linked passages"));
            form.Children.Add(sources);
        }
        var actions = new List<string> { "Cancel" };
        if (kind == "Note")
            actions.Add("Export Markdown");
        if (anchors.Count > 0)
            actions.Add("Open source");
        actions.Add("Save");
        string? action = await Dialog(kind, form, actions.ToArray());
        if (action == "Export Markdown")
        {
            if (await SaveAs("Export note", "Study note.md") is { } path)
                await File.WriteAllTextAsync(path, "# " + title.Text + "\n\n" + body.Text + "\n");
            return;
        }
        if (action == "Open source")
        {
            var a = anchors[sources.SelectedIndex];
            var v = db.Editions.Find(a.EditionId)!;
            await OpenDocument(v.DocumentId, v.Id, a.Position);
            return;
        }
        if (action != "Save")
            return;
        var heading = Required(title);
        var content = Required(body);
        var tagText = tags.Text ?? "";
        await RunWork("Saving study material", _ =>
            StudyMaterial.Save(W, course, kind, id, heading, content, tagText, ed, pos, quote)
        );
        vm.Status = kind + " saved";
        if (screen == "Notes" || screen == "Flashcards")
            Items(kind);
    }

    async Task LinkExisting(int ed, int pos, string quote)
    {
        using var db = W.Connect();
        var all = db.Items.Where(i => i.CourseId == course).OrderBy(i => i.Title).ToList();
        if (all.Count == 0)
        {
            await Dialog(
                "Link existing item",
                Label("Create a note or flashcard in this course first."),
                ["Close"]
            );
            return;
        }
        var pick = Choices(all);
        if (
            await Dialog("Link existing item", Stack(Label(quote), pick), ["Cancel", "Link"])
            == "Link"
        )
        {
            using var tx = db.Database.BeginTransaction();
            Workspace.Link(db, (Item)pick.SelectedItem!, ed, pos, quote);
            db.SaveChanges();
            tx.Commit();
            vm.Status = "Source linked";
        }
    }

    async Task Practice()
    {
        using var db = W.Connect();
        var due = db
            .Items.Where(i =>
                i.CourseId == course
                && i.Kind == "Flashcard"
                && (i.Due == null || i.Due <= DateTime.UtcNow)
            )
            .OrderBy(i => i.Due)
            .ToList();
        if (due.Count == 0)
        {
            await Dialog("Practice", Label("No cards due in this course."), ["Close"]);
            return;
        }
        foreach (var card in due)
        {
            if (
                await Dialog("Practice", Label(card.Title, "section"), ["Finish", "Reveal answer"])
                != "Reveal answer"
            )
                return;
            var grade = await Dialog(
                "Practice",
                Stack(Label(card.Title, "section"), Label(card.Body)),
                ["Finish", "Again", "Remembered"]
            );
            if (grade is not ("Again" or "Remembered"))
                return;
            StudyMaterial.RecordPractice(W, card.Id, grade == "Remembered", DateTime.UtcNow);
        }
        vm.Status = "Practice session complete";
    }

    async Task ImportCsv()
    {
        if (course == 0)
            return;
        var path = (
            await StorageProvider.OpenFilePickerAsync(
                new()
                {
                    Title = "Import question, answer, tags CSV",
                    FileTypeFilter = [new("CSV") { Patterns = ["*.csv"] }],
                }
            )
        )
            .FirstOrDefault()
            ?.TryGetLocalPath();
        if (path == null)
            return;
        await RunWork("Importing flashcards", t =>
        {
            StudyMaterial.ImportCsv(W, course, path, t);
            return 0;
        });
        Items("Flashcard");
    }

    async Task ExportCsv()
    {
        if (await SaveAs("Export flashcards", "Flashcards.csv") is not { } path)
            return;
        await RunWork("Exporting flashcards", _ =>
        {
            StudyMaterial.ExportCsv(W, course, path);
            return 0;
        });
    }

    async Task Reviews()
    {
        using var db = W.Connect();
        var filter = Choices(new[] { "Outstanding", "Resolved", "All reviews" });
        var kind = Choices(new[] { "All material", "Document change", "Note", "Flashcard" });
        var rows = (
            from r in db.Reviews
            join rev in db.Revisions on r.RevisionId equals rev.Id
            join v in db.Editions on rev.NewId equals v.Id
            join d in db.Documents on v.DocumentId equals d.Id
            join c in db.Courses on d.CourseId equals c.Id
            orderby r.Id descending
            select new
            {
                r,
                d.Name,
                Course = c.Name,
                v.Number,
            }
        ).ToList();
        var scope = Choices(
            new[] { "All courses" }.Concat(rows.Select(x => x.Course).Distinct().Order())
        );
        var documentFilter = Choices(
            new[] { "All documents" }.Concat(rows.Select(x => x.Name).Distinct().Order())
        );
        var type = Choices(
            new[] { "All change types" }.Concat(rows.Select(x => x.r.Reason).Distinct().Order())
        );
        var impact = Choices(
            new[]
            {
                "All impacts",
                "Likely content change",
                "Structural change",
                "Formatting change",
                "Uncertain impact",
            }
        );
        static string Impact(string reason) =>
            reason switch
            {
                "Moved" => "Structural change",
                "Formatting" => "Formatting change",
                "Ambiguous" or "Source match needs confirmation" => "Uncertain impact",
                _ => "Likely content change",
            };
        var material = (
            from a in db.Anchors
            join i in db.Items on a.ItemId equals i.Id
            select new
            {
                a.Id,
                i.Kind,
                i.Title,
            }
        ).ToDictionary(x => x.Id);
        var host = new ContentControl();
        void Refresh()
        {
            var list = rows.Where(x =>
                    (scope.SelectedIndex == 0 || x.Course == scope.SelectedItem?.ToString())
                    && (
                        documentFilter.SelectedIndex == 0
                        || x.Name == documentFilter.SelectedItem?.ToString()
                    )
                    && (type.SelectedIndex == 0 || x.r.Reason == type.SelectedItem?.ToString())
                    && (
                        impact.SelectedIndex == 0
                        || Impact(x.r.Reason) == impact.SelectedItem?.ToString()
                    )
                    && (
                        filter.SelectedIndex == 2
                        || (filter.SelectedIndex == 0) == (x.r.Resolved == null)
                    )
                    && (
                        kind.SelectedIndex == 0
                        || (x.r.AnchorId is int a ? material[a].Kind : "Document change")
                            == kind.SelectedItem?.ToString()
                    )
                )
                .Select(x => new Row(
                    x.r.AnchorId is int a ? material[a].Title : x.Name + " · " + x.r.Reason,
                    $"{x.Course}   /   {x.Name} v{x.Number}   /   {x.r.Reason}   /   {x.r.Resolution}",
                    () => ReviewDialog(x.r.Id)
                ));
            host.Content = Rows(list, "No reviews match this selection.");
        }
        foreach (var choice in new[] { filter, kind, scope, documentFilter, type, impact })
            choice.SelectionChanged += (_, _) => Refresh();
        Refresh();
        Page.Content = Layout(Bar(filter, kind, scope, documentFilter, type, impact), host);
        await Task.CompletedTask;
    }

    async Task ReviewDialog(int id)
    {
        using var db = W.Connect();
        var r = db.Reviews.Single(x => x.Id == id);
        var a = r.AnchorId.HasValue ? db.Anchors.Find(r.AnchorId) : null;
        var item = a != null ? db.Items.Find(a.ItemId) : null;
        var title = Input(item?.Title ?? "");
        var body = Input(item?.Body ?? "", true);
        var form = Stack(
            Label(r.Reason, "section"),
            Label("Previous source", "meta"),
            Label(r.Previous.Length > 0 ? r.Previous : "Section added"),
            Label("Updated source", "meta"),
            Label(r.Current.Length > 0 ? r.Current : "Section removed")
        );
        if (item != null)
        {
            form.Children.Add(Label(item.Kind, "meta"));
            form.Children.Add(title);
            form.Children.Add(body);
        }
        if (r.Resolved != null)
        {
            form.Children.Add(Label($"{r.Resolution}   ·   {r.Resolved.Value.ToLocalTime():g}"));
            await Dialog("Review history", form, ["Close"]);
            return;
        }
        var action = await Dialog(
            "Inspect revision",
            form,
            item == null
                ? ["Cancel", "Defer", "Mark reviewed"]
                : ["Cancel", "Defer", "Ignore", "Relink", "Save update", "Still correct"]
        );
        if (action == null || action == "Cancel")
            return;
        if (action == "Relink")
        {
            var rev = db.Revisions.Find(r.RevisionId)!;
            var latest = db.Editions.Find(rev.NewId)!;
            var units = latest.Units();
            var passages = units
                .SelectMany(
                    (u, i) => u.Blocks.Where(b => b.Text.Length > 0).Select(b => (i, b.Text))
                )
                .ToList();
            var pick = Choices(passages.Select(p => $"{p.i + 1:D2}  {p.Text}"));
            if (
                passages.Count == 0
                || await Dialog("Relink source", pick, ["Cancel", "Link"]) != "Link"
            )
                return;
            var choice = passages[pick.SelectedIndex];
            W.Resolve(id, "Relinked", version: latest.Id, pos: choice.i, quote: choice.Text);
        }
        else
            W.Resolve(
                id,
                action switch
                {
                    "Mark reviewed" => "Reviewed",
                    "Still correct" => "Confirmed",
                    "Save update" => "Updated",
                    "Ignore" => "Ignored",
                    _ => "Deferred",
                },
                action == "Save update" ? Required(title) : null,
                action == "Save update" ? Required(body) : null
            );
        await Go(screen);
    }
}
