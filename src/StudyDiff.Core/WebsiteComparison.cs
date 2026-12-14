namespace StudyDiff.Core;

public record WebPage(string Title, string Text, string[] Links);

public record WebChange(string Url, string Kind, string OldText, string NewText);

public record WebCheck(DateTime At, List<WebChange> Changes, bool Baseline = false);

public record WebSnapshot(Dictionary<string, WebPage> Pages, List<WebCheck> History);

public static class WebsiteComparison
{
    public static WebSnapshot Compare(
        WebSnapshot? old,
        Dictionary<string, WebPage> current,
        bool manual
    )
    {
        var changes = new List<WebChange>();
        if (old != null)
        {
            foreach (var (url, p) in current)
            {
                if (!old.Pages.TryGetValue(url, out var before))
                {
                    changes.Add(new(url, "Page added", "", p.Title));
                    continue;
                }
                if (p.Text != before.Text || p.Title != before.Title)
                    changes.Add(
                        new(
                            url,
                            !manual && CanvasFile.Canonical(url) != null
                                ? "PowerPoint changed"
                                : "Text changed",
                            before.Title + "\n" + before.Text,
                            p.Title + "\n" + p.Text
                        )
                    );
                if (manual)
                {
                    changes.AddRange(
                        p.Links.Except(before.Links)
                            .Select(l => new WebChange(l, "Link added", "", l))
                    );
                    changes.AddRange(
                        before
                            .Links.Except(p.Links)
                            .Select(l => new WebChange(l, "Link removed", l, ""))
                    );
                }
            }
            changes.AddRange(
                old.Pages.Keys.Except(current.Keys)
                    .Select(k => new WebChange(
                        k,
                        "Page no longer reachable",
                        old.Pages[k].Title,
                        ""
                    ))
            );
        }
        var history = old?.History.ToList() ?? [];
        history.Insert(0, new(DateTime.UtcNow, changes, old == null));
        return new(current, history.Take(10).ToList());
    }
}
