using SieveSwipe.Core.Services;

namespace SieveSwipe.Core.Models;

public sealed class FileItem
{
    public required string FullPath { get; init; }
    public required string RelativePath { get; init; }
    public required string FileName { get; init; }
    public required string DirectoryPath { get; init; }
    public required string Extension { get; init; }
    public required long SizeBytes { get; init; }
    public required DateTimeOffset ModifiedAt { get; init; }
    public required DateTimeOffset CreatedAt { get; init; }
    public required FileAttributes Attributes { get; init; }
    public required FileCategory Category { get; init; }
    public required string TypeLabel { get; init; }

    public string FormattedSize => Formatters.FormatBytes(SizeBytes);
    public string FormattedModifiedDate => ModifiedAt.LocalDateTime.ToString("yyyy-MM-dd HH:mm");
    public string ExtensionBadge => string.IsNullOrWhiteSpace(Extension) ? "FILE" : Extension.TrimStart('.').ToUpperInvariant();
}
