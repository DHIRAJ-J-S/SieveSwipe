using System.ComponentModel;
using Microsoft.UI.Composition.SystemBackdrops;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using SieveSwipe.Services;
using SieveSwipe.ViewModels;
using SieveSwipe.Views;
using Windows.Graphics;
using WinRT.Interop;

namespace SieveSwipe;

public sealed partial class MainWindow : Window
{
    private DeckPage? _activeDeckPage;

    public MainWindow(
        MainViewModel viewModel,
        FolderPickerService folderPicker,
        FilePreviewService previewService)
    {
        ViewModel = viewModel;
        InitializeComponent();

        if (MicaController.IsSupported())
        {
            SystemBackdrop = new MicaBackdrop { Kind = MicaKind.Base };
        }
        else if (DesktopAcrylicController.IsSupported())
        {
            SystemBackdrop = new DesktopAcrylicBackdrop();
        }

        ExtendsContentIntoTitleBar = true;
        SetTitleBar(AppTitleBar);

        var hwnd = WindowNative.GetWindowHandle(this);
        folderPicker.Initialize(hwnd);
        previewService.Initialize(DispatcherQueue);

        ConfigureWindowSize();
        AppWindow.SetIcon(Path.Combine(AppContext.BaseDirectory, "Assets", "SieveSwipe.ico"));

        ViewModel.RegisterPreviewReleaser(() => _activeDeckPage?.ReleaseActivePreview());
        ViewModel.PropertyChanged += ViewModel_PropertyChanged;

        AppWindow.Closing += AppWindow_Closing;

        UpdateActiveStageView();
    }

    private async void AppWindow_Closing(AppWindow sender, AppWindowClosingEventArgs e)
    {
        if (OpenDialog is { } dialog)
        {
            // Only one dialog can be open, so the close button closes that first.
            dialog.Hide();
            e.Cancel = true;
        }
        else if (ViewModel.ReviewVm?.IsDeleting == true)
        {
            e.Cancel = true;
        }
        else if (ViewModel.HasUnsavedSelections)
        {
            e.Cancel = true;
            if (await MayLeaveAsync())
                Close(); // doesn't raise Closing again
        }
    }

    private ContentDialog? OpenDialog => VisualTreeHelper.GetOpenPopupsForXamlRoot(RootLayout.XamlRoot)
        .Select(p => p.Child).OfType<ContentDialog>().FirstOrDefault();

    private async void Home_Click(object sender, RoutedEventArgs e)
    {
        if (!ViewModel.IsBusy && OpenDialog is null && await MayLeaveAsync())
            ViewModel.ResetToStart();
    }

    private async void ClearSelections()
    {
        int count = ViewModel.SortedCount;
        if (ViewModel.IsBusy || count == 0 || OpenDialog is not null)
            return;
        var answer = await new ContentDialog
        {
            XamlRoot = RootLayout.XamlRoot,
            RequestedTheme = RootLayout.ActualTheme,
            Title = "Clear all selections?",
            Content = $"{Files(count)} will go back to unsorted, and any saved selections for this folder are removed. This can't be undone.",
            PrimaryButtonText = "Clear",
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Close
        }.ShowAsync();
        if (answer == ContentDialogResult.Primary)
            ViewModel.ClearSelections();
    }

    /// <summary>Offers to save the sorting. False means stay here.</summary>
    private async Task<bool> MayLeaveAsync()
    {
        if (!ViewModel.HasUnsavedSelections)
            return true;

        var answer = await new ContentDialog
        {
            XamlRoot = RootLayout.XamlRoot,
            RequestedTheme = RootLayout.ActualTheme,
            Title = "Save your selections?",
            Content = $"You have sorted {Files(ViewModel.SortedCount)}. Save them to continue later.",
            PrimaryButtonText = "Save",
            SecondaryButtonText = "Don't save",
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Primary
        }.ShowAsync();
        if (answer != ContentDialogResult.Primary)
            return answer == ContentDialogResult.Secondary;
        try
        {
            ViewModel.SaveSelections();
            return true;
        }
        catch (Exception ex)
        {
            return await new ContentDialog
            {
                XamlRoot = RootLayout.XamlRoot,
                RequestedTheme = RootLayout.ActualTheme,
                Title = "Couldn't save your selections",
                Content = ex.Message,
                PrimaryButtonText = "Leave anyway",
                CloseButtonText = "Stay",
                DefaultButton = ContentDialogButton.Close
            }.ShowAsync() == ContentDialogResult.Primary;
        }
    }

    private static string Files(int count) => count == 1 ? "1 file" : $"{count} files";

    public MainViewModel ViewModel { get; }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(nint hwnd);

    private void ConfigureWindowSize()
    {
        // AppWindow sizes are physical pixels
        double scale = GetDpiForWindow(WindowNative.GetWindowHandle(this)) / 96.0;
        var work = DisplayArea.GetFromWindowId(AppWindow.Id, DisplayAreaFallback.Nearest).WorkArea;
        AppWindow.Resize(new SizeInt32(
            Math.Min((int)(1160 * scale), work.Width),
            Math.Min((int)(820 * scale), work.Height)));
        if (AppWindow.Presenter is OverlappedPresenter presenter)
        {
            presenter.PreferredMinimumWidth = Math.Min((int)(900 * scale), work.Width);
            presenter.PreferredMinimumHeight = Math.Min((int)(660 * scale), work.Height);
        }
    }

    private void ViewModel_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(MainViewModel.CurrentStage))
        {
            UpdateActiveStageView();
        }
        else if (e.PropertyName == nameof(MainViewModel.AppTheme))
        {
            AppWindow.TitleBar.PreferredTheme = ViewModel.AppTheme switch
            {
                ElementTheme.Dark => TitleBarTheme.Dark,
                ElementTheme.Light => TitleBarTheme.Light,
                _ => TitleBarTheme.UseDefaultAppMode
            };
        }
    }

    private void UpdateActiveStageView()
    {
        if (ViewModel.CurrentStage != AppStage.Deck)
        {
            _activeDeckPage?.ReleaseActivePreview();
            _activeDeckPage = null;
        }

        HomeButton.Visibility = ViewModel.CurrentStage is AppStage.Deck or AppStage.Review
            ? Visibility.Visible : Visibility.Collapsed;

        switch (ViewModel.CurrentStage)
        {
            case AppStage.Start:
                StageHost.Content = new StartPage(ViewModel.StartVm);
                break;

            case AppStage.Deck when ViewModel.DeckVm is not null:
                _activeDeckPage = new DeckPage(ViewModel.DeckVm) { ClearRequested = ClearSelections };
                StageHost.Content = _activeDeckPage;
                break;

            case AppStage.Review when ViewModel.ReviewVm is not null:
                StageHost.Content = new ReviewPage(ViewModel.ReviewVm);
                break;

            case AppStage.Summary when ViewModel.SummaryVm is not null:
                StageHost.Content = new SummaryPage(ViewModel.SummaryVm);
                break;
        }
    }
}
