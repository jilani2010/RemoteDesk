using System.Diagnostics;
using System.IO;
using System.Threading.Channels;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using RemoteDesk.Shared;

namespace RemoteDesk.Desktop;

public partial class Viewer : Window
{
    private readonly bool _control;
    private readonly Channel<ControlEvent> _outbound = Channel.CreateBounded<ControlEvent>(
        new BoundedChannelOptions(256) { SingleReader = true, SingleWriter = true });
    private readonly Stopwatch _time = Stopwatch.StartNew();
    private long _lastMove;
    private bool _full;
    private WindowState _before;
    private int _frames;
    private string _size = "";

    public Viewer(Access access, string peer, Action cancel)
    {
        InitializeComponent();
        _control = access == Access.Control;
        Mode.Text = peer + (_control ? "   •   Mouse and keyboard" : "   •   View only");
        Closed += (_, _) => cancel();
        Deactivated += (_, _) => Release();
        Loaded += (_, _) => Surface.Focus();
    }

    public Task Run(Session session, CancellationToken token) =>
        session.ViewAsync(_outbound.Reader, RenderFrame, latency =>
        {
            Dispatcher.InvokeAsync(() =>
            {
                if (_time.Elapsed.TotalSeconds < 1) return;
                Stats.Text = $"{_size}   •   {_frames / _time.Elapsed.TotalSeconds:F1} fps   •   {latency.TotalMilliseconds:F0} ms RTT";
                _time.Restart();
                _frames = 0;
            });
        }, token);

    private async Task RenderFrame(byte[] data)
    {
        using var stream = new MemoryStream(data, writable: false);
        var decoder = new JpegBitmapDecoder(stream, BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.OnDemand);
        var frame = decoder.Frames[0];
        if (frame.PixelWidth is <= 0 or > 1920 || frame.PixelHeight is <= 0 or > 1080)
            throw new InvalidDataException("Frame size outside negotiated bounds.");
        var copy = new WriteableBitmap(frame);
        copy.Freeze();
        await Dispatcher.InvokeAsync(() =>
        {
            Frame.Source = copy;
            Pending.Visibility = Visibility.Collapsed;
            _size = $"{copy.PixelWidth} × {copy.PixelHeight}";
            _frames++;
        });
    }

    private void Queue(ControlEvent item)
    {
        if (!_control || Frame.Source == null) return;
        // Close on overload rather than drop a key-up or mouse-up.
        if (!_outbound.Writer.TryWrite(item)) Close();
    }

    private void Pointer(object sender, MouseEventArgs e)
    {
        if (!_control || Frame.Source is not BitmapSource bitmap) return;
        var p = e.GetPosition(Surface);
        var pos = Coordinates.Map(p.X, p.Y, Surface.ActualWidth, Surface.ActualHeight, bitmap.PixelWidth, bitmap.PixelHeight);
        if (pos == null)
        {
            if (Surface.IsMouseCaptured && e is MouseButtonEventArgs { ButtonState: MouseButtonState.Released }) Release();
            return;
        }

        var (x, y) = pos.Value;
        if (e is MouseWheelEventArgs wheel)
        {
            if (wheel.Delta != 0) Queue(new(ActionKind.Wheel, x, y, Math.Clamp(wheel.Delta, -1200, 1200)));
        }
        else if (e is MouseButtonEventArgs button)
        {
            if (button.ChangedButton is not (MouseButton.Left or MouseButton.Right)) return;
            bool down = button.ButtonState == MouseButtonState.Pressed;
            if (down) { Surface.Focus(); Surface.CaptureMouse(); }
            var action = button.ChangedButton == MouseButton.Left
                ? (down ? ActionKind.LeftDown : ActionKind.LeftUp)
                : (down ? ActionKind.RightDown : ActionKind.RightUp);
            Queue(new(action, x, y));
            if (e.LeftButton == MouseButtonState.Released && e.RightButton == MouseButtonState.Released)
                Surface.ReleaseMouseCapture();
        }
        else
        {
            if (Environment.TickCount64 - _lastMove < 12) return;
            _lastMove = Environment.TickCount64;
            Queue(new(ActionKind.Move, x, y));
        }
        e.Handled = true;
    }

    private void LostCapture(object sender, MouseEventArgs e)
    {
        if (e.LeftButton == MouseButtonState.Pressed || e.RightButton == MouseButtonState.Pressed)
            Queue(new(ActionKind.ReleaseAll));
    }

    private void Release()
    {
        Surface.ReleaseMouseCapture();
        Queue(new(ActionKind.ReleaseAll));
    }

    private void OnKey(object sender, KeyEventArgs e)
    {
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (key == Key.F11)
        {
            if (e.IsDown && !e.IsRepeat) Toggle(this, e);
            e.Handled = true;
            return;
        }
        if (!_control || !Surface.IsKeyboardFocused || key is Key.LWin or Key.RWin or Key.F12) return;
        if (key == Key.F4 && Keyboard.Modifiers.HasFlag(ModifierKeys.Alt)) return;
        int code = KeyInterop.VirtualKeyFromKey(key);
        if (code is < 8 or > 254 or 0xE7) return;
        Queue(new(e.IsDown ? ActionKind.KeyDown : ActionKind.KeyUp, Value: code));
        e.Handled = true;
    }

    private void Toggle(object sender, RoutedEventArgs e)
    {
        if (!_full) _before = WindowState;
        WindowState = WindowState.Normal;
        WindowStyle = !_full ? WindowStyle.None : WindowStyle.SingleBorderWindow;
        WindowState = !_full ? WindowState.Maximized : _before;
        _full = !_full;
        Expand.Content = _full ? "Exit full screen  F11" : "Full screen  F11";
        Surface.Focus();
    }

    private void Disconnect(object sender, RoutedEventArgs e) => Close();
}
