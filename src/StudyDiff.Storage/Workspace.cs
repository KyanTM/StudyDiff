using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using StudyDiff.Core;
using StudyDiff.Documents;

namespace StudyDiff.Storage;

public record WorkspaceInfo(Guid Id, string Name, int Schema, DateTime Created);

public record Match(int DocumentId, string Name, double Score);

public sealed class ImportFile(string temp, string file, string hash, Unit[] units) : IDisposable
{
    public string Temp => temp;
    public string File => file;
    public string Hash => hash;
    public Unit[] Units => units;

    public void Dispose() => System.IO.File.Delete(temp);
}

public sealed class Workspace
{
    public string Root { get; }
    public WorkspaceInfo Info { get; }

    public Database Connect() => new(Path.Combine(Root, "workspace.db"));

    public Workspace(string root, bool create = false, string? name = null)
    {
        Root = Path.GetFullPath(root);
        var config = Path.Combine(Root, "workspace.json");
        if (create)
        {
            Directory.CreateDirectory(Root);
            if (Directory.EnumerateFileSystemEntries(Root).Any())
                throw new IOException("Choose an empty workspace folder.");
            Info = new(Guid.NewGuid(), name ?? Path.GetFileName(Root), 2, DateTime.UtcNow);
            using var db = Connect();
            db.Database.EnsureCreated();
            Search.Create(db);
            db.Periods.Add(new() { Name = "Current semester" });
            db.SaveChanges();
            Directory.CreateDirectory(Path.Combine(Root, "documents"));
            File.WriteAllText(config, JsonSerializer.Serialize(Info));
        }
        else
        {
            Info = JsonSerializer.Deserialize<WorkspaceInfo>(File.ReadAllText(config))
                ?? throw new InvalidDataException("Invalid workspace settings.");
            if (Info.Schema is < 1 or > 2 || !File.Exists(Path.Combine(Root, "workspace.db")))
                throw new InvalidDataException("Unsupported or incomplete workspace.");
            if (Info.Schema == 1)
            {
                using var db = Connect();
                using var tx = db.Database.BeginTransaction();
                var columns = db
                    .Database.SqlQueryRaw<string>(
                        "SELECT name AS Value FROM pragma_table_info('Documents')"
                    )
                    .ToList();
                if (!columns.Contains("NextNumber"))
                {
                    db.Database.ExecuteSqlRaw(
                        "ALTER TABLE Documents ADD COLUMN NextNumber INTEGER NOT NULL DEFAULT 1"
                    );
                    db.Database.ExecuteSqlRaw(
                        "UPDATE Documents SET NextNumber=1+COALESCE((SELECT MAX(Number) FROM Editions WHERE DocumentId=Documents.Id),0)"
                    );
                }
                tx.Commit();
                Info = Info with { Schema = 2 };
                var temp = config + "." + Guid.NewGuid() + ".tmp";
                File.WriteAllText(temp, JsonSerializer.Serialize(Info));
                File.Move(temp, config, true);
            }
        }
    }

    public string Original(string hash)
    {
        if (!Regex.IsMatch(hash, @"\A[A-F0-9]{64}\z"))
            throw new InvalidDataException("Invalid document fingerprint.");
        return Path.Combine(Root, "documents", hash);
    }

    public ImportFile Prepare(string path, CancellationToken cancel)
    {
        string temp = Path.Combine(Root, Guid.NewGuid() + ".staging");
        try
        {
            using (var src = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read))
            using (
                var dst = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None)
            )
            {
                if (src.Length > Reader.MaxFile)
                    throw new InvalidDataException("File exceeds 128 MiB.");
                byte[] buffer = new byte[81920];
                int n;
                while ((n = src.Read(buffer)) > 0)
                {
                    cancel.ThrowIfCancellationRequested();
                    dst.Write(buffer, 0, n);
                }
            }
            using var input = File.OpenRead(temp);
            string hash = Convert.ToHexString(SHA256.HashData(input));
            var extension = Path.GetExtension(path).ToLowerInvariant();
            using var db = Connect();
            var cached = (
                from v in db.Editions
                join d in db.Documents on v.DocumentId equals d.Id
                where v.Digest == hash && d.Extension == extension && v.ParserVersion == 1
                select v
            ).FirstOrDefault();
            return new(
                temp,
                Path.GetFullPath(path),
                hash,
                cached?.Units() ?? Reader.Read(temp, extension, cancel)
            );
        }
        catch
        {
            File.Delete(temp);
            throw;
        }
    }

    public List<Match> Suggestions(ImportFile file, int course, CancellationToken token)
    {
        using var db = Connect();
        string ext = Path.GetExtension(file.File).ToLowerInvariant();
        var result = new List<Match>();
        foreach (var doc in db.Documents.Where(d => d.CourseId == course && d.Extension == ext))
        {
            token.ThrowIfCancellationRequested();
            var latest = db
                .Editions.Where(v => v.DocumentId == doc.Id)
                .OrderByDescending(v => v.Number)
                .First();
            var older = latest.Units();
            var changes = Comparison.Compare(older, file.Units, token);
            var score =
                (double)changes.Count(c => c.Before != null && c.After != null)
                / Math.Max(1, Math.Max(older.Length, file.Units.Length));
            if (
                score >= .25
                || string.Equals(
                    latest.Filename,
                    Path.GetFileName(file.File),
                    StringComparison.OrdinalIgnoreCase
                )
            )
                result.Add(new(doc.Id, doc.Name, score));
        }
        return result.OrderByDescending(x => x.Score).ToList();
    }

    public (int Document, int Version, bool Duplicate) Import(
        ImportFile file,
        int course,
        int? target,
        CancellationToken token
    )
    {
        using var db = Connect();
        using var tx = db.Database.BeginTransaction();
        var ext = Path.GetExtension(file.File).ToLowerInvariant();
        var duplicate = (
            from v in db.Editions
            join d in db.Documents on v.DocumentId equals d.Id
            where
                d.CourseId == course && v.Digest == file.Hash && (target == null || d.Id == target)
            select v
        ).FirstOrDefault();
        if (duplicate != null)
            return (duplicate.DocumentId, duplicate.Id, true);
        var doc = target.HasValue
            ? db.Documents.Single(x => x.Id == target && x.CourseId == course && x.Extension == ext)
            : db
                .Documents.Add(
                    new()
                    {
                        CourseId = course,
                        Name = Path.GetFileNameWithoutExtension(file.File),
                        Extension = ext,
                    }
                )
                .Entity;
        db.SaveChanges();
        var previous = db
            .Editions.Where(x => x.DocumentId == doc.Id)
            .OrderByDescending(x => x.Number)
            .FirstOrDefault();
        var edition = db
            .Editions.Add(
                new()
                {
                    DocumentId = doc.Id,
                    Number = doc.NextNumber++,
                    Filename = Path.GetFileName(file.File),
                    Digest = file.Hash,
                    Size = new FileInfo(file.Temp).Length,
                    Source = file.File,
                    Content = JsonSerializer.Serialize(file.Units),
                }
            )
            .Entity;
        db.SaveChanges();
        Search.Index(db, edition.Id, file.Units);
        if (previous != null)
        {
            var old = previous.Units();
            var changes = Comparison.Compare(old, file.Units, token);
            var revision = SaveComparison(db, previous.Id, edition.Id, changes);
            var anchors = db
                .Anchors.Where(a => a.EditionId == previous.Id)
                .ToLookup(a => a.Position);
            for (int i = 0; i < changes.Count; i++)
            {
                token.ThrowIfCancellationRequested();
                var c = changes[i];
                var before = c.Before is int p ? old[p] : null;
                var after = c.After is int q ? file.Units[q] : null;
                if (c.Kind != "Unchanged")
                    db.Reviews.Add(
                        new()
                        {
                            RevisionId = revision.Id,
                            Index = i,
                            Reason = c.Label,
                            Previous = before?.Body ?? "",
                            Current = after?.Body ?? "",
                        }
                    );
                if (c.Before is not int pos)
                    continue;
                foreach (var anchor in anchors[pos])
                {
                    AdvanceAnchor(
                        db,
                        anchor,
                        edition.Id,
                        revision.Id,
                        i,
                        c,
                        before,
                        after,
                        file.Units
                    );
                }
            }
        }
        token.ThrowIfCancellationRequested();
        var original = Original(file.Hash);
        if (!File.Exists(original))
            File.Move(file.Temp, original);
        db.SaveChanges();
        tx.Commit();
        return (doc.Id, edition.Id, false);
    }

    private static Revision SaveComparison(Database db, int old, int next, List<Change> changes)
    {
        var r = db
            .Revisions.Add(
                new()
                {
                    OldId = old,
                    NewId = next,
                    Changes = JsonSerializer.Serialize(changes),
                }
            )
            .Entity;
        db.SaveChanges();
        return r;
    }

    public List<Change> Compare(int old, int next, CancellationToken token = default)
    {
        using var db = Connect();
        using var tx = db.Database.BeginTransaction();
        var cached = db.Revisions.SingleOrDefault(r =>
            r.OldId == old && r.NewId == next && r.Algorithm == Comparison.Revision
        );
        if (cached != null)
            return JsonSerializer.Deserialize<List<Change>>(cached.Changes)!;
        var a = db.Editions.Single(x => x.Id == old);
        var b = db.Editions.Single(x => x.Id == next);
        if (a.DocumentId != b.DocumentId)
            throw new InvalidOperationException("Choose versions of the same document.");
        var left = a.Units();
        var changes =
            old == next
                ? left.Select((_, i) => new Change(i, i, "Unchanged")).ToList()
                : Comparison.Compare(left, b.Units(), token);
        SaveComparison(db, old, next, changes);
        tx.Commit();
        return changes;
    }

    private static void AdvanceAnchor(
        Database db,
        Anchor anchor,
        int editionId,
        int revisionId,
        int index,
        Change c,
        Unit? before,
        Unit? after,
        Unit[] target
    )
    {
        bool exact =
            after != null
            && after.Blocks.Count(b =>
                Comparison
                    .Normalize(b.Text)
                    .Contains(Comparison.Normalize(anchor.Quote), StringComparison.Ordinal)
            ) == 1;
        if (
            c.Kind != "Ambiguous"
            && after != null
            && (exact || c.Kind is "Moved" or "Unchanged" or "Formatting")
        )
        {
            anchor.EditionId = editionId;
            anchor.Position = c.After!.Value;
            return;
        }
        if (c.Kind != "Ambiguous" && after == null)
        {
            var exactUnits = target
                .Select((u, n) => (u, n))
                .Where(x =>
                    x.u.Blocks.Any(b =>
                        Comparison.Normalize(b.Text) == Comparison.Normalize(anchor.Quote)
                    )
                )
                .Take(2)
                .ToList();
            if (exactUnits.Count == 1)
            {
                anchor.EditionId = editionId;
                anchor.Position = exactUnits[0].n;
                return;
            }
        }
        var blockIndex =
            before == null
                ? -1
                : Array.FindIndex(before.Blocks, b =>
                    b.Text.Contains(anchor.Quote, StringComparison.Ordinal)
                );
        var proposed =
            after != null
            && before != null
            && c.Kind != "Ambiguous"
            && after.Blocks.Length == before.Blocks.Length
            && blockIndex >= 0
            && before.Blocks[blockIndex].Kind == after.Blocks[blockIndex].Kind
                ? after.Blocks[blockIndex].Text
                : after?.Body ?? "";
        db.Reviews.Add(
            new()
            {
                RevisionId = revisionId,
                Index = index,
                AnchorId = anchor.Id,
                Reason =
                    c.Kind == "Removed" ? "Source removed"
                    : c.Kind == "Ambiguous" ? "Source match needs confirmation"
                    : "Linked passage changed",
                Previous = anchor.Quote,
                Current = proposed,
            }
        );
        if (c.After is int newPos && c.Kind != "Ambiguous")
        {
            anchor.EditionId = editionId;
            anchor.Position = newPos;
        }
    }

    public static void Link(Database db, Item item, int version, int pos, string quote)
    {
        var edition = db.Editions.Single(x => x.Id == version);
        var units = edition.Units();
        if (
            !db.Documents.Any(d => d.Id == edition.DocumentId && d.CourseId == item.CourseId)
            || pos < 0
            || pos >= units.Length
            || string.IsNullOrWhiteSpace(quote)
            || !units[pos].Body.Contains(quote)
        )
            throw new InvalidDataException("Select text in the source unit.");
        var anchor = db
            .Anchors.Add(
                new()
                {
                    ItemId = item.Id,
                    OriginalId = version,
                    OriginalUnit = pos,
                    OriginalText = quote,
                    EditionId = version,
                    Position = pos,
                    Quote = quote,
                }
            )
            .Entity;
        db.SaveChanges();
        var last = edition;
        foreach (
            var next in db
                .Editions.Where(x =>
                    x.DocumentId == edition.DocumentId && x.Number > edition.Number
                )
                .OrderBy(x => x.Number)
                .ToList()
        )
        {
            var revision = db.Revisions.SingleOrDefault(r =>
                r.OldId == last.Id && r.NewId == next.Id && r.Algorithm == Comparison.Revision
            );
            var target = next.Units();
            var previous = last.Units();
            List<Change> changes;
            if (revision == null)
            {
                changes = Comparison.Compare(previous, target);
                revision = SaveComparison(db, last.Id, next.Id, changes);
            }
            else
                changes = JsonSerializer.Deserialize<List<Change>>(revision.Changes)!;
            int index = changes.FindIndex(c => c.Before == anchor.Position);
            if (index < 0)
                break;
            var change = changes[index];
            AdvanceAnchor(
                db,
                anchor,
                next.Id,
                revision.Id,
                index,
                change,
                previous[anchor.Position],
                change.After is int j ? target[j] : null,
                target
            );
            if (anchor.EditionId != next.Id)
                break;
            last = next;
        }
    }

    public void Resolve(
        int id,
        string action,
        string? title = null,
        string? body = null,
        int? version = null,
        int? pos = null,
        string? quote = null
    )
    {
        using var db = Connect();
        using var tx = db.Database.BeginTransaction();
        var review = db.Reviews.Single(r => r.Id == id);
        if (review.Resolved != null)
            throw new InvalidOperationException("This review was already resolved.");
        if (
            action
            is not ("Confirmed" or "Updated" or "Relinked" or "Ignored" or "Deferred" or "Reviewed")
        )
            throw new ArgumentException("Unknown resolution.");
        if (review.AnchorId is int aid)
        {
            var anchor = db.Anchors.Single(a => a.Id == aid);
            var item = db.Items.Single(x => x.Id == anchor.ItemId);
            review.PriorWork = JsonSerializer.Serialize(
                new
                {
                    item.Title,
                    item.Body,
                    anchor.EditionId,
                    anchor.Position,
                    anchor.Quote,
                }
            );
            if (action == "Updated")
            {
                item.Title = title ?? item.Title;
                item.Body = body ?? item.Body;
                item.Updated = DateTime.UtcNow;
            }
            if (
                action is "Updated" or "Confirmed"
                && review.Current.Length > 0
                && review.Reason == "Linked passage changed"
                && db.Revisions.Any(v => v.Id == review.RevisionId && v.NewId == anchor.EditionId)
            )
                anchor.Quote = review.Current;
            if (action == "Relinked")
            {
                var ed = db.Editions.Single(e => e.Id == version);
                var unit = ed.Units()[pos!.Value];
                if (
                    !db.Documents.Any(d => d.Id == ed.DocumentId && d.CourseId == item.CourseId)
                    || string.IsNullOrWhiteSpace(quote)
                    || !unit.Body.Contains(quote)
                )
                    throw new InvalidDataException("Select a passage in this course.");
                anchor.EditionId = ed.Id;
                anchor.Position = pos.Value;
                anchor.Quote = quote;
            }
        }
        review.Resolution = action;
        if (action != "Deferred")
            review.Resolved = DateTime.UtcNow;
        db.SaveChanges();
        tx.Commit();
    }
}
