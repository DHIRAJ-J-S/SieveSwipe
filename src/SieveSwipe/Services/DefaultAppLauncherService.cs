using Windows.Storage;
using Windows.System;

namespace SieveSwipe.Services;

public sealed class DefaultAppLauncherService
{
    public async Task<bool> OpenInDefaultAppAsync(string filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
            return false;

        try
        {
            var file = await StorageFile.GetFileFromPathAsync(filePath);
            return await Launcher.LaunchFileAsync(file);
        }
        catch
        {
            return false;
        }
    }
}
