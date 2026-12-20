using System.Runtime.InteropServices;
using RemoteDesk.Shared;

namespace RemoteDesk.Agent;

/// <summary>Created only after the local user grants control. Used by a single ordered receiver.</summary>
public sealed class DesktopInput(Display display) : IDisposable
{
    [StructLayout(LayoutKind.Sequential)]
    private struct MouseData { public int X, Y, Data; public uint Flags, Time; public nuint Extra; }
    [StructLayout(LayoutKind.Sequential)]
    private struct KeyData { public ushort Code, Scan; public uint Flags, Time; public nuint Extra; }
    [StructLayout(LayoutKind.Explicit)]
    private struct Payload { [FieldOffset(0)] public MouseData Mouse; [FieldOffset(0)] public KeyData Key; }
    [StructLayout(LayoutKind.Sequential)]
    private struct Input { public uint Type; public Payload Data; }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint SendInput(uint count, [In] Input[] events, int size);
    [DllImport("user32.dll")]
    private static extern int GetSystemMetrics(int index);

    private readonly HashSet<int> _keys = [];
    private bool _left, _right;

    private static Input Keyboard(int code, bool up)
    {
        bool extended = code is >= 0x21 and <= 0x28 or 0x2D or 0x2E or 0x6F or 0x90 or 0xA3 or 0xA5;
        return new Input
        {
            Type = 1,
            Data = new Payload { Key = new KeyData { Code = (ushort)code, Flags = (up ? 2u : 0u) | (extended ? 1u : 0u) } }
        };
    }

    private static Input Mouse(uint flags, int x = 0, int y = 0, int data = 0) =>
        new() { Data = new Payload { Mouse = new MouseData { X = x, Y = y, Flags = flags, Data = data } } };

    private static void Send(Input item)
    {
        if (SendInput(1, [item], Marshal.SizeOf<Input>()) != 1)
            throw new InvalidOperationException("Windows blocked input. Control is limited to the current user desktop.");
    }

    public void Apply(ControlEvent e)
    {
        e.Validate();
        switch (e.Kind)
        {
            case ActionKind.ReleaseAll:
                Release();
                return;
            case ActionKind.KeyDown:
                Send(Keyboard(e.Value, false));
                _keys.Add(e.Value);
                return;
            case ActionKind.KeyUp:
                if (_keys.Contains(e.Value)) Send(Keyboard(e.Value, true));
                _keys.Remove(e.Value);
                return;
        }

        int x = Coordinates.VirtualAxis(e.X, display.Left, display.Width, GetSystemMetrics(76), GetSystemMetrics(78));
        int y = Coordinates.VirtualAxis(e.Y, display.Top, display.Height, GetSystemMetrics(77), GetSystemMetrics(79));
        Send(Mouse(0x8000 | 0x4000 | 1, x, y)); // Absolute movement across the virtual desktop.
        switch (e.Kind)
        {
            case ActionKind.LeftDown: Send(Mouse(2)); _left = true; break;
            case ActionKind.LeftUp when _left: Send(Mouse(4)); _left = false; break;
            case ActionKind.RightDown: Send(Mouse(8)); _right = true; break;
            case ActionKind.RightUp when _right: Send(Mouse(16)); _right = false; break;
            case ActionKind.Wheel: Send(Mouse(0x800, data: e.Value)); break;
        }
    }

    private void Release()
    {
        List<Input> releases = _keys.Select(v => Keyboard(v, true)).ToList();
        if (_left) releases.Add(Mouse(4));
        if (_right) releases.Add(Mouse(16));
        if (releases.Count > 0 && SendInput((uint)releases.Count, releases.ToArray(), Marshal.SizeOf<Input>()) != releases.Count)
            throw new InvalidOperationException("Windows blocked an input release. Check the local keyboard.");
        _keys.Clear();
        _left = _right = false;
    }

    public void Dispose() => Release();
}
