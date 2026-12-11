using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SieveSwipe.Core.Models;
using SieveSwipe.Core.Services;
using SieveSwipe.Services;

namespace SieveSwipe.ViewModels;

public enum ReviewTabKind
{
    Keep,
    Skip,
    Delete
}

public partial class CategorizedFileRow : ObservableObject
{
    private readonly Action _onSelectionChanged;

    public CategorizedFileRow(FileItem item, SwipeDecision currentDecision, Action onSelectionChanged)
    {
        Item = item;
        _currentDecision = currentDecision;
        _onSelectionChanged = onSelectionChanged;
    }

    public FileItem Item { get; }

    [ObservableProperty]
    private SwipeDecision _currentDecision;

    [ObservableProperty]
    private bool _isSelectedForDeletion = true;

    public bool IsInKeep => CurrentDecision == SwipeDecision.Keep;
    public bool IsInSkip => CurrentDecision == SwipeDecision.Skip;
    public bool IsInDelete => CurrentDecision == SwipeDecision.Delete;

    partial void OnCurrentDecisionChanged(SwipeDecision value)
    {
        OnPropertyChanged(nameof(IsInKeep));
        OnPropertyChanged(nameof(IsInSkip));
        OnPropertyChanged(nameof(IsInDelete));
    }

    partial void OnIsSelectedForDeletionChanged(bool value) => _onSelectionChanged();
}

public partial class ReviewViewModel : ObservableObject
{
    private readonly DeckSessionController _controller;
    private readonly RecycleBinService _recycleBinService;
    private readonly FilePreviewService _previewService;
    private readonly QuickLookService _quickLookService;
    private readonly DefaultAppLauncherService _defaultAppLauncher;
    private readonly Func<bool> _isDarkTheme;
    private readonly Action _releaseResourcesBeforeDelete;
    private readonly Action _onBackToSorting;
    private readonly Action<ReviewSessionSummary> _onDeletionCompleted;

    public ReviewViewModel(
        DeckSessionController controller,
        RecycleBinService recycleBinService,
        FilePreviewService previewService,
        QuickLookService quickLookService,
        DefaultAppLauncherService defaultAppLauncher,
        Func<bool> isDarkTheme,
        Action releaseResourcesBeforeDelete,
        Action onBackToSorting,
        Action<ReviewSessionSummary> onDeletionCompleted)
    {
        _controller = controller;
        _recycleBinService = recycleBinService;
        _previewService = previewService;
        _quickLookService = quickLookService;
        _defaultAppLauncher = defaultAppLauncher;
        _isDarkTheme = isDarkTheme;
        _releaseResourcesBeforeDelete = releaseResourcesBeforeDelete;
        _onBackToSorting = onBackToSorting;
        _onDeletionCompleted = onDeletionCompleted;

        KeepItems = new ObservableCollection<CategorizedFileRow>(
            controller.KeptItems.Select(f => new CategorizedFileRow(f, SwipeDecision.Keep, RecalculateTotals)));
        SkipItems = new ObservableCollection<CategorizedFileRow>(
            controller.SkippedItems.Select(f => new CategorizedFileRow(f, SwipeDecision.Skip, RecalculateTotals)));
        DeleteItems = new ObservableCollection<CategorizedFileRow>(
            controller.MarkedForDeleteItems.Select(f => new CategorizedFileRow(f, SwipeDecision.Delete, RecalculateTotals)));

        // Default to Delete tab if any files are marked for deletion, otherwise Keep or Skip
        ActiveTab = DeleteItems.Count > 0
            ? ReviewTabKind.Delete
            : (SkipItems.Count > 0 ? ReviewTabKind.Skip : ReviewTabKind.Keep);

        CanReturnToSorting = !controller.IsEverythingSorted || controller.CanUndo;
        IsQuickLookAvailable = _quickLookService.IsInstalled;
        RecalculateTotals();
    }

    public ObservableCollection<CategorizedFileRow> KeepItems { get; }
    public ObservableCollection<CategorizedFileRow> SkipItems { get; }
    public ObservableCollection<CategorizedFileRow> DeleteItems { get; }

    [ObservableProperty]
    private ReviewTabKind _activeTab;

    [ObservableProperty]
    private int _keepCount;

    [ObservableProperty]
    private int _skipCount;

    [ObservableProperty]
    private int _deleteCount;

    [ObservableProperty]
    private string _keepTotalSize = "0 B";

    [ObservableProperty]
    private string _skipTotalSize = "0 B";

    [ObservableProperty]
    private string _deleteTotalSize = "0 B";

    [ObservableProperty]
    private int _selectedDeleteCount;

    [ObservableProperty]
    private string _formattedSpaceToFree = "0 B";

    [ObservableProperty]
    private bool _hasDeleteCandidates;

    [ObservableProperty]
    private bool _canReturnToSorting;

    [ObservableProperty]
    private bool _isDeleting;

    [ObservableProperty]
    private bool _isQuickLookAvailable;

    [ObservableProperty]
    private string _deletionProgressText = string.Empty;

    [ObservableProperty]
    private double _deletionProgressPercent;

    public bool IsKeepTabActive => ActiveTab == ReviewTabKind.Keep;
    public bool IsSkipTabActive => ActiveTab == ReviewTabKind.Skip;
    public bool IsDeleteTabActive => ActiveTab == ReviewTabKind.Delete;

    public bool IsCurrentTabEmpty => ActiveTab switch
    {
        ReviewTabKind.Keep => KeepItems.Count == 0,
        ReviewTabKind.Skip => SkipItems.Count == 0,
        ReviewTabKind.Delete => DeleteItems.Count == 0,
        _ => true
    };

    public string ConfirmButtonLabel =>
        SelectedDeleteCount > 0
            ? $"Confirm & Delete ({SelectedDeleteCount})"
            : "Finish Without Deleting";

    partial void OnActiveTabChanged(ReviewTabKind value)
    {
        OnPropertyChanged(nameof(IsKeepTabActive));
        OnPropertyChanged(nameof(IsSkipTabActive));
        OnPropertyChanged(nameof(IsDeleteTabActive));
        OnPropertyChanged(nameof(IsCurrentTabEmpty));
    }

    [RelayCommand]
    private void SelectTab(string tabName)
    {
        if (Enum.TryParse<ReviewTabKind>(tabName, out var parsed))
        {
            ActiveTab = parsed;
            OnActiveTabChanged(parsed); // re-check the toggle when the active tab is clicked again
        }
    }

    public void MoveRow(CategorizedFileRow row, SwipeDecision targetDecision)
    {
        if (IsDeleting || row.CurrentDecision == targetDecision)
            return;

        if (!_controller.MoveItemDecision(row.Item, targetDecision))
            return;

        GetCollection(row.CurrentDecision).Remove(row);
        row.CurrentDecision = targetDecision;
        if (targetDecision == SwipeDecision.Delete)
            row.IsSelectedForDeletion = true;

        GetCollection(targetDecision).Add(row);
        RecalculateTotals();
    }

    public Task<PreviewPayload> LoadPreviewAsync(FileItem item, CancellationToken ct = default) =>
        _previewService.GetOrLoadPreviewAsync(item, _isDarkTheme(), ct);

    public void FollowQuickLook(FileItem? item) => _quickLookService.Follow(item?.FullPath);

    public Task<bool> TriggerQuickLookAsync(FileItem item) =>
        _quickLookService.TriggerPreviewAsync(item.FullPath);

    public Task<bool> OpenInDefaultAppAsync(FileItem item) =>
        _defaultAppLauncher.OpenInDefaultAppAsync(item.FullPath);

    [RelayCommand]
    private void SelectAllDelete()
    {
        foreach (var item in DeleteItems)
            item.IsSelectedForDeletion = true;
    }

    [RelayCommand]
    private void UnselectAllDelete()
    {
        foreach (var item in DeleteItems)
            item.IsSelectedForDeletion = false;
    }

    [RelayCommand]
    private void BackToSorting()
    {
        if (!IsDeleting)
            _onBackToSorting();
    }

    [RelayCommand]
    private async Task ConfirmAndDeleteAsync()
    {
        if (IsDeleting)
            return;

        var selectedFiles = DeleteItems.Where(c => c.IsSelectedForDeletion).Select(c => c.Item).ToList();
        int unmarkedCount = DeleteItems.Count - selectedFiles.Count;

        if (selectedFiles.Count == 0)
        {
            _onDeletionCompleted(new ReviewSessionSummary
            {
                RootFolderPath = _controller.RootFolderPath,
                TotalScanned = _controller.TotalScannedCount,
                KeptCount = _controller.KeptCount + unmarkedCount,
                DeletedCount = 0,
                SkippedCount = _controller.SkippedCount,
                UnmarkedCount = unmarkedCount,
                UnsortedRemainingCount = _controller.CountAllUndecided(),
                BytesReclaimed = 0,
                Failures = Array.Empty<FileDeletionFailure>()
            });
            return;
        }

        IsDeleting = true;
        DeletionProgressPercent = 0;
        DeletionProgressText = "Closing previews...";

        try
        {
            _releaseResourcesBeforeDelete();
            await Task.Delay(75);
            GC.Collect();
            GC.WaitForPendingFinalizers();

            var progress = new Progress<(int Completed, int Total, string CurrentName)>(p =>
            {
                DeletionProgressPercent = p.Total == 0 ? 100 : (double)p.Completed / p.Total * 100.0;
                DeletionProgressText = string.IsNullOrEmpty(p.CurrentName)
                    ? "Finalizing..."
                    : $"Moving to Recycle Bin ({p.Completed + 1}/{p.Total}): {p.CurrentName}";
            });

            var result = await _recycleBinService.MoveToRecycleBinAsync(selectedFiles, progress);

            _onDeletionCompleted(new ReviewSessionSummary
            {
                RootFolderPath = _controller.RootFolderPath,
                TotalScanned = _controller.TotalScannedCount,
                KeptCount = _controller.KeptCount + unmarkedCount,
                DeletedCount = result.DeletedCount,
                SkippedCount = _controller.SkippedCount,
                UnmarkedCount = unmarkedCount,
                UnsortedRemainingCount = _controller.CountAllUndecided(),
                BytesReclaimed = result.BytesReclaimed,
                Failures = result.Failures
            });
        }
        finally
        {
            IsDeleting = false;
        }
    }

    private ObservableCollection<CategorizedFileRow> GetCollection(SwipeDecision decision) => decision switch
    {
        SwipeDecision.Keep => KeepItems,
        SwipeDecision.Skip => SkipItems,
        SwipeDecision.Delete => DeleteItems,
        _ => throw new ArgumentOutOfRangeException(nameof(decision))
    };

    private void RecalculateTotals()
    {
        KeepCount = KeepItems.Count;
        SkipCount = SkipItems.Count;
        DeleteCount = DeleteItems.Count;

        KeepTotalSize = Formatters.FormatBytes(KeepItems.Sum(x => x.Item.SizeBytes));
        SkipTotalSize = Formatters.FormatBytes(SkipItems.Sum(x => x.Item.SizeBytes));
        DeleteTotalSize = Formatters.FormatBytes(DeleteItems.Sum(x => x.Item.SizeBytes));

        HasDeleteCandidates = DeleteItems.Count > 0;
        var selected = DeleteItems.Where(c => c.IsSelectedForDeletion).ToList();
        SelectedDeleteCount = selected.Count;
        FormattedSpaceToFree = Formatters.FormatBytes(selected.Sum(c => c.Item.SizeBytes));

        OnPropertyChanged(nameof(ConfirmButtonLabel));
        OnPropertyChanged(nameof(IsCurrentTabEmpty));
    }
}
