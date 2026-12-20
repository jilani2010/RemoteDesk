using System.IO;
using System.Windows;

namespace RemoteDesk.Desktop;

public partial class App : Application { }

internal static class LocalState
{
    private static readonly string Root = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "RemoteDesk");

    public static Guid DeviceId()
    {
        Directory.CreateDirectory(Root);
        string path = Path.Combine(Root, "device-id");
        if (File.Exists(path)) return Guid.Parse(File.ReadAllText(path));
        var id = Guid.NewGuid();
        using var output = new StreamWriter(File.Open(path, FileMode.CreateNew, FileAccess.Write));
        output.Write(id);
        return id;
    }

    // Only application-generated event names and exception types. No endpoints, keys, invitations or frames.
    public static void Log(string eventName, Exception? error = null)
    {
        try
        {
            Directory.CreateDirectory(Root);
            string path = Path.Combine(Root, "events.log");
            if (File.Exists(path) && new FileInfo(path).Length > 512 * 1024)
                File.Move(path, path + ".old", true);
            File.AppendAllText(path, $"{DateTimeOffset.UtcNow:O} {eventName} {error?.GetType().Name}{Environment.NewLine}");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            System.Diagnostics.Trace.WriteLine(ex.GetType().Name);
        }
    }
}
