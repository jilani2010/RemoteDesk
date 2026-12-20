using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using RemoteDesk.Shared;
using Xunit;

namespace RemoteDesk.Tests;

public sealed class HostEnforcementTests
{
    [Fact]
    public async Task HostRejectsInputEvenIfUntrustedViewerIgnoresViewOnly()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(12));
        var ct = timeout.Token;
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        using var ticket = new ShareTicket((IPEndPoint)listener.LocalEndpoint);
        using var client = new TcpClient();
        await client.ConnectAsync(ticket.Invitation.Endpoint, ct);
        using var accepted = await listener.AcceptTcpClientAsync(ct);
        var accept = Session.AcceptAsync(accepted, ticket, (_, _) => Task.FromResult(Access.View), ct);
        using var raw = new SslStream(client.GetStream(), false, (_, cert, _, _) =>
            cert != null && CryptographicOperations.FixedTimeEquals(
                cert.GetCertHash(HashAlgorithmName.SHA256), ticket.Invitation.Pin));
        await raw.AuthenticateAsClientAsync(new SslClientAuthenticationOptions { TargetHost = "RemoteDesk" }, ct);
        byte[] hello = [1, .. ticket.Invitation.Secret, .. Guid.NewGuid().ToByteArray()];
        await Wire.Write(raw, Message.Hello, hello, ct);
        var consent = await Wire.Read(raw, ct, Message.Consent);
        Assert.Equal((byte)Access.View, consent.Data[0]);
        using var host = await accept;
        bool applied = false;
        var share = host.ShareAsync(NoFrames(), _ => applied = true, ct);
        await Wire.Write(raw, Message.Input, new ControlEvent(ActionKind.LeftDown, 10, 10).Encode(), ct);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => share);
        Assert.False(applied);
    }

    private static async IAsyncEnumerable<byte[]> NoFrames([EnumeratorCancellation] CancellationToken ct = default)
    {
        await Task.Delay(Timeout.Infinite, ct);
        yield break;
    }

    [Fact]
    public async Task AcceptCancellationAbortsApprovalWithoutAuthorizingTheViewer()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        using var stop = new CancellationTokenSource();
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        using var ticket = new ShareTicket((IPEndPoint)listener.LocalEndpoint);
        var viewer = Session.JoinAsync(ticket.Invitation, Guid.NewGuid(), timeout.Token);
        using var accepted = await listener.AcceptTcpClientAsync(timeout.Token);
        var seen = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var host = Session.AcceptAsync(accepted, ticket, async (_, ct) =>
        {
            seen.SetResult();
            await Task.Delay(Timeout.Infinite, ct);
            return Access.Control;
        }, stop.Token);
        await seen.Task.WaitAsync(timeout.Token);
        await stop.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => host);
        Assert.NotNull(await Record.ExceptionAsync(() => viewer));
        Assert.False(timeout.IsCancellationRequested);
    }
}
