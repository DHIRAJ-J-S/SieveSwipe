using SieveSwipe.Core.Models;
using SieveSwipe.Core.Services;
using Xunit;

namespace SieveSwipe.Tests;

public sealed class DeckSessionControllerTests
{
    private static FileItem MakeItem(string name, string ext, long size, FileCategory category) => new()
    {
        FullPath = $@"C:\test\{name}",
        RelativePath = name,
        FileName = name,
        DirectoryPath = @"C:\test",
        Extension = ext,
        SizeBytes = size,
        ModifiedAt = DateTimeOffset.UtcNow,
        CreatedAt = DateTimeOffset.UtcNow,
        Attributes = FileAttributes.Normal,
        Category = category,
        TypeLabel = ext
    };

    private static List<FileItem> MakeItems(int count) =>
        Enumerable.Range(1, count)
            .Select(i => MakeItem($"file{i}.txt", ".txt", i * 100L, FileCategory.TextCode))
            .ToList();

    [Fact]
    public void PathsDifferingOnlyInCase_AreSeparateFiles()
    {
        var deck = new DeckSessionController(@"C:\test",
        [
            MakeItem("A.txt", ".txt", 1, FileCategory.TextCode),
            MakeItem("a.txt", ".txt", 2, FileCategory.TextCode)
        ]);
        var first = deck.CurrentItem!;
        deck.ApplyDecision(SwipeDecision.Delete);
        var second = deck.CurrentItem!;
        deck.ApplyDecision(SwipeDecision.Keep);

        Assert.True(deck.IsEverythingSorted);
        deck.Undo();

        Assert.Equal(second, deck.CurrentItem);
        Assert.Equal(first, Assert.Single(deck.MarkedForDeleteItems));
    }

    [Fact]
    public void SkippedFile_ComesBackOnceAtTheEnd()
    {
        var items = MakeItems(3);
        var deck = new DeckSessionController(@"C:\test", items);
        deck.ApplyDecision(SwipeDecision.Skip);
        deck.SetSortAndFilter(DeckSortOrder.SizeSmallestFirst, DeckFilterKind.All);
        Assert.Equal(items[1], deck.CurrentItem);
        Assert.Equal(3, deck.ActiveDeckTotalCount);

        // A saved session still brings it back.
        var reopened = new DeckSessionController(@"C:\test", items);
        reopened.Restore(deck.GetDecisions());
        Assert.Equal([items[2], items[0]], reopened.GetUpcomingItems(5));

        deck.ApplyDecision(SwipeDecision.Keep);
        deck.ApplyDecision(SwipeDecision.Skip);
        Assert.Equal(items[0], deck.CurrentItem);
        Assert.False(deck.IsEverythingSorted);

        deck.ApplyDecision(SwipeDecision.Skip);
        Assert.Equal(items[2], deck.CurrentItem);
        deck.ApplyDecision(SwipeDecision.Delete);
        Assert.True(deck.IsEverythingSorted);
        Assert.Equal(items[0], Assert.Single(deck.SkippedItems));
        Assert.Equal(3, deck.GetDecisions().Count);

        // Undoing the second look goes back to the first skip, not to unsorted.
        deck.Undo();
        Assert.Equal(items[2], deck.CurrentItem);
        Assert.Equal([items[0], items[2]], deck.SkippedItems);
        Assert.Empty(deck.MarkedForDeleteItems);

        // Deciding in review takes it out of the deck.
        deck.MoveItemDecision(items[2], SwipeDecision.Keep);
        Assert.True(deck.IsEverythingSorted);
    }

    [Fact]
    public void Undo_AfterReviewMove_RemovesFileFromItsCurrentBucket()
    {
        var deck = new DeckSessionController(@"C:\test", MakeItems(2));
        var item = deck.CurrentItem!;
        deck.ApplyDecision(SwipeDecision.Keep);
        deck.MoveItemDecision(item, SwipeDecision.Delete);

        deck.Undo();

        Assert.Empty(deck.MarkedForDeleteItems);
        Assert.Equal(item, deck.CurrentItem);
    }

    [Fact]
    public void ExtensionFilterExhausted_IsNotEverythingSorted()
    {
        var items = MakeItems(1);
        items.Add(MakeItem("a.png", ".png", 1, FileCategory.Image));
        var deck = new DeckSessionController(@"C:\test", items);
        deck.SetExtensionFilter([".png"]);
        deck.ApplyDecision(SwipeDecision.Keep);

        Assert.True(deck.IsCompleted);
        Assert.False(deck.IsEverythingSorted);
    }

    [Fact]
    public void ApplyDecisionAndUndo_MaintainsCountsAndRestoresCurrentCard()
    {
        var items = MakeItems(4);
        var deck = new DeckSessionController(@"C:\test", items);

        Assert.Equal("file1.txt", deck.CurrentItem?.FileName);
        Assert.False(deck.CanUndo);

        deck.ApplyDecision(SwipeDecision.Keep);
        deck.ApplyDecision(SwipeDecision.Delete);
        deck.ApplyDecision(SwipeDecision.Skip);

        Assert.Equal(1, deck.KeptCount);
        Assert.Equal(1, deck.DeleteCount);
        Assert.Equal(1, deck.SkippedCount);
        Assert.Equal(200L, deck.EstimatedDeleteBytes);
        Assert.Equal("file4.txt", deck.CurrentItem?.FileName);
        Assert.True(deck.CanUndo);

        var undoneSkip = deck.Undo();
        Assert.Equal(SwipeDecision.Skip, undoneSkip?.Decision);
        Assert.Equal(0, deck.SkippedCount);
        Assert.Equal("file3.txt", deck.CurrentItem?.FileName);

        var undoneDel = deck.Undo();
        Assert.Equal(SwipeDecision.Delete, undoneDel?.Decision);
        Assert.Equal(0, deck.DeleteCount);
        Assert.Equal(0L, deck.EstimatedDeleteBytes);
        Assert.Equal("file2.txt", deck.CurrentItem?.FileName);

        deck.ApplyDecision(SwipeDecision.Keep);
        deck.ApplyDecision(SwipeDecision.Keep);
        deck.ApplyDecision(SwipeDecision.Delete);

        Assert.True(deck.IsCompleted);
        Assert.Null(deck.CurrentItem);
        Assert.Equal(3, deck.KeptCount);
        Assert.Equal(1, deck.DeleteCount);
    }

    [Fact]
    public void GetCacheWindowItems_ReturnsPreviousAndUpcomingItems()
    {
        var items = MakeItems(8);
        var deck = new DeckSessionController(@"C:\test", items);
        deck.ApplyDecision(SwipeDecision.Keep);
        deck.ApplyDecision(SwipeDecision.Keep);
        deck.ApplyDecision(SwipeDecision.Keep);

        var window = deck.GetCacheWindowItems(back: 2, forward: 3);
        Assert.Equal(
            new[] { "file3.txt", "file2.txt", "file4.txt", "file5.txt", "file6.txt", "file7.txt" },
            window.Select(x => x.FileName).ToArray());
    }

    [Fact]
    public void SetSortAndFilter_OrdersAndFiltersRemainingWithoutLosingDecisions()
    {
        var items = new List<FileItem>
        {
            MakeItem("photo.png", ".png", 500, FileCategory.Image),
            MakeItem("movie.mp4", ".mp4", 5000, FileCategory.Video),
            MakeItem("report.pdf", ".pdf", 1200, FileCategory.Pdf),
            MakeItem("thumb.jpg", ".jpg", 150, FileCategory.Image)
        };

        var deck = new DeckSessionController(@"C:\test", items, DeckSortOrder.SizeLargestFirst, DeckFilterKind.All);
        Assert.Equal("movie.mp4", deck.CurrentItem?.FileName);

        // Decide on movie.mp4, then switch to Images + Smallest first
        deck.ApplyDecision(SwipeDecision.Keep);
        deck.SetSortAndFilter(DeckSortOrder.SizeSmallestFirst, DeckFilterKind.Images);

        Assert.Equal(2, deck.RemainingCount);
        Assert.Equal("thumb.jpg", deck.CurrentItem?.FileName);
        Assert.Equal(1, deck.KeptCount);

        deck.ApplyDecision(SwipeDecision.Delete);
        Assert.Equal("photo.png", deck.CurrentItem?.FileName);

        // Switch back to All; report.pdf and photo.png remain
        deck.SetSortAndFilter(DeckSortOrder.SizeLargestFirst, DeckFilterKind.All);
        Assert.Equal("report.pdf", deck.CurrentItem?.FileName);
        Assert.Equal(2, deck.RemainingCount);
    }

    [Fact]
    public void MoveItemDecision_MovesBetweenKeepSkipAndDelete()
    {
        var items = MakeItems(3);
        var deck = new DeckSessionController(@"C:\test", items);
        deck.ApplyDecision(SwipeDecision.Delete); // file1 (100B)
        deck.ApplyDecision(SwipeDecision.Skip);   // file2 (200B)
        deck.ApplyDecision(SwipeDecision.Keep);   // file3 (300B)

        Assert.True(deck.MoveItemDecision(items[0], SwipeDecision.Keep));
        Assert.True(deck.MoveItemDecision(items[1], SwipeDecision.Delete));

        Assert.Equal(2, deck.KeptCount);
        Assert.Equal(400L, deck.KeptBytes);
        Assert.Equal(1, deck.DeleteCount);
        Assert.Equal(200L, deck.EstimatedDeleteBytes);
        Assert.Equal(0, deck.SkippedCount);
    }
}
