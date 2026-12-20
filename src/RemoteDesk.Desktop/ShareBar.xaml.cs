using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using RemoteDesk.Shared;

namespace RemoteDesk.Desktop;

public partial class ShareBar : Window
{
    [DllImport("user32.dll")]
    private static extern bool RegisterHotKey(nint window, int id, uint modifiers, uint key);
    [DllImport("user32.dll")]
    private static extern bool UnregisterHotKey(nint window, int id);

    public ShareBar(Access access, int monitor, Action cancel)
    {
        InitializeComponent();
        Details.Text = $"Sharing display {monitor}   •   " + (access == Access.Control ? "Remote control" : "View only");
        StateChanged += (_, _) => { if (WindowState == WindowState.Minimized) cancel(); };
        Closed += (_, _) => cancel();
        SourceInitialized += (_, _) =>
        {
            var handle = new WindowInteropHelper(this).Handle;
            var source = HwndSource.FromHwnd(handle);
            source.AddHook(OnMessage);
            if (RegisterHotKey(handle, 1, 7, 0x51))
                Closing += (_, _) => UnregisterHotKey(handle, 1);
            else Shortcut.Text = "Use Stop to end";
        };
        Loaded += (_, _) =>
        {
            Top = SystemParameters.WorkArea.Top;
            Left = SystemParameters.WorkArea.Left + Math.Max(0, (SystemParameters.WorkArea.Width - ActualWidth) / 2);
        };
    }

    private nint OnMessage(nint hwnd, int msg, nint wParam, nint lParam, ref bool handled)
    {
        if (msg == 0x0312 && wParam == 1) { handled = true; Close(); }
        return 0;
    }

    private void MoveBar(object sender, MouseButtonEventArgs e)
    {
        if (e.LeftButton == MouseButtonState.Pressed) DragMove();
    }

    private void Stop(object sender, RoutedEventArgs e) => Close();
}
