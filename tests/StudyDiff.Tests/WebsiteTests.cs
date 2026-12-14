using System.Net;
using StudyDiff.Core;
using StudyDiff.Storage;
using Xunit;

namespace StudyDiff.Tests;

public class WebsiteTests
{
    readonly Uri root = new("https://example.test/course/");

    sealed class Site(Dictionary<string, string> routes) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage req,
            CancellationToken token
        )
        {
            var path = req.RequestUri!.AbsolutePath;
            return Task.FromResult(
                new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(
                        routes[path],
                        System.Text.Encoding.UTF8,
                        "text/html"
                    ),
                }
            );
        }
    }

    [Fact]
    public async Task CrawlComparesLinkedCoursePagesAndPersistsHistory()
    {
        var routes = new Dictionary<string, string>
        {
            {
                "/course/",
                "<main>Chapter one</main><a href='old.html'>Next</a><a href='/outside'>Other</a><img src='photo.png'>"
            },
            { "/course/old.html", "<main>Earlier lesson</main>" },
        };
        using var client = new HttpClient(new Site(routes));
        var first = WebsiteComparison.Compare(
            null,
            await CourseWeb.Crawl(root, default, client),
            false
        );
        Assert.True(first.History[0].Baseline);
        routes["/course/"] = "<main>Chapter two</main><a href='new.html'>Next</a>";
        routes["/course/new.html"] = "<main>New lesson</main>";
        var next = WebsiteComparison.Compare(
            first,
            await CourseWeb.Crawl(root, default, client),
            false
        );
        Assert.Equal(3, next.History[0].Changes.Count);
        Assert.Contains(next.History[0].Changes, c =>
            c.Kind == "Text changed"
            && c.OldText.Contains("Chapter one")
            && c.NewText.Contains("Chapter two")
        );
        Assert.Contains(next.History[0].Changes, c => c.Kind == "Page added");
        Assert.Contains(next.History[0].Changes, c => c.Kind == "Page no longer reachable");
        var dir = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString());
        try
        {
            var w = new Workspace(dir, true);
            CourseWeb.Save(w, new(root.AbsoluteUri, false, next));
            Assert.Equal(
                2,
                CourseWeb.Read(new Workspace(dir), root.AbsoluteUri)!.Snapshot.History.Count
            );
            Assert.Empty(CourseWeb.DueOnline(w, DateTime.UtcNow.AddHours(-1)));
            Assert.Equal(
                root.AbsoluteUri,
                Assert.Single(CourseWeb.DueOnline(w, DateTime.UtcNow.AddHours(1)))
            );
            CourseWeb.Save(w, new(root.AbsoluteUri, true, next));
            Assert.Empty(CourseWeb.DueOnline(w, DateTime.UtcNow.AddHours(1)));
            CourseWeb.Remove(w, root.AbsoluteUri);
            Assert.Empty(CourseWeb.List(w));
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Fact]
    public void SavedPageReportsNewLinkAndRejectsLogin()
    {
        Dictionary<string, WebPage> Pages(string html) =>
            new() { [root.AbsoluteUri] = CourseWeb.Parse(root, root, html) };
        var before = WebsiteComparison.Compare(null, Pages("<main>Lesson</main>"), true);
        var after = WebsiteComparison.Compare(
            before,
            Pages("<nav><a href='two.html'>Next</a></nav><main>Lesson</main>"),
            true
        );
        Assert.Equal("Link added", Assert.Single(after.History[0].Changes).Kind);
        Assert.Throws<InvalidDataException>(() => Pages("<input type='password'>"));
    }
}
