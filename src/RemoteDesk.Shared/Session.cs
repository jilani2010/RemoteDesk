using System.Buffers.Binary;
using System.Diagnostics;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Threading.Channels;

namespace RemoteDesk.Shared;

public enum Access : byte { Denied, View, Control }
public sealed record Request(IPAddress Address, Guid ClaimedDeviceId);

/// <summary>One approved caller on a pinned TLS stream. Each endpoint has a single read loop.</summary>
public sealed class Session : IDisposable
{
    private readonly SslStream _tls;
    private readonly bool _host;
    private readonly SemaphoreSlim _writer = new(1, 1);
    public Access Access { get; }
    public static readonly TimeSpan Duration = TimeSpan.FromMinutes(30);

    private Session(SslStream tls, Access access, bool host) => (_tls, Access, _host) = (tls, access, host);

    public static async Task<Session> AcceptAsync(TcpClient client, ShareTicket ticket,
        Func<Request, CancellationToken, Task<Access>> decide, CancellationToken ct)
    {
        client.NoDelay = true;
        var peer = ((IPEndPoint)client.Client.RemoteEndPoint!).Address;
        if (!Invitation.IsLocal(peer)) throw new AuthenticationException("Private LAN connections only.");
        var tls = new SslStream(client.GetStream(), false);
        try
        {
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
            deadline.CancelAfter(TimeSpan.FromSeconds(10));
            await tls.AuthenticateAsServerAsync(new SslServerAuthenticationOptions
            {
                ServerCertificate = ticket.Certificate,
                AllowRenegotiation = false,
                AllowTlsResume = false
            }, deadline.Token).ConfigureAwait(false);
            VerifyTransport(tls);

            var hello = (await Wire.Read(tls, deadline.Token, Message.Hello).ConfigureAwait(false)).Data;
            if (hello[0] != 1 || !ticket.Redeem(hello.AsSpan(1, 24)))
                throw new AuthenticationException("Invalid or expired invitation.");
            var request = new Request(peer, new Guid(hello.AsSpan(25)));
            deadline.CancelAfter(TimeSpan.FromSeconds(45));
            var access = await decide(request, deadline.Token).WaitAsync(deadline.Token).ConfigureAwait(false);
            if (access is not (Access.View or Access.Control)) access = Access.Denied;
            await Wire.Write(tls, Message.Consent, new byte[] { (byte)access }, deadline.Token).ConfigureAwait(false);
            if (access == Access.Denied) throw new UnauthorizedAccessException("Request declined.");
            return new(tls, access, true);
        }
        catch { tls.Dispose(); throw; }
    }

    public static async Task<Session> JoinAsync(Invitation invite, Guid deviceId, CancellationToken ct)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(TimeSpan.FromSeconds(10));
        var client = new TcpClient { NoDelay = true };
        try
        {
            await client.ConnectAsync(invite.Endpoint, deadline.Token).ConfigureAwait(false);
            var tls = new SslStream(client.GetStream(), false, (_, cert, _, _) =>
                cert is not null && CryptographicOperations.FixedTimeEquals(
                    cert.GetCertHash(HashAlgorithmName.SHA256), invite.Pin));
            try
            {
                await tls.AuthenticateAsClientAsync(new SslClientAuthenticationOptions
                {
                    TargetHost = "RemoteDesk",
                    AllowRenegotiation = false,
                    AllowTlsResume = false
                }, deadline.Token).ConfigureAwait(false);
                VerifyTransport(tls);
                byte[] hello = [1, .. invite.Secret, .. deviceId.ToByteArray()];
                await Wire.Write(tls, Message.Hello, hello, deadline.Token).ConfigureAwait(false);
                deadline.CancelAfter(TimeSpan.FromSeconds(50));
                var consent = await Wire.Read(tls, deadline.Token, Message.Consent).ConfigureAwait(false);
                var access = (Access)consent.Data[0];
                if (access is not (Access.View or Access.Control)) throw new UnauthorizedAccessException("Host declined.");
                return new(tls, access, false);
            }
            catch { tls.Dispose(); throw; }
        }
        catch { client.Dispose(); throw; }
    }

    private static void VerifyTransport(SslStream tls)
    {
        if (!tls.IsEncrypted || tls.SslProtocol is not (SslProtocols.Tls12 or SslProtocols.Tls13))
            throw new AuthenticationException("TLS 1.2 or later is required.");
    }

    private async ValueTask SendAsync(Message kind, byte[] data, CancellationToken ct)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(10));
        await _writer.WaitAsync(timeout.Token).ConfigureAwait(false);
        try { await Wire.Write(_tls, kind, data, timeout.Token).ConfigureAwait(false); }
        finally { _writer.Release(); }
    }

    private async Task<Packet> ReceiveAsync(CancellationToken ct, params Message[] kinds)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(12));
        return await Wire.Read(_tls, timeout.Token, kinds).ConfigureAwait(false);
    }

    public Task ShareAsync(IAsyncEnumerable<byte[]> frames, Action<ControlEvent> input, CancellationToken ct)
    {
        if (!_host) throw new InvalidOperationException("Only a host can share.");
        return RunAsync(ct, async token =>
        {
            await foreach (byte[] frame in frames.WithCancellation(token).ConfigureAwait(false))
                await SendAsync(Message.Frame, frame, token).ConfigureAwait(false);
        }, async token =>
        {
            while (true)
            {
                var msg = await ReceiveAsync(token, Message.Ping, Message.Input).ConfigureAwait(false);
                if (msg.Kind == Message.Ping)
                    await SendAsync(Message.Pong, msg.Data, token).ConfigureAwait(false);
                else
                {
                    if (Access != Access.Control) throw new UnauthorizedAccessException("View-only session.");
                    token.ThrowIfCancellationRequested();
                    input(ControlEvent.Decode(msg.Data));
                }
            }
        });
    }

    public Task ViewAsync(ChannelReader<ControlEvent> events, Func<byte[], Task> display,
        Action<TimeSpan> latency, CancellationToken ct)
    {
        if (_host) throw new InvalidOperationException("Only a viewer can receive frames.");
        return RunAsync(ct, async token =>
        {
            while (true)
            {
                var msg = await ReceiveAsync(token, Message.Frame, Message.Pong).ConfigureAwait(false);
                if (msg.Kind == Message.Frame) await display(msg.Data).ConfigureAwait(false);
                else latency(Stopwatch.GetElapsedTime(BinaryPrimitives.ReadInt64BigEndian(msg.Data)));
            }
        }, async token =>
        {
            await foreach (var item in events.ReadAllAsync(token).ConfigureAwait(false))
            {
                if (Access != Access.Control) throw new UnauthorizedAccessException("View-only session.");
                await SendAsync(Message.Input, item.Encode(), token).ConfigureAwait(false);
            }
        }, async token =>
        {
            using var timer = new PeriodicTimer(TimeSpan.FromSeconds(2));
            do
            {
                byte[] stamp = new byte[8];
                BinaryPrimitives.WriteInt64BigEndian(stamp, Stopwatch.GetTimestamp());
                await SendAsync(Message.Ping, stamp, token).ConfigureAwait(false);
            } while (await timer.WaitForNextTickAsync(token).ConfigureAwait(false));
        });
    }

    private static async Task RunAsync(CancellationToken ct, params Func<CancellationToken, Task>[] loops)
    {
        using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(ct);
        lifetime.CancelAfter(Duration);
        Task[] tasks = loops.Select(loop => Task.Run(() => loop(lifetime.Token))).ToArray();
        Task first = await Task.WhenAny(tasks).ConfigureAwait(false);
        await lifetime.CancelAsync().ConfigureAwait(false);
        // Drain all loops before releasing held keys or disposing the transport.
        try { await Task.WhenAll(tasks).ConfigureAwait(false); }
        catch (Exception) when (tasks.All(t => t.IsCompleted)) { /* Propagate the original termination below. */ }
        await first.ConfigureAwait(false);
    }

    public void Dispose()
    {
        _tls.Dispose();
        _writer.Dispose();
    }
}
