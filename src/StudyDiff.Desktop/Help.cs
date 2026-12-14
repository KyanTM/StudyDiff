using System.IO;
using Avalonia.Controls;
using Avalonia.Layout;
using StudyDiff.Storage;

namespace StudyDiff.Desktop;

public partial class MainWindow
{
    static readonly (string Title, string Instructions, string Example)[] TourSteps =
    [
        (
            "Start with a workspace",
            "A workspace is a folder on your computer. Choose Create workspace once, or Open workspace if you already have one.",
            "For example, keep this semester’s courses, notes and revision history in one workspace."
        ),
        (
            "Create a course for your files",
            "Choose Create course and give it a name. You can leave the other fields blank. Each course groups your documents by subject.",
            "For example, create Application Security and import your first set of lecture slides."
        ),
        (
            "Import your first lecture",
            "Choose Import files for a PowerPoint, Word document or PDF. Open it in Documents, select a passage and choose Create note or Create flashcard.",
            "When the lecturer updates the slides, open that same document, choose Import version, then Compare versions. The Review queue shows which linked items to check."
        ),
        (
            "Have a link instead?",
            "Go straight to Websites and paste the link. You can follow a website without creating a course. Choose Start tracking for a public course website.",
            "For a Thomas More Canvas PowerPoint, choose Sign in to Canvas. StudyDiff opens the file page. Choose Download there if the check does not start automatically."
        ),
    ];

    void ShowTour(int index)
    {
        var current = TourSteps[index];
        var last = index == TourSteps.Length - 1;
        var actions = Bar();
        if (index > 0)
            actions.Children.Add(Button("Back", () => Move(index - 1)));
        var next = Button(last ? "Finish" : "Next", () =>
            last ? Go(vm.Open ? "Overview" : "Workspace") : Move(index + 1)
        );
        actions.Children.Add(next);
        if (!last)
            actions.Children.Add(Button("Skip tour", () => Go(vm.Open ? "Overview" : "Workspace")));
        var page = Stack(
            Label($"Step {index + 1} of {TourSteps.Length}", "meta"),
            Label(current.Title, "section"),
            Label(current.Instructions),
            Label(current.Example),
            TourAction(index),
            actions,
            Label("You can replay this tour from Help.", "meta")
        );
        Page.Content = Scroll(ReadingPanel(page));

        Task Move(int position)
        {
            ShowTour(position);
            return Task.CompletedTask;
        }
    }

    Control TourAction(int index)
    {
        if (index == 0)
        {
            var name = Input("My semester");
            Avalonia.Automation.AutomationProperties.SetName(name, "Workspace name");
            var parent = Path.Combine(Path.GetDirectoryName(PrefPath)!, "Workspaces");
            var location = Label(parent, "meta");
            var create = Button(
                "Create workspace",
                async () =>
                {
                    var title = Required(name);
                    await Use(new Workspace(NewFolder(parent, title), true, title));
                },
                true
            );
            name.TextChanged += (_, _) => create.IsEnabled = !string.IsNullOrWhiteSpace(name.Text);
            var form = Stack(
                Label("New workspace name"),
                name,
                Label("Create a new folder inside"),
                location,
                Bar(create, Button("Change location", async () =>
                    {
                        if (await Folder("Choose where to create the workspace") is { } folder)
                        {
                            parent = folder;
                            location.Text = folder;
                        }
                    }), Button("Open workspace", Open))
            );
            if (vm.Open)
                form.Children.Insert(
                    0,
                    Label(
                        $"Currently open · {W.Info.Name}. Choose Next to keep using it.",
                        "section"
                    )
                );
            return form;
        }
        if (!vm.Open)
            return Bar(Button("Set up a workspace", () => Go("Quick tour"), true));
        if (index == 3)
            return Bar(Button("Go to Websites", () => Go("Websites"), true));
        if (index == 1 || course == 0)
            return Stack(
                Label($"Workspace · {W.Info.Name}", "meta"),
                Bar(Button("Create course", NewCourse, true))
            );
        using var db = W.Connect();
        var title = db.Courses.Single(c => c.Id == course).Name;
        return Stack(
            Label($"Selected course · {title}", "section"),
            Bar(
                Button("Import files", () => Import(false), true),
                Button("Go to Documents", () => Go("Documents"))
            )
        );
    }

    static Border ReadingPanel(Control content)
    {
        var panel = Panel(content);
        panel.MaxWidth = 740;
        panel.HorizontalAlignment = HorizontalAlignment.Left;
        return panel;
    }

    void ShowHelp()
    {
        var guide = Stack(
            Label("Getting started", "section"),
            Bar(
                Button("Start quick tour", () => Go("Quick tour"), true),
                Button(vm.Open ? "Back to overview" : "Open workspace options", () =>
                    Go(vm.Open ? "Overview" : "Workspace")
                )
            )
        );
        foreach (var topic in TourSteps)
        {
            guide.Children.Add(Label(topic.Title, "section"));
            guide.Children.Add(Label(topic.Instructions));
            guide.Children.Add(Label(topic.Example));
        }
        guide.Children.Add(Label("Where to find your work", "section"));
        guide.Children.Add(
            Label(
                "Overview shows recent imports and pending reviews. Courses groups documents by subject. Documents lists all your files. Compare shows what changed between two versions."
            )
        );
        guide.Children.Add(
            Label(
                "Notes holds your explanations. Flashcards holds questions and answers. In Review queue, check each flagged passage and decide whether your linked material needs editing."
            )
        );
        guide.Children.Add(
            Label(
                "Websites shows tracked links and their check history. Choose Check now for an immediate comparison. Saved HTML copies need a fresh file for each check."
            )
        );
        guide.Children.Add(
            Label(
                "Workspaces lets you create, reopen or restore a workspace. In Settings, back up your files, change the theme or enable background checks at Windows sign-in."
            )
        );
        if (vm.Open)
            guide.Children.Add(
                Bar(
                    Button("Go to Courses", () => Go("Courses")),
                    Button("Go to Websites", () => Go("Websites"))
                )
            );
        Page.Content = Scroll(ReadingPanel(guide));
    }
}
