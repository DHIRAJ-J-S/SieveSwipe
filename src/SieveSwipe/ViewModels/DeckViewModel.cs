using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SieveSwipe.Core.Models;
using SieveSwipe.Core.Services;
using SieveSwipe.Services;

namespace SieveSwipe.ViewModels;

public partial class FilterChipItem : ObservableObject
{
    public FilterChipItem(DeckFilterKind kind, string label)
    {
        Kind = kind;
        Label = label;
    }

    public DeckFilterKind Kind { get; }
    public string Label { get; }

    [ObservableProperty]
    private int _remainingCount;

    [ObservableProperty]
    private bool _isSelected;

    public string DisplayText => $"{Label} ({RemainingCount})";

    partial void OnRemainingCountChanged(int value) => OnPropertyChanged(nameof(DisplayText));
}

public partial class ExtensionFilterItem : ObservableObject
{
    public ExtensionFilterItem(string extension, int remainingCount, bool isSelected)
    {
        Extension = extension;
        RemainingCount = remainingCount;
        IsSelected = isSelected;
    }

    public string Extension { get; }
    public string DisplayText => $"{Extension} ({RemainingCount})";
    public int RemainingCount { get; }

    [ObservableProperty]
    private bool _isSelected;
}

public partial class DeckViewModel : ObservableObject
{
    private readonly DeckSessionController _controller;
    private readonly FilePreviewService _previewService;
    private readonly QuickLookService _quickLookService;
    private readonly DefaultAppLauncherService _defaultAppLauncher;
    private readonly Func<bool> _isDarkTheme;
    private readonly Action _onFinishToReview;
    private bool _suppressSortFilterCallback;

    public DeckViewModel(
        DeckSessionController controller,
        FilePreviewService previewService,
        QuickLookService quickLookService,
        DefaultAppLauncherService defaultAppLauncher,
        Func<bool> isDarkTheme,
        Action onFinishToReview)
    {
        _controller = controller;
        _previewService = previewService;
        _quickLookService = quickLookService;
        _defaultAppLauncher = defaultAppLauncher;
        _isDarkTheme = isDarkTheme;
        _onFinishToReview = onFinishToReview;

        IsQuickLookAvailable = _quickLookService.IsInstalled;

        FilterChips = new ObservableCollection<FilterChipItem>(
            StartViewModel.FilterKindOptions.Select(o => new FilterChipItem(o.Kind, o.Label)));

        _suppressSortFilterCallback = true;
        _selectedSortOrderOption = StartViewModel.SortOrderOptions
            .FirstOrDefault(o => o.Order == _controller.SortOrder) ?? StartViewModel.SortOrderOptions[0];
        _suppressSortFilterCallback = false;

        RefreshState();
    }

    public event EventHandler<SwipeDecision>? RequestSwipeAnimation;
    public event EventHandler? RequestUndoAnimation;
    public event EventHandler<FileItem?>? CurrentCardChanged;

    public Action? PauseActiveUiMedia { get; set; }

    public DeckSessionController Controller => _controller;
    public IReadOnlyList<SortOrderOption> SortOrderOptions => StartViewModel.SortOrderOptions;
    public ObservableCollection<FilterChipItem> FilterChips { get; }
    public ObservableCollection<ExtensionFilterItem> ExtensionFilters { get; } = new();

    [ObservableProperty]
    private SortOrderOption _selectedSortOrderOption;

    [ObservableProperty]
    private FileItem? _currentItem;

    [ObservableProperty]
    private bool _hasCurrentItem;

    [ObservableProperty]
    private bool _isFilterEmpty;

    [ObservableProperty]
    private string _folderName = string.Empty;

    [ObservableProperty]
    private string _progressLabel = string.Empty;

    [ObservableProperty]
    private double _progressPercent;

    [ObservableProperty]
    private int _keptCount;

    [ObservableProperty]
    private int _deleteCount;

    [ObservableProperty]
    private int _skippedCount;

    [ObservableProperty]
    private string _estimatedDeleteSize = "0 B";

    [ObservableProperty]
    private bool _canUndo;

    [ObservableProperty]
    private bool _hasSelections;

    [ObservableProperty]
    private bool _hasNextCard1;

    [ObservableProperty]
    private bool _hasNextCard2;

    [ObservableProperty]
    private string _nextCard1Title = string.Empty;

    [ObservableProperty]
    private string _nextCard2Title = string.Empty;

    [ObservableProperty]
    private bool _isQuickLookAvailable;

    public bool IsBusyAnimating { get; set; }

    partial void OnSelectedSortOrderOptionChanged(SortOrderOption value)
    {
        if (_suppressSortFilterCallback || value is null)
            return;

        _controller.SetSortAndFilter(value.Order, _controller.FilterKind);
        RefreshState();
    }

    [RelayCommand]
    private void SelectFilter(FilterChipItem? chip)
    {
        if (chip is null)
            return;

        _controller.SetSortAndFilter(_controller.SortOrder, chip.Kind);
        RefreshState();
    }

    [RelayCommand]
    private void ResetFilterToAll()
    {
        _controller.ClearExtensionFilter();
        _controller.SetSortAndFilter(_controller.SortOrder, DeckFilterKind.All);
        RefreshState();
    }

    [RelayCommand]
    private void ToggleExtensionFilter(ExtensionFilterItem? extension)
    {
        if (extension is null) return;
        extension.IsSelected = !extension.IsSelected;
        _controller.SetExtensionFilter(ExtensionFilters.Where(x => x.IsSelected).Select(x => x.Extension));
        RefreshState();
    }

    [RelayCommand]
    private void ClearExtensionFilter()
    {
        _controller.ClearExtensionFilter();
        RefreshState();
    }

    [RelayCommand]
    private void Keep()
    {
        if (IsBusyAnimating || _controller.CurrentItem is null)
            return;
        RequestSwipeAnimation?.Invoke(this, SwipeDecision.Keep);
    }

    [RelayCommand]
    private void Delete()
    {
        if (IsBusyAnimating || _controller.CurrentItem is null)
            return;
        RequestSwipeAnimation?.Invoke(this, SwipeDecision.Delete);
    }

    [RelayCommand]
    private void Skip()
    {
        if (IsBusyAnimating || _controller.CurrentItem is null)
            return;
        RequestSwipeAnimation?.Invoke(this, SwipeDecision.Skip);
    }

    [RelayCommand]
    private void Undo()
    {
        if (IsBusyAnimating || !_controller.CanUndo)
            return;

        if (_controller.Undo() is not null)
        {
            RefreshState();
            RequestUndoAnimation?.Invoke(this, EventArgs.Empty);
        }
    }

    [RelayCommand]
    private void FinishAndReview()
    {
        if (!IsBusyAnimating)
            _onFinishToReview();
    }

    [RelayCommand]
    private async Task OpenQuickLookAsync()
    {
        if (!IsQuickLookAvailable || CurrentItem is not { } item)
            return;

        PauseActiveUiMedia?.Invoke();
        await _quickLookService.TriggerPreviewAsync(item.FullPath);
    }

    public void FollowQuickLook(FileItem? item) => _quickLookService.Follow(item?.FullPath);

    [RelayCommand]
    private async Task OpenInDefaultAppAsync()
    {
        if (CurrentItem is not { } item)
            return;

        PauseActiveUiMedia?.Invoke();
        await _defaultAppLauncher.OpenInDefaultAppAsync(item.FullPath);
    }

    public void CommitSwipeDecision(SwipeDecision decision)
    {
        if (_controller.ApplyDecision(decision) is null)
            return;

        RefreshState();

        // Automatically open review when the entire scanned set is finished
        if (_controller.IsEverythingSorted)
            _onFinishToReview();
    }

    public Task<PreviewPayload> LoadCurrentPreviewAsync(CancellationToken ct = default)
    {
        if (CurrentItem is null)
            throw new InvalidOperationException("No active card to preview.");

        return _previewService.GetOrLoadPreviewAsync(CurrentItem, _isDarkTheme(), ct);
    }

    public void RefreshState()
    {
        IsQuickLookAvailable = _quickLookService.IsInstalled;

        FolderName = Path.GetFileName(_controller.RootFolderPath);
        if (string.IsNullOrEmpty(FolderName))
            FolderName = _controller.RootFolderPath;

        CurrentItem = _controller.CurrentItem;
        HasCurrentItem = CurrentItem is not null;
        IsFilterEmpty = CurrentItem is null && _controller.CountMatchingFilter(DeckFilterKind.All) > 0;

        int totalInView = _controller.ActiveDeckTotalCount;
        int displayIndex = _controller.IsCompleted
            ? totalInView
            : Math.Min(_controller.ProcessedCount + 1, totalInView);

        ProgressLabel = _controller.IsCompleted
            ? $"Sorted {_controller.ProcessedCount} of {totalInView}"
            : $"Card {displayIndex} of {totalInView}";

        ProgressPercent = _controller.ProgressFraction * 100.0;
        KeptCount = _controller.KeptCount;
        DeleteCount = _controller.DeleteCount;
        SkippedCount = _controller.SkippedCount;
        EstimatedDeleteSize = Formatters.FormatBytes(_controller.EstimatedDeleteBytes);
        CanUndo = _controller.CanUndo;
        HasSelections = _controller.DecidedCount > 0;

        foreach (var chip in FilterChips)
        {
            chip.RemainingCount = _controller.CountMatchingFilter(chip.Kind);
            chip.IsSelected = chip.Kind == _controller.FilterKind;
        }

        var availableExtensions = _controller.GetAvailableExtensions();
        var selectedExtensions = _controller.SelectedExtensions;
        ExtensionFilters.Clear();
        foreach (var info in availableExtensions)
            ExtensionFilters.Add(new ExtensionFilterItem(info.Extension, info.RemainingCount, selectedExtensions.Contains(info.Extension)));

        var upcoming = _controller.GetUpcomingItems(2);
        HasNextCard1 = upcoming.Count >= 1;
        NextCard1Title = upcoming.Count >= 1 ? upcoming[0].FileName : string.Empty;
        HasNextCard2 = upcoming.Count >= 2;
        NextCard2Title = upcoming.Count >= 2 ? upcoming[1].FileName : string.Empty;

        var window = _controller.GetCacheWindowItems(back: 2, forward: 3);
        _previewService.UpdatePreloadWindow(window, _isDarkTheme());

        CurrentCardChanged?.Invoke(this, CurrentItem);
    }
}
