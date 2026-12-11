using SieveSwipe.Core.Models;

namespace SieveSwipe.Core.Services;

public enum DeckSortOrder
{
    NameAndDateDefault,
    SizeLargestFirst,
    SizeSmallestFirst,
    FormatAndExtension
}

public enum DeckFilterKind
{
    All,
    Images,
    Videos,
    Audio,
    Documents,
    Archives,
    CodeAndConfig,
    Other
}

public static class DeckQueueOrdering
{
    public static bool MatchesFilter(FileItem item, DeckFilterKind filter) => filter switch
    {
        DeckFilterKind.All => true,
        DeckFilterKind.Images => item.Category is FileCategory.Image or FileCategory.Svg or FileCategory.RawOrModernImage,
        DeckFilterKind.Videos => item.Category is FileCategory.Video,
        DeckFilterKind.Audio => item.Category is FileCategory.Audio,
        DeckFilterKind.Documents => item.Category is FileCategory.Pdf or FileCategory.OfficeDocument or FileCategory.Rtf or FileCategory.Epub or FileCategory.Markdown,
        DeckFilterKind.Archives => item.Category is FileCategory.Archive,
        DeckFilterKind.CodeAndConfig => item.Category is FileCategory.TextCode or FileCategory.MarkupConfig,
        DeckFilterKind.Other => item.Category is FileCategory.Executable or FileCategory.Mesh3D or FileCategory.CadStep or FileCategory.OtherFallback,
        _ => true
    };

    public static IEnumerable<FileItem> ApplySort(IEnumerable<FileItem> items, DeckSortOrder sortOrder) => sortOrder switch
    {
        DeckSortOrder.SizeLargestFirst => items
            .OrderByDescending(f => f.SizeBytes)
            .ThenBy(f => f.FileName, StringComparer.OrdinalIgnoreCase),

        DeckSortOrder.SizeSmallestFirst => items
            .OrderBy(f => f.SizeBytes)
            .ThenBy(f => f.FileName, StringComparer.OrdinalIgnoreCase),

        DeckSortOrder.FormatAndExtension => items
            .OrderBy(f => f.Category)
            .ThenBy(f => f.Extension, StringComparer.OrdinalIgnoreCase)
            .ThenBy(f => f.FileName, StringComparer.OrdinalIgnoreCase),

        // Name / Date Modified (Default): group by relative name/path then newest modified first on ties
        _ => items
            .OrderBy(f => f.FileName, StringComparer.OrdinalIgnoreCase)
            .ThenByDescending(f => f.ModifiedAt)
            .ThenBy(f => f.RelativePath, StringComparer.OrdinalIgnoreCase)
    };
}
