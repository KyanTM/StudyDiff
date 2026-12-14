using Microsoft.EntityFrameworkCore;

namespace StudyDiff.Storage;

public sealed record EditionSummary(
    int Id,
    int Number,
    string Filename,
    string Label,
    DateTime Imported,
    string Digest,
    int Changes,
    int Outstanding
)
{
    public override string ToString() => $"v{Number}  ·  {(Label.Length > 0 ? Label : Filename)}";
}

public static class VersionHistory
{
    public static List<EditionSummary> List(Workspace workspace, int document)
    {
        using var db = workspace.Connect();
        return db
            .Editions.Where(v => v.DocumentId == document)
            .OrderByDescending(v => v.Number)
            .Select(v => new EditionSummary(
                v.Id,
                v.Number,
                v.Filename,
                v.Label,
                v.Imported,
                v.Digest,
                db.Reviews.Count(r =>
                    r.AnchorId == null
                    && db.Revisions.Any(c => c.Id == r.RevisionId && c.NewId == v.Id)
                ),
                db.Reviews.Count(r =>
                    r.Resolved == null
                    && db.Revisions.Any(c => c.Id == r.RevisionId && c.NewId == v.Id)
                )
            ))
            .ToList();
    }

    public static StudyDiff.Core.Unit[] Read(Workspace workspace, int id)
    {
        using var db = workspace.Connect();
        return db.Editions.Single(e => e.Id == id).Units();
    }

    public static void Remove(Workspace workspace, int id)
    {
        using var db = workspace.Connect();
        using var tx = db.Database.BeginTransaction();
        var ed = db.Editions.Single(x => x.Id == id);
        if (db.Editions.Count(v => v.DocumentId == ed.DocumentId) == 1)
            throw new InvalidOperationException("Keep at least one original in this document.");
        var revisions = db.Revisions.Where(r => r.OldId == id || r.NewId == id);
        if (
            db.Anchors.Any(a => a.OriginalId == id || a.EditionId == id)
            || db.Reviews.Any(r =>
                revisions.Any(v => v.Id == r.RevisionId)
                && (r.AnchorId != null || r.Resolved != null)
            )
        )
            throw new InvalidOperationException(
                "This version supports linked study material or resolved review evidence. Its history must be retained."
            );
        db.Reviews.Where(r => revisions.Any(v => v.Id == r.RevisionId)).ExecuteDelete();
        revisions.ExecuteDelete();
        db.Database.ExecuteSqlInterpolated($"DELETE FROM passages WHERE edition={id}");
        db.Editions.Remove(ed);
        db.SaveChanges();
        tx.Commit();
    }
}
