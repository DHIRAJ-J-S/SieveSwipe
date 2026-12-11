using SieveSwipe.Core.Models;
using SieveSwipe.Core.Services;
using Xunit;

namespace SieveSwipe.Tests;

public sealed class FileCategoryClassifierTests
{
    [Theory]
    [InlineData(".jpg", FileCategory.Image)]
    [InlineData(".PNG", FileCategory.Image)]
    [InlineData(".svg", FileCategory.Svg)]
    [InlineData(".heic", FileCategory.RawOrModernImage)]
    [InlineData(".dng", FileCategory.RawOrModernImage)]
    [InlineData(".mp4", FileCategory.Video)]
    [InlineData(".mp3", FileCategory.Audio)]
    [InlineData(".pdf", FileCategory.Pdf)]
    [InlineData(".md", FileCategory.Markdown)]
    [InlineData(".json", FileCategory.MarkupConfig)]
    [InlineData(".yaml", FileCategory.MarkupConfig)]
    [InlineData(".html", FileCategory.MarkupConfig)]
    [InlineData(".cs", FileCategory.TextCode)]
    [InlineData(".rtf", FileCategory.Rtf)]
    [InlineData(".epub", FileCategory.Epub)]
    [InlineData(".docx", FileCategory.OfficeDocument)]
    [InlineData(".pptx", FileCategory.OfficeDocument)]
    [InlineData(".xlsx", FileCategory.OfficeDocument)]
    [InlineData(".7z", FileCategory.Archive)]
    [InlineData(".zip", FileCategory.Archive)]
    [InlineData(".exe", FileCategory.Executable)]
    [InlineData(".stl", FileCategory.Mesh3D)]
    [InlineData(".obj", FileCategory.Mesh3D)]
    [InlineData(".step", FileCategory.CadStep)]
    [InlineData(".unknownbin", FileCategory.OtherFallback)]
    public void Classify_MapsExpectedCategories(string ext, FileCategory expected)
    {
        var (actual, _) = FileCategoryClassifier.Classify(ext);
        Assert.Equal(expected, actual);
    }
}
