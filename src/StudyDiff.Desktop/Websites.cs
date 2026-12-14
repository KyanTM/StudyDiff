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

    void Websites()
    {
        var list = CourseWeb.List(W);
        if (!list.Contains(selectedWebsite ?? ""))
            selectedWebsite = list.FirstOrDefault();
        var body = Stack(
            Label("Follow a course website", "section"),
            Label(
                "Online courses are checked hourly while this workspace is open. The first check saves the starting point."
            ),
            Button("Add website", AddWebsite, true)
        );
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
            body.Children.Add(picker);
            var source = CourseWeb.Read(W, selectedWebsite)!;
            body.Children.Add(
                Label(
                    source.Manual
                        ? "Saved HTML · choose a new copy for each check."
                        : $"Online · {source.Snapshot.Pages.Count} linked course pages tracked."
                )
            );
            body.Children.Add(Bar(Button("Check for changes", async () =>
                    {
                        await ScanWebsite(source.Url, source.Manual);
                        Websites();
                    }), Button("Remove website", async () =>
                    {
                        if (
                            await Dialog(
                                "Remove website and its history?",
                                Label(source.Url),
                                ["Cancel", "Remove"]
                            ) == "Remove"
                        )
                        {
                            CourseWeb.Remove(W, source.Url);
                            Websites();
                        }
                    })));
            foreach (var check in source.Snapshot.History)
            {
                var count = check.Changes.Count;
                var baseline = check.Baseline;
                var status =
                    baseline ? "Starting point saved"
                    : count == 0 ? "No changes"
                    : $"{count} changes";
                var details = new Expander { Header = $"{check.At.ToLocalTime():g} · {status}" };
                if (count > 0)
                {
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
                }
                body.Children.Add(details);
            }
        }
        Page.Content = Scroll(body);
    }

    async Task AddWebsite()
    {
        var field = Input();
        var choice = await Dialog(
            "Add course website",
            Stack(
                Label("HTTPS address of the course folder"),
                field,
                Label("For a course behind a login, choose a saved HTML copy of the page.")
            ),
            ["Cancel", "Use saved HTML", "Monitor online"]
        );
        if (choice is not ("Use saved HTML" or "Monitor online"))
            return;
        var url = CourseWeb.Address(Required(field)).AbsoluteUri;
        if (CourseWeb.List(W).Contains(url))
            throw new InvalidDataException("This website is already tracked.");
        if (await ScanWebsite(url, choice == "Use saved HTML"))
            selectedWebsite = url;
        Websites();
    }

    async Task<bool> ScanWebsite(string url, bool manual)
    {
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
        if (job != null || !vm.Open)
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
                retryAfter[url] = DateTime.UtcNow.AddMinutes(15);
                vm.Status = "Website check failed. Previous results were retained.";
                continue;
            }
            if (screen == "Websites")
                Websites();
        }
    }
}
