using System.Buffers.Binary;

namespace RemoteDesk.Shared;

internal enum Message : byte { Hello = 1, Consent, Frame, Input, Ping, Pong }
internal readonly record struct Packet(Message Kind, byte[] Data);

internal static class Wire
{
    public const int MaxFrame = 6 * 1024 * 1024;

    private static void Check(Message kind, int size)
    {
        if (!(kind switch
        {
            Message.Hello => size == 41, // version + nonce + claimed device UUID
            Message.Consent => size == 1,
            Message.Frame => size is >= 4 and <= MaxFrame,
            Message.Input => size == ControlEvent.Size,
            Message.Ping or Message.Pong => size == 8,
            _ => false
        })) throw new InvalidDataException("Unsupported message or length.");
    }

    public static async ValueTask Write(Stream stream, Message type, ReadOnlyMemory<byte> bytes, CancellationToken ct)
    {
        Check(type, bytes.Length);
        byte[] header = new byte[5];
        header[0] = (byte)type;
        BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(1), bytes.Length);
        await stream.WriteAsync(header, ct).ConfigureAwait(false);
        await stream.WriteAsync(bytes, ct).ConfigureAwait(false);
    }

    public static async ValueTask<Packet> Read(Stream stream, CancellationToken ct, params Message[] allowed)
    {
        byte[] header = new byte[5];
        await stream.ReadExactlyAsync(header, ct).ConfigureAwait(false);
        Message kind = (Message)header[0];
        if (!allowed.Contains(kind)) throw new InvalidDataException("Unexpected message.");
        int size = BinaryPrimitives.ReadInt32BigEndian(header.AsSpan(1));
        Check(kind, size);
        var data = new byte[size];
        await stream.ReadExactlyAsync(data, ct).ConfigureAwait(false);
        return new(kind, data);
    }
}
