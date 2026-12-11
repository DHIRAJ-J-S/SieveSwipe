using System.Runtime.InteropServices;
using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using SieveSwipe.Core.Models;
using SieveSwipe.Core.Services;
using SieveSwipe.Core.Services.Parsers;
using SkiaSharp;
using Svg;
using Svg.Skia;
using TheArtOfDev.HtmlRenderer.Avalonia;

namespace SieveSwipe.Linux;

/// <summary>A loaded preview. Loading happens off the UI thread, ToControl on it. Dispose frees the images.</summary>
internal sealed class PreviewContent(Func<Control> build, params Bitmap?[] images) : IDisposable
{
    private const long MaxImagePixels = 100_000_000;
    private const long MaxImageBytes = 200L * 1024 * 1024;
    private const long MaxPdfBytes = 200L * 1024 * 1024;
    private const long MaxParsedBytes = 100L * 1024 * 1024; // read fully into memory
    private const int MaxPdfPages = 5;
    private const int MaxRtfBytes = 512 * 1024;

    private static readonly Lock PdfLock = new(); // PDFium is not thread safe

    static PreviewContent()
    {
        // A previewed file must not read other files or contact the network.
        SvgDocument.ResolveExternalImages = ExternalType.None;
        SvgDocument.ResolveExternalElements = ExternalType.None;
        SvgDocument.ResolveExternalXmlEntites = ExternalType.None;
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance); // RTF
    }

    public Control ToControl() => build();

    public void Dispose()
    {
        foreach (var image in images)
            image?.Dispose();
    }

    public static Task<PreviewContent> LoadAsync(FileItem item, bool dark) => Task.Run(() =>
    {
        try
        {
            // Also keeps us from opening pipes, which would block.
            if (item.SizeBytes == 0)
                return Note("Empty file");

            long maxBytes = item.Category switch
            {
                FileCategory.Svg => 1024 * 1024,
                FileCategory.OfficeDocument or FileCategory.Epub or FileCategory.Mesh3D or FileCategory.CadStep => MaxParsedBytes,
                FileCategory.Image => MaxImageBytes,
                FileCategory.Pdf => MaxPdfBytes,
                _ => long.MaxValue
            };
            if (item.SizeBytes > maxBytes)
                return Fallback(item, "This file is too large to preview");

            return item.Category switch
            {
                FileCategory.Image => Picture(item),
                FileCategory.RawOrModernImage => Fallback(item, "This computer can't make a thumbnail for this image type"),
                FileCategory.Svg => Svg(item.FullPath),
                FileCategory.Video or FileCategory.Audio => new(() => new MediaView(item.FullPath, item.Category == FileCategory.Video)),
                FileCategory.Pdf => Pdf(item.FullPath),
                FileCategory.Rtf => Rtf(item.FullPath),
                FileCategory.OfficeDocument => Office(item.FullPath),
                FileCategory.Epub => Epub(item.FullPath),
                FileCategory.Archive => Archive(item.FullPath),
                FileCategory.Executable => Executable(item.FullPath),
                FileCategory.Mesh3D => Mesh(item.FullPath, dark),
                FileCategory.CadStep => Step(item.FullPath),
                FileCategory.OtherFallback => Fallback(item, "No preview for this file type"),
                _ => PlainText(item)
            };
        }
        catch (Exception ex)
        {
            return Note($"Couldn't preview this file: {ex.Message}");
        }
    });

    // Building blocks

    private static PreviewContent Note(string message) => new(() => new TextBlock
    {
        Text = message,
        Opacity = 0.7,
        TextWrapping = TextWrapping.Wrap,
        HorizontalAlignment = HorizontalAlignment.Center,
        VerticalAlignment = VerticalAlignment.Center
    });

    private static Control ImageView(Bitmap image) => new Image { Source = image, StretchDirection = StretchDirection.DownOnly };

    private static Control Scroll(Control child, bool sideways = false) => new ScrollViewer
    {
        HorizontalScrollBarVisibility = sideways ? ScrollBarVisibility.Auto : ScrollBarVisibility.Disabled,
        Content = new Border { Child = child, Padding = new Thickness(0, 0, 16, 16) }
    };

    private static Control Page(string title, string? subtitle, IEnumerable<Control> body)
    {
        var panel = new StackPanel { Spacing = 14 };
        var heading = new StackPanel { Spacing = 2 };
        heading.Children.Add(new TextBlock { Text = title, FontSize = 17, FontWeight = FontWeight.Bold, TextWrapping = TextWrapping.Wrap });
        if (!string.IsNullOrWhiteSpace(subtitle))
            heading.Children.Add(new TextBlock { Text = subtitle, Opacity = 0.7, TextWrapping = TextWrapping.Wrap });
        panel.Children.Add(heading);
        panel.Children.AddRange(body);
        return Scroll(panel);
    }

    private static Control Section(string heading, string body) => new StackPanel
    {
        Spacing = 3,
        Children =
        {
            new TextBlock { Text = heading, FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap },
            new TextBlock { Text = body, TextWrapping = TextWrapping.Wrap, Opacity = 0.8 }
        }
    };

    /// <summary>A picture, if there is one, above a table of details.</summary>
    private static PreviewContent Details(Bitmap? image, params (string Label, string? Value)[] rows) => new(() =>
    {
        var panel = new StackPanel { Spacing = 8 };
        if (image is not null)
            panel.Children.Add(new Border { Height = 280, Child = ImageView(image), Margin = new Thickness(0, 0, 0, 8) });
        foreach (var (label, value) in rows.Where(r => !string.IsNullOrWhiteSpace(r.Value)))
        {
            var text = new TextBlock { Text = value, TextWrapping = TextWrapping.Wrap };
            Grid.SetColumn(text, 1);
            panel.Children.Add(new Grid
            {
                ColumnDefinitions = new("130,*"),
                Children = { new TextBlock { Text = label, Opacity = 0.7 }, text }
            });
        }
        return Scroll(panel);
    }, image);

    private static PreviewContent Fallback(FileItem item, string message) =>
        Thumbnail.TryLoad(item.FullPath) is { } image ? new(() => ImageView(image), image) : Note(message);

    // File types

    private static PreviewContent Picture(FileItem item)
    {
        using var codec = SKCodec.Create(item.FullPath);
        if (codec is null) // TIFF, for one
            return Fallback(item, "Couldn't read this image");
        if ((long)codec.Info.Width * codec.Info.Height > MaxImagePixels)
            return Fallback(item, "This image is too large to preview");

        // Phone photos are often stored sideways with a rotation tag.
        int rotation = codec.EncodedOrigin switch
        {
            SKEncodedOrigin.BottomRight => 180,
            SKEncodedOrigin.RightTop => 90,
            SKEncodedOrigin.LeftBottom => 270,
            _ => 0
        };
        using var stream = File.OpenRead(item.FullPath);
        var bitmap = codec.Info.Width > 1600 ? Bitmap.DecodeToWidth(stream, 1600) : new Bitmap(stream);
        return new(() => new Viewbox
        {
            StretchDirection = StretchDirection.DownOnly,
            Child = new LayoutTransformControl { LayoutTransform = new RotateTransform(rotation), Child = new Image { Source = bitmap } }
        }, bitmap);
    }

    private static PreviewContent Svg(string path)
    {
        using var svg = new SKSvg();
        using var stream = File.OpenRead(path);
        if (svg.Load(stream) is not { } picture || picture.CullRect is not { Width: > 0, Height: > 0 } bounds)
            return Note("Couldn't read this image");

        float scale = Math.Min(1200 / bounds.Width, 900 / bounds.Height);
        using var bitmap = new SKBitmap(Math.Max(1, (int)(bounds.Width * scale)), Math.Max(1, (int)(bounds.Height * scale)));
        using (var canvas = new SKCanvas(bitmap))
        {
            canvas.Clear(SKColors.Transparent);
            canvas.Scale(scale);
            canvas.Translate(-bounds.Left, -bounds.Top);
            canvas.DrawPicture(picture);
        }
        var image = ToBitmap(bitmap);
        return new(() => ImageView(image), image);
    }

    private static Bitmap ToBitmap(SKBitmap bitmap)
    {
        using var data = bitmap.Encode(SKEncodedImageFormat.Png, 90);
        using var stream = data.AsStream();
        return new Bitmap(stream);
    }

    private static PreviewContent Pdf(string path)
    {
        var pages = new List<Bitmap>();
        int total;
        lock (PdfLock)
        {
            var bytes = File.ReadAllBytes(path);
#pragma warning disable CA1416 // supported on Linux
            total = PDFtoImage.Conversion.GetPageCount(bytes);
            for (int i = 0; i < Math.Min(total, MaxPdfPages); i++)
            {
                using var page = PDFtoImage.Conversion.ToImage(bytes, i, options: new(Width: 1000, WithAspectRatio: true));
                pages.Add(ToBitmap(page));
            }
#pragma warning restore CA1416
        }

        return new(() =>
        {
            var panel = new StackPanel { Spacing = 12 };
            panel.Children.Add(new TextBlock
            {
                Text = total > pages.Count ? $"First {pages.Count} of {total} pages" : total == 1 ? "1 page" : $"{total} pages",
                Opacity = 0.7
            });
            foreach (var page in pages)
                panel.Children.Add(new Image { Source = page, MaxWidth = 720 });
            return Scroll(panel);
        }, [.. pages]);
    }

    private static PreviewContent PlainText(FileItem item)
    {
        var result = TextAndMarkupParser.ReadPreview(item.FullPath, item.Extension);
        if (result.IsBinary)
            return Note("Binary file, no text preview");

        bool html = item.Extension.ToLowerInvariant() is ".html" or ".htm";
        return new(() =>
        {
            Control Source() => item.Category == FileCategory.Markdown
                ? Scroll(TextRenderer.Markdown(result.Content))
                : Scroll(TextRenderer.Code(result.Content, item.Extension), sideways: true);

            var top = new Grid { ColumnDefinitions = new("*,Auto"), Margin = new Thickness(0, 0, 0, 10) };
            top.Children.Add(new TextBlock
            {
                Text = result.IsTruncated ? $"First {result.DisplayedLines} lines" : result.DisplayedLines == 1 ? "1 line" : $"{result.DisplayedLines} lines",
                Opacity = 0.7,
                VerticalAlignment = VerticalAlignment.Center
            });
            var body = new ContentControl { Content = Source(), HorizontalContentAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Stretch };
            if (html)
            {
                var toggle = new ToggleButton { Content = "Show as page" };
                toggle.IsCheckedChanged += (_, _) => body.Content = toggle.IsChecked == true ? Html(result.Content) : Source();
                Grid.SetColumn(toggle, 1);
                top.Children.Add(toggle);
            }
            DockPanel.SetDock(top, Dock.Top);
            return new DockPanel { Children = { top, body } };
        });
    }

    /// <summary>Renders HTML with no scripts, network or local files. Only pictures inside the document itself are shown.</summary>
    private static Control Html(string html)
    {
        var panel = new HtmlPanel();
        panel.ImageLoad += (_, e) => e.Event.Handled = !e.Event.Src.StartsWith("data:image", StringComparison.OrdinalIgnoreCase);
        panel.StylesheetLoad += (_, e) => e.Event.SetStyleSheet = "";
        panel.LinkClicked += (_, e) => e.Event.Handled = true;
        panel.Text = html;
        return new Border { Background = Brushes.White, CornerRadius = new CornerRadius(8), ClipToBounds = true, Child = panel };
    }

    private static PreviewContent Rtf(string path)
    {
        using var stream = File.OpenRead(path);
        var bytes = new byte[Math.Min(stream.Length, MaxRtfBytes)];
        int read = stream.ReadAtLeast(bytes, bytes.Length, throwOnEndOfStream: false);
        var html = RtfPipe.Rtf.ToHtml(Encoding.Latin1.GetString(bytes, 0, read));
        return new(() => Html(html));
    }

    private static PreviewContent Office(string path)
    {
        var data = OfficeParser.Parse(path);
        var thumbnail = Thumbnail.TryLoad(path);
        return new(() =>
        {
            var body = new List<Control>();
            if (thumbnail is not null)
                body.Add(new Border { Height = 240, Child = ImageView(thumbnail) });
            if (!string.IsNullOrWhiteSpace(data.ErrorMessage))
                body.Add(new TextBlock { Text = data.ErrorMessage, TextWrapping = TextWrapping.Wrap });
            body.AddRange(data.Sections.Select(s => Section(s.Heading, s.Body)));
            return Page(string.IsNullOrWhiteSpace(data.Title) ? data.DocumentKind : data.Title,
                string.IsNullOrWhiteSpace(data.Author) ? data.StatsSummary : $"{data.StatsSummary}, by {data.Author}", body);
        }, thumbnail);
    }

    private static PreviewContent Epub(string path)
    {
        var data = EpubParser.Parse(path);
        if (!string.IsNullOrWhiteSpace(data.ErrorMessage))
            return Note(data.ErrorMessage);
        return new(() => Page(string.IsNullOrWhiteSpace(data.Title) ? "EPUB book" : data.Title,
            string.IsNullOrWhiteSpace(data.Author) ? $"{data.ChapterCount} chapters" : $"By {data.Author}, {data.ChapterCount} chapters",
            data.Chapters.Select(c => Section(c.Title, c.Excerpt))));
    }

    private static PreviewContent Archive(string path)
    {
        var data = ArchiveParser.Parse(path);
        return new(() =>
        {
            var list = new StackPanel { Spacing = 6 };
            foreach (var entry in data.Entries)
            {
                var size = new TextBlock { Text = entry.FormattedSize, Opacity = 0.7 };
                Grid.SetColumn(size, 1);
                list.Children.Add(new Grid
                {
                    ColumnDefinitions = new("*,Auto"),
                    ColumnSpacing = 12,
                    Children = { new TextBlock { Text = entry.EntryPath, TextTrimming = TextTrimming.CharacterEllipsis }, size }
                });
            }
            if (data.IsTruncated)
                list.Children.Add(new TextBlock { Text = "More files not shown", Opacity = 0.7 });
            return Page($"{data.FormatName}, {data.TotalFileCount:N0} files, {data.TotalDirectoryCount:N0} folders",
                $"{data.FormattedTotalUncompressed} unpacked, {data.FormattedTotalCompressed} packed", [list]);
        });
    }

    private static PreviewContent Executable(string path)
    {
        var m = ExecutableParser.Parse(path);
        return Details(Thumbnail.TryLoad(path),
            ("Architecture", m.Architecture), ("Product", m.ProductName), ("Description", m.FileDescription),
            ("File version", m.FileVersion), ("Publisher", m.CompanyName), ("Copyright", m.Copyright));
    }

    private static PreviewContent Mesh(string path, bool dark)
    {
        var mesh = MeshParser.ParseMesh(path);
        Bitmap? image = null;
        if (mesh.SampledTriangles.Count > 0)
        {
            var pixels = GCHandle.Alloc(MeshRasterizer.RenderToBgraPixels(mesh, dark), GCHandleType.Pinned);
            try
            {
                image = new Bitmap(PixelFormat.Bgra8888, AlphaFormat.Opaque, pixels.AddrOfPinnedObject(),
                    new PixelSize(MeshRasterizer.Width, MeshRasterizer.Height), new Vector(96, 96), MeshRasterizer.Width * 4);
            }
            finally
            {
                pixels.Free();
            }
        }
        return Details(image, ("Format", mesh.FormatName), ("Triangles", $"{mesh.TriangleCount:N0}"), ("Vertices", $"{mesh.VertexCount:N0}"),
            ("Size", mesh.BoundingBoxSummary), ("Note", mesh.ErrorMessage));
    }

    private static PreviewContent Step(string path)
    {
        var step = MeshParser.ParseStep(path);
        return Details(Thumbnail.TryLoad(path), ("Format", "STEP CAD"), ("Entities", $"{step.EntityCount:N0}"), ("Schema", step.Schema),
            ("Description", step.Description), ("CAD system", step.OriginatingSystem), ("Author", step.Author));
    }
}
