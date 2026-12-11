using SieveSwipe.Core.Models;

namespace SieveSwipe.Core.Services;

public sealed record ExtensionCountInfo(string Extension, int RemainingCount, int TotalCount);

public sealed class DeckSessionController
{
    private readonly List<FileItem> _allItems;
    // Paths come straight from the scan; on Linux A.txt and a.txt are different files.
    private readonly Dictionary<string, SwipeDecision> _decisions = new(StringComparer.Ordinal);
    private readonly Stack<DeckActionRecord> _history = new();
    private readonly List<FileItem> _kept = new();
    private readonly List<FileItem> _markedForDelete = new();
    private readonly List<FileItem> _skipped = new();
    // Skipped once, so shown again at the end of the deck. A second skip is final.
    private readonly List<FileItem> _comingBack = new();
    private readonly HashSet<string> _selectedExtensions = new(StringComparer.OrdinalIgnoreCase);
    private List<FileItem> _remainingQueue = new();

    public DeckSessionController(
        string rootFolderPath,
        IEnumerable<FileItem> items,
        DeckSortOrder initialSort = DeckSortOrder.NameAndDateDefault,
        DeckFilterKind initialFilter = DeckFilterKind.All)
    {
        RootFolderPath = rootFolderPath;
        _allItems = items.ToList();
        SortOrder = initialSort;
        FilterKind = initialFilter;
        RebuildRemainingQueue();
    }

    public string RootFolderPath { get; }
    public bool IncludeSubfolders { get; init; }

    /// <summary>The sorting has changed since it was last saved, reopened or cleared.</summary>
    public bool HasUnsavedChanges { get; set; }
    public DeckSortOrder SortOrder { get; private set; }
    public DeckFilterKind FilterKind { get; private set; }
    public IReadOnlySet<string> SelectedExtensions => _selectedExtensions;

    public int TotalScannedCount => _allItems.Count;
    public int ProcessedCount => _decisions.Count - _comingBack.Count;
    /// <summary>Like <see cref="ProcessedCount"/>, but counts skipped files that will be shown again.</summary>
    public int DecidedCount => _decisions.Count;
    public int RemainingCount => _remainingQueue.Count;
    public bool IsEverythingSorted => ProcessedCount == _allItems.Count;
    public int ActiveDeckTotalCount => ProcessedCount + RemainingCount;
    public bool IsCompleted => _remainingQueue.Count == 0;
    public bool CanUndo => _history.Count > 0;

    public FileItem? CurrentItem => _remainingQueue.Count > 0 ? _remainingQueue[0] : null;

    public IReadOnlyList<FileItem> KeptItems => _kept;
    public IReadOnlyList<FileItem> MarkedForDeleteItems => _markedForDelete;
    public IReadOnlyList<FileItem> SkippedItems => _skipped;

    public int KeptCount => _kept.Count;
    public int DeleteCount => _markedForDelete.Count;
    public int SkippedCount => _skipped.Count;

    public long KeptBytes => _kept.Sum(x => x.SizeBytes);
    public long EstimatedDeleteBytes => _markedForDelete.Sum(x => x.SizeBytes);
    public long SkippedBytes => _skipped.Sum(x => x.SizeBytes);

    public double ProgressFraction =>
        ActiveDeckTotalCount == 0 ? 1.0 : (double)ProcessedCount / ActiveDeckTotalCount;

    public void SetSortAndFilter(DeckSortOrder sortOrder, DeckFilterKind filterKind)
    {
        SortOrder = sortOrder;
        FilterKind = filterKind;
        RebuildRemainingQueue();
    }

    public void SetExtensionFilter(IEnumerable<string> extensions)
    {
        _selectedExtensions.Clear();
        foreach (var ext in extensions)
        {
            _selectedExtensions.Add(NormalizeExtension(ext));
        }
        RebuildRemainingQueue();
    }

    public void ClearExtensionFilter()
    {
        if (_selectedExtensions.Count == 0)
            return;

        _selectedExtensions.Clear();
        RebuildRemainingQueue();
    }

    public int CountMatchingFilter(DeckFilterKind filterKind) =>
        _allItems.Count(item => IsInDeck(item) && DeckQueueOrdering.MatchesFilter(item, filterKind));

    public int CountAllUndecided() =>
        _allItems.Count(item => !_decisions.ContainsKey(item.FullPath));

    /// <summary>
    /// Returns all distinct extensions present in the scanned folder along with remaining undecided counts
    /// (scoped to the active category filter if desired, or across all files).
    /// </summary>
    public IReadOnlyList<ExtensionCountInfo> GetAvailableExtensions(bool scopeToCategoryFilter = false)
    {
        var groups = _allItems
            .Where(item => !scopeToCategoryFilter || DeckQueueOrdering.MatchesFilter(item, FilterKind))
            .GroupBy(item => NormalizeExtension(item.Extension), StringComparer.OrdinalIgnoreCase)
            .Select(g => new ExtensionCountInfo(
                g.Key,
                g.Count(IsInDeck),
                g.Count()))
            .Where(info => info.RemainingCount > 0 || _selectedExtensions.Contains(info.Extension))
            .OrderByDescending(info => info.RemainingCount)
            .ThenBy(info => info.Extension, StringComparer.OrdinalIgnoreCase)
            .ToList();

        return groups;
    }

    /// <summary>
    /// Returns up to <paramref name="count"/> upcoming items after the current card (for stacked card UI and background preloading).
    /// </summary>
    public IReadOnlyList<FileItem> GetUpcomingItems(int count)
    {
        if (count <= 0 || _remainingQueue.Count <= 1)
            return Array.Empty<FileItem>();

        var available = Math.Min(count, _remainingQueue.Count - 1);
        return _remainingQueue.GetRange(1, available);
    }

    /// <summary>
    /// Returns recent undoable items + current + next <paramref name="forward"/> items for preview caching.
    /// </summary>
    public IReadOnlyList<FileItem> GetCacheWindowItems(int back = 2, int forward = 3)
    {
        var window = new List<FileItem>();

        if (back > 0 && _history.Count > 0)
        {
            foreach (var rec in _history.Take(back))
                window.Add(rec.Item);
        }

        int forwardTake = Math.Min(1 + Math.Max(0, forward), _remainingQueue.Count);
        for (int i = 0; i < forwardTake; i++)
            window.Add(_remainingQueue[i]);

        return window;
    }

    public DeckActionRecord? ApplyDecision(SwipeDecision decision)
    {
        if (CurrentItem is not { } item)
            return null;

        _remainingQueue.RemoveAt(0);
        bool seenBefore = _comingBack.Remove(item);
        if (seenBefore)
            RemoveFromBucket(item, SwipeDecision.Skip);
        _decisions[item.FullPath] = decision;
        AddToBucket(item, decision);

        // The last card left would come straight back, so skipping it is final.
        if (decision == SwipeDecision.Skip && !seenBefore && _remainingQueue.Count > 0)
        {
            _comingBack.Add(item);
            _remainingQueue.Add(item);
        }

        var record = new DeckActionRecord(item, decision, ProcessedCount - 1);
        _history.Push(record);
        HasUnsavedChanges = true;
        return record;
    }

    public DeckActionRecord? Undo()
    {
        if (_history.Count == 0)
            return null;

        var record = _history.Pop();
        HasUnsavedChanges = true;
        // The review screen may have moved the file since, so use its current decision, not the recorded one.
        if (_decisions.Remove(record.Item.FullPath, out var current))
            RemoveFromBucket(record.Item, current);

        _comingBack.Remove(record.Item);
        _remainingQueue.Remove(record.Item);
        _remainingQueue.Insert(0, record.Item);

        // An older action on the same file is its first skip: go back to that.
        if (_history.Any(r => r.Item == record.Item))
        {
            _decisions[record.Item.FullPath] = SwipeDecision.Skip;
            AddToBucket(record.Item, SwipeDecision.Skip);
            _comingBack.Insert(0, record.Item);
        }

        return record;
    }

    /// <summary>
    /// Moves an already-categorized file directly between Keep, Skip, and Delete from the Review Manager.
    /// </summary>
    public bool MoveItemDecision(FileItem item, SwipeDecision targetDecision)
    {
        if (!_decisions.TryGetValue(item.FullPath, out var previousDecision))
            return false;

        if (previousDecision == targetDecision)
            return true;

        if (_comingBack.Remove(item))
            _remainingQueue.Remove(item);
        RemoveFromBucket(item, previousDecision);
        _decisions[item.FullPath] = targetDecision;
        AddToBucket(item, targetDecision);
        HasUnsavedChanges = true;
        return true;
    }

    /// <summary>Every decision so far, oldest first.</summary>
    public List<SavedDecision> GetDecisions() => _history.Reverse().DistinctBy(r => r.Item)
        .Select(r => new SavedDecision(r.Item.FullPath, _decisions[r.Item.FullPath], r.Item.SizeBytes, r.Item.ModifiedAt, _comingBack.Contains(r.Item)))
        .ToList();

    /// <summary>Applies saved decisions. Files that changed since then have to be sorted again.</summary>
    public void Restore(IEnumerable<SavedDecision> saved)
    {
        var files = _allItems.ToDictionary(f => f.FullPath, StringComparer.Ordinal);
        foreach (var old in saved)
        {
            if (!files.TryGetValue(old.Path, out var item) || item.SizeBytes != old.SizeBytes || item.ModifiedAt != old.ModifiedAt
                || !_decisions.TryAdd(item.FullPath, old.Decision))
                continue;
            AddToBucket(item, old.Decision);
            if (old.ComesBack)
                _comingBack.Add(item);
            _history.Push(new DeckActionRecord(item, old.Decision, ProcessedCount - 1));
        }
        RebuildRemainingQueue();
        HasUnsavedChanges = false;
    }

    public void ClearDecisions()
    {
        _decisions.Clear();
        _history.Clear();
        _kept.Clear();
        _markedForDelete.Clear();
        _skipped.Clear();
        _comingBack.Clear();
        RebuildRemainingQueue();
        HasUnsavedChanges = false;
    }

    private void RebuildRemainingQueue()
    {
        bool Matches(FileItem item) =>
            DeckQueueOrdering.MatchesFilter(item, FilterKind)
            && (_selectedExtensions.Count == 0 || _selectedExtensions.Contains(NormalizeExtension(item.Extension)));

        var undecided = _allItems.Where(item => !_decisions.ContainsKey(item.FullPath)).Where(Matches);
        _remainingQueue = [.. DeckQueueOrdering.ApplySort(undecided, SortOrder), .. _comingBack.Where(Matches)];
    }

    private bool IsInDeck(FileItem item) => !_decisions.ContainsKey(item.FullPath) || _comingBack.Contains(item);

    public static string NormalizeExtension(string? ext) =>
        string.IsNullOrWhiteSpace(ext) ? "(no extension)" : ext.Trim().ToLowerInvariant();

    private void AddToBucket(FileItem item, SwipeDecision decision)
    {
        switch (decision)
        {
            case SwipeDecision.Keep:
                _kept.Add(item);
                break;
            case SwipeDecision.Delete:
                _markedForDelete.Add(item);
                break;
            case SwipeDecision.Skip:
                _skipped.Add(item);
                break;
        }
    }

    private void RemoveFromBucket(FileItem item, SwipeDecision decision)
    {
        var list = decision switch
        {
            SwipeDecision.Keep => _kept,
            SwipeDecision.Delete => _markedForDelete,
            SwipeDecision.Skip => _skipped,
            _ => null
        };

        if (list is null)
            return;

        int idx = list.FindLastIndex(x => string.Equals(x.FullPath, item.FullPath, StringComparison.Ordinal));
        if (idx >= 0)
            list.RemoveAt(idx);
    }
}
