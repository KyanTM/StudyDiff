using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using HtmlAgilityPack;
using Microsoft.EntityFrameworkCore;
using StudyDiff.Core;

namespace StudyDiff.Storage;

public record WebSource(string Url, bool Manual, WebSnapshot Snapshot, string? CanvasPage = null);

public static class CourseWeb
{
    static readonly HttpClient Client = new(
        new HttpClientHandler
        {
            AllowAutoRedirect = false,
            UseCookies = false,
            AutomaticDecompression = DecompressionMethods.All,
        }
    )
    {
        Timeout = TimeSpan.FromSeconds(20),
        MaxResponseContentBufferSize = 2_000_000,
    };

    public static Uri Address(string value)
    {
        if (
            !Uri.TryCreate(value, UriKind.Absolute, out var uri)
            || uri.Scheme != "https"
            || uri.UserInfo.Length != 0
            || uri.Query.Length != 0
        )
            throw new InvalidDataException(
                "Enter an HTTPS course URL without credentials or a query string."
            );
        return new UriBuilder(uri) { Fragment = "" }.Uri;
    }

    static string Clean(string value) =>
        Regex.Replace(HtmlEntity.DeEntitize(value), @"\s+", " ").Trim();

    public static WebPage Parse(Uri page, Uri scope, string html)
    {
        var doc = new HtmlDocument();
        doc.LoadHtml(html);
        if (
            doc.DocumentNode.SelectSingleNode(
                "//input[translate(@type,'PASSWORD','password')='password']"
            ) != null
        )
            throw new InvalidDataException(
                "This page requires a login. Use a saved HTML copy of the course page."
            );
        var title = Clean(
            doc.DocumentNode.SelectSingleNode("//title")?.InnerText ?? page.AbsolutePath
        );
        var links = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var a in doc.DocumentNode.Descendants("a"))
        {
            if (
                !Uri.TryCreate(
                    page,
                    HtmlEntity.DeEntitize(a.GetAttributeValue("href", "")),
                    out var u
                )
                || u.Scheme != scope.Scheme
                || u.Authority != scope.Authority
                || !scope.IsBaseOf(u)
                || u.Query.Length != 0
                || u.UserInfo.Length != 0
            )
                continue;
            var ext = Path.GetExtension(u.AbsolutePath).ToLowerInvariant();
            if (ext is "" or ".html" or ".htm")
                links.Add(
                    new UriBuilder(u) { Fragment = "" }
                        .Uri
                        .AbsoluteUri
                );
        }
        foreach (
            var n in doc
                .DocumentNode.Descendants()
                .Where(n =>
                    n.Name is "script" or "style" or "nav" or "footer" or "noscript" or "template"
                )
                .ToArray()
        )
            n.Remove();
        var body = doc.DocumentNode.SelectSingleNode("//main|//article")
            ?? doc.DocumentNode.SelectSingleNode("//body")
            ?? doc.DocumentNode;
        var text = Clean(
            string.Join(" ", body.DescendantsAndSelf().OfType<HtmlTextNode>().Select(n => n.Text))
        );
        if (text.Length == 0)
            throw new InvalidDataException(
                "No readable HTML text found. Save the rendered course page from your browser."
            );
        return new(title, text, links.ToArray());
    }

    public static Uri Scope(Uri root) =>
        root.AbsolutePath.EndsWith('/') ? root
        : Path.HasExtension(root.AbsolutePath) ? new Uri(root, ".")
        : new Uri(root.AbsoluteUri + "/");

    public static async Task<Dictionary<string, WebPage>> Crawl(
        Uri root,
        CancellationToken cancel,
        HttpClient? transport = null
    )
    {
        var scope = Scope(root);
        var pages = new Dictionary<string, WebPage>();
        var todo = new Queue<Uri>();
        todo.Enqueue(root);
        var seen = new HashSet<string>();
        var queued = new HashSet<string> { root.AbsoluteUri };
        long total = 0;
        while (todo.TryDequeue(out var page))
        {
            if (!seen.Add(page.AbsoluteUri))
                continue;
            if (seen.Count > 150)
                throw new InvalidDataException(
                    "This course exceeds the 150-page limit. Choose a smaller section."
                );
            using var response = await (transport ?? Client).GetAsync(page, cancel);
            if ((int)response.StatusCode is >= 300 and < 400)
            {
                if (
                    response.Headers.Location is { } location
                    && Uri.TryCreate(page, location, out var dest)
                    && dest.Authority == root.Authority
                    && dest.Scheme == "https"
                    && scope.IsBaseOf(dest)
                    && dest.Query.Length == 0
                    && dest.UserInfo.Length == 0
                )
                {
                    if (queued.Add(dest.AbsoluteUri))
                        todo.Enqueue(dest);
                    continue;
                }
                throw new InvalidDataException(
                    "The course redirected outside its folder, possibly to sign-in. Use saved HTML for this course."
                );
            }
            if (
                response.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.Gone
                && page != root
            )
                continue;
            if (!response.IsSuccessStatusCode)
                throw new InvalidDataException(
                    $"Course returned HTTP {(int)response.StatusCode}. Previous results were retained."
                );
            if (
                response.Content.Headers.ContentType?.MediaType
                is not ("text/html" or "application/xhtml+xml")
            )
                continue;
            var html = await response.Content.ReadAsStringAsync(cancel);
            total += html.Length;
            if (total > 20_000_000)
                throw new InvalidDataException("Course exceeds scan size limit.");
            var parsed = Parse(page, scope, html);
            pages.Add(page.AbsoluteUri, parsed);
            foreach (var link in parsed.Links)
                if (queued.Add(link))
                    todo.Enqueue(new Uri(link));
            if (queued.Count > 150)
                throw new InvalidDataException(
                    "This course exceeds the 150-page limit. Choose a smaller section."
                );
            if (todo.Count > 0)
                await Task.Delay(150, cancel);
        }
        if (pages.Count == 0)
            throw new InvalidDataException("No course pages were found.");
        return pages;
    }

    static Database Open(Workspace w)
    {
        var db = w.Connect();
        db.Database.ExecuteSqlRaw(
            "CREATE TABLE IF NOT EXISTS CourseWebSources (Url TEXT PRIMARY KEY, Manual INTEGER NOT NULL, Snapshot TEXT NOT NULL)"
        );
        return db;
    }

    public static List<string> List(Workspace w)
    {
        using var db = Open(w);
        return db
            .Database.SqlQueryRaw<string>("SELECT Url AS Value FROM CourseWebSources ORDER BY Url")
            .ToList();
    }

    public static List<string> DueOnline(Workspace w, DateTime cutoff)
    {
        using var db = Open(w);
        var timestamp = cutoff
            .ToUniversalTime()
            .ToString("O", System.Globalization.CultureInfo.InvariantCulture);
        return db
            .Database.SqlQuery<string>(
                $"SELECT Url AS Value FROM CourseWebSources WHERE Manual=0 AND julianday(json_extract(Snapshot,'$.Snapshot.History[0].At')) <= julianday({timestamp}) ORDER BY Url"
            )
            .ToList();
    }

    public static WebSource? Read(Workspace w, string url)
    {
        using var db = Open(w);
        var json = db
            .Database.SqlQuery<string>(
                $"SELECT Snapshot AS Value FROM CourseWebSources WHERE Url={url}"
            )
            .FirstOrDefault();
        return json == null ? null : JsonSerializer.Deserialize<WebSource>(json);
    }

    public static void Save(Workspace w, WebSource source)
    {
        using var db = Open(w);
        var json = JsonSerializer.Serialize(source);
        db.Database.ExecuteSqlInterpolated(
            $"INSERT INTO CourseWebSources VALUES({source.Url},{source.Manual},{json}) ON CONFLICT(Url) DO UPDATE SET Manual=excluded.Manual,Snapshot=excluded.Snapshot"
        );
    }

    public static void Remove(Workspace w, string url)
    {
        using var db = Open(w);
        db.Database.ExecuteSqlInterpolated($"DELETE FROM CourseWebSources WHERE Url={url}");
    }
}
