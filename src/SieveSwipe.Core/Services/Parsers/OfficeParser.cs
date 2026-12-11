using System.IO.Compression;
using System.Text;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Presentation;
using DocumentFormat.OpenXml.Spreadsheet;
using DocumentFormat.OpenXml.Wordprocessing;
using SieveSwipe.Core.Models;

namespace SieveSwipe.Core.Services.Parsers;

public static class OfficeParser
{
    public static OfficePreviewData Parse(string filePath, CancellationToken cancellationToken = default)
    {
        var ext = Path.GetExtension(filePath).ToLowerInvariant();
        try
        {
            // Copy into memory first so the OS file handle is released immediately.
            using var fs = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            using var ms = new MemoryStream();
            fs.CopyTo(ms);
            ms.Position = 0;
            if (ext is ".docx" or ".pptx" or ".xlsx")
            {
                using (var zip = new ZipArchive(ms, ZipArchiveMode.Read, leaveOpen: true))
                    ArchiveParser.EnsureReasonableSize(zip);
                ms.Position = 0;
            }

            return ext switch
            {
                ".docx" => ParseDocx(ms, cancellationToken),
                ".pptx" => ParsePptx(ms, cancellationToken),
                ".xlsx" => ParseXlsx(ms, cancellationToken),
                _ => new OfficePreviewData
                {
                    DocumentKind = $"{ext.TrimStart('.').ToUpperInvariant()} Document",
                    StatsSummary = "Old Office format, text preview not available.",
                    Sections = Array.Empty<OfficeSectionSnippet>()
                }
            };
        }
        catch (Exception ex)
        {
            return new OfficePreviewData
            {
                DocumentKind = $"{ext.TrimStart('.').ToUpperInvariant()} Document",
                StatsSummary = "Couldn't read this document",
                Sections = Array.Empty<OfficeSectionSnippet>(),
                ErrorMessage = ex.Message
            };
        }
    }

    private static OfficePreviewData ParseDocx(Stream stream, CancellationToken cancellationToken)
    {
        using var doc = WordprocessingDocument.Open(stream, false);
        var props = doc.PackageProperties;
        var body = doc.MainDocumentPart?.Document?.Body;

        var paragraphs = body?.Elements<Paragraph>()
            .Select(p => p.InnerText?.Trim())
            .Where(t => !string.IsNullOrWhiteSpace(t))
            .Cast<string>()
            .ToList() ?? [];

        int wordCount = paragraphs.Sum(p => p.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Length);

        var sections = new List<OfficeSectionSnippet>();
        var currentBody = new StringBuilder();
        int count = 0;
        foreach (var p in paragraphs)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (count >= 45 || currentBody.Length >= 3500)
                break;

            currentBody.AppendLine(p);
            currentBody.AppendLine();
            count++;
        }

        if (currentBody.Length > 0)
        {
            sections.Add(new OfficeSectionSnippet("Document Text Preview", currentBody.ToString().TrimEnd()));
        }

        return new OfficePreviewData
        {
            DocumentKind = "Word Document (.docx)",
            Title = props.Title,
            Author = props.Creator,
            StatsSummary = $"{paragraphs.Count} paragraphs, about {wordCount:N0} words",
            Sections = sections
        };
    }

    private static OfficePreviewData ParsePptx(Stream stream, CancellationToken cancellationToken)
    {
        using var pres = PresentationDocument.Open(stream, false);
        var props = pres.PackageProperties;
        var presentationPart = pres.PresentationPart;
        var slideIds = presentationPart?.Presentation?.SlideIdList?.Elements<SlideId>().ToList() ?? [];

        var sections = new List<OfficeSectionSnippet>();
        int slideNumber = 0;

        foreach (var slideId in slideIds)
        {
            cancellationToken.ThrowIfCancellationRequested();
            slideNumber++;
            if (slideNumber > 15)
                break;

            if (slideId.RelationshipId?.Value is not { } relId)
                continue;

            if (presentationPart?.GetPartById(relId) is not SlidePart slidePart)
                continue;

            var lines = slidePart.Slide?
                .Descendants<DocumentFormat.OpenXml.Drawing.Paragraph>()
                .Select(p => p.InnerText?.Trim())
                .Where(t => !string.IsNullOrWhiteSpace(t))
                .Cast<string>()
                .ToList() ?? [];

            var heading = lines.Count > 0 ? $"Slide {slideNumber}: {lines[0]}" : $"Slide {slideNumber}";
            var body = lines.Count > 1
                ? string.Join(Environment.NewLine, lines.Skip(1).Take(8).Select(l => $"• {l}"))
                : "(No additional body text)";

            sections.Add(new OfficeSectionSnippet(heading, body));
        }

        return new OfficePreviewData
        {
            DocumentKind = "PowerPoint Presentation (.pptx)",
            Title = props.Title,
            Author = props.Creator,
            StatsSummary = $"{slideIds.Count} slides",
            Sections = sections
        };
    }

    private static OfficePreviewData ParseXlsx(Stream stream, CancellationToken cancellationToken)
    {
        using var spreadsheet = SpreadsheetDocument.Open(stream, false);
        var props = spreadsheet.PackageProperties;
        var workbookPart = spreadsheet.WorkbookPart;
        var sheets = workbookPart?.Workbook?.Sheets?.Elements<Sheet>().ToList() ?? [];
        var sharedStrings = workbookPart?.SharedStringTablePart?.SharedStringTable?
            .Elements<SharedStringItem>()
            .Select(s => s.InnerText)
            .ToArray() ?? [];

        var sections = new List<OfficeSectionSnippet>();
        foreach (var sheet in sheets.Take(6))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (sheet.Id?.Value is not { } relId)
                continue;

            if (workbookPart?.GetPartById(relId) is not WorksheetPart wsPart)
                continue;

            var sheetData = wsPart.Worksheet?.Elements<SheetData>().FirstOrDefault();
            if (sheetData is null)
                continue;

            var sb = new StringBuilder();
            int rowCounter = 0;
            foreach (var row in sheetData.Elements<Row>().Take(12))
            {
                var cellValues = new List<string>();
                foreach (var cell in row.Elements<Cell>().Take(8))
                {
                    var val = ReadCellValue(cell, sharedStrings);
                    cellValues.Add(string.IsNullOrWhiteSpace(val) ? "" : val.Replace('\n', ' ').Trim());
                }

                if (cellValues.Any(v => v != ""))
                {
                    sb.AppendLine(string.Join("  |  ", cellValues));
                    rowCounter++;
                }
            }

            sections.Add(new OfficeSectionSnippet(
                $"Sheet: {sheet.Name?.Value ?? "Sheet"}",
                rowCounter > 0 ? sb.ToString().TrimEnd() : "(Empty sheet)"));
        }

        return new OfficePreviewData
        {
            DocumentKind = "Excel Workbook (.xlsx)",
            Title = props.Title,
            Author = props.Creator,
            StatsSummary = $"{sheets.Count} worksheet(s)",
            Sections = sections
        };
    }

    private static string ReadCellValue(Cell cell, string[] sharedStrings)
    {
        if (cell.CellValue is null && cell.InlineString is null)
            return string.Empty;

        if (cell.DataType?.Value == CellValues.InlineString)
            return cell.InlineString?.InnerText ?? string.Empty;

        var raw = cell.CellValue?.InnerText ?? string.Empty;
        if (cell.DataType?.Value == CellValues.SharedString &&
            int.TryParse(raw, out int idx) &&
            idx >= 0 && idx < sharedStrings.Length)
        {
            return sharedStrings[idx];
        }

        if (cell.DataType?.Value == CellValues.Boolean)
            return raw == "1" ? "TRUE" : "FALSE";

        return raw;
    }
}
