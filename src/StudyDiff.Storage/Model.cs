using System.Text.Json;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using StudyDiff.Core;

namespace StudyDiff.Storage;

public class Period
{
    public int Id { get; set; }
    public required string Name { get; set; }
    public DateOnly? Start { get; set; }
    public DateOnly? End { get; set; }
}

public class Course
{
    public int Id { get; set; }
    public int PeriodId { get; set; }
    public required string Name { get; set; }
    public string Code { get; set; } = "";
    public string Teacher { get; set; } = "";
    public string Description { get; set; } = "";
    public string Color { get; set; } = "#7145C6";

    public override string ToString() => Name;
}

public class Document
{
    public int NextNumber { get; set; } = 1;
    public int Id { get; set; }
    public int CourseId { get; set; }
    public required string Name { get; set; }
    public required string Extension { get; set; }

    public override string ToString() => Name;
}

public class Edition
{
    public int Id { get; set; }
    public int DocumentId { get; set; }
    public int Number { get; set; }
    public DateTime Imported { get; set; } = DateTime.UtcNow;
    public required string Filename { get; set; }
    public required string Digest { get; set; }
    public long Size { get; set; }
    public string Label { get; set; } = "";
    public string? Source { get; set; }
    public int ParserVersion { get; set; } = 1;
    public required string Content { get; set; }

    public Unit[] Units() => JsonSerializer.Deserialize<Unit[]>(Content)!;

    public override string ToString() => $"v{Number}  ·  {(Label.Length > 0 ? Label : Filename)}";
}

public class Revision
{
    public int Id { get; set; }
    public int OldId { get; set; }
    public int NewId { get; set; }
    public int Algorithm { get; set; } = Comparison.Revision;
    public required string Changes { get; set; }
    public DateTime Created { get; set; } = DateTime.UtcNow;
}

public class Item
{
    public int Id { get; set; }
    public int CourseId { get; set; }
    public required string Kind { get; set; }
    public required string Title { get; set; }
    public required string Body { get; set; }
    public string Tags { get; set; } = "";
    public DateTime Updated { get; set; } = DateTime.UtcNow;
    public DateTime? Due { get; set; }
    public int Streak { get; set; }

    public override string ToString() => Title;
}

public class Anchor
{
    public int Id { get; set; }
    public int ItemId { get; set; }
    public int OriginalId { get; set; }
    public int OriginalUnit { get; set; }
    public required string OriginalText { get; set; }
    public int EditionId { get; set; }
    public int Position { get; set; }
    public required string Quote { get; set; }
}

public class Review
{
    public int Id { get; set; }
    public int RevisionId { get; set; }
    public int? AnchorId { get; set; }
    public int Index { get; set; }
    public required string Reason { get; set; }
    public required string Previous { get; set; }
    public required string Current { get; set; }
    public string Resolution { get; set; } = "Open";
    public DateTime? Resolved { get; set; }
    public string? PriorWork { get; set; }
}

public class Database(string path) : DbContext
{
    public DbSet<Course> Courses => Set<Course>();
    public DbSet<Period> Periods => Set<Period>();
    public DbSet<Document> Documents => Set<Document>();
    public DbSet<Edition> Editions => Set<Edition>();
    public DbSet<Revision> Revisions => Set<Revision>();
    public DbSet<Item> Items => Set<Item>();
    public DbSet<Anchor> Anchors => Set<Anchor>();
    public DbSet<Review> Reviews => Set<Review>();

    protected override void OnConfiguring(DbContextOptionsBuilder builder) =>
        builder.UseSqlite(
            new SqliteConnectionStringBuilder
            {
                DataSource = path,
                ForeignKeys = true,
                Pooling = false,
            }.ToString()
        );

    protected override void OnModelCreating(ModelBuilder b)
    {
        b.Entity<Course>().HasOne<Period>().WithMany().HasForeignKey(x => x.PeriodId);
        b.Entity<Document>().HasOne<Course>().WithMany().HasForeignKey(x => x.CourseId);
        b.Entity<Edition>().HasOne<Document>().WithMany().HasForeignKey(x => x.DocumentId);
        b.Entity<Edition>().HasIndex(x => new { x.DocumentId, x.Number }).IsUnique();
        b.Entity<Edition>().HasIndex(x => x.Digest);
        b.Entity<Item>().HasOne<Course>().WithMany().HasForeignKey(x => x.CourseId);
        b.Entity<Anchor>().HasOne<Item>().WithMany().HasForeignKey(x => x.ItemId);
        b.Entity<Anchor>()
            .HasOne<Edition>()
            .WithMany()
            .HasForeignKey(x => x.OriginalId)
            .OnDelete(DeleteBehavior.Restrict);
        b.Entity<Anchor>()
            .HasOne<Edition>()
            .WithMany()
            .HasForeignKey(x => x.EditionId)
            .OnDelete(DeleteBehavior.Restrict);
        b.Entity<Revision>()
            .HasOne<Edition>()
            .WithMany()
            .HasForeignKey(x => x.OldId)
            .OnDelete(DeleteBehavior.Restrict);
        b.Entity<Revision>()
            .HasOne<Edition>()
            .WithMany()
            .HasForeignKey(x => x.NewId)
            .OnDelete(DeleteBehavior.Restrict);
        b.Entity<Revision>()
            .HasIndex(x => new
            {
                x.OldId,
                x.NewId,
                x.Algorithm,
            })
            .IsUnique();
        b.Entity<Review>().HasOne<Revision>().WithMany().HasForeignKey(x => x.RevisionId);
        b.Entity<Review>()
            .HasOne<Anchor>()
            .WithMany()
            .HasForeignKey(x => x.AnchorId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
