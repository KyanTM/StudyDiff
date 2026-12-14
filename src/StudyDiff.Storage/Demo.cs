namespace StudyDiff.Storage;

public static class Demo
{
    public static Workspace Create(string root, string samples, CancellationToken cancel = default)
    {
        var w = new Workspace(root, true, "Revision studio");
        using var db = w.Connect();
        var courses = new[]
        {
            "Software Architecture",
            "Application Security",
            "Mobile Development",
            "Project Management",
        }
            .Select(
                (name, i) =>
                    new Course
                    {
                        Name = name,
                        Code = new[] { "SA204", "AS201", "MD102", "PM202" }[i],
                        PeriodId = 1,
                    }
            )
            .ToArray();
        db.AddRange(courses);
        db.SaveChanges();
        int course = courses[0].Id;
        using var first = w.Prepare(Path.Combine(samples, "Delivery pipelines v1.pptx"), cancel);
        var original = w.Import(first, course, null, cancel);
        var document = db.Documents.Single(d => d.Id == original.Document);
        document.Name = "Delivery pipelines";
        db.SaveChanges();
        foreach (
            var (kind, title, body, pos) in new[]
            {
                (
                    "Note",
                    "Release branch sequence",
                    "Develop → Test → Main. Check the integration branch before promotion.",
                    1
                ),
                (
                    "Flashcard",
                    "When does production deployment happen?",
                    "Every passing build deploys automatically.",
                    2
                ),
                ("Note", "Artifact identity", "Verify the digest before promotion.", 3),
                ("Flashcard", "How long can acceptance take?", "15 minutes.", 5),
                ("Note", "Verification evidence", "Record the result of the environment check.", 6),
            }
        )
        {
            var item = db
                .Items.Add(
                    new()
                    {
                        CourseId = course,
                        Kind = kind,
                        Title = title,
                        Body = body,
                    }
                )
                .Entity;
            db.SaveChanges();
            Workspace.Link(
                db,
                item,
                original.Version,
                pos,
                first.Units[pos].Blocks[pos == 5 ? ^1 : 1].Text
            );
            db.SaveChanges();
        }
        using var second = w.Prepare(Path.Combine(samples, "Delivery pipelines v2.pptx"), cancel);
        w.Import(second, course, original.Document, cancel);
        foreach (var file in new[] { "Release handbook.docx", "Observation sheet.pdf" })
        {
            using var extra = w.Prepare(Path.Combine(samples, file), cancel);
            w.Import(extra, course, null, cancel);
        }
        return w;
    }
}
