using System.Security;
using SieveSwipe.Core.Models;

namespace SieveSwipe.Core.Services;

public sealed class FolderScannerService
{
    private static readonly HashSet<string> ProtectedFolderNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "$Recycle.Bin",
        "System Volume Information",
        "$RECYCLE.BIN",
        "Recovery",
        "Config.Msi"
    };

    public Task<IReadOnlyList<FileItem>> ScanAsync(
        string rootFolderPath,
        bool includeSubdirectories,
        IProgress<int>? progress = null,
        CancellationToken cancellationToken = default)
    {
        return Task.Run<IReadOnlyList<FileItem>>(() =>
        {
            if (string.IsNullOrWhiteSpace(rootFolderPath) || !Directory.Exists(rootFolderPath))
                return Array.Empty<FileItem>();

            var normalizedRoot = Path.GetFullPath(rootFolderPath);
            var results = new List<FileItem>();
            var pendingDirectories = new Stack<string>();
            pendingDirectories.Push(normalizedRoot);

            while (pendingDirectories.Count > 0)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var currentDir = pendingDirectories.Pop();

                DirectoryInfo dirInfo;
                try
                {
                    dirInfo = new DirectoryInfo(currentDir);
                    if (!dirInfo.Exists)
                        continue;

                    // Skip hidden/system/reparse directories (except if the user explicitly picked a root directory that is normal)
                    if (!string.Equals(currentDir, normalizedRoot, StringComparison.Ordinal))
                    {
                        if (ShouldSkipDirectory(dirInfo))
                            continue;
                    }
                }
                catch (Exception ex) when (ex is UnauthorizedAccessException or SecurityException or IOException)
                {
                    continue;
                }

                try
                {
                    foreach (var fileInfo in dirInfo.EnumerateFiles("*", SearchOption.TopDirectoryOnly))
                    {
                        cancellationToken.ThrowIfCancellationRequested();

                        try
                        {
                            if (ShouldSkipFile(fileInfo))
                                continue;

                            var (category, label) = FileCategoryClassifier.Classify(fileInfo.Extension, fileInfo.Name);
                            var relativePath = Path.GetRelativePath(normalizedRoot, fileInfo.FullName);

                            results.Add(new FileItem
                            {
                                FullPath = fileInfo.FullName,
                                RelativePath = relativePath,
                                FileName = fileInfo.Name,
                                DirectoryPath = fileInfo.DirectoryName ?? currentDir,
                                Extension = fileInfo.Extension,
                                SizeBytes = fileInfo.Length,
                                ModifiedAt = fileInfo.LastWriteTimeUtc.ToLocalTime(),
                                CreatedAt = fileInfo.CreationTimeUtc.ToLocalTime(),
                                Attributes = fileInfo.Attributes,
                                Category = category,
                                TypeLabel = label
                            });

                            if (results.Count % 25 == 0)
                                progress?.Report(results.Count);
                        }
                        catch (Exception ex) when (ex is UnauthorizedAccessException or SecurityException or IOException)
                        {
                            // Skip inaccessible/protected files
                        }
                    }
                }
                catch (Exception ex) when (ex is UnauthorizedAccessException or SecurityException or IOException)
                {
                    continue;
                }

                if (!includeSubdirectories)
                    continue;

                try
                {
                    foreach (var subDir in dirInfo.EnumerateDirectories("*", SearchOption.TopDirectoryOnly))
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        try
                        {
                            if (!ShouldSkipDirectory(subDir))
                                pendingDirectories.Push(subDir.FullName);
                        }
                        catch (Exception ex) when (ex is UnauthorizedAccessException or SecurityException or IOException)
                        {
                            // Skip protected directories
                        }
                    }
                }
                catch (Exception ex) when (ex is UnauthorizedAccessException or SecurityException or IOException)
                {
                    // Skip unreadable directory entries
                }
            }

            results.Sort((a, b) => StringComparer.OrdinalIgnoreCase.Compare(a.RelativePath, b.RelativePath));
            progress?.Report(results.Count);
            return results;
        }, cancellationToken);
    }

    public static bool ShouldSkipFile(FileInfo fileInfo)
    {
        var attrs = fileInfo.Attributes;
        return attrs.HasFlag(FileAttributes.Hidden) || attrs.HasFlag(FileAttributes.System);
    }

    public static bool ShouldSkipDirectory(DirectoryInfo dirInfo)
    {
        if (ProtectedFolderNames.Contains(dirInfo.Name))
            return true;

        var attrs = dirInfo.Attributes;
        return attrs.HasFlag(FileAttributes.Hidden)
               || attrs.HasFlag(FileAttributes.System)
               || attrs.HasFlag(FileAttributes.ReparsePoint);
    }
}
