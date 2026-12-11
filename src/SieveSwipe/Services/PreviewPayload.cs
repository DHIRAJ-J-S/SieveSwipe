using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using SieveSwipe.Core.Models;

namespace SieveSwipe.Services;

public abstract class PreviewPayload : IDisposable
{
    public required string FilePath { get; init; }
    public virtual void Dispose() { }
}

public sealed class ImagePreviewPayload : PreviewPayload
{
    public required ImageSource Image { get; init; }
    public string? DimensionsHint { get; init; }
}

public sealed class SvgPreviewPayload : PreviewPayload
{
    public required string SvgMarkup { get; init; }
    public ImageSource? FallbackImage { get; init; }
}

public sealed class MediaPreviewPayload : PreviewPayload
{
    public required bool IsVideo { get; init; }
    public ImageSource? PosterThumbnail { get; init; }
}

public sealed class PdfPreviewPayload : PreviewPayload
{
    public required int TotalPageCount { get; init; }
    public required IReadOnlyList<BitmapImage> RenderedPages { get; init; }
    public string? ErrorMessage { get; init; }
}

public sealed class TextCodePreviewPayload : PreviewPayload
{
    public required string Content { get; init; }
    public required int DisplayedLines { get; init; }
    public required bool IsTruncated { get; init; }
    public required bool IsBinary { get; init; }
    public required string Extension { get; init; }
    public bool IsMarkdown { get; init; }
    public bool IsHtml { get; init; }
}

public sealed class RtfPreviewPayload : PreviewPayload
{
    public required byte[] RtfBytes { get; init; }
}

public sealed class OfficePreviewPayload : PreviewPayload
{
    public required OfficePreviewData Data { get; init; }
    public ImageSource? ShellThumbnail { get; init; }
}

public sealed class ArchivePreviewPayload : PreviewPayload
{
    public required ArchivePreviewData Data { get; init; }
    public string? ErrorMessage { get; init; }
}

public sealed class EpubPreviewPayload : PreviewPayload
{
    public required EpubPreviewData Data { get; init; }
}

public sealed class ExecutablePreviewPayload : PreviewPayload
{
    public required ExecutableMetadata Metadata { get; init; }
    public ImageSource? ShellIcon { get; init; }
}

public sealed class Mesh3DPreviewPayload : PreviewPayload
{
    public required MeshPreviewData Data { get; init; }
    public WriteableBitmap? RenderedPreview { get; init; }
}

public sealed class CadStepPreviewPayload : PreviewPayload
{
    public required StepPreviewData Data { get; init; }
    public ImageSource? ShellThumbnail { get; init; }
}

public sealed class FallbackShellPreviewPayload : PreviewPayload
{
    public ImageSource? ShellThumbnail { get; init; }
    public required string SummaryMessage { get; init; }
}
