using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using StudyDiff.Core;
using StudyDiff.Storage;

namespace StudyDiff.Desktop;

public partial class MainWindow
{
    async Task CompareScreen()
    {
        using var db = W.Connect();
        var docs = db
            .Documents.Where(d => db.Editions.Count(v => v.DocumentId == d.Id) > 1)
            .OrderBy(d => d.Name)
            .ToList();
        if (docs.Count == 0)
        {
            Page.Content = Panel(
                Stack(
                    Label("A comparison needs two versions.", "section"),
                    Label(
                        "Open a document and choose Import version to compare it with a revision."
                    ),
                    Bar(Button("Open library", () => Go("Documents")))
                )
            );
            return;
        }
        var doc = docs.Find(d => d.Id == document) ?? docs[0];
        document = doc.Id;
        course = doc.CourseId;
        var versions = await RunWork("Reading version history", _ =>
            VersionHistory.List(W, doc.Id)
        );
        var selector = Choices(docs, docs.IndexOf(doc));
        var old = Choices(versions, 1);
        var next = Choices(versions, 0);
        var mode = Choices(
            new[] { "Side by side", "Unified diff", "Structure" },
            Math.Clamp(prefs.ComparisonMode, 0, 2)
        );
        var filter = Choices(
            new[]
            {
                "Changes only",
                "All units",
                "Added",
                "Removed",
                "Modified",
                "Moved",
                "Formatting",
                "Ambiguous",
                "Unreviewed",
            },
            prefs.ShowUnchanged ? 1 : 0
        );
        var granularity = Choices(new[] { "Words", "Paragraphs", "Sentences", "Characters" });
        var search = Input();
        search.Watermark = "Find in comparison";
        search.Width = 170;
        var list = new ListBox();
        var content = new ContentControl();
        var counter = Label("", "meta");
        var data = new List<Change>();
        Unit[] a = [],
            b = [];
        List<Change> visible = [];
        List<Review> reviews = [];
        List<(Review Review, string Name)> impact = [];
        string Title(Change c) => c.After is int j ? b[j].Title : a[c.Before!.Value].Title;
        void Paint()
        {
            if (list.SelectedIndex < 0 || list.SelectedIndex >= visible.Count)
            {
                content.Content = Panel(Label("No matching changes."));
                return;
            }
            var c = visible[list.SelectedIndex];
            var prior = c.Before is int p ? a[p] : null;
            var now = c.After is int q ? b[q] : null;
            var target = (EditionSummary)next.SelectedItem!;
            var origin = (EditionSummary)old.SelectedItem!;
            var title = Stack(
                Label(c.Label.ToUpperInvariant(), "meta"),
                Label(Title(c), "section")
            );
            title.Margin = new Thickness(0, 0, 0, 10);
            Control Read(Unit? u, Unit? other, string tag, bool current)
            {
                var page = Stack(Label(tag, "meta"));
                var heading = u?.Title;
                if (u == null)
                    page.Children.Add(Label("Section absent from this version."));
                else
                {
                    if (!string.IsNullOrEmpty(heading))
                        page.Children.Add(Label(heading, "section"));
                    foreach (var block in u.Blocks.Where(b => b.Text != heading))
                    {
                        bool difference =
                            other == null
                            || !other.Blocks.Any(b =>
                                Comparison.Normalize(b.Text) == Comparison.Normalize(block.Text)
                            );
                        if (difference)
                        {
                            var marked = Label((current ? "+  " : "−  ") + block.Text);
                            marked.Classes.Add(current ? "added" : "removed");
                            page.Children.Add(marked);
                        }
                        else
                            page.Children.Add(Label(block.Text));
                    }
                }
                return Panel(page);
            }
            Control body = mode.SelectedIndex switch
            {
                1 => Panel(
                    Stack(
                        Label("Unified text · deletion [- -]   addition [+ +]", "meta"),
                        Label(
                            Comparison.Difference(
                                prior?.Body ?? "",
                                now?.Body ?? "",
                                granularity.SelectedItem?.ToString() ?? "Words"
                            )
                        )
                    )
                ),
                2 => Panel(
                    Stack(
                        Label("Structural relationship", "section"),
                        Label(
                            $"v{origin.Number}   ·   {c.Before + 1}   →   v{target.Number}   ·   {c.After + 1}"
                        ),
                        Label(c.Label)
                    )
                ),
                _ => Split(
                    Read(prior, now, $"PREVIOUS   /   v{origin.Number}", false),
                    Read(now, prior, $"CURRENT   /   v{target.Number}", true),
                    "*,4,*"
                ),
            };
            int index = data.IndexOf(c);
            var affected = impact.Where(x => x.Review.Index == index).ToArray();
            var related = Stack(Label("Linked study material", "section"));
            if (affected.Length == 0)
                related.Children.Add(Label("No linked items flagged for this change."));
            foreach (var x in affected)
                related.Children.Add(
                    Button(x.Name + "   ·   " + x.Review.Resolution, () =>
                        ReviewDialog(x.Review.Id)
                    )
                );
            var r = reviews.FirstOrDefault(r => r.Index == index && r.AnchorId == null);
            if (r != null)
                related.Children.Add(
                    Button(
                        r.Resolved == null ? "Mark change reviewed" : "Reviewed · " + r.Resolution,
                        async () =>
                        {
                            if (r.Resolved == null)
                            {
                                W.Resolve(r.Id, "Reviewed");
                                await Load();
                            }
                        }
                    )
                );
            content.Content = Scroll(Stack(title, body, Panel(related)));
        }
        void Filter()
        {
            string f = filter.SelectedItem?.ToString() ?? "";
            visible = data.Where(
                    (c, i) =>
                        (
                            f switch
                            {
                                "Changes only" => c.Kind != "Unchanged",
                                "All units" => true,
                                "Moved" => c.Moved,
                                "Unreviewed" => reviews.Any(r =>
                                    r.Index == i && r.AnchorId == null && r.Resolved == null
                                ),
                                _ => c.Kind == f,
                            }
                        )
                        && (
                            Title(c)
                            + " "
                            + (c.Before is int p ? a[p].Body : "")
                            + " "
                            + (c.After is int j ? b[j].Body : "")
                        ).Contains(search.Text ?? "", StringComparison.OrdinalIgnoreCase)
                )
                .ToList();
            list.ItemsSource = visible
                .Select(c => $"{(c.After ?? c.Before) + 1:D2}   {Title(c)}\n       {c.Label}")
                .ToList();
            list.SelectedIndex = visible.Count == 0 ? -1 : 0;
            counter.Text =
                $"{visible.Count} units   /   {reviews.Count(r => r.AnchorId == null && r.Resolved == null)} unreviewed changes";
            Paint();
        }
        async Task Load()
        {
            var origin = (EditionSummary)old.SelectedItem!;
            var target = (EditionSummary)next.SelectedItem!;
            (data, a, b) = await RunWork("Comparing document versions", t =>
                (
                    W.Compare(origin.Id, target.Id, t),
                    VersionHistory.Read(W, origin.Id),
                    VersionHistory.Read(W, target.Id)
                )
            );
            using var store = W.Connect();
            var revision = store.Revisions.Single(r =>
                r.OldId == origin.Id && r.NewId == target.Id
            );
            reviews = store.Reviews.Where(r => r.RevisionId == revision.Id).ToList();
            impact = (
                from r in store.Reviews
                join anchor in store.Anchors on r.AnchorId equals anchor.Id
                join item in store.Items on anchor.ItemId equals item.Id
                where r.RevisionId == revision.Id
                select new { r, item.Title }
            )
                .ToList()
                .Select(x => (x.r, x.Title))
                .ToList();
            Filter();
        }
        selector.SelectionChanged += async (_, _) =>
        {
            if (selector.SelectedItem is Document d)
            {
                document = d.Id;
                await Safe(CompareScreen);
            }
        };
        foreach (var c in new[] { old, next })
            c.SelectionChanged += async (_, _) => await Safe(Load);
        mode.SelectionChanged += (_, _) => Paint();
        granularity.SelectionChanged += (_, _) => Paint();
        filter.SelectionChanged += (_, _) => Filter();
        search.TextChanged += (_, _) => Filter();
        list.SelectionChanged += (_, _) => Paint();
        step = delta =>
            list.SelectedIndex = Math.Clamp(
                list.SelectedIndex + delta,
                0,
                Math.Max(0, visible.Count - 1)
            );
        vm.Heading = "Compare revisions";
        vm.Location = W.Info.Name + "   /   " + doc.Name;
        Page.Content = Layout(
            Stack(
                Bar(selector, old, Label(" → "), next),
                Bar(mode, filter, granularity, search),
                Bar(counter, Button("Previous", () =>
                    {
                        step(-1);
                        return Task.CompletedTask;
                    }), Button("Next", () =>
                    {
                        step(1);
                        return Task.CompletedTask;
                    }))
            ),
            Split(list, content, "2*,5,5*")
        );
        await Load();
    }
}
