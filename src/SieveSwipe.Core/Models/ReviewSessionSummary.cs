using SieveSwipe.Core.Services;

namespace SieveSwipe.Core.Models;

public sealed record FileDeletionFailure(string FilePath, string FileName, string Reason);

public sealed class ReviewSessionSummary
{
    public required string RootFolderPath { get; init; }
    public required int TotalScanned { get; init; }
    public required int KeptCount { get; init; }
    public required int DeletedCount { get; init; }
    public required int SkippedCount { get; init; }
    public required int UnmarkedCount { get; init; }
    public required int UnsortedRemainingCount { get; init; }
    public required long BytesReclaimed { get; init; }
    public required IReadOnlyList<FileDeletionFailure> Failures { get; init; }

    public string FormattedBytesReclaimed => Formatters.FormatBytes(BytesReclaimed);
    public bool HasFailures => Failures.Count > 0;
}
