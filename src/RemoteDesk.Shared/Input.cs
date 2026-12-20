using System.Buffers.Binary;

namespace RemoteDesk.Shared;

public enum ActionKind : byte { Move, LeftDown, LeftUp, RightDown, RightUp, Wheel, KeyDown, KeyUp, ReleaseAll }

public readonly record struct ControlEvent(ActionKind Kind, int X = 0, int Y = 0, int Value = 0)
{
    public const int Size = 9;

    public void Validate()
    {
        var valid = Kind switch
        {
            ActionKind.Move or ActionKind.LeftDown or ActionKind.LeftUp or ActionKind.RightDown or ActionKind.RightUp
                => Value == 0,
            ActionKind.Wheel => Value is >= -1200 and <= 1200 and not 0,
            ActionKind.KeyDown or ActionKind.KeyUp => X == 0 && Y == 0 && Value is >= 8 and <= 254
                and not (0x5B or 0x5C or 0x7B or 0xE7),
            ActionKind.ReleaseAll => X == 0 && Y == 0 && Value == 0,
            _ => false
        };
        if (!valid || X is < 0 or > 65535 || Y is < 0 or > 65535)
            throw new InvalidDataException("Invalid control message.");
    }

    public byte[] Encode()
    {
        Validate();
        var data = new byte[Size];
        data[0] = (byte)Kind;
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(1), (ushort)X);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(3), (ushort)Y);
        BinaryPrimitives.WriteInt32BigEndian(data.AsSpan(5), Value);
        return data;
    }

    public static ControlEvent Decode(ReadOnlySpan<byte> data)
    {
        if (data.Length != Size) throw new InvalidDataException("Invalid control size.");
        var result = new ControlEvent((ActionKind)data[0], BinaryPrimitives.ReadUInt16BigEndian(data[1..]),
            BinaryPrimitives.ReadUInt16BigEndian(data[3..]), BinaryPrimitives.ReadInt32BigEndian(data[5..]));
        result.Validate();
        return result;
    }
}

public static class Coordinates
{
    // Preserve the frame aspect ratio, and exclude the letterbox from clicks.
    public static (int X, int Y)? Map(double x, double y, double width, double height, int pixelsX, int pixelsY)
    {
        if (width <= 0 || height <= 0 || pixelsX <= 0 || pixelsY <= 0) return null;
        double scale = Math.Min(width / pixelsX, height / pixelsY);
        double u = (x - (width - pixelsX * scale) / 2) / (pixelsX * scale);
        double v = (y - (height - pixelsY * scale) / 2) / (pixelsY * scale);
        return u is >= 0 and <= 1 && v is >= 0 and <= 1
            ? ((int)Math.Round(u * 65535), (int)Math.Round(v * 65535)) : null;
    }

    public static int VirtualAxis(int value, int start, int length, int desktopStart, int desktopLength)
    {
        if (value is < 0 or > 65535 || length <= 0 || desktopLength <= 0 || start < desktopStart
            || (long)start + length > (long)desktopStart + desktopLength)
            throw new ArgumentOutOfRangeException(nameof(value));
        double pixel = start - desktopStart + Math.Round(value / 65535.0 * (length - 1));
        return Math.Clamp((int)((pixel + 0.5) * 65536.0 / desktopLength), 0, 65535);
    }
}
