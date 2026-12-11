using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using SieveSwipe.Core.Models;
using SieveSwipe.ViewModels;
using Windows.System;
using Windows.UI.Core;

namespace SieveSwipe.Views;

public sealed partial class DeckPage : UserControl
{
    private CancellationTokenSource? _previewLoadCts;
    private string? _quickLookPath;

    public DeckPage(DeckViewModel viewModel)
    {
        ViewModel = viewModel;
        _quickLookPath = viewModel.CurrentItem?.FullPath;
        InitializeComponent();

        ActiveCard.IsQuickLookAvailable = ViewModel.IsQuickLookAvailable;
        ViewModel.IsBusyAnimating = false;
        ViewModel.PauseActiveUiMedia = ActiveCard.PauseActiveMedia;

        ViewModel.RequestSwipeAnimation += ViewModel_RequestSwipeAnimation;
        ViewModel.RequestUndoAnimation += ViewModel_RequestUndoAnimation;
        ViewModel.CurrentCardChanged += ViewModel_CurrentCardChanged;

        Loaded += (_, _) =>
        {
            RootGrid.Focus(FocusState.Programmatic);
            _ = LoadActiveCardPreviewAsync(ViewModel.CurrentItem);
        };

        Unloaded += (_, _) =>
        {
            _previewLoadCts?.Cancel();
            ViewModel.FollowQuickLook(null);
            ActiveCard.ReleaseActiveResources();
            ViewModel.PauseActiveUiMedia = null;
            ViewModel.RequestSwipeAnimation -= ViewModel_RequestSwipeAnimation;
            ViewModel.RequestUndoAnimation -= ViewModel_RequestUndoAnimation;
            ViewModel.CurrentCardChanged -= ViewModel_CurrentCardChanged;
        };
    }

    public DeckViewModel ViewModel { get; }
    public Action? ClearRequested { get; set; }

    private void Clear_Click(object sender, RoutedEventArgs e) => ClearRequested?.Invoke();

    public void ReleaseActivePreview()
    {
        _previewLoadCts?.Cancel();
        ActiveCard.ReleaseActiveResources();
    }

    private async void ViewModel_RequestSwipeAnimation(object? sender, SwipeDecision decision)
    {
        if (ViewModel.IsBusyAnimating || ViewModel.CurrentItem is null)
            return;

        var item = ViewModel.CurrentItem;
        ViewModel.IsBusyAnimating = true;
        try
        {
            await ActiveCard.AnimateSwipeAsync(decision);
            // A sort/filter change mid-animation swaps the card; never apply the decision to another file.
            if (ViewModel.CurrentItem == item)
                ViewModel.CommitSwipeDecision(decision);
        }
        finally
        {
            ViewModel.IsBusyAnimating = false;
            RootGrid.Focus(FocusState.Programmatic);
        }
    }

    private void ViewModel_RequestUndoAnimation(object? sender, EventArgs e)
    {
        ActiveCard.PlayUndoEntranceAnimation();
        RootGrid.Focus(FocusState.Programmatic);
    }

    private void ViewModel_CurrentCardChanged(object? sender, FileItem? item)
    {
        ActiveCard.IsQuickLookAvailable = ViewModel.IsQuickLookAvailable;
        if (_quickLookPath != item?.FullPath)
            ViewModel.FollowQuickLook(item);
        _quickLookPath = item?.FullPath;
        _ = LoadActiveCardPreviewAsync(item);
    }

    private async Task LoadActiveCardPreviewAsync(FileItem? item)
    {
        _previewLoadCts?.Cancel();
        _previewLoadCts?.Dispose();
        _previewLoadCts = null;

        if (item is null)
        {
            ActiveCard.ReleaseActiveResources();
            return;
        }

        var cts = new CancellationTokenSource();
        _previewLoadCts = cts;

        ActiveCard.BindMetadata(item);
        ActiveCard.ShowLoading();

        try
        {
            var payload = await ViewModel.LoadCurrentPreviewAsync(cts.Token);
            if (cts.IsCancellationRequested || ViewModel.CurrentItem?.FullPath != item.FullPath)
                return;

            await ActiveCard.DisplayPayloadAsync(payload);
        }
        catch (OperationCanceledException)
        {
            // Superseded by a newer card
        }
    }

    private void ActiveCard_Swiped(object? sender, SwipeDecision decision)
    {
        ViewModel_RequestSwipeAnimation(sender, decision);
    }

    private void ActiveCard_QuickLookRequested(object? sender, EventArgs e)
    {
        ViewModel.OpenQuickLookCommand.Execute(null);
    }

    private void ActiveCard_OpenDefaultAppRequested(object? sender, EventArgs e)
    {
        ViewModel.OpenInDefaultAppCommand.Execute(null);
    }

    private void FilterChip_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: FilterChipItem chip })
        {
            ViewModel.SelectFilterCommand.Execute(chip);
            if (sender is Microsoft.UI.Xaml.Controls.Primitives.ToggleButton toggle)
                toggle.IsChecked = chip.IsSelected;
        }
    }

    private void ExtensionFilter_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: ExtensionFilterItem extension })
            ViewModel.ToggleExtensionFilterCommand.Execute(extension);
    }

    private void RootGrid_PreviewKeyDown(object sender, KeyRoutedEventArgs e)
    {
        var ctrlState = InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Control);
        bool isCtrlDown = ctrlState.HasFlag(CoreVirtualKeyStates.Down);

        if (isCtrlDown && e.Key == VirtualKey.Z)
        {
            if (ViewModel.UndoCommand.CanExecute(null))
            {
                ViewModel.UndoCommand.Execute(null);
                e.Handled = true;
            }
            return;
        }

        // Held keys must not bulk-sort files, and arrows belong to a focused slider/list/text control.
        if (e.Key is VirtualKey.Left or VirtualKey.Right or VirtualKey.Up)
        {
            if (IsTextOrMediaFocused())
                return;
            if (e.KeyStatus.WasKeyDown)
            {
                e.Handled = true;
                return;
            }
        }

        switch (e.Key)
        {
            case VirtualKey.Left:
                ViewModel.DeleteCommand.Execute(null);
                e.Handled = true;
                break;

            case VirtualKey.Right:
                ViewModel.KeepCommand.Execute(null);
                e.Handled = true;
                break;

            case VirtualKey.Up:
                ViewModel.SkipCommand.Execute(null);
                e.Handled = true;
                break;

            case VirtualKey.Space when ViewModel.IsQuickLookAvailable && ViewModel.HasCurrentItem && !IsTextOrMediaFocused():
                if (!e.KeyStatus.WasKeyDown)
                    ViewModel.OpenQuickLookCommand.Execute(null);
                e.Handled = true;
                break;
        }
    }

    private bool IsTextOrMediaFocused()
    {
        var focused = FocusManager.GetFocusedElement(XamlRoot) as DependencyObject;
        while (focused is not null)
        {
            if (focused is TextBox or RichEditBox or MediaPlayerElement or MediaTransportControls or Slider or ComboBox)
                return true;

            focused = VisualTreeHelper.GetParent(focused);
        }

        return false;
    }
}
