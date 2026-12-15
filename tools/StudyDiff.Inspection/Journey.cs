using System.Text.Json;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using StudyDiff.Desktop;
using StudyDiff.Storage;

internal static class Journey
{
    static IEnumerable<T> All<T>(Window window)
        where T : Control => window.GetVisualDescendants().OfType<T>();

    static void Click(Window window, string name)
    {
        window.UpdateLayout();
        var control = All<Button>(window)
            .First(b => Equals(b.Content, name) && b.IsEffectivelyVisible);
        control.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    }

    static async Task Wait(Func<bool> ready, Func<string>? describe = null)
    {
        for (int i = 0; i < 200; i++)
        {
            if (ready())
            {
                await Task.Delay(50);
                return;
            }
            await Task.Delay(25);
        }
        throw new TimeoutException(
            describe?.Invoke() ?? "Timed out while exercising a desktop control."
        );
    }

    static async Task<Window> Modal(Window owner)
    {
        await Wait(() => owner.OwnedWindows.Count > 0);
        return owner.OwnedWindows.Last();
    }

    internal static async Task Check(string root, string work)
    {
        var firstModel = new ShellModel();
        var first = new MainWindow(firstModel, Path.Combine(work, "first-start.json"));
        first.Show();
        try
        {
            await Wait(() => firstModel.Heading == "Quick tour");
            Click(first, "Create workspace");
            await Wait(() => firstModel.Open);
            Click(first, "Create course");
            var dialog = await Modal(first);
            All<TextBox>(dialog).First().Text = "Tour course";
            Click(dialog, "Create");
            await Wait(() =>
                All<TextBlock>(first).Any(t => t.Text == "Selected course · Tour course")
            );
            Click(first, "Workspaces");
            await Wait(() => firstModel.Heading == "Your workspaces");
            Click(first, "Help");
            Click(first, "Start quick tour");
            await Wait(() => All<TextBox>(first).Any());
            All<TextBox>(first).Single().Text = "Second semester";
            Click(first, "Create workspace");
            await Wait(() => firstModel.Workspace?.Info.Name == "Second semester");
            Click(first, "Workspaces");
            await Wait(() => firstModel.Heading == "Your workspaces");
            Click(first, "My semester");
            await Wait(() => firstModel.Workspace?.Info.Name == "My semester");
            using var originalWorkspace = firstModel.Workspace!.Connect();
            if (originalWorkspace.Courses.Single().Name != "Tour course")
                throw new Exception("Course was not retained when switching workspaces.");
        }
        finally
        {
            first.Close();
        }
        var w = new Workspace(Path.Combine(work, "journey"), true, "Journey");
        var pref = Path.Combine(work, "journey-settings.json");
        File.WriteAllText(pref, JsonSerializer.Serialize(new { Workspace = w.Root }));
        var model = new ShellModel();
        var window = new MainWindow(model, pref);
        window.Show();
        try
        {
            await Wait(() => model.Heading == "Quick tour");
            Click(window, "Next");
            Click(window, "Back");
            for (int i = 0; i < 3; i++)
                Click(window, "Next");
            Click(window, "Finish");
            await Wait(() => model.Heading == "Overview");
            using (var saved = JsonDocument.Parse(File.ReadAllText(pref)))
                if (!saved.RootElement.GetProperty("TourSeen").GetBoolean())
                    throw new Exception("Tour completion was not saved.");
            Click(window, "Help");
            Click(window, "Start quick tour");
            Click(window, "Skip tour");
            await Wait(() => model.Heading == "Overview");
            Click(window, "Create course");
            var course = await Modal(window);
            All<TextBox>(course).First().Text = "Verification course";
            Click(course, "Create");
            await Wait(() => model.Heading == "Courses");
            using var db = w.Connect();
            int courseId = db.Courses.Single().Id;
            var files = Path.Combine(root, "samples", "DemoWorkspace");
            using var original = w.Prepare(
                Path.Combine(files, "Delivery pipelines v1.pptx"),
                default
            );
            var v = w.Import(original, courseId, null, default);
            Click(window, "Documents");
            await Wait(() => model.Heading == "Documents");
            All<ListBox>(window).Single().SelectedIndex = 0;
            Click(window, "Open selected");
            await Wait(() =>
                !model.Busy && All<Button>(window).Any(b => Equals(b.Content, "Create note"))
            );
            var units = All<ListBox>(window).OrderByDescending(l => l.ItemCount).First();
            units.SelectedIndex = 1;
            await Task.Delay(80);
            string State() =>
                $"Heading: {model.Heading}; busy: {model.Busy}; status: {model.Status}; "
                + $"dialogs: {window.OwnedWindows.Count}.";

            IEnumerable<Button> OpenLinkedReviews() =>
                All<Button>(window).Where(b =>
                    b.IsEffectivelyVisible
                    && b.Content is string label
                    && label.StartsWith("Linked ", StringComparison.Ordinal)
                    && label.EndsWith("Open", StringComparison.Ordinal)
                );

            Task WaitForComparison(int remaining) =>
                Wait(
                    () =>
                        window.OwnedWindows.Count == 0
                        && model.Heading == "Compare revisions"
                        && !model.Busy
                        && OpenLinkedReviews().Count() == remaining,
                    () =>
                        $"Expected {remaining} open linked reviews, found "
                        + $"{OpenLinkedReviews().Count()}. {State()}"
                );

            foreach (string kind in new[] { "Note", "Flashcard" })
            {
                All<ListBox>(window).First(l => l != units).SelectedIndex = 1;
                Click(window, "Create " + kind.ToLowerInvariant());
                var editor = await Modal(window);
                var fields = All<TextBox>(editor).ToArray();
                fields[0].Text = "Linked " + kind.ToLowerInvariant();
                fields[1].Text = "Review the Test branch.";
                Click(editor, "Save");
                // Closing the editor precedes the asynchronous workspace write.
                await Wait(
                    () =>
                        window.OwnedWindows.Count == 0
                        && !model.Busy
                        && model.Status == kind + " saved",
                    () => $"Expected {kind.ToLowerInvariant()} to be saved. {State()}"
                );
            }
            using var updated = w.Prepare(
                Path.Combine(files, "Delivery pipelines v2.pptx"),
                default
            );
            w.Import(updated, courseId, v.Document, default);
            Click(window, "Compare");
            await WaitForComparison(2);
            for (int i = 0; i < 2; i++)
            {
                var linked = OpenLinkedReviews().First();
                linked.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                var review = await Modal(window);
                if (i == 0)
                {
                    All<TextBox>(review).Last().Text = "Check the release branch.";
                    Click(review, "Save update");
                }
                else
                    Click(review, "Still correct");
                await WaitForComparison(1 - i);
            }
            window.Close();
            var reopened = new Workspace(w.Root);
            var backup = Path.Combine(work, "journey.zip");
            Backup.Create(reopened, backup);
            var restored = Backup.Restore(backup, Path.Combine(work, "journey-restored"));
            using var check = restored.Connect();
            if (
                check.Reviews.Count(r => r.AnchorId != null && r.Resolved != null) != 2
                || check.Items.Count() != 2
                || check.Editions.Count() != 2
            )
                throw new InvalidDataException("Review workflow did not survive restore.");
            Console.WriteLine(
                "Desktop journey verified course creation, source selection, note and card editing, two review resolutions and restored persistence."
            );
        }
        finally
        {
            if (window.IsVisible)
                window.Close();
        }
    }
}
