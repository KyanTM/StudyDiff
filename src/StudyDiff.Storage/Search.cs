using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using StudyDiff.Core;

namespace StudyDiff.Storage;

public record Hit(int Document, int Version, int Position, string Text, int Number, string Name);

public static class Search
{
    internal static void Create(Database db) =>
        db.Database.ExecuteSqlRaw(
            "CREATE VIRTUAL TABLE IF NOT EXISTS passages USING fts5(text, edition UNINDEXED, position UNINDEXED, tokenize='unicode61')"
        );

    internal static void Index(Database db, int edition, Unit[] units)
    {
        for (int i = 0; i < units.Length; i++)
            db.Database.ExecuteSqlInterpolated(
                $"INSERT INTO passages(text,edition,position) VALUES({units[i].Body},{edition},{i})"
            );
    }

    public static List<Hit> Find(Workspace w, string query, bool history)
    {
        var words = System
            .Text.RegularExpressions.Regex.Matches(query, @"[\p{L}\p{N}]+")
            .Select(m => "\"" + m.Value + "\"*")
            .Take(10)
            .ToArray();
        if (words.Length == 0)
            return [];
        using var db = w.Connect();
        db.Database.OpenConnection();
        using var cmd = db.Database.GetDbConnection().CreateCommand();
        cmd.CommandText =
            "SELECT d.Id,e.Id,p.position,snippet(passages,0,'[',']','…',14),e.Number,d.Name FROM passages p JOIN Editions e ON e.Id=p.edition JOIN Documents d ON d.Id=e.DocumentId WHERE passages MATCH $q AND ($history OR e.Number=(SELECT MAX(Number) FROM Editions WHERE DocumentId=d.Id)) ORDER BY rank LIMIT 100";
        cmd.Parameters.Add(new SqliteParameter("$q", string.Join(" AND ", words)));
        cmd.Parameters.Add(new SqliteParameter("$history", history));
        using var reader = cmd.ExecuteReader();
        var result = new List<Hit>();
        while (reader.Read())
            result.Add(
                new(
                    reader.GetInt32(0),
                    reader.GetInt32(1),
                    reader.GetInt32(2),
                    reader.GetString(3),
                    reader.GetInt32(4),
                    reader.GetString(5)
                )
            );
        return result;
    }
}
