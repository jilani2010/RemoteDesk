using System.Runtime.InteropServices;
using Windows.Graphics.Capture;
using Windows.Graphics.DirectX.Direct3D11;
using WinRT;

namespace RemoteDesk.Agent;

internal static class CaptureInterop
{
    [ComImport, Guid("3628E81B-3CAC-4C60-B7F4-23CE0E0C3356"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface ICaptureInterop
    {
        nint CreateForWindow(nint window, in Guid iid);
        nint CreateForMonitor(nint monitor, in Guid iid);
    }

    [DllImport("combase.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int WindowsCreateString(string text, int length, out nint result);
    [DllImport("combase.dll")]
    private static extern int WindowsDeleteString(nint text);
    [DllImport("combase.dll")]
    private static extern int RoGetActivationFactory(nint name, in Guid iid, out nint factory);

    [DllImport("d3d11.dll")]
    private static extern int D3D11CreateDevice(nint adapter, int driver, nint software, uint flags, nint levels,
        uint levelCount, uint sdkVersion, out nint device, nint featureLevel, nint context);
    [DllImport("d3d11.dll")]
    private static extern int CreateDirect3D11DeviceFromDXGIDevice(nint dxgi, out nint device);

    public static GraphicsCaptureItem ForMonitor(nint monitor)
    {
        const string name = "Windows.Graphics.Capture.GraphicsCaptureItem";
        Guid itemId = new("79C3F95B-31F7-4EC2-A464-632EF5D30760");
        Marshal.ThrowExceptionForHR(WindowsCreateString(name, name.Length, out nint id));
        nint factory = 0, item = 0;
        try
        {
            Marshal.ThrowExceptionForHR(RoGetActivationFactory(id, typeof(ICaptureInterop).GUID, out factory));
            var interop = (ICaptureInterop)Marshal.GetObjectForIUnknown(factory);
            item = interop.CreateForMonitor(monitor, itemId);
            return GraphicsCaptureItem.FromAbi(item);
        }
        finally
        {
            if (item != 0) Marshal.Release(item);
            if (factory != 0) Marshal.Release(factory);
            WindowsDeleteString(id);
        }
    }

    public static IDirect3DDevice CreateDevice()
    {
        const uint bgraSupport = 0x20, sdk = 7;
        Guid dxgiDevice = new("54EC77FA-1377-44E6-8C32-88FD5F44C84C");
        int result = D3D11CreateDevice(0, 1, 0, bgraSupport, 0, 0, sdk, out nint d3d, 0, 0);
        if (result < 0) // Fall back to WARP on machines without a usable hardware driver.
            Marshal.ThrowExceptionForHR(D3D11CreateDevice(0, 5, 0, bgraSupport, 0, 0, sdk, out d3d, 0, 0));
        nint dxgi = 0, winrt = 0;
        try
        {
            Marshal.ThrowExceptionForHR(Marshal.QueryInterface(d3d, in dxgiDevice, out dxgi));
            Marshal.ThrowExceptionForHR(CreateDirect3D11DeviceFromDXGIDevice(dxgi, out winrt));
            return MarshalInterface<IDirect3DDevice>.FromAbi(winrt);
        }
        finally
        {
            if (winrt != 0) Marshal.Release(winrt);
            if (dxgi != 0) Marshal.Release(dxgi);
            Marshal.Release(d3d);
        }
    }
}
