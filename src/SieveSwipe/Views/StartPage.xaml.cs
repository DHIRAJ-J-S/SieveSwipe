using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using SieveSwipe.Core.Services;
using SieveSwipe.ViewModels;
using Windows.ApplicationModel.DataTransfer;
using Windows.Storage;

namespace SieveSwipe.Views;

public sealed partial class StartPage : UserControl
{
    public StartPage(StartViewModel viewModel)
    {
        ViewModel = viewModel;
        InitializeComponent();
    }

    public StartViewModel ViewModel { get; }

    private async void OpenSaved_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: SavedSession saved })
            await ViewModel.ScanFolderAsync(saved.Folder);
    }

    private async void ForgetSaved_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: SavedSession saved })
            return;
        var answer = await new ContentDialog
        {
            XamlRoot = XamlRoot,
            RequestedTheme = ActualTheme,
            Title = "Forget these selections?",
            Content = $"{saved.Folder}\n\nThe files themselves stay where they are.",
            PrimaryButtonText = "Forget",
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Close
        }.ShowAsync();
        if (answer == ContentDialogResult.Primary)
            ViewModel.ForgetSession(saved);
    }

    private void DropZone_DragOver(object sender, DragEventArgs e)
    {
        if (e.DataView.Contains(StandardDataFormats.StorageItems))
        {
            e.AcceptedOperation = DataPackageOperation.Link;
            e.DragUIOverride.Caption = "Open in SieveSwipe";
            e.DragUIOverride.IsCaptionVisible = true;
            DropTargetBorder.BorderBrush = (Brush)Application.Current.Resources["AccentFillColorDefaultBrush"];
        }
        else
        {
            e.AcceptedOperation = DataPackageOperation.None;
        }
    }

    private async void DropZone_Drop(object sender, DragEventArgs e)
    {
        DropTargetBorder.BorderBrush = (Brush)Application.Current.Resources["ControlStrokeColorDefaultBrush"];

        if (!e.DataView.Contains(StandardDataFormats.StorageItems))
            return;

        var items = await e.DataView.GetStorageItemsAsync();
        var folder = items.OfType<StorageFolder>().FirstOrDefault();
        if (folder is not null)
        {
            await ViewModel.ScanFolderAsync(folder.Path);
        }
        else
        {
            ViewModel.StatusMessage = "Drop a folder, not a file.";
        }
    }
}
