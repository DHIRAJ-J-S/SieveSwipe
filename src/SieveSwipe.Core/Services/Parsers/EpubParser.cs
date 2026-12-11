using System.IO.Compression;
using System.Net;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using SieveSwipe.Core.Models;

namespace SieveSwipe.Core.Services.Parsers;

public static partial class EpubParser
{
    public static EpubPreviewData Parse(string filePath, CancellationToken cancellationToken = default)
    {
        try
        {
            using var fs = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            using var archive = new ZipArchive(fs, ZipArchiveMode.Read, leaveOpen: false);
            ArchiveParser.EnsureReasonableSize(archive);

            var containerEntry = archive.GetEntry("META-INF/container.xml");
            string? opfPath = null;
            if (containerEntry is not null)
            {
                using var cs = containerEntry.Open();
                var containerDoc = XDocument.Load(cs);
                opfPath = containerDoc.Descendants()
                    .FirstOrDefault(e => e.Name.LocalName == "rootfile")?
                    .Attribute("full-path")?.Value;
            }

            string? title = null;
            string? author = null;
            var chapterPaths = new List<string>();

            if (!string.IsNullOrWhiteSpace(opfPath) && archive.GetEntry(opfPath) is { } opfEntry)
            {
                using var os = opfEntry.Open();
                var opfDoc = XDocument.Load(os);
                var opfDir = Path.GetDirectoryName(opfPath)?.Replace('\\', '/') ?? string.Empty;

                title = opfDoc.Descendants().FirstOrDefault(e => e.Name.LocalName == "title")?.Value?.Trim();
                author = opfDoc.Descendants().FirstOrDefault(e => e.Name.LocalName == "creator")?.Value?.Trim();

                var manifest = opfDoc.Descendants()
                    .Where(e => e.Name.LocalName == "item")
                    .Select(e => (Id: e.Attribute("id")?.Value, Href: e.Attribute("href")?.Value, Media: e.Attribute("media-type")?.Value))
                    .Where(x => !string.IsNullOrEmpty(x.Id) && !string.IsNullOrEmpty(x.Href))
                    .ToDictionary(x => x.Id!, x => (x.Href!, x.Media ?? string.Empty));

                foreach (var itemRef in opfDoc.Descendants().Where(e => e.Name.LocalName == "itemref"))
                {
                    var idRef = itemRef.Attribute("idref")?.Value;
                    if (idRef is not null && manifest.TryGetValue(idRef, out var info))
                    {
                        var full = string.IsNullOrEmpty(opfDir) ? info.Item1 : $"{opfDir}/{info.Item1}";
                        chapterPaths.Add(Uri.UnescapeDataString(full));
                    }
                }
            }

            // Fallback if no OPF spine found: scan all xhtml/html entries
            if (chapterPaths.Count == 0)
            {
                chapterPaths.AddRange(
                    archive.Entries
                        .Where(e => e.FullName.EndsWith(".xhtml", StringComparison.OrdinalIgnoreCase) ||
                                    e.FullName.EndsWith(".html", StringComparison.OrdinalIgnoreCase) ||
                                    e.FullName.EndsWith(".htm", StringComparison.OrdinalIgnoreCase))
                        .Select(e => e.FullName)
                        .OrderBy(p => p, StringComparer.OrdinalIgnoreCase));
            }

            var chapters = new List<EpubChapterSnippet>();
            foreach (var chapterPath in chapterPaths.Take(12))
            {
                cancellationToken.ThrowIfCancellationRequested();
                var entry = archive.GetEntry(chapterPath);
                if (entry is null)
                    continue;

                using var stream = entry.Open();
                using var reader = new StreamReader(stream);
                var buffer = new char[(int)Math.Min(entry.Length, 256 * 1024)];
                var rawHtml = new string(buffer, 0, reader.ReadBlock(buffer));
                var (chapterTitle, snippet) = ExtractTitleAndSnippet(rawHtml, Path.GetFileNameWithoutExtension(chapterPath));
                if (!string.IsNullOrWhiteSpace(snippet))
                {
                    chapters.Add(new EpubChapterSnippet(chapterTitle, snippet));
                }
            }

            return new EpubPreviewData
            {
                Title = title,
                Author = author,
                ChapterCount = chapterPaths.Count,
                Chapters = chapters
            };
        }
        catch (Exception ex)
        {
            return new EpubPreviewData
            {
                ChapterCount = 0,
                Chapters = Array.Empty<EpubChapterSnippet>(),
                ErrorMessage = ex.Message
            };
        }
    }

    private static (string Title, string Excerpt) ExtractTitleAndSnippet(string xhtml, string fallbackTitle)
    {
        var headingMatch = HeadingRegex().Match(xhtml);
        var title = headingMatch.Success
            ? CleanText(headingMatch.Groups[1].Value)
            : fallbackTitle;

        if (string.IsNullOrWhiteSpace(title))
            title = fallbackTitle;

        // Strip script/style blocks then tags
        var withoutNoise = NoiseBlockRegex().Replace(xhtml, " ");
        var plain = TagRegex().Replace(withoutNoise, " ");
        plain = CleanText(plain);

        if (plain.Length > 450)
            plain = plain[..450].TrimEnd() + "…";

        return (title, plain);
    }

    private static string CleanText(string text)
    {
        var decoded = WebUtility.HtmlDecode(text);
        return WhitespaceRegex().Replace(decoded, " ").Trim();
    }

    [GeneratedRegex(@"<(?:h1|h2|h3|title)[^>]*>(.*?)</(?:h1|h2|h3|title)>", RegexOptions.IgnoreCase | RegexOptions.Singleline, matchTimeoutMilliseconds: 1000)]
    private static partial Regex HeadingRegex();

    [GeneratedRegex(@"<(?:script|style|head)[^>]*>.*?</(?:script|style|head)>", RegexOptions.IgnoreCase | RegexOptions.Singleline, matchTimeoutMilliseconds: 1000)]
    private static partial Regex NoiseBlockRegex();

    [GeneratedRegex(@"<[^>]+>")]
    private static partial Regex TagRegex();

    [GeneratedRegex(@"\s+")]
    private static partial Regex WhitespaceRegex();
}
