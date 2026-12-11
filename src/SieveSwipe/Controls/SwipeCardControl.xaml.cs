using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using SieveSwipe.Core.Models;
using SieveSwipe.Services;
using Windows.Foundation;

namespace SieveSwipe.Controls;

public sealed partial class SwipeCardControl : UserControl
{
    private const double DragDeadzone = 8.0;
    private const double HorizontalCommitThreshold = 130.0;
    private const double VerticalSkipThreshold = 110.0;

    private bool _isPointerDown;
    private bool _isDragging;
    private bool _isAnimatingOut;
    private uint _activePointerId;
    private Point _dragStart;
    private double _currentDx;
    private double _currentDy;

    public event EventHandler<SwipeDecision>? Swiped;
    public event EventHandler? QuickLookRequested;
    public event EventHandler? OpenDefaultAppRequested;

    public SwipeCardControl()
    {
        InitializeComponent();
    }

    public bool IsQuickLookAvailable
    {
        get => QuickLookButton.Visibility == Visibility.Visible;
        set => QuickLookButton.Visibility = value ? Visibility.Visible : Visibility.Collapsed;
    }

    public FilePreviewHostControl PreviewControl => PreviewHost;

    public void BindMetadata(FileItem item)
    {
        ResetVisualState();
        FileNameText.Text = item.FileName;
        FilePathText.Text = item.RelativePath;
        ExtensionBadgeText.Text = item.ExtensionBadge;
        TypeLabelText.Text = item.TypeLabel;
        FileSizeText.Text = item.FormattedSize;
        ModifiedDateText.Text = item.FormattedModifiedDate;
        CategoryIcon.Glyph = GetCategoryGlyph(item.Category);
    }

    public void ShowLoading() => PreviewHost.ShowLoading();

    public Task DisplayPayloadAsync(PreviewPayload payload) => PreviewHost.DisplayPayloadAsync(payload);

    public void PauseActiveMedia() => PreviewHost.PauseActiveMedia();

    public void ReleaseActiveResources() => PreviewHost.ReleaseActiveResources();

    public async Task AnimateSwipeAsync(SwipeDecision decision)
    {
        if (_isAnimatingOut)
            return;

        _isAnimatingOut = true;
        UpdateOverlayOpacity(decision, 1.0);

        double targetX = decision switch
        {
            SwipeDecision.Keep => 680,
            SwipeDecision.Delete => -680,
            _ => 0
        };
        double targetY = decision == SwipeDecision.Skip ? -560 : 40;
        double targetAngle = decision switch
        {
            SwipeDecision.Keep => 14,
            SwipeDecision.Delete => -14,
            _ => 0
        };

        await RunTransformStoryboardAsync(targetX, targetY, targetAngle, targetOpacity: 0.0, durationMs: 185, useBackEase: false);
        _isAnimatingOut = false;
    }

    public async void PlayUndoEntranceAnimation()
    {
        CardTransform.TranslateX = 0;
        CardTransform.TranslateY = -48;
        CardTransform.Rotation = 0;
        CardRoot.Opacity = 0.0;
        ClearOverlays();

        await RunTransformStoryboardAsync(0, 0, 0, targetOpacity: 1.0, durationMs: 210, useBackEase: true);
    }

    public void ResetVisualState()
    {
        _isPointerDown = false;
        _isDragging = false;
        _isAnimatingOut = false;
        _currentDx = 0;
        _currentDy = 0;

        CardTransform.TranslateX = 0;
        CardTransform.TranslateY = 0;
        CardTransform.Rotation = 0;
        CardRoot.Opacity = 1.0;
        ClearOverlays();
    }

    private void CardRoot_PointerPressed(object sender, PointerRoutedEventArgs e)
    {
        if (_isAnimatingOut || IsInteractiveChild(e.OriginalSource as DependencyObject))
            return;

        var point = e.GetCurrentPoint(this);
        if (e.Pointer.PointerDeviceType == Microsoft.UI.Input.PointerDeviceType.Mouse && !point.Properties.IsLeftButtonPressed)
            return;

        _isPointerDown = true;
        _isDragging = false;
        _activePointerId = e.Pointer.PointerId;
        _dragStart = point.Position;
        _currentDx = 0;
        _currentDy = 0;
    }

    private void CardRoot_PointerMoved(object sender, PointerRoutedEventArgs e)
    {
        if (!_isPointerDown || e.Pointer.PointerId != _activePointerId || _isAnimatingOut)
            return;

        var pos = e.GetCurrentPoint(this).Position;
        double dx = pos.X - _dragStart.X;
        double dy = pos.Y - _dragStart.Y;

        if (!_isDragging)
        {
            if (Math.Sqrt(dx * dx + dy * dy) < DragDeadzone)
                return;

            _isDragging = true;
            CardRoot.CapturePointer(e.Pointer);
        }

        _currentDx = dx;
        _currentDy = dy;

        CardTransform.TranslateX = dx;
        CardTransform.TranslateY = dy * 0.75;
        CardTransform.Rotation = Math.Clamp(dx * 0.035, -14.0, 14.0);

        UpdateOverlaysFromDrag(dx, dy);
    }

    private async void CardRoot_PointerReleased(object sender, PointerRoutedEventArgs e)
    {
        if (!_isPointerDown || e.Pointer.PointerId != _activePointerId)
            return;

        await FinishDragAsync(e.Pointer);
    }

    private async void CardRoot_PointerCaptureLost(object sender, PointerRoutedEventArgs e)
    {
        if (_isDragging && !_isAnimatingOut)
            await SnapBackAsync();

        _isPointerDown = false;
        _isDragging = false;
    }

    private async void CardRoot_PointerCanceled(object sender, PointerRoutedEventArgs e)
    {
        if (_isDragging && !_isAnimatingOut)
            await SnapBackAsync();

        _isPointerDown = false;
        _isDragging = false;
    }

    private async Task FinishDragAsync(Pointer pointer)
    {
        bool wasDragging = _isDragging;
        double dx = _currentDx;
        double dy = _currentDy;

        _isPointerDown = false;
        _isDragging = false;
        try { CardRoot.ReleasePointerCapture(pointer); } catch { }

        if (!wasDragging || _isAnimatingOut)
            return;

        var decision = EvaluateDecision(dx, dy);
        if (decision is { } chosen)
        {
            await AnimateSwipeAsync(chosen);
            Swiped?.Invoke(this, chosen);
        }
        else
        {
            await SnapBackAsync();
        }
    }

    private static SwipeDecision? EvaluateDecision(double dx, double dy)
    {
        if (dx > HorizontalCommitThreshold && dx >= Math.Abs(dy) * 0.75)
            return SwipeDecision.Keep;

        if (dx < -HorizontalCommitThreshold && -dx >= Math.Abs(dy) * 0.75)
            return SwipeDecision.Delete;

        if (dy < -VerticalSkipThreshold && -dy > Math.Abs(dx))
            return SwipeDecision.Skip;

        return null;
    }

    private void UpdateOverlaysFromDrag(double dx, double dy)
    {
        ClearOverlays();

        if (dx > 0 && dx >= Math.Abs(dy) * 0.75)
        {
            double strength = Math.Clamp((dx - 20.0) / (HorizontalCommitThreshold - 20.0), 0.0, 1.0);
            UpdateOverlayOpacity(SwipeDecision.Keep, strength);
        }
        else if (dx < 0 && -dx >= Math.Abs(dy) * 0.75)
        {
            double strength = Math.Clamp((-dx - 20.0) / (HorizontalCommitThreshold - 20.0), 0.0, 1.0);
            UpdateOverlayOpacity(SwipeDecision.Delete, strength);
        }
        else if (dy < 0 && -dy > Math.Abs(dx))
        {
            double strength = Math.Clamp((-dy - 20.0) / (VerticalSkipThreshold - 20.0), 0.0, 1.0);
            UpdateOverlayOpacity(SwipeDecision.Skip, strength);
        }
    }

    private void UpdateOverlayOpacity(SwipeDecision decision, double opacity)
    {
        KeepStamp.Opacity = decision == SwipeDecision.Keep ? opacity : 0;
        KeepTintBorder.Opacity = decision == SwipeDecision.Keep ? opacity : 0;

        DeleteStamp.Opacity = decision == SwipeDecision.Delete ? opacity : 0;
        DeleteTintBorder.Opacity = decision == SwipeDecision.Delete ? opacity : 0;

        SkipStamp.Opacity = decision == SwipeDecision.Skip ? opacity : 0;
        SkipTintBorder.Opacity = decision == SwipeDecision.Skip ? opacity : 0;
    }

    private void ClearOverlays()
    {
        KeepStamp.Opacity = 0;
        KeepTintBorder.Opacity = 0;
        DeleteStamp.Opacity = 0;
        DeleteTintBorder.Opacity = 0;
        SkipStamp.Opacity = 0;
        SkipTintBorder.Opacity = 0;
    }

    private async Task SnapBackAsync()
    {
        ClearOverlays();
        await RunTransformStoryboardAsync(0, 0, 0, targetOpacity: 1.0, durationMs: 220, useBackEase: true);
    }

    private Task RunTransformStoryboardAsync(
        double targetX,
        double targetY,
        double targetRotation,
        double targetOpacity,
        int durationMs,
        bool useBackEase)
    {
        var tcs = new TaskCompletionSource();
        var duration = TimeSpan.FromMilliseconds(durationMs);

        EasingFunctionBase easing = useBackEase
            ? new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.35 }
            : new CubicEase { EasingMode = EasingMode.EaseOut };

        var sb = new Storyboard();

        var animX = new DoubleAnimation { To = targetX, Duration = duration, EasingFunction = easing };
        Storyboard.SetTarget(animX, CardTransform);
        Storyboard.SetTargetProperty(animX, nameof(CompositeTransform.TranslateX));

        var animY = new DoubleAnimation { To = targetY, Duration = duration, EasingFunction = easing };
        Storyboard.SetTarget(animY, CardTransform);
        Storyboard.SetTargetProperty(animY, nameof(CompositeTransform.TranslateY));

        var animRot = new DoubleAnimation { To = targetRotation, Duration = duration, EasingFunction = easing };
        Storyboard.SetTarget(animRot, CardTransform);
        Storyboard.SetTargetProperty(animRot, nameof(CompositeTransform.Rotation));

        var animOpacity = new DoubleAnimation
        {
            To = targetOpacity,
            Duration = duration,
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        };
        Storyboard.SetTarget(animOpacity, CardRoot);
        Storyboard.SetTargetProperty(animOpacity, nameof(UIElement.Opacity));

        sb.Children.Add(animX);
        sb.Children.Add(animY);
        sb.Children.Add(animRot);
        sb.Children.Add(animOpacity);

        sb.Completed += (_, _) =>
        {
            sb.Stop();
            CardTransform.TranslateX = targetX;
            CardTransform.TranslateY = targetY;
            CardTransform.Rotation = targetRotation;
            CardRoot.Opacity = targetOpacity;
            tcs.TrySetResult();
        };

        sb.Begin();
        return tcs.Task;
    }

    private static bool IsInteractiveChild(DependencyObject? source)
    {
        while (source is not null)
        {
            if (source is ButtonBase or ScrollBar or Slider or TextBox or RichEditBox or WebView2)
                return true;

            source = VisualTreeHelper.GetParent(source);
        }

        return false;
    }

    private void QuickLookButton_Click(object sender, RoutedEventArgs e) =>
        QuickLookRequested?.Invoke(this, EventArgs.Empty);

    private void DefaultAppButton_Click(object sender, RoutedEventArgs e) =>
        OpenDefaultAppRequested?.Invoke(this, EventArgs.Empty);

    private static string GetCategoryGlyph(FileCategory category) => category switch
    {
        FileCategory.Image or FileCategory.Svg or FileCategory.RawOrModernImage => "\uE91B",
        FileCategory.Video => "\uE714",
        FileCategory.Audio => "\uE8D6",
        FileCategory.Pdf => "\uEA90",
        FileCategory.Markdown or FileCategory.Rtf or FileCategory.OfficeDocument => "\uE8A5",
        FileCategory.MarkupConfig or FileCategory.TextCode => "\uE943",
        FileCategory.Archive => "\uF012",
        FileCategory.Epub => "\uE82D",
        FileCategory.Executable => "\uE756",
        FileCategory.Mesh3D or FileCategory.CadStep => "\uF158",
        _ => "\uE7C3"
    };
}
