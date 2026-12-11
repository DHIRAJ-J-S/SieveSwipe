using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Spreadsheet;
using DocumentFormat.OpenXml.Wordprocessing;
using SieveSwipe.Core.Services.Parsers;
using Xunit;
using WParagraph = DocumentFormat.OpenXml.Wordprocessing.Paragraph;
using WRun = DocumentFormat.OpenXml.Wordprocessing.Run;
using WText = DocumentFormat.OpenXml.Wordprocessing.Text;

namespace SieveSwipe.Tests;

public sealed class OfficeParserTests : IDisposable
{
    private readonly string _tempDir;

    public OfficeParserTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"openclean_office_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_tempDir))
                Directory.Delete(_tempDir, recursive: true);
        }
        catch { }
    }

    [Fact]
    public void OfficeParser_ParsesDocxTextWithoutOfficeInstalled()
    {
        var docxPath = Path.Combine(_tempDir, "sample.docx");
        using (var doc = WordprocessingDocument.Create(docxPath, WordprocessingDocumentType.Document))
        {
            doc.PackageProperties.Title = "Quarterly Cleanup";
            doc.PackageProperties.Creator = "SieveSwipe";
            var mainPart = doc.AddMainDocumentPart();
            mainPart.Document = new Document(
                new Body(
                    new WParagraph(new WRun(new WText("First paragraph inside Word document."))),
                    new WParagraph(new WRun(new WText("Second paragraph with extra words.")))));
        }

        var preview = OfficeParser.Parse(docxPath);
        Assert.Null(preview.ErrorMessage);
        Assert.Equal("Quarterly Cleanup", preview.Title);
        Assert.Single(preview.Sections);
        Assert.Contains("First paragraph inside Word document.", preview.Sections[0].Body);
    }

    [Theory]
    [InlineData(".docx")]
    [InlineData(".epub")]
    public void ZipBombsAreRejected(string ext)
    {
        var path = Path.Combine(_tempDir, "bomb" + ext);
        using (var zip = System.IO.Compression.ZipFile.Open(path, System.IO.Compression.ZipArchiveMode.Create))
        {
            using var s = zip.CreateEntry("a.xhtml").Open();
            var block = new byte[1024 * 1024];
            for (int i = 0; i < 101; i++)
                s.Write(block);
        }

        var error = ext == ".epub" ? EpubParser.Parse(path).ErrorMessage : OfficeParser.Parse(path).ErrorMessage;
        Assert.Equal("Too large to preview.", error);
    }

    [Fact]
    public void EpubWithManyUnclosedHeadingsDoesNotHang()
    {
        var path = Path.Combine(_tempDir, "slow.epub");
        using (var zip = System.IO.Compression.ZipFile.Open(path, System.IO.Compression.ZipArchiveMode.Create))
        using (var w = new StreamWriter(zip.CreateEntry("a.xhtml").Open()))
            w.Write(string.Concat(Enumerable.Repeat("<h1>", 200_000)));

        var clock = System.Diagnostics.Stopwatch.StartNew();
        EpubParser.Parse(path);
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(10));
    }

    [Fact]
    public void OfficeParser_ParsesXlsxSheetsWithoutOfficeInstalled()
    {
        var xlsxPath = Path.Combine(_tempDir, "budget.xlsx");
        using (var wb = SpreadsheetDocument.Create(xlsxPath, SpreadsheetDocumentType.Workbook))
        {
            var wbPart = wb.AddWorkbookPart();
            wbPart.Workbook = new Workbook();
            var wsPart = wbPart.AddNewPart<WorksheetPart>();
            var sheetData = new SheetData(
                new Row(
                    new Cell { DataType = CellValues.InlineString, InlineString = new InlineString(new DocumentFormat.OpenXml.Spreadsheet.Text("Item")) },
                    new Cell { DataType = CellValues.InlineString, InlineString = new InlineString(new DocumentFormat.OpenXml.Spreadsheet.Text("SizeMB")) }),
                new Row(
                    new Cell { DataType = CellValues.InlineString, InlineString = new InlineString(new DocumentFormat.OpenXml.Spreadsheet.Text("Logs")) },
                    new Cell { DataType = CellValues.Number, CellValue = new CellValue("420") }));

            wsPart.Worksheet = new Worksheet(sheetData);
            var sheets = wbPart.Workbook.AppendChild(new Sheets());
            sheets.Append(new Sheet
            {
                Id = wbPart.GetIdOfPart(wsPart),
                SheetId = 1,
                Name = "Cleanup"
            });
        }

        var preview = OfficeParser.Parse(xlsxPath);
        Assert.Null(preview.ErrorMessage);
        Assert.Single(preview.Sections);
        Assert.Equal("Sheet: Cleanup", preview.Sections[0].Heading);
        Assert.Contains("Logs", preview.Sections[0].Body);
        Assert.Contains("420", preview.Sections[0].Body);
    }
}
