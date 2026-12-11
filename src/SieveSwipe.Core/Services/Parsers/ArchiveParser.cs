using System.IO.Compression;
using SieveSwipe.Core.Models;
using SharpCompress.Archives;
using SharpCompress.Readers;

namespace SieveSwipe.Core.Services.Parsers;

public static class ArchiveParser
{
    private const int MaxDisplayedEntries = 200;

    /// <summary>Rejects zip bombs before a parser unpacks them.</summary>
    internal static void EnsureReasonableSize(ZipArchive archive, long maxBytes = 100 * 1024 * 1024)
    {
        long total = 0;
        foreach (var entry in archive.Entries)
        {
            total += entry.Length;
            if (entry.Length < 0 || total > maxBytes)
                throw new InvalidDataException("Too large to preview.");
        }
    }

    public static ArchivePreviewData Parse(string filePath, CancellationToken cancellationToken = default)
    {
        var ext = Path.GetExtension(filePath).ToLowerInvariant();
        if (ext == ".zip")
            return ParseZip(filePath, cancellationToken);

        return ParseWithSharpCompress(filePath, ext, cancellationToken);
    }

    private static ArchivePreviewData ParseZip(string filePath, CancellationToken cancellationToken)
    {
        using var fs = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        using var archive = new ZipArchive(fs, ZipArchiveMode.Read, leaveOpen: false);

        var entries = new List<ArchiveEntryInfo>();
        int fileCount = 0;
        int dirCount = 0;
        long totalUncompressed = 0;
        long totalCompressed = 0;
        bool truncated = false;

        foreach (var entry in archive.Entries)
        {
            cancellationToken.ThrowIfCancellationRequested();
            bool isDir = entry.FullName.EndsWith('/') || entry.FullName.EndsWith('\\');
            if (isDir)
            {
                dirCount++;
            }
            else
            {
                fileCount++;
                totalUncompressed += Math.Max(0, entry.Length);
                totalCompressed += Math.Max(0, entry.CompressedLength);
            }

            if (entries.Count < MaxDisplayedEntries)
            {
                entries.Add(new ArchiveEntryInfo(
                    entry.FullName,
                    isDir,
                    Math.Max(0, entry.Length),
                    Math.Max(0, entry.CompressedLength)));
            }
            else
            {
                truncated = true;
            }
        }

        return new ArchivePreviewData
        {
            FormatName = "ZIP Archive",
            TotalFileCount = fileCount,
            TotalDirectoryCount = dirCount,
            TotalUncompressedBytes = totalUncompressed,
            TotalCompressedBytes = totalCompressed,
            Entries = entries,
            IsTruncated = truncated
        };
    }

    private static ArchivePreviewData ParseWithSharpCompress(
        string filePath,
        string ext,
        CancellationToken cancellationToken)
    {
        var entries = new List<ArchiveEntryInfo>();
        int fileCount = 0;
        int dirCount = 0;
        long totalUncompressed = 0;
        long totalCompressed = 0;
        bool truncated = false;

        using var fs = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        try
        {
            using var archive = ArchiveFactory.OpenArchive(fs);
            foreach (var entry in archive.Entries)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (entry.IsDirectory)
                {
                    dirCount++;
                }
                else
                {
                    fileCount++;
                    totalUncompressed += Math.Max(0, entry.Size);
                    totalCompressed += Math.Max(0, entry.CompressedSize);
                }

                if (entries.Count < MaxDisplayedEntries)
                {
                    entries.Add(new ArchiveEntryInfo(
                        entry.Key ?? "(unnamed)",
                        entry.IsDirectory,
                        Math.Max(0, entry.Size),
                        Math.Max(0, entry.CompressedSize)));
                }
                else
                {
                    truncated = true;
                }
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Fallback to streaming reader (handles single-stream .tar.gz / .gz / .bz2 / .xz cleanly)
            entries.Clear();
            fileCount = dirCount = 0;
            totalUncompressed = totalCompressed = 0;
            truncated = false;
            using var retryStream = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            using var reader = ReaderFactory.OpenReader(retryStream);
            while (reader.MoveToNextEntry())
            {
                cancellationToken.ThrowIfCancellationRequested();
                var entry = reader.Entry;
                if (entry.IsDirectory)
                {
                    dirCount++;
                }
                else
                {
                    fileCount++;
                    totalUncompressed += Math.Max(0, entry.Size);
                    totalCompressed += Math.Max(0, entry.CompressedSize);
                }

                if (entries.Count < MaxDisplayedEntries)
                {
                    entries.Add(new ArchiveEntryInfo(
                        entry.Key ?? Path.GetFileNameWithoutExtension(filePath),
                        entry.IsDirectory,
                        Math.Max(0, entry.Size),
                        Math.Max(0, entry.CompressedSize)));
                }
                else
                {
                    truncated = true;
                }
            }
        }

        return new ArchivePreviewData
        {
            FormatName = $"{ext.TrimStart('.').ToUpperInvariant()} Archive",
            TotalFileCount = fileCount,
            TotalDirectoryCount = dirCount,
            TotalUncompressedBytes = totalUncompressed,
            TotalCompressedBytes = totalCompressed,
            Entries = entries,
            IsTruncated = truncated
        };
    }
}
