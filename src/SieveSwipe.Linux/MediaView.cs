using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;

namespace SieveSwipe.Linux;

/// <summary>Plays a video or sound through the desktop's GStreamer. Stops when it leaves the window.</summary>
internal sealed class MediaView : DockPanel
{
    private static bool _muted;

    private readonly string _path;
    private readonly Image _picture = new() { Stretch = Stretch.Uniform };
    private readonly TextBlock _message = new() { TextWrapping = TextWrapping.Wrap, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
    private readonly Button _playButton = new() { Content = "Pause", MinWidth = 88 };
    private readonly Slider _position = new() { Minimum = 0, VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock _time = new() { VerticalAlignment = VerticalAlignment.Center, MinWidth = 90, TextAlignment = TextAlignment.Right };
    private WriteableBitmap? _frame;
    private bool _updating;

    private volatile bool _stop;
    private volatile bool _playing = true;
    private long _seekTo = -1;

    public MediaView(string path, bool isVideo)
    {
        _path = path;
        if (!isVideo)
            _message.Text = "Audio file";
        AutomationProperties.SetName(_position, "Position");

        var mute = new ToggleButton { Content = "Mute", IsChecked = _muted };
        mute.IsCheckedChanged += (_, _) => _muted = mute.IsChecked == true;
        _playButton.Click += (_, _) => SetPlaying(!_playing);
        _position.PropertyChanged += (_, e) =>
        {
            if (e.Property == RangeBase.ValueProperty && !_updating)
                Interlocked.Exchange(ref _seekTo, (long)(_position.Value * 1e9));
        };

        var bar = new Grid { ColumnDefinitions = new("Auto,*,Auto,Auto"), ColumnSpacing = 12, Margin = new Thickness(0, 10, 0, 0) };
        Control[] controls = [_playButton, _position, _time, mute];
        for (int i = 0; i < controls.Length; i++)
        {
            Grid.SetColumn(controls[i], i);
            bar.Children.Add(controls[i]);
        }
        SetDock(bar, Dock.Bottom);
        Children.Add(bar);
        Children.Add(new Panel { Children = { _picture, _message } });
    }

    public void Pause() => SetPlaying(false);

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        new Thread(Run) { IsBackground = true }.Start();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        _stop = true;
    }

    private void SetPlaying(bool playing)
    {
        _playing = playing;
        _playButton.Content = playing ? "Pause" : "Play";
    }

    private void ShowMessage(string text) => Dispatcher.UIThread.Post(() =>
    {
        _picture.IsVisible = false;
        _message.Text = text;
        SetPlaying(false);
    });

    private void Run()
    {
        nint player = 0, bus = 0, sink = 0;
        try
        {
            gst_init(0, 0);
            player = gst_element_factory_make("playbin", null);
            var bin = gst_parse_bin_from_description(
                "videoconvert ! videoscale ! video/x-raw,format=BGRA,width=[1,1280],height=[1,720],pixel-aspect-ratio=1/1 ! appsink name=out max-buffers=1 drop=true", true, 0);
            var uri = gst_filename_to_uri(_path, 0);
            if (player == 0 || bin == 0 || uri is null)
            {
                ShowMessage("Playing this needs the GStreamer base plugins.");
                return;
            }
            sink = gst_bin_get_by_name(bin, "out");
            g_object_set(player, "video-sink", bin, 0);
            gst_util_set_object_arg(player, "uri", uri);
            bus = gst_element_get_bus(player);
            Play(player, bus, sink);
        }
        catch (DllNotFoundException)
        {
            ShowMessage("Playing this needs GStreamer.");
        }
        finally
        {
            if (player != 0)
            {
                gst_element_set_state(player, StateNull);
                gst_object_unref(player);
            }
            if (bus != 0)
                gst_object_unref(bus);
            if (sink != 0)
                gst_object_unref(sink);
        }
    }

    private void Play(nint player, nint bus, nint sink)
    {
        bool? playing = null, muted = null;
        bool ended = false;
        long shownAt = 0;
        while (!_stop)
        {
            if (muted != _muted)
                gst_util_set_object_arg(player, "mute", (muted = _muted) is true ? "true" : "false");
            if (playing != _playing)
            {
                playing = _playing;
                if (ended && playing == true)
                    Interlocked.CompareExchange(ref _seekTo, 0, -1);
                gst_element_set_state(player, playing == true ? StatePlaying : StatePaused);
            }
            if (Interlocked.Exchange(ref _seekTo, -1) is >= 0 and var target)
            {
                ended = false;
                gst_element_seek_simple(player, FormatTime, 1 | 4, target); // flush, nearest key frame
            }

            var sample = gst_app_sink_try_pull_sample(sink, 40_000_000);
            if (sample == 0)
                Thread.Sleep(20); // returns at once for sound files and after the end
            else
                ShowFrame(sample);

            var error = gst_bus_timed_pop_filtered(bus, 0, 2);
            if (error != 0)
            {
                gst_mini_object_unref(error);
                ShowMessage("This can't be played here. A codec may be missing. Use Open to play it in another app.");
                return;
            }
            var end = gst_bus_timed_pop_filtered(bus, 0, 1);
            if (end != 0)
            {
                gst_mini_object_unref(end);
                ended = true;
                _playing = false;
                Dispatcher.UIThread.Post(() => SetPlaying(false));
            }

            if (Environment.TickCount64 - shownAt > 200
                && gst_element_query_duration(player, FormatTime, out var length) && gst_element_query_position(player, FormatTime, out var now))
            {
                shownAt = Environment.TickCount64;
                Dispatcher.UIThread.Post(() =>
                {
                    _updating = true;
                    _position.Maximum = length / 1e9;
                    _position.Value = now / 1e9;
                    _updating = false;
                    _time.Text = $"{Clock(now)} / {Clock(length)}";
                });
            }
        }
    }

    private static string Clock(long nanoseconds)
    {
        var time = TimeSpan.FromSeconds(nanoseconds / 1_000_000_000);
        return time.ToString(time.TotalHours >= 1 ? @"h\:mm\:ss" : @"m\:ss");
    }

    private void ShowFrame(nint sample)
    {
        byte[] pixels;
        int width, height;
        try
        {
            var shape = gst_caps_get_structure(gst_sample_get_caps(sample), 0);
            if (!gst_structure_get_int(shape, "width", out width) || !gst_structure_get_int(shape, "height", out height))
                return;
            pixels = new byte[width * height * 4];
            gst_buffer_extract(gst_sample_get_buffer(sample), 0, pixels, (nuint)pixels.Length);
        }
        finally
        {
            gst_mini_object_unref(sample);
        }

        // Waits for the window, so frames cannot pile up.
        Dispatcher.UIThread.InvokeAsync(() =>
        {
            if (_stop)
                return;
            var size = new PixelSize(width, height);
            if (_frame?.PixelSize != size)
                _picture.Source = _frame = new WriteableBitmap(size, new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Opaque);
            using (var target = _frame.Lock())
                for (int y = 0; y < height; y++)
                    Marshal.Copy(pixels, y * width * 4, target.Address + y * target.RowBytes, width * 4);
            _picture.InvalidateVisual();
        }, DispatcherPriority.Render).Wait(TimeSpan.FromSeconds(1));
    }

    private const string Gst = "libgstreamer-1.0.so.0";
    private const int StateNull = 1, StatePaused = 3, StatePlaying = 4, FormatTime = 3;

    [DllImport(Gst)] private static extern void gst_init(nint argc, nint argv);
    [DllImport(Gst)] private static extern nint gst_element_factory_make(string factory, string? name);
    [DllImport(Gst)] private static extern nint gst_parse_bin_from_description(string description, bool ghostPads, nint error);
    [DllImport(Gst)] private static extern string? gst_filename_to_uri(string path, nint error);
    [DllImport(Gst)] private static extern nint gst_bin_get_by_name(nint bin, string name);
    [DllImport(Gst)] private static extern void gst_util_set_object_arg(nint target, string name, string value);
    [DllImport(Gst)] private static extern int gst_element_set_state(nint element, int state);
    [DllImport(Gst)] private static extern nint gst_element_get_bus(nint element);
    [DllImport(Gst)] private static extern bool gst_element_seek_simple(nint element, int format, int flags, long position);
    [DllImport(Gst)] private static extern bool gst_element_query_position(nint element, int format, out long value);
    [DllImport(Gst)] private static extern bool gst_element_query_duration(nint element, int format, out long value);
    [DllImport(Gst)] private static extern nint gst_bus_timed_pop_filtered(nint bus, ulong timeout, int types);
    [DllImport(Gst)] private static extern nint gst_sample_get_caps(nint sample);
    [DllImport(Gst)] private static extern nint gst_sample_get_buffer(nint sample);
    [DllImport(Gst)] private static extern nint gst_caps_get_structure(nint caps, uint index);
    [DllImport(Gst)] private static extern bool gst_structure_get_int(nint structure, string field, out int value);
    [DllImport(Gst)] private static extern nuint gst_buffer_extract(nint buffer, nuint offset, byte[] target, nuint size);
    [DllImport(Gst)] private static extern void gst_mini_object_unref(nint target);
    [DllImport(Gst)] private static extern void gst_object_unref(nint target);
    [DllImport("libgstapp-1.0.so.0")] private static extern nint gst_app_sink_try_pull_sample(nint sink, ulong timeout);
    [DllImport("libgobject-2.0.so.0")] private static extern void g_object_set(nint target, string name, nint value, nint end);
}
