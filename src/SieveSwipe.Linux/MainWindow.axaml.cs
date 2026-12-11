using System.Diagnostics;
using Avalonia;
using Avalonia.Animation;
using Avalonia.Animation.Easings;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media.Transformation;
using Avalonia.Platform.Storage;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using SieveSwipe.Core.Models;
using SieveSwipe.Core.Services;
using Path = System.IO.Path;

namespace SieveSwipe.Linux;

public sealed class ReviewRow(FileItem item, SwipeDecision decision, bool ticked)
{
    public FileItem Item { get; } = item;
    public bool Ticked { get; set; } = ticked;
    public bool InSubfolder => Item.RelativePath != Item.FileName;
    public bool InKeep => decision == SwipeDecision.Keep;
    public bool InSkip => decision == SwipeDecision.Skip;
    public bool InDelete => decision == SwipeDecision.Delete;
}

public partial class MainWindow : Window
{
    // Same order as DeckSortOrder and DeckFilterKind.
    private static readonly string[] SortLabels = ["Name", "Largest first", "Smallest first", "File type"];
    private static readonly string[] FilterLabels = ["All Files", "Images", "Videos", "Audio", "Documents", "Archives", "Code", "Other"];

    private readonly HashSet<string> _unticked = [];
    private readonly Dictionary<Key, long> _keyReleasedAt = [];
    private readonly HashSet<Key> _keysDown = [];
    private DeckSessionController? _deck;
    private CancellationTokenSource? _scan;
    private FileItem? _shownItem;
    private int _previewVersion;
    private readonly Dictionary<string, Task<PreviewContent>> _previews = [];
    private TaskCompletionSource<bool?>? _question;
    private readonly SessionStore _saved = new();
    private bool _leaving;
    private Point? _dragStart;
    private bool _loadingControls;
    private bool _deleting;
    private bool _flying;

    public MainWindow() : this(null) { }

    public MainWindow(string? folder)
    {
        InitializeComponent();
        _loadingControls = true;
        StartSort.ItemsSource = DeckSort.ItemsSource = SortLabels;
        StartFilter.ItemsSource = FilterLabels;
        for (int i = 0; i < FilterLabels.Length; i++)
        {
            var kind = (DeckFilterKind)i;
            var chip = new RadioButton { Theme = (ControlTheme)Application.Current!.FindResource("FilterChip")!, GroupName = "filter" };
            chip.IsCheckedChanged += (_, _) =>
            {
                if (_loadingControls || chip.IsChecked != true || _flying)
                    return;
                _deck!.SetSortAndFilter(_deck.SortOrder, kind);
                RefreshDeck();
            };
            FilterChips.Children.Add(chip);
        }
        StartSort.SelectedIndex = StartFilter.SelectedIndex = 0;
        _loadingControls = false;

        HeaderBar.PointerPressed += (_, e) =>
        {
            if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
                return;
            if (e.ClickCount == 2)
                ToggleMaximized();
            else
                BeginMoveDrag(e);
        };
        foreach (var edge in ResizeEdges.Children)
            edge.PointerPressed += (_, e) => BeginResizeDrag(Enum.Parse<WindowEdge>((string)edge.Tag!), e);

        AddHandler(DragDrop.DropEvent, OnDrop);
        AddHandler(DragDrop.DragOverEvent, (_, e) =>
        {
            DropHint.IsVisible = StartPage.IsVisible;
            e.DragEffects = StartPage.IsVisible ? DragDropEffects.Copy : DragDropEffects.None;
        });
        AddHandler(DragDrop.DragLeaveEvent, (_, _) => DropHint.IsVisible = false);
        AddHandler(KeyDownEvent, OnDeckKey, RoutingStrategies.Tunnel);
        AddHandler(KeyUpEvent, OnDeckKeyUp, RoutingStrategies.Tunnel, handledEventsToo: true);
        Deactivated += (_, _) => _keysDown.Clear();
        Card.PointerPressed += OnCardPressed;
        Card.PointerMoved += OnCardMoved;
        Card.PointerReleased += OnCardReleased;
        Card.PointerCaptureLost += (_, _) => ResetCard();
        Closing += async (_, e) =>
        {
            if (_leaving)
                return;
            e.Cancel = _deleting || Ask.IsVisible || HasUnsavedSelections;
            if (!_deleting && !Ask.IsVisible && HasUnsavedSelections && await MayLeaveAsync())
            {
                _leaving = true;
                Close();
            }
        };

        ExtensionsButton.Flyout!.Opened += (_, _) => RefreshExtensions();
        ShowTheme();

        Show(StartPage);
        if (folder is not null)
            Opened += async (_, _) => await ScanAsync(folder);
    }

    private void Show(Control page)
    {
        StartPage.IsVisible = page == StartPage;
        DeckPage.IsVisible = page == DeckPage;
        ReviewPage.IsVisible = page == ReviewPage;
        SummaryPage.IsVisible = page == SummaryPage;

        ReviewButton.IsVisible = ClearButton.IsVisible = page == DeckPage;
        HomeButton.IsVisible = page == DeckPage || page == ReviewPage;
        if (page == StartPage)
            ShowSaved();
        Switcher.IsVisible = page == ReviewPage;
        HeaderTitle.IsVisible = page != ReviewPage;
        BackButton.IsVisible = false;
        ProgressText.IsVisible = page == DeckPage;
        TitleText.Text = page == DeckPage ? Path.GetFileName(Path.TrimEndingDirectorySeparator(_deck!.RootFolderPath)) : null;
        ToolTip.SetTip(HeaderTitle, page == DeckPage ? _deck!.RootFolderPath : null);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == ActualThemeVariantProperty && _shownItem is { } shown)
        {
            ShowPreview(null); // previews have the theme's colours in them
            EvictPreviews([]);
            ShowPreview(shown);
        }
        if (change.Property != WindowStateProperty || Frame is null)
            return;
        bool floating = WindowState == WindowState.Normal;
        Frame.CornerRadius = new CornerRadius(floating ? 12 : 0);
        ResizeEdges.IsVisible = floating;
    }

    private void ToggleMaximized() =>
        WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;

    private void Theme_Click(object? sender, RoutedEventArgs e)
    {
        var app = Application.Current!;
        app.RequestedThemeVariant = app.RequestedThemeVariant == ThemeVariant.Dark ? ThemeVariant.Light
            : app.RequestedThemeVariant == ThemeVariant.Light ? ThemeVariant.Default
            : ThemeVariant.Dark;
        ShowTheme();
    }

    private void ShowTheme()
    {
        var theme = Application.Current!.RequestedThemeVariant;
        string name = theme == ThemeVariant.Dark ? "dark" : theme == ThemeVariant.Light ? "light" : "same as system";
        ToolTip.SetTip(ThemeButton, $"Theme: {name}");
        AutomationProperties.SetName(ThemeButton, $"Theme: {name}");
        ((Avalonia.Controls.Shapes.Path)ThemeButton.Content!).Data = (Avalonia.Media.Geometry)Application.Current.FindResource(
            theme == ThemeVariant.Dark ? "IconMoon" : theme == ThemeVariant.Light ? "IconSun" : "IconSystem")!;
    }

    private void Minimize_Click(object? sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;
    private void Maximize_Click(object? sender, RoutedEventArgs e) => ToggleMaximized();
    private void Close_Click(object? sender, RoutedEventArgs e) => Close();

    // Leaving and coming back

    private bool HasUnsavedSelections => _deck is { HasUnsavedChanges: true, DecidedCount: > 0 };

    /// <summary>Offers to save the sorting. False means stay here.</summary>
    private async Task<bool> MayLeaveAsync()
    {
        if (!HasUnsavedSelections)
            return true;

        var deck = _deck!;
        var answer = await AskAsync("Save your selections?", $"You have sorted {Files(deck.DecidedCount)}. Save them to continue later.",
            "Save", "Cancel", "Don't Save");
        if (answer != true)
            return answer is not null;
        try
        {
            _saved.Save(deck);
            return true;
        }
        catch (Exception ex)
        {
            return await AskAsync("Couldn't save your selections", ex.Message, "Leave Anyway", "Stay", destructive: true) == true;
        }
    }

    private async void Home_Click(object? sender, RoutedEventArgs e)
    {
        if (!_flying && await MayLeaveAsync())
            GoHome();
    }

    private void GoHome()
    {
        Peek.IsVisible = false;
        ShowPreview(null);
        EvictPreviews([]);
        _deck = null;
        Show(StartPage);
    }

    private async void Clear_Click(object? sender, RoutedEventArgs e)
    {
        if (_flying || _deck is not { } deck || await AskAsync("Clear all selections?",
            $"{Files(deck.DecidedCount)} will go back to unsorted, and any saved selections for this folder are removed. This can't be undone.",
            "Clear", "Cancel", destructive: true) != true)
            return;
        deck.ClearDecisions();
        _saved.Remove(deck.RootFolderPath);
        _unticked.Clear();
        RefreshDeck();
    }

    private void ShowSaved()
    {
        SavedList.ItemsSource = _saved.List();
        SavedPanel.IsVisible = SavedList.ItemCount > 0;
    }

    private async void OpenSaved_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { DataContext: SavedSession saved })
            await ScanAsync(saved.Folder);
    }

    private async void RemoveSaved_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button { DataContext: SavedSession saved } || await AskAsync("Forget these selections?",
            $"{saved.Folder}\n\nThe files themselves stay where they are.", "Forget", "Cancel", destructive: true) != true)
            return;
        _saved.Remove(saved.Folder);
        ShowSaved();
    }

    // Start

    private async void Choose_Click(object? sender, RoutedEventArgs e)
    {
        var picked = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = "Choose Folder" });
        if (picked.FirstOrDefault()?.TryGetLocalPath() is { } path)
            await ScanAsync(path);
    }

    private async void OnDrop(object? sender, DragEventArgs e)
    {
        DropHint.IsVisible = false;
        if (StartPage.IsVisible && e.DataTransfer.TryGetFiles()?.FirstOrDefault()?.TryGetLocalPath() is { } path)
            await ScanAsync(path);
    }

    private void CancelScan_Click(object? sender, RoutedEventArgs e) => _scan?.Cancel();

    private void SetStatus(string? text)
    {
        StatusText.Text = text;
        StatusText.IsVisible = text is not null;
    }

    private async Task ScanAsync(string folder)
    {
        if (_scan is not null)
            return;
        if (!Directory.Exists(folder))
        {
            SetStatus("Choose a folder on this computer.");
            return;
        }

        _scan = new CancellationTokenSource();
        ChooseButton.IsEnabled = false;
        CancelScanButton.IsVisible = true;
        SetStatus("Scanning folder...");
        try
        {
            var saved = _saved.Find(folder);
            bool subfolders = SubfoldersSwitch.IsChecked == true || saved?.IncludeSubfolders == true;
            var files = await new FolderScannerService().ScanAsync(folder, subfolders,
                new Progress<int>(n => { if (_scan is not null) SetStatus($"Scanning folder... {n} files found"); }), _scan.Token);
            if (files.Count == 0)
            {
                SetStatus(subfolders ? "No files found here. Hidden files are skipped." : "No files found here. Try turning on subfolders.");
                return;
            }

            _unticked.Clear();
            _deck = new DeckSessionController(folder, files, saved?.SortOrder ?? (DeckSortOrder)StartSort.SelectedIndex,
                saved?.FilterKind ?? (DeckFilterKind)StartFilter.SelectedIndex) { IncludeSubfolders = subfolders };
            if (saved is not null)
                _deck.Restore(saved.Decisions);
            SetStatus(null);
            Show(DeckPage);
            RefreshDeck();
            if (_deck.IsEverythingSorted)
                OpenReview();
        }
        catch (OperationCanceledException)
        {
            SetStatus("Scan cancelled.");
        }
        catch (Exception ex)
        {
            SetStatus($"Couldn't read the folder: {ex.Message}");
        }
        finally
        {
            _scan.Dispose();
            _scan = null;
            ChooseButton.IsEnabled = true;
            CancelScanButton.IsVisible = false;
        }
    }

    // Deck

    private void RefreshDeck()
    {
        var deck = _deck!;
        ProgressText.Text = $"{deck.ProcessedCount} of {deck.ActiveDeckTotalCount} sorted";
        DeleteCountText.Text = $"Delete {deck.DeleteCount}";
        DeleteSizeText.Text = Formatters.FormatBytes(deck.EstimatedDeleteBytes);
        KeepCountText.Text = $"Keep {deck.KeptCount}";
        KeepSizeText.Text = Formatters.FormatBytes(deck.KeptBytes);
        SkipCountText.Text = $"Skip {deck.SkippedCount}";
        Behind1.IsVisible = deck.RemainingCount > 1;
        NextNameText.Text = deck.GetUpcomingItems(1).FirstOrDefault()?.FileName;
        Behind2.IsVisible = deck.RemainingCount > 2;

        var item = deck.CurrentItem;
        CardBody.IsVisible = item is not null;
        FilterEmpty.IsVisible = item is null;
        DeleteButton.IsEnabled = SkipButton.IsEnabled = KeepButton.IsEnabled = item is not null;
        UndoButton.IsEnabled = deck.CanUndo;
        ClearButton.IsEnabled = deck.DecidedCount > 0;

        _loadingControls = true;
        DeckProgress.Maximum = Math.Max(1, deck.ActiveDeckTotalCount);
        DeckProgress.Value = deck.ProcessedCount;
        DeckSort.SelectedIndex = (int)deck.SortOrder;
        ExtensionsButton.Content = deck.SelectedExtensions.Count > 0 ? $"Extensions ({deck.SelectedExtensions.Count})" : "Extensions";
        for (int i = 0; i < FilterLabels.Length; i++)
        {
            var chip = (RadioButton)FilterChips.Children[i];
            chip.Content = $"{FilterLabels[i]} ({deck.CountMatchingFilter((DeckFilterKind)i)})";
            chip.IsChecked = (int)deck.FilterKind == i;
        }
        _loadingControls = false;

        if (item != _shownItem)
            ShowPreview(item);

        // Keep the neighbours loaded: the last two for undo, the next three for speed.
        var window = deck.GetCacheWindowItems();
        EvictPreviews(window);
        foreach (var neighbour in window)
            _ = GetPreview(neighbour);
    }

    private void RefreshExtensions()
    {
        var deck = _deck!;
        Extensions.Children.Clear();
        foreach (var info in deck.GetAvailableExtensions())
        {
            var box = new CheckBox
            {
                Content = $"{info.Extension} ({info.RemainingCount})",
                Tag = info.Extension,
                IsChecked = deck.SelectedExtensions.Contains(info.Extension)
            };
            box.Click += (_, _) =>
            {
                deck.SetExtensionFilter(Extensions.Children.OfType<CheckBox>().Where(b => b.IsChecked == true).Select(b => (string)b.Tag!));
                ClearExtensionsButton.IsEnabled = deck.SelectedExtensions.Count > 0;
                RefreshDeck();
            };
            Extensions.Children.Add(box);
        }
        ClearExtensionsButton.IsEnabled = deck.SelectedExtensions.Count > 0;
    }

    private void ClearExtensions_Click(object? sender, RoutedEventArgs e)
    {
        _deck!.ClearExtensionFilter();
        RefreshDeck();
        RefreshExtensions();
    }

    // Preview

    private Task<PreviewContent> GetPreview(FileItem item)
    {
        if (!_previews.TryGetValue(item.FullPath, out var preview))
            _previews[item.FullPath] = preview = PreviewContent.LoadAsync(item, ActualThemeVariant == ThemeVariant.Dark);
        return preview;
    }

    private void EvictPreviews(IEnumerable<FileItem> keep)
    {
        var paths = keep.Select(f => f.FullPath).ToHashSet();
        foreach (var path in _previews.Keys.Where(p => !paths.Contains(p)).ToList())
        {
            _previews.Remove(path, out var preview);
            preview!.ContinueWith(p => Dispatcher.UIThread.Post(p.Result.Dispose));
        }
    }

    /// <summary>Shows a file in the card, or in the large preview when that is open.</summary>
    private async void ShowPreview(FileItem? item)
    {
        int version = ++_previewVersion;
        _shownItem = item;
        PreviewHost.Content = PeekHost.Content = null;
        if (item is null)
            return;

        string info = $"{item.TypeLabel}, {item.FormattedSize}, {item.FormattedModifiedDate}" + (item.RelativePath == item.FileName ? "" : $", {item.RelativePath}");
        FileNameText.Text = PeekName.Text = item.FileName;
        FileInfoText.Text = PeekInfo.Text = info;

        var loading = GetPreview(item);
        if (!loading.IsCompleted)
            (Peek.IsVisible ? PeekHost : PreviewHost).Content = new ProgressBar { IsIndeterminate = true, Width = 160 };
        var preview = await loading;
        if (version == _previewVersion)
            (Peek.IsVisible ? PeekHost : PreviewHost).Content = preview.ToControl();
    }

    private void OpenPeek(FileItem item)
    {
        Peek.IsVisible = true;
        ShowPreview(item);
    }

    private void ClosePeek()
    {
        if (!Peek.IsVisible)
            return;
        Peek.IsVisible = false;
        ShowPreview(DeckPage.IsVisible ? _deck?.CurrentItem : null);
    }

    private void Peek_Click(object? sender, RoutedEventArgs e)
    {
        if (_shownItem is not null)
            OpenPeek(_shownItem);
    }

    private void ClosePeek_Click(object? sender, RoutedEventArgs e) => ClosePeek();

    private void OpenRow(ReviewRow row)
    {
        OpenPeek(row.Item);
        EvictPreviews([row.Item]);
    }

    private void Row_Tapped(object? sender, TappedEventArgs e)
    {
        if (sender is Control { DataContext: ReviewRow row } && (e.Source as Visual)?.FindAncestorOfType<Button>(true) is null)
            OpenRow(row);
    }

    private void ReviewList_SelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (Peek.IsVisible && ReviewList.SelectedItem is ReviewRow row)
            OpenRow(row);
    }

    private async void Decide(SwipeDecision decision)
    {
        if (_flying || _deck?.CurrentItem is null)
            return;

        _flying = true; // nothing else may change the deck until this card has landed
        DeckPage.IsHitTestVisible = HeaderBar.IsHitTestVisible = false;
        Arm(decision);
        AnimateCard(new CubicEaseIn());
        MoveCard(OffScreen(decision));
        await Task.Delay(170);
        _flying = false;
        DeckPage.IsHitTestVisible = HeaderBar.IsHitTestVisible = true;
        ResetCard();

        _deck.ApplyDecision(decision);
        if (_deck.IsEverythingSorted)
            OpenReview();
        else
            RefreshDeck();
    }

    private void UndoLast()
    {
        if (!_flying && _deck?.Undo() is { } undone)
        {
            _unticked.Remove(undone.Item.FullPath);
            Card.Transitions = null;
            MoveCard(OffScreen(undone.Decision));
            RefreshDeck();
            Dispatcher.UIThread.Post(() =>
            {
                if (_flying || _dragStart is not null)
                    return;
                AnimateCard(new CubicEaseOut());
                MoveCard(default);
            }, DispatcherPriority.Background);
        }
    }

    private void AnimateCard(Easing easing) => Card.Transitions =
        [new TransformOperationsTransition { Property = RenderTransformProperty, Duration = TimeSpan.FromMilliseconds(160), Easing = easing }];

    private Vector OffScreen(SwipeDecision decision) => decision switch
    {
        SwipeDecision.Keep => new Vector(Bounds.Width * 0.8, 0),
        SwipeDecision.Delete => new Vector(-Bounds.Width * 0.8, 0),
        _ => new Vector(0, -Bounds.Height)
    };

    private void Keep_Click(object? sender, RoutedEventArgs e) => Decide(SwipeDecision.Keep);
    private void Delete_Click(object? sender, RoutedEventArgs e) => Decide(SwipeDecision.Delete);
    private void Skip_Click(object? sender, RoutedEventArgs e) => Decide(SwipeDecision.Skip);
    private void Undo_Click(object? sender, RoutedEventArgs e) => UndoLast();
    private void Review_Click(object? sender, RoutedEventArgs e) => OpenReview();

    private void DeckSort_Changed(object? sender, SelectionChangedEventArgs e)
    {
        if (_loadingControls || _deck is null || _flying || DeckSort.SelectedIndex < 0)
            return;
        _deck.SetSortAndFilter((DeckSortOrder)DeckSort.SelectedIndex, _deck.FilterKind);
        RefreshDeck();
    }

    // Otherwise the arrow keys would change the sorting again instead of sorting files.
    private void DeckSort_Closed(object? sender, EventArgs e) => ExtensionsButton.Focus();

    private void ShowAll_Click(object? sender, RoutedEventArgs e)
    {
        _deck!.ClearExtensionFilter();
        _deck.SetSortAndFilter(_deck.SortOrder, DeckFilterKind.All);
        RefreshDeck();
    }

    private void OpenCurrent_Click(object? sender, RoutedEventArgs e)
    {
        if (_shownItem is null)
            return;
        (PreviewHost.Content as MediaView ?? PeekHost.Content as MediaView)?.Pause();
        _ = Launcher.LaunchFileInfoAsync(new FileInfo(_shownItem.FullPath));
    }

    private void OnDeckKey(object? sender, KeyEventArgs e)
    {
        if (Ask.IsVisible || _deleting)
            return;
        var focused = FocusManager?.GetFocusedElement() as Visual;
        if (e.Key == Key.Escape && Peek.IsVisible)
        {
            ClosePeek();
            e.Handled = true;
            return;
        }
        if (ReviewPage.IsVisible && e.Key == Key.Space)
        {
            // Only on the row itself, so Space still works its buttons and checkbox.
            if (Peek.IsVisible)
                ClosePeek();
            else if (focused is ListBoxItem { DataContext: ReviewRow row })
                OpenRow(row);
            else
                return;
            e.Handled = true;
            return;
        }
        // Keys belong to a focused slider or list.
        if (!DeckPage.IsVisible || ExtensionsButton.Flyout!.IsOpen || focused is Slider or ComboBox)
            return;

        bool undo = e.Key == Key.Z && e.KeyModifiers == KeyModifiers.Control;
        bool peek = e.Key == Key.Space && e.KeyModifiers == KeyModifiers.None && _shownItem is not null
            && focused?.FindAncestorOfType<MediaView>() is null;
        SwipeDecision? decision = e.KeyModifiers != KeyModifiers.None ? null : e.Key switch
        {
            Key.Right => SwipeDecision.Keep,
            Key.Left => SwipeDecision.Delete,
            Key.Up => SwipeDecision.Skip,
            _ => null
        };
        if (!undo && !peek && decision is null)
            return;

        e.Handled = true;
        // A held key must not sort a whole folder. X11 auto-repeat looks like a release and press with no gap.
        bool repeat = !_keysDown.Add(e.Key)
            || (_keyReleasedAt.TryGetValue(e.Key, out var released) && Stopwatch.GetElapsedTime(released).TotalMilliseconds < 20);
        if (repeat)
            return;

        if (undo)
            UndoLast();
        else if (peek && Peek.IsVisible)
            ClosePeek();
        else if (peek)
            OpenPeek(_shownItem!);
        else
            Decide(decision!.Value);
    }

    private void OnDeckKeyUp(object? sender, KeyEventArgs e)
    {
        _keysDown.Remove(e.Key);
        _keyReleasedAt[e.Key] = Stopwatch.GetTimestamp();
    }

    private void OnCardPressed(object? sender, PointerPressedEventArgs e)
    {
        if (_flying || _deck?.CurrentItem is null || !e.GetCurrentPoint(Card).Properties.IsLeftButtonPressed)
            return;
        Card.Transitions = null;
        _dragStart = e.GetPosition(this);
        e.Pointer.Capture(Card);
    }

    private void OnCardMoved(object? sender, PointerEventArgs e)
    {
        if (_dragStart is not { } start)
            return;
        var delta = e.GetPosition(this) - start;
        MoveCard(new Vector(delta.X, Math.Min(0, delta.Y)));
        Arm(SwipeFor(delta));
    }

    private void OnCardReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (_dragStart is not { } start)
            return;
        _dragStart = null;
        if (SwipeFor(e.GetPosition(this) - start) is { } decision)
            Decide(decision);
        else
            ResetCard();
        e.Pointer.Capture(null);
    }

    private void MoveCard(Vector by) => Card.RenderTransform =
        TransformOperations.Parse($"translate({(int)by.X}px,{(int)by.Y}px) rotate({(int)Math.Clamp(by.X / 60, -8, 8)}deg)");

    private void Arm(SwipeDecision? decision)
    {
        KeepButton.Classes.Set("armed", decision == SwipeDecision.Keep);
        DeleteButton.Classes.Set("armed", decision == SwipeDecision.Delete);
        SkipButton.Classes.Set("armed", decision == SwipeDecision.Skip);
    }

    private static SwipeDecision? SwipeFor(Vector delta) =>
        delta.X > 140 ? SwipeDecision.Keep
        : delta.X < -140 ? SwipeDecision.Delete
        : delta.Y < -110 ? SwipeDecision.Skip
        : null;

    private void ResetCard()
    {
        if (_flying)
            return;
        _dragStart = null;
        Card.Transitions = null;
        MoveCard(default);
        Arm(null);
    }

    // Review

    private void OpenReview()
    {
        Peek.IsVisible = false;
        ShowPreview(null);
        EvictPreviews([]);
        Show(ReviewPage);
        var tab = _deck!.DeleteCount > 0 ? DeleteTab : _deck.SkippedCount > 0 ? SkipTab : KeepTab;
        tab.IsChecked = true;
        RefreshReview();
    }

    private void RefreshReview()
    {
        var deck = _deck!;
        var (files, decision) = KeepTab.IsChecked == true ? (deck.KeptItems, SwipeDecision.Keep)
            : SkipTab.IsChecked == true ? (deck.SkippedItems, SwipeDecision.Skip)
            : (deck.MarkedForDeleteItems, SwipeDecision.Delete);
        ReviewList.ItemsSource = files.Select(f => new ReviewRow(f, decision, !_unticked.Contains(f.FullPath))).ToList();
        ReviewCard.IsVisible = files.Count > 0;
        ReviewEmpty.IsVisible = files.Count == 0;
        SelectButtons.IsVisible = decision == SwipeDecision.Delete && files.Count > 0;
        KeepTab.Content = $"Keep {deck.KeptCount}";
        SkipTab.Content = $"Skip {deck.SkippedCount}";
        DeleteTab.Content = $"Delete {deck.DeleteCount}";
        BackButton.IsVisible = !deck.IsEverythingSorted || deck.CanUndo;
        RefreshReviewTotals();
    }

    private List<FileItem> SelectedForDeletion() =>
        _deck!.MarkedForDeleteItems.Where(f => !_unticked.Contains(f.FullPath)).ToList();

    private void RefreshReviewTotals()
    {
        var selected = SelectedForDeletion();
        var listed = KeepTab.IsChecked == true ? _deck!.KeptItems : SkipTab.IsChecked == true ? _deck!.SkippedItems : null;
        ReviewText.Text = listed is not null
            ? $"{Files(listed.Count)}, {Formatters.FormatBytes(listed.Sum(f => f.SizeBytes))}"
            : selected.Count == 0
            ? "No files selected"
            : $"{Files(selected.Count)} selected, {Formatters.FormatBytes(selected.Sum(f => f.SizeBytes))}";
        ConfirmButton.Content = selected.Count > 0 ? $"Move {Files(selected.Count)} to Trash" : "Finish Without Deleting";
        ConfirmButton.Classes.Set("destructive", selected.Count > 0);
        ConfirmButton.Classes.Set("accent", selected.Count == 0);
    }

    private static string Files(int count) => count == 1 ? "1 file" : $"{count} files";

    private void Tab_Changed(object? sender, RoutedEventArgs e)
    {
        if (_deck is not null && sender is RadioButton { IsChecked: true })
            RefreshReview();
    }

    private void Tick_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is not CheckBox { DataContext: ReviewRow row } box)
            return;
        if (box.IsChecked == true)
            _unticked.Remove(row.Item.FullPath);
        else
            _unticked.Add(row.Item.FullPath);
        RefreshReviewTotals();
    }

    private void SelectAll_Click(object? sender, RoutedEventArgs e)
    {
        _unticked.Clear();
        RefreshReview();
    }

    private void UnselectAll_Click(object? sender, RoutedEventArgs e)
    {
        _unticked.UnionWith(_deck!.MarkedForDeleteItems.Select(f => f.FullPath));
        RefreshReview();
    }

    private void Move_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button { DataContext: ReviewRow row, Tag: string target })
            return;
        _unticked.Remove(row.Item.FullPath);
        _deck!.MoveItemDecision(row.Item, Enum.Parse<SwipeDecision>(target));
        RefreshReview();
    }

    private void OpenRow_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { DataContext: ReviewRow row })
            OpenRow(row);
    }

    private void Back_Click(object? sender, RoutedEventArgs e)
    {
        Show(DeckPage);
        if (_deck!.IsEverythingSorted && _deck.CanUndo)
            UndoLast();
        else
            RefreshDeck();
    }

    private async void Confirm_Click(object? sender, RoutedEventArgs e)
    {
        var deck = _deck!;
        var selected = SelectedForDeletion();
        int unmarked = deck.DeleteCount - selected.Count;

        _deleting = true;
        ReviewPage.IsEnabled = false;
        SetHeaderEnabled(false);
        DeleteProgress.Maximum = Math.Max(1, selected.Count);
        DeleteProgress.Value = 0;
        DeleteProgress.IsVisible = DeleteProgressText.IsVisible = selected.Count > 0;
        try
        {
            var result = await Trash.MoveAsync(selected, new Progress<int>(n =>
            {
                DeleteProgress.Value = n;
                DeleteProgressText.Text = $"Moving {n + 1} of {selected.Count}: {selected[n].FileName}";
            }));
            if (result.NoTrash.Count > 0)
            {
                bool? delete = await AskAsync($"Permanently delete {Files(result.NoTrash.Count)}?",
                    $"{(result.NoTrash.Count == 1 ? "It is" : "They are")} on a drive without a trash, so this can't be undone.\n\n"
                    + string.Join("\n", result.NoTrash.Take(8).Select(f => f.FileName)) + (result.NoTrash.Count > 8 ? $"\nand {result.NoTrash.Count - 8} more" : ""),
                    "Delete", "Keep Files", destructive: true);
                result = await Trash.FinishAsync(result, delete == true);
            }
            SummaryText.Text = result.Deleted == 0
                ? $"Nothing was deleted. {deck.KeptCount + unmarked} kept, {deck.SkippedCount} skipped."
                : $"{Files(result.Deleted)} deleted ({Formatters.FormatBytes(result.Bytes)}). {deck.KeptCount + unmarked} kept, {deck.SkippedCount} skipped.";
            SummaryFolder.Text = deck.RootFolderPath;
            FailureText.Text = string.Join("\n", result.Failures.Select(f => $"{f.FileName}: {f.Reason}"));
            FailurePanel.IsVisible = result.Failures.Count > 0;
            _saved.Remove(deck.RootFolderPath);
            _deck = null;
            Show(SummaryPage);
        }
        finally
        {
            _deleting = false;
            ReviewPage.IsEnabled = true;
            SetHeaderEnabled(true);
            DeleteProgress.IsVisible = DeleteProgressText.IsVisible = false;
        }
    }

    /// <summary>True for yes, false for the middle button, null for cancel.</summary>
    private Task<bool?> AskAsync(string title, string text, string yes, string cancel, string? other = null, bool destructive = false)
    {
        AskTitle.Text = title;
        AskText.Text = text;
        AskYes.Content = yes;
        AskCancel.Content = cancel;
        AskOther.Content = other;
        AskOther.IsVisible = other is not null;
        AskYes.Classes.Set("destructive", destructive);
        AskYes.Classes.Set("accent", !destructive);
        Ask.IsVisible = true;
        SetHeaderEnabled(false);
        (destructive ? AskCancel : AskYes).Focus();
        _question = new TaskCompletionSource<bool?>();
        return _question.Task;
    }

    private void Answer(bool? answer)
    {
        Ask.IsVisible = false;
        SetHeaderEnabled(!_deleting);
        _question?.TrySetResult(answer);
    }

    private void SetHeaderEnabled(bool enabled)
    {
        BackButton.IsEnabled = HomeButton.IsEnabled = ReviewButton.IsEnabled = Switcher.IsEnabled = enabled;
        ClearButton.IsEnabled = enabled && _deck is { DecidedCount: > 0 };
    }

    private void AskYes_Click(object? sender, RoutedEventArgs e) => Answer(true);
    private void AskOther_Click(object? sender, RoutedEventArgs e) => Answer(false);
    private void AskNo_Click(object? sender, RoutedEventArgs e) => Answer(null);

    private void Again_Click(object? sender, RoutedEventArgs e) => GoHome();
}
