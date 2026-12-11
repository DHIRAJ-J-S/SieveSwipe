using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SieveSwipe.Core.Models;
using SieveSwipe.Core.Services;
using SieveSwipe.Services;

namespace SieveSwipe.ViewModels;

public sealed record SortOrderOption(DeckSortOrder Order, string Label);
public sealed record FilterKindOption(DeckFilterKind Kind, string Label);

public partial class StartViewModel : ObservableObject
{
    private readonly FolderPickerService _folderPicker;
    private readonly FolderScannerService _scanner;
    private readonly SessionStore _sessions;
    private readonly Action<DeckSessionController> _onScanCompleted;
    private CancellationTokenSource? _scanCts;

    public static IReadOnlyList<SortOrderOption> SortOrderOptions { get; } =
    [
        new(DeckSortOrder.NameAndDateDefault, "Name"),
        new(DeckSortOrder.SizeLargestFirst, "Largest first"),
        new(DeckSortOrder.SizeSmallestFirst, "Smallest first"),
        new(DeckSortOrder.FormatAndExtension, "File type")
    ];

    public static IReadOnlyList<FilterKindOption> FilterKindOptions { get; } =
    [
        new(DeckFilterKind.All, "All Files"),
        new(DeckFilterKind.Images, "Images"),
        new(DeckFilterKind.Videos, "Videos"),
        new(DeckFilterKind.Audio, "Audio"),
        new(DeckFilterKind.Documents, "Documents"),
        new(DeckFilterKind.Archives, "Archives"),
        new(DeckFilterKind.CodeAndConfig, "Code"),
        new(DeckFilterKind.Other, "Other")
    ];

    public StartViewModel(
        FolderPickerService folderPicker,
        FolderScannerService scanner,
        SessionStore sessions,
        Action<DeckSessionController> onScanCompleted)
    {
        _folderPicker = folderPicker;
        _scanner = scanner;
        _sessions = sessions;
        _onScanCompleted = onScanCompleted;
        _savedSessions = sessions.List();
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSavedSessions))]
    private IReadOnlyList<SavedSession> _savedSessions;

    public bool HasSavedSessions => SavedSessions.Count > 0;

    public void RefreshSavedSessions() => SavedSessions = _sessions.List();

    public void ForgetSession(SavedSession session)
    {
        _sessions.Remove(session.Folder);
        RefreshSavedSessions();
    }

    [ObservableProperty]
    private string? _selectedFolderPath;

    [ObservableProperty]
    private bool _includeSubdirectories;

    [ObservableProperty]
    private SortOrderOption _selectedSortOrderOption = SortOrderOptions[0];

    [ObservableProperty]
    private FilterKindOption _selectedFilterKindOption = FilterKindOptions[0];

    [ObservableProperty]
    private bool _isScanning;

    [ObservableProperty]
    private int _scannedCount;

    [ObservableProperty]
    private string? _statusMessage;

    [ObservableProperty]
    private bool _hasStatusMessage;

    partial void OnStatusMessageChanged(string? value) =>
        HasStatusMessage = !string.IsNullOrWhiteSpace(value);

    [RelayCommand]
    private async Task PickFolderAsync()
    {
        if (IsScanning)
            return;

        var path = await _folderPicker.PickFolderAsync();
        if (!string.IsNullOrWhiteSpace(path))
            await ScanFolderAsync(path);
    }

    [RelayCommand]
    private void CancelScan()
    {
        _scanCts?.Cancel();
    }

    public async Task ScanFolderAsync(string folderPath)
    {
        if (IsScanning)
            return;

        if (string.IsNullOrWhiteSpace(folderPath) || !Directory.Exists(folderPath))
        {
            StatusMessage = "Choose a folder on this PC.";
            return;
        }

        SelectedFolderPath = folderPath;
        StatusMessage = null;
        ScannedCount = 0;
        IsScanning = true;

        _scanCts?.Dispose();
        _scanCts = new CancellationTokenSource();

        try
        {
            var progress = new Progress<int>(count => ScannedCount = count);
            var saved = _sessions.Find(folderPath);
            bool subfolders = IncludeSubdirectories || saved?.IncludeSubfolders == true;
            var files = await _scanner.ScanAsync(folderPath, subfolders, progress, _scanCts.Token);

            if (files.Count == 0)
            {
                StatusMessage = subfolders
                    ? "No files found here. Hidden and system files are skipped."
                    : "No files found here. Try turning on subfolders.";
                return;
            }

            var deck = new DeckSessionController(folderPath, files,
                saved?.SortOrder ?? SelectedSortOrderOption.Order,
                saved?.FilterKind ?? SelectedFilterKindOption.Kind) { IncludeSubfolders = subfolders };
            if (saved is not null)
                deck.Restore(saved.Decisions);
            _onScanCompleted(deck);
        }
        catch (OperationCanceledException)
        {
            StatusMessage = "Scan cancelled.";
        }
        catch (Exception ex)
        {
            StatusMessage = $"Couldn't read the folder: {ex.Message}";
        }
        finally
        {
            IsScanning = false;
        }
    }
}
