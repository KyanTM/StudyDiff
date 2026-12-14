using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace StudyDiff.Core;

public sealed record Block(string Kind, string Text, string? Position = null);

public sealed record Unit(
    string Title,
    Block[] Blocks,
    string? Style = null,
    string[]? Images = null
)
{
    public string Body => string.Join("\n", Blocks.Select(b => b.Text));
}

public sealed record Change(int? Before, int? After, string Kind, bool Moved = false)
{
    public string Label => Moved && Kind != "Moved" ? Kind + " · moved" : Kind;
}

public static class Comparison
{
    public const int Revision = 1;

    public static string Normalize(string s) =>
        Regex
            .Replace(
                s.Normalize(NormalizationForm.FormC)
                    .Replace("\u00ad", "")
                    .Replace('•', ' ')
                    .Replace('◦', ' '),
                @"\s+",
                " "
            )
            .Trim();

    public static string Hash(string s) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(s)));

    private sealed class Profile(Unit unit)
    {
        public string Title { get; } = Normalize(unit.Title);
        public string Body { get; } = Normalize(unit.Body);
        public HashSet<string> Words { get; } =
            Regex
                .Matches(Normalize(unit.Body).ToLowerInvariant(), @"[\p{L}\p{N}_]+|[^\s]")
                .Select(m => m.Value)
                .ToHashSet();
        public string Key { get; } =
            Hash(
                Normalize(unit.Title)
                    + "\n"
                    + string.Join("\n", unit.Blocks.Select(b => b.Kind + " " + Normalize(b.Text)))
                    + "\n"
                    + string.Join(",", unit.Images ?? [])
            );
    }

    public static List<Change> Compare(
        IReadOnlyList<Unit> old,
        IReadOnlyList<Unit> next,
        CancellationToken token = default
    )
    {
        var a = old.Select(x => new Profile(x)).ToArray();
        var b = next.Select(x => new Profile(x)).ToArray();
        var matches = new Dictionary<int, int>();
        var used = new HashSet<int>();
        var uncertain = new HashSet<int>();
        var groups = b.Select((p, i) => (p, i)).ToLookup(x => x.p.Key, x => x.i);
        foreach (var group in Enumerable.Range(0, a.Length).GroupBy(i => a[i].Key))
        {
            var peers = groups[group.Key].ToArray();
            if (peers.Length == 1 && group.Count() == 1)
            {
                matches[group.First()] = peers[0];
                used.Add(peers[0]);
            }
            else if (peers.Length > 0)
                foreach (var i in group)
                    uncertain.Add(i);
        }
        var edges = new List<(int I, int J, double Score)>();
        var index = Enumerable
            .Range(0, b.Length)
            .Where(j => !used.Contains(j))
            .SelectMany(j => b[j].Words.Select(w => (w, j)))
            .ToLookup(x => x.w, x => x.j);
        var titles = Enumerable.Range(0, b.Length).ToLookup(j => b[j].Title);
        for (int i = 0; i < a.Length; i++)
        {
            token.ThrowIfCancellationRequested();
            if (matches.ContainsKey(i))
                continue;
            var candidates = a[i]
                .Words.OrderBy(w => index[w].Count())
                .Take(12)
                .SelectMany(w => index[w])
                .Concat(titles[a[i].Title])
                .Distinct();
            foreach (var j in candidates.Where(j => !used.Contains(j)))
            {
                var intersection = a[i].Words.Count(w => b[j].Words.Contains(w));
                var overlap =
                    (double)intersection
                    / Math.Max(1, a[i].Words.Count + b[j].Words.Count - intersection);
                var score =
                    .70 * overlap + (a[i].Title == b[j].Title && a[i].Title.Length > 0 ? .30 : 0);
                if (score >= .36 || a[i].Key == b[j].Key)
                    edges.Add((i, j, score));
            }
        }
        var byOld = edges.ToLookup(e => e.I);
        var byNew = edges.ToLookup(e => e.J);
        foreach (var e in edges.OrderByDescending(e => e.Score).ThenBy(e => Math.Abs(e.I - e.J)))
        {
            if (matches.ContainsKey(e.I) || !used.Add(e.J))
                continue;
            matches[e.I] = e.J;
            if (
                byOld[e.I].Any(x => x.J != e.J && x.Score >= e.Score - .045)
                || byNew[e.J].Any(x => x.I != e.I && x.Score >= e.Score - .045)
            )
                uncertain.Add(e.I);
        }
        // The longest increasing subsequence retains relative order across insertions.
        var ordered = matches.OrderBy(p => p.Key).ToArray();
        var tails = new List<int>();
        var previous = new int[ordered.Length];
        for (int k = 0; k < ordered.Length; k++)
        {
            int lo = 0,
                hi = tails.Count;
            while (lo < hi)
            {
                int mid = (lo + hi) / 2;
                if (ordered[tails[mid]].Value < ordered[k].Value)
                    lo = mid + 1;
                else
                    hi = mid;
            }
            previous[k] = lo == 0 ? -1 : tails[lo - 1];
            if (lo == tails.Count)
                tails.Add(k);
            else
                tails[lo] = k;
        }
        var stable = new HashSet<int>();
        for (int k = tails.Count == 0 ? -1 : tails[^1]; k >= 0; k = previous[k])
            stable.Add(ordered[k].Key);
        var changes = new List<Change>();
        for (int i = 0; i < a.Length; i++)
        {
            if (!matches.TryGetValue(i, out var j))
            {
                changes.Add(new(i, null, "Removed"));
                continue;
            }
            bool moved = !stable.Contains(i);
            string kind =
                uncertain.Contains(i) ? "Ambiguous"
                : a[i].Key != b[j].Key ? "Modified"
                : old[i].Style != null && next[j].Style != null && old[i].Style != next[j].Style
                    ? "Formatting"
                : moved ? "Moved"
                : "Unchanged";
            changes.Add(new(i, j, kind, moved));
        }
        changes.AddRange(
            Enumerable
                .Range(0, b.Length)
                .Where(j => !used.Contains(j))
                .Select(j => new Change(null, j, "Added"))
        );
        return changes.OrderBy(c => c.After ?? c.Before).ToList();
    }

    public static string Difference(string before, string after, string level = "Words")
    {
        string pattern = level switch
        {
            "Paragraphs" => @"[^\n]+\n?|\n",
            "Sentences" => @"[^.!?]+[.!?]*",
            "Characters" => @"[\s\S]",
            _ => @"\s+|[\p{L}\p{N}_]+|[^\s]",
        };
        var a = Regex.Matches(before, pattern).Select(m => m.Value).ToArray();
        var b = Regex.Matches(after, pattern).Select(m => m.Value).ToArray();
        if ((long)(a.Length + 1) * (b.Length + 1) > 1_500_000)
            return "− " + before + "\n\n+ " + after;
        var lcs = new int[a.Length + 1, b.Length + 1];
        for (int i = a.Length - 1; i >= 0; i--)
        for (int j = b.Length - 1; j >= 0; j--)
            lcs[i, j] =
                a[i] == b[j] ? 1 + lcs[i + 1, j + 1] : Math.Max(lcs[i + 1, j], lcs[i, j + 1]);
        var output = new StringBuilder();
        int x = 0,
            y = 0;
        while (x < a.Length || y < b.Length)
        {
            if (x < a.Length && y < b.Length && a[x] == b[y])
            {
                output.Append(a[x++]);
                y++;
                continue;
            }
            var removed = new StringBuilder();
            var added = new StringBuilder();
            while (
                (x < a.Length || y < b.Length) && !(x < a.Length && y < b.Length && a[x] == b[y])
            )
                if (y == b.Length || (x < a.Length && lcs[x + 1, y] >= lcs[x, y + 1]))
                    removed.Append(a[x++]);
                else
                    added.Append(b[y++]);
            if (removed.Length > 0)
                output.Append("[-").Append(removed).Append("-]");
            if (added.Length > 0)
                output.Append("[+").Append(added).Append("+]");
        }
        return output.ToString();
    }
}
