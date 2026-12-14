using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace StudyDiff.Storage;

public static class Backup
{
    private static string Digest(string path)
    {
        using var file = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(file));
    }

    public static void Create(
        Workspace workspace,
        string destination,
        CancellationToken cancel = default
    )
    {
        string work = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(work);
        string pending = destination + "." + Guid.NewGuid() + ".partial";
        try
        {
            var snapshot = Path.Combine(work, "workspace.db");
            using (
                var source = Connection(
                    Path.Combine(workspace.Root, "workspace.db"),
                    SqliteOpenMode.ReadOnly
                )
            )
            using (var copy = Connection(snapshot, SqliteOpenMode.ReadWriteCreate))
                source.BackupDatabase(copy);
            var files = new Dictionary<string, string>
            {
                { "workspace.db", snapshot },
                { "workspace.json", Path.Combine(workspace.Root, "workspace.json") },
            };
            var monitor = Path.Combine(workspace.Root, "monitor.json");
            if (File.Exists(monitor))
                files.Add("monitor.json", monitor);
            using (var db = new Database(snapshot))
                foreach (var hash in db.Editions.Select(x => x.Digest).Distinct())
                    files.Add("documents/" + hash, workspace.Original(hash));
            var manifest = new Dictionary<string, string>();
            using (var zip = ZipFile.Open(pending, ZipArchiveMode.Create))
            {
                foreach (var (name, path) in files)
                {
                    cancel.ThrowIfCancellationRequested();
                    string digest = Digest(path);
                    if (
                        name.StartsWith("documents/")
                        && !name.EndsWith(digest, StringComparison.Ordinal)
                    )
                        throw new InvalidDataException(
                            "A stored original failed integrity verification."
                        );
                    manifest.Add(name, digest);
                    zip.CreateEntryFromFile(path, name, CompressionLevel.Fastest);
                }
                using var output = zip.CreateEntry("manifest.json").Open();
                JsonSerializer.Serialize(output, manifest);
            }
            File.Move(pending, destination);
        }
        finally
        {
            File.Delete(pending);
            Directory.Delete(work, true);
        }
    }

    private static SqliteConnection Connection(string path, SqliteOpenMode mode)
    {
        var c = new SqliteConnection(
            new SqliteConnectionStringBuilder
            {
                DataSource = path,
                Mode = mode,
                Pooling = false,
            }.ToString()
        );
        c.Open();
        return c;
    }

    public static Workspace Restore(
        string archive,
        string destination,
        CancellationToken cancel = default
    )
    {
        destination = Path.GetFullPath(destination);
        if (Directory.Exists(destination) || File.Exists(destination))
            throw new IOException("Restore to a new folder.");
        string staging = destination + "." + Guid.NewGuid() + ".partial";
        Directory.CreateDirectory(staging);
        try
        {
            using var zip = ZipFile.OpenRead(archive);
            if (zip.Entries.Count > 50000 || zip.Entries.Sum(e => e.Length) > 8L << 30)
                throw new InvalidDataException("Backup exceeds restoration limits.");
            var entry = zip.GetEntry("manifest.json")
                ?? throw new InvalidDataException("Missing backup manifest.");
            if (entry.Length > 8 << 20)
                throw new InvalidDataException("Backup manifest too large.");
            using var stream = entry.Open();
            var manifest = JsonSerializer.Deserialize<Dictionary<string, string>>(stream)
                ?? throw new InvalidDataException("Invalid manifest.");
            if (
                !manifest.ContainsKey("workspace.json")
                || !manifest.ContainsKey("workspace.db")
                || zip.Entries.Count != manifest.Count + 1
            )
                throw new InvalidDataException("Incomplete archive.");
            Directory.CreateDirectory(Path.Combine(staging, "documents"));
            foreach (var (name, hash) in manifest)
            {
                cancel.ThrowIfCancellationRequested();
                if (
                    name is not ("workspace.json" or "workspace.db" or "monitor.json")
                    && !(
                        name == "documents/" + hash
                        && System.Text.RegularExpressions.Regex.IsMatch(hash, @"\A[A-F0-9]{64}\z")
                    )
                )
                    throw new InvalidDataException("Unexpected backup path.");
                var part = zip.GetEntry(name)
                    ?? throw new InvalidDataException("Missing backup file.");
                string path = Path.Combine(staging, name);
                part.ExtractToFile(path);
                if (Digest(path) != hash)
                    throw new InvalidDataException("Backup checksum mismatch.");
            }
            var monitor = Path.Combine(staging, "monitor.json");
            if (File.Exists(monitor))
            {
                var options = System
                    .Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(monitor))!
                    .AsObject();
                options["Paused"] = true;
                File.WriteAllText(monitor, options.ToJsonString());
            }
            var restored = new Workspace(staging);
            using (var db = restored.Connect())
                foreach (var hash in db.Editions.Select(e => e.Digest).Distinct())
                    if (!File.Exists(restored.Original(hash)))
                        throw new InvalidDataException("Referenced original missing.");
            Directory.Move(staging, destination);
            return new Workspace(destination);
        }
        finally
        {
            if (Directory.Exists(staging))
                Directory.Delete(staging, true);
        }
    }
}
