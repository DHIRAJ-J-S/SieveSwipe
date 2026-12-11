using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.UI.Xaml;
using SieveSwipe.Core.Models;
using SieveSwipe.Core.Services;
using SieveSwipe.Services;

namespace SieveSwipe.ViewModels;

public enum AppStage
{
    Start,
    Deck,
    Review,
    Summary
}

public partial class MainViewModel : ObservableObject
{
    private readonly FolderPickerService _folderPicker;
    private readonly FolderScannerService _scanner;
    private readonly FilePreviewService _previewService;
    private readonly RecycleBinService _recycleBin;
    private readonly QuickLookService _quickLookService;
    private readonly DefaultAppLauncherService _defaultAppLauncher;
    private Action? _releaseActiveUiPreview;

    private DeckSessionController? _activeDeckController;
    private readonly SessionStore _sessions = new();

    public MainViewModel(
        FolderPickerService folderPicker,
        FolderScannerService scanner,
        FilePreviewService previewService,
        RecycleBinService recycleBin,
        QuickLookService quickLookService,
        DefaultAppLauncherService defaultAppLauncher)
    {
        _folderPicker = folderPicker;
        _scanner = scanner;
        _previewService = previewService;
        _recycleBin = recycleBin;
        _quickLookService = quickLookService;
        _defaultAppLauncher = defaultAppLauncher;

        StartVm = new StartViewModel(_folderPicker, _scanner, _sessions, OnFolderScanned);
    }

    public async Task InitializeServicesAsync()
    {
        await _quickLookService.DetectAsync();
        DeckVm?.RefreshState();
    }

    public void RegisterPreviewReleaser(Action releaseAction) => _releaseActiveUiPreview = releaseAction;

    public StartViewModel StartVm { get; }

    [ObservableProperty]
    private DeckViewModel? _deckVm;

    [ObservableProperty]
    private ReviewViewModel? _reviewVm;

    [ObservableProperty]
    private SummaryViewModel? _summaryVm;

    [ObservableProperty]
    private AppStage _currentStage = AppStage.Start;

    [ObservableProperty]
    private ElementTheme _appTheme = ElementTheme.Default;

    [ObservableProperty]
    private string _activeFolderHeader = string.Empty;

    public string ThemeIconGlyph => AppTheme switch
    {
        ElementTheme.Dark => "\uE708",
        ElementTheme.Light => "\uE706",
        _ => "\uE793"
    };

    public string ThemeTooltip => AppTheme switch
    {
        ElementTheme.Dark => "Theme: Dark (click to switch)",
        ElementTheme.Light => "Theme: Light (click to switch)",
        _ => "Theme: System Default (click to switch)"
    };

    public bool IsDarkThemeActive()
    {
        if (AppTheme == ElementTheme.Dark) return true;
        if (AppTheme == ElementTheme.Light) return false;
        return Application.Current.RequestedTheme == ApplicationTheme.Dark;
    }

    [RelayCommand]
    private void CycleTheme()
    {
        AppTheme = AppTheme switch
        {
            ElementTheme.Default => ElementTheme.Dark,
            ElementTheme.Dark => ElementTheme.Light,
            _ => ElementTheme.Default
        };
        OnPropertyChanged(nameof(ThemeIconGlyph));
        OnPropertyChanged(nameof(ThemeTooltip));
        if (CurrentStage == AppStage.Deck)
            DeckVm?.RefreshState(); // previews bake in theme colours
    }

    private void OnFolderScanned(DeckSessionController deck)
    {
        _previewService.ClearCache();
        _activeDeckController = deck;
        ActiveFolderHeader = deck.RootFolderPath;

        DeckVm = new DeckViewModel(
            _activeDeckController,
            _previewService,
            _quickLookService,
            _defaultAppLauncher,
            IsDarkThemeActive,
            onFinishToReview: OpenReviewScreen);

        CurrentStage = AppStage.Deck;
        if (deck.IsEverythingSorted)
            OpenReviewScreen();
    }

    public bool IsBusy => DeckVm?.IsBusyAnimating == true || ReviewVm?.IsDeleting == true;
    public int SortedCount => _activeDeckController?.DecidedCount ?? 0;
    public bool HasUnsavedSelections => _activeDeckController is { HasUnsavedChanges: true, DecidedCount: > 0 };

    public void SaveSelections() => _sessions.Save(_activeDeckController!);

    public void ClearSelections()
    {
        if (_activeDeckController is null)
            return;
        _activeDeckController.ClearDecisions();
        _sessions.Remove(_activeDeckController.RootFolderPath);
        DeckVm?.RefreshState();
    }

    private void OpenReviewScreen()
    {
        if (_activeDeckController is null)
            return;

        _releaseActiveUiPreview?.Invoke();

        ReviewVm = new ReviewViewModel(
            _activeDeckController,
            _recycleBin,
            _previewService,
            _quickLookService,
            _defaultAppLauncher,
            IsDarkThemeActive,
            releaseResourcesBeforeDelete: () =>
            {
                _releaseActiveUiPreview?.Invoke();
                _quickLookService.Follow(null);
                _previewService.ClearCache();
            },
            onBackToSorting: ReturnToDeck,
            onDeletionCompleted: OpenSummaryScreen);

        CurrentStage = AppStage.Review;
    }

    private void ReturnToDeck()
    {
        if (_activeDeckController is null || DeckVm is null)
            return;

        if (_activeDeckController.IsEverythingSorted && _activeDeckController.CanUndo)
            _activeDeckController.Undo();

        DeckVm.RefreshState();
        CurrentStage = AppStage.Deck;
    }

    private void OpenSummaryScreen(ReviewSessionSummary summary)
    {
        _sessions.Remove(summary.RootFolderPath);
        _activeDeckController = null;
        SummaryVm = new SummaryViewModel(summary, ResetToStart);
        CurrentStage = AppStage.Summary;
    }

    public void ResetToStart()
    {
        _releaseActiveUiPreview?.Invoke();
        _previewService.ClearCache();
        _activeDeckController = null;
        DeckVm = null;
        ReviewVm = null;
        SummaryVm = null;
        ActiveFolderHeader = string.Empty;
        StartVm.StatusMessage = null;
        StartVm.RefreshSavedSessions();
        CurrentStage = AppStage.Start;
    }
}
