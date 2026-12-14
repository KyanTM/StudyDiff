using StudyDiff.Core;
using Xunit;

namespace StudyDiff.Tests;

public class CanvasTests
{
    [Theory]
    [InlineData("https://thomasmore.instructure.com/", "Dashboard", true)]
    [InlineData(
        "https://thomasmore.instructure.com/dashboard?view=cards",
        "Canvas Dashboard",
        true
    )]
    [InlineData("https://thomasmore.instructure.com/login", "Dashboard", false)]
    [InlineData("https://thomasmore.instructure.com/", "Sign in", false)]
    [InlineData("https://example.org/", "Dashboard", false)]
    public void RecognizesCanvasDashboard(string url, string title, bool expected) =>
        Assert.Equal(expected, CanvasFile.IsDashboard(url, title));

    [Fact]
    public void TrackFileIndependentlyOfModule()
    {
        var url = CanvasFile.Origin + "/courses/53183/files/13809773";
        var moduleLink = url + "?module_item_id=3908026";
        Assert.Equal(moduleLink, CanvasFile.PageAddress(moduleLink + "&extra=ignore#slide"));
        Assert.Equal(url, CanvasFile.PageAddress(url + "?module_item_id=abc"));
        Assert.Equal(url, CanvasFile.PageAddress(url));
        Assert.Throws<InvalidDataException>(() => CanvasFile.PageAddress("https://example.org/"));
        Assert.Equal(url, CanvasFile.Canonical(url + "?module_item_id=3908026"));
        Assert.Null(CanvasFile.Canonical(url.Replace(".com/", ".com.example.org/")));
        Assert.Null(CanvasFile.Canonical(url.Replace("https", "http")));
        var path = Path.Combine(AppContext.BaseDirectory, "Samples", "Delivery pipelines v1.pptx");
        var first = CanvasFile.Fingerprint(path, "lecture.pptx");
        var next = CanvasFile.Fingerprint(path.Replace("v1.", "v2."), "lecture.pptx");
        var initial = WebsiteComparison.Compare(null, new() { [url] = first }, false);
        Assert.Empty(
            WebsiteComparison.Compare(initial, new() { [url] = first }, false).History[0].Changes
        );
        var changed = WebsiteComparison.Compare(initial, new() { [url] = next }, false);
        Assert.Equal("PowerPoint changed", Assert.Single(changed.History[0].Changes).Kind);
    }
}
