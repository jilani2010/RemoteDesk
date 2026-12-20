using System.Net;
using RemoteDesk.Shared;
using Xunit;

namespace RemoteDesk.Tests;

public class ProtocolTests
{
    [Theory]
    [InlineData("10.0.0.2", true)]
    [InlineData("172.31.255.20", true)]
    [InlineData("172.32.0.1", false)]
    [InlineData("192.168.10.4", true)]
    [InlineData("0.0.0.0", false)]
    [InlineData("1.1.1.1", false)]
    [InlineData("::1", false)]
    public void AddressPolicy(string address, bool expected) =>
        Assert.Equal(expected, Invitation.IsLocal(IPAddress.Parse(address)));

    [Theory]
    [InlineData("RD1|example.com:4455|a|b")]
    [InlineData("RD2|127.0.0.1:2000|A|B")]
    [InlineData("RD1|127.0.0.1:2000|AAAA|BBBB")]
    [InlineData("RD1|192.168.1.3:80|AAAA|AAAA")]
    public void RejectInvalidInvites(string s) => Assert.Throws<FormatException>(() => Invitation.Parse(s));

    [Fact]
    public void TicketHasOneWinner()
    {
        using var t = new ShareTicket(new(IPAddress.Loopback, 4444));
        var copy = Invitation.Parse(t.Invitation.Export());
        Assert.Equal(t.Invitation.Endpoint, copy.Endpoint);
        Assert.Equal(t.Invitation.Pin, copy.Pin);
        var winners = 0;
        Parallel.For(0, 20, _ => { if (t.Redeem(copy.Secret)) Interlocked.Increment(ref winners); });
        Assert.Equal(1, winners);
    }

    private sealed class Clock : TimeProvider
    {
        public long Now;
        public override long GetTimestamp() => Now;
    }

    [Fact]
    public void TicketExpiresOnMonotonicClock()
    {
        var clock = new Clock();
        using var t = new ShareTicket(new(IPAddress.Loopback, 4444), clock);
        clock.Now = 180 * clock.TimestampFrequency;
        Assert.False(t.Redeem(t.Invitation.Secret));
    }

    [Fact]
    public void InputBoundsAndRoundTrip()
    {
        foreach (var action in new[] { new ControlEvent(ActionKind.Wheel, 65535, 72, -120),
            new ControlEvent(ActionKind.KeyDown, Value: 65), new ControlEvent(ActionKind.ReleaseAll) })
            Assert.Equal(action, ControlEvent.Decode(action.Encode()));
        Assert.Throws<InvalidDataException>(() => new ControlEvent(ActionKind.Move, -1).Encode());
        Assert.Throws<InvalidDataException>(() => new ControlEvent(ActionKind.KeyDown, Value: 0x7B).Encode());
        Assert.Throws<InvalidDataException>(() => ControlEvent.Decode([255, 0, 0, 0, 0, 0, 0, 0, 0]));
    }

    [Fact]
    public void LetterboxAndNegativeDesktopOrigin()
    {
        Assert.Null(Coordinates.Map(10, 10, 100, 100, 200, 100));
        Assert.Equal((32768, 32768), Coordinates.Map(50, 50, 100, 100, 200, 100));
        Assert.Equal((65535, 65535), Coordinates.Map(100, 75, 100, 100, 200, 100));
        Assert.InRange(Coordinates.VirtualAxis(65535, -1920, 1920, -1920, 3840), 32740, 32767);
        Assert.InRange(Coordinates.VirtualAxis(0, 0, 1920, -1920, 3840), 32768, 32800);
    }

    [Theory]
    [InlineData(3, -1)]
    [InlineData(3, 7000000)]
    [InlineData(3, 0)]
    [InlineData(4, 9)]
    [InlineData(255, 5)]
    public async Task RejectMalformedOrWrongDirectionBeforePayload(int type, int length)
    {
        var header = new byte[] { (byte)type, 0, 0, 0, 0 };
        System.Buffers.Binary.BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(1), length);
        await Assert.ThrowsAsync<InvalidDataException>(async () =>
            await Wire.Read(new MemoryStream(header), default, Message.Frame));
    }

    [Fact]
    public async Task TruncatedFramesCannotBeDisplayed() =>
        await Assert.ThrowsAsync<EndOfStreamException>(async () =>
            await Wire.Read(new MemoryStream([3, 0, 0, 0, 5, 1, 2]), default, Message.Frame));
}
