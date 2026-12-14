using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using StudyDiff.Storage;
using Xunit;

namespace StudyDiff.Tests;

public class HistoryTests : IDisposable
{
    readonly string temp = Path.Combine(Path.GetTempPath(), "StudyDiff-history-" + Guid.NewGuid());
    static readonly string samples = Path.Combine(AppContext.BaseDirectory, "Samples");

    public HistoryTests() => Directory.CreateDirectory(temp);

    public void Dispose() => Directory.Delete(temp, true);

    [Fact]
    public void HistoricalAnchorCatchesUpAndMultipleAnchorsRemainIndependent()
    {
        var w = Demo.Create(Path.Combine(temp, "sample"), samples);
        using var db = w.Connect();
        var v = db.Editions.First(x => x.Number == 1 && x.DocumentId == 1);
        int course = db.Documents.Find(v.DocumentId)!.CourseId;
        int id = StudyMaterial.Save(
            w,
            course,
            "Note",
            null,
            "Two passages",
            "My own words",
            "",
            v.Id,
            3,
            v.Units()[3].Blocks[1].Text
        );
        var item = db.Items.Find(id)!;
        Workspace.Link(db, item, v.Id, 4, v.Units()[4].Blocks[1].Text);
        db.SaveChanges();
        var anchors = db.Anchors.Where(a => a.ItemId == id).ToList();
        Assert.Equal(2, anchors.Count);
        Assert.NotEqual(v.Id, anchors.Single(a => a.OriginalUnit == 3).EditionId);
        var removed = anchors.Single(a => a.OriginalUnit == 4);
        Assert.Equal(v.Id, removed.EditionId);
        Assert.Equal("Source removed", db.Reviews.Single(r => r.AnchorId == removed.Id).Reason);
        Assert.Equal("My own words", item.Body);
    }

    [Fact]
    public void DeletingOnlyUnreferencedVersionKeepsNumberSequence()
    {
        var w = new Workspace(Path.Combine(temp, "blank"), true);
        using var db = w.Connect();
        var course = db.Courses.Add(new() { Name = "Archive", PeriodId = 1 }).Entity;
        db.SaveChanges();
        using var a = w.Prepare(Path.Combine(samples, "Delivery pipelines v1.pptx"), default);
        var original = w.Import(a, course.Id, null, default);
        using var b = w.Prepare(Path.Combine(samples, "Delivery pipelines v2.pptx"), default);
        var revised = w.Import(b, course.Id, original.Document, default);
        VersionHistory.Remove(w, revised.Version);
        Assert.False(db.Reviews.Any());
        Assert.Equal(1, db.Editions.Count());
        using var c = w.Prepare(Path.Combine(samples, "Delivery pipelines v2.pptx"), default);
        var rebuilt = w.Import(c, course.Id, original.Document, default);
        Assert.Equal(3, db.Editions.Single(x => x.Id == rebuilt.Version).Number);
        StudyMaterial.Save(
            w,
            course.Id,
            "Note",
            null,
            "Anchor",
            "Source",
            "",
            rebuilt.Version,
            0,
            c.Units[0].Blocks[1].Text
        );
        Assert.Throws<InvalidOperationException>(() => VersionHistory.Remove(w, rebuilt.Version));
    }

    [Fact]
    public void PracticeAndCsvAreIndependentOfSourceReviews()
    {
        var w = Demo.Create(Path.Combine(temp, "sample"), samples);
        using var db = w.Connect();
        var card = db.Items.First(i => i.Kind == "Flashcard");
        int open = db.Reviews.Count(r => r.Resolved == null);
        var now = DateTime.UtcNow;
        StudyMaterial.RecordPractice(w, card.Id, true, now);
        db.Entry(card).Reload();
        Assert.Equal(now.AddDays(1), card.Due);
        Assert.Equal(open, db.Reviews.Count(r => r.Resolved == null));
        var csv = Path.Combine(temp, "cards.csv");
        File.WriteAllText(csv, "Question,Answer,Tags\n\"A, B?\",\"Line 1\nLine 2\",alpha");
        StudyMaterial.ImportCsv(w, card.CourseId, csv, default);
        Assert.Contains(db.Items, x => x.Title == "A, B?" && x.Body.Contains("Line 2"));
        StudyMaterial.ExportCsv(w, card.CourseId, csv);
        Assert.Contains("\"A, B?\"", File.ReadAllText(csv));
        int count = db.Items.Count();
        File.WriteAllText(csv, "Good,One\nMissing answer");
        Assert.Throws<InvalidDataException>(() =>
            StudyMaterial.ImportCsv(w, card.CourseId, csv, default)
        );
        Assert.Equal(count, db.Items.Count());
    }

    [Fact]
    public void MigrationIsIdempotentAfterMetadataWriteInterruption()
    {
        var w = Demo.Create(Path.Combine(temp, "sample"), samples);
        var config = Path.Combine(w.Root, "workspace.json");
        var node = JsonNode.Parse(File.ReadAllText(config))!;
        node["Schema"] = 1;
        File.WriteAllText(config, node.ToJsonString());
        var migrated = new Workspace(w.Root);
        Assert.Equal(2, migrated.Info.Schema);
        using var db = migrated.Connect();
        Assert.Equal(3, db.Documents.Find(1)!.NextNumber);
    }

    [Fact]
    public void RejectedSourceLinkRollsBackNewItem()
    {
        var w = Demo.Create(Path.Combine(temp, "sample"), samples);
        using var db = w.Connect();
        int count = db.Items.Count();
        Assert.Throws<InvalidDataException>(() =>
            StudyMaterial.Save(w, 1, "Note", null, "Title", "Body", "", 1, 100, "missing")
        );
        Assert.Equal(count, db.Items.Count());
    }
}
