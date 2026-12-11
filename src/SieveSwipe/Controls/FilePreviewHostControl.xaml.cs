using System.Runtime.InteropServices.WindowsRuntime;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using SieveSwipe.Core.Services;
using SieveSwipe.Services;
using Windows.Media.Core;
using Windows.Media.Playback;
using Windows.Storage;
using Windows.Storage.Streams;

namespace SieveSwipe.Controls;

public sealed partial class FilePreviewHostControl : UserControl
{
    private MediaPlayer? _activeMediaPlayer;
    private string? _pendingHtmlContent;
    private int _displayVersion; // bumped whenever the shown file changes, so late async work can bail out

    public FilePreviewHostControl()
    {
        InitializeComponent();
        Unloaded += (_, _) => ReleaseActiveResources();
    }

    public void ShowLoading()
    {
        ReleaseActiveResources();
        CollapseAllPanels();
        LoadingPanel.Visibility = Visibility.Visible;
    }

    public async Task DisplayPayloadAsync(PreviewPayload payload)
    {
        ReleaseActiveResources();
        CollapseAllPanels();

        switch (payload)
        {
            case ImagePreviewPayload img:
                PreviewImage.Source = img.Image;
                if (!string.IsNullOrWhiteSpace(img.DimensionsHint))
                {
                    ImageHintText.Text = img.DimensionsHint;
                    ImageHintBadge.Visibility = Visibility.Visible;
                }
                else
                {
                    ImageHintBadge.Visibility = Visibility.Collapsed;
                }
                ImageContainer.Visibility = Visibility.Visible;
                break;

            case SvgPreviewPayload svg:
                await ShowSvgAsync(svg);
                break;

            case MediaPreviewPayload media:
                await ShowMediaAsync(media);
                break;

            case PdfPreviewPayload pdf:
                ShowPdf(pdf);
                break;

            case TextCodePreviewPayload text:
                ShowTextCode(text);
                break;

            case RtfPreviewPayload rtf:
                await ShowRtfAsync(rtf);
                break;

            case OfficePreviewPayload office:
                ShowOffice(office);
                break;

            case ArchivePreviewPayload archive:
                ShowArchive(archive);
                break;

            case EpubPreviewPayload epub:
                ShowEpub(epub);
                break;

            case ExecutablePreviewPayload exe:
                ShowExecutable(exe);
                break;

            case Mesh3DPreviewPayload mesh:
                ShowMesh3D(mesh);
                break;

            case CadStepPreviewPayload step:
                ShowCadStep(step);
                break;

            case FallbackShellPreviewPayload fallback:
                ShowFallback(fallback);
                break;
        }
    }

    /// <summary>
    /// Pauses any active audio/video playback without clearing or hiding the in-app preview.
    /// </summary>
    public void PauseActiveMedia()
    {
        try
        {
            _activeMediaPlayer?.Pause();
        }
        catch
        {

        }
    }

    /// <summary>
    /// Stops and disposes any active MediaPlayer or WebView state so files are never locked on disk.
    /// </summary>
    public void ReleaseActiveResources()
    {
        _displayVersion++;
        if (_activeMediaPlayer is not null)
        {
            try
            {
                _activeMediaPlayer.Pause();
                var source = _activeMediaPlayer.Source as IDisposable;
                _activeMediaPlayer.Source = null;
                source?.Dispose();
                MediaPlayerHost.SetMediaPlayer(null);
                _activeMediaPlayer.Dispose();
            }
            catch
            {
                // Best-effort media cleanup
            }
            finally
            {
                _activeMediaPlayer = null;
            }
        }

        PreviewImage.Source = null;
        PdfPagesStack.Children.Clear();
        PreviewRichText.Blocks.Clear();
        StructuredItemsStack.Children.Clear();
        VisualMetaDetailsStack.Children.Clear();
        VisualMetaImage.Source = null;
        _pendingHtmlContent = null;
        SafeHtmlWebView.Visibility = Visibility.Collapsed;
        SvgContainer.Visibility = Visibility.Collapsed;
    }

    private void CollapseAllPanels()
    {
        LoadingPanel.Visibility = Visibility.Collapsed;
        ImageContainer.Visibility = Visibility.Collapsed;
        SvgContainer.Visibility = Visibility.Collapsed;
        MediaContainer.Visibility = Visibility.Collapsed;
        PdfContainer.Visibility = Visibility.Collapsed;
        TextContainer.Visibility = Visibility.Collapsed;
        RtfContainer.Visibility = Visibility.Collapsed;
        StructuredContainer.Visibility = Visibility.Collapsed;
        VisualMetaContainer.Visibility = Visibility.Collapsed;
    }

    private async Task ShowSvgAsync(SvgPreviewPayload svg)
    {
        int version = _displayVersion;
        try
        {
            await SvgWebView.EnsureCoreWebView2Async();
            if (version != _displayVersion)
                return;
            BlockNetwork(SvgWebView.CoreWebView2);
            SvgWebView.CoreWebView2.Settings.IsScriptEnabled = false;
            SvgWebView.CoreWebView2.Settings.AreDefaultScriptDialogsEnabled = false;
            SvgWebView.CoreWebView2.Settings.AreDevToolsEnabled = false;

            bool dark = ActualTheme == ElementTheme.Dark ||
                        (ActualTheme == ElementTheme.Default && Application.Current.RequestedTheme == ApplicationTheme.Dark);
            string bg = dark ? "#1C1E24" : "#F8FAFC";

            string html = $$"""
                <!DOCTYPE html>
                <html>
                <head>
                  <meta charset="utf-8" />
                  <style>
                    html, body { margin:0; padding:0; width:100%; height:100%; background:{{bg}}; display:flex; align-items:center; justify-content:center; overflow:hidden; }
                    svg { max-width:92%; max-height:92%; width:auto; height:auto; }
                  </style>
                </head>
                <body>{{svg.SvgMarkup}}</body>
                </html>
                """;

            SvgWebView.NavigateToString(html);
            SvgContainer.Visibility = Visibility.Visible;
        }
        catch
        {
            if (svg.FallbackImage is not null)
            {
                PreviewImage.Source = svg.FallbackImage;
                ImageHintText.Text = "SVG image";
                ImageHintBadge.Visibility = Visibility.Visible;
                ImageContainer.Visibility = Visibility.Visible;
            }
        }
    }

    private async Task ShowMediaAsync(MediaPreviewPayload media)
    {
        int version = _displayVersion;
        MediaContainer.Visibility = Visibility.Visible;
        AudioArtPanel.Visibility = media.IsVideo ? Visibility.Collapsed : Visibility.Visible;
        MediaPlayerHost.Visibility = Visibility.Visible;

        try
        {
            var file = await StorageFile.GetFileFromPathAsync(media.FilePath);
            if (version != _displayVersion)
                return;
            var player = new MediaPlayer
            {
                AutoPlay = true,
                IsMuted = MuteToggleButton.IsChecked == true,
                IsLoopingEnabled = false,
                Source = MediaSource.CreateFromStorageFile(file)
            };

            _activeMediaPlayer = player;
            MediaPlayerHost.SetMediaPlayer(player);
        }
        catch
        {
            AudioArtPanel.Visibility = Visibility.Visible;
        }
    }

    private void ShowPdf(PdfPreviewPayload pdf)
    {
        PdfContainer.Visibility = Visibility.Visible;
        PdfPagesStack.Children.Clear();

        if (!string.IsNullOrEmpty(pdf.ErrorMessage) || pdf.RenderedPages.Count == 0)
        {
            PdfHeaderText.Text = $"PDF Preview unavailable: {pdf.ErrorMessage ?? "No pages rendered"}";
            return;
        }

        PdfHeaderText.Text = pdf.TotalPageCount > pdf.RenderedPages.Count
            ? $"Showing first {pdf.RenderedPages.Count} of {pdf.TotalPageCount} pages"
            : $"{pdf.TotalPageCount} page(s)";

        foreach (var pageBmp in pdf.RenderedPages)
        {
            var border = new Border
            {
                CornerRadius = new CornerRadius(6),
                BorderThickness = new Thickness(1),
                BorderBrush = (Brush)Application.Current.Resources["CardStrokeColorDefaultBrush"],
                Child = new Image
                {
                    Source = pageBmp,
                    Stretch = Stretch.Uniform,
                    MaxWidth = 680
                }
            };
            PdfPagesStack.Children.Add(border);
        }
    }

    private void ShowTextCode(TextCodePreviewPayload text)
    {
        TextContainer.Visibility = Visibility.Visible;
        RichTextScroller.Visibility = Visibility.Visible;
        SafeHtmlWebView.Visibility = Visibility.Collapsed;
        HtmlRenderToggle.IsChecked = false;

        if (text.IsBinary)
        {
            TextHeaderLabel.Text = "Binary file, no text preview";
            PreviewRichText.Blocks.Clear();
            return;
        }

        var truncNote = text.IsTruncated ? " (first 100 lines)" : "";
        TextHeaderLabel.Text = $"{text.DisplayedLines} {(text.DisplayedLines == 1 ? "line" : "lines")}{truncNote}";

        _pendingHtmlContent = text.IsHtml ? text.Content : null;
        HtmlRenderToggle.Visibility = text.IsHtml ? Visibility.Visible : Visibility.Collapsed;

        PreviewRichText.TextWrapping = text.IsMarkdown ? TextWrapping.Wrap : TextWrapping.NoWrap;
        RichTextPreviewRenderer.Render(
            PreviewRichText,
            text.Content,
            text.Extension,
            text.IsMarkdown,
            ActualTheme);
    }

    private async Task ShowRtfAsync(RtfPreviewPayload rtf)
    {
        RtfContainer.Visibility = Visibility.Visible;
        try
        {
            using var mem = new InMemoryRandomAccessStream();
            await mem.WriteAsync(rtf.RtfBytes.AsBuffer());
            mem.Seek(0);

            RtfPreviewBox.IsReadOnly = false;
            RtfPreviewBox.Document.LoadFromStream(TextSetOptions.FormatRtf, mem);
            RtfPreviewBox.IsReadOnly = true;
        }
        catch
        {
            RtfPreviewBox.IsReadOnly = false;
            RtfPreviewBox.Document.SetText(TextSetOptions.None, "Unable to parse RTF document.");
            RtfPreviewBox.IsReadOnly = true;
        }
    }

    private void ShowOffice(OfficePreviewPayload office)
    {
        StructuredContainer.Visibility = Visibility.Visible;
        StructuredThumb.Source = office.ShellThumbnail;
        StructuredThumb.Visibility = office.ShellThumbnail is not null ? Visibility.Visible : Visibility.Collapsed;

        StructuredTitle.Text = string.IsNullOrWhiteSpace(office.Data.Title)
            ? office.Data.DocumentKind
            : office.Data.Title;
        StructuredSubtitle.Text = string.IsNullOrWhiteSpace(office.Data.Author)
            ? office.Data.StatsSummary
            : $"{office.Data.StatsSummary}, Author: {office.Data.Author}";

        StructuredItemsStack.Children.Clear();

        if (!string.IsNullOrWhiteSpace(office.Data.ErrorMessage))
        {
            AddSectionCard("Note", office.Data.ErrorMessage);
        }

        if (office.Data.Sections.Count == 0 && office.ShellThumbnail is not null)
        {
            AddSectionCard("Document Preview", "Thumbnail shown above.");
        }
        else
        {
            foreach (var sec in office.Data.Sections)
                AddSectionCard(sec.Heading, sec.Body);
        }
    }

    private void ShowArchive(ArchivePreviewPayload archive)
    {
        StructuredContainer.Visibility = Visibility.Visible;
        StructuredThumb.Visibility = Visibility.Collapsed;

        var d = archive.Data;
        StructuredTitle.Text = $"{d.FormatName}, {d.TotalFileCount:N0} files, {d.TotalDirectoryCount:N0} folders";
        StructuredSubtitle.Text = $"Uncompressed: {d.FormattedTotalUncompressed}, Compressed: {d.FormattedTotalCompressed}";

        StructuredItemsStack.Children.Clear();
        if (!string.IsNullOrWhiteSpace(archive.ErrorMessage))
        {
            AddSectionCard("Archive Warning", archive.ErrorMessage);
            return;
        }

        foreach (var entry in d.Entries)
        {
            var row = new Grid { ColumnSpacing = 10, Padding = new Thickness(8, 5, 8, 5) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var icon = new FontIcon
            {
                Glyph = entry.IsDirectory ? "\uE8B7" : "\uE8A5",
                FontSize = 14
            };
            Grid.SetColumn(icon, 0);

            var name = new TextBlock
            {
                Text = entry.EntryPath,
                TextTrimming = TextTrimming.CharacterEllipsis,
                FontFamily = new FontFamily("Cascadia Code, Consolas"),
                FontSize = 12
            };
            Grid.SetColumn(name, 1);

            var size = new TextBlock
            {
                Text = entry.FormattedSize,
                FontSize = 12,
                Opacity = 0.75
            };
            Grid.SetColumn(size, 2);

            row.Children.Add(icon);
            row.Children.Add(name);
            row.Children.Add(size);
            StructuredItemsStack.Children.Add(row);
        }

        if (d.IsTruncated)
        {
            StructuredItemsStack.Children.Add(new TextBlock
            {
                Text = "More files not shown",
                FontSize = 12,
                Opacity = 0.75,
                Margin = new Thickness(8, 4, 0, 0)
            });
        }
    }

    private void ShowEpub(EpubPreviewPayload epub)
    {
        StructuredContainer.Visibility = Visibility.Visible;
        StructuredThumb.Visibility = Visibility.Collapsed;

        var d = epub.Data;
        StructuredTitle.Text = string.IsNullOrWhiteSpace(d.Title) ? "EPUB E-Book" : d.Title;
        StructuredSubtitle.Text = string.IsNullOrWhiteSpace(d.Author)
            ? $"{d.ChapterCount} chapters"
            : $"By {d.Author}, {d.ChapterCount} chapters";

        StructuredItemsStack.Children.Clear();
        if (!string.IsNullOrWhiteSpace(d.ErrorMessage))
        {
            AddSectionCard("EPUB Warning", d.ErrorMessage);
            return;
        }

        foreach (var ch in d.Chapters)
            AddSectionCard(ch.Title, ch.Excerpt);
    }

    private void ShowExecutable(ExecutablePreviewPayload exe)
    {
        VisualMetaContainer.Visibility = Visibility.Visible;
        VisualMetaImage.Source = exe.ShellIcon;

        var m = exe.Metadata;
        VisualMetaDetailsStack.Children.Clear();
        AddMetaRow("Architecture", m.Architecture);
        if (!string.IsNullOrWhiteSpace(m.ProductName)) AddMetaRow("Product", m.ProductName);
        if (!string.IsNullOrWhiteSpace(m.FileDescription)) AddMetaRow("Description", m.FileDescription);
        if (!string.IsNullOrWhiteSpace(m.FileVersion)) AddMetaRow("File Version", m.FileVersion);
        if (!string.IsNullOrWhiteSpace(m.CompanyName)) AddMetaRow("Publisher", m.CompanyName);
        if (!string.IsNullOrWhiteSpace(m.Copyright)) AddMetaRow("Copyright", m.Copyright);
    }

    private void ShowMesh3D(Mesh3DPreviewPayload mesh)
    {
        VisualMetaContainer.Visibility = Visibility.Visible;
        VisualMetaImage.Source = mesh.RenderedPreview;

        var d = mesh.Data;
        VisualMetaDetailsStack.Children.Clear();
        AddMetaRow("Format", d.FormatName);
        AddMetaRow("Triangles", $"{d.TriangleCount:N0}");
        AddMetaRow("Vertices", $"{d.VertexCount:N0}");
        AddMetaRow("Bounding Box", d.BoundingBoxSummary);
        if (!string.IsNullOrWhiteSpace(d.ErrorMessage))
            AddMetaRow("Note", d.ErrorMessage);
    }

    private void ShowCadStep(CadStepPreviewPayload step)
    {
        VisualMetaContainer.Visibility = Visibility.Visible;
        VisualMetaImage.Source = step.ShellThumbnail;

        var d = step.Data;
        VisualMetaDetailsStack.Children.Clear();
        AddMetaRow("Format", "STEP ISO-10303 CAD");
        AddMetaRow("Entities", $"{d.EntityCount:N0}");
        if (!string.IsNullOrWhiteSpace(d.Schema)) AddMetaRow("Schema", d.Schema);
        if (!string.IsNullOrWhiteSpace(d.Description)) AddMetaRow("Description", d.Description);
        if (!string.IsNullOrWhiteSpace(d.OriginatingSystem)) AddMetaRow("CAD System", d.OriginatingSystem);
        if (!string.IsNullOrWhiteSpace(d.Author)) AddMetaRow("Author", d.Author);
    }

    private void ShowFallback(FallbackShellPreviewPayload fallback)
    {
        VisualMetaContainer.Visibility = Visibility.Visible;
        VisualMetaImage.Source = fallback.ShellThumbnail;

        VisualMetaDetailsStack.Children.Clear();
        AddMetaRow("Preview Mode", "Thumbnail");
        AddMetaRow("Details", fallback.SummaryMessage);
    }

    private void AddSectionCard(string heading, string body)
    {
        var border = new Border
        {
            Padding = new Thickness(12),
            CornerRadius = new CornerRadius(8),
            Background = (Brush)Application.Current.Resources["CardBackgroundFillColorDefaultBrush"],
            BorderBrush = (Brush)Application.Current.Resources["CardStrokeColorDefaultBrush"],
            BorderThickness = new Thickness(1)
        };

        var stack = new StackPanel { Spacing = 4 };
        stack.Children.Add(new TextBlock
        {
            Text = heading,
            Style = (Style)Application.Current.Resources["BodyStrongTextBlockStyle"]
        });
        stack.Children.Add(new TextBlock
        {
            Text = body,
            TextWrapping = TextWrapping.Wrap,
            Style = (Style)Application.Current.Resources["BodyTextBlockStyle"],
            Opacity = 0.75
        });

        border.Child = stack;
        StructuredItemsStack.Children.Add(border);
    }

    private void AddMetaRow(string label, string value)
    {
        var grid = new Grid { ColumnSpacing = 12 };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(130) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        var lbl = new TextBlock
        {
            Text = label,
            Style = (Style)Application.Current.Resources["CaptionTextBlockStyle"],
            Opacity = 0.75
        };
        Grid.SetColumn(lbl, 0);

        var val = new TextBlock
        {
            Text = value,
            TextWrapping = TextWrapping.Wrap,
            Style = (Style)Application.Current.Resources["BodyTextBlockStyle"]
        };
        Grid.SetColumn(val, 1);

        grid.Children.Add(lbl);
        grid.Children.Add(val);
        VisualMetaDetailsStack.Children.Add(grid);
    }

    private readonly HashSet<Microsoft.Web.WebView2.Core.CoreWebView2> _networkBlocked = new();

    /// <summary>Previewed files must not phone home (tracking pixels, remote CSS) or navigate away.</summary>
    private void BlockNetwork(Microsoft.Web.WebView2.Core.CoreWebView2 core)
    {
        if (!_networkBlocked.Add(core))
            return;

        foreach (var pattern in new[] { "http://*", "https://*", "file://*" })
            core.AddWebResourceRequestedFilter(pattern, Microsoft.Web.WebView2.Core.CoreWebView2WebResourceContext.All);
        core.WebResourceRequested += (s, e) =>
            e.Response = s.Environment.CreateWebResourceResponse(null, 403, "Blocked", "");
        core.NavigationStarting += (_, e) =>
            e.Cancel = !e.Uri.StartsWith("data:", StringComparison.OrdinalIgnoreCase) && e.Uri != "about:blank";
        core.FrameNavigationStarting += (_, e) => e.Cancel = true;
        core.DownloadStarting += (_, e) => e.Cancel = true;
        core.LaunchingExternalUriScheme += (_, e) => e.Cancel = true;
        core.NewWindowRequested += (_, e) => e.Handled = true;
    }

    private void MuteToggleButton_Click(object sender, RoutedEventArgs e)
    {
        if (_activeMediaPlayer is not null)
            _activeMediaPlayer.IsMuted = MuteToggleButton.IsChecked == true;
    }

    private async void HtmlRenderToggle_Click(object sender, RoutedEventArgs e)
    {
        if (HtmlRenderToggle.IsChecked == true && !string.IsNullOrEmpty(_pendingHtmlContent))
        {
            try
            {
                int version = _displayVersion;
                await SafeHtmlWebView.EnsureCoreWebView2Async();
                if (version != _displayVersion)
                    return;
                BlockNetwork(SafeHtmlWebView.CoreWebView2);
                // Strictly offline & script-disabled for safety
                SafeHtmlWebView.CoreWebView2.Settings.IsScriptEnabled = false;
                SafeHtmlWebView.CoreWebView2.Settings.AreDefaultScriptDialogsEnabled = false;
                SafeHtmlWebView.CoreWebView2.Settings.AreDevToolsEnabled = false;
                SafeHtmlWebView.NavigateToString(_pendingHtmlContent);
                RichTextScroller.Visibility = Visibility.Collapsed;
                SafeHtmlWebView.Visibility = Visibility.Visible;
            }
            catch
            {
                HtmlRenderToggle.IsChecked = false;
                RichTextScroller.Visibility = Visibility.Visible;
                SafeHtmlWebView.Visibility = Visibility.Collapsed;
            }
        }
        else
        {
            SafeHtmlWebView.Visibility = Visibility.Collapsed;
            RichTextScroller.Visibility = Visibility.Visible;
        }
    }
}
