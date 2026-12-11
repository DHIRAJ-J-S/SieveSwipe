using System.Collections.Concurrent;
using System.Runtime.InteropServices.WindowsRuntime;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml.Media.Imaging;
using SieveSwipe.Core.Models;
using SieveSwipe.Core.Services;
using SieveSwipe.Core.Services.Parsers;
using Windows.Data.Pdf;
using Windows.Storage;
using Windows.Storage.FileProperties;
using Windows.Storage.Streams;

namespace SieveSwipe.Services;

public sealed class FilePreviewService
{
    private sealed class CacheEntry
    {
        public required CancellationTokenSource Cts { get; init; }
        public required Task<PreviewPayload> Task { get; init; }
    }

    private readonly ConcurrentDictionary<string, CacheEntry> _cache = new(StringComparer.OrdinalIgnoreCase);
    private DispatcherQueue? _dispatcher;

    public void Initialize(DispatcherQueue dispatcher) => _dispatcher = dispatcher;

    public Task<PreviewPayload> GetOrLoadPreviewAsync(
        FileItem item,
        bool isDarkTheme,
        CancellationToken externalToken = default)
    {
        var key = BuildCacheKey(item);
        if (_cache.TryGetValue(key, out var existing))
        {
            if (!existing.Cts.IsCancellationRequested && !existing.Task.IsCanceled)
                return existing.Task;

            _cache.TryRemove(key, out _);
        }

        var cts = CancellationTokenSource.CreateLinkedTokenSource(externalToken);
        var task = LoadPreviewCoreAsync(item, isDarkTheme, cts.Token);
        var entry = new CacheEntry { Cts = cts, Task = task };
        var stored = _cache.GetOrAdd(key, entry);
        if (!ReferenceEquals(stored, entry))
            cts.Dispose();

        return stored.Task;
    }

    public void UpdatePreloadWindow(IReadOnlyList<FileItem> windowItems, bool isDarkTheme)
    {
        var desiredKeys = new HashSet<string>(
            windowItems.Select(BuildCacheKey),
            StringComparer.OrdinalIgnoreCase);

        // Evict entries outside the sliding window [i-2 .. i+3]
        foreach (var kvp in _cache)
        {
            if (!desiredKeys.Contains(kvp.Key) && _cache.TryRemove(kvp.Key, out var removed))
            {
                try { removed.Cts.Cancel(); } catch { }
                if (removed.Task.IsCompletedSuccessfully)
                    removed.Task.Result.Dispose();
                removed.Cts.Dispose();
            }
        }

        foreach (var item in windowItems)
        {
            var key = BuildCacheKey(item);
            if (!_cache.ContainsKey(key))
            {
                _ = GetOrLoadPreviewAsync(item, isDarkTheme);
            }
        }
    }

    public void ClearCache()
    {
        foreach (var key in _cache.Keys.ToList())
        {
            if (_cache.TryRemove(key, out var entry))
            {
                try { entry.Cts.Cancel(); } catch { }
                if (entry.Task.IsCompletedSuccessfully)
                    entry.Task.Result.Dispose();
                entry.Cts.Dispose();
            }
        }
    }

    private static string BuildCacheKey(FileItem item) =>
        $"{item.FullPath}|{item.ModifiedAt.UtcTicks}|{item.SizeBytes}";

    private async Task<PreviewPayload> LoadPreviewCoreAsync(
        FileItem item,
        bool isDarkTheme,
        CancellationToken ct)
    {
        try
        {
            ct.ThrowIfCancellationRequested();

            // OneDrive-style online-only file: reading it would silently download the whole thing.
            const System.IO.FileAttributes recallOnDataAccess = (System.IO.FileAttributes)0x00400000;
            if ((item.Attributes & (recallOnDataAccess | System.IO.FileAttributes.Offline)) != 0)
            {
                return new FallbackShellPreviewPayload
                {
                    FilePath = item.FullPath,
                    SummaryMessage = "Online-only cloud file. Use Open to download and view it."
                };
            }

            // These are read fully into memory, and neighbouring cards preload without being opened.
            long maxBytes = item.Category switch
            {
                FileCategory.Svg => 1024 * 1024, // WebView2 rejects strings over 2 MB
                FileCategory.OfficeDocument or FileCategory.Epub or FileCategory.Mesh3D or FileCategory.CadStep => 100 * 1024 * 1024,
                _ => long.MaxValue
            };
            if (item.SizeBytes > maxBytes)
                return await LoadFallbackAsync(item, ct);

            return item.Category switch
            {
                FileCategory.Image => await LoadImageAsync(item, ct),
                FileCategory.Svg => await LoadSvgAsync(item, ct),
                FileCategory.RawOrModernImage => await LoadModernOrRawImageAsync(item, ct),
                FileCategory.Video => await LoadMediaAsync(item, isVideo: true, ct),
                FileCategory.Audio => await LoadMediaAsync(item, isVideo: false, ct),
                FileCategory.Pdf => await LoadPdfAsync(item, ct),
                FileCategory.Markdown => await LoadTextCodeAsync(item, isMarkdown: true, isHtml: false, ct),
                FileCategory.MarkupConfig => await LoadTextCodeAsync(
                    item,
                    isMarkdown: false,
                    isHtml: item.Extension.Equals(".html", StringComparison.OrdinalIgnoreCase) ||
                            item.Extension.Equals(".htm", StringComparison.OrdinalIgnoreCase),
                    ct),
                FileCategory.TextCode => await LoadTextCodeAsync(item, isMarkdown: false, isHtml: false, ct),
                FileCategory.Rtf => await LoadRtfAsync(item, ct),
                FileCategory.OfficeDocument => await LoadOfficeAsync(item, ct),
                FileCategory.Archive => await LoadArchiveAsync(item, ct),
                FileCategory.Epub => await LoadEpubAsync(item, ct),
                FileCategory.Executable => await LoadExecutableAsync(item, ct),
                FileCategory.Mesh3D => await LoadMesh3DAsync(item, isDarkTheme, ct),
                FileCategory.CadStep => await LoadCadStepAsync(item, ct),
                _ => await LoadFallbackAsync(item, ct)
            };
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            var thumb = await TryGetShellThumbnailAsync(item.FullPath, ThumbnailMode.SingleItem, 256, ct);
            return new FallbackShellPreviewPayload
            {
                FilePath = item.FullPath,
                ShellThumbnail = thumb,
                SummaryMessage = $"Preview unavailable ({ex.Message}). Showing thumbnail."
            };
        }
    }

    private async Task<PreviewPayload> LoadImageAsync(FileItem item, CancellationToken ct)
    {
        if (item.SizeBytes <= 40 * 1024 * 1024)
        {
            var bytes = await File.ReadAllBytesAsync(item.FullPath, ct);
            var img = await RunOnUiAsync(async () =>
            {
                using var mem = new InMemoryRandomAccessStream();
                await mem.WriteAsync(bytes.AsBuffer());
                mem.Seek(0);

                var bmp = new BitmapImage
                {
                    DecodePixelWidth = 1400,
                    DecodePixelType = DecodePixelType.Logical
                };
                await bmp.SetSourceAsync(mem);
                return bmp;
            });

            return new ImagePreviewPayload { FilePath = item.FullPath, Image = img };
        }

        var largeThumb = await TryGetShellThumbnailAsync(item.FullPath, ThumbnailMode.PicturesView, 800, ct);
        if (largeThumb is not null)
            return new ImagePreviewPayload { FilePath = item.FullPath, Image = largeThumb, DimensionsHint = "Thumbnail (large file)" };

        return await LoadFallbackAsync(item, ct);
    }

    private async Task<PreviewPayload> LoadSvgAsync(FileItem item, CancellationToken ct)
    {
        var bytes = await File.ReadAllBytesAsync(item.FullPath, ct);
        var markup = System.Text.Encoding.UTF8.GetString(bytes);

        SvgImageSource? fallback = null;
        try
        {
            fallback = await RunOnUiAsync(async () =>
            {
                using var mem = new InMemoryRandomAccessStream();
                await mem.WriteAsync(bytes.AsBuffer());
                mem.Seek(0);

                var svg = new SvgImageSource();
                await svg.SetSourceAsync(mem);
                return svg;
            });
        }
        catch
        {
            // WebView2 remains primary renderer for SVG
        }

        return new SvgPreviewPayload
        {
            FilePath = item.FullPath,
            SvgMarkup = markup,
            FallbackImage = fallback
        };
    }

    private async Task<PreviewPayload> LoadModernOrRawImageAsync(FileItem item, CancellationToken ct)
    {
        // Try native WIC codec first (HEIC/AVIF/Raw extensions installed on Windows 11), otherwise Windows Shell thumbnail
        if (item.SizeBytes <= 35 * 1024 * 1024)
        {
            try
            {
                var bytes = await File.ReadAllBytesAsync(item.FullPath, ct);
                var bmp = await RunOnUiAsync(async () =>
                {
                    using var mem = new InMemoryRandomAccessStream();
                    await mem.WriteAsync(bytes.AsBuffer());
                    mem.Seek(0);

                    var img = new BitmapImage { DecodePixelWidth = 1200 };
                    await img.SetSourceAsync(mem);
                    return img;
                });
                return new ImagePreviewPayload { FilePath = item.FullPath, Image = bmp };
            }
            catch
            {
                // Fall back to Windows Shell thumbnail
            }
        }

        var thumb = await TryGetShellThumbnailAsync(item.FullPath, ThumbnailMode.PicturesView, 800, ct);
        if (thumb is not null)
            return new ImagePreviewPayload { FilePath = item.FullPath, Image = thumb, DimensionsHint = "Thumbnail" };

        return await LoadFallbackAsync(item, ct);
    }

    private async Task<PreviewPayload> LoadMediaAsync(FileItem item, bool isVideo, CancellationToken ct)
    {
        var poster = isVideo
            ? await TryGetShellThumbnailAsync(item.FullPath, ThumbnailMode.VideosView, 512, ct)
            : await TryGetShellThumbnailAsync(item.FullPath, ThumbnailMode.MusicView, 256, ct);

        return new MediaPreviewPayload
        {
            FilePath = item.FullPath,
            IsVideo = isVideo,
            PosterThumbnail = poster
        };
    }

    private async Task<PreviewPayload> LoadPdfAsync(FileItem item, CancellationToken ct)
    {
        const int maxPagesToRender = 5;
        var renderedStreams = new List<byte[]>();
        int totalPages = 0;

        try
        {
            // Load via in-memory stream so the PDF file on disk is closed immediately
            if (item.SizeBytes <= 80 * 1024 * 1024)
            {
                var pdfBytes = await File.ReadAllBytesAsync(item.FullPath, ct);
                using var memPdf = new InMemoryRandomAccessStream();
                await memPdf.WriteAsync(pdfBytes.AsBuffer());
                memPdf.Seek(0);

                var pdfDoc = await PdfDocument.LoadFromStreamAsync(memPdf);
                totalPages = (int)pdfDoc.PageCount;
                int renderCount = Math.Min(totalPages, maxPagesToRender);

                for (uint i = 0; i < renderCount; i++)
                {
                    ct.ThrowIfCancellationRequested();
                    using var page = pdfDoc.GetPage(i);
                    using var pageStream = new InMemoryRandomAccessStream();
                    await page.RenderToStreamAsync(pageStream, new PdfPageRenderOptions
                    {
                        DestinationWidth = 1000
                    });
                    pageStream.Seek(0);
                    var bytes = new byte[pageStream.Size];
                    await pageStream.ReadAsync(bytes.AsBuffer(), (uint)bytes.Length, InputStreamOptions.None);
                    renderedStreams.Add(bytes);
                }
            }
            else
            {
                var file = await StorageFile.GetFileFromPathAsync(item.FullPath);
                var pdfDoc = await PdfDocument.LoadFromFileAsync(file);
                totalPages = (int)pdfDoc.PageCount;
                using var page = pdfDoc.GetPage(0);
                using var pageStream = new InMemoryRandomAccessStream();
                await page.RenderToStreamAsync(pageStream, new PdfPageRenderOptions { DestinationWidth = 1000 });
                pageStream.Seek(0);
                var bytes = new byte[pageStream.Size];
                await pageStream.ReadAsync(bytes.AsBuffer(), (uint)bytes.Length, InputStreamOptions.None);
                renderedStreams.Add(bytes);
            }

            var bitmaps = await RunOnUiAsync(async () =>
            {
                var list = new List<BitmapImage>(renderedStreams.Count);
                foreach (var pageBytes in renderedStreams)
                {
                    using var ms = new InMemoryRandomAccessStream();
                    await ms.WriteAsync(pageBytes.AsBuffer());
                    ms.Seek(0);
                    var bmp = new BitmapImage();
                    await bmp.SetSourceAsync(ms);
                    list.Add(bmp);
                }
                return (IReadOnlyList<BitmapImage>)list;
            });

            return new PdfPreviewPayload
            {
                FilePath = item.FullPath,
                TotalPageCount = totalPages,
                RenderedPages = bitmaps
            };
        }
        catch (Exception ex)
        {
            return new PdfPreviewPayload
            {
                FilePath = item.FullPath,
                TotalPageCount = 0,
                RenderedPages = Array.Empty<BitmapImage>(),
                ErrorMessage = ex.Message
            };
        }
    }

    private Task<PreviewPayload> LoadTextCodeAsync(
        FileItem item,
        bool isMarkdown,
        bool isHtml,
        CancellationToken ct)
    {
        return Task.Run<PreviewPayload>(() =>
        {
            ct.ThrowIfCancellationRequested();
            var result = TextAndMarkupParser.ReadPreview(item.FullPath, item.Extension, TextAndMarkupParser.DefaultMaxLines);
            return new TextCodePreviewPayload
            {
                FilePath = item.FullPath,
                Content = result.Content,
                DisplayedLines = result.DisplayedLines,
                IsTruncated = result.IsTruncated,
                IsBinary = result.IsBinary,
                Extension = item.Extension,
                IsMarkdown = isMarkdown,
                IsHtml = isHtml
            };
        }, ct);
    }

    private async Task<PreviewPayload> LoadRtfAsync(FileItem item, CancellationToken ct)
    {
        const int maxRtfBytes = 512 * 1024;
        await using var fs = new FileStream(item.FullPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        int toRead = (int)Math.Min(fs.Length, maxRtfBytes);
        byte[] buffer = new byte[toRead];
        int totalRead = 0;
        while (totalRead < toRead)
        {
            int n = await fs.ReadAsync(buffer.AsMemory(totalRead, toRead - totalRead), ct);
            if (n == 0) break;
            totalRead += n;
        }

        if (totalRead < buffer.Length)
            Array.Resize(ref buffer, totalRead);

        return new RtfPreviewPayload
        {
            FilePath = item.FullPath,
            RtfBytes = buffer
        };
    }

    private async Task<PreviewPayload> LoadOfficeAsync(FileItem item, CancellationToken ct)
    {
        var dataTask = Task.Run(() => OfficeParser.Parse(item.FullPath, ct), ct);
        var thumbTask = TryGetShellThumbnailAsync(item.FullPath, ThumbnailMode.DocumentsView, 512, ct);
        await Task.WhenAll(dataTask, thumbTask);

        return new OfficePreviewPayload
        {
            FilePath = item.FullPath,
            Data = dataTask.Result,
            ShellThumbnail = thumbTask.Result
        };
    }

    private Task<PreviewPayload> LoadArchiveAsync(FileItem item, CancellationToken ct)
    {
        return Task.Run<PreviewPayload>(() =>
        {
            try
            {
                var data = ArchiveParser.Parse(item.FullPath, ct);
                return new ArchivePreviewPayload { FilePath = item.FullPath, Data = data };
            }
            catch (Exception ex)
            {
                return new ArchivePreviewPayload
                {
                    FilePath = item.FullPath,
                    Data = new ArchivePreviewData
                    {
                        FormatName = item.ExtensionBadge,
                        TotalFileCount = 0,
                        TotalDirectoryCount = 0,
                        TotalUncompressedBytes = 0,
                        TotalCompressedBytes = 0,
                        Entries = Array.Empty<ArchiveEntryInfo>()
                    },
                    ErrorMessage = ex.Message
                };
            }
        }, ct);
    }

    private Task<PreviewPayload> LoadEpubAsync(FileItem item, CancellationToken ct)
    {
        return Task.Run<PreviewPayload>(() =>
        {
            var data = EpubParser.Parse(item.FullPath, ct);
            return new EpubPreviewPayload { FilePath = item.FullPath, Data = data };
        }, ct);
    }

    private async Task<PreviewPayload> LoadExecutableAsync(FileItem item, CancellationToken ct)
    {
        var metaTask = Task.Run(() => ExecutableParser.Parse(item.FullPath), ct);
        var iconTask = TryGetShellThumbnailAsync(item.FullPath, ThumbnailMode.SingleItem, 256, ct);
        await Task.WhenAll(metaTask, iconTask);

        return new ExecutablePreviewPayload
        {
            FilePath = item.FullPath,
            Metadata = metaTask.Result,
            ShellIcon = iconTask.Result
        };
    }

    private async Task<PreviewPayload> LoadMesh3DAsync(FileItem item, bool isDarkTheme, CancellationToken ct)
    {
        var (meshData, pixels) = await Task.Run(() =>
        {
            var data = MeshParser.ParseMesh(item.FullPath, ct);
            var bgra = data.SampledTriangles.Count > 0
                ? MeshRasterizer.RenderToBgraPixels(data, isDarkTheme)
                : null;
            return (data, bgra);
        }, ct);

        WriteableBitmap? bmp = null;
        if (pixels is not null)
        {
            bmp = await RunOnUiAsync(() => Task.FromResult(CreateBitmapFromPixels(pixels)));
        }

        return new Mesh3DPreviewPayload
        {
            FilePath = item.FullPath,
            Data = meshData,
            RenderedPreview = bmp
        };
    }

    private static WriteableBitmap CreateBitmapFromPixels(byte[] bgraPixels)
    {
        var bmp = new WriteableBitmap(MeshRasterizer.Width, MeshRasterizer.Height);
        using var stream = bmp.PixelBuffer.AsStream();
        stream.Write(bgraPixels, 0, bgraPixels.Length);
        bmp.Invalidate();
        return bmp;
    }

    private async Task<PreviewPayload> LoadCadStepAsync(FileItem item, CancellationToken ct)
    {
        var dataTask = Task.Run(() => MeshParser.ParseStep(item.FullPath), ct);
        var thumbTask = TryGetShellThumbnailAsync(item.FullPath, ThumbnailMode.SingleItem, 256, ct);
        await Task.WhenAll(dataTask, thumbTask);

        return new CadStepPreviewPayload
        {
            FilePath = item.FullPath,
            Data = dataTask.Result,
            ShellThumbnail = thumbTask.Result
        };
    }

    private async Task<PreviewPayload> LoadFallbackAsync(FileItem item, CancellationToken ct)
    {
        var thumb = await TryGetShellThumbnailAsync(item.FullPath, ThumbnailMode.SingleItem, 256, ct);
        return new FallbackShellPreviewPayload
        {
            FilePath = item.FullPath,
            ShellThumbnail = thumb,
            SummaryMessage = $"Thumbnail of {item.TypeLabel}"
        };
    }

    private async Task<BitmapImage?> TryGetShellThumbnailAsync(
        string filePath,
        ThumbnailMode mode,
        uint requestedSize,
        CancellationToken ct)
    {
        try
        {
            ct.ThrowIfCancellationRequested();
            var storageFile = await StorageFile.GetFileFromPathAsync(filePath);
            using var thumbnail = await storageFile.GetThumbnailAsync(
                mode,
                requestedSize,
                ThumbnailOptions.ResizeThumbnail);

            if (thumbnail is null || thumbnail.Size == 0)
                return null;

            byte[] thumbBytes = new byte[thumbnail.Size];
            thumbnail.Seek(0);
            await thumbnail.ReadAsync(thumbBytes.AsBuffer(), (uint)thumbBytes.Length, InputStreamOptions.None);

            return await RunOnUiAsync(async () =>
            {
                using var mem = new InMemoryRandomAccessStream();
                await mem.WriteAsync(thumbBytes.AsBuffer());
                mem.Seek(0);

                var bmp = new BitmapImage();
                await bmp.SetSourceAsync(mem);
                return bmp;
            });
        }
        catch
        {
            return null;
        }
    }

    private Task<T> RunOnUiAsync<T>(Func<Task<T>> action)
    {
        var dispatcher = _dispatcher ?? throw new InvalidOperationException("FilePreviewService must be initialized with a DispatcherQueue.");
        if (dispatcher.HasThreadAccess)
            return action();

        var tcs = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        if (!dispatcher.TryEnqueue(async () =>
        {
            try
            {
                var result = await action();
                tcs.SetResult(result);
            }
            catch (Exception ex)
            {
                tcs.SetException(ex);
            }
        }))
        {
            tcs.SetException(new InvalidOperationException("Unable to enqueue work to DispatcherQueue."));
        }

        return tcs.Task;
    }
}
