using System.Diagnostics;
using StudyDiff.Core;
using StudyDiff.Documents;
using StudyDiff.Storage;

internal static class Benchmark
{
    internal static void Run(string root, string temp)
    {
        var lines = new List<string>
        {
            "# Local benchmark results",
            "",
            "One elapsed-time observation per scenario using a Release build. Includes local I/O where indicated. Timing depends on hardware, filesystem cache and concurrent load.",
            "",
            $"Runtime {Environment.Version}, {Environment.ProcessorCount} logical processors, {Environment.OSVersion}.",
            "",
            "| Scenario | Elapsed |",
            "|---|---:|",
        };
        void Measure(string name, Action work)
        {
            var sw = Stopwatch.StartNew();
            work();
            lines.Add($"| {name} | {sw.Elapsed.TotalMilliseconds:F0} ms |");
        }
        var inputs = Path.Combine(root, "artifacts", "bench-input");
        foreach (
            var (file, name, count) in new[]
            {
                ("200.pptx", "Extract 200 slides", 200),
                ("500.pdf", "Extract 500 text pages", 500),
                ("handbook.docx", "Extract 180 Word sections with 2,160 body paragraphs", 180),
            }
        )
            Measure(name, () =>
            {
                var units = Reader.Read(Path.Combine(inputs, file), Path.GetExtension(file));
                if (units.Length != count)
                    throw new InvalidDataException("Unit count mismatch.");
            });
        var repeated = Enumerable
            .Range(0, 200)
            .Select(i => new Unit(
                "Verification",
                [new("Paragraph", "Check the build output in release step " + (i % 8))]
            ))
            .ToArray();
        Measure("Compare 200 highly repetitive slides", () =>
            Comparison.Compare(repeated, repeated.Reverse().ToArray())
        );
        var w = new Workspace(Path.Combine(temp, "benchmark"), true);
        using var db = w.Connect();
        var c = db.Courses.Add(new() { Name = "Bench", PeriodId = 1 }).Entity;
        db.SaveChanges();
        string sample = Path.Combine(root, "samples", "DemoWorkspace", "Release handbook.docx");
        Measure("Import and index 200 course documents", () =>
        {
            for (int i = 0; i < 200; i++)
            {
                var course = db.Courses.Add(new() { Name = "Course " + i, PeriodId = 1 }).Entity;
                db.SaveChanges();
                using var f = w.Prepare(sample, default);
                w.Import(f, course.Id, null, default);
            }
        });
        Measure("Search in a 200-document workspace", () => Search.Find(w, "artifact", false));
        Measure("Four concurrent duplicate import requests", () =>
            Parallel.For(0, 4, i =>
            {
                using var f = w.Prepare(sample, default);
                w.Import(f, c.Id, null, default);
            })
        );
        File.WriteAllLines(Path.Combine(root, "docs", "benchmarks.md"), lines);
    }
}
