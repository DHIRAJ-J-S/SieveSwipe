using SieveSwipe.Core.Services;

namespace SieveSwipe.Core.Models;

public sealed record ArchiveEntryInfo(
    string EntryPath,
    bool IsDirectory,
    long UncompressedSize,
    long CompressedSize)
{
    public string FormattedSize => IsDirectory ? "Folder" : Formatters.FormatBytes(UncompressedSize);
}

public sealed class ArchivePreviewData
{
    public required string FormatName { get; init; }
    public required int TotalFileCount { get; init; }
    public required int TotalDirectoryCount { get; init; }
    public required long TotalUncompressedBytes { get; init; }
    public required long TotalCompressedBytes { get; init; }
    public required IReadOnlyList<ArchiveEntryInfo> Entries { get; init; }
    public bool IsTruncated { get; init; }

    public string FormattedTotalUncompressed => Formatters.FormatBytes(TotalUncompressedBytes);
    public string FormattedTotalCompressed => Formatters.FormatBytes(TotalCompressedBytes);
}

public sealed record OfficeSectionSnippet(string Heading, string Body);

public sealed class OfficePreviewData
{
    public required string DocumentKind { get; init; }
    public string? Title { get; init; }
    public string? Author { get; init; }
    public required string StatsSummary { get; init; }
    public required IReadOnlyList<OfficeSectionSnippet> Sections { get; init; }
    public string? ErrorMessage { get; init; }
}

public sealed record EpubChapterSnippet(string Title, string Excerpt);

public sealed class EpubPreviewData
{
    public string? Title { get; init; }
    public string? Author { get; init; }
    public required int ChapterCount { get; init; }
    public required IReadOnlyList<EpubChapterSnippet> Chapters { get; init; }
    public string? ErrorMessage { get; init; }
}

public sealed class ExecutableMetadata
{
    public required string Architecture { get; init; }
    public string? ProductName { get; init; }
    public string? FileDescription { get; init; }
    public string? FileVersion { get; init; }
    public string? ProductVersion { get; init; }
    public string? CompanyName { get; init; }
    public string? Copyright { get; init; }
    public bool IsDotNetAssembly { get; init; }
}

public readonly record struct Triangle3D(
    float X1, float Y1, float Z1,
    float X2, float Y2, float Z2,
    float X3, float Y3, float Z3,
    float NX, float NY, float NZ);

public sealed class MeshPreviewData
{
    public required string FormatName { get; init; }
    public required int TriangleCount { get; init; }
    public required int VertexCount { get; init; }
    public required float SizeX { get; init; }
    public required float SizeY { get; init; }
    public required float SizeZ { get; init; }
    public required IReadOnlyList<Triangle3D> SampledTriangles { get; init; }
    public string? ErrorMessage { get; init; }

    public string BoundingBoxSummary => $"{SizeX:0.##} × {SizeY:0.##} × {SizeZ:0.##}";
}

public sealed class StepPreviewData
{
    public string? Schema { get; init; }
    public string? Description { get; init; }
    public string? OriginatingSystem { get; init; }
    public string? Author { get; init; }
    public int EntityCount { get; init; }
}
