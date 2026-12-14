using System.IO.Compression;
using StudyDiff.Documents;
using StudyDiff.Storage;
using Xunit;

namespace StudyDiff.Tests;

public class WorkspaceTests : IDisposable
{
    readonly string temp = Path.Combine(Path.GetTempPath(), "StudyDiff-test-" + Guid.NewGuid());
    static readonly string samples = Path.Combine(AppContext.BaseDirectory, "Samples");

    public WorkspaceTests() => Directory.CreateDirectory(temp);

    public void Dispose() => Directory.Delete(temp, true);

    Workspace Sample() => Demo.Create(Path.Combine(temp, "workspace"), samples);

    [Fact]
    public void ParsersReadRealFiles()
    {
        var slides = Reader.Read(Path.Combine(samples, "Delivery pipelines v1.pptx"), ".pptx");
        Assert.Equal(9, slides.Length);
        Assert.Contains(slides[5].Blocks, b => b.Kind == "Table cell" && b.Text == "15");
        Assert.Contains(slides[3].Blocks, b => b.Kind == "Speaker note");
        var word = Reader.Read(Path.Combine(samples, "Release handbook.docx"), ".docx");
        Assert.Equal(2, word.Length);
        Assert.Contains(word[1].Blocks, b => b.Kind == "Table cell");
        var pdf = Reader.Read(Path.Combine(samples, "Observation sheet.pdf"), ".pdf");
        Assert.Equal(2, pdf.Length);
        Assert.Contains(pdf[1].Blocks, b => b.Kind == "Extraction notice");
        Assert.NotEmpty(pdf[1].Images!);
    }

    [Fact]
    public void EndToEndReviewSurvivesRestartAndBackup()
    {
        var w = Sample();
        using (var db = w.Connect())
        {
            Assert.Equal(4, db.Courses.Count());
            Assert.Equal(4, db.Editions.Count());
            var item = db.Items.Single(x => x.Title == "Release branch sequence");
            var a = db.Anchors.Single(x => x.ItemId == item.Id);
            var review = db.Reviews.Single(x => x.AnchorId == a.Id);
            Assert.Contains("Test", review.Previous);
            Assert.Contains("Release branch", review.Current);
            Assert.Contains("Test", item.Body);
            w.Resolve(review.Id, "Updated", item.Title, "Use the release branch.");
            var flash = db.Items.Single(x => x.Title == "How long can acceptance take?");
            var fa = db.Anchors.Single(x => x.ItemId == flash.Id);
            w.Resolve(db.Reviews.Single(x => x.AnchorId == fa.Id).Id, "Confirmed");
            var untouched = db.Items.Single(x => x.Title == "Artifact identity");
            var ua = db.Anchors.Single(x => x.ItemId == untouched.Id);
            Assert.NotEqual(ua.OriginalId, ua.EditionId);
            Assert.False(db.Reviews.Any(x => x.AnchorId == ua.Id));
            var amb = db.Reviews.First(x =>
                x.AnchorId != null && x.Reason == "Source match needs confirmation"
            );
            var ambiguous = db.Anchors.Find(amb.AnchorId)!;
            Assert.Equal(ambiguous.OriginalId, ambiguous.EditionId);
            var revised = db.Editions.Single(x => x.Number == 2);
            w.Resolve(
                amb.Id,
                "Relinked",
                version: revised.Id,
                pos: 6,
                quote: revised.Units()[6].Blocks[1].Text
            );
        }
        var reopened = new Workspace(w.Root);
        var zip = Path.Combine(temp, "backup.zip");
        Backup.Create(reopened, zip);
        var restored = Backup.Restore(zip, Path.Combine(temp, "restored"));
        using var check = restored.Connect();
        Assert.Equal(
            "Use the release branch.",
            check.Items.Single(x => x.Title == "Release branch sequence").Body
        );
        Assert.Equal(3, check.Reviews.Count(x => x.Resolved != null));
        Assert.All(check.Editions, x => Assert.True(File.Exists(restored.Original(x.Digest))));
        Assert.NotEmpty(Search.Find(restored, "Release branch", false));
        Assert.DoesNotContain(Search.Find(restored, "Test", false), x =>
            x.Name == "Delivery pipelines"
        );
        Assert.NotEmpty(Search.Find(restored, "Test", true));
    }

    [Fact]
    public void DuplicateRenamedFileAndCancelledImport()
    {
        var w = Sample();
        using var db = w.Connect();
        var course = db.Courses.First();
        var p = Path.Combine(temp, "Renamed.pptx");
        File.Copy(Path.Combine(samples, "Delivery pipelines v1.pptx"), p);
        using (var prepared = w.Prepare(p, default))
            Assert.True(w.Import(prepared, course.Id, null, default).Duplicate);
        Assert.Throws<OperationCanceledException>(() => w.Prepare(p, new CancellationToken(true)));
        File.WriteAllText(p, "invalid");
        Assert.ThrowsAny<Exception>(() => w.Prepare(p, default));
        Assert.Equal(4, db.Editions.Count());
        Assert.Empty(Directory.GetFiles(w.Root, "*.staging"));
    }

    [Fact]
    public void MissingOriginalPreventsBackup()
    {
        var w = Sample();
        using var db = w.Connect();
        File.Delete(w.Original(db.Editions.First().Digest));
        string zip = Path.Combine(temp, "bad.zip");
        Assert.Throws<FileNotFoundException>(() => Backup.Create(w, zip));
        Assert.False(File.Exists(zip));
    }

    [Fact]
    public void RestoreRejectsTamperingAndExistingTargets()
    {
        var w = Sample();
        string zip = Path.Combine(temp, "backup.zip");
        Backup.Create(w, zip);
        Assert.Throws<IOException>(() => Backup.Restore(zip, w.Root));
        using (var z = ZipFile.Open(zip, ZipArchiveMode.Update))
        {
            z.GetEntry("workspace.json")!.Delete();
            using var writer = new StreamWriter(z.CreateEntry("workspace.json").Open());
            writer.Write("{}");
        }
        string path = Path.Combine(temp, "target");
        Assert.Throws<InvalidDataException>(() => Backup.Restore(zip, path));
        Assert.False(Directory.Exists(path));
    }
}
