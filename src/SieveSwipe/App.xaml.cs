using Microsoft.UI.Xaml;
using SieveSwipe.Core.Services;
using SieveSwipe.Services;
using SieveSwipe.ViewModels;

namespace SieveSwipe;

public partial class App : Application
{
    private Window? _mainWindow;

    public App()
    {
        // The default is a folder beside the exe, which may be read-only once installed.
        Environment.SetEnvironmentVariable(
            "WEBVIEW2_USER_DATA_FOLDER",
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SieveSwipe", "WebView2"));
        InitializeComponent();
    }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        var folderPicker = new FolderPickerService();
        var scanner = new FolderScannerService();
        var previewService = new FilePreviewService();
        var recycleBin = new RecycleBinService();
        var quickLookService = new QuickLookService();
        var defaultAppLauncher = new DefaultAppLauncherService();

        var mainVm = new MainViewModel(
            folderPicker,
            scanner,
            previewService,
            recycleBin,
            quickLookService,
            defaultAppLauncher);

        _mainWindow = new MainWindow(mainVm, folderPicker, previewService);
        _mainWindow.Activate();

        // Detect QuickLook asynchronously on startup without blocking window presentation
        _ = mainVm.InitializeServicesAsync();
    }
}
