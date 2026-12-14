using System.Text;
using Microsoft.VisualBasic.FileIO;

namespace StudyDiff.Storage;

public static class StudyMaterial
{
    static string Required(string value, string label) =>
        string.IsNullOrWhiteSpace(value)
            ? throw new InvalidDataException($"Enter a {label}.")
            : value.Trim();

    public static int Save(
        Workspace workspace,
        int course,
        string kind,
        int? id,
        string title,
        string body,
        string tags,
        int? source = null,
        int position = 0,
        string? quote = null
    )
    {
        if (kind is not ("Note" or "Flashcard"))
            throw new ArgumentException("Choose a note or flashcard.");
        using var db = workspace.Connect();
        using var tx = db.Database.BeginTransaction();
        var item = id.HasValue
            ? db.Items.Single(i => i.Id == id && i.Kind == kind)
            : db
                .Items.Add(
                    new()
                    {
                        CourseId = course,
                        Kind = kind,
                        Title = "",
                        Body = "",
                    }
                )
                .Entity;
        item.Title = Required(title, kind == "Note" ? "title" : "question");
        item.Body = Required(body, kind == "Note" ? "note body" : "flashcard answer");
        item.Tags = tags.Trim();
        item.Updated = DateTime.UtcNow;
        db.SaveChanges();
        if (source.HasValue)
            Workspace.Link(db, item, source.Value, position, quote ?? "");
        db.SaveChanges();
        tx.Commit();
        return item.Id;
    }

    public static void RecordPractice(Workspace workspace, int id, bool remembered, DateTime now)
    {
        using var db = workspace.Connect();
        var item = db.Items.Single(x => x.Id == id && x.Kind == "Flashcard");
        item.Streak = remembered ? item.Streak + 1 : 0;
        item.Due = now.AddDays(
            item.Streak == 0 ? 1 : Math.Min(60, Math.Pow(2, Math.Min(7, item.Streak - 1)))
        );
        db.SaveChanges();
    }

    public static void ImportCsv(
        Workspace workspace,
        int course,
        string path,
        CancellationToken cancel
    )
    {
        using var db = workspace.Connect();
        using var tx = db.Database.BeginTransaction();
        using var csv = new TextFieldParser(path, Encoding.UTF8)
        {
            TextFieldType = FieldType.Delimited,
            HasFieldsEnclosedInQuotes = true,
        };
        csv.SetDelimiters(",");
        bool first = true;
        while (!csv.EndOfData)
        {
            cancel.ThrowIfCancellationRequested();
            var row = csv.ReadFields()!;
            if (
                first
                && row.Length >= 2
                && row[0].Equals("Question", StringComparison.OrdinalIgnoreCase)
                && row[1].Equals("Answer", StringComparison.OrdinalIgnoreCase)
            )
            {
                first = false;
                continue;
            }
            first = false;
            if (row.Length < 2)
                throw new InvalidDataException("Each CSV row requires a question and answer.");
            db.Items.Add(
                new()
                {
                    Kind = "Flashcard",
                    CourseId = course,
                    Title = Required(row[0], "question"),
                    Body = Required(row[1], "flashcard answer"),
                    Tags = row.ElementAtOrDefault(2) ?? "",
                }
            );
        }
        db.SaveChanges();
        tx.Commit();
    }

    public static void ExportCsv(Workspace workspace, int course, string path)
    {
        static string Escape(string s) => "\"" + s.Replace("\"", "\"\"") + "\"";
        using var db = workspace.Connect();
        var lines = db
            .Items.Where(i => i.CourseId == course && i.Kind == "Flashcard")
            .AsEnumerable()
            .Select(i => string.Join(",", new[] { i.Title, i.Body, i.Tags }.Select(Escape)));
        File.WriteAllLines(path, new[] { "Question,Answer,Tags" }.Concat(lines));
    }
}
