using System.IO;
using System.Net.Http;
using Avalonia.Controls;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using StudyDiff.Core;
using StudyDiff.Storage;

namespace StudyDiff.Desktop;

public partial class MainWindow
{
    readonly DispatcherTimer websiteTimer = new() { Interval = TimeSpan.FromMinutes(1) };
    string? selectedWebsite;
    bool addingLink;

    void Websites()
    {
        var list = CourseWeb.List(W);
        if (!list.Contains(selectedWebsite ?? ""))
            selectedWebsite = list.FirstOrDefault();
        var body = Stack();
        if (list.Count == 0 || addingLink)
        {
            body.Children.Add(Panel(LinkForm()));
            if (list.Count > 0)
                body.Children.Add(Button("Back to tracked links", () => Go("Websites")));
            Page.Content = Scroll(body);
            return;
        }
        body.Children.Add(Bar(Button("Track another link", () =>
                {
                    addingLink = true;
                    Websites();
                    return Task.CompletedTask;
                })));
        if (selectedWebsite != null)
        {
            var picker = new ComboBox { ItemsSource = list, SelectedItem = selectedWebsite };
            Avalonia.Automation.AutomationProperties.SetName(picker, "Tracked website");
            picker.SelectionChanged += (_, _) =>
            {
                if (picker.SelectedItem is string url && url != selectedWebsite)
                {
                    selectedWebsite = url;
                    Websites();
                }
            };
            body.Children.Add(Label("Tracked link", "section"));
            body.Children.Add(picker);
            var source = CourseWeb.Read(W, selectedWebsite)!;
            var canvas = !source.Manual && CanvasFile.Canonical(source.Url) != null;
            if (canvas)
            {
                body.Children.Add(Label(source.Snapshot.Pages[source.Url].Title, "section"));
                body.Children.Add(Button("Sign in to Canvas again", async () =>
                    {
                        await ScanCanvas(source.Url, interactive: true);
                        Websites();
                    }));
                if (canvasFailures.Contains(source.Url))
                    body.Children.Add(
                        Label(
                            "Check failed. Sign in again or verify file access. Previous results retained."
                        )
                    );
            }
            body.Children.Add(
                Label(
                    canvas
                        ? $"Canvas PowerPoint · Last successful check {source.Snapshot.History[0].At.ToLocalTime():g} · Hourly checks"
                    : source.Manual ? "Saved HTML · choose a new copy for each check."
                    : $"Online · {source.Snapshot.Pages.Count} linked course pages tracked."
                )
            );
            body.Children.Add(
                Bar(
                    Button(
                        source.Manual ? "Compare a newer HTML copy" : "Check now",
                        async () =>
                        {
                            await ScanWebsite(source.Url, source.Manual);
                            Websites();
                        },
                        true
                    ),
                    Button("Stop tracking", async () =>
                    {
                        if (
                            await Dialog(
                                "Stop tracking and delete the history for this link?",
                                Label(source.Url),
                                ["Cancel", "Remove"]
                            ) == "Remove"
                        )
                        {
                            CourseWeb.Remove(W, source.Url);
                            Websites();
                        }
                    })
                )
            );
            body.Children.Add(Label("Check history", "section"));
            foreach (var check in source.Snapshot.History)
            {
                var count = check.Changes.Count;
                var baseline = check.Baseline;
                var status =
                    baseline ? "Starting point saved"
                    : count == 0 ? "No changes"
                    : count == 1 ? "1 change"
                    : $"{count} changes";
                if (count == 0)
                {
                    body.Children.Add(Label($"{check.At.ToLocalTime():g} · {status}"));
                    continue;
                }
                var details = new Expander { Header = $"{check.At.ToLocalTime():g} · {status}" };
                details.Expanded += (_, _) =>
                {
                    if (details.Content != null)
                        return;
                    var rows = Stack();
                    foreach (var change in check.Changes)
                    {
                        rows.Children.Add(Button(change.Kind + " · " + change.Url, async () =>
                            {
                                await Dialog(
                                    change.Kind,
                                    Stack(
                                        Label(change.Url),
                                        Label("Previous", "section"),
                                        Label(change.OldText),
                                        Label("Current", "section"),
                                        Label(change.NewText)
                                    ),
                                    ["Close"]
                                );
                            }));
                    }
                    details.Content = rows;
                };
                body.Children.Add(details);
            }
        }
        Page.Content = Scroll(body);
    }

    Control LinkForm()
    {
        var field = Input();
        field.Watermark = "https://…";
        Avalonia.Automation.AutomationProperties.SetName(
            field,
            "Course website or Canvas PowerPoint link"
        );
        var hint = Label("");
        var error = Label("");
        var submit = Button("Start tracking", () => AddLink(false), true);
        var manual = Button("Compare saved HTML copies", () => AddLink(true));
        void Refresh()
        {
            var address = field.Text?.Trim() ?? "";
            var canvas = CanvasFile.Canonical(address) != null;
            submit.Content = canvas ? "Sign in to Canvas" : "Start tracking";
            submit.IsEnabled = address.Length > 0;
            manual.IsVisible = !canvas && address.Length > 0;
            hint.Text = canvas
                ? "Sign in if asked. StudyDiff opens your file in Canvas. If the download does not start, choose Download on the file page."
                : "The first check saves the current version. While StudyDiff is running, it checks hourly for new pages and changed text.";
            error.IsVisible = false;
        }
        async Task AddLink(bool manualCheck)
        {
            try
            {
                var address = Required(field);
                var canvas = CanvasFile.Canonical(address);
                var url = canvas ?? CourseWeb.Address(address).AbsoluteUri;
                if (!CourseWeb.List(W).Contains(url))
                {
                    if (canvas != null)
                        await ScanCanvas(url, interactive: true, address: address);
                    else if (!await ScanWebsite(url, manualCheck))
                        return;
                    if (canvas != null)
                        vm.Status =
                            "Tracking started. StudyDiff will check this PowerPoint every hour while running.";
                }
                addingLink = false;
                selectedWebsite = url;
                Websites();
            }
            catch (InvalidDataException ex)
            {
                error.Text = ex.Message;
                error.IsVisible = true;
            }
        }
        field.TextChanged += (_, _) => Refresh();
        Refresh();
        return Stack(
            Label("Track a link", "section"),
            Label("Paste a course website or a Thomas More Canvas PowerPoint link."),
            field,
            hint,
            error,
            Bar(submit, manual)
        );
    }

    async Task<bool> ScanWebsite(string url, bool manual)
    {
        if (!manual && CanvasFile.Canonical(url) == url)
            return await ScanCanvas(url);
        string? path = null;
        if (manual)
        {
            var files = await StorageProvider.OpenFilePickerAsync(
                new()
                {
                    Title = "Choose saved course page",
                    FileTypeFilter =
                    [
                        new FilePickerFileType("HTML") { Patterns = ["*.html", "*.htm"] },
                    ],
                }
            );
            path = files.FirstOrDefault()?.TryGetLocalPath();
            if (path == null)
                return false;
        }
        var workspace = W;
        int changes = await RunWork("Checking course website", token =>
        {
            var root = CourseWeb.Address(url);
            Dictionary<string, WebPage> pages;
            if (path != null)
            {
                using var input = File.OpenRead(path);
                if (input.Length > 2_000_000)
                    throw new InvalidDataException("Choose an HTML page under 2 MB.");
                using var reader = new StreamReader(input);
                pages = new()
                {
                    [url] = CourseWeb.Parse(root, CourseWeb.Scope(root), reader.ReadToEnd()),
                };
            }
            else
            {
                try
                {
                    pages = CourseWeb.Crawl(root, token).GetAwaiter().GetResult();
                }
                catch (HttpRequestException)
                {
                    throw new InvalidDataException(
                        "Could not retrieve the course. Check the address and connection."
                    );
                }
                catch (OperationCanceledException) when (!token.IsCancellationRequested)
                {
                    throw new InvalidDataException("The course website timed out.");
                }
            }
            var snapshot = WebsiteComparison.Compare(
                CourseWeb.Read(workspace, url)?.Snapshot,
                pages,
                manual
            );
            token.ThrowIfCancellationRequested();
            CourseWeb.Save(workspace, new(url, manual, snapshot));
            return snapshot.History[0].Changes.Count;
        });
        if (changes > 0)
            monitor?.Notify(changes, new Uri(url).Host);
        return true;
    }

    readonly Dictionary<string, DateTime> retryAfter = new();

    async Task CheckDueWebsites()
    {
        if (job != null || !vm.Open || !IsEnabled)
            return;
        var workspace = W;
        foreach (var url in CourseWeb.DueOnline(workspace, DateTime.UtcNow.AddHours(-1)))
        {
            if (job != null || vm.Workspace != workspace)
                return;
            if (retryAfter.TryGetValue(url, out var retry) && DateTime.UtcNow < retry)
                continue;
            try
            {
                await ScanWebsite(url, false);
            }
            catch (InvalidDataException)
            {
                if (CanvasFile.Canonical(url) != null && canvasFailures.Add(url))
                {
                    monitor?.Message(
                        "Canvas check failed. Open Websites to check your sign-in and file access."
                    );
                    if (screen == "Websites" && !addingLink)
                        Websites();
                }
                retryAfter[url] = DateTime.UtcNow.AddMinutes(15);
                vm.Status = "Website check failed. Previous results were retained.";
                continue;
            }
            if (screen == "Websites" && !addingLink)
                Websites();
        }
    }
}
