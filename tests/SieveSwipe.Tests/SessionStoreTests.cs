using SieveSwipe.Core.Models;
using SieveSwipe.Core.Services;
using Xunit;

namespace SieveSwipe.Tests;

public sealed class SessionStoreTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("sieveswipe-test-").FullName;
    private string StoreFile => Path.Combine(_folder, "store", "sessions.json");

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private async Task<DeckSessionController> OpenAsync() =>
        new(_folder, await new FolderScannerService().ScanAsync(_folder, false)) { IncludeSubfolders = true };

    private void WriteFile(string name, string text = "x") => File.WriteAllText(Path.Combine(_folder, name), text);

    [Fact]
    public async Task SavedSelections_ComeBack_ExceptForFilesThatChanged()
    {
        foreach (var name in new[] { "a.txt", "b.txt", "c.txt", "d.txt", "e.txt" })
            WriteFile(name);
        var store = new SessionStore(StoreFile);
        var deck = await OpenAsync();
        deck.ApplyDecision(SwipeDecision.Delete);
        deck.ApplyDecision(SwipeDecision.Delete);
        deck.ApplyDecision(SwipeDecision.Keep);
        deck.ApplyDecision(SwipeDecision.Skip);
        Assert.True(deck.HasUnsavedChanges);
        store.Save(deck);
        Assert.False(deck.HasUnsavedChanges);

        WriteFile("b.txt", "something new"); // must not stay marked for deletion
        File.Delete(Path.Combine(_folder, "c.txt"));

        var saved = new SessionStore(StoreFile).Find(_folder + Path.DirectorySeparatorChar)!;
        Assert.True(saved.IncludeSubfolders);
        var reopened = await OpenAsync();
        reopened.Restore(saved.Decisions);

        Assert.Equal("a.txt", Assert.Single(reopened.MarkedForDeleteItems).FileName);
        Assert.Equal("d.txt", Assert.Single(reopened.SkippedItems).FileName);
        Assert.Empty(reopened.KeptItems);
        Assert.Equal("b.txt", reopened.CurrentItem!.FileName);
        Assert.False(reopened.HasUnsavedChanges);
        Assert.Equal("d.txt", reopened.Undo()!.Item.FileName);
    }

    [Fact]
    public async Task ClearAndRemove_StartOver()
    {
        WriteFile("a.txt");
        var store = new SessionStore(StoreFile);
        var deck = await OpenAsync();
        deck.ApplyDecision(SwipeDecision.Delete);
        store.Save(deck);

        deck.ClearDecisions();
        store.Remove(_folder);

        Assert.Equal(0, deck.ProcessedCount);
        Assert.Empty(deck.MarkedForDeleteItems);
        Assert.Equal("a.txt", deck.CurrentItem!.FileName);
        Assert.False(deck.CanUndo);
        Assert.Empty(store.List());
    }

    [Fact]
    public void BrokenFile_IsTreatedAsEmpty()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(StoreFile)!);
        File.WriteAllText(StoreFile, "{ broken");
        Assert.Empty(new SessionStore(StoreFile).List());
    }
}
