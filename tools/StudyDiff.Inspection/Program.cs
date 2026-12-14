using System.Diagnostics;
using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using StudyDiff.Core;
using StudyDiff.Desktop;
using StudyDiff.Storage;

string root = Path.GetFullPath(args.FirstOrDefault() ?? ".");
string work = Path.Combine(Path.GetTempPath(), "StudyDiff-inspect-" + Guid.NewGuid());
Directory.CreateDirectory(work);
try
{
    if (args.Contains("--benchmark"))
    {
        Benchmark.Run(root, work);
        return 0;
    }
    var sample = Demo.Create(
        Path.Combine(work, "workspace"),
        Path.Combine(root, "samples", "DemoWorkspace")
    );
    using var db = sample.Connect();
    var editions = db.Editions.Where(x => x.DocumentId == 1).OrderBy(x => x.Number).ToArray();
    var changes = sample.Compare(editions[0].Id, editions[1].Id);
    var linked = (
        from r in db.Reviews
        join a in db.Anchors on r.AnchorId equals a.Id
        join item in db.Items on a.ItemId equals item.Id
        select new
        {
            r.Index,
            item.Title,
            item.Kind,
            item.Body,
            r.Reason,
        }
    ).ToList();
    var site = Path.Combine(root, "website", "portfolio-demo");
    Directory.CreateDirectory(site);
    File.WriteAllText(
        Path.Combine(site, "sample.js"),
        "const sample = "
            + JsonSerializer.Serialize(
                new
                {
                    before = editions[0].Units(),
                    after = editions[1].Units(),
                    changes,
                    reverse = sample.Compare(editions[1].Id, editions[0].Id),
                    linked,
                }
            )
            + ";"
    );
    string path = Path.Combine(work, "preferences.json");
    File.WriteAllText(path, JsonSerializer.Serialize(new { Workspace = sample.Root }));
    AppBuilder
        .Configure<App>()
        .UseSkia()
        .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false })
        .SetupWithoutStarting();
    var model = new ShellModel();
    var window = new MainWindow(model, path);
    window.Show();
    using var cts = new CancellationTokenSource(TimeSpan.FromMinutes(2));
    int exit = 1;
    Dispatcher.UIThread.Post(async () =>
    {
        try
        {
            async Task Wait(Func<bool> ready)
            {
                for (int i = 0; i < 200 && !ready(); i++)
                    await Task.Delay(25);
                if (!ready())
                    throw new TimeoutException(model.Status);
                await Task.Delay(100);
            }
            await Wait(() => model.Open);
            var audit = new Contrast();
            foreach (bool dark in new[] { false, true })
            {
                Application.Current!.RequestedThemeVariant = dark
                    ? Avalonia.Styling.ThemeVariant.Dark
                    : Avalonia.Styling.ThemeVariant.Light;
                window.Width = dark ? 950 : 1280;
                window.Height = dark ? 630 : 820;
                await Task.Delay(150);
                foreach (
                    string screen in new[]
                    {
                        "Overview",
                        "Courses",
                        "Documents",
                        "Notes",
                        "Flashcards",
                        "Review queue",
                        "Websites",
                        "Help",
                        "Settings",
                        "Compare",
                    }
                )
                {
                    var button = window
                        .GetVisualDescendants()
                        .OfType<Button>()
                        .First(b => Equals(b.Content, screen));
                    button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    await Wait(() =>
                        !model.Busy
                        && (
                            model.Heading == screen
                            || screen == "Compare" && model.Heading == "Compare revisions"
                        )
                    );
                    if (model.Status == "Action needs attention")
                        throw new Exception(screen + " failed");
                    if (
                        window.FindControl<Button>("ImportDocuments")!.IsVisible
                        != (screen == "Documents")
                    )
                        throw new Exception($"Unexpected import button on {screen}");
                    if (screen == "Websites")
                    {
                        var field = window
                            .GetVisualDescendants()
                            .OfType<TextBox>()
                            .Single(t => t.Watermark == "https://…");
                        field.Text =
                            "https://thomasmore.instructure.com/courses/53183/files/13809773?module_item_id=3908026";
                        await Wait(() =>
                            window
                                .GetVisualDescendants()
                                .OfType<Button>()
                                .Any(b => Equals(b.Content, "Sign in to Canvas"))
                        );
                    }
                    audit.Read(window, model.Heading);
                }
                window
                    .CaptureRenderedFrame()!
                    .Save(Path.Combine(site, dark ? "comparison-dark.png" : "comparison.png"));
            }
            audit.Write(root);
            await Journey.Check(root, work);
            exit = 0;
        }
        catch (Exception e)
        {
            Console.Error.WriteLine(e);
        }
        finally
        {
            window.Close();
            cts.Cancel();
        }
    });
    Dispatcher.UIThread.MainLoop(cts.Token);
    return exit;
}
finally
{
    Directory.Delete(work, true);
}
