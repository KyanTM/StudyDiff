using System.IO;
using Avalonia.Controls;
using Avalonia.Threading;
using Microsoft.Web.WebView2.Core;
using StudyDiff.Core;
using StudyDiff.Storage;

namespace StudyDiff.Desktop;

public partial class MainWindow
{
    readonly HashSet<string> canvasFailures = new();
    string CanvasProfile => Path.Combine(Path.GetDirectoryName(PrefPath)!, "CanvasBrowser");

    async Task<CoreWebView2Controller> CanvasBrowser(Window owner)
    {
        try
        {
            var env = await CoreWebView2Environment.CreateAsync(null, CanvasProfile);
            return await env.CreateCoreWebView2ControllerAsync(
                owner.TryGetPlatformHandle()!.Handle
            );
        }
        catch (Exception ex)
        {
            throw new InvalidDataException(
                "Could not start the Canvas browser. Check the Microsoft Edge WebView2 Runtime installation.",
                ex
            );
        }
    }

    async Task<WebPage> FetchCanvas(string address, bool interactive, CancellationToken token)
    {
        var url = CanvasFile.Canonical(address)
            ?? throw new InvalidDataException("Invalid Canvas link.");
        var target = new Uri(url);
        var fileId = target.Segments.Last();
        var filePath = target.AbsolutePath;
        var folder = Directory.CreateTempSubdirectory("StudyDiff-Canvas-");
        var path = Path.Combine(folder.FullName, "course.pptx");
        var done = new TaskCompletionSource<string>(
            TaskCreationOptions.RunContinuationsAsynchronously
        );
        CoreWebView2Controller? controller = null;
        CoreWebView2DownloadOperation? operation = null;
        Window? dialog = null;
        var hint = Label("Sign in if asked. StudyDiff will open your PowerPoint.");
        var header = Stack(hint);
        header.Margin = new Avalonia.Thickness(12);
        header.VerticalAlignment = Avalonia.Layout.VerticalAlignment.Top;
        void Fail(string reason) => done.TrySetException(new InvalidDataException(reason));
        try
        {
            if (interactive)
            {
                dialog = new Window
                {
                    Title = "Thomas More Canvas",
                    Width = 980,
                    Height = 760,
                    MinWidth = 540,
                    MinHeight = 360,
                    WindowStartupLocation = WindowStartupLocation.CenterOwner,
                    Content = header,
                };
                dialog.Closed += (_, _) => done.TrySetCanceled();
                _ = dialog.ShowDialog(this);
            }
            controller = await CanvasBrowser(dialog ?? this);
            if (done.Task.IsCanceled)
                throw new OperationCanceledException();
            controller.IsVisible = interactive;
            var web = controller.CoreWebView2;
            web.Settings.IsPasswordAutosaveEnabled = false;
            if (dialog != null)
            {
                void Resize()
                {
                    var size = dialog.ClientSize;
                    var top = (int)Math.Ceiling((header.Bounds.Height + 24) * dialog.RenderScaling);
                    controller.Bounds = new System.Drawing.Rectangle(
                        0,
                        top,
                        (int)(size.Width * dialog.RenderScaling),
                        Math.Max(1, (int)(size.Height * dialog.RenderScaling) - top)
                    );
                }
                dialog.SizeChanged += (_, _) => Resize();
                header.SizeChanged += (_, _) => Resize();
                Resize();
            }
            var onFile = false;
            var returnedFromDashboard = false;
            var attempted = false;
            var openFile = Button("Open requested file", () =>
            {
                attempted = false;
                web.Navigate(address);
                return Task.CompletedTask;
            });
            openFile.IsVisible = false;
            header.Children.Add(openFile);
            web.NewWindowRequested += (_, args) => args.Handled = true;
            web.NavigationStarting += (_, args) =>
            {
                if (
                    !Uri.TryCreate(args.Uri, UriKind.Absolute, out var uri)
                    || uri.Scheme != "https"
                )
                {
                    args.Cancel = true;
                    return;
                }
                if (dialog != null)
                    dialog.Title = uri.Host + " · StudyDiff";
            };
            async Task CheckPage()
            {
                if (done.Task.IsCompleted || operation != null)
                    return;
                var source = web.Source;
                if (CanvasFile.IsDashboard(source, web.DocumentTitle) && !returnedFromDashboard)
                {
                    returnedFromDashboard = true;
                    web.Navigate(address);
                    return;
                }
                onFile = CanvasFile.Canonical(source) == url;
                openFile.IsVisible = !onFile;
                if (!onFile)
                {
                    if (!interactive)
                        Fail(
                            "Canvas redirected the file check. Open Websites and sign in to Canvas again."
                        );
                    else
                        hint.Text = "Complete sign-in. If the dashboard stays open, choose Open requested file.";
                    return;
                }
                hint.Text =
                    "Checking the PowerPoint. If the file stays open, choose Download on this page.";
                if (attempted)
                    return;
                attempted = true;
                // Only activate a download link on this Canvas page for the requested file ID.
                var script = $$"""
                    (() => {
                        if (location.origin !== '{{CanvasFile.Origin}}' || location.pathname.replace(/\/$/, '') !== '{{filePath}}') return false;
                        const link = Array.from(document.links).find(a =>
                            a.origin === location.origin && (a.pathname === '{{filePath}}/download' ||
                            a.pathname === '/files/{{fileId}}/download'));
                        if (!link) return false;
                        link.target = '_self';
                        link.click();
                        return true;
                    })()
                    """;
                var clicked = await web.ExecuteScriptAsync(script);
                if (
                    !interactive
                    && clicked != "true"
                    && !done.Task.IsCompleted
                    && operation == null
                )
                    web.Navigate(url + "/download?download_frd=1");
            }
            web.NavigationCompleted += (_, args) =>
            {
                if (done.Task.IsCompleted || operation != null)
                    return;
                if (args.HttpStatusCode is 401 or 403 or 404)
                {
                    Fail(
                        $"Canvas returned HTTP {args.HttpStatusCode}. Check that the file is available to your account and the link is current."
                    );
                    return;
                }
                if (!args.IsSuccess)
                {
                    if (args.WebErrorStatus != CoreWebView2WebErrorStatus.OperationCanceled)
                        Fail($"Canvas navigation failed ({args.WebErrorStatus}).");
                    return;
                }
                Dispatcher.UIThread.Post(async () =>
                {
                    try
                    {
                        await CheckPage();
                    }
                    catch (Exception)
                    {
                        Fail("Could not open the Canvas file page. Try again.");
                    }
                });
            };
            web.DownloadStarting += (_, args) =>
            {
                if (
                    operation != null
                    || done.Task.IsCompleted
                    || (!onFile && CanvasFile.Canonical(web.Source) != url)
                )
                {
                    args.Cancel = true;
                    return;
                }
                var name = Path.GetFileName(args.ResultFilePath);
                if (
                    !name.EndsWith(".pptx", StringComparison.OrdinalIgnoreCase)
                    || args.DownloadOperation.TotalBytesToReceive > CanvasFile.Limit
                )
                {
                    args.Cancel = true;
                    Fail(
                        "Canvas returned a different file type or a file larger than 100 MB. Choose a .pptx file."
                    );
                    return;
                }
                args.Handled = true;
                args.ResultFilePath = path;
                operation = args.DownloadOperation;
                hint.Text = "Downloading and checking the PowerPoint…";
                operation.BytesReceivedChanged += (_, _) =>
                {
                    if (operation.BytesReceived > CanvasFile.Limit)
                        operation.Cancel();
                };
                void Check()
                {
                    if (operation.State == CoreWebView2DownloadState.Completed)
                        done.TrySetResult(name);
                    if (operation.State == CoreWebView2DownloadState.Interrupted)
                        Fail(
                            $"Canvas download interrupted ({operation.InterruptReason}). Please retry."
                        );
                }
                operation.StateChanged += (_, _) => Check();
                Check();
            };
            web.Navigate(address);
            var fileName = await done.Task.WaitAsync(
                TimeSpan.FromMinutes(interactive ? 10 : 3),
                token
            );
            return await Task.Run(() => CanvasFile.Fingerprint(path, fileName), token);
        }
        catch (TimeoutException)
        {
            throw new InvalidDataException(
                operation == null
                    ? "Canvas did not start a download. Open the file page and choose Download."
                    : "The PowerPoint download timed out."
            );
        }
        finally
        {
            done.TrySetCanceled();
            if (operation?.State == CoreWebView2DownloadState.InProgress)
                operation.Cancel();
            controller?.Close();
            if (dialog?.IsVisible == true)
                dialog.Close();
            try
            {
                folder.Delete(true);
            }
            catch (IOException) { }
        }
    }

    async Task<bool> ScanCanvas(string url, bool interactive = false, string? address = null)
    {
        var workspace = W;
        var count = await RunWork("Checking Canvas PowerPoint", token =>
        {
            var existing = CourseWeb.Read(workspace, url);
            var candidate = address ?? existing?.CanvasPage ?? url;
            var pageAddress =
                CanvasFile.Canonical(candidate) == url ? CanvasFile.PageAddress(candidate) : url;
            var page = Dispatcher
                .UIThread.InvokeAsync(() => FetchCanvas(pageAddress, interactive, token))
                .GetAwaiter()
                .GetResult();
            var snapshot = WebsiteComparison.Compare(
                existing?.Snapshot,
                new() { [url] = page },
                false
            );
            token.ThrowIfCancellationRequested();
            CourseWeb.Save(workspace, new(url, false, snapshot, pageAddress));
            return snapshot.History[0].Changes.Count;
        });
        canvasFailures.Remove(url);
        retryAfter.Remove(url);
        if (count > 0)
            monitor?.Notify(count, "Thomas More Canvas");
        return true;
    }
}
