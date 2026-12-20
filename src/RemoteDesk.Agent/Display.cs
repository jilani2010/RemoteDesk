using System.ComponentModel;
using System.Runtime.InteropServices;

namespace RemoteDesk.Agent;

public sealed record Display(nint Handle, int Number, int Left, int Top, int Width, int Height, bool Primary)
{
    [StructLayout(LayoutKind.Sequential)]
    private struct Rect { public int Left, Top, Right, Bottom; }

    [StructLayout(LayoutKind.Sequential)]
    private struct MonitorInfo { public int Size; public Rect Monitor, Work; public int Flags; }

    private delegate bool MonitorCallback(nint monitor, nint hdc, nint rect, nint data);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool EnumDisplayMonitors(nint dc, nint clip, MonitorCallback callback, nint data);

    [DllImport("user32.dll", EntryPoint = "GetMonitorInfoW")]
    private static extern bool GetMonitorInfo(nint monitor, ref MonitorInfo info);

    public static IReadOnlyList<Display> Enumerate()
    {
        List<Display> result = [];
        if (!EnumDisplayMonitors(0, 0, (handle, _, _, _) =>
        {
            var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
            if (!GetMonitorInfo(handle, ref info)) return false;
            var r = info.Monitor;
            result.Add(new(handle, result.Count + 1, r.Left, r.Top, r.Right - r.Left, r.Bottom - r.Top, (info.Flags & 1) != 0));
            return true;
        }, 0)) throw new Win32Exception(Marshal.GetLastWin32Error());
        return result.OrderByDescending(m => m.Primary).ToArray();
    }

    public override string ToString() => $"Display {Number}   ·   {Width} × {Height}" + (Primary ? "   ·   Primary" : "");
}
