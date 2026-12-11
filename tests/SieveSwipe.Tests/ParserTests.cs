using System.IO.Compression;
using System.Text;
using SieveSwipe.Core.Services.Parsers;
using Xunit;

namespace SieveSwipe.Tests;

public sealed class ParserTests : IDisposable
{
    private readonly string _tempDir;

    public ParserTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"openclean_parsers_{Guid.NewGuid():N}");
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
    public void ArchiveParser_ParsesZipContentsAndSizes()
    {
        var zipPath = Path.Combine(_tempDir, "bundle.zip");
        using (var fs = File.Create(zipPath))
        using (var archive = new ZipArchive(fs, ZipArchiveMode.Create))
        {
            var e1 = archive.CreateEntry("folder/hello.txt");
            using (var w = new StreamWriter(e1.Open()))
                w.Write("Hello World 12345");
        }

        var result = ArchiveParser.Parse(zipPath);
        Assert.Equal(1, result.TotalFileCount);
        Assert.Equal(17, result.TotalUncompressedBytes);
        Assert.Contains(result.Entries, e => e.EntryPath == "folder/hello.txt");
    }

    [Fact]
    public void MeshParser_ParsesAsciiStlAndObj()
    {
        var stlPath = Path.Combine(_tempDir, "tri.stl");
        File.WriteAllText(stlPath, """
            solid tri
              facet normal 0 0 1
                outer loop
                  vertex 0 0 0
                  vertex 10 0 0
                  vertex 0 5 0
                endloop
              endfacet
            endsolid tri
            """);

        var stl = MeshParser.ParseMesh(stlPath);
        Assert.Equal(1, stl.TriangleCount);
        Assert.Equal(10f, stl.SizeX);
        Assert.Equal(5f, stl.SizeY);

        var objPath = Path.Combine(_tempDir, "quad.obj");
        File.WriteAllText(objPath, """
            v 0 0 0
            v 2 0 0
            v 2 3 0
            v 0 3 0
            f 1 2 3 4
            """);

        var obj = MeshParser.ParseMesh(objPath);
        Assert.Equal(4, obj.VertexCount);
        Assert.Equal(2, obj.TriangleCount);
        Assert.Equal(2f, obj.SizeX);
        Assert.Equal(3f, obj.SizeY);
    }

    [Fact]
    public void EpubParser_ExtractsMetadataAndChapterText()
    {
        var epubPath = Path.Combine(_tempDir, "book.epub");
        using (var fs = File.Create(epubPath))
        using (var archive = new ZipArchive(fs, ZipArchiveMode.Create))
        {
            WriteZipEntry(archive, "META-INF/container.xml", """
                <?xml version="1.0"?>
                <container version="1.0" xmlns="urn:oasis:names:tc:opendocument:xmlns:container">
                  <rootfiles>
                    <rootfile full-path="OEBPS/content.opf" media-type="application/oebps-package+xml"/>
                  </rootfiles>
                </container>
                """);

            WriteZipEntry(archive, "OEBPS/content.opf", """
                <?xml version="1.0" encoding="utf-8"?>
                <package xmlns="http://www.idpf.org/2007/opf" version="3.0">
                  <metadata xmlns:dc="http://purl.org/dc/elements/1.1/">
                    <dc:title>Sample Book</dc:title>
                    <dc:creator>Ada Lovelace</dc:creator>
                  </metadata>
                  <manifest>
                    <item id="ch1" href="ch1.xhtml" media-type="application/xhtml+xml"/>
                  </manifest>
                  <spine>
                    <itemref idref="ch1"/>
                  </spine>
                </package>
                """);

            WriteZipEntry(archive, "OEBPS/ch1.xhtml", """
                <html xmlns="http://www.w3.org/1999/xhtml">
                  <body><h1>Chapter One</h1><p>Notes on the Analytical Engine.</p></body>
                </html>
                """);
        }

        var epub = EpubParser.Parse(epubPath);
        Assert.Equal("Sample Book", epub.Title);
        Assert.Equal("Ada Lovelace", epub.Author);
        Assert.Single(epub.Chapters);
        Assert.Equal("Chapter One", epub.Chapters[0].Title);
        Assert.Contains("Analytical Engine", epub.Chapters[0].Excerpt);
    }

    [Fact]
    public void TextAndMarkupParser_LimitsLinesAndFormatsJson()
    {
        var txtPath = Path.Combine(_tempDir, "long.txt");
        File.WriteAllLines(txtPath, Enumerable.Range(1, 150).Select(i => $"line {i}"));

        var txtPreview = TextAndMarkupParser.ReadPreview(txtPath, ".txt", 100);
        Assert.Equal(100, txtPreview.DisplayedLines);
        Assert.True(txtPreview.IsTruncated);
        Assert.False(txtPreview.IsBinary);

        var jsonPath = Path.Combine(_tempDir, "data.json");
        File.WriteAllText(jsonPath, """{"name":"SieveSwipe","offline":true}""");
        var jsonPreview = TextAndMarkupParser.ReadPreview(jsonPath, ".json");
        Assert.Contains("\n", jsonPreview.Content);
        Assert.Contains("\"name\": \"SieveSwipe\"", jsonPreview.Content);
    }

    private static void WriteZipEntry(ZipArchive archive, string path, string contents)
    {
        var entry = archive.CreateEntry(path);
        using var writer = new StreamWriter(entry.Open(), Encoding.UTF8);
        writer.Write(contents);
    }
}
