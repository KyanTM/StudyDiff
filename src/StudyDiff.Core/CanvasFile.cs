using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.RegularExpressions;

namespace StudyDiff.Core;

public static class CanvasFile
{
    public const string Origin = "https://thomasmore.instructure.com";
    public const long Limit = 100_000_000;

    public static bool IsDashboard(string address, string title) =>
        Uri.TryCreate(address, UriKind.Absolute, out var uri)
        && uri.GetLeftPart(UriPartial.Authority) == Origin
        && uri.AbsolutePath.TrimEnd('/') is "" or "/dashboard"
        && title.Contains("Dashboard", StringComparison.OrdinalIgnoreCase);

    public static string? Canonical(string address)
    {
        if (
            !Uri.TryCreate(address, UriKind.Absolute, out var uri)
            || uri.GetLeftPart(UriPartial.Authority) != Origin
            || !Regex.IsMatch(uri.AbsolutePath, @"^/courses/[0-9]{1,18}/files/[0-9]{1,18}/?$")
        )
            return null;
        return Origin + uri.AbsolutePath.TrimEnd('/');
    }

    public static string PageAddress(string address)
    {
        var file = Canonical(address)
            ?? throw new InvalidDataException("Invalid Canvas file link.");
        var module = Regex.Match(
            new Uri(address).Query,
            @"[?&]module_item_id=([0-9]{1,18})(?:&|$)"
        );
        return module.Success ? file + "?module_item_id=" + module.Groups[1].Value : file;
    }

    public static WebPage Fingerprint(string path, string name)
    {
        using var stream = File.OpenRead(path);
        if (stream.Length > Limit || !name.EndsWith(".pptx", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Choose a Canvas PowerPoint file (.pptx) up to 100 MB.");
        using var archive = new ZipArchive(stream, ZipArchiveMode.Read, true);
        if (
            archive.GetEntry("ppt/presentation.xml") == null
            || archive.GetEntry("[Content_Types].xml") == null
        )
            throw new InvalidDataException("Canvas did not return a PowerPoint presentation.");
        stream.Position = 0;
        return new(
            name,
            $"{stream.Length} bytes\nSHA-256 {Convert.ToHexString(SHA256.HashData(stream))}",
            []
        );
    }
}
