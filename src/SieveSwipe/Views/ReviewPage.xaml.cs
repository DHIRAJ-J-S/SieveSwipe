using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using SieveSwipe.Controls;
using SieveSwipe.Core.Models;
using SieveSwipe.ViewModels;
using Windows.System;

namespace SieveSwipe.Views;

public sealed partial class ReviewPage : UserControl
{
    public ReviewPage(ReviewViewModel viewModel)
    {
        ViewModel = viewModel;
        InitializeComponent();
        Unloaded += (_, _) => ViewModel.FollowQuickLook(null);
    }

    public ReviewViewModel ViewModel { get; }

    private void MoveToKeep_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: CategorizedFileRow row })
            ViewModel.MoveRow(row, SwipeDecision.Keep);
    }

    private void MoveToSkip_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: CategorizedFileRow row })
            ViewModel.MoveRow(row, SwipeDecision.Skip);
    }

    private void MoveToDelete_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: CategorizedFileRow row })
            ViewModel.MoveRow(row, SwipeDecision.Delete);
    }

    private async void PreviewRowButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: CategorizedFileRow row })
            await OpenPreviewDialogAsync(row);
    }

    private async void FileRow_ItemClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is CategorizedFileRow row)
            await OpenPreviewDialogAsync(row);
    }

    private void FileList_PreviewKeyDown(object sender, KeyRoutedEventArgs e)
    {
        // Only when the row itself has focus, so Space still works on its buttons and checkbox.
        if (!ViewModel.IsQuickLookAvailable || ViewModel.IsDeleting ||
            FocusManager.GetFocusedElement(XamlRoot) is not ListViewItem { Content: CategorizedFileRow row })
            return;

        if (e.Key == VirtualKey.Space)
        {
            if (!e.KeyStatus.WasKeyDown)
                _ = ViewModel.TriggerQuickLookAsync(row.Item);
            e.Handled = true;
        }
    }

    private void FileRow_GotFocus(object sender, RoutedEventArgs e)
    {
        if (e.OriginalSource is ListViewItem { Content: CategorizedFileRow row })
            ViewModel.FollowQuickLook(row.Item);
    }

    private bool _dialogOpen;

    private async Task OpenPreviewDialogAsync(CategorizedFileRow row)
    {
        // A second ContentDialog throws, and deletion must not race an open preview.
        if (_dialogOpen || ViewModel.IsDeleting)
            return;

        _dialogOpen = true;
        try
        {
            await ShowPreviewDialogAsync(row);
        }
        finally
        {
            _dialogOpen = false;
        }
    }

    private async Task ShowPreviewDialogAsync(CategorizedFileRow row)
    {
        var previewHost = new FilePreviewHostControl
        {
            MinWidth = 640,
            MinHeight = 400,
            MaxHeight = 520
        };
        previewHost.ShowLoading();

        var cts = new CancellationTokenSource();
        var headerMeta = new TextBlock
        {
            Text = $"{row.Item.TypeLabel}, {row.Item.FormattedSize}, {row.Item.RelativePath}",
            Style = (Style)Application.Current.Resources["CaptionTextBlockStyle"],
            Opacity = 0.75,
            TextTrimming = TextTrimming.CharacterEllipsis
        };

        var externalButtons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        if (ViewModel.IsQuickLookAvailable)
        {
            var qlBtn = new Button { Content = "QuickLook" };
            qlBtn.Click += async (_, _) =>
            {
                previewHost.PauseActiveMedia();
                await ViewModel.TriggerQuickLookAsync(row.Item);
            };
            externalButtons.Children.Add(qlBtn);
        }

        var openDefaultBtn = new Button { Content = "Open in default app" };
        openDefaultBtn.Click += async (_, _) =>
        {
            previewHost.PauseActiveMedia();
            await ViewModel.OpenInDefaultAppAsync(row.Item);
        };
        externalButtons.Children.Add(openDefaultBtn);

        var body = new StackPanel { Spacing = 10 };
        body.Children.Add(headerMeta);
        body.Children.Add(previewHost);
        body.Children.Add(externalButtons);

        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            RequestedTheme = ActualTheme,
            Resources = { ["ContentDialogMaxWidth"] = 760.0 },
            Title = row.Item.FileName,
            Content = body,
            CloseButtonText = "Close",
            PrimaryButtonText = row.IsInKeep ? "Move to Delete" : "Move to Keep",
            SecondaryButtonText = row.IsInSkip ? "Move to Delete" : "Move to Skip"
        };

        _ = LoadDialogPreviewAsync(previewHost, row.Item, cts.Token);

        var result = await dialog.ShowAsync();
        cts.Cancel();
        previewHost.ReleaseActiveResources();

        if (result == ContentDialogResult.Primary)
        {
            ViewModel.MoveRow(row, row.IsInKeep ? SwipeDecision.Delete : SwipeDecision.Keep);
        }
        else if (result == ContentDialogResult.Secondary)
        {
            ViewModel.MoveRow(row, row.IsInSkip ? SwipeDecision.Delete : SwipeDecision.Skip);
        }
    }

    private async Task LoadDialogPreviewAsync(FilePreviewHostControl host, FileItem item, CancellationToken ct)
    {
        try
        {
            var payload = await ViewModel.LoadPreviewAsync(item, ct);
            if (!ct.IsCancellationRequested)
                await host.DisplayPayloadAsync(payload);
        }
        catch (OperationCanceledException)
        {
        }
    }
}
