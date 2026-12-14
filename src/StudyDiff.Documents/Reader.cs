using System.IO.Compression;
using System.Security.Cryptography;
using System.Xml;
using System.Xml.Linq;
using DocumentFormat.OpenXml.Packaging;
using StudyDiff.Core;
using UglyToad.PdfPig;
using UglyToad.PdfPig.DocumentLayoutAnalysis.WordExtractor;

namespace StudyDiff.Documents;

public static class Reader
{
    public const long MaxFile = 128L << 20;
    private static readonly XNamespace W =
        "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
    private static readonly XNamespace A = "http://schemas.openxmlformats.org/drawingml/2006/main";
    private static readonly XNamespace P =
        "http://schemas.openxmlformats.org/presentationml/2006/main";
    private static readonly XNamespace R =
        "http://schemas.openxmlformats.org/officeDocument/2006/relationships";

    public static Unit[] Read(string path, string extension, CancellationToken cancel = default)
    {
        if (new FileInfo(path).Length > MaxFile)
            throw new InvalidDataException("This file exceeds the 128 MiB import limit.");
        cancel.ThrowIfCancellationRequested();
        extension = extension.ToLowerInvariant();
        if (extension == ".pdf")
            return Pdf(path, cancel);
        if (extension is not (".docx" or ".pptx"))
            throw new InvalidDataException("Choose a PPTX, DOCX or PDF file.");
        using (var archive = ZipFile.OpenRead(path))
        {
            if (
                archive.Entries.Count > 25000
                || archive.Entries.Any(e => e.Length > 96L << 20)
                || archive.Entries.Sum(e => e.Length) > 384L << 20
            )
                throw new InvalidDataException(
                    "This archive exceeds the document expansion limit."
                );
        }
        var settings = new OpenSettings { MaxCharactersInPart = 20_000_000 };
        return extension == ".pptx"
            ? Slides(path, settings, cancel)
            : Sections(path, settings, cancel);
    }

    private static XElement Xml(OpenXmlPart part)
    {
        using var stream = part.GetStream(FileMode.Open, FileAccess.Read);
        using var reader = XmlReader.Create(
            stream,
            new XmlReaderSettings
            {
                DtdProcessing = DtdProcessing.Prohibit,
                XmlResolver = null,
                MaxCharactersInDocument = 20_000_000,
            }
        );
        return XElement.Load(reader);
    }

    private static string Text(XElement element, XNamespace ns) =>
        string.Concat(
            element
                .Descendants()
                .Where(e => e.Name == ns + "t" || e.Name == ns + "br" || e.Name == ns + "tab")
                .Select(e =>
                    e.Name.LocalName switch
                    {
                        "br" => "\n",
                        "tab" => "\t",
                        _ => e.Value,
                    }
                )
        );

    private static string[] Images(IEnumerable<ImagePart> images) =>
        images
            .Select(p =>
            {
                using var s = p.GetStream();
                return Convert.ToHexString(SHA256.HashData(s));
            })
            .ToArray();

    private static Unit[] Slides(string path, OpenSettings settings, CancellationToken token)
    {
        using var file = PresentationDocument.Open(path, false, settings);
        var presentation = file.PresentationPart
            ?? throw new InvalidDataException("The presentation part is missing.");
        var result = new List<Unit>();
        foreach (var id in Xml(presentation).Descendants(P + "sldId"))
        {
            token.ThrowIfCancellationRequested();
            var slide = (SlidePart)
                presentation.GetPartById(
                    (string?)id.Attribute(R + "id")
                        ?? throw new InvalidDataException("Slide reference missing.")
                );
            var root = Xml(slide);
            var paragraphs = root.Descendants(A + "p").ToArray();
            var blocks = paragraphs
                .Select(p => new Block(
                    p.Ancestors(A + "tc").Any() ? "Table cell"
                        : p.Descendants()
                            .Any(e => e.Name.LocalName.StartsWith("bu", StringComparison.Ordinal))
                            ? "List"
                        : "Paragraph",
                    Text(p, A)
                ))
                .Where(b => b.Text.Length > 0)
                .ToList();
            var title = root.Descendants(P + "sp")
                .FirstOrDefault(s =>
                    s.Descendants(P + "ph")
                        .Any(ph => (string?)ph.Attribute("type") is "title" or "ctrTitle")
                );
            string heading =
                title == null ? blocks.FirstOrDefault()?.Text ?? "Untitled slide" : Text(title, A);
            if (slide.NotesSlidePart is { } notes)
                blocks.AddRange(
                    Xml(notes)
                        .Descendants(P + "sp")
                        .Where(s =>
                            s.Descendants(P + "ph")
                                .Any(ph => (string?)ph.Attribute("type") == "body")
                        )
                        .SelectMany(s => s.Descendants(A + "p"))
                        .Select(p => new Block("Speaker note", Text(p, A)))
                        .Where(b => b.Text.Length > 0)
                );
            string style = Comparison.Hash(
                string.Join(
                    "|",
                    root.Descendants()
                        .Where(e =>
                            e.Name == A + "rPr"
                            || e.Name == A + "pPr"
                            || e.Name == A + "xfrm"
                            || e.Name == A + "solidFill"
                        )
                        .Select(e => e.ToString(SaveOptions.DisableFormatting))
                )
            );
            result.Add(new(heading, blocks.ToArray(), style, Images(slide.ImageParts)));
        }
        return result.ToArray();
    }

    private static Unit[] Sections(string path, OpenSettings settings, CancellationToken token)
    {
        using var file = WordprocessingDocument.Open(path, false, settings);
        var main = file.MainDocumentPart
            ?? throw new InvalidDataException("The document body is missing.");
        var units = new List<Unit>();
        var blocks = new List<Block>();
        var styles = new List<string>();
        var images = new List<string>();
        string heading = "Document";
        void Finish()
        {
            if (blocks.Count > 0 || images.Count > 0)
                units.Add(
                    new(
                        heading,
                        blocks.ToArray(),
                        Comparison.Hash(string.Join("|", styles)),
                        images.ToArray()
                    )
                );
            blocks.Clear();
            styles.Clear();
            images.Clear();
        }
        foreach (var p in Xml(main).Descendants(W + "p"))
        {
            token.ThrowIfCancellationRequested();
            var text = Text(p, W);
            var style = (string?)p.Element(W + "pPr")?.Element(W + "pStyle")?.Attribute(W + "val");
            bool isHeading =
                style?.StartsWith("Heading", StringComparison.OrdinalIgnoreCase) == true
                || p.Element(W + "pPr")?.Element(W + "outlineLvl") != null;
            if (isHeading)
            {
                Finish();
                heading = text;
            }
            foreach (var blip in p.Descendants(A + "blip"))
                if (
                    (string?)blip.Attribute(R + "embed") is { } rid
                    && main.GetPartById(rid) is ImagePart image
                )
                    images.AddRange(Images([image]));
            if (text.Length == 0)
                continue;
            blocks.Add(
                new(
                    isHeading ? style ?? "Heading"
                        : p.Ancestors(W + "tc").Any() ? "Table cell"
                        : (
                            p.Descendants(W + "numPr").Any()
                            || style?.StartsWith("List", StringComparison.OrdinalIgnoreCase) == true
                        )
                            ? "List"
                        : "Paragraph",
                    text
                )
            );
            styles.AddRange(
                p.Descendants()
                    .Where(e => e.Name == W + "pPr" || e.Name == W + "rPr")
                    .Select(e => e.ToString())
            );
        }
        Finish();
        return units.ToArray();
    }

    private static Unit[] Pdf(string path, CancellationToken token)
    {
        using var doc = PdfDocument.Open(path);
        var result = new List<Unit>();
        foreach (var page in doc.GetPages())
        {
            token.ThrowIfCancellationRequested();
            var blocks = page.GetWords(NearestNeighbourWordExtractor.Instance)
                .GroupBy(w => Math.Round(w.BoundingBox.Bottom / 3))
                .OrderByDescending(g => g.Key)
                .Select(g => new Block(
                    "Text line",
                    string.Join(" ", g.OrderBy(w => w.BoundingBox.Left).Select(w => w.Text)),
                    FormattableString.Invariant($"y={g.Key * 3}; page={page.Width}×{page.Height}")
                ))
                .ToList();
            if (blocks.Count == 0)
                blocks.Add(
                    new(
                        "Extraction notice",
                        "No embedded text detected. Open the original to inspect this page."
                    )
                );
            var images = page.GetImages()
                .Select(im => Convert.ToHexString(SHA256.HashData(im.RawBytes)))
                .ToArray();
            result.Add(new(blocks[0].Text, blocks.ToArray(), null, images));
        }
        return result.ToArray();
    }
}
