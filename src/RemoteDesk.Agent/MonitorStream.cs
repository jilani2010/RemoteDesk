using System.Diagnostics;
using System.Runtime.CompilerServices;
using Windows.Graphics.Capture;
using Windows.Graphics.DirectX;
using Windows.Graphics.Imaging;
using Windows.Storage.Streams;

namespace RemoteDesk.Agent;

public static class MonitorStream
{
    public static bool Supported => GraphicsCaptureSession.IsSupported();

    public static async IAsyncEnumerable<byte[]> Capture(Display display, int maxHeight,
        [EnumeratorCancellation] CancellationToken ct = default)
    {
        if (!Supported) throw new NotSupportedException("Windows Graphics Capture is unavailable.");
        if (maxHeight is not (720 or 1080)) throw new ArgumentOutOfRangeException(nameof(maxHeight));
        var item = CaptureInterop.ForMonitor(display.Handle);
        using var device = CaptureInterop.CreateDevice();
        using var pool = Direct3D11CaptureFramePool.CreateFreeThreaded(device,
            DirectXPixelFormat.B8G8R8A8UIntNormalized, 2, item.Size);
        using var session = pool.CreateCaptureSession(item);
        using var closed = new CancellationTokenSource();
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, closed.Token);
        void OnClosed(GraphicsCaptureItem _, object args) => closed.Cancel();
        item.Closed += OnClosed;
        try
        {
            session.IsCursorCaptureEnabled = true;
            session.StartCapture();
            bool first = true;
            var awaitingFrame = Stopwatch.StartNew();
            using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(66));
            while (await timer.WaitForNextTickAsync(linked.Token))
            {
                byte[] jpeg;
                using (var frame = pool.TryGetNextFrame())
                {
                    if (frame is null)
                    {
                        if (first && awaitingFrame.Elapsed > TimeSpan.FromSeconds(8))
                            throw new TimeoutException("No display frames received. Check screen capture permissions.");
                        continue;
                    }
                    if (frame.ContentSize.Width != display.Width || frame.ContentSize.Height != display.Height)
                        throw new InvalidOperationException("Display changed. Create a new invitation.");
                    using var pixels = await SoftwareBitmap.CreateCopyFromSurfaceAsync(frame.Surface, BitmapAlphaMode.Ignore);
                    jpeg = await Encode(pixels, maxHeight);
                    first = false;
                }
                ct.ThrowIfCancellationRequested();
                yield return jpeg;
            }
        }
        finally { item.Closed -= OnClosed; }
    }

    private static async Task<byte[]> Encode(SoftwareBitmap pixels, int maxHeight)
    {
        using var buffer = new InMemoryRandomAccessStream();
        var encoder = await BitmapEncoder.CreateAsync(BitmapEncoder.JpegEncoderId, buffer);
        encoder.SetSoftwareBitmap(pixels);
        double ratio = Math.Min(1, Math.Min(maxHeight / (double)pixels.PixelHeight,
            maxHeight * 16.0 / 9 / pixels.PixelWidth));
        if (ratio < 1)
        {
            encoder.BitmapTransform.ScaledWidth = (uint)Math.Max(1, Math.Round(pixels.PixelWidth * ratio));
            encoder.BitmapTransform.ScaledHeight = (uint)Math.Max(1, Math.Round(pixels.PixelHeight * ratio));
        }
        await encoder.FlushAsync();
        using var reader = new DataReader(buffer.GetInputStreamAt(0));
        var size = checked((uint)buffer.Size);
        if (await reader.LoadAsync(size) != size) throw new IOException("Incomplete JPEG.");
        var bytes = new byte[size];
        reader.ReadBytes(bytes);
        return bytes;
    }
}
