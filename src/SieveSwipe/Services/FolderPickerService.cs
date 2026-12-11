using Windows.Storage.Pickers;
using WinRT.Interop;

namespace SieveSwipe.Services;

public sealed class FolderPickerService
{
    private nint _windowHandle;

    public void Initialize(nint windowHandle) => _windowHandle = windowHandle;

    public async Task<string?> PickFolderAsync()
    {
        var picker = new FolderPicker
        {
            SuggestedStartLocation = PickerLocationId.Desktop
        };
        picker.FileTypeFilter.Add("*");

        if (_windowHandle != 0)
            InitializeWithWindow.Initialize(picker, _windowHandle);

        var folder = await picker.PickSingleFolderAsync();
        return folder?.Path;
    }
}
