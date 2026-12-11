using SieveSwipe.Core.Services;
using Xunit;

namespace SieveSwipe.Tests;

public sealed class FolderScannerTests : IDisposable
{
    private readonly string _tempDir;

    public FolderScannerTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"openclean_scan_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_tempDir))
            {
                // Clear hidden/system attributes before cleanup
                foreach (var path in Directory.EnumerateFileSystemEntries(_tempDir, "*", SearchOption.AllDirectories))
                {
                    File.SetAttributes(path, FileAttributes.Normal);
                }
                Directory.Delete(_tempDir, recursive: true);
            }
        }
        catch { }
    }

    [Fact]
    public async Task ScanAsync_TopLevelOnly_ExcludesSubfoldersHiddenAndSystem()
    {
        var visible = Path.Combine(_tempDir, "notes.txt");
        var hidden = Path.Combine(_tempDir, ".secret.txt");
        var system = Path.Combine(_tempDir, "sys.dat");
        var subDir = Path.Combine(_tempDir, "sub");
        var subFile = Path.Combine(subDir, "nested.txt");

        await File.WriteAllTextAsync(visible, "hello");
        await File.WriteAllTextAsync(hidden, "hidden");
        Directory.CreateDirectory(subDir);
        await File.WriteAllTextAsync(subFile, "nested");

        File.SetAttributes(hidden, FileAttributes.Hidden);
        if (OperatingSystem.IsWindows()) // Linux has no system attribute
        {
            await File.WriteAllTextAsync(system, "system");
            File.SetAttributes(system, FileAttributes.System);
        }

        var scanner = new FolderScannerService();
        var results = await scanner.ScanAsync(_tempDir, includeSubdirectories: false);

        Assert.Single(results);
        Assert.Equal("notes.txt", results[0].FileName);
    }

    [Fact]
    public async Task ScanAsync_Recursive_IncludesVisibleSubfoldersAndSkipsHiddenSubfolders()
    {
        var visibleSub = Path.Combine(_tempDir, "docs");
        var hiddenSub = Path.Combine(_tempDir, ".hidden_dir");
        Directory.CreateDirectory(visibleSub);
        Directory.CreateDirectory(hiddenSub);

        await File.WriteAllTextAsync(Path.Combine(_tempDir, "root.md"), "# Root");
        await File.WriteAllTextAsync(Path.Combine(visibleSub, "readme.txt"), "doc");
        await File.WriteAllTextAsync(Path.Combine(hiddenSub, "ignored.txt"), "ignored");

        File.SetAttributes(hiddenSub, FileAttributes.Hidden | FileAttributes.Directory);

        var scanner = new FolderScannerService();
        var results = await scanner.ScanAsync(_tempDir, includeSubdirectories: true);

        Assert.Equal(2, results.Count);
        Assert.Contains(results, r => r.RelativePath == "root.md");
        Assert.Contains(results, r => r.RelativePath == Path.Combine("docs", "readme.txt"));
        Assert.DoesNotContain(results, r => r.FileName == "ignored.txt");
    }
}
