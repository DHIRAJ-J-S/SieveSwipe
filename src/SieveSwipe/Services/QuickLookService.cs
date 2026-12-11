using System.Diagnostics;
using System.IO.Pipes;
using System.Security.Principal;
using Windows.Management.Deployment;

namespace SieveSwipe.Services;

public sealed class QuickLookService
{
    private const string MessagePrefix = "QuickLook.App.PipeMessages.";
    private const string StorePackagePrefix = "PaddyXu.QuickLook";

    private string? _executablePath;
    private string? _storeAppId;
    private bool _hasDetected;

    public bool IsInstalled { get; private set; }

    public async Task<bool> DetectAsync()
    {
        if (_hasDetected)
            return IsInstalled;

        await Task.Run(() =>
        {
            _executablePath = FindQuickLookExecutable();
            _storeAppId = FindQuickLookStoreApp();

            bool isRunning = IsQuickLookProcessRunning();
            IsInstalled = isRunning ||
                          !string.IsNullOrEmpty(_executablePath) ||
                          !string.IsNullOrEmpty(_storeAppId);
            _hasDetected = true;
        });

        return IsInstalled;
    }

    public async Task<bool> TriggerPreviewAsync(string filePath)
    {
        if (!IsInstalled || string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
            return false;

        return await Task.Run(() =>
        {
            // 1. Try QuickLook's IPC named pipe first (fastest when QuickLook is running)
            if (TrySendPipe("Toggle", filePath))
                return true;

            // 2. Fall back to launching QuickLook.exe directly with the target file path
            var exe = _executablePath ?? FindQuickLookExecutable();
            if (!string.IsNullOrEmpty(exe) && File.Exists(exe))
            {
                try
                {
                    Process.Start(new ProcessStartInfo
                    {
                        FileName = exe,
                        Arguments = $"\"{filePath}\"",
                        UseShellExecute = true
                    });
                    return true;
                }
                catch
                {
                    // Continue to Store app fallback
                }
            }

            // 3. Fall back to Microsoft Store package launch (PaddyXu.QuickLook), then retry pipe
            if (!string.IsNullOrEmpty(_storeAppId))
            {
                try
                {
                    Process.Start(new ProcessStartInfo
                    {
                        FileName = "explorer.exe",
                        Arguments = $"shell:AppsFolder\\{_storeAppId}",
                        UseShellExecute = true
                    });

                    Thread.Sleep(700);
                    return TrySendPipe("Toggle", filePath);
                }
                catch
                {
                    return false;
                }
            }

            return false;
        });
    }

    /// <summary>Moves an already open QuickLook window to another file, as Explorer does, or closes it when null.</summary>
    public void Follow(string? filePath)
    {
        if (IsInstalled)
            // Never probe the pipe itself: an empty connection crashes QuickLook's listener.
            _ = Task.Run(() => IsQuickLookProcessRunning() && TrySendPipe(filePath is null ? "Close" : "Switch", filePath ?? ""));
    }

    private static string GetPipeName() =>
        $"QuickLook.App.Pipe.{WindowsIdentity.GetCurrent().User?.Value}";

    private static bool TrySendPipe(string message, string filePath)
    {
        try
        {
            using var client = new NamedPipeClientStream(".", GetPipeName(), PipeDirection.Out);
            client.Connect(400);
            using var writer = new StreamWriter(client);
            writer.WriteLine($"{MessagePrefix}{message}|{filePath}");
            writer.Flush();
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static bool IsQuickLookProcessRunning()
    {
        try
        {
            return Process.GetProcessesByName("QuickLook").Length > 0;
        }
        catch
        {
            return false;
        }
    }

    private static string? FindQuickLookExecutable()
    {
        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        var programFilesX86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
        var userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

        var candidates = new[]
        {
            Path.Combine(localAppData, "Programs", "QuickLook", "QuickLook.exe"),
            Path.Combine(programFiles, "QuickLook", "QuickLook.exe"),
            Path.Combine(programFilesX86, "QuickLook", "QuickLook.exe"),
            Path.Combine(userProfile, "scoop", "apps", "quicklook", "current", "QuickLook.exe"),
            Path.Combine(localAppData, "Microsoft", "WindowsApps", "QuickLook.exe")
        };

        foreach (var path in candidates)
        {
            if (File.Exists(path))
                return path;
        }

        // Check WinGet package folder if installed via winget
        try
        {
            var wingetPackages = Path.Combine(localAppData, "Microsoft", "WinGet", "Packages");
            if (Directory.Exists(wingetPackages))
            {
                foreach (var dir in Directory.EnumerateDirectories(wingetPackages, "*QuickLook*", SearchOption.TopDirectoryOnly))
                {
                    var exe = Directory.EnumerateFiles(dir, "QuickLook.exe", SearchOption.AllDirectories).FirstOrDefault();
                    if (!string.IsNullOrEmpty(exe))
                        return exe;
                }
            }
        }
        catch
        {
            // Ignore restricted directories
        }

        return null;
    }

    private static string? FindQuickLookStoreApp()
    {
        try
        {
            var pm = new PackageManager();
            foreach (var pkg in pm.FindPackagesForUser(string.Empty))
            {
                if (pkg.Id.FamilyName.StartsWith(StorePackagePrefix, StringComparison.OrdinalIgnoreCase))
                {
                    return $"{pkg.Id.FamilyName}!App";
                }
            }
        }
        catch
        {
            // PackageManager may be unavailable in restricted contexts; check WindowsApps directory
        }

        try
        {
            var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            var winApps = Path.Combine(localAppData, "Microsoft", "WindowsApps");
            if (Directory.Exists(winApps))
            {
                var match = Directory.EnumerateDirectories(winApps, $"{StorePackagePrefix}_*").FirstOrDefault();
                if (!string.IsNullOrEmpty(match))
                {
                    var familyName = Path.GetFileName(match);
                    return $"{familyName}!App";
                }
            }
        }
        catch
        {

        }

        return null;
    }
}
